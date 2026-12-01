using System.Globalization;
using Microsoft.EntityFrameworkCore;
using ServiceDesk.Application.Common;
using ServiceDesk.Application.Features.Shifts;
using ServiceDesk.Application.Features.Tickets;
using ServiceDesk.Domain.Constants;
using ServiceDesk.Domain.Enums;

namespace ServiceDesk.Application.Features.Reports;

public record ReportTotals(int Received, int Resolved, int Closed, int Cancelled, int OpenNow);

public record PriorityBreakdown(string Code, string Name, int Received, int Resolved, double? CompliancePercent, double? AverageResolutionHours);

public record TechnicianPerformance(UserRef Technician, int Resolved, double? FcrPercent, double? AverageRating, int Escalated);

public record ChannelBreakdown(int Portal, int Phone);

/// <summary>Resolved tickets of the period by how they met the time: within the set time, within an extended time, or late.</summary>
public record SlaBreakdown(int OnTime, int WithinExtension, int Late);

public record AiAccuracy(double? Percent, int Decided);

public record KpiReport(
    DateTime From,
    DateTime To,
    string PeriodLabel,
    ReportTotals Totals,
    IReadOnlyList<KpiValue> Kpis,
    ChannelBreakdown Channels,
    SlaBreakdown Sla,
    IReadOnlyList<PriorityBreakdown> ByPriority,
    TopIssues TopIssues,
    IReadOnlyList<TechnicianPerformance> Technicians,
    AiAccuracy AiSuggestions,
    IReadOnlyList<string> Recommendations,
    DateTime GeneratedAt);

/// <summary>Renders the monthly report document (implemented with QuestPDF in Infrastructure).</summary>
public interface IReportRenderer
{
    byte[] RenderMonthlyPdf(KpiReport report);
}

public interface IReportService
{
    /// <summary>KPIs and breakdowns for any period (default: the current month in the center's time zone).</summary>
    Task<KpiReport> GetKpiReportAsync(DateTime? from, DateTime? to, CancellationToken ct);
    Task<KpiReport> GetMonthlyAsync(int year, int month, CancellationToken ct);
    Task<(byte[] Content, string FileName)> GetMonthlyPdfAsync(int year, int month, CancellationToken ct);
}

