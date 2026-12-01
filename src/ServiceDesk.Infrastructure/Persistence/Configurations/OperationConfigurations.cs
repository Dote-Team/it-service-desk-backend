using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using ServiceDesk.Domain.Entities;

namespace ServiceDesk.Infrastructure.Persistence.Configurations;

public class NotificationConfiguration : IEntityTypeConfiguration<Notification>
{
    public void Configure(EntityTypeBuilder<Notification> b)
    {
        b.Property(x => x.Message).HasMaxLength(500).IsRequired();
        b.HasIndex(x => new { x.UserId, x.IsRead, x.CreatedAt });
        // The inbox: newest first for one user, read or not.
        b.HasIndex(x => new { x.UserId, x.CreatedAt }, "ix_notifications_user_created").IsDescending(false, true)
            .IncludeProperties(x => new { x.IsRead, x.Type, x.TicketId });
        b.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId);
        b.HasOne(x => x.Ticket).WithMany().HasForeignKey(x => x.TicketId);
    }
}

public class KbArticleConfiguration : IEntityTypeConfiguration<KbArticle>
{
    public void Configure(EntityTypeBuilder<KbArticle> b)
    {
        b.Property(x => x.Title).HasMaxLength(200).IsRequired();
        b.Property(x => x.Body).HasColumnType("nvarchar(max)").IsRequired();
        b.Property(x => x.ReviewNote).HasMaxLength(1000);
        b.Property(x => x.SearchText).HasColumnType("nvarchar(max)").IsRequired();
        b.HasIndex(x => new { x.Status, x.CategoryId });
        b.HasIndex(x => new { x.Status, x.HelpfulCount });
        // Explicitly not unique: Ticket.KbArticle and KbArticle.SourceTicket would otherwise be paired as a one-to-one.
        b.HasIndex(x => x.SourceTicketId).IsUnique(false);
        b.HasIndex(x => x.CommonIssueId);
        b.HasOne(x => x.CommonIssue).WithMany().HasForeignKey(x => x.CommonIssueId);
        b.HasOne(x => x.Priority).WithMany().HasForeignKey(x => x.PriorityId);
        b.HasOne(x => x.Category).WithMany().HasForeignKey(x => x.CategoryId);
        b.HasOne(x => x.SourceTicket).WithMany().HasForeignKey(x => x.SourceTicketId);
        b.HasOne(x => x.Author).WithMany().HasForeignKey(x => x.AuthorId);
        b.HasOne(x => x.ApprovedBy).WithMany().HasForeignKey(x => x.ApprovedById);
    }
}

public class KbArticleVoteConfiguration : IEntityTypeConfiguration<KbArticleVote>
{
    public void Configure(EntityTypeBuilder<KbArticleVote> b)
    {
        b.HasIndex(x => new { x.ArticleId, x.UserId }).IsUnique();
        b.HasOne(x => x.Article).WithMany(a => a.Votes).HasForeignKey(x => x.ArticleId);
        b.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId);
    }
}

public class KbSolutionConfiguration : IEntityTypeConfiguration<KbSolution>
{
    public void Configure(EntityTypeBuilder<KbSolution> b)
    {
        b.Property(x => x.Body).HasMaxLength(8000).IsRequired();
        b.HasIndex(x => x.ArticleId);
        b.HasOne(x => x.Article).WithMany(a => a.Solutions).HasForeignKey(x => x.ArticleId);
        b.HasOne(x => x.Author).WithMany().HasForeignKey(x => x.AuthorId);
    }
}

public class KbSolutionVoteConfiguration : IEntityTypeConfiguration<KbSolutionVote>
{
    public void Configure(EntityTypeBuilder<KbSolutionVote> b)
    {
        b.HasIndex(x => new { x.SolutionId, x.UserId }).IsUnique();
        b.HasOne(x => x.Solution).WithMany(s => s.Votes).HasForeignKey(x => x.SolutionId);
        b.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId);
    }
}

public class KbCommentConfiguration : IEntityTypeConfiguration<KbComment>
{
    public void Configure(EntityTypeBuilder<KbComment> b)
    {
        b.Property(x => x.Body).HasMaxLength(1000).IsRequired();
        b.HasIndex(x => new { x.ArticleId, x.CreatedAt });
        b.HasIndex(x => new { x.UserId, x.CreatedAt });
        b.HasOne(x => x.Article).WithMany(a => a.Comments).HasForeignKey(x => x.ArticleId);
        b.HasOne(x => x.Solution).WithMany().HasForeignKey(x => x.SolutionId);
        b.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId);
    }
}

public class AiSuggestionConfiguration : IEntityTypeConfiguration<AiSuggestion>
{
    public void Configure(EntityTypeBuilder<AiSuggestion> b)
    {
        b.Property(x => x.QueryText).HasMaxLength(2000);
        b.Property(x => x.SuggestedValue).HasMaxLength(4000).IsRequired();
        b.Property(x => x.ModelName).HasMaxLength(100);
        b.Property(x => x.Confidence).HasPrecision(5, 4);
        b.HasIndex(x => x.TicketId);
        b.HasIndex(x => new { x.SuggestionType, x.Outcome, x.CreatedAt });
        b.HasOne(x => x.Ticket).WithMany().HasForeignKey(x => x.TicketId);
        b.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId);
        b.HasOne(x => x.SourceTicket).WithMany().HasForeignKey(x => x.SourceTicketId);
        b.HasOne(x => x.SourceArticle).WithMany().HasForeignKey(x => x.SourceArticleId);
        b.HasOne(x => x.DecidedBy).WithMany().HasForeignKey(x => x.DecidedById);
    }
}

