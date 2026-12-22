using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using ServiceDesk.Application.Common;
using ServiceDesk.Application.Features.Access;
using ServiceDesk.Application.Features.Audit;
using ServiceDesk.Application.Features.Auth;
using ServiceDesk.Domain.Constants;
using ServiceDesk.Domain.Entities;
using ServiceDesk.Domain.Enums;

namespace ServiceDesk.Application.Features.Users;

public interface IUserAdminService
{
    Task<IReadOnlyList<RegistrationItem>> GetRegistrationsAsync(UserStatus? status, CancellationToken ct);
    Task ApproveRegistrationAsync(Guid userId, ApproveRegistrationRequest? request, CancellationToken ct);
    Task RejectRegistrationAsync(Guid userId, RejectRegistrationRequest request, CancellationToken ct);

    Task<PagedResult<UserListItem>> GetUsersAsync(UserQuery query, CancellationToken ct);
    Task<PagedResult<UserListItem>> GetRequestersAsync(UserQuery query, CancellationToken ct);

    /// <summary>The support team (whoever can work tickets): who can be put on a shift.</summary>
    Task<PagedResult<UserListItem>> GetSupportStaffAsync(UserQuery query, CancellationToken ct);
    Task<UserProfile> GetUserAsync(Guid userId, CancellationToken ct);
    Task<UserProfile> CreateUserAsync(CreateUserRequest request, CancellationToken ct);
    Task<UserProfile> UpdateUserAsync(Guid userId, UpdateUserRequest request, CancellationToken ct);
    Task ResetPasswordAsync(Guid userId, ResetPasswordRequest request, CancellationToken ct);
    Task UnlockAsync(Guid userId, CancellationToken ct);

    /// <summary>Turns an account on (Active) or off (Suspended); turning off ends its sessions at once.</summary>
    Task<UserProfile> SetActiveAsync(Guid userId, bool active, CancellationToken ct);
}

