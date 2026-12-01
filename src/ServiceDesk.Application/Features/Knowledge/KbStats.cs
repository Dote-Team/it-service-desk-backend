using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using ServiceDesk.Application.Common;
using ServiceDesk.Domain.Entities;
using ServiceDesk.Domain.Enums;

namespace ServiceDesk.Application.Features.Knowledge;

/// <summary>How the problem board is ordered ("الأكثر شيوعاً" first by default).</summary>
public enum KbSort
{
    /// <summary>Votes, occurrences and discussion together.</summary>
    Popular,
    /// <summary>"الأكثر تكراراً": how often people met the problem.</summary>
    Frequent,
    /// <summary>"الأعلى تقييماً": helpful minus not helpful.</summary>
    TopRated,
    Newest,
}

/// <summary>
/// The counters behind the problem board, recomputed from their sources (never incremented blindly, so they can't drift):
/// occurrences = tickets linked to the article directly or through its common issue + people the assistant solved it for
/// + "حلّ مشكلتي" votes; plus the number of extra solutions and comments.
/// </summary>
public class KbStats(IAppDbContext db)
{
    /// <summary>Refreshes the given articles; null refreshes them all (maintenance job).</summary>
    public async Task RefreshAsync(IReadOnlyCollection<Guid>? articleIds, CancellationToken ct)
    {
        if (articleIds is { Count: 0 }) return;
        var query = articleIds is null ? db.KbArticles : db.KbArticles.Where(a => articleIds.Contains(a.Id));
        await query.ExecuteUpdateAsync(s => s
            .SetProperty(a => a.OccurrenceCount, a =>
                db.Tickets.Count(t => t.KbArticleId == a.Id || (a.CommonIssueId != null && t.CommonIssueId == a.CommonIssueId))
                + db.AiSuggestions.Count(x => x.SourceArticleId == a.Id && x.SuggestionType == AiSuggestionType.KnowledgeAnswer
                                              && x.Outcome == AiSuggestionOutcome.Deflected)
                + a.HelpfulCount)
            .SetProperty(a => a.SolutionCount, a => db.KbSolutions.Count(x => x.ArticleId == a.Id))
            .SetProperty(a => a.CommentCount, a => db.KbComments.Count(x => x.ArticleId == a.Id)), ct);
    }

    /// <summary>Articles a new ticket counts for: the one it was opened from and those solving its common issue.</summary>
    public async Task RefreshForTicketAsync(Guid? kbArticleId, Guid? commonIssueId, CancellationToken ct)
    {
        if (kbArticleId is null && commonIssueId is null) return;
        var ids = await db.KbArticles.AsNoTracking()
            .Where(a => a.Id == kbArticleId || (commonIssueId != null && a.CommonIssueId == commonIssueId))
            .Select(a => a.Id).ToListAsync(ct);
        await RefreshAsync(ids, ct);
    }

    /// <summary>
    /// "الأكثر شيوعاً": a helpful vote counts 2 (not helpful −2), an occurrence 3, a solution or comment 1, twenty views 1.
    /// </summary>
    public static readonly Expression<Func<KbArticle, int>> Popularity = a =>
        (a.HelpfulCount - a.NotHelpfulCount) * 2 + a.OccurrenceCount * 3 + a.SolutionCount + a.CommentCount + a.ViewCount / 20;

    public static IOrderedQueryable<KbArticle> Order(IQueryable<KbArticle> query, KbSort sort) => sort switch
    {
        KbSort.Frequent => query.OrderByDescending(a => a.OccurrenceCount).ThenByDescending(a => a.HelpfulCount),
        KbSort.TopRated => query.OrderByDescending(a => a.HelpfulCount - a.NotHelpfulCount).ThenByDescending(a => a.OccurrenceCount),
        KbSort.Newest => query.OrderByDescending(a => a.ApprovedAt ?? a.CreatedAt),
        _ => query.OrderByDescending(Popularity).ThenByDescending(a => a.HelpfulCount).ThenByDescending(a => a.ApprovedAt),
    };
}
