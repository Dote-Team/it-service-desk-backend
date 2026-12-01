using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using ServiceDesk.Application.Common;
using ServiceDesk.Application.Features.Tickets;
using ServiceDesk.Domain.Constants;

namespace ServiceDesk.Application.Features.Audit;

public record AuditLogDto(Guid Id, UserRef? User, string Entity, string? EntityId, string Action, JsonElement? Details, string? IpAddress, DateTime CreatedAt);

public class AuditQuery
{
    public string? Entity { get; set; }
    public string? EntityId { get; set; }
    public Guid? UserId { get; set; }
    public string? Action { get; set; }
    public DateTime? From { get; set; }
    public DateTime? To { get; set; }
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 50;
}

public interface IAuditService
{
    Task<PagedResult<AuditLogDto>> SearchAsync(AuditQuery query, CancellationToken ct);
}

/// <summary>Read side of audit_logs (rows are written automatically by the persistence layer).</summary>
public class AuditService(IAppDbContext db, ICurrentUser me) : IAuditService
{
    /// <summary>Records about accounts, roles and permissions: only for whoever manages users or roles.</summary>
    private static readonly string[] AccountEntities =
        ["AppUser", "AppUserRole", "UserPermission", "RolePermission", "AppRole", "Permission", "Access", "Auth", "RoleMigration"];

    public async Task<PagedResult<AuditLogDto>> SearchAsync(AuditQuery q, CancellationToken ct)
    {
        var query = db.AuditLogs.AsNoTracking();
        var myId = me.UserId;
        // The general manager's account is hidden from everyone else: neither what he did nor what was done to it.
        var gmIds = db.UserRoles.Where(ur => ur.Role.Name == SystemRoles.GeneralManager && ur.UserId != myId)
            .Select(ur => ur.UserId);
        var gmKeys = gmIds.Select(id => id.ToString());
        query = query.Where(a => (a.UserId == null || !gmIds.Contains(a.UserId.Value))
                                 && (a.EntityId == null || !gmKeys.Contains(a.EntityId)));
        if (me.Access?.HasAny(Permissions.Users.View, Permissions.Roles.View) != true)
            query = query.Where(a => !AccountEntities.Contains(a.Entity));
        if (!string.IsNullOrWhiteSpace(q.Entity)) query = query.Where(a => a.Entity == q.Entity);
        if (!string.IsNullOrWhiteSpace(q.EntityId)) query = query.Where(a => a.EntityId == q.EntityId);
        if (q.UserId is not null) query = query.Where(a => a.UserId == q.UserId);
        if (!string.IsNullOrWhiteSpace(q.Action)) query = query.Where(a => a.Action == q.Action);
        if (q.From is not null) query = query.Where(a => a.CreatedAt >= q.From);
        if (q.To is not null) query = query.Where(a => a.CreatedAt < q.To);

        var page = await query.OrderByDescending(a => a.CreatedAt).ThenByDescending(a => a.Id)
            .Select(a => new
            {
                a.Id, a.UserId, UserName = a.User != null ? a.User.FullName : null,
                a.Entity, a.EntityId, a.Action, a.Details, a.IpAddress, a.CreatedAt,
            })
            .ToPagedAsync(q.Page, q.PageSize, ct);

        return new PagedResult<AuditLogDto>(page.Items.Select(a => new AuditLogDto(
            a.Id,
            a.UserId is { } uid ? new UserRef(uid, a.UserName ?? "", null) : null,
            a.Entity, a.EntityId, a.Action,
            a.Details is null ? null : JsonSerializer.Deserialize<JsonElement>(a.Details),
            a.IpAddress, a.CreatedAt)).ToList(), page.Page, page.PageSize, page.TotalCount);
    }
}
