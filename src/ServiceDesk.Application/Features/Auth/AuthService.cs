using System.Runtime.CompilerServices;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using ServiceDesk.Application.Common;
using ServiceDesk.Application.Features.Audit;
using ServiceDesk.Domain.Constants;
using ServiceDesk.Domain.Entities;
using ServiceDesk.Domain.Enums;

namespace ServiceDesk.Application.Features.Auth;

public interface IAuthService
{
    Task<AuthResponse> LoginAsync(LoginRequest request, CancellationToken ct);
    Task<AuthResponse> RefreshAsync(RefreshRequest request, CancellationToken ct);
    Task LogoutAsync(RefreshRequest request, CancellationToken ct);
    Task LogoutEverywhereAsync(CancellationToken ct);
    Task<UserProfile> RegisterExternalAsync(RegisterExternalRequest request, CancellationToken ct);
    Task<UserProfile> GetProfileAsync(Guid userId, CancellationToken ct);
    Task ChangePasswordAsync(ChangePasswordRequest request, CancellationToken ct);
}

public class AuthService(
    IAppDbContext db,
    UserManager<AppUser> userManager,
    ITokenService tokens,
    ICurrentUser currentUser,
    ISessionCache sessions,
    ISecurityEvents events,
    IAccessResolver access,
    IMemoryCache cache,
    TimeProvider clock) : IAuthService
{
    private const string InvalidCredentials = "اسم المستخدم أو كلمة المرور غير صحيحة.";
    private const string LockedOut = "تم قفل الحساب مؤقتاً بسبب محاولات دخول فاشلة متكررة. حاول لاحقاً.";

    /// <summary>Hash of a random password, verified for unknown accounts so they cost the same time as real ones.</summary>
    private static readonly Lazy<string> DummyHash =
        new(() => new PasswordHasher<AppUser>().HashPassword(new AppUser(), Guid.NewGuid().ToString("N")));

    public async Task<AuthResponse> LoginAsync(LoginRequest request, CancellationToken ct)
    {
        var login = request.Login.Trim();
        var normalizedName = userManager.NormalizeName(login);
        var normalizedEmail = userManager.NormalizeEmail(login);

        var user = await db.Users.FirstOrDefaultAsync(
            u => u.NormalizedUserName == normalizedName || u.NormalizedEmail == normalizedEmail, ct);

        // Unknown accounts answer exactly like real ones (same hashing work, same lockout), so logins can't be probed.
        if (user is null)
            throw await RejectUnknownAccountAsync(login, normalizedName ?? login, request.Password, ct);

        if (await userManager.IsLockedOutAsync(user))
        {
            events.Record(SecurityEventNames.Auth, user.Id.ToString(), SecurityEventNames.LoginBlocked, new { reason = "locked_out" }, user.Id);
            await db.SaveChangesAsync(ct);
            throw new UnauthorizedException(LockedOut, "account_locked");
        }

        if (!await userManager.CheckPasswordAsync(user, request.Password))
        {
            events.Record(SecurityEventNames.Auth, user.Id.ToString(), SecurityEventNames.LoginFailed, userId: user.Id);
            await userManager.AccessFailedAsync(user); // also saves the audit row
            throw new UnauthorizedException(InvalidCredentials, "invalid_credentials");
        }

        await userManager.ResetAccessFailedCountAsync(user);

        // Status is checked only after a correct password so it can't be used to probe accounts.
        if (user.Status != UserStatus.Active)
        {
            events.Record(SecurityEventNames.Auth, user.Id.ToString(), SecurityEventNames.LoginBlocked,
                new { reason = user.Status.ToString() }, user.Id);
            await db.SaveChangesAsync(ct);
            EnsureCanSignIn(user);
        }

        user.LastLoginAt = Now;
        events.Record(SecurityEventNames.Auth, user.Id.ToString(), SecurityEventNames.LoginSucceeded, userId: user.Id);
        return await IssueTokensAsync(user, Guid.NewGuid(), ct);
    }

    private async Task<UnauthorizedException> RejectUnknownAccountAsync(string login, string key, string password, CancellationToken ct)
    {
        userManager.PasswordHasher.VerifyHashedPassword(new AppUser(), DummyHash.Value, password);

        var lockout = userManager.Options.Lockout;
        var failures = cache.GetOrCreate("login-failures:" + key, entry =>
        {
            entry.AbsoluteExpirationRelativeToNow = lockout.DefaultLockoutTimeSpan;
            return new StrongBox<int>();
        })!;
        var locked = failures.Value >= lockout.MaxFailedAccessAttempts;
        if (!locked) Interlocked.Increment(ref failures.Value);

        events.Record(SecurityEventNames.Auth, null, locked ? SecurityEventNames.LoginBlocked : SecurityEventNames.LoginFailed,
            new { login = login.Length > 100 ? login[..100] : login, known = false });
        await db.SaveChangesAsync(ct);
        return locked
            ? new UnauthorizedException(LockedOut, "account_locked")
            : new UnauthorizedException(InvalidCredentials, "invalid_credentials");
    }

    public async Task<AuthResponse> RefreshAsync(RefreshRequest request, CancellationToken ct)
    {
        var hash = tokens.HashRefreshToken(request.RefreshToken);
        var token = await db.RefreshTokens.Include(t => t.User)
            .FirstOrDefaultAsync(t => t.TokenHash == hash, ct);

        if (token is null)
            throw new UnauthorizedException("جلسة غير صالحة. سجّل الدخول من جديد.", "invalid_refresh_token");

        if (token.RevokedAt is not null)
        {
            // A rotated token was presented again: it may have been stolen. Kill the whole family.
            if (token.ReplacedByTokenId is not null)
            {
                await RevokeFamilyAsync(token.FamilyId, "reuse_detected", ct);
                events.Record(SecurityEventNames.Auth, token.UserId.ToString(), SecurityEventNames.RefreshTokenReused,
                    new { family = token.FamilyId }, token.UserId);
                await db.SaveChangesAsync(ct);
            }
            throw new UnauthorizedException("انتهت الجلسة. سجّل الدخول من جديد.", "invalid_refresh_token");
        }

        if (token.ExpiresAt <= Now)
            throw new UnauthorizedException("انتهت الجلسة. سجّل الدخول من جديد.", "refresh_token_expired");

        var user = token.User;
        if (user.Status != UserStatus.Active || await userManager.IsLockedOutAsync(user))
        {
            await RevokeFamilyAsync(token.FamilyId, "user_inactive", ct);
            await db.SaveChangesAsync(ct);
            throw new UnauthorizedException("الحساب غير مفعّل.", "account_inactive");
        }

        // Rotate atomically: of two concurrent refreshes with the same token only one wins; the other is refused.
        var now = Now;
        var claimed = await db.RefreshTokens.Where(t => t.Id == token.Id && t.RevokedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.RevokedAt, now).SetProperty(t => t.RevokedReason, "rotated"), ct);
        if (claimed == 0)
            throw new UnauthorizedException("انتهت الجلسة. سجّل الدخول من جديد.", "invalid_refresh_token");

        return await IssueTokensAsync(user, token.FamilyId, ct, replaced: token);
    }

    public async Task LogoutAsync(RefreshRequest request, CancellationToken ct)
    {
        var hash = tokens.HashRefreshToken(request.RefreshToken);
        var token = await db.RefreshTokens.FirstOrDefaultAsync(t => t.TokenHash == hash, ct);
        if (token is null) return;

        await RevokeFamilyAsync(token.FamilyId, "logout", ct);
        events.Record(SecurityEventNames.Auth, token.UserId.ToString(), SecurityEventNames.Logout, userId: token.UserId);
        await db.SaveChangesAsync(ct);
    }

    public async Task LogoutEverywhereAsync(CancellationToken ct)
    {
        var userId = currentUser.RequireUserId();
        await RevokeAllForUserAsync(userId, "logout_all", ct);
        // Access tokens too, not only refresh tokens: a new security stamp invalidates them all.
        var user = await userManager.FindByIdAsync(userId.ToString()) ?? throw new NotFoundException("المستخدم", userId);
        events.Record(SecurityEventNames.Auth, userId.ToString(), SecurityEventNames.LogoutEverywhere, userId: userId);
        (await userManager.UpdateSecurityStampAsync(user)).ThrowIfFailed(); // saves the revocations and the audit row
        sessions.Forget(userId);
    }

    public async Task<UserProfile> RegisterExternalAsync(RegisterExternalRequest request, CancellationToken ct)
    {
        var orgExists = await db.Organizations.AnyAsync(o => o.Id == request.OrganizationId && o.IsActive, ct);
        if (!orgExists)
            throw RequestValidationException.For(nameof(request.OrganizationId), "الجهة غير موجودة.");

        var user = new AppUser
        {
            UserName = request.UserName.Trim(),
            Email = request.Email.Trim(),
            PhoneNumber = request.PhoneNumber.Trim(),
            FullName = request.FullName.Trim(),
            Status = UserStatus.Pending,
            OrganizationId = request.OrganizationId,
            CreatedAt = Now,
        };

        var result = await userManager.CreateAsync(user, request.Password);
        result.ThrowIfFailed();
        // External or internal is the user type; the role is the normal (portal-only) user, Pending until approved.
        (await userManager.AddToRoleAsync(user, SystemRoles.NormalUser)).ThrowIfFailed();

        // Whoever subscribes to registration alerts (center managers and the super admin by default) is told it is waiting.
        var approverIds = await db.IdsHoldingAsync(Permissions.Alerts.Registrations, ct, includeSuperAdmin: false);
        var organization = await db.Organizations.Where(o => o.Id == request.OrganizationId).Select(o => o.Name).FirstAsync(ct);
        var message = NotificationText.Fit(
            $"طلب تسجيل مستفيد خارجي بانتظار الاعتماد: {user.FullName} ({user.UserName}) — الجهة: {organization}"
            + $" — الهاتف: {user.PhoneNumber} — البريد: {user.Email}");
        foreach (var approverId in approverIds)
        {
            db.Notifications.Add(new Notification
            {
                UserId = approverId,
                Type = NotificationType.RegistrationPending,
                Message = message,
                CreatedAt = Now,
            });
        }
        await db.SaveChangesAsync(ct);

        return await GetProfileAsync(user.Id, ct);
    }

    public async Task<UserProfile> GetProfileAsync(Guid userId, CancellationToken ct)
    {
        var profile = await db.Users.AsNoTracking()
            .Where(u => u.Id == userId)
            .Select(UserProjections.Profile)
            .FirstOrDefaultAsync(ct)
            ?? throw new NotFoundException("المستخدم", userId);
        // Pending, rejected or suspended accounts get no access summary (they can't use the system).
        return await access.GetAsync(userId, ct) is { } a
            ? profile with
            {
                Access = new AccessSummary(a.RoleCode, a.RoleName, a.Rank, a.IsSuperAdmin, a.Scope, a.Effective,
                    PortalOnly: !a.HasAny(StaffAreaPermissions)),
            }
            : profile;
    }

    /// <summary>Holding any of these opens the staff area; without them the user only sees the requester portal.</summary>
    private static readonly string[] StaffAreaPermissions =
    [
        Permissions.Tickets.View, Permissions.FieldVisits.View, Permissions.Shifts.View, Permissions.Handovers.View,
        Permissions.Kb.Author, Permissions.Kb.Approve, Permissions.Reports.Dashboard, Permissions.Reports.View,
        Permissions.Ratings.View, Permissions.Users.View, Permissions.Registrations.View, Permissions.Roles.View,
        Permissions.AuditLogs.View, Permissions.Settings.Manage,
    ];

    public async Task ChangePasswordAsync(ChangePasswordRequest request, CancellationToken ct)
    {
        var userId = currentUser.RequireUserId();
        var user = await userManager.FindByIdAsync(userId.ToString())
                   ?? throw new NotFoundException("المستخدم", userId);

        var result = await userManager.ChangePasswordAsync(user, request.CurrentPassword, request.NewPassword);
        result.ThrowIfFailed();

        // Force every session to sign in again with the new password (the change also rotated the security stamp,
        // so existing access tokens stop working too).
        await RevokeAllForUserAsync(userId, "password_changed", ct);
        events.Record(SecurityEventNames.Auth, userId.ToString(), SecurityEventNames.PasswordChanged, userId: userId);
        await db.SaveChangesAsync(ct);
        sessions.Forget(userId);
    }

    private async Task<AuthResponse> IssueTokensAsync(
        AppUser user, Guid familyId, CancellationToken ct, RefreshToken? replaced = null)
    {
        var access = tokens.CreateAccessToken(user);
        var rawRefresh = tokens.GenerateRefreshToken();
        var refresh = new RefreshToken
        {
            UserId = user.Id,
            TokenHash = tokens.HashRefreshToken(rawRefresh),
            FamilyId = familyId,
            CreatedAt = Now,
            ExpiresAt = Now.Add(tokens.RefreshTokenLifetime),
            CreatedByIp = currentUser.IpAddress,
        };
        db.RefreshTokens.Add(refresh);
        await db.SaveChangesAsync(ct);

        if (replaced is not null)
        {
            replaced.ReplacedByTokenId = refresh.Id;
            await db.SaveChangesAsync(ct);
        }

        var profile = await GetProfileAsync(user.Id, ct);
        return new AuthResponse(access.Token, access.ExpiresAt, rawRefresh, refresh.ExpiresAt, profile);
    }

    private async Task RevokeFamilyAsync(Guid familyId, string reason, CancellationToken ct)
    {
        var active = await db.RefreshTokens
            .Where(t => t.FamilyId == familyId && t.RevokedAt == null).ToListAsync(ct);
        Revoke(active, reason);
    }

    private async Task RevokeAllForUserAsync(Guid userId, string reason, CancellationToken ct)
    {
        var active = await db.RefreshTokens
            .Where(t => t.UserId == userId && t.RevokedAt == null).ToListAsync(ct);
        Revoke(active, reason);
    }

    private void Revoke(IEnumerable<RefreshToken> tokensToRevoke, string reason)
    {
        foreach (var t in tokensToRevoke)
        {
            t.RevokedAt = Now;
            t.RevokedReason = reason;
        }
    }

    private static void EnsureCanSignIn(AppUser user)
    {
        switch (user.Status)
        {
            case UserStatus.Pending:
                throw new ForbiddenException("حسابك بانتظار اعتماد مدير المركز.", "account_pending");
            case UserStatus.Rejected:
                throw new ForbiddenException("تم رفض طلب التسجيل.", "account_rejected");
            case UserStatus.Suspended:
                throw new ForbiddenException("الحساب موقوف. تواصل مع مدير المركز.", "account_suspended");
        }
    }

    private DateTime Now => clock.GetUtcNow().UtcDateTime;
}
