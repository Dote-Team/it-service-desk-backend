using FluentValidation;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using ServiceDesk.Application.Common;
using ServiceDesk.Application.Features.Audit;
using ServiceDesk.Domain.Constants;
using ServiceDesk.Domain.Entities;
using ServiceDesk.Domain.Enums;

namespace ServiceDesk.Application.Features.Access;

// ---------------- DTOs ----------------

public record PermissionDto(
    Guid Id, string Code, string Module, string Name, string? Description, bool IsActive, bool IsSensitive, int SortOrder);

public record PermissionModuleDto(string Module, IReadOnlyList<PermissionDto> Permissions);

public record RoleSummaryDto(
    Guid Id, string Code, string DisplayName, string? Description, int Rank, bool IsSystem, DataScope DefaultDataScope,
    int UserCount, IReadOnlyList<string> Permissions)
{
    /// <summary>Permissions set by the system (not editable, no per-user overrides for its holders).</summary>
    public bool IsFixed => SystemRoles.IsFixed(Code);
}

/// <summary>"Permission matrix": every permission (rows, grouped by module) against every role (columns).</summary>
public record PermissionMatrixDto(IReadOnlyList<RoleSummaryDto> Roles, IReadOnlyList<PermissionModuleDto> Modules);

public record CreateRoleRequest(
    string Code, string DisplayName, string? Description, int Rank, DataScope DefaultDataScope,
    IReadOnlyList<string>? Permissions = null);

public record UpdateRoleRequest(string DisplayName, string? Description, int Rank, DataScope DefaultDataScope);

public record SetRolePermissionsRequest(IReadOnlyList<string> Permissions);

public record UpdatePermissionRequest(string Name, string? Description, bool IsActive);

/// <summary>One permission for one user, compared with the role: InRole, the override, and the result.</summary>
public record UserPermissionRow(
    string Code, string Module, string Name, bool IsActive, bool IsSensitive,
    bool InRole, PermissionEffect? Override, string? OverrideReason, bool Effective);

public record UserPermissionsDto(
    Guid UserId, string FullName, string? Role, string? RoleName, int Rank, bool IsSuperAdmin, bool IsProtected,
    DataScope RoleDataScope, DataScope? DataScopeOverride, DataScope EffectiveDataScope,
    IReadOnlyList<UserPermissionRow> Permissions)
{
    /// <summary>The user's role has fixed permissions: no per-user grants, denials or scope.</summary>
    public bool IsFixed => SystemRoles.IsFixed(Role);
}

public record UserPermissionOverride(string Code, PermissionEffect Effect, string? Reason = null);

/// <summary>Replaces the user's overrides (grants and denials) and data scope override (null = the role's).</summary>
public record SetUserPermissionsRequest(IReadOnlyList<UserPermissionOverride> Overrides, DataScope? DataScopeOverride);

public class CreateRoleRequestValidator : AbstractValidator<CreateRoleRequest>
{
    public CreateRoleRequestValidator()
    {
        RuleFor(x => x.Code).NotEmpty().MaximumLength(50).Matches("^[A-Za-z][A-Za-z0-9]{2,49}$")
            .WithMessage("رمز الدور: أحرف إنجليزية وأرقام فقط ويبدأ بحرف (3–50).");
        RuleFor(x => x.DisplayName).NotEmpty().MaximumLength(100);
        RuleFor(x => x.Description).MaximumLength(300);
        RuleFor(x => x.Rank).InclusiveBetween(1, SystemRoles.SuperAdminRank - 1);
        RuleFor(x => x.DefaultDataScope).IsInEnum();
    }
}

public class UpdateRoleRequestValidator : AbstractValidator<UpdateRoleRequest>
{
    public UpdateRoleRequestValidator()
    {
        RuleFor(x => x.DisplayName).NotEmpty().MaximumLength(100);
        RuleFor(x => x.Description).MaximumLength(300);
        RuleFor(x => x.Rank).InclusiveBetween(0, SystemRoles.SuperAdminRank - 1);
        RuleFor(x => x.DefaultDataScope).IsInEnum();
    }
}

