using Microsoft.EntityFrameworkCore;
using ServiceDesk.Application.Common;
using ServiceDesk.Domain.Constants;
using ServiceDesk.Domain.Entities;
using ServiceDesk.Domain.Enums;

namespace ServiceDesk.Application.Features.Users;

/// <summary>
/// A person in a picker list: enough to recognise and choose them, nothing about their account
/// (no login history, lockout or approval data — that stays on the admin-only /api/admin/users).
/// </summary>
public record DirectoryUser(
    Guid Id,
    string FullName,
    string UserName,
    UserStatus Status,
    IReadOnlyList<string> Roles,
    string? RoleTitle,
    Guid? UnitId,
    string? UnitName,
    string? OrganizationName,
    string? PhoneNumber,
    string? Email,
    string? Location);

public class DirectoryQuery
{
    /// <summary>Part of the name, user name, email or phone.</summary>
    public string? Search { get; set; }
    public string? Role { get; set; }
    public Guid? UnitId { get; set; }
    /// <summary>Leave the caller out (e.g. "escalate to" or "hand over to" can't target yourself).</summary>
    public bool ExcludeSelf { get; set; }
    /// <summary>Only honoured by the management list; every picker returns active accounts only.</summary>
    public UserStatus? Status { get; set; }
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 20;
}

/// <summary>
/// User pickers scoped to what each action accepts, so the front end never needs the admin user list:
/// every list returns exactly the people the matching command validates (assign, escalate, field visit,
/// shift members, call on behalf).
/// </summary>
public interface IUserDirectoryService
{
    /// <summary>Anyone who can be the requester of a ticket opened on behalf of a caller.</summary>
    Task<PagedResult<DirectoryUser>> RequestersAsync(DirectoryQuery query, CancellationToken ct);

    /// <summary>Staff who work tickets: assign, escalate to a person, hand over, board filters.</summary>
    Task<PagedResult<DirectoryUser>> AgentsAsync(DirectoryQuery query, CancellationToken ct);

    /// <summary>Field technicians: scheduling a field visit and the visits filter.</summary>
    Task<PagedResult<DirectoryUser>> FieldTechsAsync(DirectoryQuery query, CancellationToken ct);

    /// <summary>Support staff who can be put on a shift.</summary>
    Task<PagedResult<DirectoryUser>> ShiftStaffAsync(DirectoryQuery query, CancellationToken ct);

    /// <summary>Every account, any status (management filters such as the audit log).</summary>
    Task<PagedResult<DirectoryUser>> AllAsync(DirectoryQuery query, CancellationToken ct);
}

public class UserDirectoryService(IAppDbContext db, ICurrentUser me, IDataScope scope) : IUserDirectoryService
{
    /// <summary>
    /// Requesters the caller may open a ticket for: every beneficiary (they belong to no unit, so a unit scope would hide
    /// them all), plus the staff the caller's scope covers.
    /// </summary>
    public Task<PagedResult<DirectoryUser>> RequestersAsync(DirectoryQuery q, CancellationToken ct)
    {
        var inScope = scope.Users(db.Users.AsNoTracking()).Select(u => u.Id);
        return ListAsync(Active().Where(u => u.UserRoles.Any(r => r.Role.Name == SystemRoles.NormalUser) || inScope.Contains(u.Id)), q, ct);
    }

    public Task<PagedResult<DirectoryUser>> AgentsAsync(DirectoryQuery q, CancellationToken ct) =>
        ListAsync(Holding(db.SupportStaff()), q, ct);

    public Task<PagedResult<DirectoryUser>> FieldTechsAsync(DirectoryQuery q, CancellationToken ct) =>
        ListAsync(Holding(db.UsersHolding(Permissions.FieldVisits.Perform)), q, ct);

    public Task<PagedResult<DirectoryUser>> ShiftStaffAsync(DirectoryQuery q, CancellationToken ct) =>
        ListAsync(Holding(db.SupportStaff()), q, ct);

    public Task<PagedResult<DirectoryUser>> AllAsync(DirectoryQuery q, CancellationToken ct)
    {
        var query = scope.Users(db.Users.AsNoTracking());
        if (q.Status is not null) query = query.Where(u => u.Status == q.Status);
        return ListAsync(query, q, ct);
    }

    private IQueryable<AppUser> Holding(IQueryable<AppUser> holders)
    {
        var ids = holders.Select(u => u.Id);
        return Active().Where(u => ids.Contains(u.Id));
    }

    /// <summary>Active accounts, without the general manager's (hidden from everyone else).</summary>
    private IQueryable<AppUser> Active() => db.Users.AsNoTracking().Where(u => u.Status == UserStatus.Active
        && (u.Id == me.UserId || !u.UserRoles.Any(r => r.Role.Name == SystemRoles.GeneralManager)));

    private async Task<PagedResult<DirectoryUser>> ListAsync(IQueryable<AppUser> query, DirectoryQuery q, CancellationToken ct)
    {
        if (!string.IsNullOrWhiteSpace(q.Search))
        {
            var s = q.Search.Trim();
            query = query.Where(u => u.FullName.Contains(s) || u.UserName!.Contains(s)
                                     || u.Email!.Contains(s) || u.PhoneNumber!.Contains(s));
        }
        if (!string.IsNullOrWhiteSpace(q.Role)) query = query.Where(u => u.UserRoles.Any(r => r.Role.Name == q.Role));
        if (q.UnitId is not null) query = query.Where(u => u.UnitId == q.UnitId);
        if (q.ExcludeSelf && me.UserId is { } myId) query = query.Where(u => u.Id != myId);

        return await query
            .OrderBy(u => u.FullName)
            .Select(u => new DirectoryUser(
                u.Id, u.FullName, u.UserName!, u.Status,
                u.UserRoles.Select(r => r.Role.Name!).ToList(),
                u.UserRoles.OrderBy(r => r.RoleId).Select(r => r.Role.DisplayName).FirstOrDefault(),
                u.UnitId,
                u.Unit != null ? u.Unit.Name : null,
                u.Organization != null ? u.Organization.Name : null,
                u.PhoneNumber, u.Email, u.Location))
            .ToPagedAsync(q.Page, q.PageSize, ct);
    }
}
