using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using ServiceDesk.Application.Common;
using ServiceDesk.Domain.Constants;
using ServiceDesk.Domain.Enums;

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
public class MaintenanceJob(IAppDbContext db, ISettingsProvider settings, TimeProvider clock, ILogger<MaintenanceJob> logger) : IMaintenanceJob
{
    public const int RefreshTokenRetentionDays = 30;
    public const int ReadNotificationRetentionDays = 90;
    public const int UnreadAlertRetentionDays = 14;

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
        // Broadcast alerts nobody opened ("new ticket", SLA warnings) lose their point within days; without this the
        // table only grows (every new ticket alerts the whole on-duty unit).
        var staleCutoff = now.AddDays(-UnreadAlertRetentionDays);
        notifications += await db.Notifications
            .Where(n => !n.IsRead && n.CreatedAt < staleCutoff
                && (n.Type == NotificationType.TicketCreated || n.Type == NotificationType.SlaWarning))
            .ExecuteDeleteAsync(ct);

        // سجل النشاط: kept for the configured number of days (default one year), deleted in chunks.
        var activityDays = await settings.GetIntAsync(SettingKeys.ActivityRetentionDays, 365, ct);
        var activityCutoff = now.AddDays(-Math.Max(30, activityDays));
        var activity = 0;
        int deleted;
        do
        {
            deleted = await db.ActivityLogs.Where(a => a.OccurredAt < activityCutoff).OrderBy(a => a.Id).Take(5000).ExecuteDeleteAsync(ct);
            activity += deleted;
        } while (deleted == 5000);
        if (activity > 0) logger.LogInformation("Maintenance: deleted {Count} activity log entries older than {Days} days", activity, activityDays);

        // The problem board's counters, recomputed from their sources (covers tickets deleted or relinked by hand).
        await new ServiceDesk.Application.Features.Knowledge.KbStats(db).RefreshAsync(null, ct);

        var result = new MaintenanceResult(tokens, notifications);
        logger.LogInformation("Maintenance: {@Result}", result);
        return result;
    }
}