public class SetRolePermissionsRequestValidator : AbstractValidator<SetRolePermissionsRequest>
{
    public SetRolePermissionsRequestValidator() => RuleFor(x => x.Permissions).NotNull();
}

public class UpdatePermissionRequestValidator : AbstractValidator<UpdatePermissionRequest>
{
    public UpdatePermissionRequestValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(150);
        RuleFor(x => x.Description).MaximumLength(500);
    }
}

public class SetUserPermissionsRequestValidator : AbstractValidator<SetUserPermissionsRequest>
{
    public SetUserPermissionsRequestValidator()
    {
        RuleFor(x => x.Overrides).NotNull();
        RuleForEach(x => x.Overrides).ChildRules(o =>
        {
            o.RuleFor(x => x.Code).NotEmpty().MaximumLength(100);
            o.RuleFor(x => x.Effect).IsInEnum();
            o.RuleFor(x => x.Reason).MaximumLength(300);
        });
        RuleFor(x => x.Overrides).Must(o => o.Select(x => x.Code).Distinct().Count() == o.Count)
            .When(x => x.Overrides is not null).WithMessage("لا تكرر الصلاحية نفسها.");
        RuleFor(x => x.DataScopeOverride).IsInEnum().When(x => x.DataScopeOverride is not null);
    }
}

// ---------------- Service ----------------

public interface IAccessAdminService
{
    Task<IReadOnlyList<PermissionModuleDto>> GetPermissionsAsync(CancellationToken ct);
    Task<PermissionDto> UpdatePermissionAsync(string code, UpdatePermissionRequest request, CancellationToken ct);
    Task<PermissionMatrixDto> GetMatrixAsync(CancellationToken ct);

    Task<IReadOnlyList<RoleSummaryDto>> GetRolesAsync(CancellationToken ct);
    Task<RoleSummaryDto> GetRoleAsync(Guid id, CancellationToken ct);
    Task<RoleSummaryDto> CreateRoleAsync(CreateRoleRequest request, CancellationToken ct);
    Task<RoleSummaryDto> UpdateRoleAsync(Guid id, UpdateRoleRequest request, CancellationToken ct);
    Task DeleteRoleAsync(Guid id, CancellationToken ct);
    Task<RoleSummaryDto> SetRolePermissionsAsync(Guid id, SetRolePermissionsRequest request, CancellationToken ct);

    Task<UserPermissionsDto> GetUserPermissionsAsync(Guid userId, CancellationToken ct);
    Task<UserPermissionsDto> SetUserPermissionsAsync(Guid userId, SetUserPermissionsRequest request, CancellationToken ct);
}

