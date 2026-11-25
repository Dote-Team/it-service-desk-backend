using System.Text.Encodings.Web;
using System.Text.Json;
using ServiceDesk.Application.Common;
using ServiceDesk.Domain.Entities;

namespace ServiceDesk.Application.Features.Audit;

/// <summary>
/// Security events that are not entity changes (sign-ins, sign-outs, file downloads) for audit_logs.
/// The row is queued on the current unit of work; the caller's SaveChanges writes it.
/// Never pass passwords or tokens in <c>details</c>.
/// </summary>
public interface ISecurityEvents
{
    void Record(string entity, string? entityId, string action, object? details = null, Guid? userId = null);
}

public static class SecurityEventNames
{
    public const string Auth = "Auth";
    public const string LoginSucceeded = "LoginSucceeded";
    public const string LoginFailed = "LoginFailed";
    public const string LoginBlocked = "LoginBlocked";
    public const string Logout = "Logout";
    public const string LogoutEverywhere = "LogoutEverywhere";
    public const string RefreshTokenReused = "RefreshTokenReused";
    public const string PasswordChanged = "PasswordChanged";
    public const string Downloaded = "Downloaded";
}

public class SecurityEvents(IAppDbContext db, ICurrentUser me, TimeProvider clock) : ISecurityEvents
{
    private static readonly JsonSerializerOptions Json = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public void Record(string entity, string? entityId, string action, object? details = null, Guid? userId = null) =>
        db.AuditLogs.Add(new AuditLog
        {
            UserId = userId ?? me.UserId,
            Entity = entity,
            EntityId = entityId is { Length: > 50 } ? entityId[..50] : entityId,
            Action = action,
            Details = details is null ? null : JsonSerializer.Serialize(details, Json),
            IpAddress = me.IpAddress,
            CreatedAt = clock.GetUtcNow().UtcDateTime,
        });
}