/// <summary>"التقارير والمؤشرات" — monthly report: KPIs, most frequent problems, and recommendations.</summary>
public class ReportService(
    IAppDbContext db,
    IKpiCalculator kpis,
    IDashboardService dashboard,
    IShiftService shifts,
    IReportRenderer renderer,
    IHiddenAccounts hidden,
    TimeProvider clock) : IReportService
{
    private static readonly CultureInfo Arabic = CultureInfo.GetCultureInfo("ar-IQ");

    public async Task<KpiReport> GetKpiReportAsync(DateTime? from, DateTime? to, CancellationToken ct)
    {
        if (from is null != to is null)
            throw RequestValidationException.For(from is null ? "from" : "to", "حدد بداية الفترة ونهايتها معاً، أو اتركهما للشهر الحالي.");
        if (from is null || to is null)
        {
            var zone = await shifts.TimeZoneAsync(ct);
            var local = TimeZoneInfo.ConvertTimeFromUtc(clock.GetUtcNow().UtcDateTime, zone);
            return await GetMonthlyAsync(local.Year, local.Month, ct);
        }
        if (to <= from) throw RequestValidationException.For("to", "نهاية الفترة يجب أن تكون بعد بدايتها.");
        if ((to.Value - from.Value).TotalDays > 400) throw RequestValidationException.For("to", "أقصى فترة للتقرير 400 يوم.");
        return await BuildAsync(from.Value, to.Value, $"{from:yyyy/MM/dd} – {to.Value.AddSeconds(-1):yyyy/MM/dd}", ct);
    }

    public async Task<KpiReport> GetMonthlyAsync(int year, int month, CancellationToken ct)
    {
        if (month is < 1 or > 12 || year is < 2020 or > 2100)
            throw RequestValidationException.For("month", "الشهر غير صحيح.");
        var zone = await shifts.TimeZoneAsync(ct);
        var startLocal = new DateTime(year, month, 1, 0, 0, 0, DateTimeKind.Unspecified);
        var from = TimeZoneInfo.ConvertTimeToUtc(startLocal, zone);
        var to = TimeZoneInfo.ConvertTimeToUtc(startLocal.AddMonths(1), zone);
        return await BuildAsync(from, to, startLocal.ToString("MMMM yyyy", Arabic), ct);
    }

    public async Task<(byte[] Content, string FileName)> GetMonthlyPdfAsync(int year, int month, CancellationToken ct)
    {
        var report = await GetMonthlyAsync(year, month, ct);
        return (renderer.RenderMonthlyPdf(report), $"service-desk-report-{year}-{month:00}.pdf");
    }

    private async Task<KpiReport> BuildAsync(DateTime from, DateTime to, string label, CancellationToken ct)
    {
        var tickets = db.Tickets.AsNoTracking();
        var created = tickets.Where(t => t.CreatedAt >= from && t.CreatedAt < to);
        var resolved = tickets.Where(t => t.ResolvedAt >= from && t.ResolvedAt < to);

        var totals = new ReportTotals(
            await created.CountAsync(ct),
            await resolved.CountAsync(ct),
            await tickets.CountAsync(t => t.ClosedAt >= from && t.ClosedAt < to && t.Status.Code == TicketStatusCodes.Closed, ct),
            await tickets.CountAsync(t => t.ClosedAt >= from && t.ClosedAt < to && t.Status.Code == TicketStatusCodes.Cancelled, ct),
            await tickets.CountAsync(t => !t.Status.IsClosed, ct));

        var sla = new SlaBreakdown(
            await resolved.CountAsync(t => !t.ResponseBreached && !t.ResolutionBreached && t.SlaExtendedMinutes == 0, ct),
            await resolved.CountAsync(t => !t.ResponseBreached && !t.ResolutionBreached && t.SlaExtendedMinutes > 0, ct),
            await resolved.CountAsync(t => t.ResponseBreached || t.ResolutionBreached, ct));

        var channels = new ChannelBreakdown(
            await created.CountAsync(t => t.Channel == TicketChannel.Portal, ct),
            await created.CountAsync(t => t.Channel == TicketChannel.Phone, ct));

        var priorities = await db.Priorities.AsNoTracking().OrderBy(p => p.Level).ToListAsync(ct);
        var byPriority = new List<PriorityBreakdown>();
        foreach (var p in priorities)
        {
            var received = await created.CountAsync(t => t.PriorityId == p.Id, ct);
            var solved = await resolved.Where(t => t.PriorityId == p.Id)
                .Select(t => new { t.CreatedAt, t.ResolvedAt, t.SlaPausedMinutes, OnTime = !t.ResponseBreached && !t.ResolutionBreached && t.SlaExtendedMinutes == 0 })
                .ToListAsync(ct);
            byPriority.Add(new PriorityBreakdown(p.Code, p.Name, received, solved.Count,
                solved.Count == 0 ? null : Math.Round(100.0 * solved.Count(s => s.OnTime) / solved.Count, 1),
                solved.Count == 0 ? null : Math.Round(solved.Average(s => (s.ResolvedAt!.Value - s.CreatedAt).TotalHours - s.SlaPausedMinutes / 60.0), 1)));
        }

        // The general manager is no technician: never a row of the team's performance.
        var gm = await hidden.IdAsync(ct);
        var techRows = await resolved.Where(t => t.OwnerId != null && t.OwnerId != gm)
            .GroupBy(t => new { t.OwnerId, t.Owner!.FullName })
            .Select(g => new
            {
                g.Key.OwnerId, g.Key.FullName,
                Resolved = g.Count(),
                FirstContact = g.Count(t => t.EscalationCount == 0 && t.ReopenCount == 0 && t.CurrentTier == 1),
                Escalated = g.Count(t => t.EscalationCount > 0),
            })
            .OrderByDescending(r => r.Resolved).Take(50)
            .ToListAsync(ct);
        var ownerIds = techRows.Select(r => r.OwnerId).ToList();
        var ratingRows = await db.TicketRatings.AsNoTracking()
            .Where(r => r.CreatedAt >= from && r.CreatedAt < to && ownerIds.Contains(r.Ticket.OwnerId))
            .GroupBy(r => r.Ticket.OwnerId)
            .Select(g => new { OwnerId = g.Key, Avg = g.Average(r => (double)r.Score) })
            .ToListAsync(ct);
        var technicians = techRows.Select(r => new TechnicianPerformance(
            new UserRef(r.OwnerId!.Value, r.FullName, null), r.Resolved,
            r.Resolved == 0 ? null : Math.Round(100.0 * r.FirstContact / r.Resolved, 1),
            ratingRows.FirstOrDefault(x => x.OwnerId == r.OwnerId)?.Avg is { } avg ? Math.Round(avg, 2) : null,
            r.Escalated)).ToList();

        var decided = db.AiSuggestions.AsNoTracking().Where(s => s.CreatedAt >= from && s.CreatedAt < to
            && (s.Outcome == AiSuggestionOutcome.Accepted || s.Outcome == AiSuggestionOutcome.Rejected));
        var decidedCount = await decided.CountAsync(ct);
        var accuracy = new AiAccuracy(decidedCount == 0 ? null
            : Math.Round(100.0 * await decided.CountAsync(s => s.Outcome == AiSuggestionOutcome.Accepted, ct) / decidedCount, 1), decidedCount);

        var kpiValues = await kpis.ComputeAsync(from, to, ct);
        var topIssues = await dashboard.TopIssuesAsync(from, to, 10, ct);

        return new KpiReport(from, to, label, totals, kpiValues, channels, sla, byPriority, topIssues, technicians, accuracy,
            Recommendations(kpiValues, topIssues, byPriority), clock.GetUtcNow().UtcDateTime);
    }

    /// <summary>Plain, rule-based recommendations from the numbers (the AI summary comes in a later phase).</summary>
    private static List<string> Recommendations(IReadOnlyList<KpiValue> kpiValues, TopIssues topIssues, List<PriorityBreakdown> byPriority)
    {
        var list = new List<string>();
        if (topIssues.Recommendation is not null) list.Add(topIssues.Recommendation);

        foreach (var k in kpiValues.Where(k => k.Met == false))
        {
            list.Add(k.Code switch
            {
                KpiCodes.PortalShare => $"نسبة التسجيل من البوابة {k.Value}% دون المستهدف ({k.Target}%): شجّعوا المستفيدين على التسجيل بأنفسهم قبل الاتصال.",
                KpiCodes.Compliance => $"الالتزام بالأزمنة {k.Value}% دون المستهدف ({k.Target}%): راجعوا توزيع الورديات والتذاكر المتأخرة.",
                KpiCodes.Fcr => $"الحل من أول تعامل {k.Value}% دون المستهدف ({k.Target}%): وسّعوا قاعدة المعرفة وصلاحيات أخصائيي الأنظمة.",
                KpiCodes.Satisfaction => $"رضا المستفيدين {k.Value} من 5 دون المستهدف ({k.Target}): راجعوا التقييمات المنخفضة وتعليقاتها.",
                KpiCodes.Stale => $"{k.Value} تذكرة بلا مالك أو بدون تحديث: يجب أن يكون العدد صفراً.",
                _ => $"{k.Title} دون المستهدف.",
            });
        }

        var worst = byPriority.Where(p => p.CompliancePercent is not null).OrderBy(p => p.CompliancePercent).FirstOrDefault();
        if (worst is { CompliancePercent: < 80 })
            list.Add($"أضعف التزام في أولوية {worst.Code} ({worst.CompliancePercent}%).");
        return list;
    }
}
