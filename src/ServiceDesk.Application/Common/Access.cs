using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using ServiceDesk.Domain.Constants;
using ServiceDesk.Domain.Entities;
using ServiceDesk.Domain.Enums;

namespace ServiceDesk.Application.Common;

/// <summary>
/// What one user may do, resolved from the database (never from the token): role permissions + per-user grants −
/// per-user denials (a denial always wins), plus the data scope. The super admin holds every permission.
/// </summary>
public sealed record AccessProfile(
    Guid UserId,
    string? RoleCode,
    string? RoleName,
    int Rank,
    bool IsSuperAdmin,
    bool IsProtected,
    Guid? UnitId,
    DataScope Scope,
    IReadOnlySet<string> Permissions)
{
    public bool Has(string permission) => IsSuperAdmin || Permissions.Contains(permission);

    public bool HasAny(params string[] permissions) => IsSuperAdmin || permissions.Any(Permissions.Contains);

    /// <summary>The permissions actually held (all of them for the super admin).</summary>
    public IReadOnlyCollection<string> Effective =>
        IsSuperAdmin ? PermissionCatalog.All.Select(p => p.Code).ToList() : Permissions.OrderBy(p => p).ToList();
}

public interface IAccessResolver
{
    /// <summary>Null when the account doesn't exist or isn't active.</summary>
    Task<AccessProfile?> GetAsync(Guid userId, CancellationToken ct);

    /// <summary>After a change to one user's role, grants, scope, unit or status.</summary>
    void Forget(Guid userId);

    /// <summary>After a change that touches many users (a role's permissions, the catalog).</summary>
    void ForgetAll();
}

/// <summary>Bumped by <see cref="IAccessResolver.ForgetAll"/>: every cached profile of an older generation is ignored.</summary>
public sealed class AccessCacheGeneration
{
    private long _value;
    public long Value => Interlocked.Read(ref _value);
    public void Bump() => Interlocked.Increment(ref _value);
}

public class AccessResolver(IAppDbContext db, IMemoryCache cache, AccessCacheGeneration generation) : IAccessResolver
{
    /// <summary>Upper bound only: every change made through the API clears the entry at once.</summary>
    public static readonly TimeSpan CacheFor = TimeSpan.FromMinutes(5);

    public async Task<AccessProfile?> GetAsync(Guid userId, CancellationToken ct)
    {
        var key = Key(userId);
        if (cache.TryGetValue(key, out AccessProfile? cached)) return cached;
        var profile = await LoadAsync(userId, ct);
        cache.Set(key, profile, CacheFor);
        return profile;
    }

    public void Forget(Guid userId) => cache.Remove(Key(userId));

    public void ForgetAll() => generation.Bump();

    private string Key(Guid userId) => $"access:{generation.Value}:{userId:N}";

    private async Task<AccessProfile?> LoadAsync(Guid userId, CancellationToken ct)
    {
        var user = await db.Users.AsNoTracking().Where(u => u.Id == userId)
            .Select(u => new
            {
                u.Id, u.Status, u.UnitId, u.DataScopeOverride, u.IsProtected,
                // One role per user; if data ever holds more, the highest rank applies.
                Role = u.UserRoles.OrderByDescending(ur => ur.Role.Rank)
                    .Select(ur => new { ur.RoleId, ur.Role.Name, ur.Role.DisplayName, ur.Role.Rank, ur.Role.DefaultDataScope })
                    .FirstOrDefault(),
            })
            .FirstOrDefaultAsync(ct);
        if (user is null || user.Status != UserStatus.Active) return null;

        var isAdminRole = user.Role?.Name == SystemRoles.SuperAdmin;
        var permissions = new HashSet<string>(StringComparer.Ordinal);
        if (isAdminRole)
        {
            // A system admin holds every active permission; a denial (set by another admin) restricts an extra admin.
            permissions.UnionWith(await db.Permissions.AsNoTracking().Where(p => p.IsActive).Select(p => p.Code).ToListAsync(ct));
        }
        else if (user.Role is not null)
        {
            permissions.UnionWith(await db.RolePermissions.AsNoTracking()
                .Where(rp => rp.RoleId == user.Role.RoleId && rp.Permission.IsActive)
                .Select(rp => rp.Permission.Code).ToListAsync(ct));
        }
        var overrides = await db.UserPermissions.AsNoTracking()
            .Where(up => up.UserId == userId && up.Permission.IsActive)
            .Select(up => new { up.Permission.Code, up.Effect }).ToListAsync(ct);
        permissions.UnionWith(overrides.Where(o => o.Effect == PermissionEffect.Grant).Select(o => o.Code));
        var denied = overrides.Where(o => o.Effect == PermissionEffect.Deny).Select(o => o.Code).ToList();
        if (isAdminRole && user.IsProtected) denied.Clear(); // the primary admin is never restricted
        permissions.ExceptWith(denied);
        // Unrestricted: every check passes (incl. the sensitive ones). A restricted admin goes through the checks.
        var isSuperAdmin = isAdminRole && denied.Count == 0;

        var scope = isSuperAdmin ? DataScope.All : user.DataScopeOverride ?? user.Role?.DefaultDataScope ?? DataScope.Own;
        return new AccessProfile(user.Id, user.Role?.Name, user.Role?.DisplayName, user.Role?.Rank ?? 0, isSuperAdmin,
            user.IsProtected, user.UnitId, scope, permissions);
    }
}

