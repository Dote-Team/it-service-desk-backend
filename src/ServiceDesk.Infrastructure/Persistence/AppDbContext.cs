using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using ServiceDesk.Application.Common;
using ServiceDesk.Application.Features.Notifications;
using ServiceDesk.Domain.Common;
using ServiceDesk.Domain.Entities;

namespace ServiceDesk.Infrastructure.Persistence;

public class AppDbContext(
    DbContextOptions<AppDbContext> options, TimeProvider clock, IRealtimePublisher realtime, ICurrentUser currentUser)
    : IdentityDbContext<AppUser, AppRole, Guid,
        IdentityUserClaim<Guid>, AppUserRole, IdentityUserLogin<Guid>,
        IdentityRoleClaim<Guid>, IdentityUserToken<Guid>>(options), IAppDbContext
{
    public const string TicketNumberSequence = "ticket_number_seq";

    /// <summary>Bulk imports (e.g. the data generator) switch this off so they don't write an audit row per record.</summary>
    public bool AuditEnabled { get; set; } = true;

    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();
    public DbSet<Permission> Permissions => Set<Permission>();
    public DbSet<RolePermission> RolePermissions => Set<RolePermission>();
    public DbSet<UserPermission> UserPermissions => Set<UserPermission>();
    public DbSet<ShiftSupervisor> ShiftSupervisors => Set<ShiftSupervisor>();
    public DbSet<Organization> Organizations => Set<Organization>();
    public DbSet<Unit> Units => Set<Unit>();
    public DbSet<Priority> Priorities => Set<Priority>();
    public DbSet<Category> Categories => Set<Category>();
    public DbSet<CommonIssue> CommonIssues => Set<CommonIssue>();
    public DbSet<PickupViolation> PickupViolations => Set<PickupViolation>();
    public DbSet<SlaExtension> SlaExtensions => Set<SlaExtension>();
    public DbSet<ActivityLog> ActivityLogs => Set<ActivityLog>();
    public DbSet<TicketStatus> TicketStatuses => Set<TicketStatus>();
    public DbSet<EscalationReason> EscalationReasons => Set<EscalationReason>();
    public DbSet<SystemSetting> SystemSettings => Set<SystemSetting>();
    public DbSet<Ticket> Tickets => Set<Ticket>();
    public DbSet<TicketUpdate> TicketUpdates => Set<TicketUpdate>();
    public DbSet<TicketAttachment> TicketAttachments => Set<TicketAttachment>();
    public DbSet<Escalation> Escalations => Set<Escalation>();
    public DbSet<FieldVisit> FieldVisits => Set<FieldVisit>();
    public DbSet<SlaEvent> SlaEvents => Set<SlaEvent>();
    public DbSet<TicketRating> TicketRatings => Set<TicketRating>();
    public DbSet<Template> Templates => Set<Template>();
    public DbSet<Notification> Notifications => Set<Notification>();
    public DbSet<KbArticle> KbArticles => Set<KbArticle>();
    public DbSet<KbArticleVote> KbArticleVotes => Set<KbArticleVote>();
    public DbSet<KbSolution> KbSolutions => Set<KbSolution>();
    public DbSet<KbSolutionVote> KbSolutionVotes => Set<KbSolutionVote>();
    public DbSet<KbComment> KbComments => Set<KbComment>();
    public DbSet<AiSuggestion> AiSuggestions => Set<AiSuggestion>();
    public DbSet<Shift> Shifts => Set<Shift>();
    public DbSet<ShiftAssignment> ShiftAssignments => Set<ShiftAssignment>();
    public DbSet<ShiftHandover> ShiftHandovers => Set<ShiftHandover>();
    public DbSet<HandoverItem> HandoverItems => Set<HandoverItem>();
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();
    public DbSet<TextEmbedding> TextEmbeddings => Set<TextEmbedding>();

    protected override void ConfigureConventions(ModelConfigurationBuilder builder)
    {
        // Enums as readable strings; strings default to nvarchar(256) unless configured otherwise.
        builder.Properties<Enum>().HaveConversion<string>().HaveMaxLength(40);
        builder.Properties<string>().HaveMaxLength(256);

        // Every DateTime is stored and read back as UTC.
        builder.Properties<DateTime>().HaveConversion<UtcDateTimeConverter>();
        builder.Properties<DateTime?>().HaveConversion<NullableUtcDateTimeConverter>();
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        modelBuilder.HasSequence<int>(TicketNumberSequence).StartsAt(10001);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(AppDbContext).Assembly);

        // SQL Server rejects multiple cascade paths, and history must never vanish:
        // default every FK to NO ACTION, then opt in to cascade where a child is owned by its parent.
        foreach (var fk in modelBuilder.Model.GetEntityTypes().SelectMany(e => e.GetForeignKeys()))
        {
            if (!fk.IsOwnership && !CascadeAllowed.Contains(fk.DeclaringEntityType.ClrType))
                fk.DeleteBehavior = DeleteBehavior.Restrict;
        }
    }

    /// <summary>Children deleted together with their principal.</summary>
    private static readonly HashSet<Type> CascadeAllowed =
    [
        typeof(IdentityUserClaim<Guid>), typeof(IdentityUserLogin<Guid>), typeof(IdentityUserToken<Guid>),
        typeof(IdentityRoleClaim<Guid>), typeof(AppUserRole), typeof(RefreshToken),
        typeof(RolePermission), typeof(UserPermission), typeof(HandoverItem), typeof(KbArticleVote), typeof(KbSolutionVote),
    ];

    public void DiscardChanges() => ChangeTracker.Clear();

    public async Task<T> InTransactionAsync<T>(Func<Task<T>> work, CancellationToken ct)
    {
        if (Database.CurrentTransaction is not null) return await work();
        await using var tx = await Database.BeginTransactionAsync(ct);
        var result = await work();
        await tx.CommitAsync(CancellationToken.None);
        return result;
    }

    public override async Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        foreach (var entry in ChangeTracker.Entries())
        {
            if (entry.State == EntityState.Added)
            {
                var created = entry.Metadata.FindProperty("CreatedAt");
                if (created is not null && entry.Property("CreatedAt").CurrentValue is DateTime dt && dt == default)
                    entry.Property("CreatedAt").CurrentValue = now;
            }
            else if (entry.State == EntityState.Modified && entry.Entity is IHasTimestamps ts)
            {
                ts.UpdatedAt = now;
            }
        }

        // Captured before saving (states reset afterwards); published only once the data is committed.
        var notifications = ChangeTracker.Entries<Notification>()
            .Where(e => e.State == EntityState.Added).Select(e => e.Entity).ToList();
        var tickets = ChangeTracker.Entries<Ticket>()
            .Where(e => e.State is EntityState.Added or EntityState.Modified).Select(e => e.Entity).ToList();
        var audit = AuditEnabled ? AuditTrail.Capture(ChangeTracker) : [];

        int result;
        if (audit.Count == 0)
        {
            result = await base.SaveChangesAsync(cancellationToken);
        }
        else
        {
            // The change and its audit rows commit together (audit written second so new rows have their ids).
            var own = Database.CurrentTransaction is null
                ? await Database.BeginTransactionAsync(cancellationToken)
                : null;
            try
            {
                result = await base.SaveChangesAsync(cancellationToken);
                AuditLogs.AddRange(AuditTrail.ToLogs(audit, currentUser.UserId, currentUser.IpAddress, now));
                await base.SaveChangesAsync(CancellationToken.None);
                if (own is not null) await own.CommitAsync(CancellationToken.None);
            }
            finally
            {
                if (own is not null) await own.DisposeAsync();
            }
        }

        if (notifications.Count > 0 || tickets.Count > 0)
            await realtime.PublishAsync(BuildBatch(notifications, tickets), CancellationToken.None);
        return result;
    }

    private RealtimeBatch BuildBatch(List<Notification> notifications, List<Ticket> tickets)
    {
        // One lookup table per batch (a system job can save thousands of notifications for thousands of tickets).
        var numbers = new Dictionary<Guid, string>();
        foreach (var t in Tickets.Local) numbers.TryAdd(t.Id, t.TicketNumber);
        string? NumberOf(Guid? ticketId, Ticket? nav) =>
            nav?.TicketNumber ?? (ticketId is { } id && numbers.TryGetValue(id, out var n) ? n : null);

        return new RealtimeBatch(
            notifications.Select(n => new UserNotification(n.UserId, new NotificationDto(
                n.Id, n.Type, n.Message, n.TicketId ?? n.Ticket?.Id, NumberOf(n.TicketId, n.Ticket), n.IsRead, n.CreatedAt))).ToList(),
            tickets.Select(t => new TicketChange(t.Id, t.TicketNumber, t.RequesterId, t.OwnerId, t.AssigneeId, t.Status?.Code)).ToList());
    }

    Task<int> IAppDbContext.SaveChangesAsync(CancellationToken ct) => SaveChangesAsync(ct);
}

// Local values are converted; Unspecified values are assumed to already be UTC.
internal sealed class UtcDateTimeConverter() : ValueConverter<DateTime, DateTime>(
    v => v.Kind == DateTimeKind.Local ? v.ToUniversalTime() : DateTime.SpecifyKind(v, DateTimeKind.Utc),
    v => DateTime.SpecifyKind(v, DateTimeKind.Utc));

internal sealed class NullableUtcDateTimeConverter() : ValueConverter<DateTime?, DateTime?>(
    v => v == null ? v
        : v.Value.Kind == DateTimeKind.Local ? v.Value.ToUniversalTime() : DateTime.SpecifyKind(v.Value, DateTimeKind.Utc),
    v => v == null ? v : DateTime.SpecifyKind(v.Value, DateTimeKind.Utc));