public class TextEmbeddingConfiguration : IEntityTypeConfiguration<TextEmbedding>
{
    public void Configure(EntityTypeBuilder<TextEmbedding> b)
    {
        b.Property(x => x.Model).HasMaxLength(100).IsRequired();
        // 384 floats (local model) = 1,536 bytes; 512 floats (fallback) = 2,048 bytes. Kept below 8,000 so it stays in-row.
        b.Property(x => x.Vector).HasMaxLength(4096).IsRequired();
        // One vector per source and model; also the lookup used to load a whole kind at once.
        b.HasIndex(x => new { x.SourceType, x.Model, x.SourceId }).IsUnique();
    }
}

public class ShiftConfiguration : IEntityTypeConfiguration<Shift>
{
    public void Configure(EntityTypeBuilder<Shift> b) => b.Property(x => x.Name).HasMaxLength(50).IsRequired();
}

public class ShiftAssignmentConfiguration : IEntityTypeConfiguration<ShiftAssignment>
{
    public void Configure(EntityTypeBuilder<ShiftAssignment> b)
    {
        b.HasIndex(x => new { x.WorkDate, x.ShiftId, x.UserId }).IsUnique();
        b.HasOne(x => x.Shift).WithMany().HasForeignKey(x => x.ShiftId);
        b.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId);
    }
}

public class ShiftSupervisorConfiguration : IEntityTypeConfiguration<ShiftSupervisor>
{
    public void Configure(EntityTypeBuilder<ShiftSupervisor> b)
    {
        b.ToTable("shift_supervisors");
        // One current supervisor per shift occurrence; ended rows are the history.
        b.HasIndex(x => new { x.WorkDate, x.ShiftId }).IsUnique().HasFilter("[ended_at] IS NULL")
            .HasDatabaseName("ux_shift_supervisors_current");
        b.HasIndex(x => new { x.UserId, x.WorkDate });
        b.HasOne(x => x.Shift).WithMany().HasForeignKey(x => x.ShiftId);
        b.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId);
        b.HasOne(x => x.AssignedBy).WithMany().HasForeignKey(x => x.AssignedById);
        b.HasOne(x => x.EndedBy).WithMany().HasForeignKey(x => x.EndedById);
    }
}

public class ShiftHandoverConfiguration : IEntityTypeConfiguration<ShiftHandover>
{
    public void Configure(EntityTypeBuilder<ShiftHandover> b)
    {
        b.Property(x => x.Summary).HasMaxLength(4000);
        b.Property(x => x.Report).HasColumnType("nvarchar(max)");
        b.HasIndex(x => new { x.Status, x.ToUserId });
        b.HasIndex(x => new { x.HandoverDate, x.FromShiftId });
        b.HasOne(x => x.FromShift).WithMany().HasForeignKey(x => x.FromShiftId);
        b.HasOne(x => x.ToShift).WithMany().HasForeignKey(x => x.ToShiftId);
        b.HasOne(x => x.FromUser).WithMany().HasForeignKey(x => x.FromUserId);
        b.HasOne(x => x.ToUser).WithMany().HasForeignKey(x => x.ToUserId);
        b.HasOne(x => x.Supervisor).WithMany().HasForeignKey(x => x.SupervisorId);
        b.HasMany(x => x.Items).WithOne(i => i.Handover).HasForeignKey(i => i.HandoverId);
    }
}

public class HandoverItemConfiguration : IEntityTypeConfiguration<HandoverItem>
{
    public void Configure(EntityTypeBuilder<HandoverItem> b)
    {
        b.Property(x => x.Note).HasMaxLength(1000).IsRequired();
        b.HasIndex(x => new { x.HandoverId, x.TicketId }).IsUnique();
        // Only the handover owns its items; a ticket must never take handover history with it.
        b.HasOne(x => x.Ticket).WithMany().HasForeignKey(x => x.TicketId).OnDelete(DeleteBehavior.Restrict);
    }
}

public class AuditLogConfiguration : IEntityTypeConfiguration<AuditLog>
{
    public void Configure(EntityTypeBuilder<AuditLog> b)
    {
        b.Property(x => x.Entity).HasMaxLength(100).IsRequired();
        b.Property(x => x.EntityId).HasMaxLength(50);
        b.Property(x => x.Action).HasMaxLength(50).IsRequired();
        b.Property(x => x.Details).HasColumnType("nvarchar(max)");
        b.Property(x => x.IpAddress).HasMaxLength(45);
        b.HasIndex(x => new { x.Entity, x.EntityId });
        b.HasIndex(x => x.CreatedAt);
        b.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId);
        b.ToTable(t => t.HasCheckConstraint("ck_audit_logs_details_json", "[details] IS NULL OR ISJSON([details]) = 1"));
    }
}
