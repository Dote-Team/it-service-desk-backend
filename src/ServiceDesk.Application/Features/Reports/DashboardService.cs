using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using ServiceDesk.Application.Common;
using ServiceDesk.Application.Features.Tickets;
using ServiceDesk.Domain.Constants;
using ServiceDesk.Domain.Entities;
using ServiceDesk.Domain.Enums;
using ServiceDesk.Domain.Services;
using S = ServiceDesk.Domain.Constants.TicketStatusCodes;

namespace ServiceDesk.Application.Features.Reports;

public record DashboardCounters(
    int Open,
    int OpenWithoutOwner,
    int Transferred,
    int Overdue,
    int EscalatedToManager,
    int CriticalOpen,
    AttentionItem? NextCritical);

public enum AttentionReason { EscalatedToManager, Breached, Critical, AtRisk }

/// <summary>"تحتاج تدخلك الآن"</summary>
public record AttentionItem(
    Guid TicketId,
    string TicketNumber,
    string Title,
    PriorityRef Priority,
    string? OwnerName,
    string? HandledBy,
    IReadOnlyList<AttentionReason> Reasons,
    int? ResolutionRemainingMinutes);

public record IssueCount(Guid? CategoryId, string Category, int Count);

/// <summary>"الملخص الذكي — الأكثر تكراراً" with a knowledge-base recommendation.</summary>
public record TopIssues(DateTime From, IReadOnlyList<IssueCount> Items, string? Recommendation, Guid? RecommendedCategoryId, Guid? DraftArticleId);

public record LiveDashboard(
    DashboardCounters Counters,
    IReadOnlyList<KpiValue> Kpis,
    int KpiPeriodDays,
    IReadOnlyList<AttentionItem> Attention,
    TopIssues TopIssues,
    DateTime GeneratedAt);

public interface IDashboardService
{
    Task<LiveDashboard> GetLiveAsync(int kpiDays, CancellationToken ct);
    Task<TopIssues> TopIssuesAsync(DateTime from, DateTime to, int take, CancellationToken ct);
}

