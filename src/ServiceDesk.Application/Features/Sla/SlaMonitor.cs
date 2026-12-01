using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using ServiceDesk.Application.Common;
using ServiceDesk.Application.Features.Shifts;
using ServiceDesk.Domain.Constants;
using ServiceDesk.Domain.Entities;
using ServiceDesk.Domain.Enums;

namespace ServiceDesk.Application.Features.Sla;

public record SlaRunResult(int TicketsChecked, int Warnings, int Breaches, int Escalations, int Tier1Alerts);

public interface ISlaMonitor
{
    /// <summary>Scans running tickets and raises SLA events. <paramref name="asOf"/> defaults to now (tests pass a time).</summary>
    Task<SlaRunResult> RunAsync(DateTime? asOf, CancellationToken ct);
}

/// <summary>
/// Runs every minute. For each open ticket whose clock is running it raises, at most once each:
/// a proactive warning (at Sla.WarningPercent of the window), a breach (flags the ticket),
/// an automatic escalation to the center managers, and the Tier 1 "15 minutes" alert.
/// The unique (ticket_id, event_type) index guarantees nobody is notified twice.
/// </summary>
public class SlaMonitor(
    IAppDbContext db,
    ISettingsProvider settings,
    INotifier notifier,
    IShiftService shifts,
    TimeProvider clock,
    ILogger<SlaMonitor> logger) : ISlaMonitor
{
    public async Task<SlaRunResult> RunAsync(DateTime? asOf, CancellationToken ct)
    {
        var now = asOf ?? clock.GetUtcNow().UtcDateTime;
        var warningPercent = await settings.GetIntAsync(SettingKeys.SlaWarningPercent, 75, ct);
        var tier1Limit = TimeSpan.FromMinutes(await settings.GetIntAsync(SettingKeys.Tier1MaxMinutes, 15, ct));

        // Only tickets whose clock is running (open, not paused, not solved) AND that are inside some priority's warning
        // zone, past a deadline, or past the tier-1 limit: the others can't raise anything this minute. Uses the
        // filtered due-date indexes instead of loading every open ticket each minute.
        var factor = (100 - warningPercent) / 100.0;
        var windows = await db.Priorities.AsNoTracking()
            .Select(p => new { p.FirstResponseMinutes, p.ResolutionMinutes }).ToListAsync(ct);
        var responseHorizon = now.AddMinutes(windows.Count == 0 ? 0 : windows.Max(p => p.FirstResponseMinutes) * factor);
        var resolutionHorizon = now.AddMinutes(windows.Count == 0 ? 0 : windows.Max(p => p.ResolutionMinutes) * factor);
        var tierCutoff = now - tier1Limit;
        var tickets = await db.Tickets.Include(t => t.Priority)
            .Where(t => t.ClosedAt == null && t.SlaPausedAt == null && t.ResolvedAt == null
                && ((t.FirstRespondedAt == null && t.FirstResponseDueAt <= responseHorizon)
                    || t.ResolutionDueAt <= resolutionHorizon
                    || (t.CurrentTier == 1 && t.EscalationCount == 0 && t.TierStartedAt != null && t.TierStartedAt < tierCutoff)))
            .ToListAsync(ct);
        if (tickets.Count == 0) return new SlaRunResult(0, 0, 0, 0, 0);

        var ids = tickets.Select(t => t.Id).ToList();
        var raised = (await db.SlaEvents.Where(e => ids.Contains(e.TicketId))
                .Select(e => new { e.TicketId, e.EventType }).ToListAsync(ct))
            .Select(e => (e.TicketId, e.EventType)).ToHashSet();

        // The supervisor of the shift on duty, and whoever subscribes to SLA escalations (center managers by default).
        var supervisors = (await shifts.CurrentSupervisorIdsAsync(now, ct)).ToList();
        var managers = await db.IdsHoldingAsync(Permissions.Alerts.SlaEscalation, ct, includeSuperAdmin: false);
        // Unowned tickets go to whoever is on duty right now, plus the supervisors.
        var onDuty = (await shifts.OnDutyUserIdsAsync(now, includeStandby: false, ct)).Concat(supervisors).Distinct().ToList();
        int warnings = 0, breaches = 0, escalations = 0, tier1Alerts = 0;

        foreach (var t in tickets)
        {
            var workers = new[] { t.OwnerId, t.AssigneeId }.OfType<Guid>().Distinct().ToList();
            var watchers = workers.Count > 0 ? workers : onDuty;
            var label = $"#{t.TicketNumber} ({t.Priority.Code}) «{t.Title}»";

            if (t.FirstRespondedAt is null)
            {
                var window = TimeSpan.FromMinutes(t.Priority.FirstResponseMinutes);
                var remaining = t.FirstResponseDueAt - now;
                if (remaining < TimeSpan.Zero)
                {
                    // The flag follows the deadline (a level change may have cleared it); the alert goes out once.
                    if (!t.ResponseBreached) t.ResponseBreached = true;
                    if (Raise(t, SlaEventType.ResponseBreached, watchers.Concat(supervisors), NotificationType.SlaBreached,
                            $"تجاوزت التذكرة {label} زمن أول رد.", now))
                    {
                        breaches++;
                    }
                    // Critical priorities go to the manager as soon as the first response is late.
                    if (t.Priority.NotifyManager && Escalate(t, managers, label, now)) escalations++;
                }
                else if (InWarningZone(remaining, window, warningPercent)
                         && Raise(t, SlaEventType.ResponseWarning, watchers, NotificationType.SlaWarning,
                             $"تنبيه استباقي: التذكرة {label} تقترب من تجاوز زمن أول رد (متبقٍ {Minutes(remaining)} د).", now))
                {
                    warnings++;
                }
            }

            var resolutionWindow = TimeSpan.FromMinutes(t.Priority.ResolutionMinutes);
            var resolutionRemaining = t.ResolutionDueAt - now;
            if (resolutionRemaining < TimeSpan.Zero)
            {
                if (!t.ResolutionBreached) t.ResolutionBreached = true;
                if (Raise(t, SlaEventType.ResolutionBreached, watchers.Concat(supervisors), NotificationType.SlaBreached,
                        $"تجاوزت التذكرة {label} زمن الحل.", now))
                {
                    breaches++;
                    notifier.Notify(t.RequesterId, NotificationType.TicketUpdated,
                        $"بلاغك #{t.TicketNumber} يستغرق وقتاً أطول من المعتاد. نعتذر عن التأخير؛ الفريق يتابعه وسنوافيك بأي تحديث.", t.Id);
                }
                if (Escalate(t, managers, label, now)) escalations++;
            }
            else if (InWarningZone(resolutionRemaining, resolutionWindow, warningPercent)
                     && Raise(t, SlaEventType.ResolutionWarning, watchers, NotificationType.SlaWarning,
                         $"تنبيه استباقي: التذكرة {label} مرشحة لتجاوز زمن الحل (متبقٍ {Minutes(resolutionRemaining)} د).", now))
            {
                warnings++;
            }

            // Tier 1 gets a limited attempt before it should escalate.
            if (t.CurrentTier == 1 && t.EscalationCount == 0 && t.TierStartedAt is { } started
                && now - started > tier1Limit
                && Raise(t, SlaEventType.Tier1TimeExceeded, workers, NotificationType.SlaWarning,
                    $"مضت {(int)tier1Limit.TotalMinutes} دقيقة على محاولة الحل في التذكرة {label}. حلّها أو صعّدها بالقالب.", now))
            {
                tier1Alerts++;
            }
        }

        // A person may change one of these tickets meanwhile. Only the breach flags are written (EF updates modified
        // columns only), so on a version conflict take the current version and save again instead of losing the run.
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                await db.SaveChangesAsync(ct);
                break;
            }
            catch (DbUpdateConcurrencyException ex) when (attempt < 3)
            {
                foreach (var entry in ex.Entries)
                {
                    var current = await entry.GetDatabaseValuesAsync(ct);
                    if (current is null) entry.State = EntityState.Detached; // deleted meanwhile
                    else entry.OriginalValues.SetValues(current);
                }
            }
        }

        var result = new SlaRunResult(tickets.Count, warnings, breaches, escalations, tier1Alerts);
        if (warnings + breaches + escalations + tier1Alerts > 0)
            logger.LogInformation("SLA monitor: {@Result}", result);
        return result;

        bool Raise(Ticket ticket, SlaEventType type, IEnumerable<Guid> recipients, NotificationType notificationType,
            string message, DateTime at)
        {
            if (!raised.Add((ticket.Id, type))) return false;

            var to = recipients.Distinct().ToList();
            db.SlaEvents.Add(new SlaEvent { TicketId = ticket.Id, EventType = type, OccurredAt = at, NotifiedUserId = to.Count > 0 ? to[0] : null });
            notifier.Notify(to, notificationType, message, ticket.Id);
            return true;
        }

        bool Escalate(Ticket ticket, List<Guid> managerIds, string label, DateTime at)
        {
            if (!Raise(ticket, SlaEventType.EscalatedToManager, managerIds, NotificationType.TicketEscalated,
                    $"صُعّدت إليك تلقائياً لتجاوز الزمن: التذكرة {label}", at))
                return false;

            db.TicketUpdates.Add(new TicketUpdate
            {
                TicketId = ticket.Id,
                UpdateType = TicketUpdateType.System,
                Body = "صُعّدت للمدير تلقائياً بسبب تجاوز الزمن.",
                VisibleToRequester = false,
                CreatedAt = at,
            });
            ticket.LastActivityAt = at;
            return true;
        }
    }

    private static bool InWarningZone(TimeSpan remaining, TimeSpan window, int warningPercent) =>
        remaining <= window * ((100 - warningPercent) / 100.0);

    private static int Minutes(TimeSpan t) => (int)Math.Ceiling(t.TotalMinutes);

}
