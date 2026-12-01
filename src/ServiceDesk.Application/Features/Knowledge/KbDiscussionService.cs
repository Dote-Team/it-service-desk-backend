using Microsoft.EntityFrameworkCore;
using ServiceDesk.Application.Common;
using ServiceDesk.Domain.Constants;
using ServiceDesk.Domain.Entities;
using ServiceDesk.Domain.Enums;

namespace ServiceDesk.Application.Features.Knowledge;

public interface IKbDiscussionService
{
    Task<KbDiscussion> GetAsync(Guid articleId, CancellationToken ct);
    Task<KbSolutionDto> AddSolutionAsync(Guid articleId, AddKbSolutionRequest request, CancellationToken ct);
    Task DeleteSolutionAsync(Guid solutionId, CancellationToken ct);
    Task<KbSolutionDto> VoteSolutionAsync(Guid solutionId, KbSolutionVoteRequest request, CancellationToken ct);
    Task<KbCommentDto> AddCommentAsync(Guid articleId, AddKbCommentRequest request, CancellationToken ct);
    Task DeleteCommentAsync(Guid commentId, CancellationToken ct);
}

/// <summary>
/// The discussion under a published article, Stack Overflow style: the support team adds other solutions, every reader
/// votes on them ("نفعني" / "ما نفعني") and comments on the article or on a solution. Writers delete their own posts;
/// the reviewer (Kb.Approve) moderates everything.
/// </summary>
public class KbDiscussionService(
    IAppDbContext db,
    ICurrentUser me,
    INotifier notifier,
    IHiddenAccounts hidden,
    KbStats stats,
    TimeProvider clock) : IKbDiscussionService
{
    /// <summary>Anti-flood: comments one person may post in <see cref="CommentWindow"/>.</summary>
    private const int CommentLimit = 10;
    private static readonly TimeSpan CommentWindow = TimeSpan.FromMinutes(10);

    private DateTime Now => clock.GetUtcNow().UtcDateTime;
    private bool IsModerator => me.Has(Permissions.Kb.Approve);
    private bool CanWriteSolutions => me.Has(Permissions.Kb.Author) || IsModerator;

    public async Task<KbDiscussion> GetAsync(Guid articleId, CancellationToken ct)
    {
        await PublishedAsync(articleId, ct);
        var userId = me.UserId;
        var mask = await hidden.MaskAsync(ct);
        var moderator = IsModerator;

        var solutions = await db.KbSolutions.AsNoTracking().Where(s => s.ArticleId == articleId)
            .OrderByDescending(s => s.UpCount - s.DownCount).ThenBy(s => s.CreatedAt)
            .Select(s => new KbSolutionDto(
                s.Id, s.Body,
                s.AuthorId == mask ? HiddenAccounts.Label : s.Author.FullName,
                s.Author.UnitId != null,
                s.UpCount - s.DownCount, s.UpCount, s.DownCount,
                s.Votes.Where(v => v.UserId == userId).Select(v => (bool?)v.IsUp).FirstOrDefault(),
                moderator || s.AuthorId == userId,
                s.CreatedAt))
            .ToListAsync(ct);

        var comments = await db.KbComments.AsNoTracking().Where(c => c.ArticleId == articleId)
            .OrderBy(c => c.CreatedAt)
            .Take(500)
            .Select(c => new KbCommentDto(
                c.Id, c.SolutionId, c.Body,
                c.UserId == mask ? HiddenAccounts.Label : c.User.FullName,
                c.User.UnitId != null,
                moderator || c.UserId == userId,
                c.CreatedAt))
            .ToListAsync(ct);

        return new KbDiscussion(solutions, comments, CanWriteSolutions);
    }

    public async Task<KbSolutionDto> AddSolutionAsync(Guid articleId, AddKbSolutionRequest r, CancellationToken ct)
    {
        if (!CanWriteSolutions)
            throw new ForbiddenException("إضافة الحلول لفريق الدعم.", "kb_author_required");
        var article = await PublishedAsync(articleId, ct);
        var userId = me.RequireUserId();

        var solution = new KbSolution { ArticleId = articleId, AuthorId = userId, Body = r.Body.Trim() };
        db.KbSolutions.Add(solution);
        if (article.AuthorId is { } authorId)
            notifier.Notify(authorId, NotificationType.KbDiscussion, $"أُضيف حل جديد لمقالتك: {article.Title}");
        await db.SaveChangesAsync(ct);
        await stats.RefreshAsync([articleId], ct);
        return await SolutionAsync(solution.Id, ct);
    }

    public async Task DeleteSolutionAsync(Guid solutionId, CancellationToken ct)
    {
        var solution = await db.KbSolutions.FirstOrDefaultAsync(s => s.Id == solutionId, ct)
            ?? throw new NotFoundException("الحل", solutionId);
        EnsureCanDelete(solution.AuthorId);
        // Its comments go with it (votes cascade).
        await db.KbComments.Where(c => c.SolutionId == solutionId).ExecuteDeleteAsync(ct);
        db.KbSolutions.Remove(solution);
        await db.SaveChangesAsync(ct);
        await stats.RefreshAsync([solution.ArticleId], ct);
    }

    public async Task<KbSolutionDto> VoteSolutionAsync(Guid solutionId, KbSolutionVoteRequest r, CancellationToken ct)
    {
        var userId = me.RequireUserId();
        var solution = await db.KbSolutions.FirstOrDefaultAsync(s => s.Id == solutionId, ct)
            ?? throw new NotFoundException("الحل", solutionId);
        await PublishedAsync(solution.ArticleId, ct);
        if (solution.AuthorId == userId)
            throw new BusinessRuleException("لا يمكنك تقييم حلك.", "own_solution");

        var vote = await db.KbSolutionVotes.FirstOrDefaultAsync(v => v.SolutionId == solutionId && v.UserId == userId, ct);
        if (vote is not null)
        {
            // Take back the old vote; a new one (if any) is added below.
            if (vote.IsUp) solution.UpCount--; else solution.DownCount--;
            if (r.Up is null) db.KbSolutionVotes.Remove(vote);
            else vote.IsUp = r.Up.Value;
        }
        else if (r.Up is not null)
        {
            db.KbSolutionVotes.Add(new KbSolutionVote { SolutionId = solutionId, UserId = userId, IsUp = r.Up.Value, CreatedAt = Now });
        }
        if (r.Up == true) solution.UpCount++;
        else if (r.Up == false) solution.DownCount++;

        await db.SaveChangesAsync(ct);
        return await SolutionAsync(solutionId, ct);
    }

    public async Task<KbCommentDto> AddCommentAsync(Guid articleId, AddKbCommentRequest r, CancellationToken ct)
    {
        var article = await PublishedAsync(articleId, ct);
        var userId = me.RequireUserId();

        KbSolution? solution = null;
        if (r.SolutionId is { } sid)
        {
            solution = await db.KbSolutions.AsNoTracking().FirstOrDefaultAsync(s => s.Id == sid && s.ArticleId == articleId, ct)
                ?? throw RequestValidationException.For("solutionId", "الحل غير موجود في هذه المقالة.");
        }

        var since = Now - CommentWindow;
        if (await db.KbComments.CountAsync(c => c.UserId == userId && c.CreatedAt >= since, ct) >= CommentLimit)
            throw new BusinessRuleException("أضفت تعليقات كثيرة خلال وقت قصير؛ حاول بعد قليل.", "comment_rate_limited");

        var comment = new KbComment { ArticleId = articleId, SolutionId = solution?.Id, UserId = userId, Body = r.Body.Trim(), CreatedAt = Now };
        db.KbComments.Add(comment);

        // The writer of what was commented on hears about it (the article's author, or the solution's).
        var ownerId = solution?.AuthorId ?? article.AuthorId;
        if (ownerId is { } owner)
            notifier.Notify(owner, NotificationType.KbDiscussion,
                $"تعليق جديد على {(solution is null ? "مقالتك" : "حلك في")}: {article.Title} — {Excerpt(comment.Body)}");
        await db.SaveChangesAsync(ct);
        await stats.RefreshAsync([articleId], ct);
        return await CommentAsync(comment.Id, ct);
    }

    public async Task DeleteCommentAsync(Guid commentId, CancellationToken ct)
    {
        var comment = await db.KbComments.FirstOrDefaultAsync(c => c.Id == commentId, ct)
            ?? throw new NotFoundException("التعليق", commentId);
        EnsureCanDelete(comment.UserId);
        db.KbComments.Remove(comment);
        await db.SaveChangesAsync(ct);
        await stats.RefreshAsync([comment.ArticleId], ct);
    }

    // =====================================================================

    /// <summary>The discussion lives under published articles only (drafts are not public yet).</summary>
    private async Task<KbArticle> PublishedAsync(Guid articleId, CancellationToken ct) =>
        await db.KbArticles.AsNoTracking().FirstOrDefaultAsync(a => a.Id == articleId && a.Status == KbArticleStatus.Published, ct)
        ?? throw new NotFoundException("المقالة", articleId);

    private void EnsureCanDelete(Guid writerId)
    {
        if (!IsModerator && writerId != me.RequireUserId())
            throw new ForbiddenException("الحذف لكاتبه أو لمراجع قاعدة المعرفة.", "not_writer");
    }

    private static string Excerpt(string text) => text.Length > 80 ? text[..80] + "…" : text;

    private async Task<KbSolutionDto> SolutionAsync(Guid id, CancellationToken ct)
    {
        var discussion = await db.KbSolutions.AsNoTracking().Where(s => s.Id == id).Select(s => s.ArticleId).FirstAsync(ct);
        return (await GetAsync(discussion, ct)).Solutions.First(s => s.Id == id);
    }

    private async Task<KbCommentDto> CommentAsync(Guid id, CancellationToken ct)
    {
        var mask = await hidden.MaskAsync(ct);
        var userId = me.UserId;
        var moderator = IsModerator;
        return await db.KbComments.AsNoTracking().Where(c => c.Id == id)
            .Select(c => new KbCommentDto(c.Id, c.SolutionId, c.Body,
                c.UserId == mask ? HiddenAccounts.Label : c.User.FullName, c.User.UnitId != null,
                moderator || c.UserId == userId, c.CreatedAt))
            .FirstAsync(ct);
    }
}
