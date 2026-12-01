using Microsoft.EntityFrameworkCore;
using ServiceDesk.Application.Common;
using ServiceDesk.Domain.Constants;
using ServiceDesk.Domain.Entities;

namespace ServiceDesk.Application.Features.Audit;

public record ActivityLogItem(
    long Id,
    DateTime OccurredAt,
    Guid? UserId,
    string? UserName,
    string? FullName,
    string? Role,
    string? IpAddress,
    string Method,
    string Action,
    string Category,
    string Description,
    bool IsWrite,
    string? EntityType,
    string? EntityId,
    int StatusCode,
    bool Succeeded,
    string? ErrorCode,
    int DurationMs);

public record ActivityLogDetail(
    long Id,
    DateTime OccurredAt,
    Guid? UserId,
    string? UserName,
    string? FullName,
    string? Role,
    string? IpAddress,
    string? UserAgent,
    string Method,
    string Path,
    string? Query,
    string Action,
    string Category,
    string Description,
    bool IsWrite,
    string? EntityType,
    string? EntityId,
    int StatusCode,
    bool Succeeded,
    string? ErrorCode,
    string? ErrorMessage,
    int DurationMs,
    string? RequestBody,
    string? TraceId);

public class ActivityLogQuery
{
    public DateTime? From { get; set; }
    public DateTime? To { get; set; }
    public Guid? UserId { get; set; }
    /// <summary>Matches the person's name or account, the description, the path, the record id or the IP.</summary>
    public string? Search { get; set; }
    public string? Category { get; set; }
    public string? Action { get; set; }
    public bool? Succeeded { get; set; }
    /// <summary>true: changes only; false: views only.</summary>
    public bool? IsWrite { get; set; }
    public string? EntityType { get; set; }
    public string? EntityId { get; set; }
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 50;
}

public interface IActivityLogService
{
    Task<PagedResult<ActivityLogItem>> SearchAsync(ActivityLogQuery query, CancellationToken ct);
    Task<ActivityLogDetail> GetAsync(long id, CancellationToken ct);
    /// <summary>The rows matching the query (newest first), up to <paramref name="max"/>, for export.</summary>
    Task<IReadOnlyList<ActivityLogDetail>> ExportAsync(ActivityLogQuery query, int max, CancellationToken ct);
}

/// <summary>
/// Read side of "سجل النشاط". Same visibility rules as the audit log: the general manager's activity is hidden from
/// everyone else, and account / access / sign-in rows need a users or roles permission.
/// </summary>
public class ActivityLogService(IAppDbContext db, ICurrentUser me) : IActivityLogService
{
    /// <summary>Areas about accounts and access (kept in step with the API's ActivityCatalog.AccountCategories).</summary>
    public static readonly string[] AccountCategories = ["Users", "Access", "Auth"];

    public async Task<PagedResult<ActivityLogItem>> SearchAsync(ActivityLogQuery q, CancellationToken ct) =>
        await Filtered(q)
            .OrderByDescending(a => a.OccurredAt).ThenByDescending(a => a.Id)
            .Select(a => new ActivityLogItem(a.Id, a.OccurredAt, a.UserId, a.UserName, a.FullName, a.Role, a.IpAddress, a.Method,
                a.Action, a.Category, a.Description, a.IsWrite, a.EntityType, a.EntityId, a.StatusCode, a.Succeeded, a.ErrorCode,
                a.DurationMs))
            .ToPagedAsync(q.Page, q.PageSize, ct);

    public async Task<ActivityLogDetail> GetAsync(long id, CancellationToken ct) =>
        await Detail(Visible().Where(a => a.Id == id)).FirstOrDefaultAsync(ct)
        ?? throw new NotFoundException("العملية", id);

    public async Task<IReadOnlyList<ActivityLogDetail>> ExportAsync(ActivityLogQuery q, int max, CancellationToken ct) =>
        await Detail(Filtered(q).OrderByDescending(a => a.OccurredAt).ThenByDescending(a => a.Id).Take(max)).ToListAsync(ct);

    private IQueryable<ActivityLog> Filtered(ActivityLogQuery q)
    {
        var query = Visible();
        if (q.From is { } from) query = query.Where(a => a.OccurredAt >= from);
        if (q.To is { } to) query = query.Where(a => a.OccurredAt < to);
        if (q.UserId is { } userId) query = query.Where(a => a.UserId == userId);
        if (!string.IsNullOrWhiteSpace(q.Category)) query = query.Where(a => a.Category == q.Category);
        if (!string.IsNullOrWhiteSpace(q.Action)) query = query.Where(a => a.Action == q.Action);
        if (q.Succeeded is { } ok) query = query.Where(a => a.Succeeded == ok);
        if (q.IsWrite is { } write) query = query.Where(a => a.IsWrite == write);
        if (!string.IsNullOrWhiteSpace(q.EntityType)) query = query.Where(a => a.EntityType == q.EntityType);
        if (!string.IsNullOrWhiteSpace(q.EntityId)) query = query.Where(a => a.EntityId == q.EntityId.Trim());
        if (!string.IsNullOrWhiteSpace(q.Search))
        {
            var s = q.Search.Trim();
            query = query.Where(a => (a.FullName != null && a.FullName.Contains(s)) || (a.UserName != null && a.UserName.Contains(s))
                || a.Description.Contains(s) || a.Path.Contains(s) || (a.EntityId != null && a.EntityId == s)
                || (a.IpAddress != null && a.IpAddress == s));
        }
        return query;
    }

    private IQueryable<ActivityLog> Visible()
    {
        var query = db.ActivityLogs.AsNoTracking();
        if (me.Access is not { } a) return query.Where(_ => false);
        // The general manager's account is hidden from everyone else: neither what he did nor what was done to it.
        var myId = a.UserId;
        var gmIds = db.UserRoles.Where(ur => ur.Role.Name == SystemRoles.GeneralManager && ur.UserId != myId).Select(ur => ur.UserId);
        var gmKeys = gmIds.Select(id => id.ToString());
        query = query.Where(x => (x.UserId == null || !gmIds.Contains(x.UserId.Value))
                                 && (x.EntityType != "User" || x.EntityId == null || !gmKeys.Contains(x.EntityId)));
        if (!a.HasAny(Permissions.Users.View, Permissions.Roles.View))
            query = query.Where(x => !AccountCategories.Contains(x.Category));
        return query;
    }

    private static IQueryable<ActivityLogDetail> Detail(IQueryable<ActivityLog> q) => q.Select(a => new ActivityLogDetail(
        a.Id, a.OccurredAt, a.UserId, a.UserName, a.FullName, a.Role, a.IpAddress, a.UserAgent, a.Method, a.Path, a.Query, a.Action,
        a.Category, a.Description, a.IsWrite, a.EntityType, a.EntityId, a.StatusCode, a.Succeeded, a.ErrorCode, a.ErrorMessage,
        a.DurationMs, a.RequestBody, a.TraceId));
}
