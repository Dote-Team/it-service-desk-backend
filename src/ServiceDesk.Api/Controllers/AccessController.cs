using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using ServiceDesk.Api.Infrastructure;
using ServiceDesk.Application.Features.Access;
using P = ServiceDesk.Domain.Constants.Permissions;

namespace ServiceDesk.Api.Controllers;

/// <summary>
/// "إدارة الأدوار": the six core roles (SuperAdmin, GeneralManager, CenterManager, UnitManager, TechnicalUser, NormalUser) plus any roles added
/// later. A manager only touches roles ranked below their own; the super admin role is fixed.
/// </summary>
[ApiController]
[Route("api/admin/roles")]
[Authorize]
public class AdminRolesController(IAccessAdminService access) : ControllerBase
{
    /// <summary>قائمة الأدوار</summary>
    /// <remarks>كل الأدوار مع الرتبة ونطاق البيانات الافتراضي وعدد المستخدمين وصلاحيات كل دور.<br/>الصلاحية: Roles.View.</remarks>
    [HasPermission(P.Roles.View)]
    [HttpGet]
    public Task<IReadOnlyList<RoleSummaryDto>> Get(CancellationToken ct) => access.GetRolesAsync(ct);

    /// <summary>تفاصيل دور</summary>
    /// <remarks>الصلاحية: Roles.View.</remarks>
    [HasPermission(P.Roles.View)]
    [HttpGet("{id:guid}")]
    public Task<RoleSummaryDto> GetById(Guid id, CancellationToken ct) => access.GetRoleAsync(id, ct);

    /// <summary>إنشاء دور</summary>
    /// <remarks>دور إضافي برمز إنجليزي ورتبة (1–99، أقل من رتبتك) ونطاق بيانات لا يتجاوز نطاقك. إرسال الصلاحيات مع الإنشاء يحتاج أيضاً Permissions.Manage.<br/>الصلاحية: Roles.Create.</remarks>
    [HasPermission(P.Roles.Create)]
    [HttpPost]
    public async Task<ActionResult<RoleSummaryDto>> Create(CreateRoleRequest request, CancellationToken ct)
    {
        var role = await access.CreateRoleAsync(request, ct);
        return CreatedAtAction(nameof(GetById), new { id = role.Id }, role);
    }

    /// <summary>تعديل دور</summary>
    /// <remarks>الاسم والوصف والرتبة ونطاق البيانات الافتراضي. رتبة الأدوار الأساسية ثابتة، ودور مدير النظام لا يُعدّل.<br/>الصلاحية: Roles.Edit.</remarks>
    [HasPermission(P.Roles.Edit)]
    [HttpPut("{id:guid}")]
    public Task<RoleSummaryDto> Update(Guid id, UpdateRoleRequest request, CancellationToken ct) => access.UpdateRoleAsync(id, request, ct);

    /// <summary>حذف دور</summary>
    /// <remarks>للأدوار الإضافية فقط، وبشرط ألا يحمله أي مستخدم.<br/>الصلاحية: Roles.Delete.</remarks>
    [HasPermission(P.Roles.Delete)]
    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        await access.DeleteRoleAsync(id, ct);
        return NoContent();
    }

    /// <summary>توزيع صلاحيات الدور</summary>
    /// <remarks>يستبدل صلاحيات الدور بالقائمة المرسلة (رموز الصلاحيات). لا تُمنح أو تُسحب صلاحية لا تملكها، والحساسة لمدير النظام فقط.
    /// يسري التغيير على كل حاملي الدور من طلبهم التالي.<br/>الصلاحية: Permissions.Manage.</remarks>
    [HasPermission(P.PermissionCatalog.Manage)]
    [HttpPut("{id:guid}/permissions")]
    public Task<RoleSummaryDto> SetPermissions(Guid id, SetRolePermissionsRequest request, CancellationToken ct) =>
        access.SetRolePermissionsAsync(id, request, ct);
}

/// <summary>"الصلاحيات": the catalog and the role × permission matrix.</summary>
[ApiController]
[Route("api/admin/permissions")]
[Authorize]
public class AdminPermissionsController(IAccessAdminService access) : ControllerBase
{
    /// <summary>كتالوج الصلاحيات</summary>
    /// <remarks>كل الصلاحيات مجمّعة حسب أقسام النظام (البلاغات، المستخدمون، الورديات...)، مع حالتها وهل هي حساسة.<br/>الصلاحية: Permissions.View.</remarks>
    [HasPermission(P.PermissionCatalog.View)]
    [HttpGet]
    public Task<IReadOnlyList<PermissionModuleDto>> Get(CancellationToken ct) => access.GetPermissionsAsync(ct);

    /// <summary>مصفوفة الصلاحيات</summary>
    /// <remarks>الأدوار (أعمدة) مع صلاحيات كل منها، والصلاحيات (صفوف) مجمّعة حسب الموضوع: لشاشة الـ Checkboxes.<br/>الصلاحية: Permissions.View.</remarks>
    [HasPermission(P.PermissionCatalog.View)]
    [HttpGet("matrix")]
    public Task<PermissionMatrixDto> Matrix(CancellationToken ct) => access.GetMatrixAsync(ct);

    /// <summary>تعديل صلاحية</summary>
    /// <remarks>الاسم والوصف والتفعيل. الصلاحية المعطّلة لا يملكها أحد (عدا مدير النظام) مهما كانت الأدوار.<br/>الصلاحية: Permissions.Manage.</remarks>
    [HasPermission(P.PermissionCatalog.Manage)]
    [HttpPut("{code}")]
    public Task<PermissionDto> Update(string code, UpdatePermissionRequest request, CancellationToken ct) =>
        access.UpdatePermissionAsync(code, request, ct);
}
