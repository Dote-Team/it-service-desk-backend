using Microsoft.EntityFrameworkCore;
using ServiceDesk.Domain.Entities;
using ServiceDesk.Domain.Enums;

namespace ServiceDesk.Application.Common;

public interface ITicketNumberGenerator
{
    /// <summary>Next unique ticket number from the database sequence (e.g. "10482").</summary>
    Task<string> NextAsync(CancellationToken ct);
}

public interface IFileStorage
{
    /// <summary>Stores the content under a new server-generated key and returns that key.</summary>
    Task<string> SaveAsync(Stream content, string extension, CancellationToken ct);
    Stream OpenRead(string key);
    void Delete(string key);
}

public interface ISettingsProvider
{
    Task<int> GetIntAsync(string key, int fallback, CancellationToken ct);
    Task<string> GetStringAsync(string key, string fallback, CancellationToken ct);
}

public class SettingsProvider(IAppDbContext db) : ISettingsProvider
{
    public async Task<int> GetIntAsync(string key, int fallback, CancellationToken ct) =>
        int.TryParse(await GetRawAsync(key, ct), out var n) ? n : fallback;

    public async Task<string> GetStringAsync(string key, string fallback, CancellationToken ct) =>
        await GetRawAsync(key, ct) is { Length: > 0 } value ? value : fallback;

    private Task<string?> GetRawAsync(string key, CancellationToken ct) =>
        db.SystemSettings.AsNoTracking().Where(s => s.Key == key).Select(s => s.Value).FirstOrDefaultAsync(ct);
}

/// <summary>Builds notification messages within the size of notifications.message.</summary>
public static class NotificationText
{
    public const int MaxLength = 500;

    /// <summary>A quoted, single-line excerpt of free text (comment, reason...), or "" when there is none.</summary>
    public static string Quote(string? text, int max = 150)
    {
        if (string.IsNullOrWhiteSpace(text)) return "";
        var line = string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return $"«{(line.Length > max ? line[..(max - 1)] + "…" : line)}»";
    }

    public static string Fit(string message)
    {
        message = message.TrimEnd();
        return message.Length > MaxLength ? message[..(MaxLength - 1)] + "…" : message;
    }
}

/// <summary>Queues in-app notifications on the current unit of work (saved with the caller's SaveChanges).</summary>
public interface INotifier
{
    void Notify(Guid userId, NotificationType type, string message, Guid? ticketId = null);
    void Notify(IEnumerable<Guid> userIds, NotificationType type, string message, Guid? ticketId = null);

    /// <summary>A receipt for the user's own action (e.g. "your ticket was registered as #…"): sent even to the actor.</summary>
    void Receipt(Guid userId, NotificationType type, string message, Guid? ticketId = null);
}

public class Notifier(IAppDbContext db, ICurrentUser currentUser) : INotifier
{
    public void Notify(Guid userId, NotificationType type, string message, Guid? ticketId = null)
    {
        // Nobody needs to be told about their own action.
        if (userId == currentUser.UserId) return;
        db.Notifications.Add(new Notification { UserId = userId, Type = type, Message = NotificationText.Fit(message), TicketId = ticketId });
    }

    public void Notify(IEnumerable<Guid> userIds, NotificationType type, string message, Guid? ticketId = null)
    {
        foreach (var id in userIds.Distinct()) Notify(id, type, message, ticketId);
    }

    public void Receipt(Guid userId, NotificationType type, string message, Guid? ticketId = null) =>
        db.Notifications.Add(new Notification { UserId = userId, Type = type, Message = NotificationText.Fit(message), TicketId = ticketId });
}
