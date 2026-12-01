using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using ServiceDesk.Domain.Entities;

namespace ServiceDesk.Infrastructure.Persistence.Configurations;

public class OrganizationConfiguration : IEntityTypeConfiguration<Organization>
{
    public void Configure(EntityTypeBuilder<Organization> b)
    {
        b.Property(x => x.Name).HasMaxLength(150).IsRequired();
        b.Property(x => x.ContactPhone).HasMaxLength(30);
        b.HasIndex(x => x.Name).IsUnique();
    }
}

public class UnitConfiguration : IEntityTypeConfiguration<Unit>
{
    public void Configure(EntityTypeBuilder<Unit> b)
    {
        b.Property(x => x.Name).HasMaxLength(150).IsRequired();
        b.Property(x => x.Location).HasMaxLength(200);
        b.HasOne(x => x.Parent).WithMany().HasForeignKey(x => x.ParentId);
    }
}

public class PriorityConfiguration : IEntityTypeConfiguration<Priority>
{
    public void Configure(EntityTypeBuilder<Priority> b)
    {
        b.Property(x => x.Code).HasMaxLength(5).IsRequired();
        b.Property(x => x.Name).HasMaxLength(50).IsRequired();
        b.HasIndex(x => x.Code).IsUnique();
        b.ToTable(t =>
        {
            t.HasCheckConstraint("ck_priorities_first_response", "[first_response_minutes] > 0");
            t.HasCheckConstraint("ck_priorities_resolution", "[resolution_minutes] >= [first_response_minutes]");
        });
    }
}

public class CategoryConfiguration : IEntityTypeConfiguration<Category>
{
    public void Configure(EntityTypeBuilder<Category> b)
    {
        b.Property(x => x.Name).HasMaxLength(100).IsRequired();
        b.HasOne(x => x.Parent).WithMany().HasForeignKey(x => x.ParentId);
        b.HasOne(x => x.DefaultPriority).WithMany().HasForeignKey(x => x.DefaultPriorityId);
        b.HasOne(x => x.DefaultUnit).WithMany().HasForeignKey(x => x.DefaultUnitId);
    }
}

public class CommonIssueConfiguration : IEntityTypeConfiguration<CommonIssue>
{
    public void Configure(EntityTypeBuilder<CommonIssue> b)
    {
        b.HasOne(x => x.Priority).WithMany().HasForeignKey(x => x.PriorityId);
        b.Property(x => x.Title).HasMaxLength(200).IsRequired();
        b.Property(x => x.Solution).HasMaxLength(2000).IsRequired();
        b.Property(x => x.Verification).HasMaxLength(1000);
        b.Property(x => x.Group).HasMaxLength(100);
        b.Property(x => x.SearchText).HasMaxLength(4000).IsRequired();
        b.HasOne(x => x.Category).WithMany().HasForeignKey(x => x.CategoryId);
        b.HasIndex(x => new { x.IsActive, x.Group, x.SortOrder });
    }
}

public class PickupViolationConfiguration : IEntityTypeConfiguration<PickupViolation>
{
    public void Configure(EntityTypeBuilder<PickupViolation> b)
    {
        b.HasOne(x => x.Ticket).WithMany().HasForeignKey(x => x.TicketId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId);
        b.HasOne(x => x.Unit).WithMany().HasForeignKey(x => x.UnitId);
        b.HasIndex(x => new { x.Status, x.DueAt });
        b.HasIndex(x => new { x.UserId, x.Status });
        b.HasIndex(x => new { x.TicketId, x.UserId }).IsUnique();
    }
}

public class ActivityLogConfiguration : IEntityTypeConfiguration<ActivityLog>
{
    public void Configure(EntityTypeBuilder<ActivityLog> b)
    {
        b.Property(x => x.Id).UseIdentityColumn();
        b.Property(x => x.UserName).HasMaxLength(256);
        b.Property(x => x.FullName).HasMaxLength(200);
        b.Property(x => x.Role).HasMaxLength(100);
        b.Property(x => x.IpAddress).HasMaxLength(64);
        b.Property(x => x.UserAgent).HasMaxLength(300);
        b.Property(x => x.Method).HasMaxLength(10).IsRequired();
        b.Property(x => x.Path).HasMaxLength(400).IsRequired();
        b.Property(x => x.Query).HasMaxLength(1000);
        b.Property(x => x.Action).HasMaxLength(100).IsRequired();
        b.Property(x => x.Category).HasMaxLength(50).IsRequired();
        b.Property(x => x.Description).HasMaxLength(300).IsRequired();
        b.Property(x => x.EntityType).HasMaxLength(50);
        b.Property(x => x.EntityId).HasMaxLength(64);
        b.Property(x => x.ErrorCode).HasMaxLength(100);
        b.Property(x => x.ErrorMessage).HasMaxLength(500);
        b.Property(x => x.RequestBody).HasMaxLength(4000);
        b.Property(x => x.TraceId).HasMaxLength(64);
        // No foreign key to users: the log outlives accounts and is written in bulk by a background writer.
        b.HasIndex(x => x.OccurredAt);
        b.HasIndex(x => new { x.UserId, x.OccurredAt });
        b.HasIndex(x => new { x.EntityType, x.EntityId });
        b.HasIndex(x => new { x.Category, x.OccurredAt });
    }
}

public class SlaExtensionConfiguration : IEntityTypeConfiguration<SlaExtension>
{
    public void Configure(EntityTypeBuilder<SlaExtension> b)
    {
        b.Property(x => x.Reason).HasMaxLength(1000).IsRequired();
        b.Property(x => x.ShiftName).HasMaxLength(100);
        b.HasOne(x => x.Ticket).WithMany().HasForeignKey(x => x.TicketId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId);
        b.HasOne(x => x.Unit).WithMany().HasForeignKey(x => x.UnitId);
        // Once per ticket: the database refuses a second extension even from two simultaneous requests.
        b.HasIndex(x => x.TicketId).IsUnique();
        b.HasIndex(x => x.CreatedAt);
        b.HasIndex(x => new { x.UserId, x.CreatedAt });
        b.ToTable(t => t.HasCheckConstraint("ck_sla_extensions_minutes", "[minutes] BETWEEN 1 AND 240"));
    }
}

public class TicketStatusConfiguration : IEntityTypeConfiguration<TicketStatus>
{
    public void Configure(EntityTypeBuilder<TicketStatus> b)
    {
        b.Property(x => x.Code).HasMaxLength(40).IsRequired();
        b.Property(x => x.Name).HasMaxLength(100).IsRequired();
        b.Property(x => x.RequesterLabel).HasMaxLength(100).IsRequired();
        b.HasIndex(x => x.Code).IsUnique();
    }
}

public class EscalationReasonConfiguration : IEntityTypeConfiguration<EscalationReason>
{
    public void Configure(EntityTypeBuilder<EscalationReason> b) =>
        b.Property(x => x.Name).HasMaxLength(150).IsRequired();
}

public class SystemSettingConfiguration : IEntityTypeConfiguration<SystemSetting>
{
    public void Configure(EntityTypeBuilder<SystemSetting> b)
    {
        b.HasKey(x => x.Key);
        b.Property(x => x.Key).HasMaxLength(100);
        b.Property(x => x.Value).HasMaxLength(500).IsRequired();
        b.Property(x => x.Description).HasMaxLength(500);
        b.HasOne<AppUser>().WithMany().HasForeignKey(x => x.UpdatedById);
    }
}
