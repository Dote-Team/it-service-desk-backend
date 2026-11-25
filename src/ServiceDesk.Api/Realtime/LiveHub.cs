using System.IdentityModel.Tokens.Jwt;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using ServiceDesk.Application.Common;
using ServiceDesk.Application.Features.Notifications;
using ServiceDesk.Domain.Constants;
using ServiceDesk.Domain.Enums;

namespace ServiceDesk.Api.Realtime;

/// <summary>
/// Real-time channel at /hubs/live (JWT via ?access_token=...).
/// Server → client events:
///   "notification"         NotificationDto    — to the recipient only, the moment it is created: show it as a pop-up
///   "notificationsPending" NotificationPopups — to a connection right after it connects (sign-in, reload, reconnect):
///                                               what arrived while the user was away and hasn't been seen yet
///   "notificationsShown"   Guid[]             — pop-ups seen on another tab/device: close them here too
///   "ticketChanged"        TicketChangedEvent — to the requester, and to all support staff
/// After displaying pop-ups the client calls POST /api/notifications/popups/shown, so they don't show again.
/// </summary>
[Authorize]
public class LiveHub(INotificationService notifications, IAccessResolver access) : Hub
{
    public const string Path = "/hubs/live";
    public const string StaffGroup = "staff";
    public const string ManagersGroup = "managers";

    public override async Task OnConnectedAsync()
    {
        var user = Context.User!;
        if (Guid.TryParse(user.FindFirst(JwtRegisteredClaimNames.Sub)?.Value, out var userId))
        {
            // Groups follow the permissions in the database (read when the connection opens).
            var profile = await access.GetAsync(userId, Context.ConnectionAborted);
            // The staff group hears about every ticket, so it is only for a center-wide (or wider) scope; narrower
            // scopes still get the events of the tickets they own or execute (see the publisher).
            if (profile?.Has(Permissions.Tickets.View) == true && profile.Scope >= DataScope.Center)
                await Groups.AddToGroupAsync(Context.ConnectionId, StaffGroup);
            if (profile?.Has(Permissions.Reports.Dashboard) == true)
                await Groups.AddToGroupAsync(Context.ConnectionId, ManagersGroup);

            var pending = await notifications.GetPopupsForAsync(userId, NotificationService.MaxPopups, Context.ConnectionAborted);
            if (pending.Total > 0) await Clients.Caller.SendAsync("notificationsPending", pending, Context.ConnectionAborted);
        }
        await base.OnConnectedAsync();
    }
}

/// <summary>Clients.User(id) addresses users by the JWT "sub" claim (our numeric user id).</summary>
public class SubClaimUserIdProvider : IUserIdProvider
{
    public string? GetUserId(HubConnectionContext connection) =>
        connection.User?.FindFirst(JwtRegisteredClaimNames.Sub)?.Value;
}

/// <summary>What clients receive; they re-fetch the ticket/board they are showing.</summary>
public record TicketChangedEvent(Guid TicketId, string TicketNumber, string? StatusCode);

public class SignalRRealtimePublisher(IHubContext<LiveHub> hub, ILogger<SignalRRealtimePublisher> logger) : IRealtimePublisher
{
    public async Task PublishAsync(RealtimeBatch batch, CancellationToken ct)
    {
        if (batch.IsEmpty) return;
        try
        {
            foreach (var n in batch.Notifications)
                await hub.Clients.User(n.UserId.ToString()).SendAsync("notification", n.Notification, ct);

            foreach (var t in batch.Tickets)
            {
                var evt = new TicketChangedEvent(t.TicketId, t.TicketNumber, t.StatusCode);
                await hub.Clients.Group(LiveHub.StaffGroup).SendAsync("ticketChanged", evt, ct);
                await hub.Clients.User(t.RequesterId.ToString()).SendAsync("ticketChanged", evt, ct);
                var workers = new[] { t.OwnerId, t.AssigneeId }.OfType<Guid>().Distinct().Select(id => id.ToString()).ToList();
                if (workers.Count > 0) await hub.Clients.Users(workers).SendAsync("ticketChanged", evt, ct);
            }
        }
        catch (Exception ex)
        {
            // The data is already committed; a failed push only delays the UI until its next refresh.
            logger.LogWarning(ex, "Real-time publish failed");
        }
    }

    public async Task NotificationsShownAsync(Guid userId, IReadOnlyList<Guid> notificationIds, CancellationToken ct)
    {
        try
        {
            await hub.Clients.User(userId.ToString()).SendAsync("notificationsShown", notificationIds, ct);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Real-time publish failed");
        }
    }
}
