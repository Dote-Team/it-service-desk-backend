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

            notifier.Notify(t.RequesterId, NotificationType.TicketClosed,
                $"أُغلق بلاغك #{t.TicketNumber} تلقائياً. إن عادت المشكلة سجّل بلاغاً جديداً.", t.Id);
            notifier.Notify(new[] { t.OwnerId, t.AssigneeId }.OfType<Guid>(), NotificationType.TicketClosed,
                $"أُغلقت التذكرة #{t.TicketNumber} تلقائياً لعدم رد المستفيد.", t.Id);
        }

        await db.SaveChangesAsync(ct);
        logger.LogInformation("Auto-closed {Count} tickets awaiting confirmation for more than {Days} days.", tickets.Count, days);
        return tickets.Count;
    }
}
