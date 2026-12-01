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
            .Select(u => new { u.Id, IsManager = u.UserRoles.Any(r => r.Role.Name == SystemRoles.UnitManager) }).ToListAsync(ct);
        if (members.Count < minMembers) return;

        // Free = holds no ticket still being worked (as owner or executor) when this one arrives; a ticket only waiting
        // for the requester's confirmation doesn't keep anyone busy. The unit manager receives the report, so he isn't watched.
        var memberIds = members.Select(m => m.Id).ToList();
        var busy = await db.Tickets.Where(t => !t.Status.IsClosed && t.Status.Code != TicketStatusCodes.AwaitingConfirmation
                && ((t.OwnerId != null && memberIds.Contains(t.OwnerId.Value)) || (t.AssigneeId != null && memberIds.Contains(t.AssigneeId.Value))))
            .Select(t => new[] { t.OwnerId, t.AssigneeId }).ToListAsync(ct);
        var busyIds = busy.SelectMany(x => x).OfType<Guid>().ToHashSet();

        foreach (var userId in members.Where(m => !m.IsManager && !busyIds.Contains(m.Id)).Select(m => m.Id))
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
    IAppDbContext db, INotifier notifier, IShiftService shifts, ITicketIntake intake, ISettingsProvider settings, TimeProvider clock,
    ILogger<PickupViolationMonitor> logger)
    : IPickupViolationMonitor
{
    /// <summary>Starts the one-time "nobody to take it" alert (also how it is recognised, so it is sent once per ticket).</summary>
    public const string UnattendedTag = "تنبيه استلام:";

    public async Task<int> RunAsync(DateTime? asOf, CancellationToken ct)
    {
        var now = asOf ?? clock.GetUtcNow().UtcDateTime;
        var pickupMinutes = await settings.GetIntAsync(SettingKeys.PickupViolationMinutes, 15, ct);
        await WatchWaitingTicketsAsync(now, pickupMinutes, ct);

        var due = await db.PickupViolations
            .Include(v => v.Ticket).ThenInclude(t => t.Status)
            .Include(v => v.User)
            .Where(v => v.Status == PickupViolationStatus.Watching && v.DueAt <= now)
            .ToListAsync(ct);
        if (due.Count == 0) return 0;

        var onDuty = (await shifts.OnDutyUserIdsAsync(now, includeStandby: false, ct)).ToHashSet();
        // Who took up work during the windows, in one query (not one per watch). A watch added later (a shift starting, a
        // member added or freed while the ticket waits) runs from when it started, not from the ticket's arrival.
        DateTime WindowStart(PickupViolation v) => pickupMinutes > 0 && v.DueAt.AddMinutes(-pickupMinutes) > v.TicketCreatedAt
            ? v.DueAt.AddMinutes(-pickupMinutes) : v.TicketCreatedAt;
        var watched = due.Select(v => v.UserId).Distinct().ToList();
        var from = due.Min(WindowStart);
        var to = due.Max(v => v.DueAt);
        var takes = (await db.TicketUpdates.AsNoTracking()
                .Where(u => u.AuthorId != null && watched.Contains(u.AuthorId.Value) && u.UpdateType == TicketUpdateType.Assignment
                    && u.CreatedAt >= from && u.CreatedAt <= to)
                .Select(u => new { UserId = u.AuthorId!.Value, u.TicketId, u.CreatedAt }).ToListAsync(ct))
            .ToLookup(u => u.UserId);
        var managersByUnit = new Dictionary<Guid, List<Guid>>();
        var raised = 0;
        foreach (var group in due.GroupBy(v => v.TicketId))
        {
            var first = group.First();
            var t = first.Ticket;
            // Picked up, routed away from the unit, or closed in time: nobody is at fault.
            var handled = t.OwnerId is not null || t.AssigneeId is not null || t.Status.IsClosed
                          || t.AssignedUnitId != first.UnitId;
            var culprits = new List<PickupViolation>();
            foreach (var v in group)
            {
                // Not at fault either: whoever took up other work meanwhile (busy, not idle), or whose shift ended
                // before the deadline.
                var tookWork = takes[v.UserId].Any(u => u.TicketId != v.TicketId && u.CreatedAt >= WindowStart(v) && u.CreatedAt <= v.DueAt);
                if (handled || tookWork || !onDuty.Contains(v.UserId))
                {
                    v.Status = PickupViolationStatus.Cleared;
                    v.ClearedAt = now;
                    continue;
                }
                v.Status = PickupViolationStatus.Raised;
                v.RaisedAt = now;
                culprits.Add(v);
                raised++;
            }
            if (culprits.Count == 0) continue;

            // One message per ticket to the unit's managers, naming everyone who left it waiting (how long it has waited).
            var minutes = (int)Math.Round((now - t.CreatedAt).TotalMinutes);
            var names = string.Join("، ", culprits.Select(v => v.User.FullName));
            var unitKey = first.UnitId ?? Guid.Empty;
            if (!managersByUnit.TryGetValue(unitKey, out var managers))
                managersByUnit[unitKey] = managers = await ManagersOfAsync(first.UnitId, ct);
            var recipients = managers.Except(culprits.Select(v => v.UserId)).ToList();
            notifier.Notify(culprits.Select(v => v.UserId), NotificationType.PickupViolation, NotificationText.Fit(
                $"سُجّلت عليك مخالفة استلام: التذكرة #{t.TicketNumber} «{t.Title}» انتظرت {minutes} دقيقة دون أن يستلمها أحد"
                + " وكنت متاحاً في الوردية. استلم التذكرات الجديدة فور وصولها."), t.Id);
            notifier.Notify(recipients, NotificationType.PickupViolation, NotificationText.Fit(
                $"مخالفة استلام: لم يستلم أحد التذكرة #{t.TicketNumber} «{t.Title}» خلال {minutes} دقيقة من وصولها، وكان متاحاً في الوردية دون أي تذكرة: {names}."),
                t.Id);
            db.TicketUpdates.Add(new TicketUpdate
            {
                TicketId = t.Id,
                UpdateType = TicketUpdateType.System,
                Body = NotificationText.Fit($"سُجّلت مخالفة استلام على: {names} — كانوا متاحين ولم يستلموا التذكرة خلال {minutes} دقيقة."),
                VisibleToRequester = false,
                CreatedAt = now,
            });
        }
        await db.SaveChangesAsync(ct);
        if (raised > 0) logger.LogInformation("Pickup violations raised: {Count}", raised);
        return raised;
    }

    /// <summary>
    /// Tickets still waiting in the intake unit (nobody owns or executes them) are watched by whoever becomes free and on
    /// duty in that unit after they arrived — a shift starting, a member added to it, or a member finishing other work — each
    /// with the full allowed time from now. A ticket that has waited the allowed time with nobody accountable for it (no one on
    /// duty, too few members, or all busy) is reported once to the unit's managers instead of waiting in silence.
    /// </summary>
    private async Task WatchWaitingTicketsAsync(DateTime now, int minutes, CancellationToken ct)
    {
        if (minutes <= 0 || await intake.IntakeUnitIdAsync(ct) is not { } unitId) return;
        var minMembers = await settings.GetIntAsync(SettingKeys.PickupViolationMinShift, 3, ct);

        // A backlog older than a day is a matter for the manager, not a violation for whoever comes on duty now.
        var since = now.AddDays(-1);
        var waiting = await db.Tickets.AsNoTracking()
            .Where(t => !t.Status.IsClosed && t.OwnerId == null && t.AssigneeId == null && t.AssignedUnitId == unitId
                        && t.CreatedAt >= since)
            .Select(t => new { t.Id, t.CreatedAt, t.TicketNumber, t.Title })
            .ToListAsync(ct);
        if (waiting.Count == 0) return;
        var ticketIds = waiting.Select(t => t.Id).ToList();
        var watches = await db.PickupViolations.AsNoTracking().Where(v => ticketIds.Contains(v.TicketId))
            .Select(v => new { v.TicketId, v.UserId, v.Status }).ToListAsync(ct);

        var onDuty = await shifts.OnDutyUserIdsAsync(now, includeStandby: false, ct);
        var members = onDuty.Count == 0 ? [] : await db.SupportStaff().Where(u => onDuty.Contains(u.Id) && u.UnitId == unitId)
            .Select(u => new { u.Id, IsManager = u.UserRoles.Any(r => r.Role.Name == SystemRoles.UnitManager) }).ToListAsync(ct);
        var memberIds = members.Select(m => m.Id).ToList();
        var busyIds = memberIds.Count == 0 ? [] : (await db.Tickets
                .Where(t => !t.Status.IsClosed && t.Status.Code != TicketStatusCodes.AwaitingConfirmation
                    && ((t.OwnerId != null && memberIds.Contains(t.OwnerId.Value)) || (t.AssigneeId != null && memberIds.Contains(t.AssigneeId.Value))))
                .Select(t => new[] { t.OwnerId, t.AssigneeId }).ToListAsync(ct))
            .SelectMany(x => x).OfType<Guid>().ToHashSet();
        var free = members.Count >= minMembers
            ? members.Where(m => !m.IsManager && !busyIds.Contains(m.Id)).Select(m => m.Id).ToList()
            : [];

        var alerted = (await db.Notifications.AsNoTracking()
                .Where(n => n.TicketId != null && ticketIds.Contains(n.TicketId.Value) && n.Type == NotificationType.PickupViolation
                            && n.Message.StartsWith(UnattendedTag))
                .Select(n => n.TicketId!.Value).Distinct().ToListAsync(ct))
            .ToHashSet();
        List<Guid>? managers = null;

        foreach (var t in waiting)
        {
            foreach (var userId in free.Where(u => !watches.Any(w => w.TicketId == t.Id && w.UserId == u)))
            {
                db.PickupViolations.Add(new PickupViolation
                {
                    TicketId = t.Id, UserId = userId, UnitId = unitId, TicketCreatedAt = t.CreatedAt,
                    DueAt = now.AddMinutes(minutes), OnDutyCount = members.Count,
                });
            }

            var accountable = free.Count > 0 || watches.Any(w => w.TicketId == t.Id && w.Status != PickupViolationStatus.Cleared);
            if (accountable || now - t.CreatedAt < TimeSpan.FromMinutes(minutes) || alerted.Contains(t.Id)) continue;

            var waited = (int)Math.Round((now - t.CreatedAt).TotalMinutes);
            var why = members.Count == 0 ? "لا يوجد أحد من الوحدة في الوردية الحالية"
                : members.Count < minMembers ? $"في الوردية {members.Count} فقط من الوحدة (الحد الأدنى للمحاسبة {minMembers})"
                : "كل المداومين في الوحدة مشغولون بتذكرات أخرى";
            managers ??= await ManagersOfAsync(unitId, ct);
            notifier.Notify(managers, NotificationType.PickupViolation, NotificationText.Fit(
                $"{UnattendedTag} التذكرة #{t.TicketNumber} «{t.Title}» تنتظر الاستلام منذ {waited} دقيقة، و{why}. وزّعها على أحد أو أضف مداومين للوردية."),
                t.Id);
            db.TicketUpdates.Add(new TicketUpdate
            {
                TicketId = t.Id,
                UpdateType = TicketUpdateType.System,
                Body = NotificationText.Fit($"نُبّه مسؤول الوحدة: انتظرت التذكرة {waited} دقيقة دون استلام، و{why}."),
                VisibleToRequester = false,
                CreatedAt = now,
            });
        }
        await db.SaveChangesAsync(ct);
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

public class PickupViolationService(IAppDbContext db, ICurrentUser me, IHiddenAccounts hidden) : IPickupViolationService
{
    public async Task<IReadOnlyList<PickupViolationDto>> ListAsync(PickupViolationQuery q, CancellationToken ct)
    {
        var mask = await hidden.MaskAsync(ct);
        var rows = await Scoped(q).OrderByDescending(v => v.RaisedAt).Take(500)
            .Select(v => new
            {
                v.Id, v.TicketId, v.Ticket.TicketNumber, v.Ticket.Title, v.UserId, UserName = v.User.FullName,
                Unit = v.Unit != null ? v.Unit.Name : null, v.TicketCreatedAt, v.RaisedAt, v.OnDutyCount,
                OwnerId = v.Ticket.OwnerId, OwnerName = v.Ticket.Owner != null ? (v.Ticket.OwnerId == mask ? HiddenAccounts.Label : v.Ticket.Owner.FullName) : null,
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
