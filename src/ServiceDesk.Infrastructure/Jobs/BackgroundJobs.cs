using Hangfire;
using Hangfire.Dashboard;
using Hangfire.SqlServer;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using ServiceDesk.Application.Features.Ai;
using ServiceDesk.Application.Features.Maintenance;
using ServiceDesk.Application.Features.Sla;

namespace ServiceDesk.Infrastructure.Jobs;

public class JobOptions
{
    public const string Section = "Jobs";

    /// <summary>Turn off to run the API without the Hangfire server (e.g. integration tests).</summary>
    public bool Enabled { get; set; } = true;
    public string SlaMonitorCron { get; set; } = "* * * * *";      // every minute
    public string AutoCloseCron { get; set; } = "*/15 * * * *";   // every 15 minutes
    public string MaintenanceCron { get; set; } = "30 0 * * *";   // daily 00:30 UTC
    public string AiIndexCron { get; set; } = "*/5 * * * *";       // every 5 minutes: vectors for the smart features
    public string PickupViolationsCron { get; set; } = "* * * * *"; // every minute: مخالفات الاستلام

    /// <summary>
    /// Create/upgrade the "hangfire" schema at start-up. Needs schema rights (db_ddladmin); in production run once with it,
    /// then set Jobs__PrepareSchema=false and revoke db_ddladmin from the application's login (see deploy\README.md).
    /// </summary>
    public bool PrepareSchema { get; set; } = true;
}

/// <summary>Hangfire, stored in the same SQL Server database (schema "hangfire").</summary>
public static class BackgroundJobs
{
    public static IServiceCollection AddBackgroundJobs(this IServiceCollection services, IConfiguration configuration)
    {
        var options = configuration.GetSection(JobOptions.Section).Get<JobOptions>() ?? new JobOptions();
        if (!options.Enabled) return services;

        services.AddHangfire((sp, config) => config
            .SetDataCompatibilityLevel(CompatibilityLevel.Version_180)
            .UseSimpleAssemblyNameTypeSerializer()
            .UseRecommendedSerializerSettings()
            .UseSqlServerStorage(
                sp.GetRequiredService<IConfiguration>().GetConnectionString("Default"),
                new SqlServerStorageOptions
                {
                    SchemaName = "hangfire",
                    PrepareSchemaIfNecessary = options.PrepareSchema,
                    QueuePollInterval = TimeSpan.FromSeconds(15),
                    SqlClientFactory = Microsoft.Data.SqlClient.SqlClientFactory.Instance,
                }));
        services.AddHangfireServer(o =>
        {
            o.WorkerCount = 2;
            o.ServerName = $"servicedesk-{Environment.MachineName}";
        });
        return services;
    }

    public static WebApplication UseBackgroundJobs(this WebApplication app)
    {
        var options = app.Configuration.GetSection(JobOptions.Section).Get<JobOptions>() ?? new JobOptions();
        if (!options.Enabled) return app;

        var jobs = app.Services.GetRequiredService<IRecurringJobManager>();
        var utc = new RecurringJobOptions { TimeZone = TimeZoneInfo.Utc };
        jobs.AddOrUpdate<SlaMonitorJob>("sla-monitor", j => j.RunAsync(CancellationToken.None), options.SlaMonitorCron, utc);
        jobs.AddOrUpdate<AutoCloseHangfireJob>("auto-close", j => j.RunAsync(CancellationToken.None), options.AutoCloseCron, utc);
        jobs.AddOrUpdate<MaintenanceHangfireJob>("maintenance", j => j.RunAsync(CancellationToken.None), options.MaintenanceCron, utc);
        jobs.AddOrUpdate<AiIndexHangfireJob>("ai-index", j => j.RunAsync(CancellationToken.None), options.AiIndexCron, utc);
        jobs.AddOrUpdate<PickupViolationsHangfireJob>("pickup-violations", j => j.RunAsync(CancellationToken.None), options.PickupViolationsCron, utc);

        var backup = app.Configuration.GetSection(BackupOptions.Section).Get<BackupOptions>() ?? new BackupOptions();
        if (backup.Enabled)
            jobs.AddOrUpdate<DatabaseBackupJob>("database-backup", j => j.RunAsync(CancellationToken.None), backup.Cron, utc);
        else
            jobs.RemoveIfExists("database-backup");

        // The dashboard has no JWT login; expose it only to local requests in development.
        if (app.Environment.IsDevelopment())
            app.UseHangfireDashboard("/hangfire", new DashboardOptions { Authorization = [new LocalRequestsOnlyAuthorizationFilter()] });
        return app;
    }
}

// Thin Hangfire entry points. A run that starts while the previous one still holds the lock waits up to the timeout,
// then fails (no retry); the next scheduled run picks up the work.

public class SlaMonitorJob(ISlaMonitor monitor)
{
    [DisableConcurrentExecution(timeoutInSeconds: 60)]
    [AutomaticRetry(Attempts = 0)]
    public Task RunAsync(CancellationToken ct) => monitor.RunAsync(null, ct);
}

public class PickupViolationsHangfireJob(ServiceDesk.Application.Features.Violations.IPickupViolationMonitor monitor)
{
    [DisableConcurrentExecution(timeoutInSeconds: 60)]
    [AutomaticRetry(Attempts = 0)]
    public Task RunAsync(CancellationToken ct) => monitor.RunAsync(null, ct);
}

public class MaintenanceHangfireJob(IMaintenanceJob job)
{
    [DisableConcurrentExecution(timeoutInSeconds: 600)]
    [AutomaticRetry(Attempts = 2)]
    public Task RunAsync(CancellationToken ct) => job.RunAsync(null, ct);
}

public class AutoCloseHangfireJob(IAutoCloseJob job)
{
    [DisableConcurrentExecution(timeoutInSeconds: 300)]
    [AutomaticRetry(Attempts = 1)]
    public Task RunAsync(CancellationToken ct) => job.RunAsync(null, ct);
}

public class AiIndexHangfireJob(IEmbeddingIndexer indexer)
{
    [DisableConcurrentExecution(timeoutInSeconds: 600)]
    [AutomaticRetry(Attempts = 0)]
    public Task RunAsync(CancellationToken ct) => indexer.RunAsync(ct);
}
