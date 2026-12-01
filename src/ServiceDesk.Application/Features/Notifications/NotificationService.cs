using FluentValidation;
using Microsoft.EntityFrameworkCore;
using ServiceDesk.Application.Common;
using ServiceDesk.Domain.Enums;

namespace ServiceDesk.Application.Features.Notifications;

/// <param name="ShownAt">When it popped up on the user's screen; null = not seen yet.</param>
public record NotificationDto(Guid Id, NotificationType Type, string Message, Guid? TicketId, string? TicketNumber, bool IsRead,
    DateTime CreatedAt, DateTime? ShownAt = null);

/// <summary>Pop-ups still to show (newest first, at most <c>take</c>) and how many are waiting in total.</summary>
public record NotificationPopups(IReadOnlyList<NotificationDto> Items, int Total);

public record MarkShownRequest(IReadOnlyList<Guid> Ids);

public class MarkShownRequestValidator : AbstractValidator<MarkShownRequest>
{
    public MarkShownRequestValidator() =>
        RuleFor(x => x.Ids).NotEmpty().WithMessage("أرسل معرّفات الإشعارات المعروضة.")
            .Must(ids => ids.Count <= 100).WithMessage("100 إشعار كحد أقصى في الطلب.");
}

public interface INotificationService
{
    Task<PagedResult<NotificationDto>> GetMineAsync(bool unreadOnly, int page, int pageSize, CancellationToken ct,
        IReadOnlyCollection<NotificationType>? types = null);
    Task<int> CountUnreadAsync(CancellationToken ct);
    Task MarkReadAsync(Guid id, CancellationToken ct);
    Task MarkAllReadAsync(CancellationToken ct);

    /// <summary>Notifications the user hasn't seen on screen yet (shown at sign-in / reconnect).</summary>
    Task<NotificationPopups> GetPopupsAsync(int take, CancellationToken ct);

    /// <summary>Same, for a given user (the real-time hub, which has no HTTP request user).</summary>
    Task<NotificationPopups> GetPopupsForAsync(Guid userId, int take, CancellationToken ct);

    /// <summary>The client displayed these pop-ups; returns how many were newly marked.</summary>
    Task<int> MarkShownAsync(MarkShownRequest request, CancellationToken ct);
}

public class NotificationService(IAppDbContext db, ICurrentUser me, IRealtimePublisher realtime, TimeProvider clock) : INotificationService
{
    public const int MaxPopups = 20;

    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    public Task<PagedResult<NotificationDto>> GetMineAsync(bool unreadOnly, int page, int pageSize, CancellationToken ct,
        IReadOnlyCollection<NotificationType>? types = null)
    {
        var userId = me.RequireUserId();
        var query = db.Notifications.AsNoTracking().Where(n => n.UserId == userId && (!unreadOnly || !n.IsRead));
        if (types is { Count: > 0 }) query = query.Where(n => types.Contains(n.Type));
        return query
            .OrderByDescending(n => n.CreatedAt).ThenByDescending(n => n.Id)
            .Select(n => new NotificationDto(n.Id, n.Type, n.Message, n.TicketId,
                n.Ticket != null ? n.Ticket.TicketNumber : null, n.IsRead, n.CreatedAt, n.ShownAt))
            .ToPagedAsync(page, pageSize, ct);
    }

    public Task<int> CountUnreadAsync(CancellationToken ct)
    {
        var userId = me.RequireUserId();
        return db.Notifications.CountAsync(n => n.UserId == userId && !n.IsRead, ct);
    }

    public async Task MarkReadAsync(Guid id, CancellationToken ct)
    {
        var userId = me.RequireUserId();
        var n = await db.Notifications.FirstOrDefaultAsync(x => x.Id == id && x.UserId == userId, ct)
            ?? throw new NotFoundException("الإشعار", id);
        n.IsRead = true;
        n.ShownAt ??= Now; // opened from the list: no need to pop it up later
        await db.SaveChangesAsync(ct);
    }

    public async Task MarkAllReadAsync(CancellationToken ct)
    {
        var userId = me.RequireUserId();
        var now = Now;
        await db.Notifications.Where(n => n.UserId == userId && !n.IsRead)
            .ExecuteUpdateAsync(s => s.SetProperty(n => n.IsRead, true)
                .SetProperty(n => n.ShownAt, n => n.ShownAt ?? now), ct);
    }

    public Task<NotificationPopups> GetPopupsAsync(int take, CancellationToken ct) =>
        GetPopupsForAsync(me.RequireUserId(), take, ct);

    public async Task<NotificationPopups> GetPopupsForAsync(Guid userId, int take, CancellationToken ct)
    {
        var pending = db.Notifications.AsNoTracking().Where(n => n.UserId == userId && !n.IsRead && n.ShownAt == null);
        var items = await pending
            .OrderByDescending(n => n.CreatedAt).ThenByDescending(n => n.Id)
            .Take(Math.Clamp(take, 1, MaxPopups))
            .Select(n => new NotificationDto(n.Id, n.Type, n.Message, n.TicketId,
                n.Ticket != null ? n.Ticket.TicketNumber : null, n.IsRead, n.CreatedAt, n.ShownAt))
            .ToListAsync(ct);
        var total = items.Count < Math.Clamp(take, 1, MaxPopups) ? items.Count : await pending.CountAsync(ct);
        return new NotificationPopups(items, total);
    }

    public async Task<int> MarkShownAsync(MarkShownRequest r, CancellationToken ct)
    {
        var userId = me.RequireUserId();
        var ids = r.Ids.Distinct().ToList();
        var now = Now;
        var marked = await db.Notifications.Where(n => n.UserId == userId && ids.Contains(n.Id) && n.ShownAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(n => n.ShownAt, now), ct);
        // The user's other open tabs / devices close the same pop-ups.
        if (marked > 0) await realtime.NotificationsShownAsync(userId, ids, ct);
        return marked;
    }
}
