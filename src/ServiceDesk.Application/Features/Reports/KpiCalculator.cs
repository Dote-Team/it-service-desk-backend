using Microsoft.EntityFrameworkCore;
using ServiceDesk.Application.Common;
using ServiceDesk.Domain.Constants;
using ServiceDesk.Domain.Enums;

namespace ServiceDesk.Application.Features.Reports;

public enum KpiDirection { AtLeast, AtMost }

/// <param name="Value">Null when there is no data in the period (e.g. no ratings yet).</param>
/// <param name="Met">Null when <paramref name="Value"/> is null.</param>
/// <param name="Sample">How many tickets / ratings the value is based on.</param>
public record KpiValue(string Code, string Title, double? Value, double Target, string Unit, KpiDirection Direction, bool? Met, int Sample);

public static class KpiCodes
{
    public const string PortalShare = "portal_share";
    public const string Compliance = "sla_compliance";
    public const string Fcr = "fcr";
    public const string Satisfaction = "satisfaction";
    public const string Stale = "stale_tickets";
}

public interface IKpiCalculator
{
    /// <summary>The four period KPIs plus the live "tickets without owner or update" counter.</summary>
    Task<IReadOnlyList<KpiValue>> ComputeAsync(DateTime from, DateTime to, CancellationToken ct);

    /// <summary>Open tickets with no owner past the Tier 1 window, or untouched past Tickets.StaleAfterMinutes.</summary>
    IQueryable<Domain.Entities.Ticket> StaleTickets(DateTime now, int unownedMinutes, int staleMinutes);
}

/// <summary>
/// One definition of every KPI, used by the live dashboard, the KPI report and the monthly PDF:
/// <list type="bullet">
/// <item>Portal share — tickets created in the period that requesters submitted themselves.</item>
/// <item>SLA compliance — tickets resolved in the period with neither the response nor the resolution late, and without
/// an extension (those solved within an extended time are reported separately: SlaBreakdown.WithinExtension).</item>
/// <item>FCR — tickets resolved in the period by Tier 1 with no escalation, transfer, field visit or reopen.</item>
/// <item>Satisfaction — average 1–5 rating given in the period.</item>
/// <item>Stale — open tickets right now with no owner or no recent activity (target 0).</item>
/// </list>
/// </summary>
public class KpiCalculator(IAppDbContext db, ISettingsProvider settings, TimeProvider clock) : IKpiCalculator
{
    public async Task<IReadOnlyList<KpiValue>> ComputeAsync(DateTime from, DateTime to, CancellationToken ct)
    {
        var created = db.Tickets.AsNoTracking().Where(t => t.CreatedAt >= from && t.CreatedAt < to);
        var createdCount = await created.CountAsync(ct);
        var portalCount = await created.CountAsync(t => t.Channel == TicketChannel.Portal, ct);

        var resolved = db.Tickets.AsNoTracking().Where(t => t.ResolvedAt >= from && t.ResolvedAt < to);
        var resolvedCount = await resolved.CountAsync(ct);
        var onTime = await resolved.CountAsync(t => !t.ResponseBreached && !t.ResolutionBreached && t.SlaExtendedMinutes == 0, ct);
        var firstContact = await resolved.CountAsync(t =>
            t.CurrentTier == 1 && t.EscalationCount == 0 && t.ReopenCount == 0
            && !db.TicketUpdates.Any(u => u.TicketId == t.Id && u.NewStatus != null && u.NewStatus.Code == TicketStatusCodes.Transferred)
            && !db.FieldVisits.Any(v => v.TicketId == t.Id && v.Status != FieldVisitStatus.Cancelled), ct);

        var ratings = db.TicketRatings.AsNoTracking().Where(r => r.CreatedAt >= from && r.CreatedAt < to);
        var ratingCount = await ratings.CountAsync(ct);
        double? satisfaction = ratingCount == 0 ? null : Math.Round(await ratings.AverageAsync(r => (double)r.Score, ct), 2);

        var now = clock.GetUtcNow().UtcDateTime;
        var stale = await StaleTickets(now,
                await settings.GetIntAsync(SettingKeys.Tier1MaxMinutes, 15, ct),
                await settings.GetIntAsync(SettingKeys.StaleAfterMinutes, 120, ct))
            .CountAsync(ct);

        return
        [
            // "البلاغات المسجّلة عبر النظام — 100%": the requester registers the ticket in the portal before calling
            // (slide 3: "المستفيد يسجّل بلاغه بنفسه قبل أن يتصل"); tickets an agent opens for a caller count against it.
            Percent(KpiCodes.PortalShare, "البلاغات المسجّلة عبر النظام", portalCount, createdCount,
                await settings.GetIntAsync(SettingKeys.PortalShareTarget, 100, ct)),
            Percent(KpiCodes.Compliance, "الالتزام بأزمنة الرد والحل", onTime, resolvedCount,
                await settings.GetIntAsync(SettingKeys.ComplianceTarget, 90, ct)),
            Percent(KpiCodes.Fcr, "الحل من أول تعامل (FCR)", firstContact, resolvedCount,
                await settings.GetIntAsync(SettingKeys.FcrTarget, 60, ct)),
            Build(KpiCodes.Satisfaction, "رضا المستفيدين بعد الإغلاق", satisfaction,
                await settings.GetIntAsync(SettingKeys.SatisfactionTarget, 4, ct), "/5", KpiDirection.AtLeast, ratingCount),
            Build(KpiCodes.Stale, "تذاكر بلا مالك أو بدون تحديث", stale, 0, "count", KpiDirection.AtMost, stale),
        ];
    }

    public IQueryable<Domain.Entities.Ticket> StaleTickets(DateTime now, int unownedMinutes, int staleMinutes)
    {
        var unownedBefore = now.AddMinutes(-unownedMinutes);
        var idleBefore = now.AddMinutes(-staleMinutes);
        return db.Tickets.AsNoTracking().Where(t => !t.Status.IsClosed
            && ((t.OwnerId == null && t.CreatedAt < unownedBefore)
                || (t.SlaPausedAt == null && t.LastActivityAt < idleBefore)));
    }

    private static KpiValue Percent(string code, string title, int part, int total, double target) =>
        Build(code, title, total == 0 ? null : Math.Round(100.0 * part / total, 1), target, "%", KpiDirection.AtLeast, total);

    private static KpiValue Build(string code, string title, double? value, double target, string unit, KpiDirection direction, int sample) =>
        new(code, title, value, target, unit, direction,
            value is null ? null : direction == KpiDirection.AtLeast ? value >= target : value <= target,
            sample);
}
