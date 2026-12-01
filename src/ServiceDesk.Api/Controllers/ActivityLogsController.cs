using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using ServiceDesk.Api.Infrastructure;
using ServiceDesk.Api.Infrastructure.Activity;
using ServiceDesk.Application.Common;
using ServiceDesk.Application.Features.Audit;
using P = ServiceDesk.Domain.Constants.Permissions;

namespace ServiceDesk.Api.Controllers;

/// <summary>"سجل النشاط": every operation the people using the system performed.</summary>
[ApiController]
[Route("api/admin/activity-logs")]
[Authorize]
public class ActivityLogsController(IActivityLogService activity) : ControllerBase
{
    private const int MaxExportRows = 50_000;

    /// <summary>سجل النشاط</summary>
    /// <remarks>كل عملية: من (الاسم، الدور)، متى، من أين (IP)، ماذا (الوصف والسجل المستهدف)، النتيجة والمدة. تصفية بالفترة
    /// والمستخدم والمجال والعملية والنتيجة (نجاح/فشل) ونوعها (تعديل/عرض) والسجل، وبحث نصي.
    /// <br/>الصلاحية: ActivityLogs.View. نشاط المدير العام مخفي عن غيره، وعمليات الحسابات والصلاحيات والدخول لمن يدير المستخدمين أو الأدوار.</remarks>
    [HasPermission(P.ActivityLogs.View)]
    [HttpGet]
    public Task<PagedResult<ActivityLogItem>> Search([FromQuery] ActivityLogQuery query, CancellationToken ct) =>
        activity.SearchAsync(query, ct);

    /// <summary>تفاصيل عملية</summary>
    /// <remarks>المسار، البيانات المرسلة (كلمات المرور والمفاتيح محجوبة)، المتصفح، رسالة الخطأ، ومعرّف التتبع.
    /// <br/>الصلاحية: ActivityLogs.View.</remarks>
    [HasPermission(P.ActivityLogs.View)]
    [HttpGet("{id:long}")]
    public Task<ActivityLogDetail> Get(long id, CancellationToken ct) => activity.GetAsync(id, ct);

    /// <summary>تصدير سجل النشاط (CSV)</summary>
    /// <remarks>نفس التصفية، حتى 50,000 عملية، بترميز UTF-8 يفتحه Excel مباشرة.<br/>الصلاحية: ActivityLogs.View.</remarks>
    [HasPermission(P.ActivityLogs.View)]
    [HttpGet("export.csv")]
    public async Task<IActionResult> Export([FromQuery] ActivityLogQuery query, CancellationToken ct)
    {
        var rows = await activity.ExportAsync(query, MaxExportRows, ct);
        var csv = new StringBuilder();
        csv.AppendLine("الوقت (UTC),المستخدم,الحساب,الدور,المجال,العملية,النوع,السجل,رقم السجل,النتيجة,رمز الخطأ,رسالة الخطأ,المدة (ملي ثانية),IP,المسار,البيانات,معرّف التتبع");
        foreach (var r in rows)
        {
            csv.AppendJoin(',', new[]
            {
                r.OccurredAt.ToString("yyyy-MM-dd HH:mm:ss"), r.FullName, r.UserName, r.Role,
                ActivityCatalog.CategoryNames.GetValueOrDefault(r.Category, r.Category), r.Description, r.IsWrite ? "تعديل" : "عرض",
                r.EntityType, r.EntityId, r.Succeeded ? "نجاح" : $"فشل ({r.StatusCode})", r.ErrorCode, r.ErrorMessage,
                r.DurationMs.ToString(), r.IpAddress, $"{r.Method} {r.Path}{r.Query}", r.RequestBody, r.TraceId,
            }.Select(Csv));
            csv.AppendLine();
        }
        // BOM so Excel reads the Arabic text as UTF-8.
        var bytes = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(csv.ToString())).ToArray();
        return File(bytes, "text/csv; charset=utf-8", $"activity-log-{DateTime.UtcNow:yyyyMMdd-HHmm}.csv");
    }

    /// <summary>Quoted, with formula prefixes neutralised (a cell starting with = + - @ is not run by Excel).</summary>
    private static string Csv(string? value)
    {
        if (string.IsNullOrEmpty(value)) return "";
        if (value[0] is '=' or '+' or '-' or '@') value = "'" + value;
        return "\"" + value.Replace("\"", "\"\"").Replace("\r", " ").Replace("\n", " ") + "\"";
    }
}
