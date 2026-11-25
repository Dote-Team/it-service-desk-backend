using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using P = ServiceDesk.Domain.Constants.Permissions;
using ServiceDesk.Api.Infrastructure;
using ServiceDesk.Application.Common;
using ServiceDesk.Application.Features.Users;
using ServiceDesk.Domain.Constants;

namespace ServiceDesk.Api.Controllers;

/// <summary>
/// User pickers for the work screens. Each list is opened to the roles that perform the matching action and
/// returns only the people that action accepts; /api/admin/users stays for account administration.
/// </summary>
[ApiController]
[Route("api/directory")]
[Authorize]
public class DirectoryController(IUserDirectoryService directory) : ControllerBase
{
    /// <summary>اختيار المستفيد (فتح بلاغ عن متصل)</summary>
    /// <remarks>كل الحسابات المفعّلة (موظفون ومستفيدون)، لأن أي مستخدم مفعّل يقدر يكون صاحب البلاغ. البحث بالاسم أو اسم المستخدم أو البريد أو الهاتف، والتصفية بالوحدة unitId. يُستخدم أيضاً لفلتر requesterId بلوحة البلاغات.<br/>الصلاحية: Tickets.CreateOnBehalf أو Tickets.View.</remarks>
    [HasPermission(P.Tickets.CreateOnBehalf, P.Tickets.View)]
    [HttpGet("requesters")]
    public Task<PagedResult<DirectoryUser>> Requesters([FromQuery] DirectoryQuery query, CancellationToken ct) =>
        directory.RequestersAsync(query, ct);

    /// <summary>اختيار فني (تكليف / تصعيد / تسليم)</summary>
    /// <remarks>الفريق المنفّذ المفعّل: كل من يملك صلاحية معالجة البلاغات (مستخدمو الوحدات ومسؤولوها ومدير المركز ومدير النظام). نفس القائمة التي يقبلها التكليف assigneeId والتصعيد toUserId وتسليم الوردية toUserId. أرسل excludeSelf=true بشاشة التصعيد والتسليم. التصفية بالدور role والوحدة unitId.<br/>الصلاحية: Tickets.View أو Shifts.View أو Handovers.Submit.</remarks>
    [HasPermission(P.Tickets.View, P.Shifts.View, P.Handovers.Submit)]
    [HttpGet("agents")]
    public Task<PagedResult<DirectoryUser>> Agents([FromQuery] DirectoryQuery query, CancellationToken ct) =>
        directory.AgentsAsync(query, ct);

    /// <summary>اختيار الفني الميداني</summary>
    /// <remarks>الفنيون الميدانيون المفعّلون: لجدولة زيارة ميدانية technicianId ولفلتر شاشة الزيارات.<br/>الصلاحية: FieldVisits.View أو FieldVisits.Schedule.</remarks>
    [HasPermission(P.FieldVisits.View, P.FieldVisits.Schedule)]
    [HttpGet("field-techs")]
    public Task<PagedResult<DirectoryUser>> FieldTechs([FromQuery] DirectoryQuery query, CancellationToken ct) =>
        directory.FieldTechsAsync(query, ct);

    /// <summary>اختيار أعضاء الوردية</summary>
    /// <remarks>فريق الدعم المفعّل الذي يوضع بالورديات (أخصائي الأنظمة، الفني الميداني، المشرف، مدير المركز) لشاشة PUT /api/shifts/schedule.<br/>الصلاحية: Shifts.ManageSchedule أو Shifts.AssignSupervisor.</remarks>
    [HasPermission(P.Shifts.ManageSchedule, P.Shifts.AssignSupervisor)]
    [HttpGet("shift-staff")]
    public Task<PagedResult<DirectoryUser>> ShiftStaff([FromQuery] DirectoryQuery query, CancellationToken ct) =>
        directory.ShiftStaffAsync(query, ct);

    /// <summary>كل المستخدمين (فلاتر الإدارة)</summary>
    /// <remarks>كل الحسابات بأي حالة (ممكن التصفية بـ status) لفلاتر الإدارة مثل سجل التدقيق userId. لا يتضمن بيانات الحساب (آخر دخول، القفل) — هذه بـ /api/admin/users لمدير النظام.<br/>الصلاحية: Users.View أو AuditLogs.View.</remarks>
    [HasPermission(P.Users.View, P.AuditLogs.View)]
    [HttpGet("users")]
    public Task<PagedResult<DirectoryUser>> Users([FromQuery] DirectoryQuery query, CancellationToken ct) =>
        directory.AllAsync(query, ct);
}
