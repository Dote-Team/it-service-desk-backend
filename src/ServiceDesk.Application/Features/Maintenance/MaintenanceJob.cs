using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using ServiceDesk.Application.Common;

namespace ServiceDesk.Application.Features.Maintenance;

public record MaintenanceResult(int RefreshTokensDeleted, int NotificationsDeleted);

public interface IMaintenanceJob
{
    Task<MaintenanceResult> RunAsync(DateTime? asOf, CancellationToken ct);
}

/// <summary>
/// Daily housekeeping so tables don't grow forever: refresh tokens that expired or were revoked
/// more than 30 days ago, and notifications that were read more than 90 days ago.
/// Tickets, their history and audit logs are never deleted.
/// </summary>
public class MaintenanceJob(IAppDbContext db, TimeProvider clock, ILogger<MaintenanceJob> logger) : IMaintenanceJob
{
    public const int RefreshTokenRetentionDays = 30;
    public const int ReadNotificationRetentionDays = 90;

    public async Task<MaintenanceResult> RunAsync(DateTime? asOf, CancellationToken ct)
    {
        var now = asOf ?? clock.GetUtcNow().UtcDateTime;
        var tokenCutoff = now.AddDays(-RefreshTokenRetentionDays);
        var notificationCutoff = now.AddDays(-ReadNotificationRetentionDays);

        var tokens = await db.RefreshTokens
            .Where(t => t.ExpiresAt < tokenCutoff || (t.RevokedAt != null && t.RevokedAt < tokenCutoff))
            .ExecuteDeleteAsync(ct);
        var notifications = await db.Notifications
            .Where(n => n.IsRead && n.CreatedAt < notificationCutoff)
            .ExecuteDeleteAsync(ct);

        var result = new MaintenanceResult(tokens, notifications);
        logger.LogInformation("Maintenance: {@Result}", result);
        return result;
    }
}
