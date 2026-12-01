using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Scalar.AspNetCore;
using Serilog;
using ServiceDesk.Api.Controllers;
using ServiceDesk.Api.Infrastructure;
using ServiceDesk.Api.Realtime;
using ServiceDesk.Application;
using ServiceDesk.Application.Common;
using ServiceDesk.Infrastructure;
using ServiceDesk.Infrastructure.Jobs;
using ServiceDesk.Infrastructure.Persistence;

var builder = WebApplication.CreateBuilder(args);

// Fail fast on development secrets / missing configuration in production.
ProductionGuard.Validate(builder.Configuration, builder.Environment);

builder.WebHost.ConfigureKestrel(o => o.AddServerHeader = false);

builder.Host.UseSerilog((context, services, logger) =>
{
    logger
        .ReadFrom.Configuration(context.Configuration)
        .ReadFrom.Services(services)
        .Enrich.FromLogContext()
        .Enrich.WithProperty("Application", "ServiceDesk")
        .Enrich.WithProperty("Environment", context.HostingEnvironment.EnvironmentName);
    // The console is for development; in production it only slows every request down (IIS discards it anyway).
    if (!context.HostingEnvironment.IsProduction()) logger.WriteTo.Console();

    // Logs:Directory → two extra JSON files next to the main log (Serilog:WriteTo):
    //  activity-*.log  every user operation (سجل النشاط) as a structured event, for auditors and log collectors;
    //  errors-*.log    warnings and errors only, to see problems at a glance.
    if (context.Configuration["Logs:Directory"] is { Length: > 0 } dir)
    {
        var json = new Serilog.Formatting.Compact.CompactJsonFormatter();
        var keep = context.Configuration.GetValue("Logs:RetainedDays", 90);
        logger.WriteTo.Logger(l => l
            .Filter.ByIncludingOnly(Serilog.Filters.Matching.FromSource<ServiceDesk.Api.Infrastructure.Activity.ActivityLogWriter>())
            .WriteTo.File(json, Path.Combine(dir, "activity-.log"), rollingInterval: RollingInterval.Day,
                retainedFileCountLimit: keep, fileSizeLimitBytes: 50L * 1024 * 1024, rollOnFileSizeLimit: true, shared: true));
        logger.WriteTo.File(json, Path.Combine(dir, "errors-.log"), restrictedToMinimumLevel: Serilog.Events.LogEventLevel.Warning,
            rollingInterval: RollingInterval.Day, retainedFileCountLimit: keep, fileSizeLimitBytes: 50L * 1024 * 1024,
            rollOnFileSizeLimit: true, shared: true);
    }
});

builder.Services.AddApplication();
builder.Services.AddInfrastructure();
builder.Services.AddBackgroundJobs(builder.Configuration);

builder.Services.AddSignalR().AddJsonProtocol(o => o.PayloadSerializerOptions.Converters.Add(new JsonStringEnumConverter()));
builder.Services.AddSingleton<IUserIdProvider, SubClaimUserIdProvider>();
// سجل النشاط: requests hand entries to a queue; one background writer stores them in batches.
builder.Services.AddSingleton<ServiceDesk.Api.Infrastructure.Activity.ActivityLogQueue>();
builder.Services.AddHostedService<ServiceDesk.Api.Infrastructure.Activity.ActivityLogWriter>();
builder.Services.AddSingleton<IRealtimePublisher, SignalRRealtimePublisher>();

builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<ICurrentUser, CurrentUser>();

builder.Services
    .AddControllers(o => o.Filters.Add<ValidationFilter>())
    .AddJsonOptions(o =>
    {
        o.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter());
        o.JsonSerializerOptions.Converters.Add(new ServiceDesk.Api.Infrastructure.UtcDateTimeConverter());
        // A malformed body answers "invalid value", without the internal type names of the exception text.
        o.AllowInputFormatterExceptionMessages = false;
    });

builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<AppExceptionHandler>();
builder.Services.AddAuthorization();
// Permission-based authorization ([HasPermission]): permissions come from the database, never from the token.
builder.Services.AddSingleton<Microsoft.AspNetCore.Authorization.IAuthorizationPolicyProvider, PermissionPolicyProvider>();
builder.Services.AddScoped<Microsoft.AspNetCore.Authorization.IAuthorizationHandler, PermissionAuthorizationHandler>();

builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;

    // Per-IP limit on login/refresh/register to slow down password guessing.
    o.AddPolicy(RateLimitPolicies.Auth, http => RateLimitPartition.GetFixedWindowLimiter(
        http.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = builder.Configuration.GetValue("RateLimiting:AuthPermitPerMinute", 10),
            Window = TimeSpan.FromMinutes(1),
        }));

    // Per-user limit on what creates content (tickets, notes, replies, attachments): a valid account
    // can't flood the board, the notifications or the attachment disk.
    o.AddPolicy(RateLimitPolicies.Submissions, http => RateLimitPartition.GetFixedWindowLimiter(
        http.User.FindFirst(JwtRegisteredClaimNames.Sub)?.Value ?? "ip:" + http.Connection.RemoteIpAddress,
        _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = builder.Configuration.GetValue("RateLimiting:SubmissionsPerMinute", 20),
            Window = TimeSpan.FromMinutes(1),
        }));

    // Global ceiling per user (or per IP when anonymous) against runaway clients.
    // SignalR long-polling and health probes are exempt.
    o.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(http =>
    {
        if (http.Request.Path.StartsWithSegments("/hubs") || http.Request.Path.StartsWithSegments("/health"))
            return RateLimitPartition.GetNoLimiter("exempt");
        var key = http.User.FindFirst(JwtRegisteredClaimNames.Sub)?.Value is { } sub
            ? "user:" + sub
            : "ip:" + http.Connection.RemoteIpAddress;
        return RateLimitPartition.GetFixedWindowLimiter(key, _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = builder.Configuration.GetValue("RateLimiting:GlobalPermitPerMinute", 600),
            Window = TimeSpan.FromMinutes(1),
        });
    });
});

