using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using ServiceDesk.Application.Common;
using ServiceDesk.Application.Features.Shifts;
using ServiceDesk.Domain.Constants;
using ServiceDesk.Domain.Entities;
using ServiceDesk.Domain.Enums;

namespace ServiceDesk.Application.Features.Violations;

// ---------------- DTOs ----------------

public record ViolationTicketRef(Guid Id, string TicketNumber, string Title);
public record ViolationUserRef(Guid Id, string FullName);

public record PickupViolationDto(
    Guid Id, ViolationTicketRef Ticket, ViolationUserRef User, string? Unit,
    DateTime TicketCreatedAt, DateTime? RaisedAt, int OnDutyCount, ViolationUserRef? TakenBy, DateTime? TakenAt);

public class PickupViolationQuery
{
    public DateTime? From { get; set; }
    public DateTime? To { get; set; }
    public Guid? UserId { get; set; }
}

public record ViolationSummaryItem(ViolationUserRef User, int Count);

// ---------------- Intake + watch ----------------

/// <summary>
/// The ticket intake rules: every new ticket lands in the intake unit (التقني, setting Tickets.IntakeUnitId), and the free
/// members of the shift on duty are put on watch for picking it up (مخالفات الاستلام).
/// </summary>
public interface ITicketIntake
{
    Task<Guid?> IntakeUnitIdAsync(CancellationToken ct);

    /// <summary>Records the free on-duty members of the intake unit for a ticket just created (saved with the caller).</summary>
    Task WatchPickupAsync(Ticket ticket, DateTime now, CancellationToken ct);
}

public class TicketIntake(IAppDbContext db, ISettingsProvider settings, IShiftService shifts) : ITicketIntake
{
    public async Task<Guid?> IntakeUnitIdAsync(CancellationToken ct)
    {
        var raw = await settings.GetStringAsync(SettingKeys.IntakeUnitId, "", ct);
        return Guid.TryParse(raw, out var id) && await db.Units.AnyAsync(u => u.Id == id && u.IsActive, ct) ? id : null;
    }

    public async Task WatchPickupAsync(Ticket ticket, DateTime now, CancellationToken ct)
    {
        if (ticket.AssignedUnitId is not { } unitId) return;
        var minutes = await settings.GetIntAsync(SettingKeys.PickupViolationMinutes, 15, ct);
        var minMembers = await settings.GetIntAsync(SettingKeys.PickupViolationMinShift, 3, ct);
        if (minutes <= 0) return;

        var onDuty = await shifts.OnDutyUserIdsAsync(now, includeStandby: false, ct);
        if (onDuty.Count == 0) return;
        var members = await db.SupportStaff().Where(u => onDuty.Contains(u.Id) && u.UnitId == unitId)
            .Select(u => u.Id).ToListAsync(ct);
        if (members.Count < minMembers) return;

        // Free = holds no open ticket (as owner or as the one executing it) at the moment this ticket arrives.
        var busy = await db.Tickets.Where(t => !t.Status.IsClosed
                && ((t.OwnerId != null && members.Contains(t.OwnerId.Value)) || (t.AssigneeId != null && members.Contains(t.AssigneeId.Value))))
            .Select(t => new[] { t.OwnerId, t.AssigneeId }).ToListAsync(ct);
        var busyIds = busy.SelectMany(x => x).OfType<Guid>().ToHashSet();

        foreach (var userId in members.Where(m => !busyIds.Contains(m)))
        {
            db.PickupViolations.Add(new PickupViolation
            {
                Ticket = ticket,
                UserId = userId,
                UnitId = unitId,
                TicketCreatedAt = now,
                DueAt = now.AddMinutes(minutes),
                OnDutyCount = members.Count,
            });
        }
    }
}

// ---------------- Monitor (every minute) ----------------

public interface IPickupViolationMonitor
{
    /// <summary>Turns due watches into violations (ticket still waiting) or clears them. Returns how many were raised.</summary>
    Task<int> RunAsync(DateTime? asOf, CancellationToken ct);
}

