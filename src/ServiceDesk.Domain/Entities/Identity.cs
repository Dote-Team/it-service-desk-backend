using Microsoft.AspNetCore.Identity;
using ServiceDesk.Domain.Enums;

namespace ServiceDesk.Domain.Entities;

/// <summary>
/// Table "users". Extends ASP.NET Core Identity (user_name, email, password_hash, lockout...)
/// with the columns from the original schema.
/// </summary>
public class AppUser : IdentityUser<Guid>
{
    public string FullName { get; set; } = default!;
    public UserStatus Status { get; set; } = UserStatus.Active;
    public Guid? UnitId { get; set; }
    public Unit? Unit { get; set; }
    /// <summary>External beneficiaries (self-registered) belong to an organization instead of a unit.</summary>
    public Guid? OrganizationId { get; set; }
    public Organization? Organization { get; set; }

    /// <summary>The organization as the applicant typed it when signing up; whoever approves the request picks the real
    /// one, which clears this.</summary>
    public string? RequestedOrganization { get; set; }

    /// <summary>Default location pre-filled on new tickets (e.g. "الطابق الثاني — قسم المالية").</summary>
    public string? Location { get; set; }

    public Guid? ApprovedById { get; set; }
    public AppUser? ApprovedBy { get; set; }
    public DateTime? ApprovedAt { get; set; }
    public string? RejectionReason { get; set; }
    public DateTime? LastLoginAt { get; set; }
    public DateTime CreatedAt { get; set; }

    /// <summary>Overrides the role's default data scope for this user (null = the role's).</summary>
    public DataScope? DataScopeOverride { get; set; }

    /// <summary>The primary super admin created at start-up: can't be suspended, demoted, restricted or removed.
    /// A filtered unique index keeps it to one account.</summary>
    public bool IsProtected { get; set; }

    public ICollection<AppUserRole> UserRoles { get; set; } = [];
    public ICollection<UserPermission> Permissions { get; set; } = [];
}

/// <summary>Table "roles". Name holds the stable role code; what the role may do is in role_permissions.</summary>
public class AppRole : IdentityRole<Guid>
{
    public string DisplayName { get; set; } = default!;
    public string? Description { get; set; }

    /// <summary>Legacy support level (no longer used for authorization).</summary>
    public byte? TierLevel { get; set; }

    /// <summary>Hierarchy: a user only manages users and roles of a lower rank. Super admin = 100, normal user = 0.</summary>
    public int Rank { get; set; }

    /// <summary>One of the four core roles: can't be deleted or renamed.</summary>
    public bool IsSystem { get; set; }

    public DataScope DefaultDataScope { get; set; } = DataScope.Own;

    /// <summary>When the seeder gave the role its default permissions; set once so an administrator's edits stay.</summary>
    public DateTime? PermissionsSeededAt { get; set; }

    public ICollection<AppUserRole> UserRoles { get; set; } = [];
    public ICollection<RolePermission> Permissions { get; set; } = [];
}

/// <summary>Table "permissions": the catalog (codes come from the code, labels and activation are editable).</summary>
public class Permission
{
    public Guid Id { get; set; }
    public string Code { get; set; } = default!;
    public string Module { get; set; } = default!;
    public string Name { get; set; } = default!;
    public string? Description { get; set; }

    /// <summary>Inactive = nobody holds it (except the super admin), whatever the roles say.</summary>
    public bool IsActive { get; set; } = true;

    /// <summary>Only the super admin may grant it.</summary>
    public bool IsSensitive { get; set; }
    public int SortOrder { get; set; }
}

/// <summary>Table "role_permissions": the role's default permissions.</summary>
public class RolePermission
{
    public Guid RoleId { get; set; }
    public AppRole Role { get; set; } = default!;
    public Guid PermissionId { get; set; }
    public Permission Permission { get; set; } = default!;
    public Guid? GrantedById { get; set; }
    public DateTime GrantedAt { get; set; }
}

/// <summary>Table "user_permissions": per-user exceptions to the role — an extra grant or a denial (denial wins).</summary>
public class UserPermission
{
    public Guid UserId { get; set; }
    public AppUser User { get; set; } = default!;
    public Guid PermissionId { get; set; }
    public Permission Permission { get; set; } = default!;
    public PermissionEffect Effect { get; set; }
    public string? Reason { get; set; }
    public Guid? GrantedById { get; set; }
    public DateTime GrantedAt { get; set; }
}

/// <summary>Table "user_roles" (replaces users.role_id).</summary>
public class AppUserRole : IdentityUserRole<Guid>
{
    public AppUser User { get; set; } = default!;
    public AppRole Role { get; set; } = default!;
}

/// <summary>Table "refresh_tokens". Only a SHA-256 hash of the token is stored.</summary>
public class RefreshToken
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public AppUser User { get; set; } = default!;
    public string TokenHash { get; set; } = default!;

    /// <summary>All tokens produced by rotating one login share a family; reuse revokes the family.</summary>
    public Guid FamilyId { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime ExpiresAt { get; set; }
    public string? CreatedByIp { get; set; }
    public DateTime? RevokedAt { get; set; }
    public string? RevokedReason { get; set; }
    public Guid? ReplacedByTokenId { get; set; }

    public bool IsActive(DateTime now) => RevokedAt is null && ExpiresAt > now;
}