/// <summary>
/// "لوحة المتابعة الحية": a wall screen refreshed on every SignalR "ticketChanged".
/// Results are cached for a few seconds so a burst of changes doesn't trigger a burst of aggregate queries.
/// </summary>
public class DashboardService(
    IAppDbContext db,
    IKpiCalculator kpis,
    ISettingsProvider settings,
    IMemoryCache cache,
    IHiddenAccounts hidden,
    TimeProvider clock) : IDashboardService
{
    private static readonly TimeSpan CacheFor = TimeSpan.FromSeconds(10);

    /// <summary>One rebuild at a time: when the cache expires, concurrent pollers wait for it instead of all rebuilding.</summary>
    private static readonly SemaphoreSlim Building = new(1, 1);
    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    public async Task<LiveDashboard> GetLiveAsync(int kpiDays, CancellationToken ct)
    {
        kpiDays = Math.Clamp(kpiDays, 1, 366);
        var key = $"dashboard:live:{kpiDays}";
        if (cache.TryGetValue(key, out LiveDashboard? hit)) return hit!;
        await Building.WaitAsync(ct);
        try
        {
            if (cache.TryGetValue(key, out hit)) return hit!; // built by the request we waited for
            var built = await BuildAsync(kpiDays, ct);
            cache.Set(key, built, CacheFor);
            return built;
        }
        finally
        {
            Building.Release();
        }
    }

    private async Task<LiveDashboard> BuildAsync(int kpiDays, CancellationToken ct)
    {
        var now = Now;
        var warningPercent = await settings.GetIntAsync(SettingKeys.SlaWarningPercent, 75, ct);
        // Shared by every viewer (cached): the general manager's name is always «الإدارة» here.
        var gm = await hidden.IdAsync(ct);

        var open = await db.Tickets.AsNoTracking()
            .Where(t => !t.Status.IsClosed)
            // Only the columns the dashboard reads (not description, resolution text...): a narrow row per open ticket.
            .Select(t => new OpenRow(new Ticket
                {
                    Id = t.Id, TicketNumber = t.TicketNumber, Title = t.Title, OwnerId = t.OwnerId,
                    FirstResponseDueAt = t.FirstResponseDueAt, ResolutionDueAt = t.ResolutionDueAt,
                    FirstRespondedAt = t.FirstRespondedAt, ResolvedAt = t.ResolvedAt, ClosedAt = t.ClosedAt,
                    SlaPausedAt = t.SlaPausedAt, ResponseBreached = t.ResponseBreached, ResolutionBreached = t.ResolutionBreached,
                },
                t.Priority, t.Status.Code,
                t.Owner != null ? (t.OwnerId == gm ? HiddenAccounts.Label : t.Owner.FullName) : null,
                t.Assignee != null ? (t.AssigneeId == gm ? HiddenAccounts.Label : t.Assignee.FullName) : t.AssignedUnit != null ? t.AssignedUnit.Name : null,
                db.SlaEvents.Any(e => e.TicketId == t.Id && e.EventType == SlaEventType.EscalatedToManager),
                db.Escalations.Any(e => e.TicketId == t.Id) || t.Status.Code == S.Transferred || t.Status.Code == S.FieldVisit))
            .ToListAsync(ct);

        var attention = open
            .Select(r => ToAttention(r, now, warningPercent))
            .Where(a => a.Reasons.Count > 0)
            .OrderBy(a => a.Reasons.Min())                       // escalated, then breached, critical, at risk
            .ThenBy(a => a.Priority.Level)
            .ThenBy(a => a.ResolutionRemainingMinutes ?? int.MaxValue)
            .ToList();

        var nextCritical = attention.Where(a => a.Priority.Level == 1)
            .OrderBy(a => a.ResolutionRemainingMinutes ?? int.MaxValue).FirstOrDefault();

        var counters = new DashboardCounters(
            open.Count,
            open.Count(r => r.Ticket.OwnerId is null),
            open.Count(r => r.WasTransferred),
            attention.Count(a => a.Reasons.Contains(AttentionReason.Breached)),
            open.Count(r => r.EscalatedToManager),
            open.Count(r => r.Priority.Level == 1),
            nextCritical);

        return new LiveDashboard(
            counters,
            await kpis.ComputeAsync(now.AddDays(-kpiDays), now, ct),
            kpiDays,
            attention.Take(10).ToList(),
            await TopIssuesAsync(now.AddDays(-30), now, 5, ct),
            now);
    }

    public async Task<TopIssues> TopIssuesAsync(DateTime from, DateTime to, int take, CancellationToken ct)
    {
        var rows = await db.Tickets.AsNoTracking()
            .Where(t => t.CreatedAt >= from && t.CreatedAt < to && t.DuplicateOfId == null)
            .GroupBy(t => new { t.CategoryId, Name = t.Category != null ? t.Category.Name : null })
            .Select(g => new { g.Key.CategoryId, g.Key.Name, Count = g.Count() })
            .OrderByDescending(g => g.Count)
            .Take(Math.Clamp(take, 1, 20))
            .ToListAsync(ct);
        var items = rows.Select(r => new IssueCount(r.CategoryId, r.Name ?? "غير مصنّفة", r.Count)).ToList();

        // Recommend knowledge content for the most frequent category that has no published article yet.
        string? recommendation = null;
        Guid? recommendedCategory = null, draftId = null;
        foreach (var issue in items.Where(i => i.CategoryId is not null && i.Count >= 3))
        {
            var hasPublished = await db.KbArticles.AnyAsync(a => a.CategoryId == issue.CategoryId && a.Status == KbArticleStatus.Published, ct);
            if (hasPublished) continue;

            draftId = await db.KbArticles.Where(a => a.CategoryId == issue.CategoryId
                    && (a.Status == KbArticleStatus.Draft || a.Status == KbArticleStatus.PendingApproval))
                .Select(a => (Guid?)a.Id).FirstOrDefaultAsync(ct);
            recommendedCategory = issue.CategoryId;
            recommendation = $"{issue.Category} تتصدر البلاغات ({issue.Count}). مقالة في قاعدة المعرفة عنها تقلّل البلاغات المتكررة"
                             + (draftId is null ? "." : " — مسودة جاهزة لمراجعتك واعتمادك.");
            break;
        }
        return new TopIssues(from, items, recommendation, recommendedCategory, draftId);
    }

    private static AttentionItem ToAttention(OpenRow r, DateTime now, int warningPercent)
    {
        var t = r.Ticket;
        var sla = TicketSla.Snapshot(t, now);
        var reasons = new List<AttentionReason>();
        if (r.EscalatedToManager) reasons.Add(AttentionReason.EscalatedToManager);
        if (sla.ResponseBreached || sla.ResolutionBreached) reasons.Add(AttentionReason.Breached);
        if (r.Priority.Level == 1) reasons.Add(AttentionReason.Critical);

        // "تنبيه استباقي": running out of time (last part of the window) but not late yet.
        if (!reasons.Contains(AttentionReason.Breached) && !sla.IsPaused)
        {
            var resolutionWindow = TimeSpan.FromMinutes(r.Priority.ResolutionMinutes);
            var responseWindow = TimeSpan.FromMinutes(r.Priority.FirstResponseMinutes);
            var factor = (100 - warningPercent) / 100.0;
            if (sla.ResolutionRemaining <= resolutionWindow * factor || sla.ResponseRemaining <= responseWindow * factor)
                reasons.Add(AttentionReason.AtRisk);
        }

        return new AttentionItem(t.Id, t.TicketNumber, t.Title,
            new PriorityRef(r.Priority.Id, r.Priority.Code, r.Priority.Name, r.Priority.Level),
            r.OwnerName, r.HandledBy, reasons,
            sla.ResolutionRemaining is { } rem ? (int)Math.Floor(rem.TotalMinutes) : null);
    }

    private sealed record OpenRow(Ticket Ticket, Priority Priority, string StatusCode, string? OwnerName, string? HandledBy,
        bool EscalatedToManager, bool WasTransferred);
}