public class PickupViolationMonitor(
    IAppDbContext db, INotifier notifier, TimeProvider clock, ILogger<PickupViolationMonitor> logger) : IPickupViolationMonitor
{
    public async Task<int> RunAsync(DateTime? asOf, CancellationToken ct)
    {
        var now = asOf ?? clock.GetUtcNow().UtcDateTime;
        var due = await db.PickupViolations
            .Include(v => v.Ticket).ThenInclude(t => t.Status)
            .Include(v => v.User)
            .Where(v => v.Status == PickupViolationStatus.Watching && v.DueAt <= now)
            .ToListAsync(ct);
        if (due.Count == 0) return 0;

        var raised = 0;
        foreach (var group in due.GroupBy(v => v.TicketId))
        {
            var t = group.First().Ticket;
            // Picked up, routed away from the unit, or closed in time: nobody is at fault.
            var handled = t.OwnerId is not null || t.AssigneeId is not null || t.Status.IsClosed
                          || t.AssignedUnitId != group.First().UnitId;
            foreach (var v in group)
            {
                if (handled)
                {
                    v.Status = PickupViolationStatus.Cleared;
                    v.ClearedAt = now;
                    continue;
                }
                v.Status = PickupViolationStatus.Raised;
                v.RaisedAt = now;
                raised++;

                var minutes = (int)Math.Round((v.DueAt - v.TicketCreatedAt).TotalMinutes);
                var message = NotificationText.Fit(
                    $"مخالفة استلام: {v.User.FullName} كان متاحاً في الوردية دون أي تذكرة، ولم يستلم التذكرة #{t.TicketNumber} «{t.Title}» خلال {minutes} دقيقة من وصولها.");
                notifier.Notify(await ManagersOfAsync(v.UnitId, ct), NotificationType.SlaWarning, message, t.Id);
                db.TicketUpdates.Add(new TicketUpdate
                {
                    TicketId = t.Id,
                    UpdateType = TicketUpdateType.System,
                    Body = $"سُجّلت مخالفة استلام على {v.User.FullName}: كان متاحاً ولم يستلم التذكرة خلال {minutes} دقيقة.",
                    VisibleToRequester = false,
                    CreatedAt = now,
                });
            }
        }
        await db.SaveChangesAsync(ct);
        if (raised > 0) logger.LogInformation("Pickup violations raised: {Count}", raised);
        return raised;
    }

    /// <summary>The unit's managers (مسؤول الوحدة); without one, whoever subscribes to SLA escalations (center managers).</summary>
    private async Task<List<Guid>> ManagersOfAsync(Guid? unitId, CancellationToken ct)
    {
        var managers = await db.Users.Where(u => u.Status == UserStatus.Active && u.UnitId == unitId
                && u.UserRoles.Any(r => r.Role.Name == SystemRoles.UnitManager))
            .Select(u => u.Id).ToListAsync(ct);
        return managers.Count > 0 ? managers : await db.IdsHoldingAsync(Permissions.Alerts.SlaEscalation, ct, includeSuperAdmin: false);
    }
}

// ---------------- Queries ----------------

public interface IPickupViolationService
{
    Task<IReadOnlyList<PickupViolationDto>> ListAsync(PickupViolationQuery query, CancellationToken ct);
    Task<IReadOnlyList<ViolationSummaryItem>> SummaryAsync(PickupViolationQuery query, CancellationToken ct);
}

public class PickupViolationService(IAppDbContext db, ICurrentUser me) : IPickupViolationService
{
    public async Task<IReadOnlyList<PickupViolationDto>> ListAsync(PickupViolationQuery q, CancellationToken ct)
    {
        var rows = await Scoped(q).OrderByDescending(v => v.RaisedAt).Take(500)
            .Select(v => new
            {
                v.Id, v.TicketId, v.Ticket.TicketNumber, v.Ticket.Title, v.UserId, UserName = v.User.FullName,
                Unit = v.Unit != null ? v.Unit.Name : null, v.TicketCreatedAt, v.RaisedAt, v.OnDutyCount,
                OwnerId = v.Ticket.OwnerId, OwnerName = v.Ticket.Owner != null ? v.Ticket.Owner.FullName : null,
                TakenAt = v.Ticket.FirstRespondedAt,
            })
            .ToListAsync(ct);
        return rows.Select(r => new PickupViolationDto(r.Id, new ViolationTicketRef(r.TicketId, r.TicketNumber, r.Title),
                new ViolationUserRef(r.UserId, r.UserName), r.Unit, r.TicketCreatedAt, r.RaisedAt, r.OnDutyCount,
                r.OwnerId is { } oid ? new ViolationUserRef(oid, r.OwnerName!) : null, r.TakenAt))
            .ToList();
    }

    public async Task<IReadOnlyList<ViolationSummaryItem>> SummaryAsync(PickupViolationQuery q, CancellationToken ct)
    {
        var rows = await Scoped(q).GroupBy(v => new { v.UserId, v.User.FullName })
            .Select(g => new { g.Key.UserId, g.Key.FullName, Count = g.Count() })
            .OrderByDescending(x => x.Count).ToListAsync(ct);
        return rows.Select(r => new ViolationSummaryItem(new ViolationUserRef(r.UserId, r.FullName), r.Count)).ToList();
    }

    /// <summary>Raised violations in the period, limited to the manager's unit unless their scope covers the center.</summary>
    private IQueryable<PickupViolation> Scoped(PickupViolationQuery q)
    {
        var query = db.PickupViolations.AsNoTracking().Where(v => v.Status == PickupViolationStatus.Raised);
        if (me.Access is not { } a) return query.Where(_ => false);
        if (!(a.IsSuperAdmin || a.Scope is DataScope.All or DataScope.Center))
            query = a.UnitId is { } unit ? query.Where(v => v.UnitId == unit) : query.Where(_ => false);
        if (q.From is { } from) query = query.Where(v => v.RaisedAt >= from);
        if (q.To is { } to) query = query.Where(v => v.RaisedAt < to);
        if (q.UserId is { } userId) query = query.Where(v => v.UserId == userId);
        return query;
    }
}
