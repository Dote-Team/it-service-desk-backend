using System.Collections.Concurrent;
using System.Diagnostics;
using System.IdentityModel.Tokens.Jwt;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Threading.Channels;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.EntityFrameworkCore;
using ServiceDesk.Application.Common;
using ServiceDesk.Domain.Entities;
using ServiceDesk.Infrastructure.Persistence;

namespace ServiceDesk.Api.Infrastructure.Activity;

/// <summary>Hand-off between requests and the background writer (requests never wait for the database).</summary>
public sealed class ActivityLogQueue
{
    private readonly Channel<ActivityLog> _channel = Channel.CreateBounded<ActivityLog>(
        new BoundedChannelOptions(100_000) { FullMode = BoundedChannelFullMode.DropWrite, SingleReader = true });
    private long _dropped;

    public ChannelReader<ActivityLog> Reader => _channel.Reader;
    public long Dropped => Interlocked.Read(ref _dropped);

    public void Enqueue(ActivityLog entry)
    {
        if (!_channel.Writer.TryWrite(entry)) Interlocked.Increment(ref _dropped);
    }
}

/// <summary>
/// "سجل النشاط": records every API operation a person performs — after the access profile is known (who) and around
/// authorization, validation and the handlers (so refusals and failures are recorded too). Bodies are kept redacted.
/// </summary>
public sealed partial class ActivityLogMiddleware(RequestDelegate next, ActivityLogQueue queue, ILogger<ActivityLogMiddleware> logger)
{
    private const int MaxBodyBytes = 64 * 1024;
    private const int MaxStoredBody = 4000;

    /// <summary>The same read by the same person (a screen refreshing itself) is recorded once per window.</summary>
    private static readonly TimeSpan ReadRepeatWindow = TimeSpan.FromMinutes(5);
    private static readonly ConcurrentDictionary<string, DateTime> RecentReads = new();

    [GeneratedRegex("pass|token|secret|signingkey|otp|pin", RegexOptions.IgnoreCase)]
    private static partial Regex SecretKey();

    public async Task InvokeAsync(HttpContext http)
    {
        var path = http.Request.Path.Value ?? "";
        if (!path.StartsWith("/api/", StringComparison.OrdinalIgnoreCase)
            || http.GetEndpoint()?.Metadata.GetMetadata<ControllerActionDescriptor>() is not { } descriptor)
        {
            await next(http);
            return;
        }

        var method = http.Request.Method;
        var info = ActivityCatalog.Describe(descriptor.ControllerName, descriptor.ActionName, method);
        var isWrite = !HttpMethods.IsGet(method) && !HttpMethods.IsHead(method);
        if (info.Skip)
        {
            await next(http);
            return;
        }

        var access = AccessProfileMiddleware.Get(http);
        var userId = access?.UserId
                     ?? (Guid.TryParse(http.User.FindFirst(JwtRegisteredClaimNames.Sub)?.Value, out var sub) ? sub : (Guid?)null);
        if (!isWrite && IsRepeatedRead(userId, path, http.Request.QueryString.Value))
        {
            await next(http);
            return;
        }

        var body = isWrite ? await ReadBodyAsync(http.Request) : null;
        var watch = Stopwatch.StartNew();
        Exception? failure = null;
        try
        {
            await next(http);
        }
        catch (Exception ex)
        {
            failure = ex;
            throw;
        }
        finally
        {
            watch.Stop();
            try
            {
                Record(http, descriptor, info, isWrite, userId, access?.RoleName, body, watch.Elapsed, failure);
            }
            catch (Exception ex)
            {
                // The log must never break the request it describes.
                logger.LogWarning(ex, "Activity log entry could not be built for {Path}", path);
            }
        }
    }