var allowedOrigins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? [];
builder.Services.AddCors(o => o.AddDefaultPolicy(p => p
    .WithOrigins(allowedOrigins)
    .AllowAnyHeader()
    .AllowAnyMethod()
    .AllowCredentials()));

// Behind a reverse proxy / load balancer: trust X-Forwarded-* only from the configured proxies,
// so audit logs and rate limits see the real client IP.
if (builder.Configuration.GetValue<bool>("ForwardedHeaders:Enabled"))
{
    builder.Services.Configure<ForwardedHeadersOptions>(o =>
    {
        o.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
        o.KnownProxies.Clear();
        foreach (var proxy in builder.Configuration.GetSection("ForwardedHeaders:KnownProxies").Get<string[]>() ?? [])
            o.KnownProxies.Add(IPAddress.Parse(proxy));
    });
}

builder.Services.AddOpenApi(o => o.AddDocumentTransformer<BearerSecuritySchemeTransformer>());
builder.Services.AddHealthChecks().AddDbContextCheck<AppDbContext>("database", tags: ["ready"]);

var app = builder.Build();

await InitializeDatabaseAsync(app);
app.UseBackgroundJobs(); // after migration: Hangfire creates its schema in the same database

if (app.Configuration.GetValue<bool>("ForwardedHeaders:Enabled")) app.UseForwardedHeaders();
app.UseMiddleware<SecurityHeadersMiddleware>();

// Request logging wraps the exception handler so it records the final status code (e.g. 401), not a 500.
app.UseSerilogRequestLogging(o => o.EnrichDiagnosticContext = (diag, http) =>
{
    diag.Set("UserId", http.User.FindFirst(JwtRegisteredClaimNames.Sub)?.Value ?? "-");
    diag.Set("ClientIp", http.Connection.RemoteIpAddress?.ToString() ?? "-");
});
app.UseExceptionHandler();
app.UseStatusCodePages();

// Interactive docs: development, and the staging site the front-end team builds against.
if (app.Environment.IsDevelopment() || app.Environment.IsStaging())
{
    app.MapOpenApi();
    app.MapScalarApiReference(o => o.WithTitle("IT Service Desk API"));

    // Swagger UI over the same OpenAPI document; the site root opens it.
    app.UseSwaggerUI(o =>
    {
        o.SwaggerEndpoint("/openapi/v1.json", "IT Service Desk API v1");
        o.DocumentTitle = "IT Service Desk API";
        o.EnablePersistAuthorization(); // keep the Bearer token across page reloads
    });
    app.MapGet("/", () => Results.Redirect("/swagger")).ExcludeFromDescription();
}
if (!app.Environment.IsDevelopment())
{
    app.UseHsts();
    app.UseHttpsRedirection();
}

app.UseCors();
app.UseAuthentication();
app.UseMiddleware<AccessProfileMiddleware>();
// After the profile (who) and before authorization and rate limiting, so refused calls are recorded too.
app.UseMiddleware<ServiceDesk.Api.Infrastructure.Activity.ActivityLogMiddleware>();
app.UseAuthorization();
app.UseRateLimiter();

app.MapControllers();
// A live connection ends when its access token expires, so a revoked or suspended account can't keep listening.
app.MapHub<LiveHub>(LiveHub.Path, o => o.CloseOnAuthenticationExpiration = true);

// Liveness: the process answers. Readiness: it can also reach the database.
app.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = _ => false, ResponseWriter = WriteHealth });
app.MapHealthChecks("/health/ready", new HealthCheckOptions { Predicate = c => c.Tags.Contains("ready"), ResponseWriter = WriteHealth });
app.MapHealthChecks("/health", new HealthCheckOptions { Predicate = c => c.Tags.Contains("ready"), ResponseWriter = WriteHealth });

app.Run();

static async Task InitializeDatabaseAsync(WebApplication app)
{
    using var scope = app.Services.CreateScope();
    var config = app.Configuration;

    if (config.GetValue<bool>("Database:MigrateOnStartup"))
    {
        var database = scope.ServiceProvider.GetRequiredService<AppDbContext>().Database;
        // Index builds and data moves on large tables take longer than a request's 30 s command timeout.
        database.SetCommandTimeout(TimeSpan.FromMinutes(10));
        await database.MigrateAsync();
    }

    if (config.GetValue<bool>("Database:SeedOnStartup"))
        await scope.ServiceProvider.GetRequiredService<DbSeeder>().SeedAsync();
}

// Status per check only — never exception messages or connection details.
static Task WriteHealth(HttpContext http, HealthReport report)
{
    http.Response.ContentType = "application/json";
    return http.Response.WriteAsync(JsonSerializer.Serialize(new
    {
        status = report.Status.ToString(),
        durationMs = (int)report.TotalDuration.TotalMilliseconds,
        checks = report.Entries.ToDictionary(e => e.Key, e => e.Value.Status.ToString()),
    }));
}

public partial class Program;
