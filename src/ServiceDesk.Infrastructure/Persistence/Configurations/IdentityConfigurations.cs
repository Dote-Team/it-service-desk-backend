using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using ServiceDesk.Domain.Entities;

namespace ServiceDesk.Infrastructure.Persistence.Configurations;

// Index filters are raw SQL, so they must use the snake_case column names explicitly.

public class AppUserConfiguration : IEntityTypeConfiguration<AppUser>
{
    public void Configure(EntityTypeBuilder<AppUser> b)
    {
        b.ToTable("users");
        b.Property(u => u.FullName).HasMaxLength(150).IsRequired();
        b.Property(u => u.PhoneNumber).HasMaxLength(30);
        b.Property(u => u.Location).HasMaxLength(200);
        b.Property(u => u.RejectionReason).HasMaxLength(500);
        b.Property(u => u.RequestedOrganization).HasMaxLength(150);
        b.Property(u => u.PasswordHash).HasMaxLength(500);

        b.HasIndex(u => u.NormalizedUserName).HasDatabaseName("UserNameIndex")
            .IsUnique().HasFilter("[normalized_user_name] IS NOT NULL");
        b.HasIndex(u => u.NormalizedEmail).HasDatabaseName("EmailIndex")
            .IsUnique().HasFilter("[normalized_email] IS NOT NULL");
        b.HasIndex(u => u.Status);
        // At most one protected (primary super admin) account.
        b.HasIndex(u => u.IsProtected).HasDatabaseName("ux_users_protected").IsUnique().HasFilter("[is_protected] = 1");

        b.HasOne(u => u.Unit).WithMany().HasForeignKey(u => u.UnitId);
        b.HasOne(u => u.Organization).WithMany().HasForeignKey(u => u.OrganizationId);
        b.HasOne(u => u.ApprovedBy).WithMany().HasForeignKey(u => u.ApprovedById);

        b.HasMany(u => u.UserRoles).WithOne(ur => ur.User).HasForeignKey(ur => ur.UserId).IsRequired();
        b.HasMany(u => u.Permissions).WithOne(p => p.User).HasForeignKey(p => p.UserId).IsRequired();
    }
}

public class AppRoleConfiguration : IEntityTypeConfiguration<AppRole>
{
    public void Configure(EntityTypeBuilder<AppRole> b)
    {
        b.ToTable("roles");
        b.Property(r => r.DisplayName).HasMaxLength(100).IsRequired();
        b.Property(r => r.Description).HasMaxLength(300);
        b.HasIndex(r => r.NormalizedName).HasDatabaseName("RoleNameIndex")
            .IsUnique().HasFilter("[normalized_name] IS NOT NULL");
        b.HasMany(r => r.UserRoles).WithOne(ur => ur.Role).HasForeignKey(ur => ur.RoleId).IsRequired();
        b.HasMany(r => r.Permissions).WithOne(p => p.Role).HasForeignKey(p => p.RoleId).IsRequired();
    }
}

public class PermissionConfiguration : IEntityTypeConfiguration<Permission>
{
    public void Configure(EntityTypeBuilder<Permission> b)
    {
        b.ToTable("permissions");
        b.Property(p => p.Code).HasMaxLength(100).IsRequired();
        b.Property(p => p.Module).HasMaxLength(60).IsRequired();
        b.Property(p => p.Name).HasMaxLength(150).IsRequired();
        b.Property(p => p.Description).HasMaxLength(500);
        b.HasIndex(p => p.Code).IsUnique();
    }
}

public class RolePermissionConfiguration : IEntityTypeConfiguration<RolePermission>
{
    public void Configure(EntityTypeBuilder<RolePermission> b)
    {
        b.ToTable("role_permissions");
        b.HasKey(x => new { x.RoleId, x.PermissionId });
        b.HasOne(x => x.Permission).WithMany().HasForeignKey(x => x.PermissionId);
    }
}

public class UserPermissionConfiguration : IEntityTypeConfiguration<UserPermission>
{
    public void Configure(EntityTypeBuilder<UserPermission> b)
    {
        b.ToTable("user_permissions");
        b.HasKey(x => new { x.UserId, x.PermissionId });
        b.Property(x => x.Reason).HasMaxLength(300);
        b.HasOne(x => x.Permission).WithMany().HasForeignKey(x => x.PermissionId);
    }
}

public class AppUserRoleConfiguration : IEntityTypeConfiguration<AppUserRole>
{
    public void Configure(EntityTypeBuilder<AppUserRole> b) => b.ToTable("user_roles");
}

public class IdentityUserClaimConfiguration : IEntityTypeConfiguration<IdentityUserClaim<Guid>>
{
    public void Configure(EntityTypeBuilder<IdentityUserClaim<Guid>> b) => b.ToTable("user_claims");
}

public class IdentityUserLoginConfiguration : IEntityTypeConfiguration<IdentityUserLogin<Guid>>
{
    public void Configure(EntityTypeBuilder<IdentityUserLogin<Guid>> b) => b.ToTable("user_logins");
}

public class IdentityUserTokenConfiguration : IEntityTypeConfiguration<IdentityUserToken<Guid>>
{
    public void Configure(EntityTypeBuilder<IdentityUserToken<Guid>> b) => b.ToTable("user_tokens");
}

public class IdentityRoleClaimConfiguration : IEntityTypeConfiguration<IdentityRoleClaim<Guid>>
{
    public void Configure(EntityTypeBuilder<IdentityRoleClaim<Guid>> b) => b.ToTable("role_claims");
}

public class RefreshTokenConfiguration : IEntityTypeConfiguration<RefreshToken>
{
    public void Configure(EntityTypeBuilder<RefreshToken> b)
    {
        b.Property(t => t.TokenHash).HasMaxLength(88).IsRequired();
        b.Property(t => t.CreatedByIp).HasMaxLength(45);
        b.Property(t => t.RevokedReason).HasMaxLength(40);
        b.HasIndex(t => t.TokenHash).IsUnique();
        b.HasIndex(t => t.FamilyId);
        b.HasIndex(t => new { t.UserId, t.RevokedAt });
        b.HasOne(t => t.User).WithMany().HasForeignKey(t => t.UserId);
    }
}
