using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using P = ServiceDesk.Domain.Constants.Permissions;
using ServiceDesk.Api.Infrastructure;
using ServiceDesk.Application.Common;
using ServiceDesk.Application.Features.Audit;
using ServiceDesk.Application.Features.Reports;
using ServiceDesk.Domain.Constants;

namespace ServiceDesk.Api.Controllers;

/// <summary>"لوحة المتابعة الحية" — refresh it whenever the SignalR "ticketChanged" event arrives.</summary>
[ApiController]
[Route("api/dashboard")]
[Authorize]
public class DashboardController(IDashboardService dashboard) : ControllerBase
{
    /// <summary>لوحة المتابعة الحية</summary>
    /// <remarks>العدادات، المؤشرات مقابل الأهداف (آخر kpiDays يوم، الافتراضي 90)، (يحتاجك الآن)، وأكثر المشاكل تكراراً. الواجهة تعيد طلبها عند وصول حدث ticketChanged من SignalR.<br/>الصلاحية: Reports.Dashboard.</remarks>
    [HasPermission(P.Reports.Dashboard)]
    [HttpGet("live")]
    public Task<LiveDashboard> Live([FromQuery] int kpiDays = 90, CancellationToken ct = default) => dashboard.GetLiveAsync(kpiDays, ct);
}

/// <summary>"التقارير والمؤشرات"</summary>
[ApiController]
[Route("api/reports")]
[Authorize]
public class ReportsController(IReportService reports) : ControllerBase
{
    /// <summary>تقرير المؤشرات لفترة</summary>
    /// <remarks>مؤشرات الأداء لفترة from/to (UTC). بدون تواريخ = الشهر الحالي. يقابل خيارات (هذا الشهر / آخر 90 يوماً / فترة مخصصة).<br/>الصلاحية: Reports.View.</remarks>
    [HasPermission(P.Reports.View)]
    [HttpGet("kpis")]
    public Task<KpiReport> Kpis([FromQuery] DateTime? from, [FromQuery] DateTime? to, CancellationToken ct) =>
        reports.GetKpiReportAsync(from, to, ct);

    /// <summary>التقرير الشهري</summary>
    /// <remarks>مؤشرات الأداء لشهر محدد (year, month).<br/>الصلاحية: Reports.View.</remarks>
    [HasPermission(P.Reports.View)]
    [HttpGet("monthly")]
    public Task<KpiReport> Monthly([FromQuery] int year, [FromQuery] int month, CancellationToken ct) =>
        reports.GetMonthlyAsync(year, month, ct);

    /// <summary>التقرير الشهري PDF</summary>
    /// <remarks>ينزّل التقرير الشهري كملف PDF عربي (من اليمين لليسار).<br/>الصلاحية: Reports.Export.</remarks>
    [HasPermission(P.Reports.Export)]
    [HttpGet("monthly.pdf")]
    public async Task<IActionResult> MonthlyPdf([FromQuery] int year, [FromQuery] int month, CancellationToken ct)
    {
        var (content, fileName) = await reports.GetMonthlyPdfAsync(year, month, ct);
        return File(content, "application/pdf", fileName);
    }
}

/// <summary>Who changed what and when (accounts, roles, settings, reference data, ticket ownership/status/priority).</summary>
[ApiController]
[Route("api/admin/audit-logs")]
[Authorize]
public class AuditLogsController(IAuditService audit) : ControllerBase
{
    /// <summary>سجل التدقيق</summary>
    /// <remarks>منو غيّر شنو ومتى: الحسابات، الأدوار، الإعدادات، البيانات المرجعية، ومالك / حالة / أولوية البلاغ. مع بحث وتصفية.<br/>الصلاحية: AuditLogs.View.</remarks>
    [HasPermission(P.AuditLogs.View)]
    [HttpGet]
    public Task<PagedResult<AuditLogDto>> Search([FromQuery] AuditQuery query, CancellationToken ct) => audit.SearchAsync(query, ct);
}
