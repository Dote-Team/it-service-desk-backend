using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using P = ServiceDesk.Domain.Constants.Permissions;
using ServiceDesk.Api.Infrastructure;
using ServiceDesk.Application.Features.Lookups;
using ServiceDesk.Domain.Constants;

namespace ServiceDesk.Api.Controllers;

// Reads are open to any signed-in user (forms and filters need them); writes are admin-only.

[ApiController]
[Route("api/priorities")]
[Authorize]
public class PrioritiesController(ILookupService lookups) : ControllerBase
{
    /// <summary>قائمة الأولويات</summary>
    /// <remarks>الأولويات (P1..P4) مع أوقات الاستجابة والحل (SLA).<br/>الصلاحية: أي مستخدم مسجّل الدخول.</remarks>
    [HttpGet]
    public Task<IReadOnlyList<PriorityDto>> Get(CancellationToken ct) => lookups.GetPrioritiesAsync(ct);

    /// <summary>تعديل أولوية</summary>
    /// <remarks>يعدّل اسم الأولوية أو أوقات الـ SLA الخاصة بها.<br/>الصلاحية: Priorities.Manage.</remarks>
    [HasPermission(P.Lookups.Priorities)]
    [HttpPut("{id:guid}")]
    public Task<PriorityDto> Update(Guid id, UpdatePriorityRequest request, CancellationToken ct) =>
        lookups.UpdatePriorityAsync(id, request, ct);
}

[ApiController]
[Route("api/ticket-statuses")]
[Authorize]
public class TicketStatusesController(ILookupService lookups) : ControllerBase
{
    /// <summary>قائمة حالات البلاغ</summary>
    /// <remarks>حالات البلاغ (جديد، قيد التنفيذ، بانتظار المستفيد، محلول، مغلق...).<br/>الصلاحية: أي مستخدم مسجّل الدخول.</remarks>
    [HttpGet]
    public Task<IReadOnlyList<TicketStatusDto>> Get(CancellationToken ct) => lookups.GetTicketStatusesAsync(ct);

    /// <summary>تعديل حالة بلاغ</summary>
    /// <remarks>يعدّل اسم العرض أو اللون للحالة.<br/>الصلاحية: TicketStatuses.Manage.</remarks>
    [HasPermission(P.Lookups.TicketStatuses)]
    [HttpPut("{id:guid}")]
    public Task<TicketStatusDto> Update(Guid id, UpdateTicketStatusRequest request, CancellationToken ct) =>
        lookups.UpdateTicketStatusAsync(id, request, ct);
}

[ApiController]
[Route("api/categories")]
[Authorize]
public class CategoriesController(ILookupService lookups) : ControllerBase
{
    /// <summary>قائمة تصنيفات البلاغات</summary>
    /// <remarks>تصنيفات المشاكل. includeInactive يجيب المعطّلة أيضاً.<br/>الصلاحية: أي مستخدم مسجّل الدخول.</remarks>
    [HttpGet]
    public Task<IReadOnlyList<CategoryDto>> Get([FromQuery] bool includeInactive, CancellationToken ct) =>
        lookups.GetCategoriesAsync(includeInactive, ct);

    /// <summary>إضافة تصنيف</summary>
    /// <remarks>ينشئ تصنيف بلاغات جديد.<br/>الصلاحية: Categories.Manage.</remarks>
    [HasPermission(P.Lookups.Categories)]
    [HttpPost]
    public async Task<ActionResult<CategoryDto>> Create(SaveCategoryRequest request, CancellationToken ct) =>
        StatusCode(StatusCodes.Status201Created, await lookups.CreateCategoryAsync(request, ct));

    /// <summary>تعديل تصنيف</summary>
    /// <remarks>يعدّل التصنيف أو يفعّله / يعطّله.<br/>الصلاحية: Categories.Manage.</remarks>
    [HasPermission(P.Lookups.Categories)]
    [HttpPut("{id:guid}")]
    public Task<CategoryDto> Update(Guid id, SaveCategoryRequest request, CancellationToken ct) =>
        lookups.UpdateCategoryAsync(id, request, ct);
}

[ApiController]
[Route("api/units")]
[Authorize]
public class UnitsController(ILookupService lookups) : ControllerBase
{
    /// <summary>قائمة الوحدات</summary>
    /// <remarks>الوحدات (الكور، الفني، التقني). includeInactive يجيب المعطّلة أيضاً.<br/>الصلاحية: أي مستخدم مسجّل الدخول.</remarks>
    [HttpGet]
    public Task<IReadOnlyList<UnitDto>> Get([FromQuery] bool includeInactive, CancellationToken ct) =>
        lookups.GetUnitsAsync(includeInactive, ct);

    /// <summary>إضافة وحدة</summary>
    /// <remarks>ينشئ وحدة جديدة.<br/>الصلاحية: Units.Manage.</remarks>
    [HasPermission(P.Lookups.Units)]
    [HttpPost]
    public async Task<ActionResult<UnitDto>> Create(SaveUnitRequest request, CancellationToken ct) =>
        StatusCode(StatusCodes.Status201Created, await lookups.CreateUnitAsync(request, ct));

    /// <summary>تعديل وحدة</summary>
    /// <remarks>يعدّل الوحدة أو يفعّلها / يعطّلها.<br/>الصلاحية: Units.Manage.</remarks>
    [HasPermission(P.Lookups.Units)]
    [HttpPut("{id:guid}")]
    public Task<UnitDto> Update(Guid id, SaveUnitRequest request, CancellationToken ct) =>
        lookups.UpdateUnitAsync(id, request, ct);
}

