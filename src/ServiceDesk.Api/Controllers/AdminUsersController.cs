using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using P = ServiceDesk.Domain.Constants.Permissions;
using ServiceDesk.Api.Infrastructure;
using ServiceDesk.Application.Common;
using ServiceDesk.Application.Features.Access;
using ServiceDesk.Application.Features.Auth;
using ServiceDesk.Application.Features.Users;
using ServiceDesk.Domain.Constants;
using ServiceDesk.Domain.Enums;

namespace ServiceDesk.Api.Controllers;

/// <summary>"اعتماد المستفيدين" screen: external self-registrations awaiting the center manager.</summary>
[ApiController]
[Route("api/admin/registrations")]
[Authorize]
public class RegistrationsController(IUserAdminService users) : ControllerBase
{
    /// <summary>قائمة طلبات تسجيل المستفيدين</summary>
    /// <remarks>شاشة اعتماد المستفيدين: يعرض طلبات التسجيل الخارجية (المعلّقة أولاً ثم الأحدث معالجة). ممكن التصفية بالحالة status.<br/>الصلاحية: Registrations.View.</remarks>
    [HasPermission(P.Registrations.View)]
    [HttpGet]
    public Task<IReadOnlyList<RegistrationItem>> Get([FromQuery] UserStatus? status, CancellationToken ct) =>
        users.GetRegistrationsAsync(status, ct);

    /// <summary>اعتماد طلب تسجيل</summary>
    /// <remarks>يفعّل حساب المستفيد الخارجي فيقدر يسجّل دخول ويفتح بلاغات. أرسل organizationId لتحديد جهته؛ وهو إلزامي إذا كتب المتقدم اسم الجهة بيده.<br/>الصلاحية: Registrations.Approve.</remarks>
    [HasPermission(P.Registrations.Approve)]
    [HttpPost("{id:guid}/approve")]
    public async Task<IActionResult> Approve(
        Guid id, [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] ApproveRegistrationRequest? request, CancellationToken ct)
    {
        await users.ApproveRegistrationAsync(id, request, ct);
        return NoContent();
    }

    /// <summary>رفض طلب تسجيل</summary>
    /// <remarks>يرفض طلب التسجيل الخارجي مع ذكر سبب الرفض.<br/>الصلاحية: Registrations.Approve.</remarks>
    [HasPermission(P.Registrations.Approve)]
    [HttpPost("{id:guid}/reject")]
    public async Task<IActionResult> Reject(Guid id, RejectRegistrationRequest request, CancellationToken ct)
    {
        await users.RejectRegistrationAsync(id, request, ct);
        return NoContent();
    }
}

[ApiController]
[Route("api/requesters")]
[Authorize]
public class RequestersController(IUserAdminService users) : ControllerBase
{
    /// <summary>قائمة المستفيدين</summary>
    /// <remarks>لاختيار المستفيد في شاشة فتح تذكرة عن متصل: نفس قائمة المستخدمين لكن تشمل المستفيدين فقط (الداخلي والخارجي)، مع نفس البحث والتصفية وتقسيم الصفحات. لعرض المفعّلين فقط أرسل status=Active.<br/>الصلاحية: Tickets.CreateOnBehalf أو Tickets.View.</remarks>
    // Admin-shaped rows (email, last login, lockout): for user managers. The support team uses /api/directory/requesters.
    [HasPermission(P.Users.View)]
    [HttpGet]
    public Task<PagedResult<UserListItem>> Get([FromQuery] UserQuery query, CancellationToken ct) =>
        users.GetRequestersAsync(query, ct);
}

[ApiController]
[Route("api/admin/users")]
[Authorize]
public class UsersController(IUserAdminService users, IAccessAdminService accessAdmin) : ControllerBase
{
    /// <summary>قائمة المستخدمين</summary>
    /// <remarks>يعرض المستخدمين مع بحث وتصفية (الدور، الحالة، الوحدة...) وتقسيم صفحات.<br/>الصلاحية: Users.View.</remarks>
    [HasPermission(P.Users.View)]
    [HttpGet]
    public Task<PagedResult<UserListItem>> Get([FromQuery] UserQuery query, CancellationToken ct) =>
        users.GetUsersAsync(query, ct);

    /// <summary>تفاصيل مستخدم</summary>
    /// <remarks>يرجع الملف الكامل لمستخدم واحد حسب المعرّف.<br/>الصلاحية: Users.View.</remarks>
    [HasPermission(P.Users.View)]
    [HttpGet("{id:guid}")]
    public Task<UserProfile> GetById(Guid id, CancellationToken ct) => users.GetUserAsync(id, ct);

