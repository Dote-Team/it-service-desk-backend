using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using ServiceDesk.Application.Common;
using ServiceDesk.Application.Features.Ai;
using ServiceDesk.Application.Features.Auth;
using ServiceDesk.Domain.Constants;
using ServiceDesk.Domain.Entities;
using ServiceDesk.Domain.Enums;
using ServiceDesk.Domain.Services;

namespace ServiceDesk.Application.Features.Knowledge;

public interface IKnowledgeService
{
    // Readers (requesters and staff): published articles only.
    Task<PagedResult<KbArticleListItem>> SearchAsync(KbSearchQuery query, CancellationToken ct);
    Task<IReadOnlyList<KbArticleListItem>> PopularAsync(int take, CancellationToken ct);
    Task<IReadOnlyList<KbCategorySummary>> CategoriesAsync(CancellationToken ct);
    Task<IReadOnlyList<KbArticleListItem>> SuggestAsync(KbSuggestRequest request, CancellationToken ct);
    Task<KbArticleDetail> GetAsync(Guid id, CancellationToken ct);
    Task<KbArticleDetail> VoteAsync(Guid id, KbVoteRequest request, CancellationToken ct);

    // Authors and reviewers.
    Task<IReadOnlyList<KbArticleListItem>> ManageListAsync(KbManageQuery query, CancellationToken ct);
    Task<KbArticleDetail> CreateAsync(SaveKbArticleRequest request, CancellationToken ct);
    Task<KbArticleDetail> CreateFromTicketAsync(Guid ticketId, CancellationToken ct);
    Task<KbArticleDetail> UpdateAsync(Guid id, SaveKbArticleRequest request, CancellationToken ct);
    Task<KbArticleDetail> SubmitAsync(Guid id, CancellationToken ct);
    Task<KbArticleDetail> ApproveAsync(Guid id, CancellationToken ct);
    Task<KbArticleDetail> SendBackAsync(Guid id, KbReviewRequest request, CancellationToken ct);
    Task<KbArticleDetail> ArchiveAsync(Guid id, CancellationToken ct);
}

