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
            t.HasCheckConstraint("ck_priorities_resolution", "[resolution_minutes] > [first_response_minutes]");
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