    private void Record(HttpContext http, ControllerActionDescriptor descriptor, ActivityCatalog.Entry info, bool isWrite,
        Guid? userId, string? role, string? body, TimeSpan elapsed, Exception? failure)
    {
        // An exception is turned into its status by the handler further out; read it from the exception here.
        var status = failure switch
        {
            null => http.Response.StatusCode,
            RequestValidationException => 400,
            NotFoundException => 404,
            UnauthorizedException => 401,
            ForbiddenException => 403,
            ConflictException or DbUpdateConcurrencyException => 409,
            BusinessRuleException => 422,
            OperationCanceledException => 499,
            _ => 500,
        };
        var code = failure switch
        {
            AppException { Code: { } c } => c,
            RequestValidationException => "validation",
            DbUpdateConcurrencyException => "concurrency",
            OperationCanceledException => "client_closed",
            null => status switch
            {
                400 => "validation", 401 => "unauthorized", 403 => "forbidden", 404 => "not_found", 409 => "conflict",
                429 => "rate_limited", >= 500 => "server_error", _ => null,
            },
            _ => "server_error",
        };

        string? entityId = http.GetRouteValue("id")?.ToString()
                           ?? http.GetRouteValue("ticketId")?.ToString();
        // Created records: their id is the last segment of the Location header (201 Created).
        if (entityId is null && status == 201 && http.Response.Headers.Location.ToString() is { Length: > 0 } location)
            entityId = location.TrimEnd('/').Split('/')[^1];

        // A sign-in names the account in its body (the password is never kept).
        string? userName = null;
        if (descriptor.ControllerName == "Auth" && descriptor.ActionName is "Login" or "Register" && body is not null)
            userName = TryReadString(body, "login") ?? TryReadString(body, "userName");

        var entry = new ActivityLog
        {
            OccurredAt = DateTime.UtcNow - elapsed,
            UserId = userId,
            UserName = Cut(userName, 256),
            Role = Cut(role, 100),
            IpAddress = Cut(http.Connection.RemoteIpAddress?.ToString(), 64),
            UserAgent = Cut(http.Request.Headers.UserAgent.ToString(), 300),
            Method = http.Request.Method,
            Path = Cut(http.Request.Path.Value, 400)!,
            Query = Cut(http.Request.QueryString.HasValue ? http.Request.QueryString.Value : null, 1000),
            Action = Cut($"{descriptor.ControllerName}.{descriptor.ActionName}", 100)!,
            Category = info.Category,
            Description = Cut(info.Description, 300)!,
            IsWrite = isWrite,
            EntityType = info.EntityType,
            EntityId = Cut(entityId, 64),
            StatusCode = status,
            Succeeded = status < 400,
            ErrorCode = Cut(code, 100),
            ErrorMessage = Cut(failure is AppException or RequestValidationException ? failure.Message : null, 500),
            DurationMs = (int)Math.Min(int.MaxValue, elapsed.TotalMilliseconds),
            RequestBody = body,
            TraceId = Cut(System.Diagnostics.Activity.Current?.TraceId.ToString() ?? http.TraceIdentifier, 64),
        };
        queue.Enqueue(entry);
    }

    private static bool IsRepeatedRead(Guid? userId, string path, string? query)
    {
        var key = $"{userId}|{path}|{query}";
        var now = DateTime.UtcNow;
        if (RecentReads.TryGetValue(key, out var last) && now - last < ReadRepeatWindow) return true;
        RecentReads[key] = now;
        if (RecentReads.Count > 50_000)
        {
            foreach (var (k, at) in RecentReads)
                if (now - at >= ReadRepeatWindow) RecentReads.TryRemove(k, out _);
        }
        return false;
    }

    /// <summary>JSON bodies only (a file upload is described by its record, not its bytes), redacted and cut.</summary>
    private static async Task<string?> ReadBodyAsync(HttpRequest request)
    {
        if (request.ContentLength is null or 0 or > MaxBodyBytes) return null;
        if (request.ContentType?.Contains("json", StringComparison.OrdinalIgnoreCase) != true) return null;
        request.EnableBuffering();
        using var reader = new StreamReader(request.Body, Encoding.UTF8, leaveOpen: true);
        var raw = await reader.ReadToEndAsync();
        request.Body.Position = 0;
        return Redact(raw);
    }

    private static readonly JsonSerializerOptions Json = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>Every property whose name looks like a secret becomes "***", at any depth.</summary>
    public static string? Redact(string raw)
    {
        try
        {
            var node = JsonNode.Parse(raw);
            Scrub(node);
            return Cut(node?.ToJsonString(Json), MaxStoredBody);
        }
        catch (JsonException)
        {
            return null; // not JSON: nothing is kept rather than risk a secret
        }

        static void Scrub(JsonNode? n)
        {
            switch (n)
            {
                case JsonObject o:
                    foreach (var key in o.Select(p => p.Key).ToList())
                    {
                        if (SecretKey().IsMatch(key)) o[key] = "***";
                        else Scrub(o[key]);
                    }
                    break;
                case JsonArray a:
                    foreach (var item in a) Scrub(item);
                    break;
            }
        }
    }

    private static string? TryReadString(string json, string property)
    {
        try
        {
            return JsonNode.Parse(json)?[property]?.GetValue<string>();
        }
        catch
        {
            return null;
        }
    }

    private static string? Cut(string? value, int max) =>
        string.IsNullOrEmpty(value) ? null : value.Length <= max ? value : value[..max];
}