/// <summary>
/// Knowledge base: solutions proven on past tickets. Lifecycle Draft → PendingApproval → Published (→ Archived);
/// only the center manager publishes ("راجعه المدير واعتمده").
/// </summary>
public class KnowledgeService(
    IAppDbContext db,
    ICurrentUser me,
    INotifier notifier,
    IMemoryCache cache,
    ITextEmbedder embedder,
    IKnowledgeAssistant assistant,
    EmbeddingIndexState index,
    IDataScope scope,
    IHiddenAccounts hidden,
    KbStats stats,
    TimeProvider clock) : IKnowledgeService
{
    /// <summary>A reader counts as one view per article per day, so "most viewed" can't be inflated by reloading.</summary>
    private static readonly TimeSpan ViewWindow = TimeSpan.FromDays(1);

    private const int CandidateLimit = 300;
    private DateTime Now => clock.GetUtcNow().UtcDateTime;
    /// <summary>Authors see drafts and the internal fields (source ticket, author, reviewer).</summary>
    private bool IsStaff => me.Has(Permissions.Kb.Author) || me.Has(Permissions.Kb.Approve);
    private bool IsManagement => me.Has(Permissions.Kb.Approve);

    // =====================================================================
    // Reading
    // =====================================================================

    public async Task<PagedResult<KbArticleListItem>> SearchAsync(KbSearchQuery q, CancellationToken ct)
    {
        var query = Published();
        if (q.CategoryId is not null) query = query.Where(a => a.CategoryId == q.CategoryId);

        var terms = ArabicText.Terms(q.Q);
        if (terms.Count == 0)
            return await KbStats.Order(query, q.Sort).Select(ListProjection).ToPagedAsync(q.Page, q.PageSize, ct);

        var ranked = embedder.IsSemantic
            ? await HybridRankAsync(query, q.Q!, terms, CandidateLimit, minMatches: 1, ct)
            : await RankAsync(query, terms, ct);
        var (page, size) = PagingExtensions.Normalize(q.Page, q.PageSize);
        return new PagedResult<KbArticleListItem>(ranked.Skip((page - 1) * size).Take(size).ToList(), page, size, ranked.Count);
    }

    public async Task<IReadOnlyList<KbArticleListItem>> PopularAsync(int take, CancellationToken ct) =>
        await KbStats.Order(Published(), KbSort.Popular)
            .Take(Math.Clamp(take, 1, 20))
            .Select(ListProjection).ToListAsync(ct);

    public async Task<IReadOnlyList<KbCategorySummary>> CategoriesAsync(CancellationToken ct) =>
        await db.Categories.AsNoTracking().Where(c => c.IsActive)
            .OrderBy(c => c.Name)
            .Select(c => new KbCategorySummary(c.Id, c.Name,
                db.KbArticles.Count(a => a.CategoryId == c.Id && a.Status == KbArticleStatus.Published)))
            .ToListAsync(ct);

    /// <summary>
    /// "قبل أن ترسل: جرّب هذه الحلول" — called while the requester types, so it runs from memory: the question vector
    /// against the resident article vectors, and word matching against an in-memory copy of the published articles
    /// (rebuilt when an article is published, edited or archived, and at least every minute for the counters).
    /// </summary>
    public async Task<IReadOnlyList<KbArticleListItem>> SuggestAsync(KbSuggestRequest r, CancellationToken ct)
    {
        var text = IraqiDialect.Normalize(r.Text);
        var terms = ArabicText.Terms(text);
        if (terms.Count == 0) return [];
        // Require at least two matching words for long texts, so a single common word doesn't drive suggestions.
        var minScore = terms.Count >= 3 ? 2 : 1;
        var published = await PublishedSnapshotAsync(ct);

        var byWords = published
            .Select(p => (p.Item, Matched: terms.Count(t => p.SearchText.Contains(t, StringComparison.Ordinal)),
                Score: terms.Sum(t => p.Title.Contains(t, StringComparison.Ordinal) ? 3 : p.SearchText.Contains(t, StringComparison.Ordinal) ? 1 : 0)))
            .Where(x => x.Matched >= minScore)
            .OrderByDescending(x => x.Score).ThenByDescending(x => x.Item.HelpfulCount).ThenByDescending(x => x.Item.ViewCount)
            .Select(x => x.Item);
        if (!embedder.IsSemantic) return byWords.Take(r.Take).ToList();

        var byId = published.ToDictionary(p => p.Item.Id, p => p.Item);
        var byMeaning = (await assistant.RankArticlesAsync(text, r.Take, ct))
            .Where(s => byId.ContainsKey(s.ArticleId)).Select(s => byId[s.ArticleId]).ToList();
        var shown = byMeaning.Select(a => a.Id).ToHashSet();
        return byMeaning.Concat(byWords.Where(w => !shown.Contains(w.Id))).Take(r.Take).ToList();
    }

    private sealed record PublishedArticle(KbArticleListItem Item, string SearchText, string Title);

    private async Task<IReadOnlyList<PublishedArticle>> PublishedSnapshotAsync(CancellationToken ct) =>
        (await cache.GetOrCreateAsync($"kb:published:{index.ArticlesVersion}", async e =>
        {
            e.AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(1);
            var items = await Published().Select(ListProjection).ToListAsync(ct);
            var text = await Published().ToDictionaryAsync(a => a.Id, a => a.SearchText, ct);
            return items.Where(i => text.ContainsKey(i.Id))
                .Select(i => new PublishedArticle(i, text[i.Id], ArabicText.Normalize(i.Title))).ToList();
        }))!;

    /// <summary>
    /// "يبحث بالمعنى لا بالكلمة فقط": articles close in meaning (local model) come first, then those that only share
    /// words — so "الجهاز لا يخرج الأوراق" finds the printing article even without a common word.
    /// </summary>
    private async Task<List<KbArticleListItem>> HybridRankAsync(IQueryable<KbArticle> scope, string text,
        IReadOnlyList<string> terms, int take, int minMatches, CancellationToken ct)
    {
        var semantic = await assistant.RankArticlesAsync(text, CandidateLimit, ct);
        var ids = semantic.Select(s => s.ArticleId).ToList();
        var byMeaning = await scope.Where(a => ids.Contains(a.Id)).Select(ListProjection).ToListAsync(ct);
        var scores = semantic.ToDictionary(s => s.ArticleId, s => s.Score);

        var byWords = await RankAsync(scope, terms, ct, minMatches);
        return byMeaning.OrderByDescending(a => scores[a.Id])
            .Concat(byWords.Where(w => !scores.ContainsKey(w.Id)))
            .Take(take).ToList();
    }

    public async Task<KbArticleDetail> GetAsync(Guid id, CancellationToken ct)
    {
        var article = await db.KbArticles.FirstOrDefaultAsync(a => a.Id == id, ct)
            ?? throw new NotFoundException("المقالة", id);
        if (article.Status != KbArticleStatus.Published && !IsStaff)
            throw new NotFoundException("المقالة", id);

        // Count reads of published articles by people other than the author, once per reader per day.
        if (article.Status == KbArticleStatus.Published && article.AuthorId != me.UserId
            && !cache.TryGetValue($"kb-view:{id:N}:{me.UserId:N}", out _))
        {
            cache.Set($"kb-view:{id:N}:{me.UserId:N}", true, ViewWindow);
            await db.KbArticles.Where(a => a.Id == id)
                .ExecuteUpdateAsync(s => s.SetProperty(a => a.ViewCount, a => a.ViewCount + 1), ct);
        }
        return await DetailAsync(id, ct);
    }

    public async Task<KbArticleDetail> VoteAsync(Guid id, KbVoteRequest r, CancellationToken ct)
    {
        var userId = me.RequireUserId();
        var helpful = r.Helpful ?? throw RequestValidationException.For("helpful", "حدد هل أفادتك المقالة.");
        var article = await db.KbArticles.FirstOrDefaultAsync(a => a.Id == id && a.Status == KbArticleStatus.Published, ct)
            ?? throw new NotFoundException("المقالة", id);

        var vote = await db.KbArticleVotes.FirstOrDefaultAsync(v => v.ArticleId == id && v.UserId == userId, ct);
        if (vote is null)
        {
            db.KbArticleVotes.Add(new KbArticleVote { ArticleId = id, UserId = userId, IsHelpful = helpful, CreatedAt = Now });
            if (helpful) article.HelpfulCount++; else article.NotHelpfulCount++;
        }
        else if (vote.IsHelpful != helpful)
        {
            // Changing one's mind moves the vote; it never counts twice.
            vote.IsHelpful = helpful;
            if (helpful) { article.HelpfulCount++; article.NotHelpfulCount--; }
            else { article.HelpfulCount--; article.NotHelpfulCount++; }
        }
        await db.SaveChangesAsync(ct);
        // "حلّ مشكلتي" is also an occurrence of the problem.
        await stats.RefreshAsync([id], ct);
        return await DetailAsync(id, ct);
    }

    // =====================================================================
    // Authoring & review
    // =====================================================================

    public async Task<IReadOnlyList<KbArticleListItem>> ManageListAsync(KbManageQuery q, CancellationToken ct)
    {
        var query = db.KbArticles.AsNoTracking();
        if (q.Status is not null) query = query.Where(a => a.Status == q.Status);
        if (q.Mine) { var userId = me.RequireUserId(); query = query.Where(a => a.AuthorId == userId); }

        var terms = ArabicText.Terms(q.Q);
        if (terms.Count > 0) return (await RankAsync(query, terms, ct)).ToList();

        return await query
            .OrderBy(a => a.Status == KbArticleStatus.PendingApproval ? 0 : a.Status == KbArticleStatus.Draft ? 1 : 2)
            .ThenByDescending(a => a.UpdatedAt ?? a.CreatedAt)
            .Take(500)
            .Select(ListProjection).ToListAsync(ct);
    }

    public async Task<KbArticleDetail> CreateAsync(SaveKbArticleRequest r, CancellationToken ct)
    {
        await ValidateReferencesAsync(r.CategoryId, r.SourceTicketId, ct);
        await ValidateCommonIssueAsync(r.CommonIssueId, ct);
        await ValidatePriorityAsync(r.PriorityId, ct);
        var article = new KbArticle { AuthorId = me.RequireUserId(), Status = KbArticleStatus.Draft };
        Apply(article, r.Title, r.Body, r.CategoryId, r.SourceTicketId);
        article.CommonIssueId = r.CommonIssueId;
        article.PriorityId = r.PriorityId;
        db.KbArticles.Add(article);
        await db.SaveChangesAsync(ct);
        await stats.RefreshAsync([article.Id], ct);
        return await DetailAsync(article.Id, ct);
    }

    public async Task<KbArticleDetail> CreateFromTicketAsync(Guid ticketId, CancellationToken ct)
    {
        // Only a ticket the author may see: an article copies its description and resolution.
        var ticket = await scope.Tickets(db.Tickets.AsNoTracking()).FirstOrDefaultAsync(t => t.Id == ticketId, ct)
            ?? throw new NotFoundException("التذكرة", ticketId);
        if (string.IsNullOrWhiteSpace(ticket.ResolutionSummary))
            throw new BusinessRuleException("لا يوجد حل مطبّق على هذه التذكرة لتحويله إلى مقالة.", "no_resolution");

        var existing = await db.KbArticles.AsNoTracking()
            .Where(a => a.SourceTicketId == ticketId && a.Status != KbArticleStatus.Archived)
            .Select(a => (Guid?)a.Id).FirstOrDefaultAsync(ct);
        if (existing is not null)
            throw new ConflictException($"توجد مقالة من هذه التذكرة مسبقاً (#{existing}).", "article_exists");

        var body = $"المشكلة:\n{ticket.Description}"
                   + $"\n\nالحل المطبّق:\n{ticket.ResolutionSummary}";
        var article = new KbArticle { AuthorId = me.RequireUserId(), Status = KbArticleStatus.Draft };
        Apply(article, ticket.Title, body, ticket.CategoryId, ticket.Id);
        // The ticket's common issue: tickets opened with it count as occurrences of the article's problem.
        article.CommonIssueId = ticket.CommonIssueId;
        // The level the ticket ended with is the problem's typical one.
        article.PriorityId = ticket.PriorityId;
        db.KbArticles.Add(article);
        await db.SaveChangesAsync(ct);
        return await DetailAsync(article.Id, ct);
    }

    public async Task<KbArticleDetail> UpdateAsync(Guid id, SaveKbArticleRequest r, CancellationToken ct)
    {
        var article = await LoadEditableAsync(id, ct);
        await ValidateReferencesAsync(r.CategoryId, r.SourceTicketId, ct);
        if (r.CommonIssueId != article.CommonIssueId) await ValidateCommonIssueAsync(r.CommonIssueId, ct);
        await ValidatePriorityAsync(r.PriorityId, ct);
        Apply(article, r.Title, r.Body, r.CategoryId, r.SourceTicketId);
        article.CommonIssueId = r.CommonIssueId;
        article.PriorityId = r.PriorityId;
        await db.SaveChangesAsync(ct);
        await stats.RefreshAsync([id], ct);
        if (article.Status == KbArticleStatus.Published) index.Changed(EmbeddingSource.KbArticle);
        return await DetailAsync(id, ct);
    }

    public async Task<KbArticleDetail> SubmitAsync(Guid id, CancellationToken ct)
    {
        var article = await LoadEditableAsync(id, ct);
        if (article.Status != KbArticleStatus.Draft)
            throw new ConflictException("تُرسل المسودات فقط للمراجعة.", "not_draft");

        article.Status = KbArticleStatus.PendingApproval;
        var managers = await db.IdsHoldingAsync(Permissions.Alerts.KbApproval, ct, includeSuperAdmin: false);
        notifier.Notify(managers, NotificationType.KbApprovalPending, $"مقالة معرفة بانتظار مراجعتك واعتمادك: {article.Title}");
        await db.SaveChangesAsync(ct);
        return await DetailAsync(id, ct);
    }

    public async Task<KbArticleDetail> ApproveAsync(Guid id, CancellationToken ct)
    {
        var article = await db.KbArticles.FirstOrDefaultAsync(a => a.Id == id, ct) ?? throw new NotFoundException("المقالة", id);
        if (article.Status is not (KbArticleStatus.PendingApproval or KbArticleStatus.Draft))
            throw new ConflictException("المقالة ليست بانتظار الاعتماد.", "not_pending");

        article.Status = KbArticleStatus.Published;
        article.ApprovedById = me.RequireUserId();
        article.ApprovedAt = Now;
        article.ReviewNote = null;
        if (article.AuthorId is { } authorId)
            notifier.Notify(authorId, NotificationType.KbApprovalPending, $"اعتُمدت مقالتك ونُشرت: {article.Title}");
        await db.SaveChangesAsync(ct);
        index.Changed(EmbeddingSource.KbArticle);
        return await DetailAsync(id, ct);
    }

    public async Task<KbArticleDetail> SendBackAsync(Guid id, KbReviewRequest r, CancellationToken ct)
    {
        var article = await db.KbArticles.FirstOrDefaultAsync(a => a.Id == id, ct) ?? throw new NotFoundException("المقالة", id);
        if (article.Status != KbArticleStatus.PendingApproval)
            throw new ConflictException("المقالة ليست بانتظار الاعتماد.", "not_pending");

        article.Status = KbArticleStatus.Draft;
        article.ReviewNote = r.Note.Trim();
        if (article.AuthorId is { } authorId)
            notifier.Notify(authorId, NotificationType.KbApprovalPending, $"أُعيدت مقالتك للتعديل: {article.Title} — {article.ReviewNote}");
        await db.SaveChangesAsync(ct);
        return await DetailAsync(id, ct);
    }

    public async Task<KbArticleDetail> ArchiveAsync(Guid id, CancellationToken ct)
    {
        var article = await db.KbArticles.FirstOrDefaultAsync(a => a.Id == id, ct) ?? throw new NotFoundException("المقالة", id);
        article.Status = KbArticleStatus.Archived;
        if (article.AuthorId is { } authorId)
            notifier.Notify(authorId, NotificationType.KbApprovalPending, $"أُرشفت مقالتك: {article.Title}");
        await db.SaveChangesAsync(ct);
        index.Changed(EmbeddingSource.KbArticle);
        return await DetailAsync(id, ct);
    }

    // =====================================================================
    // Helpers
    // =====================================================================

    private IQueryable<KbArticle> Published() =>
        db.KbArticles.AsNoTracking().Where(a => a.Status == KbArticleStatus.Published);

    /// <summary>
    /// Lexical ranking over normalized text: SQL narrows to articles containing any term,
    /// then each article scores 3 per term in the title and 1 per term in the body, with helpfulness as tie-breaker.
    /// </summary>
    private static async Task<List<KbArticleListItem>> RankAsync(
        IQueryable<KbArticle> query, IReadOnlyList<string> terms, CancellationToken ct, int minMatches = 1)
    {
        var candidates = await query.Where(AnyTerm(terms))
            .OrderByDescending(a => a.HelpfulCount)
            .Take(CandidateLimit)
            .Select(a => new { Item = a, Category = a.Category, Issue = a.CommonIssue, SourceNumber = a.SourceTicket != null ? a.SourceTicket.TicketNumber : null })
            .ToListAsync(ct);

        return candidates
            .Select(c =>
            {
                var title = ArabicText.Normalize(c.Item.Title);
                var matched = terms.Count(t => c.Item.SearchText.Contains(t, StringComparison.Ordinal));
                var score = terms.Sum(t => title.Contains(t, StringComparison.Ordinal) ? 3 : c.Item.SearchText.Contains(t, StringComparison.Ordinal) ? 1 : 0);
                return new { c, matched, score };
            })
            .Where(x => x.matched >= minMatches)
            .OrderByDescending(x => x.score).ThenByDescending(x => x.c.Item.HelpfulCount).ThenByDescending(x => x.c.Item.ViewCount)
            .Select(x => ToListItem(x.c.Item, x.c.Category, x.c.SourceNumber, x.c.Issue))
            .ToList();
    }

    /// <summary>search_text LIKE '%t1%' OR search_text LIKE '%t2%' ...</summary>
    private static Expression<Func<KbArticle, bool>> AnyTerm(IReadOnlyList<string> terms)
    {
        var a = Expression.Parameter(typeof(KbArticle), "a");
        var text = Expression.Property(a, nameof(KbArticle.SearchText));
        var contains = typeof(string).GetMethod(nameof(string.Contains), [typeof(string)])!;
        Expression body = Expression.Constant(false);
        foreach (var term in terms)
            body = Expression.OrElse(body, Expression.Call(text, contains, Expression.Constant(term)));
        return Expression.Lambda<Func<KbArticle, bool>>(body, a);
    }

    private static readonly Expression<Func<KbArticle, KbArticleListItem>> ListProjection = a => new KbArticleListItem(
        a.Id, a.Title,
        a.Body.Length > 220 ? a.Body.Substring(0, 220) + "…" : a.Body,
        a.Category == null ? null : new NamedRef(a.Category.Id, a.Category.Name),
        a.SourceTicket == null ? null : a.SourceTicket.TicketNumber,
        a.Status, a.ApprovedById != null, a.HelpfulCount, a.ViewCount, a.ApprovedAt, a.UpdatedAt ?? a.CreatedAt,
        a.NotHelpfulCount, a.OccurrenceCount, a.SolutionCount, a.CommentCount,
        a.CommonIssue == null ? null : new NamedRef(a.CommonIssue.Id, a.CommonIssue.Title));

    private static KbArticleListItem ToListItem(KbArticle a, Category? category, string? sourceNumber, CommonIssue? issue) => new(
        a.Id, a.Title, a.Body.Length > 220 ? a.Body[..220] + "…" : a.Body,
        category is null ? null : new NamedRef(category.Id, category.Name),
        sourceNumber, a.Status, a.ApprovedById != null, a.HelpfulCount, a.ViewCount, a.ApprovedAt, a.UpdatedAt ?? a.CreatedAt,
        a.NotHelpfulCount, a.OccurrenceCount, a.SolutionCount, a.CommentCount,
        issue is null ? null : new NamedRef(issue.Id, issue.Title));

    private async Task<KbArticleDetail> DetailAsync(Guid id, CancellationToken ct)
    {
        var userId = me.UserId;
        var mask = await hidden.MaskAsync(ct);
        var detail = await db.KbArticles.AsNoTracking().Where(a => a.Id == id)
            .Select(a => new KbArticleDetail(
                a.Id, a.Title, a.Body,
                a.Category == null ? null : new NamedRef(a.Category.Id, a.Category.Name),
                a.SourceTicketId, a.SourceTicket == null ? null : a.SourceTicket.TicketNumber,
                a.Status,
                a.Author == null ? null : a.AuthorId == mask ? HiddenAccounts.Label : a.Author.FullName,
                a.ApprovedBy == null ? null : a.ApprovedById == mask ? HiddenAccounts.Label : a.ApprovedBy.FullName,
                a.ApprovedAt, a.IsAiGenerated, a.HelpfulCount, a.NotHelpfulCount, a.ViewCount, a.ReviewNote,
                a.Votes.Where(v => v.UserId == userId).Select(v => (bool?)v.IsHelpful).FirstOrDefault(),
                a.CreatedAt, a.UpdatedAt, a.OccurrenceCount, a.SolutionCount, a.CommentCount,
                a.CommonIssue == null ? null : new NamedRef(a.CommonIssue.Id, a.CommonIssue.Title),
                a.Priority == null ? null : new NamedRef(a.Priority.Id, a.Priority.Code + " " + a.Priority.Name)))
            .FirstAsync(ct);

        // Readers outside the team see the source ticket number (the design shows it) but no internal ids or staff names.
        return IsStaff ? detail : detail with { SourceTicketId = null, AuthorName = null, ApprovedByName = null, ReviewNote = null };
    }

    /// <summary>Authors edit their drafts; managers can edit anything that isn't archived.</summary>
    private async Task<KbArticle> LoadEditableAsync(Guid id, CancellationToken ct)
    {
        var article = await db.KbArticles.FirstOrDefaultAsync(a => a.Id == id, ct) ?? throw new NotFoundException("المقالة", id);
        if (article.Status == KbArticleStatus.Archived)
            throw new ConflictException("المقالة مؤرشفة.", "archived");
        if (IsManagement) return article;
        if (article.AuthorId != me.RequireUserId())
            throw new ForbiddenException("التعديل لكاتب المقالة أو مدير المركز.", "not_author");
        if (article.Status == KbArticleStatus.Published)
            throw new ForbiddenException("المقالة منشورة؛ التعديل عليها لمدير المركز.", "published");
        return article;
    }

    private static void Apply(KbArticle a, string title, string body, Guid? categoryId, Guid? sourceTicketId)
    {
        a.Title = title.Trim();
        a.Body = body.Trim();
        a.CategoryId = categoryId;
        a.SourceTicketId = sourceTicketId;
        a.SearchText = ArabicText.Normalize(a.Title + "\n" + a.Body);
    }

    private async Task ValidatePriorityAsync(Guid? priorityId, CancellationToken ct)
    {
        if (priorityId is not null && !await db.Priorities.AnyAsync(p => p.Id == priorityId, ct))
            throw RequestValidationException.For("priorityId", "الأولوية غير موجودة.");
    }

    private async Task ValidateCommonIssueAsync(Guid? commonIssueId, CancellationToken ct)
    {
        if (commonIssueId is not null && !await db.CommonIssues.AnyAsync(i => i.Id == commonIssueId && i.IsActive, ct))
            throw RequestValidationException.For("commonIssueId", "المشكلة الشائعة غير موجودة أو موقوفة.");
    }

    private async Task ValidateReferencesAsync(Guid? categoryId, Guid? sourceTicketId, CancellationToken ct)
    {
        if (categoryId is not null && !await db.Categories.AnyAsync(c => c.Id == categoryId, ct))
            throw RequestValidationException.For("categoryId", "الفئة غير موجودة.");
        if (sourceTicketId is not null && !await scope.Tickets(db.Tickets).AnyAsync(t => t.Id == sourceTicketId, ct))
            throw RequestValidationException.For("sourceTicketId", "التذكرة غير موجودة.");
    }
}
