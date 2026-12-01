using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using ServiceDesk.Domain.Entities;

namespace ServiceDesk.Infrastructure.Persistence.Configurations;

public class TicketConfiguration : IEntityTypeConfiguration<Ticket>
{
    public void Configure(EntityTypeBuilder<Ticket> b)
    {
        b.Property(x => x.TicketNumber).HasMaxLength(20).IsRequired();
        b.Property(x => x.Title).HasMaxLength(200).IsRequired();
        b.Property(x => x.Description).HasMaxLength(4000).IsRequired();
        b.Property(x => x.ContactPhone).HasMaxLength(30);
        b.Property(x => x.Location).HasMaxLength(200);
        b.Property(x => x.ResolutionSummary).HasMaxLength(2000);
        b.Property(x => x.RowVersion).IsRowVersion();

        b.HasIndex(x => x.TicketNumber).IsUnique();
        b.HasIndex(x => new { x.StatusId, x.PriorityId });
        b.HasIndex(x => x.OwnerId);
        b.HasIndex(x => x.AssigneeId);
        b.HasIndex(x => new { x.RequesterId, x.CreatedAt });
        b.HasIndex(x => x.AssignedUnitId);
        // Small, hot indexes for the SLA job and the "stale tickets" KPI: only open tickets.
        b.HasIndex(x => x.FirstResponseDueAt).HasFilter("[closed_at] IS NULL AND [first_responded_at] IS NULL");
        b.HasIndex(x => x.ResolutionDueAt).HasFilter("[closed_at] IS NULL");
        b.HasIndex(x => x.LastActivityAt).HasFilter("[closed_at] IS NULL");
        // Open work of a unit (boards, counts, scope), and the period filters of the reports and KPIs.
        b.HasIndex(x => x.AssignedUnitId, "ix_tickets_open_unit").HasFilter("[closed_at] IS NULL")
            .IncludeProperties(x => new { x.PriorityId, x.ResolutionDueAt, x.SlaPausedAt, x.OwnerId, x.AssigneeId, x.RequesterId });
        b.HasIndex(x => x.CreatedAt, "ix_tickets_created_at")
            .IncludeProperties(x => new { x.Channel, x.PriorityId, x.CategoryId, x.DuplicateOfId });
        b.HasIndex(x => x.ResolvedAt, "ix_tickets_resolved_at").HasFilter("[resolved_at] IS NOT NULL")
            .IncludeProperties(x => new { x.PriorityId, x.OwnerId, x.CreatedAt, x.ResponseBreached, x.ResolutionBreached, x.EscalationCount, x.ReopenCount });
        b.HasIndex(x => x.ClosedAt, "ix_tickets_closed_at").HasFilter("[closed_at] IS NOT NULL");

        b.HasOne(x => x.Requester).WithMany().HasForeignKey(x => x.RequesterId);
        b.HasOne(x => x.OpenedBy).WithMany().HasForeignKey(x => x.OpenedById);
        b.HasOne(x => x.Owner).WithMany().HasForeignKey(x => x.OwnerId);
        b.HasOne(x => x.Assignee).WithMany().HasForeignKey(x => x.AssigneeId);
        b.HasOne(x => x.AssignedUnit).WithMany().HasForeignKey(x => x.AssignedUnitId);
        b.HasOne(x => x.CommonIssue).WithMany().HasForeignKey(x => x.CommonIssueId);
        b.HasOne(x => x.KbArticle).WithMany().HasForeignKey(x => x.KbArticleId);
        b.HasIndex(x => x.KbArticleId).HasFilter("[kb_article_id] IS NOT NULL");
        b.HasOne(x => x.Category).WithMany().HasForeignKey(x => x.CategoryId);
        b.HasOne(x => x.Priority).WithMany().HasForeignKey(x => x.PriorityId);
        b.HasOne(x => x.Status).WithMany().HasForeignKey(x => x.StatusId);
        b.HasOne(x => x.DuplicateOf).WithMany().HasForeignKey(x => x.DuplicateOfId);

        b.ToTable(t =>
        {
            t.HasCheckConstraint("ck_tickets_tier", "[current_tier] BETWEEN 1 AND 3");
            t.HasCheckConstraint("ck_tickets_not_own_duplicate", "[duplicate_of_id] IS NULL OR [duplicate_of_id] <> [id]");
        });
    }
}

public class TicketUpdateConfiguration : IEntityTypeConfiguration<TicketUpdate>
{
    public void Configure(EntityTypeBuilder<TicketUpdate> b)
    {
        b.Property(x => x.Body).HasMaxLength(4000);
        b.HasIndex(x => new { x.TicketId, x.CreatedAt });
        // "Did this person take up work between X and Y" (pickup violations).
        b.HasIndex(x => new { x.AuthorId, x.UpdateType, x.CreatedAt }, "ix_ticket_updates_author_type_created");
        b.HasOne(x => x.Ticket).WithMany(t => t.Updates).HasForeignKey(x => x.TicketId);
        b.HasOne(x => x.Author).WithMany().HasForeignKey(x => x.AuthorId);
        b.HasOne(x => x.OldStatus).WithMany().HasForeignKey(x => x.OldStatusId);
        b.HasOne(x => x.NewStatus).WithMany().HasForeignKey(x => x.NewStatusId);
        b.HasOne(x => x.OldPriority).WithMany().HasForeignKey(x => x.OldPriorityId);
        b.HasOne(x => x.NewPriority).WithMany().HasForeignKey(x => x.NewPriorityId);
        b.HasOne(x => x.Template).WithMany().HasForeignKey(x => x.TemplateId);
    }
}

