using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using P = ServiceDesk.Domain.Constants.Permissions;
using ServiceDesk.Api.Infrastructure;
using ServiceDesk.Application.Common;
using ServiceDesk.Application.Features.Handovers;
using ServiceDesk.Application.Features.Lookups;
using ServiceDesk.Application.Features.Shifts;
using ServiceDesk.Application.Features.Users;
using ServiceDesk.Domain.Constants;

namespace ServiceDesk.Api.Controllers;

/// <summary>24/7 shifts: definitions, the current shift, the day board and the schedule.</summary>
[ApiController]
[Route("api/shifts")]
[Authorize]
public class ShiftsController(IShiftService shifts, ILookupService lookups, IUserAdminService users) : ControllerBase
{
    /// <summary>تعريفات الورديات</summary>
    /// <remarks>الورديات (الصباحية / المسائية / الليلية) وأوقاتها.<br/>الصلاحية: Shifts.View.</remarks>
    [HasPermission(P.Shifts.View)]
    [HttpGet]
    public Task<IReadOnlyList<ShiftDto>> Get(CancellationToken ct) => lookups.GetShiftsAsync(ct);

    /// <summary>الوردية الحالية</summary>
    /// <remarks>الوردية الشغالة الآن والوردية التالية مع أعضائها (رأس واجهة الفريق).<br/>الصلاحية: Shifts.View.</remarks>
    [HasPermission(P.Shifts.View)]
    [HttpGet("current")]
    public Task<CurrentShiftDto> Current(CancellationToken ct) => shifts.GetCurrentAsync(ct);

    /// <summary>ورديات اليوم</summary>
    /// <remarks>كل ورديات يوم عمل (الافتراضي اليوم الحالي) مع حالة التسليم - لوحة المدير.<br/>الصلاحية: Shifts.View.</remarks>
    [HasPermission(P.Shifts.View)]
    [HttpGet("day")]
    public Task<IReadOnlyList<ShiftDayItem>> Day([FromQuery] DateOnly? date, CancellationToken ct) => shifts.GetDayAsync(date, ct);

    /// <summary>جدول الورديات</summary>
    /// <remarks>الجدول بين تاريخين (شامل، بحد أقصى 62 يوم).<br/>الصلاحية: Shifts.View.</remarks>
    [HasPermission(P.Shifts.View)]
    [HttpGet("schedule")]
    public Task<IReadOnlyList<ShiftSlotDto>> Schedule([FromQuery] DateOnly? from, [FromQuery] DateOnly? to, CancellationToken ct) =>
        shifts.GetScheduleAsync(from, to, ct);

    /// <summary>الموظفون المتاحون للورديات</summary>
    /// <remarks>لاختيار أعضاء الوردية ومشرفها: فريق الدعم (من يملك صلاحية معالجة البلاغات)، مع نفس بحث وتصفية وصفحات قائمة المستخدمين. لعرض المفعّلين فقط أرسل status=Active.<br/>الصلاحية: Shifts.ManageSchedule أو Shifts.AssignSupervisor.</remarks>
    [HasPermission(P.Shifts.ManageSchedule, P.Shifts.AssignSupervisor)]
    [HttpGet("staff")]
    public Task<PagedResult<UserListItem>> Staff([FromQuery] UserQuery query, CancellationToken ct) =>
        users.GetSupportStaffAsync(query, ct);

    /// <summary>تحديد أعضاء وردية</summary>
    /// <remarks>يحدد منو يشتغل بوردية معينة بتاريخ معيّن (يستبدل الأعضاء الحاليين).<br/>الصلاحية: Shifts.ManageSchedule.</remarks>
    [HasPermission(P.Shifts.ManageSchedule)]
    [HttpPut("schedule")]
    public Task<ShiftSlotDto> SetMembers(SetShiftMembersRequest request, CancellationToken ct) => shifts.SetMembersAsync(request, ct);

    /// <summary>استدعاء الاحتياط</summary>
    /// <remarks>يرسل إشعار لأعضاء الاحتياط بالوردية الحالية (يُستدعى خلال 30 دقيقة) ويرجع عدد اللي انشعروا.<br/>الصلاحية: مشرف الوردية الحالية، أو Shifts.CallStandby.</remarks>
    [HttpPost("standby/call")]
    public async Task<object> CallStandby(CallStandbyRequest request, CancellationToken ct) =>
        new { notified = await shifts.CallStandbyAsync(request, ct) };