/// <summary>
/// Account administration within the caller's permissions: users of a lower rank, inside the caller's data scope.
/// See <see cref="AccessPolicy"/> for the rules that stop privilege escalation.
/// </summary>
public class UserAdminService(
    IAppDbContext db,
    UserManager<AppUser> userManager,
    ICurrentUser currentUser,
    ISessionCache sessions,
    IAccessResolver access,
    IDataScope scope,
    ISecurityEvents events,
    INotifier notifier,
    IHiddenAccounts hidden,
    TimeProvider clock) : IUserAdminService
{
    public async Task<IReadOnlyList<RegistrationItem>> GetRegistrationsAsync(UserStatus? status, CancellationToken ct)
    {
        // Self-registered beneficiaries: they belong to an organization, or typed one that awaits approval.
        var query = db.Users.AsNoTracking().Where(u => u.OrganizationId != null || u.RequestedOrganization != null);
        if (status is not null) query = query.Where(u => u.Status == status);
        var mask = await hidden.MaskAsync(ct);

        return await query
            .OrderBy(u => u.Status == UserStatus.Pending ? 0 : 1)
            .ThenByDescending(u => u.ApprovedAt ?? u.CreatedAt)
            .Select(u => new RegistrationItem(
                u.Id, u.FullName, u.UserName!, u.Email, u.PhoneNumber,
                u.Organization != null ? u.Organization.Name : null,
                u.Status, u.CreatedAt, u.ApprovedAt,
                u.ApprovedBy != null ? (u.ApprovedById == mask ? HiddenAccounts.Label : u.ApprovedBy.FullName) : null,
                u.RejectionReason, u.OrganizationId, u.RequestedOrganization))
            .ToListAsync(ct);
    }

    public async Task ApproveRegistrationAsync(Guid userId, ApproveRegistrationRequest? request, CancellationToken ct)
    {
        var user = await GetPendingExternalAsync(userId, ct);
        if (request?.OrganizationId is { } organizationId)
        {
            if (!await db.Organizations.AnyAsync(o => o.Id == organizationId && o.IsActive, ct))
                throw RequestValidationException.For("organizationId", "الجهة غير موجودة أو موقوفة.");
            user.OrganizationId = organizationId;
        }
        if (user.OrganizationId is null)
            throw RequestValidationException.For("organizationId", "حدّد جهة المستفيد قبل الاعتماد.");
        user.RequestedOrganization = null;
        user.Status = UserStatus.Active;
        user.ApprovedById = currentUser.RequireUserId();
        user.ApprovedAt = Now;
        user.RejectionReason = null;
        notifier.Notify(user.Id, NotificationType.AccountUpdated,
            "مرحباً بك! اعتُمد حسابك ويمكنك الآن تقديم البلاغات ومتابعتها حتى حلها، وسيصلك إشعار عند كل تحديث.");
        await db.SaveChangesAsync(ct);
        Forget(user.Id);
    }

    public async Task RejectRegistrationAsync(Guid userId, RejectRegistrationRequest request, CancellationToken ct)
    {
        var user = await GetPendingExternalAsync(userId, ct);
        user.Status = UserStatus.Rejected;
        user.ApprovedById = currentUser.RequireUserId();
        user.ApprovedAt = Now;
        user.RejectionReason = string.IsNullOrWhiteSpace(request.Reason) ? null : request.Reason.Trim();
        await db.SaveChangesAsync(ct);
        Forget(user.Id);
    }

    /// <remarks>The general manager's account is in no list, not even his own view of it.</remarks>
    public Task<PagedResult<UserListItem>> GetUsersAsync(UserQuery q, CancellationToken ct) =>
        ListUsersAsync(scope.Users(db.Users.AsNoTracking())
            .Where(u => !u.UserRoles.Any(r => r.Role.Name == SystemRoles.GeneralManager)), q, ct);

    /// <summary>Requesters = normal users (internal or external).</summary>
    public Task<PagedResult<UserListItem>> GetRequestersAsync(UserQuery q, CancellationToken ct) =>
        ListUsersAsync(
            // Beneficiaries have no unit: a unit scope must not hide them from the staff who open tickets for them.
            db.Users.AsNoTracking().Where(u => u.Status == UserStatus.Active && u.UserRoles.Any(r => r.Role.Name == SystemRoles.NormalUser)),
            q, ct);

    public Task<PagedResult<UserListItem>> GetSupportStaffAsync(UserQuery q, CancellationToken ct)
    {
        var staff = db.SupportStaff().Select(u => u.Id);
        return ListUsersAsync(db.Users.AsNoTracking().Where(u => staff.Contains(u.Id)), q, ct);
    }

    private async Task<PagedResult<UserListItem>> ListUsersAsync(IQueryable<AppUser> query, UserQuery q, CancellationToken ct)
    {
        var now = clock.GetUtcNow();

        if (!string.IsNullOrWhiteSpace(q.Search))
        {
            var s = q.Search.Trim();
            query = query.Where(u => u.FullName.Contains(s) || u.UserName!.Contains(s) || u.Email!.Contains(s));
        }
        if (!string.IsNullOrWhiteSpace(q.Role)) query = query.Where(u => u.UserRoles.Any(r => r.Role.Name == q.Role));
        if (q.Status is not null) query = query.Where(u => u.Status == q.Status);
        if (q.UnitId is not null) query = query.Where(u => u.UnitId == q.UnitId);

        return await query
            .OrderBy(u => u.FullName)
            .Select(u => new UserListItem(
                u.Id, u.UserName!, u.FullName, u.Email, u.Status,
                u.UserRoles.Select(r => r.Role.Name!).ToList(),
                u.Unit != null ? u.Unit.Name : null,
                u.Organization != null ? u.Organization.Name : null,
                u.LastLoginAt,
                u.LockoutEnd != null && u.LockoutEnd > now,
                u.UserRoles.Select(r => r.Role.DisplayName).FirstOrDefault(),
                u.UnitId,
                u.IsProtected))
            .ToPagedAsync(q.Page, q.PageSize, ct);
    }

    public async Task<UserProfile> GetUserAsync(Guid userId, CancellationToken ct) =>
        await scope.Users(db.Users.AsNoTracking()).Where(u => u.Id == userId).Select(UserProjections.Profile).FirstOrDefaultAsync(ct)
        ?? throw new NotFoundException("المستخدم", userId);

    public async Task<UserProfile> CreateUserAsync(CreateUserRequest request, CancellationToken ct)
    {
        var actor = AccessPolicy.Actor(currentUser);
        var role = await FindRoleAsync(request.Role, ct);
        AccessPolicy.EnsureCanAssignRole(actor, role);
        AccessPolicy.EnsureSingleHolder(role, await db.UserRoles.AnyAsync(ur => ur.RoleId == role.Id, ct));
        // A beneficiary has no unit (they belong to an organization); staff get the actor's unit rules.
        var unitId = role.Name == SystemRoles.NormalUser ? request.UnitId : UnitFor(actor, request.UnitId);
        EnsurePlacement(role, unitId, request.OrganizationId);
        await ValidateReferencesAsync(unitId, request.OrganizationId, ct);

        var user = new AppUser
        {
            UserName = request.UserName.Trim(),
            Email = request.Email.Trim(),
            FullName = request.FullName.Trim(),
            PhoneNumber = request.PhoneNumber?.Trim(),
            // Created by staff, so already vetted: the account starts active.
            Status = UserStatus.Active,
            UnitId = unitId,
            OrganizationId = request.OrganizationId,
            Location = request.Location?.Trim(),
            ApprovedById = actor.UserId,
            ApprovedAt = Now,
            CreatedAt = Now,
        };

        // The account and its role are created together: never an account left without a role.
        await db.InTransactionAsync(async () =>
        {
            (await userManager.CreateAsync(user, request.Password)).ThrowIfFailed();
            (await userManager.AddToRoleAsync(user, role.Name!)).ThrowIfFailed();
            notifier.Notify(user.Id, NotificationType.AccountUpdated, role.Name == SystemRoles.NormalUser
                ? "مرحباً بك في مكتب خدمة تقنية المعلومات. من هنا تقدّم بلاغك وتتابعه حتى الحل، وتصلك الإشعارات عند كل تحديث."
                : $"مرحباً بك في مكتب خدمة تقنية المعلومات. أُنشئ حسابك بدور «{role.DisplayName}».");
            await db.SaveChangesAsync(ct);
            return true;
        }, ct);
        return await GetProfileUnscopedAsync(user.Id, ct);
    }

    public async Task<UserProfile> UpdateUserAsync(Guid userId, UpdateUserRequest request, CancellationToken ct)
    {
        var actor = AccessPolicy.Actor(currentUser);
        var user = await userManager.FindByIdAsync(userId.ToString()) ?? throw new NotFoundException("المستخدم", userId);
        var currentRole = await CurrentRoleAsync(user.Id, ct);
        var newRole = await FindRoleAsync(request.Role, ct);
        var roleChanged = currentRole?.Id != newRole.Id;
        var statusChanged = user.Status != request.Status;
        var unitChanged = user.UnitId != request.UnitId;

        if (user.Id == actor.UserId || (user.IsProtected && !actor.IsGeneralManager))
        {
            // Own account (or the protected super admin): contact details only — never role, status or unit.
            if (user.Id != actor.UserId)
                throw new ForbiddenException("حساب مدير النظام الأساسي محمي.", "protected_account");
            if (roleChanged || statusChanged || unitChanged)
                throw new ForbiddenException("لا يمكنك تعديل دورك أو حالتك أو وحدتك بنفسك.", "self_change");
        }
        else
        {
            AccessPolicy.EnsureCanManageUser(actor, user, currentRole?.Rank ?? 0, scope.CanSeeUser(user));
            if (roleChanged && user.IsProtected)
                throw new ForbiddenException("دور حساب مدير النظام الأساسي ثابت.", "protected_account");
            if (roleChanged)
            {
                if (currentRole is not null && SystemRoles.Single.Contains(currentRole.Name!))
                    throw new ForbiddenException($"دور «{currentRole.DisplayName}» ثابت لهذا الحساب ولا يُغيَّر.", "role_not_assignable");
                AccessPolicy.EnsureCanAssignRole(actor, newRole);
                AccessPolicy.EnsureSingleHolder(newRole, await db.UserRoles.AnyAsync(ur => ur.RoleId == newRole.Id && ur.UserId != user.Id, ct));
            }
            if (statusChanged && !actor.Has(Permissions.Users.Disable))
                throw new ForbiddenException("تغيير حالة الحساب يحتاج صلاحية إيقاف وتفعيل الحسابات.", "permission_required");
            // Registration requests are approved or rejected on their own screen (recording who approved them);
            // the edit form only switches an account between active and suspended.
            if (statusChanged && (user.Status is UserStatus.Pending or UserStatus.Rejected
                                  || request.Status is not (UserStatus.Active or UserStatus.Suspended)))
                throw new ConflictException("هذا حساب طلب تسجيل؛ يُعتمد أو يُرفض من شاشة اعتماد المستفيدين.", "registration_account");
            if (unitChanged) UnitFor(actor, request.UnitId);
        }
        EnsurePlacement(newRole, request.UnitId, request.OrganizationId);
        await ValidateReferencesAsync(request.UnitId, request.OrganizationId, ct);

        try
        {
            await db.InTransactionAsync(() => ApplyUpdateAsync(user, request, currentRole, newRole, roleChanged, statusChanged, actor, ct), ct);
        }
        finally
        {
            Forget(user.Id); // whatever happened, the next request reloads this user's access
        }
        return await GetProfileUnscopedAsync(userId, ct);
    }

    private async Task<bool> ApplyUpdateAsync(AppUser user, UpdateUserRequest request, AppRole? currentRole, AppRole newRole,
        bool roleChanged, bool statusChanged, AccessProfile actor, CancellationToken ct)
    {
        user.FullName = request.FullName.Trim();
        user.PhoneNumber = request.PhoneNumber?.Trim();
        user.UnitId = request.UnitId;
        user.OrganizationId = request.OrganizationId;
        user.Location = request.Location?.Trim();
        user.Status = request.Status;

        if (!string.Equals(user.Email, request.Email.Trim(), StringComparison.OrdinalIgnoreCase))
            (await userManager.SetEmailAsync(user, request.Email.Trim())).ThrowIfFailed();

        (await userManager.UpdateAsync(user)).ThrowIfFailed();

        // One role per user: replace whatever was there.
        if (roleChanged)
        {
            var currentRoles = await userManager.GetRolesAsync(user);
            (await userManager.RemoveFromRolesAsync(user, currentRoles)).ThrowIfFailed();
            (await userManager.AddToRoleAsync(user, newRole.Name!)).ThrowIfFailed();
            if (SystemRoles.IsFixed(newRole.Name))
            {
                // Fixed roles carry no personal grants, denials or scope.
                db.UserPermissions.RemoveRange(await db.UserPermissions.Where(up => up.UserId == user.Id).ToListAsync(ct));
                user.DataScopeOverride = null;
            }
            events.Record("Access", user.Id.ToString(), "RoleChanged",
                new { from = currentRole?.Name, to = newRole.Name }, actor.UserId);
            notifier.Notify(user.Id, NotificationType.AccountUpdated,
                $"تغيّر دورك في النظام إلى «{newRole.DisplayName}». قد تتغير الصفحات والإجراءات المتاحة لك.");
            await db.SaveChangesAsync(ct);
        }

        // A new security stamp invalidates the user's current access tokens at once (clients refresh silently and
        // the next token is checked against the new role/status); the permission cache is dropped either way.
        if (statusChanged || roleChanged)
            (await userManager.UpdateSecurityStampAsync(user)).ThrowIfFailed();
        if (statusChanged && request.Status != UserStatus.Active)
        {
            await RevokeSessionsAsync(user, "user_suspended", ct);
            await ReleaseOpenTicketsAsync(user, actor.UserId, ct);
            await db.SaveChangesAsync(ct);
        }
        return true;
    }

    public async Task ResetPasswordAsync(Guid userId, ResetPasswordRequest request, CancellationToken ct)
    {
        var user = await LoadManageableAsync(userId, ct);
        var resetToken = await userManager.GeneratePasswordResetTokenAsync(user);
        (await userManager.ResetPasswordAsync(user, resetToken, request.NewPassword)).ThrowIfFailed();
        await userManager.SetLockoutEndDateAsync(user, null);
        await userManager.ResetAccessFailedCountAsync(user);
        await RevokeSessionsAsync(user, "password_reset", ct);
        notifier.Notify(user.Id, NotificationType.AccountUpdated,
            "أُعيد تعيين كلمة مرور حسابك من الإدارة. إن لم تطلب ذلك فتواصل مع مدير النظام فوراً.");
        await db.SaveChangesAsync(ct);
        Forget(user.Id); // the reset rotated the security stamp
    }

    public async Task UnlockAsync(Guid userId, CancellationToken ct)
    {
        var user = await LoadManageableAsync(userId, ct);
        await userManager.SetLockoutEndDateAsync(user, null);
        await userManager.ResetAccessFailedCountAsync(user);
    }

    public async Task<UserProfile> SetActiveAsync(Guid userId, bool active, CancellationToken ct)
    {
        var actor = AccessPolicy.Actor(currentUser);
        var user = await LoadManageableAsync(userId, ct); // not yourself, not the protected admin, lower rank, in scope
        if (user.Status is UserStatus.Pending or UserStatus.Rejected)
            throw new ConflictException("هذا حساب طلب تسجيل؛ يُعتمد أو يُرفض من شاشة اعتماد المستفيدين.", "registration_account");

        var target = active ? UserStatus.Active : UserStatus.Suspended;
        if (user.Status != target)
        {
            try
            {
                await db.InTransactionAsync(async () =>
                {
                    user.Status = target;
                    (await userManager.UpdateAsync(user)).ThrowIfFailed();
                    (await userManager.UpdateSecurityStampAsync(user)).ThrowIfFailed();
                    if (!active)
                    {
                        await RevokeSessionsAsync(user, "user_suspended", ct);
                        await ReleaseOpenTicketsAsync(user, actor.UserId, ct);
                    }
                    events.Record("Access", user.Id.ToString(), active ? "UserEnabled" : "UserDisabled", new { user = user.UserName }, actor.UserId);
                    if (active)
                        notifier.Notify(user.Id, NotificationType.AccountUpdated, "أُعيد تفعيل حسابك. مرحباً بعودتك.");
                    await db.SaveChangesAsync(ct);
                    return true;
                }, ct);
            }
            finally
            {
                Forget(user.Id);
            }
        }
        return await GetProfileUnscopedAsync(userId, ct);
    }

    // ---------------- Helpers ----------------

    /// <summary>
    /// A suspended account can't work: its open tickets go back to their unit's queue (or to the owner, when the
    /// suspended user only executed them) so nothing stays stuck in its name; the unit managers are told.
    /// </summary>
    private async Task ReleaseOpenTicketsAsync(AppUser user, Guid actorId, CancellationToken ct)
    {
        var tickets = await db.Tickets.Include(t => t.Status)
            .Where(t => !t.Status.IsClosed && (t.OwnerId == user.Id || t.AssigneeId == user.Id)).ToListAsync(ct);
        if (tickets.Count == 0) return;
        var transferred = await db.TicketStatuses.FirstAsync(s => s.Code == TicketStatusCodes.Transferred, ct);
        foreach (var t in tickets)
        {
            if (t.OwnerId == user.Id) t.OwnerId = null;
            if (t.AssigneeId == user.Id) t.AssigneeId = t.OwnerId; // back to the owner, or to nobody (the unit's queue)
            var requeued = t.AssigneeId is null;
            if (requeued && t.Status.Code is TicketStatusCodes.InProgress or TicketStatusCodes.FieldVisit)
            {
                db.TicketUpdates.Add(new TicketUpdate
                {
                    TicketId = t.Id, UpdateType = TicketUpdateType.StatusChange, AuthorId = actorId, VisibleToRequester = false,
                    OldStatusId = t.StatusId, NewStatusId = transferred.Id, CreatedAt = Now,
                    Body = $"أُوقف حساب {user.FullName}؛ أُعيدت التذكرة إلى قائمة الوحدة لاستلامها.",
                });
                t.Status = transferred;
                t.StatusId = transferred.Id;
            }
            else
            {
                db.TicketUpdates.Add(new TicketUpdate
                {
                    TicketId = t.Id, UpdateType = TicketUpdateType.System, AuthorId = actorId, VisibleToRequester = false, CreatedAt = Now,
                    Body = requeued ? $"أُوقف حساب {user.FullName}؛ التذكرة بلا مستلم الآن." : $"أُوقف حساب {user.FullName}؛ عاد التنفيذ إلى مالك التذكرة.",
                });
            }
            var managers = await db.Users.Where(u => u.Status == UserStatus.Active && u.UnitId == t.AssignedUnitId
                    && u.UserRoles.Any(r => r.Role.Name == SystemRoles.UnitManager)).Select(u => u.Id).ToListAsync(ct);
            if (t.AssigneeId is { } back) managers.Add(back);
            notifier.Notify(managers.Distinct(), NotificationType.TicketAssigned,
                $"أُوقف حساب {user.FullName}؛ التذكرة #{t.TicketNumber} «{t.Title}» " + (requeued ? "بانتظار من يستلمها." : "عادت إلى مالكها."), t.Id);
        }
    }

    private async Task<AppUser> LoadManageableAsync(Guid userId, CancellationToken ct)
    {
        var actor = AccessPolicy.Actor(currentUser);
        var user = await userManager.FindByIdAsync(userId.ToString()) ?? throw new NotFoundException("المستخدم", userId);
        var role = await CurrentRoleAsync(user.Id, ct);
        AccessPolicy.EnsureCanManageUser(actor, user, role?.Rank ?? 0, scope.CanSeeUser(user));
        return user;
    }

    private Task<AppRole?> CurrentRoleAsync(Guid userId, CancellationToken ct) =>
        db.UserRoles.Where(ur => ur.UserId == userId).Select(ur => ur.Role)
            .OrderByDescending(r => r.Rank).FirstOrDefaultAsync(ct);

    private async Task<AppRole> FindRoleAsync(string code, CancellationToken ct)
    {
        var normalized = code.Trim().ToUpperInvariant();
        // The general manager's role is invisible to everyone but him (it is never given from this screen).
        var gmRole = currentUser.Access?.IsGeneralManager == true;
        return await db.Roles.FirstOrDefaultAsync(r => r.NormalizedName == normalized
                                                       && (gmRole || r.Name != SystemRoles.GeneralManager), ct)
               ?? throw RequestValidationException.For("role", "الدور غير معروف.");
    }

    /// <summary>
    /// A beneficiary belongs to an organization (جهة) and to no unit; everyone else belongs to the center's units and to
    /// no organization. The unit roles must name their unit.
    /// </summary>
    private static void EnsurePlacement(AppRole role, Guid? unitId, Guid? organizationId)
    {
        if (role.Name == SystemRoles.NormalUser)
        {
            if (organizationId is null)
                throw RequestValidationException.For("organizationId", "اختر الجهة التي يتبع لها المستفيد.");
            if (unitId is not null)
                throw RequestValidationException.For("unitId", "المستفيد يتبع جهة وليس وحدة.");
            return;
        }
        if (organizationId is not null)
            throw RequestValidationException.For("organizationId", "الجهة للمستفيد فقط؛ الموظف يتبع وحدة.");
        if (unitId is null && SystemRoles.UnitBound.Contains(role.Name!))
            throw RequestValidationException.For("unitId", "اختر الوحدة التي يعمل فيها.");
    }

    /// <summary>A manager limited to a unit creates and moves users within that unit only.</summary>
    private static Guid? UnitFor(AccessProfile actor, Guid? requested)
    {
        if (actor.IsSuperAdmin || actor.Scope is DataScope.All or DataScope.Center) return requested;
        if (actor.Scope == DataScope.Unit && actor.UnitId is { } own)
        {
            if (requested is not null && requested != own)
                throw new ForbiddenException("لا يمكنك إدارة مستخدمين خارج وحدتك.", "outside_unit");
            return own;
        }
        throw new ForbiddenException("نطاق بياناتك لا يسمح بإدارة المستخدمين.", "scope_too_narrow");
    }

    private async Task<UserProfile> GetProfileUnscopedAsync(Guid userId, CancellationToken ct) =>
        await db.Users.AsNoTracking().Where(u => u.Id == userId).Select(UserProjections.Profile).FirstAsync(ct);

    private async Task<AppUser> GetPendingExternalAsync(Guid userId, CancellationToken ct)
    {
        var user = await db.Users.FirstOrDefaultAsync(
                       u => u.Id == userId && (u.OrganizationId != null || u.RequestedOrganization != null), ct)
                   ?? throw new NotFoundException("طلب التسجيل", userId);
        if (user.Status != UserStatus.Pending)
            throw new ConflictException("تمت معالجة هذا الطلب مسبقاً.", "already_processed");
        return user;
    }

    private async Task ValidateReferencesAsync(Guid? unitId, Guid? organizationId, CancellationToken ct)
    {
        if (unitId is not null && !await db.Units.AnyAsync(d => d.Id == unitId, ct))
            throw RequestValidationException.For("unitId", "الوحدة غير موجودة.");
        if (organizationId is not null && !await db.Organizations.AnyAsync(o => o.Id == organizationId, ct))
            throw RequestValidationException.For("organizationId", "الجهة غير موجودة.");
    }

    private async Task RevokeSessionsAsync(AppUser user, string reason, CancellationToken ct)
    {
        var active = await db.RefreshTokens.Where(t => t.UserId == user.Id && t.RevokedAt == null).ToListAsync(ct);
        foreach (var t in active)
        {
            t.RevokedAt = Now;
            t.RevokedReason = reason;
        }
        await db.SaveChangesAsync(ct);
    }

    private void Forget(Guid userId)
    {
        sessions.Forget(userId);
        access.Forget(userId);
    }

    private DateTime Now => clock.GetUtcNow().UtcDateTime;
}
