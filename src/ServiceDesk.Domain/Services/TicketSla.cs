using ServiceDesk.Domain.Entities;

namespace ServiceDesk.Domain.Services;

/// <summary>Remaining time / breach state of a ticket at a given moment.</summary>
/// <param name="ResponseRemaining">Null once the first response was given.</param>
/// <param name="ResolutionRemaining">Null once the ticket is resolved or closed.</param>
public record SlaSnapshot(
    DateTime FirstResponseDueAt,
    DateTime ResolutionDueAt,
    bool IsPaused,
    TimeSpan? ResponseRemaining,
    TimeSpan? ResolutionRemaining,
    bool ResponseBreached,
    bool ResolutionBreached);

/// <summary>
/// SLA clock rules (time counted 24/7). While a ticket sits in a status that pauses the SLA
/// (waiting for the requester), the clock is frozen and the due dates move forward on resume.
/// </summary>
public static class TicketSla
{
    public static void Start(Ticket ticket, Priority priority, DateTime now)
    {
        ticket.FirstResponseDueAt = now.AddMinutes(priority.FirstResponseMinutes);
        ticket.ResolutionDueAt = now.AddMinutes(priority.ResolutionMinutes);
    }

    /// <summary>Re-targets the due dates after a priority change, keeping time already spent paused.</summary>
    public static void ApplyPriority(Ticket ticket, Priority priority)
    {
        ticket.ResolutionDueAt = ticket.CreatedAt.AddMinutes(priority.ResolutionMinutes + ticket.SlaPausedMinutes);
        if (ticket.FirstRespondedAt is null)
            ticket.FirstResponseDueAt = ticket.CreatedAt.AddMinutes(priority.FirstResponseMinutes + ticket.SlaPausedMinutes);
    }

    public static void Pause(Ticket ticket, DateTime now) => ticket.SlaPausedAt ??= now;

    public static void Resume(Ticket ticket, DateTime now)
    {
        if (ticket.SlaPausedAt is not { } pausedAt) return;

        var paused = now - pausedAt;
        if (paused > TimeSpan.Zero)
        {
            ticket.ResolutionDueAt += paused;
            if (ticket.FirstRespondedAt is null) ticket.FirstResponseDueAt += paused;
            ticket.SlaPausedMinutes += (int)Math.Round(paused.TotalMinutes);
        }
        ticket.SlaPausedAt = null;
    }

    /// <summary>Records the first response and whether it was late.</summary>
    public static void MarkResponded(Ticket ticket, DateTime now)
    {
        if (ticket.FirstRespondedAt is not null) return;
        ticket.FirstRespondedAt = now;
        if (now > ticket.FirstResponseDueAt) ticket.ResponseBreached = true;
    }

    public static void MarkResolved(Ticket ticket, DateTime now)
    {
        ticket.ResolvedAt = now;
        if (EffectiveNow(ticket, now) > ticket.ResolutionDueAt) ticket.ResolutionBreached = true;
    }

    public static SlaSnapshot Snapshot(Ticket ticket, DateTime now)
    {
        var effectiveNow = EffectiveNow(ticket, now);
        var finished = ticket.ResolvedAt is not null || ticket.ClosedAt is not null;

        TimeSpan? responseRemaining = ticket.FirstRespondedAt is null && ticket.ClosedAt is null
            ? ticket.FirstResponseDueAt - effectiveNow
            : null;
        TimeSpan? resolutionRemaining = finished ? null : ticket.ResolutionDueAt - effectiveNow;

        return new SlaSnapshot(
            ticket.FirstResponseDueAt,
            ticket.ResolutionDueAt,
            ticket.SlaPausedAt is not null,
            responseRemaining,
            resolutionRemaining,
            ticket.ResponseBreached || responseRemaining < TimeSpan.Zero,
            ticket.ResolutionBreached || resolutionRemaining < TimeSpan.Zero);
    }

    /// <summary>While paused the clock is frozen at the pause moment.</summary>
    private static DateTime EffectiveNow(Ticket ticket, DateTime now) => ticket.SlaPausedAt ?? now;
}
