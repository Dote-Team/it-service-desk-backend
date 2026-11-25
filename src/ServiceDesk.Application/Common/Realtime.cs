using ServiceDesk.Application.Features.Notifications;

namespace ServiceDesk.Application.Common;

/// <summary>A ticket that was created or changed in a committed unit of work.</summary>
public record TicketChange(Guid TicketId, string TicketNumber, Guid RequesterId, Guid? OwnerId, Guid? AssigneeId, string? StatusCode);

public record UserNotification(Guid UserId, NotificationDto Notification);

public record RealtimeBatch(IReadOnlyList<UserNotification> Notifications, IReadOnlyList<TicketChange> Tickets)
{
    public bool IsEmpty => Notifications.Count == 0 && Tickets.Count == 0;
}

/// <summary>Pushes committed changes to connected clients. Must never throw into the caller.</summary>
public interface IRealtimePublisher
{
    Task PublishAsync(RealtimeBatch batch, CancellationToken ct);

    /// <summary>Pop-ups the user saw on one screen: the user's other connections close them too.</summary>
    Task NotificationsShownAsync(Guid userId, IReadOnlyList<Guid> notificationIds, CancellationToken ct);
}

public sealed class NullRealtimePublisher : IRealtimePublisher
{
    public Task PublishAsync(RealtimeBatch batch, CancellationToken ct) => Task.CompletedTask;

    public Task NotificationsShownAsync(Guid userId, IReadOnlyList<Guid> notificationIds, CancellationToken ct) => Task.CompletedTask;
}
