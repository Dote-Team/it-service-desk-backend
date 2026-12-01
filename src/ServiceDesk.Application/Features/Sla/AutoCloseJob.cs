using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using ServiceDesk.Application.Common;
using ServiceDesk.Domain.Constants;
using ServiceDesk.Domain.Entities;
using ServiceDesk.Domain.Enums;

namespace ServiceDesk.Application.Features.Sla;

public interface IAutoCloseJob
{
    /// <summary>Closes resolved tickets the requester never confirmed. Returns how many were closed.</summary>
    Task<int> RunAsync(DateTime? asOf, CancellationToken ct);
}

/// <summary>A ticket closes only after the requester confirms — or after Tickets.AutoCloseAfterDays of silence.</summary>
public class AutoCloseJob(
    IAppDbContext db,
    ISettingsProvider settings,
    INotifier notifier,
    TimeProvider clock,
    ILogger<AutoCloseJob> logger) : IAutoCloseJob
{
    public async Task<int> RunAsync(DateTime? asOf, CancellationToken ct)
    {
        var now = asOf ?? clock.GetUtcNow().UtcDateTime;
        var days = await settings.GetIntAsync(SettingKeys.AutoCloseAfterDays, 3, ct);
        var cutoff = now.AddDays(-days);

        await RemindAsync(now, days, ct);

        var tickets = await db.Tickets.Include(t => t.Status)
            .Where(t => t.Status.Code == TicketStatusCodes.AwaitingConfirmation && t.ResolvedAt != null && t.ResolvedAt <= cutoff)
            .ToListAsync(ct);
        if (tickets.Count == 0) return 0;

        var closed = await db.TicketStatuses.FirstAsync(s => s.Code == TicketStatusCodes.Closed, ct);
        foreach (var t in tickets)
        {
            db.TicketUpdates.Add(new TicketUpdate
            {
                TicketId = t.Id,
                UpdateType = TicketUpdateType.System,
                Body = $"أُغلقت التذكرة تلقائياً لعدم وصول تأكيد خلال {days} أيام من الحل.",
                OldStatusId = t.StatusId,
                NewStatus = closed,
                VisibleToRequester = true,
                CreatedAt = now,
            });
            t.Status = closed;
            t.StatusId = closed.Id;
            t.ClosedAt = now;
            t.LastActivityAt = now;
            // Same end as a confirmation: the paused clock is settled and pending field visits are cancelled.
            ServiceDesk.Domain.Services.TicketSla.Resume(t, now);
            var visits = await db.FieldVisits.Where(v => v.TicketId == t.Id && (v.Status == FieldVisitStatus.Scheduled
                || v.Status == FieldVisitStatus.OnTheWay || v.Status == FieldVisitStatus.InProgress)).ToListAsync(ct);
            foreach (var v in visits) v.Status = FieldVisitStatus.Cancelled;

            notifier.Notify(t.RequesterId, NotificationType.TicketClosed,
                $"أُغلق بلاغك #{t.TicketNumber} تلقائياً. إن عادت المشكلة سجّل بلاغاً جديداً.", t.Id);
            notifier.Notify(new[] { t.OwnerId, t.AssigneeId }.OfType<Guid>(), NotificationType.TicketClosed,
                $"أُغلقت التذكرة #{t.TicketNumber} تلقائياً لعدم رد المستفيد.", t.Id);
        }

        await db.SaveChangesAsync(ct);
        logger.LogInformation("Auto-closed {Count} tickets awaiting confirmation for more than {Days} days.", tickets.Count, days);
        return tickets.Count;
    }

    /// <summary>
    /// The last day before the automatic close, the requester is reminded once that a solution waits for them (a
    /// reminder is an AwaitingConfirmation notification sent a day or more after the solution).
    /// </summary>
    private async Task RemindAsync(DateTime now, int days, CancellationToken ct)
    {
        var remindFrom = now.AddDays(-Math.Max(days - 1, 0));
        var closeFrom = now.AddDays(-days);
        var due = await db.Tickets.AsNoTracking()
            .Where(t => t.Status.Code == TicketStatusCodes.AwaitingConfirmation && t.ResolvedAt != null
                        && t.ResolvedAt <= remindFrom && t.ResolvedAt > closeFrom
                        && !db.Notifications.Any(n => n.TicketId == t.Id && n.UserId == t.RequesterId
                                                      && n.Type == NotificationType.AwaitingConfirmation
                                                      && n.CreatedAt > t.ResolvedAt!.Value.AddHours(12)))
            .Select(t => new { t.Id, t.TicketNumber, t.RequesterId, t.ResolvedAt })
            .ToListAsync(ct);
        foreach (var t in due)
        {
            var left = t.ResolvedAt!.Value.AddDays(days) - now;
            var hours = Math.Max(1, (int)Math.Ceiling(left.TotalHours));
            db.Notifications.Add(new Notification
            {
                UserId = t.RequesterId, TicketId = t.Id, Type = NotificationType.AwaitingConfirmation, CreatedAt = now,
                Message = $"تذكير: حل بلاغك #{t.TicketNumber} بانتظار تأكيدك. أكّد أن المشكلة حُلّت أو أخبرنا أنها ما زالت قائمة؛"
                          + $" سيُغلق تلقائياً بعد نحو {hours} ساعة.",
            });
        }
        if (due.Count > 0) await db.SaveChangesAsync(ct);
    }
}
