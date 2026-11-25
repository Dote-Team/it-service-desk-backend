using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using ServiceDesk.Application.Common;
using ServiceDesk.Domain.Enums;
using ServiceDesk.Infrastructure.Persistence;

namespace ServiceDesk.Infrastructure.Identity;

/// <summary>
/// Runs on every authenticated request (and SignalR connection): the token's account must still be active and carry
/// the same security stamp. Suspension, a role or password change, and "sign out everywhere" rotate the stamp,
/// so older access tokens stop working at once instead of living out their 15 minutes.
/// </summary>
public class SessionValidator(AppDbContext db, IMemoryCache cache) : ISessionCache
{
    /// <summary>Bounds the extra database reads; <see cref="Forget"/> makes revocations immediate anyway.</summary>
    public static readonly TimeSpan CacheFor = TimeSpan.FromSeconds(30);

    private sealed record SessionState(string? SecurityStamp, UserStatus Status);

    public async Task<bool> IsCurrentAsync(ClaimsPrincipal principal, CancellationToken ct)
    {
        if (!Guid.TryParse(principal.FindFirstValue(JwtRegisteredClaimNames.Sub), out var userId)) return false;
        var stamp = principal.FindFirstValue(AppClaims.SecurityStamp);
        if (string.IsNullOrEmpty(stamp)) return false;

        var state = await cache.GetOrCreateAsync(Key(userId), async entry =>
        {
            entry.AbsoluteExpirationRelativeToNow = CacheFor;
            return await db.Users.AsNoTracking().Where(u => u.Id == userId)
                .Select(u => new SessionState(u.SecurityStamp, u.Status)).FirstOrDefaultAsync(ct);
        });
        return state is { Status: UserStatus.Active } && string.Equals(state.SecurityStamp, stamp, StringComparison.Ordinal);
    }

    public void Forget(Guid userId) => cache.Remove(Key(userId));

    private static string Key(Guid userId) => "session:" + userId.ToString("N");
}