public static class AccessQueries
{
    /// <summary>
    /// Active users who hold the permission (same rule as <see cref="AccessResolver"/>, in SQL): used to pick
    /// technicians, shift staff and who receives an alert. Alerts pass <paramref name="includeSuperAdmin"/> = false so
    /// the super admin only gets the alerts its role subscribes to.
    /// </summary>
    public static IQueryable<AppUser> UsersHolding(this IAppDbContext db, string code, bool includeSuperAdmin = true) =>
        db.Users.Where(u => u.Status == UserStatus.Active
            && ((includeSuperAdmin && u.UserRoles.Any(ur => ur.Role.Name == SystemRoles.SuperAdmin)
                 && !u.Permissions.Any(p => p.Permission.Code == code && p.Effect == PermissionEffect.Deny))
                || (db.Permissions.Any(p => p.Code == code && p.IsActive)
                    && !u.Permissions.Any(p => p.Permission.Code == code && p.Effect == PermissionEffect.Deny)
                    && (u.Permissions.Any(p => p.Permission.Code == code && p.Effect == PermissionEffect.Grant)
                        || u.UserRoles.Any(ur => ur.Role.Permissions.Any(rp => rp.Permission.Code == code))))));

    public static Task<List<Guid>> IdsHoldingAsync(this IAppDbContext db, string code, CancellationToken ct, bool includeSuperAdmin = true) =>
        db.UsersHolding(code, includeSuperAdmin).Select(u => u.Id).ToListAsync(ct);

    /// <summary>The support team: whoever can work tickets (the technicians assigned, escalated to, put on shifts).</summary>
    public static IQueryable<AppUser> SupportStaff(this IAppDbContext db) => db.UsersHolding(Permissions.Tickets.Work);
}

/// <summary>Data scope filters. Without a signed-in profile they return nothing (fail closed).</summary>
public interface IDataScope
{
    IQueryable<Ticket> Tickets(IQueryable<Ticket> query);
    IQueryable<AppUser> Users(IQueryable<AppUser> query);
    Task<bool> CanSeeTicketAsync(Guid ticketId, CancellationToken ct);
    bool CanSeeUser(AppUser user);
}

public class DataScopeFilter(IAppDbContext db, ICurrentUser me) : IDataScope
{
    public IQueryable<Ticket> Tickets(IQueryable<Ticket> q)
    {
        if (me.Access is not { } a) return q.Where(_ => false);
        var userId = a.UserId;
        var dep = a.UnitId;
        switch (a.Scope)
        {
            case DataScope.All or DataScope.Center:
                return q;
            case DataScope.Unit when dep is not null:
                // The unit's own team work, its people's requests, tickets routed or escalated to it, and the shared
                // queue of new tickets nobody has routed or taken yet (so no ticket waits unseen).
                return q.Where(t => t.AssignedUnitId == dep
                    || (t.AssignedUnitId == null && t.OwnerId == null && t.AssigneeId == null && !t.Status.IsClosed)
                    || t.Requester.UnitId == dep
                    || (t.Owner != null && t.Owner.UnitId == dep)
                    || (t.Assignee != null && t.Assignee.UnitId == dep)
                    || t.OwnerId == userId || t.AssigneeId == userId || t.RequesterId == userId
                    || db.Escalations.Any(e => e.TicketId == t.Id && e.AcceptedAt == null
                                              && (e.ToUserId == userId || e.ToUnitId == dep)));
            case DataScope.Unit or DataScope.Assigned:
                return q.Where(t => t.OwnerId == userId || t.AssigneeId == userId || t.RequesterId == userId
                    || db.Escalations.Any(e => e.TicketId == t.Id && e.AcceptedAt == null
                                              && (e.ToUserId == userId || (dep != null && e.ToUnitId == dep))));
            default:
                return q.Where(t => t.RequesterId == userId);
        }
    }

    public IQueryable<AppUser> Users(IQueryable<AppUser> q)
    {
        if (me.Access is not { } a) return q.Where(_ => false);
        // The general manager's account is seen by nobody but the general manager.
        q = q.Where(u => u.Id == a.UserId || !u.UserRoles.Any(r => r.Role.Name == SystemRoles.GeneralManager));
        return a.Scope switch
        {
            DataScope.All or DataScope.Center => q,
            DataScope.Unit when a.UnitId is { } dep => q.Where(u => u.UnitId == dep || u.Id == a.UserId),
            _ => q.Where(u => u.Id == a.UserId),
        };
    }

    public bool CanSeeUser(AppUser user)
    {
        if (me.Access is not { } a) return false;
        if (user.Id != a.UserId && db.UserRoles.Any(ur => ur.UserId == user.Id && ur.Role.Name == SystemRoles.GeneralManager))
            return false;
        return a.Scope switch
        {
            DataScope.All or DataScope.Center => true,
            DataScope.Unit when a.UnitId is { } dep => user.UnitId == dep || user.Id == a.UserId,
            _ => user.Id == a.UserId,
        };
    }

    public Task<bool> CanSeeTicketAsync(Guid ticketId, CancellationToken ct) =>
        Tickets(db.Tickets.AsNoTracking().Where(t => t.Id == ticketId)).AnyAsync(ct);
}
