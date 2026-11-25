using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using ServiceDesk.Infrastructure.Persistence;

namespace ServiceDesk.Infrastructure.Jobs;

public class BackupOptions
{
    public const string Section = "Backup";

    public bool Enabled { get; set; }

    /// <summary>
    /// Folder on the SQL Server machine. The SQL Server service account must be able to write to it,
    /// and the API's account must be able to delete old files (for retention).
    /// </summary>
    public string Folder { get; set; } = "";
    public int RetentionDays { get; set; } = 14;
    public string Cron { get; set; } = "0 23 * * *"; // 23:00 UTC = 02:00 Baghdad
}

/// <summary>
/// Nightly full backup. SQL Server Express has no SQL Agent, so the API schedules it through Hangfire.
/// Files: {db}_{yyyyMMdd_HHmmss}.bak, verified with CHECKSUM; files older than RetentionDays are removed.
/// </summary>
public class DatabaseBackupJob(AppDbContext db, IOptions<BackupOptions> options, TimeProvider clock, ILogger<DatabaseBackupJob> logger)
{
    public async Task<string> RunAsync(CancellationToken ct)
    {
        var o = options.Value;
        if (string.IsNullOrWhiteSpace(o.Folder))
            throw new InvalidOperationException("Backup:Folder is not configured.");

        var database = db.Database.GetDbConnection().Database;
        var file = Path.Combine(o.Folder, $"{database}_{clock.GetUtcNow().UtcDateTime:yyyyMMdd_HHmmss}.bak");

        db.Database.SetCommandTimeout(TimeSpan.FromMinutes(30));
        // Both names are passed as parameters (BACKUP accepts variables), never concatenated.
        await db.Database.ExecuteSqlAsync(
            $"BACKUP DATABASE {database} TO DISK = {file} WITH INIT, CHECKSUM, NAME = N'ServiceDesk nightly backup'", ct);
        logger.LogInformation("Database backup written to {File}", file);

        DeleteOldBackups(o, database);
        return file;
    }

    private void DeleteOldBackups(BackupOptions o, string database)
    {
        try
        {
            var cutoff = clock.GetUtcNow().UtcDateTime.AddDays(-o.RetentionDays);
            foreach (var old in new DirectoryInfo(o.Folder).GetFiles($"{database}_*.bak").Where(f => f.LastWriteTimeUtc < cutoff))
            {
                old.Delete();
                logger.LogInformation("Deleted old backup {File}", old.FullName);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The backup itself succeeded; retention problems are reported but don't fail the job.
            logger.LogWarning(ex, "Could not apply backup retention in {Folder}", o.Folder);
        }
    }
}