public class TicketAttachmentConfiguration : IEntityTypeConfiguration<TicketAttachment>
{
    public void Configure(EntityTypeBuilder<TicketAttachment> b)
    {
        b.Property(x => x.FileName).HasMaxLength(255).IsRequired();
        b.Property(x => x.FilePath).HasMaxLength(400).IsRequired();
        b.Property(x => x.MimeType).HasMaxLength(100).IsRequired();
        b.Property(x => x.Checksum).HasMaxLength(64).IsRequired();
        b.HasIndex(x => x.TicketId);
        b.HasOne(x => x.Ticket).WithMany(t => t.Attachments).HasForeignKey(x => x.TicketId);
        b.HasOne(x => x.Update).WithMany().HasForeignKey(x => x.UpdateId);
        b.HasOne(x => x.UploadedBy).WithMany().HasForeignKey(x => x.UploadedById);
    }
}

public class EscalationConfiguration : IEntityTypeConfiguration<Escalation>
{
    public void Configure(EntityTypeBuilder<Escalation> b)
    {
        b.Property(x => x.ReasonNote).HasMaxLength(1000);
        b.Property(x => x.StepsTried).HasMaxLength(2000);
        b.HasIndex(x => x.TicketId);
        b.HasOne(x => x.Ticket).WithMany().HasForeignKey(x => x.TicketId);
        b.HasOne(x => x.FromUser).WithMany().HasForeignKey(x => x.FromUserId);
        b.HasOne(x => x.ToUser).WithMany().HasForeignKey(x => x.ToUserId);
        b.HasOne(x => x.ToUnit).WithMany().HasForeignKey(x => x.ToUnitId);
        b.HasOne(x => x.Reason).WithMany().HasForeignKey(x => x.ReasonId);
        // Target: a person, a team, or simply the next tier's pool.
        b.ToTable(t => t.HasCheckConstraint("ck_escalations_target",
            "[to_user_id] IS NOT NULL OR [to_unit_id] IS NOT NULL OR [to_tier] > [from_tier]"));
        b.ToTable(t => t.HasCheckConstraint("ck_escalations_tiers", "[from_tier] BETWEEN 1 AND 3 AND [to_tier] BETWEEN 1 AND 3"));
    }
}

public class FieldVisitConfiguration : IEntityTypeConfiguration<FieldVisit>
{
    public void Configure(EntityTypeBuilder<FieldVisit> b)
    {
        b.Property(x => x.Location).HasMaxLength(200);
        b.Property(x => x.Report).HasMaxLength(4000);
        b.HasIndex(x => x.TicketId);
        b.HasIndex(x => new { x.TechnicianId, x.ScheduledAt });
        b.HasOne(x => x.Ticket).WithMany().HasForeignKey(x => x.TicketId);
        b.HasOne(x => x.Technician).WithMany().HasForeignKey(x => x.TechnicianId);
    }
}

public class SlaEventConfiguration : IEntityTypeConfiguration<SlaEvent>
{
    public void Configure(EntityTypeBuilder<SlaEvent> b)
    {
        // The SLA job may run repeatedly; each event type is recorded once per ticket.
        b.HasIndex(x => new { x.TicketId, x.EventType }).IsUnique();
        b.HasOne(x => x.Ticket).WithMany().HasForeignKey(x => x.TicketId);
        b.HasOne(x => x.NotifiedUser).WithMany().HasForeignKey(x => x.NotifiedUserId);
    }
}

public class TicketRatingConfiguration : IEntityTypeConfiguration<TicketRating>
{
    public void Configure(EntityTypeBuilder<TicketRating> b)
    {
        b.Property(x => x.Comment).HasMaxLength(1000);
        b.HasIndex(x => x.TicketId).IsUnique();
        b.HasOne(x => x.Ticket).WithMany().HasForeignKey(x => x.TicketId);
        b.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId);
        b.ToTable(t => t.HasCheckConstraint("ck_ticket_ratings_score", "[score] BETWEEN 1 AND 5"));
    }
}

public class TemplateConfiguration : IEntityTypeConfiguration<Template>
{
    public void Configure(EntityTypeBuilder<Template> b)
    {
        b.Property(x => x.Name).HasMaxLength(150).IsRequired();
        b.Property(x => x.Body).HasMaxLength(4000).IsRequired();
        b.HasIndex(x => new { x.Type, x.IsActive });
    }
}