/// <summary>
/// Writes the queued activity in batches (one insert per batch, not per request). Names the people and, for tickets,
/// adds the ticket number to the description so the log reads on its own. Also emits each operation as a structured
/// log event (file / log collector).
/// </summary>
public sealed class ActivityLogWriter(ActivityLogQueue queue, IServiceScopeFactory scopes, ILogger<ActivityLogWriter> logger)
    : BackgroundService
{
    private const int BatchSize = 500;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var batch = new List<ActivityLog>(BatchSize);
        long reportedDrops = 0;
        while (await WaitAsync(stoppingToken))
        {
            // Gather what arrived within a moment, up to a batch.
            var until = DateTime.UtcNow.AddMilliseconds(500);
            while (batch.Count < BatchSize && (queue.Reader.TryRead(out var item) || (DateTime.UtcNow < until && await PauseAsync(stoppingToken))))
                if (item is not null) batch.Add(item);

            await WriteAsync(batch);
            batch.Clear();

            if (queue.Dropped > reportedDrops)
            {
                logger.LogError("Activity log queue full: {Dropped} entries were dropped so far", queue.Dropped);
                reportedDrops = queue.Dropped;
            }
        }

        // Shutting down: write whatever is still queued.
        while (queue.Reader.TryRead(out var rest)) batch.Add(rest);
        if (batch.Count > 0) await WriteAsync(batch);
    }

    private async Task<bool> WaitAsync(CancellationToken ct)
    {
        try
        {
            return await queue.Reader.WaitToReadAsync(ct);
        }
        catch (OperationCanceledException)
        {
            return false;
        }
    }

    private static async Task<bool> PauseAsync(CancellationToken ct)
    {
        try
        {
            await Task.Delay(50, ct);
            return true;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
    }

    private async Task WriteAsync(List<ActivityLog> batch)
    {
        if (batch.Count == 0) return;
        try
        {
            using var scope = scopes.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

            // Sign-ins and registrations arrive without a user: link them to the account they named (if it exists).
            var named = batch.Where(a => a.UserId is null && a.UserName is not null)
                .Select(a => a.UserName!.Trim().ToUpperInvariant()).Distinct().ToList();
            if (named.Count > 0)
            {
                var accounts = await db.Users.AsNoTracking()
                    .Where(u => named.Contains(u.NormalizedUserName!) || named.Contains(u.NormalizedEmail!))
                    .Select(u => new { u.Id, u.NormalizedUserName, u.NormalizedEmail }).ToListAsync();
                foreach (var a in batch.Where(a => a.UserId is null && a.UserName is not null))
                {
                    var key = a.UserName!.Trim().ToUpperInvariant();
                    a.UserId = accounts.FirstOrDefault(u => u.NormalizedUserName == key || u.NormalizedEmail == key)?.Id;
                }
            }

            var userIds = batch.Select(a => a.UserId).OfType<Guid>().Distinct().ToList();
            var users = await db.Users.AsNoTracking().Where(u => userIds.Contains(u.Id))
                .Select(u => new
                {
                    u.Id, u.UserName, u.FullName,
                    Role = u.UserRoles.OrderByDescending(ur => ur.Role.Rank).Select(ur => ur.Role.DisplayName).FirstOrDefault(),
                    Hidden = u.UserRoles.Any(ur => ur.Role.Name == ServiceDesk.Domain.Constants.SystemRoles.GeneralManager),
                })
                .ToDictionaryAsync(u => u.Id);
            var ticketIds = batch.Where(a => a.EntityType == "Ticket" && Guid.TryParse(a.EntityId, out _))
                .Select(a => Guid.Parse(a.EntityId!)).Distinct().ToList();
            var numbers = ticketIds.Count == 0
                ? new Dictionary<Guid, string>()
                : await db.Tickets.AsNoTracking().Where(t => ticketIds.Contains(t.Id))
                    .Select(t => new { t.Id, t.TicketNumber }).ToDictionaryAsync(t => t.Id, t => t.TicketNumber);

            foreach (var a in batch)
            {
                if (a.UserId is { } id && users.TryGetValue(id, out var u))
                {
                    a.UserName = u.UserName ?? a.UserName;
                    a.FullName = u.FullName;
                    a.Role ??= u.Role; // sign-ins happen before the session exists
                }
                if (a.EntityType == "Ticket" && Guid.TryParse(a.EntityId, out var tid) && numbers.TryGetValue(tid, out var number)
                    && a.Description.Length < 280)
                    a.Description = $"{a.Description} #{number}";

                // The general manager's account shows nowhere, the server's log files included (his own rows stay in
                // the database, where only he can read them).
                var hiddenActor = a.UserId is { } aid && users.TryGetValue(aid, out var au) && au.Hidden;
                logger.LogInformation(
                    "Activity {ActivityAction} {ActivityResult} by {ActivityUser} ({ActivityRole}) from {ActivityIp}: {ActivityDescription} [{ActivityEntityType} {ActivityEntityId}] {StatusCode} in {DurationMs} ms",
                    a.Action, a.Succeeded ? "ok" : a.ErrorCode, hiddenActor ? HiddenAccounts.Label : a.UserName ?? "anonymous",
                    hiddenActor ? "-" : a.Role ?? "-", hiddenActor ? "-" : a.IpAddress, a.Description,
                    a.EntityType, a.EntityId, a.StatusCode, a.DurationMs);
            }

            db.ActivityLogs.AddRange(batch);
            await db.SaveChangesAsync(CancellationToken.None);
        }
        catch (Exception ex)
        {
            // Never lose silently: the operations still reach the log file above; the database insert is retried by nothing.
            logger.LogError(ex, "Writing {Count} activity log entries failed", batch.Count);
        }
    }
}