    /// <summary>تعيين مشرف الوردية</summary>
    /// <remarks>يعيّن مشرفاً لوردية بتاريخ معيّن أو يغيّره (userId) أو يلغيه (userId = null). الإشراف تكليف على الوردية وليس دوراً:
    /// يعطي المشرف اعتماد تسليمات ورديته واستدعاء احتياطها وتنبيهات SLA للتذاكر غير المملوكة خلالها فقط، دون أي صلاحية عامة.
    /// كل تغيير يُحفظ في السجل.<br/>الصلاحية: Shifts.AssignSupervisor.</remarks>
    [HasPermission(P.Shifts.AssignSupervisor)]
    [HttpPut("schedule/supervisor")]
    public Task<ShiftSlotDto> SetSupervisor(SetShiftSupervisorRequest request, CancellationToken ct) =>
        shifts.SetSupervisorAsync(request, ct);

    /// <summary>سجل مشرفي الورديات</summary>
    /// <remarks>كل تعيينات المشرفين وتغييراتها بين تاريخين (to اختياري، بحد أقصى 62 يوماً): من عيّن ومتى، ومن أنهى ومتى.<br/>الصلاحية: Shifts.View.</remarks>
    [HasPermission(P.Shifts.View)]
    [HttpGet("supervisors/history")]
    public Task<IReadOnlyList<ShiftSupervisorHistoryItem>> SupervisorHistory([FromQuery] DateOnly? from, [FromQuery] DateOnly? to, CancellationToken ct) =>
        shifts.GetSupervisorHistoryAsync(from, to, ct);
}

/// <summary>"تسليم الوردية": draft → submit → successor receives → supervisor approves (report generated).</summary>
[ApiController]
[Route("api/handovers")]
[Authorize]
public class HandoversController(IHandoverService handovers) : ControllerBase
{
    /// <summary>مسودة تسليم الوردية</summary>
    /// <remarks>تسليم معبّأ مسبقاً لورديتي الحالية: الإحصائيات، كل البلاغات المفتوحة اللي عندي، والمستلمين المحتملين.<br/>الصلاحية: Handovers.Submit.</remarks>
    [HasPermission(P.Handovers.Submit)]
    [HttpGet("draft")]
    public Task<HandoverDraft> Draft(CancellationToken ct) => handovers.GetDraftAsync(ct);

    /// <summary>إرسال تسليم الوردية</summary>
    /// <remarks>يرسل التسليم للموظف المستلم بالوردية التالية.<br/>الصلاحية: Handovers.Submit.</remarks>
    [HasPermission(P.Handovers.Submit)]
    [HttpPost]
    public async Task<ActionResult<HandoverDto>> Submit(SubmitHandoverRequest request, CancellationToken ct) =>
        StatusCode(StatusCodes.Status201Created, await handovers.SubmitAsync(request, ct));

    /// <summary>قائمة التسليمات</summary>
    /// <remarks>التسليمات مع تصفية (التاريخ، الحالة...).<br/>الصلاحية: Handovers.View.</remarks>
    [HasPermission(P.Handovers.View)]
    [HttpGet]
    public Task<IReadOnlyList<HandoverDto>> List([FromQuery] HandoverQuery query, CancellationToken ct) => handovers.ListAsync(query, ct);

    /// <summary>تفاصيل تسليم</summary>
    /// <remarks>يرجع تسليم وردية واحد.<br/>الصلاحية: Handovers.View.</remarks>
    [HasPermission(P.Handovers.View)]
    [HttpGet("{id:guid}")]
    public Task<HandoverDto> Get(Guid id, CancellationToken ct) => handovers.GetAsync(id, ct);

    /// <summary>استلام الوردية</summary>
    /// <remarks>الموظف المستلم يأكد الاستلام؛ ملكية البلاغات المفتوحة تنتقل له.<br/>الصلاحية: Handovers.Receive.</remarks>
    [HasPermission(P.Handovers.Receive)]
    [HttpPost("{id:guid}/receive")]
    public Task<HandoverDto> Receive(Guid id, CancellationToken ct) => handovers.ReceiveAsync(id, ct);

    /// <summary>اعتماد التسليم</summary>
    /// <remarks>مشرف الوردية يعتمد التسليم فيتولّد تقرير نهاية الوردية.<br/>الصلاحية: مشرف تلك الوردية، أو Handovers.Approve.</remarks>
    [HttpPost("{id:guid}/approve")]
    public Task<HandoverDto> Approve(Guid id, CancellationToken ct) => handovers.ApproveAsync(id, ct);

    /// <summary>تقرير نهاية الوردية</summary>
    /// <remarks>متاح بعد اعتماد التسليم.<br/>الصلاحية: Handovers.View.</remarks>
    [HasPermission(P.Handovers.View)]
    [HttpGet("{id:guid}/report")]
    public Task<ShiftReport> Report(Guid id, CancellationToken ct) => handovers.GetReportAsync(id, ct);
}
