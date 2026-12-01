using Microsoft.EntityFrameworkCore;
using ServiceDesk.Application.Common;
using ServiceDesk.Application.Features.Tickets;

namespace ServiceDesk.Application.Features.Ratings;

public record RatingSummary(
    DateTime From,
    DateTime To,
    int Count,
    double? Average,
    IReadOnlyDictionary<int, int> Distribution, // score 1..5 → count
    double? ClosedTicketsRatedPercent,
    IReadOnlyList<TechnicianRating> ByTechnician);

public record TechnicianRating(UserRef Technician, int Count, double Average);

public record RatingItem(Guid TicketId, string TicketNumber, string TicketTitle, byte Score, string? Comment,
    string RequesterName, UserRef? Owner, DateTime CreatedAt);

public class RatingQuery
{
    public DateTime? From { get; set; }
    public DateTime? To { get; set; }
    /// <summary>Only scores up to this value (e.g. 2 for "low ratings to follow up").</summary>
    public byte? MaxScore { get; set; }
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 25;
}

public interface IRatingService
{
    Task<RatingSummary> SummaryAsync(DateTime? from, DateTime? to, CancellationToken ct);
    Task<PagedResult<RatingItem>> ListAsync(RatingQuery query, CancellationToken ct);
}

/// <summary>"رضا المستفيدين بعد الإغلاق" (target ≥ 4 / 5), overall and per ticket owner.</summary>
public class RatingService(IAppDbContext db, IHiddenAccounts hidden, TimeProvider clock) : IRatingService
{
    public async Task<RatingSummary> SummaryAsync(DateTime? from, DateTime? to, CancellationToken ct)
    {
        var (start, end) = Range(from, to);
        var ratings = db.TicketRatings.AsNoTracking().Where(r => r.CreatedAt >= start && r.CreatedAt < end);

        var distribution = await ratings.GroupBy(r => r.Score).Select(g => new { Score = (int)g.Key, Count = g.Count() }).ToListAsync(ct);
        var count = distribution.Sum(d => d.Count);
        double? average = count == 0 ? null : Math.Round(distribution.Sum(d => d.Score * d.Count) / (double)count, 2);

        var closed = await db.Tickets.CountAsync(t => t.ConfirmedAt >= start && t.ConfirmedAt < end, ct);
        double? ratedPercent = closed == 0 ? null : Math.Round(100.0 * count / closed, 1);

        var mask = await hidden.MaskAsync(ct);
        var byTech = await ratings.Where(r => r.Ticket.OwnerId != null)
            .GroupBy(r => new { r.Ticket.OwnerId, r.Ticket.Owner!.FullName })
            .Select(g => new { g.Key.OwnerId, g.Key.FullName, Count = g.Count(), Avg = g.Average(r => (double)r.Score) })
            .OrderByDescending(g => g.Count)
            .ToListAsync(ct);

        return new RatingSummary(start, end, count, average,
            Enumerable.Range(1, 5).ToDictionary(s => s, s => distribution.FirstOrDefault(d => d.Score == s)?.Count ?? 0),
            ratedPercent,
            byTech.Select(t => new TechnicianRating(new UserRef(t.OwnerId!.Value, t.OwnerId == mask ? HiddenAccounts.Label : t.FullName, null),
                t.Count, Math.Round(t.Avg, 2))).ToList());
    }

    public async Task<PagedResult<RatingItem>> ListAsync(RatingQuery q, CancellationToken ct)
    {
        var mask = await hidden.MaskAsync(ct);
        var (start, end) = Range(q.From, q.To);
        var query = db.TicketRatings.AsNoTracking().Where(r => r.CreatedAt >= start && r.CreatedAt < end);
        if (q.MaxScore is not null) query = query.Where(r => r.Score <= q.MaxScore);

        return await query.OrderBy(r => r.Score).ThenByDescending(r => r.CreatedAt)
            .Select(r => new RatingItem(r.TicketId, r.Ticket.TicketNumber, r.Ticket.Title, r.Score, r.Comment,
                r.UserId == mask ? HiddenAccounts.Label : r.User.FullName,
                r.Ticket.Owner == null ? null : new UserRef(r.Ticket.Owner.Id, r.Ticket.Owner.Id == mask ? HiddenAccounts.Label : r.Ticket.Owner.FullName, null),
                r.CreatedAt))
            .ToPagedAsync(q.Page, q.PageSize, ct);
    }

    /// <summary>Defaults to the last 30 days.</summary>
    private (DateTime Start, DateTime End) Range(DateTime? from, DateTime? to)
    {
        var end = to ?? clock.GetUtcNow().UtcDateTime.AddSeconds(1);
        var start = from ?? (end > DateTime.MinValue.AddDays(30) ? end.AddDays(-30) : DateTime.MinValue);
        if (end <= start) throw RequestValidationException.For("to", "نهاية الفترة يجب أن تكون بعد بدايتها.");
        return (start, end);
    }
}