    /// <summary>إنشاء مستخدم</summary>
    /// <remarks>ينشئ حساب جديد (موظف أو مستفيد) ويحدد دوره ووحدته (أو جهته للمستفيد الخارجي) وكلمة مروره الأولية.<br/>الصلاحية: Users.Create.</remarks>
    [HasPermission(P.Users.Create)]
    [HttpPost]
    public async Task<ActionResult<UserProfile>> Create(CreateUserRequest request, CancellationToken ct)
    {
        var user = await users.CreateUserAsync(request, ct);
        return CreatedAtAction(nameof(GetById), new { id = user.Id }, user);
    }

    /// <summary>تعديل مستخدم</summary>
    /// <remarks>يعدّل بيانات المستخدم وأدواره وحالته (تفعيل / تعطيل).<br/>الصلاحية: Users.Edit.</remarks>
    [HasPermission(P.Users.Edit)]
    [HttpPut("{id:guid}")]
    public Task<UserProfile> Update(Guid id, UpdateUserRequest request, CancellationToken ct) =>
        users.UpdateUserAsync(id, request, ct);

    /// <summary>إعادة تعيين كلمة مرور مستخدم</summary>
    /// <remarks>مدير النظام يضع كلمة مرور جديدة للمستخدم (مثلاً لما ينساها).<br/>الصلاحية: Users.ResetPassword.</remarks>
    [HasPermission(P.Users.ResetPassword)]
    [HttpPost("{id:guid}/reset-password")]
    public async Task<IActionResult> ResetPassword(Guid id, ResetPasswordRequest request, CancellationToken ct)
    {
        await users.ResetPasswordAsync(id, request, ct);
        return NoContent();
    }

    /// <summary>فك قفل حساب</summary>
    /// <remarks>يفك قفل الحساب اللي انقفل بسبب كثرة محاولات الدخول الفاشلة.<br/>الصلاحية: Users.Unlock.</remarks>
    [HasPermission(P.Users.Unlock)]
    [HttpPost("{id:guid}/unlock")]
    public async Task<IActionResult> Unlock(Guid id, CancellationToken ct)
    {
        await users.UnlockAsync(id, ct);
        return NoContent();
    }

    /// <summary>تفعيل حساب</summary>
    /// <remarks>يعيد الحساب الموقوف إلى «نشط» فيستطيع الدخول.<br/>الصلاحية: Users.Disable (تفعيل وإيقاف الحسابات).</remarks>
    [HasPermission(P.Users.Disable)]
    [HttpPost("{id:guid}/enable")]
    public Task<UserProfile> Enable(Guid id, CancellationToken ct) => users.SetActiveAsync(id, true, ct);

    /// <summary>إيقاف حساب</summary>
    /// <remarks>يوقف الحساب فوراً: تنتهي جلساته ولا يستطيع الدخول حتى يُفعَّل. لا يُوقَف حسابك أنت ولا حساب مدير النظام الأساسي.<br/>الصلاحية: Users.Disable (تفعيل وإيقاف الحسابات).</remarks>
    [HasPermission(P.Users.Disable)]
    [HttpPost("{id:guid}/disable")]
    public Task<UserProfile> Disable(Guid id, CancellationToken ct) => users.SetActiveAsync(id, false, ct);

    /// <summary>صلاحيات المستخدم</summary>
    /// <remarks>مقارنة صلاحيات المستخدم بصلاحيات دوره: لكل صلاحية هل هي في الدور (inRole)، والاستثناء الفردي (override: Grant / Deny)، والنتيجة (effective)،
    /// مع نطاق البيانات (الدور، المخصص، الفعلي).<br/>الصلاحية: Users.View (ضمن نطاق البيانات).</remarks>
    [HasPermission(P.Users.View)]
    [HttpGet("{id:guid}/permissions")]
    public Task<UserPermissionsDto> GetPermissions(Guid id, CancellationToken ct) => accessAdmin.GetUserPermissionsAsync(id, ct);

    /// <summary>تخصيص صلاحيات المستخدم</summary>
    /// <remarks>يستبدل الاستثناءات الفردية: منح صلاحية إضافية (Grant) أو سحب صلاحية من دوره (Deny، والسحب يغلب)، ونطاق البيانات المخصص (null = نطاق الدور).
    /// لا يمكنك تعديل صلاحياتك بنفسك، ولا مستخدماً برتبتك أو أعلى، ولا منح أو سحب صلاحية لا تملكها، ولا نطاقاً أوسع من نطاقك؛ الصلاحيات الحساسة لمدير النظام فقط.
    /// يسري التغيير من الطلب التالي للمستخدم.<br/>الصلاحية: Users.ManagePermissions.</remarks>
    [HasPermission(P.Users.ManagePermissions)]
    [HttpPut("{id:guid}/permissions")]
    public Task<UserPermissionsDto> SetPermissions(Guid id, SetUserPermissionsRequest request, CancellationToken ct) =>
        accessAdmin.SetUserPermissionsAsync(id, request, ct);
}
