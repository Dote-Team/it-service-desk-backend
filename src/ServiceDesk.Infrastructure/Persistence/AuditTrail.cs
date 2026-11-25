using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using ServiceDesk.Domain.Entities;

namespace ServiceDesk.Infrastructure.Persistence;

/// <summary>
/// Decides what goes into audit_logs: security- and governance-relevant changes only
/// (accounts, roles, settings, reference data, ticket ownership/status/priority, KB publishing, shifts).
/// Ticket conversation history already lives in ticket_updates and is not duplicated here.
/// </summary>
internal static class AuditTrail
{
    private static readonly Dictionary<Type, string[]?> Audited = new()
    {
        // null = every property except the global ignore list.
        [typeof(AppUser)] = null,
        [typeof(AppUserRole)] = null,
        [typeof(AppRole)] = null,
        [typeof(Permission)] = null,
        [typeof(RolePermission)] = null,
        [typeof(UserPermission)] = null,
        [typeof(ShiftSupervisor)] = null,
        [typeof(SystemSetting)] = null,
        [typeof(Priority)] = null,
        [typeof(TicketStatus)] = null,
        [typeof(Category)] = null,
        [typeof(Unit)] = null,
        [typeof(Organization)] = null,
        [typeof(Template)] = null,
        [typeof(EscalationReason)] = null,
        [typeof(ShiftAssignment)] = null,
        [typeof(Ticket)] = [nameof(Ticket.StatusId), nameof(Ticket.PriorityId), nameof(Ticket.OwnerId), nameof(Ticket.AssigneeId),
            nameof(Ticket.AssignedUnitId), nameof(Ticket.CurrentTier), nameof(Ticket.CategoryId), nameof(Ticket.DuplicateOfId)],
        [typeof(KbArticle)] = [nameof(KbArticle.Status), nameof(KbArticle.Title), nameof(KbArticle.ApprovedById)],
        [typeof(ShiftHandover)] = [nameof(ShiftHandover.Status), nameof(ShiftHandover.ToUserId), nameof(ShiftHandover.SupervisorId)],
    };

    // Secrets and noise never go into the log.
    private static readonly HashSet<string> Ignored =
    [
        nameof(AppUser.PasswordHash), nameof(AppUser.SecurityStamp), nameof(AppUser.ConcurrencyStamp),
        nameof(AppUser.NormalizedEmail), nameof(AppUser.NormalizedUserName), nameof(AppUser.AccessFailedCount),
        nameof(AppUser.LastLoginAt), nameof(AppRole.NormalizedName), "CreatedAt", "UpdatedAt", "RowVersion",
    ];

    private static readonly JsonSerializerOptions Json = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public sealed record Pending(EntityEntry Entry, string Entity, string Action, Dictionary<string, object?> Changes);

    public static List<Pending> Capture(ChangeTracker tracker)
    {
        var list = new List<Pending>();
        foreach (var entry in tracker.Entries())
        {
            if (entry.State is not (EntityState.Added or EntityState.Modified or EntityState.Deleted)) continue;
            if (!Audited.TryGetValue(entry.Metadata.ClrType, out var only)) continue;

            var changes = new Dictionary<string, object?>();
            // Composite keys (role_permissions, user_permissions) don't fit entity_id: keep their parts in the details.
            var compositeKey = entry.Metadata.FindPrimaryKey()?.Properties.Count > 1;
            foreach (var p in entry.Properties)
            {
                var name = p.Metadata.Name;
                if (Ignored.Contains(name) || (only is not null && !only.Contains(name))) continue;

                switch (entry.State)
                {
                    case EntityState.Added when p.CurrentValue is not null && (compositeKey || !p.Metadata.IsPrimaryKey()):
                        changes[name] = p.CurrentValue;
                        break;
                    case EntityState.Deleted when compositeKey || !p.Metadata.IsPrimaryKey():
                        changes[name] = p.OriginalValue;
                        break;
                    case EntityState.Modified when p.IsModified && !Equals(p.OriginalValue, p.CurrentValue):
                        changes[name] = new { old = p.OriginalValue, @new = p.CurrentValue };
                        break;
                }
            }

            // A modification that only touched ignored properties (e.g. last login) is not worth a row.
            if (entry.State == EntityState.Modified && changes.Count == 0) continue;
            var action = entry.State switch { EntityState.Added => "Created", EntityState.Deleted => "Deleted", _ => "Updated" };
            list.Add(new Pending(entry, entry.Metadata.ClrType.Name, action, changes));
        }
        return list;
    }

    /// <summary>Builds the rows after saving, when generated keys (new ids) are known.</summary>
    public static IEnumerable<AuditLog> ToLogs(IEnumerable<Pending> pending, Guid? userId, string? ip, DateTime now) =>
        pending.Select(p => new AuditLog
        {
            UserId = userId,
            Entity = p.Entity,
            EntityId = KeyOf(p.Entry),
            Action = p.Action,
            Details = p.Changes.Count == 0 ? null : JsonSerializer.Serialize(p.Changes, Json),
            IpAddress = ip,
            CreatedAt = now,
        });

    private static string? KeyOf(EntityEntry entry)
    {
        var key = entry.Metadata.FindPrimaryKey();
        if (key is null) return null;
        var values = key.Properties.Select(p => entry.Property(p.Name).CurrentValue?.ToString());
        var id = string.Join("/", values);
        return id.Length > 50 ? id[..50] : id;
    }
}
