using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using ServiceDesk.Domain.Constants;

namespace ServiceDesk.Application.Common;

/// <summary>
/// The general manager's account is invisible: nobody else ever sees it in a list, a picker, a report or a record.
/// Where something he did has to show (an update on a ticket, who took it, a notification), his name is replaced
/// with <see cref="Label"/>. Only he sees his own name.
/// </summary>
public interface IHiddenAccounts
{
    /// <summary>The general manager's id, or <see cref="Guid.Empty"/> when there is none.</summary>
    Task<Guid> IdAsync(CancellationToken ct);

    /// <summary>The id to hide from the current viewer: the general manager's, or <see cref="Guid.Empty"/> when the
    /// viewer is the general manager himself (nothing to hide). Use it in queries: <c>x.UserId == mask ? Label : name</c>.</summary>
    Task<Guid> MaskAsync(CancellationToken ct);

    /// <summary>The name to write into texts other people read (notifications, ticket updates).</summary>
    Task<string> PublicNameAsync(Guid userId, CancellationToken ct);
}

public class HiddenAccounts(IAppDbContext db, ICurrentUser me, IMemoryCache cache) : IHiddenAccounts
{
    /// <summary>Shown instead of the general manager's name.</summary>
    public const string Label = "الإدارة";

    private const string CacheKey = "hidden:gm";

    public async Task<Guid> IdAsync(CancellationToken ct)
    {
        if (cache.TryGetValue(CacheKey, out Guid id)) return id;
        id = await db.UserRoles.AsNoTracking().Where(ur => ur.Role.Name == SystemRoles.GeneralManager)
            .Select(ur => ur.UserId).FirstOrDefaultAsync(ct);
        // The account is created once by the system and its role never changes: cache it (briefly while absent).
        cache.Set(CacheKey, id, id == Guid.Empty ? TimeSpan.FromMinutes(1) : TimeSpan.FromHours(6));
        return id;
    }

    public async Task<Guid> MaskAsync(CancellationToken ct)
    {
        var gm = await IdAsync(ct);
        return gm != Guid.Empty && me.UserId == gm ? Guid.Empty : gm;
    }

    public async Task<string> PublicNameAsync(Guid userId, CancellationToken ct) =>
        userId == await IdAsync(ct)
            ? Label
            : await db.Users.AsNoTracking().Where(u => u.Id == userId).Select(u => u.FullName).FirstOrDefaultAsync(ct) ?? "مستخدم";
}