/// <summary>
/// "إدارة الأدوار والصلاحيات": roles, the permission catalog and per-user exceptions. Every change is audited
/// (entity rows via the audit trail plus one summary event) and takes effect on the affected users' next request.
/// </summary>
public class AccessAdminService(
    IAppDbContext db,
    ICurrentUser me,
    RoleManager<AppRole> roleManager,
    IAccessResolver access,
    IDataScope scope,
    ISecurityEvents events,
    TimeProvider clock) : IAccessAdminService
{
    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    // ---------- Permission catalog ----------

    public async Task<IReadOnlyList<PermissionModuleDto>> GetPermissionsAsync(CancellationToken ct) =>
        Group(await db.Permissions.AsNoTracking().OrderBy(p => p.SortOrder).Select(p => ToDto(p)).ToListAsync(ct));

    public async Task<PermissionDto> UpdatePermissionAsync(string code, UpdatePermissionRequest r, CancellationToken ct)
    {
        var actor = AccessPolicy.Actor(me);
        var permission = await db.Permissions.FirstOrDefaultAsync(p => p.Code == code, ct)
            ?? throw new NotFoundException("الصلاحية", code);
        AccessPolicy.EnsureCanChange(actor, [permission]);

        permission.Name = r.Name.Trim();
        permission.Description = string.IsNullOrWhiteSpace(r.Description) ? null : r.Description.Trim();
        var activeChanged = permission.IsActive != r.IsActive;
        permission.IsActive = r.IsActive;
        if (activeChanged)
            events.Record("Access", code, r.IsActive ? "PermissionEnabled" : "PermissionDisabled", null, actor.UserId);
        await db.SaveChangesAsync(ct);
        access.ForgetAll();
        return ToDto(permission);
    }

    public async Task<PermissionMatrixDto> GetMatrixAsync(CancellationToken ct) =>
        new(await GetRolesAsync(ct), await GetPermissionsAsync(ct));

    // ---------- Roles ----------

    public async Task<IReadOnlyList<RoleSummaryDto>> GetRolesAsync(CancellationToken ct) =>
        await RoleQuery(db.Roles.OrderByDescending(r => r.Rank).ThenBy(r => r.Name)).ToListAsync(ct);

    public async Task<RoleSummaryDto> GetRoleAsync(Guid id, CancellationToken ct) =>
        await RoleQuery(db.Roles.Where(r => r.Id == id)).FirstOrDefaultAsync(ct) ?? throw new NotFoundException("الدور", id);

    public async Task<RoleSummaryDto> CreateRoleAsync(CreateRoleRequest r, CancellationToken ct)
    {
        var actor = AccessPolicy.Actor(me);
        if (!actor.IsSuperAdmin && r.Rank >= actor.Rank)
            throw new ForbiddenException("لا يمكنك إنشاء دور برتبة مساوية لرتبتك أو أعلى.", "rank_too_high");
        AccessPolicy.EnsureScopeWithin(actor, r.DefaultDataScope, "defaultDataScope");
        if (await roleManager.RoleExistsAsync(r.Code.Trim()))
            throw new ConflictException("يوجد دور بهذا الرمز.", "duplicate_role");

        var permissions = await ResolvePermissionsAsync(r.Permissions ?? [], "permissions", ct);
        if (permissions.Count > 0)
        {
            if (!actor.Has(Permissions.PermissionCatalog.Manage))
                throw new ForbiddenException("توزيع الصلاحيات على الأدوار يحتاج صلاحية إدارة الصلاحيات.", "permission_required");
            AccessPolicy.EnsureCanChange(actor, permissions);
        }

        var role = new AppRole
        {
            Name = r.Code.Trim(),
            DisplayName = r.DisplayName.Trim(),
            Description = string.IsNullOrWhiteSpace(r.Description) ? null : r.Description.Trim(),
            Rank = r.Rank,
            DefaultDataScope = r.DefaultDataScope,
            IsSystem = false,
            PermissionsSeededAt = Now, // a custom role has no seed defaults to apply later
        };
        var result = await roleManager.CreateAsync(role);
        if (!result.Succeeded) throw new ConflictException("تعذّر إنشاء الدور: " + string.Join("، ", result.Errors.Select(e => e.Description)));

        foreach (var p in permissions)
            db.RolePermissions.Add(new RolePermission { RoleId = role.Id, PermissionId = p.Id, GrantedById = actor.UserId, GrantedAt = Now });
        events.Record("Access", role.Id.ToString(), "RoleCreated",
            new { role = role.Name, rank = role.Rank, scope = role.DefaultDataScope.ToString(), permissions = permissions.Select(p => p.Code) },
            actor.UserId);
        await db.SaveChangesAsync(ct);
        return await GetRoleAsync(role.Id, ct);
    }

    public async Task<RoleSummaryDto> UpdateRoleAsync(Guid id, UpdateRoleRequest r, CancellationToken ct)
    {
        var actor = AccessPolicy.Actor(me);
        var role = await db.Roles.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("الدور", id);
        AccessPolicy.EnsureCanManageRole(actor, role);
        AccessPolicy.EnsureScopeWithin(actor, r.DefaultDataScope, "defaultDataScope");
        // Fixed roles keep their scope; core roles keep their place in the hierarchy; labels can always change.
        if (SystemRoles.IsFixed(role.Name) && r.DefaultDataScope != role.DefaultDataScope)
            throw new BusinessRuleException("نطاق بيانات هذا الدور ثابت.", "fixed_role");
        if (role.IsSystem && r.Rank != role.Rank)
            throw new BusinessRuleException("لا تتغير رتبة الأدوار الأساسية.", "system_role_rank");
        if (!role.IsSystem && r.Rank < 1)
            throw RequestValidationException.For("rank", "رتبة الدور الإضافي بين 1 و 99.");
        if (!actor.IsSuperAdmin && r.Rank >= actor.Rank)
            throw new ForbiddenException("لا يمكنك رفع رتبة دور إلى رتبتك أو أعلى.", "rank_too_high");

        var scopeChanged = role.DefaultDataScope != r.DefaultDataScope || role.Rank != r.Rank;
        role.DisplayName = r.DisplayName.Trim();
        role.Description = string.IsNullOrWhiteSpace(r.Description) ? null : r.Description.Trim();
        role.Rank = r.Rank;
        role.DefaultDataScope = r.DefaultDataScope;
        await db.SaveChangesAsync(ct);
        if (scopeChanged) access.ForgetAll();
        return await GetRoleAsync(id, ct);
    }

    public async Task DeleteRoleAsync(Guid id, CancellationToken ct)
    {
        var actor = AccessPolicy.Actor(me);
        var role = await db.Roles.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("الدور", id);
        if (role.IsSystem) throw new BusinessRuleException("لا تُحذف الأدوار الأساسية.", "system_role");
        AccessPolicy.EnsureCanManageRole(actor, role);
        if (await db.UserRoles.AnyAsync(ur => ur.RoleId == id, ct))
            throw new ConflictException("الدور مسند إلى مستخدمين؛ انقلهم إلى دور آخر أولاً.", "role_in_use");

        events.Record("Access", role.Id.ToString(), "RoleDeleted", new { role = role.Name }, actor.UserId);
        db.RolePermissions.RemoveRange(await db.RolePermissions.Where(rp => rp.RoleId == id).ToListAsync(ct));
        db.Roles.Remove(role);
        await db.SaveChangesAsync(ct);
        access.ForgetAll();
    }

    public async Task<RoleSummaryDto> SetRolePermissionsAsync(Guid id, SetRolePermissionsRequest r, CancellationToken ct)
    {
        var actor = AccessPolicy.Actor(me);
        var role = await db.Roles.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("الدور", id);
        AccessPolicy.EnsureCanManageRole(actor, role);
        AccessPolicy.EnsureCustomizable(role.Name);

        var wanted = await ResolvePermissionsAsync(r.Permissions, "permissions", ct);
        var current = await db.RolePermissions.Include(rp => rp.Permission).Where(rp => rp.RoleId == id).ToListAsync(ct);
        var added = wanted.Where(p => current.All(c => c.PermissionId != p.Id)).ToList();
        var removed = current.Where(c => wanted.All(p => p.Id != c.PermissionId)).ToList();
        AccessPolicy.EnsureCanChange(actor, added.Concat(removed.Select(x => x.Permission)));

        db.RolePermissions.RemoveRange(removed);
        foreach (var p in added)
            db.RolePermissions.Add(new RolePermission { RoleId = id, PermissionId = p.Id, GrantedById = actor.UserId, GrantedAt = Now });
        if (added.Count + removed.Count > 0)
            events.Record("Access", role.Id.ToString(), "RolePermissionsChanged",
                new { role = role.Name, granted = added.Select(p => p.Code), revoked = removed.Select(x => x.Permission.Code) },
                actor.UserId);
        await db.SaveChangesAsync(ct);
        access.ForgetAll(); // everyone holding the role sees the change on their next request
        return await GetRoleAsync(id, ct);
    }

    // ---------- Per-user ----------

    public async Task<UserPermissionsDto> GetUserPermissionsAsync(Guid userId, CancellationToken ct)
    {
        var user = await scope.Users(db.Users.AsNoTracking()).FirstOrDefaultAsync(u => u.Id == userId, ct)
                   ?? throw new NotFoundException("المستخدم", userId);
        var role = await db.UserRoles.AsNoTracking().Where(ur => ur.UserId == userId).Select(ur => ur.Role)
            .OrderByDescending(r => r.Rank).FirstOrDefaultAsync(ct);
        var rolePermissionIds = role is null
            ? []
            : await db.RolePermissions.AsNoTracking().Where(rp => rp.RoleId == role.Id).Select(rp => rp.PermissionId).ToListAsync(ct);
        var overrides = await db.UserPermissions.AsNoTracking().Where(up => up.UserId == userId).ToListAsync(ct);
        var catalog = await db.Permissions.AsNoTracking().OrderBy(p => p.SortOrder).ToListAsync(ct);
        var isAdminRole = role?.Name == SystemRoles.SuperAdmin;
        var isSuperAdmin = isAdminRole && (user.IsProtected || overrides.All(o => o.Effect != PermissionEffect.Deny));

        var rows = catalog.Select(p =>
        {
            // A system admin holds everything by role; denials restrict an extra admin.
            var inRole = isAdminRole || rolePermissionIds.Contains(p.Id);
            var o = overrides.FirstOrDefault(x => x.PermissionId == p.Id);
            var effective = (isAdminRole && user.IsProtected)
                || (p.IsActive && o?.Effect != PermissionEffect.Deny && (inRole || o?.Effect == PermissionEffect.Grant));
            return new UserPermissionRow(p.Code, p.Module, p.Name, p.IsActive, p.IsSensitive, inRole, o?.Effect, o?.Reason, effective);
        }).ToList();

        var roleScope = role?.DefaultDataScope ?? DataScope.Own;
        return new UserPermissionsDto(user.Id, user.FullName, role?.Name, role?.DisplayName, role?.Rank ?? 0, isSuperAdmin,
            user.IsProtected, roleScope, user.DataScopeOverride,
            isAdminRole ? DataScope.All : user.DataScopeOverride ?? roleScope, rows);
    }

    public async Task<UserPermissionsDto> SetUserPermissionsAsync(Guid userId, SetUserPermissionsRequest r, CancellationToken ct)
    {
        var actor = AccessPolicy.Actor(me);
        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == userId, ct) ?? throw new NotFoundException("المستخدم", userId);
        var role = await db.UserRoles.Where(ur => ur.UserId == userId).Select(ur => ur.Role)
            .OrderByDescending(x => x.Rank).FirstOrDefaultAsync(ct);
        AccessPolicy.EnsureCanManageUser(actor, user, role?.Rank ?? 0, scope.CanSeeUser(user));
        // Restricting another system admin (never the protected one: EnsureCanManageUser) is for a full system admin only.
        if (role?.Name == SystemRoles.SuperAdmin)
        {
            if (!actor.IsSuperAdmin)
                throw new ForbiddenException("تقييد مدير نظام لمدير النظام بكامل صلاحياته فقط.", "super_admin_required");
            if (r.Overrides.Any(o => o.Effect == PermissionEffect.Grant))
                throw RequestValidationException.For("overrides", "مدير النظام يملك كل الصلاحيات؛ التقييد يكون بالمنع فقط.");
        }
        AccessPolicy.EnsureCustomizable(role?.Name);

        // Codes are compared trimmed everywhere (a stray space must not reach the dictionary lookups below).
        var wanted = r.Overrides.Select(o => o with { Code = o.Code.Trim() }).ToList();
        if (wanted.GroupBy(o => o.Code).Any(g => g.Count() > 1))
            throw RequestValidationException.For("overrides", "الصلاحية مكررة في الطلب.");
        var permissions = await ResolvePermissionsAsync(wanted.Select(o => o.Code).ToList(), "overrides", ct);
        var byCode = permissions.ToDictionary(p => p.Code);
        var current = await db.UserPermissions.Include(up => up.Permission).Where(up => up.UserId == userId).ToListAsync(ct);

        // Only what actually changes is checked (an override the actor doesn't hold may stay as it is).
        var removed = current.Where(c => wanted.All(w => w.Code != c.Permission.Code)).ToList();
        var upserts = wanted.Where(w => current.FirstOrDefault(c => c.Permission.Code == w.Code) is not { } c
                                        || c.Effect != w.Effect).ToList();
        AccessPolicy.EnsureCanChange(actor, removed.Select(x => x.Permission).Concat(upserts.Select(u => byCode[u.Code])));

        var scopeChanged = user.DataScopeOverride != r.DataScopeOverride;
        if (scopeChanged) AccessPolicy.EnsureScopeWithin(actor, r.DataScopeOverride, "dataScopeOverride");

        db.UserPermissions.RemoveRange(removed);
        foreach (var u in upserts)
        {
            var existing = current.FirstOrDefault(c => c.Permission.Code == u.Code);
            if (existing is not null) db.UserPermissions.Remove(existing);
            db.UserPermissions.Add(new UserPermission
            {
                UserId = userId, PermissionId = byCode[u.Code].Id, Effect = u.Effect,
                Reason = string.IsNullOrWhiteSpace(u.Reason) ? null : u.Reason.Trim(),
                GrantedById = actor.UserId, GrantedAt = Now,
            });
        }
        // Reason-only edits of an unchanged override.
        foreach (var w in wanted.Except(upserts))
        {
            var row = current.First(c => c.Permission.Code == w.Code);
            row.Reason = string.IsNullOrWhiteSpace(w.Reason) ? null : w.Reason.Trim();
        }
        user.DataScopeOverride = r.DataScopeOverride;

        if (removed.Count + upserts.Count > 0 || scopeChanged)
            events.Record("Access", userId.ToString(), "UserPermissionsChanged", new
            {
                granted = upserts.Where(u => u.Effect == PermissionEffect.Grant).Select(u => u.Code),
                denied = upserts.Where(u => u.Effect == PermissionEffect.Deny).Select(u => u.Code),
                cleared = removed.Select(x => x.Permission.Code),
                dataScope = scopeChanged ? (r.DataScopeOverride?.ToString() ?? "role") : null,
            }, actor.UserId);
        await db.SaveChangesAsync(ct);
        access.Forget(userId);
        return await GetUserPermissionsAsync(userId, ct);
    }

    // ---------- Helpers ----------

    /// <summary>Every role but the general manager's: its permissions are fixed (all of them) and shown to nobody.</summary>
    private static IQueryable<RoleSummaryDto> RoleQuery(IQueryable<AppRole> roles) =>
        roles.AsNoTracking().Where(r => r.Name != SystemRoles.GeneralManager).Select(r => new RoleSummaryDto(
            r.Id, r.Name!, r.DisplayName, r.Description, r.Rank, r.IsSystem, r.DefaultDataScope,
            r.UserRoles.Count(),
            r.Permissions.OrderBy(p => p.Permission.SortOrder).Select(p => p.Permission.Code).ToList()));

    private async Task<List<Permission>> ResolvePermissionsAsync(IReadOnlyCollection<string> codes, string field, CancellationToken ct)
    {
        var distinct = codes.Where(c => !string.IsNullOrWhiteSpace(c)).Select(c => c.Trim()).Distinct().ToList();
        var found = await db.Permissions.Where(p => distinct.Contains(p.Code)).ToListAsync(ct);
        var unknown = distinct.Except(found.Select(p => p.Code)).ToList();
        if (unknown.Count > 0)
            throw RequestValidationException.For(field, $"صلاحيات غير معروفة: {string.Join("، ", unknown)}");
        return found;
    }

    private static PermissionDto ToDto(Permission p) =>
        new(p.Id, p.Code, p.Module, p.Name, p.Description, p.IsActive, p.IsSensitive, p.SortOrder);

    private static IReadOnlyList<PermissionModuleDto> Group(List<PermissionDto> all) =>
        all.GroupBy(p => p.Module).OrderBy(g => g.Min(p => p.SortOrder))
            .Select(g => new PermissionModuleDto(g.Key, g.ToList())).ToList();
}