[ApiController]
[Route("api/organizations")]
public class OrganizationsController(ILookupService lookups) : ControllerBase
{
    /// <summary>الجهات الفعّالة</summary>
    /// <remarks>قائمة الجهات الفعّالة؛ عامة لأن نموذج تسجيل المستفيد الخارجي يحتاجها.<br/>الصلاحية: بدون تسجيل دخول.</remarks>
    [HttpGet]
    [AllowAnonymous]
    public Task<IReadOnlyList<OrganizationDto>> Get(CancellationToken ct) =>
        lookups.GetOrganizationsAsync(includeInactive: false, ct);

    /// <summary>كل الجهات</summary>
    /// <remarks>كل الجهات بما فيها المعطّلة.<br/>الصلاحية: Organizations.Manage أو Registrations.View أو Users.View.</remarks>
    [HasPermission(P.Lookups.Organizations, P.Registrations.View, P.Users.View)]
    [HttpGet("all")]
    public Task<IReadOnlyList<OrganizationDto>> GetAll(CancellationToken ct) =>
        lookups.GetOrganizationsAsync(includeInactive: true, ct);

    /// <summary>إضافة جهة</summary>
    /// <remarks>ينشئ جهة (مؤسسة) جديدة.<br/>الصلاحية: Organizations.Manage.</remarks>
    [HasPermission(P.Lookups.Organizations)]
    [HttpPost]
    public async Task<ActionResult<OrganizationDto>> Create(SaveOrganizationRequest request, CancellationToken ct) =>
        StatusCode(StatusCodes.Status201Created, await lookups.CreateOrganizationAsync(request, ct));

    /// <summary>تعديل جهة</summary>
    /// <remarks>يعدّل الجهة أو يفعّلها / يعطّلها.<br/>الصلاحية: Organizations.Manage.</remarks>
    [HasPermission(P.Lookups.Organizations)]
    [HttpPut("{id:guid}")]
    public Task<OrganizationDto> Update(Guid id, SaveOrganizationRequest request, CancellationToken ct) =>
        lookups.UpdateOrganizationAsync(id, request, ct);
}

[ApiController]
[Route("api/escalation-reasons")]
[Authorize]
public class EscalationReasonsController(ILookupService lookups) : ControllerBase
{
    /// <summary>أسباب التصعيد</summary>
    /// <remarks>قائمة أسباب التصعيد المستخدمة بنموذج التصعيد.<br/>الصلاحية: Tickets.View أو EscalationReasons.Manage.</remarks>
    [HasPermission(P.Tickets.View, P.Lookups.EscalationReasons)]
    [HttpGet]
    public Task<IReadOnlyList<EscalationReasonDto>> Get([FromQuery] bool includeInactive, CancellationToken ct) =>
        lookups.GetEscalationReasonsAsync(includeInactive, ct);

    /// <summary>إضافة سبب تصعيد</summary>
    /// <remarks>ينشئ سبب تصعيد جديد.<br/>الصلاحية: EscalationReasons.Manage.</remarks>
    [HasPermission(P.Lookups.EscalationReasons)]
    [HttpPost]
    public async Task<ActionResult<EscalationReasonDto>> Create(SaveEscalationReasonRequest request, CancellationToken ct) =>
        StatusCode(StatusCodes.Status201Created, await lookups.CreateEscalationReasonAsync(request, ct));

    /// <summary>تعديل سبب تصعيد</summary>
    /// <remarks>يعدّل سبب التصعيد أو يفعّله / يعطّله.<br/>الصلاحية: EscalationReasons.Manage.</remarks>
    [HasPermission(P.Lookups.EscalationReasons)]
    [HttpPut("{id:guid}")]
    public Task<EscalationReasonDto> Update(Guid id, SaveEscalationReasonRequest request, CancellationToken ct) =>
        lookups.UpdateEscalationReasonAsync(id, request, ct);
}

[ApiController]
[Route("api/roles")]
[Authorize]
public class RolesController(ILookupService lookups) : ControllerBase
{
    /// <summary>قائمة الأدوار</summary>
    /// <remarks>الأدوار المتاحة بالنظام (لشاشات المستخدمين وفلتر الدور بقوائم /api/directory).<br/>الصلاحية: Users.View أو Roles.View أو Tickets.View.</remarks>
    [HasPermission(P.Users.View, P.Roles.View, P.Tickets.View)]
    [HttpGet]
    public Task<IReadOnlyList<RoleDto>> Get(CancellationToken ct) => lookups.GetRolesAsync(ct);
}

[ApiController]
[Route("api/admin/settings")]
[Authorize]
public class SettingsController(ILookupService lookups) : ControllerBase
{
    /// <summary>إعدادات النظام</summary>
    /// <remarks>كل إعدادات النظام القابلة للتعديل.<br/>الصلاحية: Settings.Manage.</remarks>
    [HasPermission(P.Settings.Manage)]
    [HttpGet]
    public Task<IReadOnlyList<SystemSettingDto>> Get(CancellationToken ct) => lookups.GetSettingsAsync(ct);

    /// <summary>تعديل إعداد</summary>
    /// <remarks>يغيّر قيمة إعداد واحد حسب المفتاح key.<br/>الصلاحية: Settings.Manage.</remarks>
    [HasPermission(P.Settings.Manage)]
    [HttpPut("{key}")]
    public Task<SystemSettingDto> Update(string key, UpdateSystemSettingRequest request, CancellationToken ct) =>
        lookups.UpdateSettingAsync(key, request, ct);
}
