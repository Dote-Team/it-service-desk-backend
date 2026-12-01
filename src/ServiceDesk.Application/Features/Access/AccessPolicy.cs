using ServiceDesk.Application.Common;
using ServiceDesk.Domain.Constants;
using ServiceDesk.Domain.Entities;
using ServiceDesk.Domain.Enums;

namespace ServiceDesk.Application.Features.Access;

/// <summary>
/// The anti-escalation rules shared by user, role and permission administration:
/// <list type="bullet">
/// <item>nobody changes their own role, status, permissions or scope;</item>
/// <item>the protected super admin can't be changed by anyone else;</item>
/// <item>a manager only acts on users and roles ranked strictly below them, inside their data scope;</item>
/// <item>a permission can only be granted or withdrawn by someone who holds it; sensitive ones only by the super admin;</item>
/// <item>nobody can create a second super admin or give a data scope wider than their own.</item>
/// </list>
/// </summary>
public static class AccessPolicy
{
    public static AccessProfile Actor(ICurrentUser me) =>
        me.Access ?? throw new ForbiddenException("لا تملك صلاحية تنفيذ هذا الإجراء.", "permission_required");

    /// <summary>The target user's rank (their role's), for the hierarchy check.</summary>
    public static void EnsureCanManageUser(AccessProfile actor, AppUser target, int targetRank, bool canSeeTarget)
    {
        if (target.Id == actor.UserId)
            throw new ForbiddenException("لا يمكنك تعديل دورك أو حالتك أو صلاحياتك بنفسك.", "self_change");
        if (!canSeeTarget)
            throw new NotFoundException("المستخدم", target.Id);
        // The protected system admin answers to the general manager only.
        if (target.IsProtected && !actor.IsGeneralManager)
            throw new ForbiddenException("حساب مدير النظام الأساسي محمي.", "protected_account");
        if (actor.IsSuperAdmin) return;
        if (targetRank >= actor.Rank)
            throw new ForbiddenException("لا يمكنك إدارة مستخدم برتبة مساوية لرتبتك أو أعلى.", "rank_too_high");
        if (!canSeeTarget)
            throw new NotFoundException("المستخدم", target.Id);
    }

    public static void EnsureCanAssignRole(AccessProfile actor, AppRole role)
    {
        if (SystemRoles.Single.Contains(role.Name!))
            throw new ForbiddenException($"حساب «{role.DisplayName}» واحد ينشئه النظام؛ لا يُمنح هذا الدور من شاشة المستخدمين.", "role_not_assignable");
        if (role.Name == SystemRoles.SuperAdmin && !actor.IsSuperAdmin)
            throw new ForbiddenException("إضافة مدير نظام لمدير النظام بكامل صلاحياته فقط.", "super_admin_required");
        if (role.Name != SystemRoles.NormalUser && !actor.Has(Permissions.Users.AssignRoles))
            throw new ForbiddenException("إعطاء دور غير المستخدم العادي يحتاج صلاحية منح الأدوار.", "assign_roles_required");
        if (!actor.IsSuperAdmin && role.Rank >= actor.Rank)
            throw new ForbiddenException("لا يمكنك منح دور برتبة مساوية لرتبتك أو أعلى.", "rank_too_high");
    }

    /// <summary>Roles held by one account at most (المدير العام).</summary>
    public static void EnsureSingleHolder(AppRole role, bool takenByAnother)
    {
        if (SystemRoles.Single.Contains(role.Name!) && takenByAnother)
            throw new ConflictException($"يوجد حساب «{role.DisplayName}» بالفعل؛ هذا الدور لحساب واحد فقط.", "role_single_holder");
    }

    public static void EnsureCanManageRole(AccessProfile actor, AppRole role)
    {
        if (role.Name == SystemRoles.GeneralManager)
            throw new NotFoundException("الدور", role.Id);
        if (role.Name == SystemRoles.SuperAdmin)
            throw new ForbiddenException("صلاحيات مدير النظام ثابتة ولا تُعدّل.", "super_admin_fixed");
        if (!actor.IsSuperAdmin && role.Rank >= actor.Rank)
            throw new ForbiddenException("لا يمكنك تعديل دور برتبة مساوية لرتبتك أو أعلى.", "rank_too_high");
    }

    /// <summary>Fixed roles (general manager, center manager, beneficiary) take their permissions from the system only.</summary>
    public static void EnsureCustomizable(string? roleCode)
    {
        if (SystemRoles.IsFixed(roleCode))
            throw new ForbiddenException("صلاحيات هذا الدور ثابتة ولا تُخصَّص؛ الأدوار القابلة للتخصيص هي أدوار الوحدات.", "fixed_role");
    }

    /// <summary>Every permission whose state changes must be held by the actor (sensitive: super admin only).</summary>
    public static void EnsureCanChange(AccessProfile actor, IEnumerable<Permission> changed)
    {
        foreach (var p in changed)
        {
            if (p.IsSensitive && !actor.IsSuperAdmin)
                throw new ForbiddenException($"الصلاحية «{p.Name}» يمنحها مدير النظام فقط.", "sensitive_permission");
            if (!actor.Has(p.Code))
                throw new ForbiddenException($"لا يمكنك منح أو سحب صلاحية لا تملكها: «{p.Name}».", "permission_not_held");
        }
    }

    public static void EnsureScopeWithin(AccessProfile actor, DataScope? scope, string field)
    {
        if (scope is { } s && !actor.IsSuperAdmin && s > actor.Scope)
            throw new ForbiddenException("لا يمكنك منح نطاق بيانات أوسع من نطاقك.", "scope_too_wide");
        if (scope is { } v && !Enum.IsDefined(v))
            throw RequestValidationException.For(field, "نطاق البيانات غير معروف.");
    }
}
