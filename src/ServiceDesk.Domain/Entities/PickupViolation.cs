using ServiceDesk.Domain.Common;

namespace ServiceDesk.Domain.Entities;

public enum PickupViolationStatus
{
    /// <summary>The person was free when the ticket arrived; the clock is running.</summary>
    Watching,
    /// <summary>The ticket was still waiting when the time ran out: a violation in the person's name.</summary>
    Raised,
    /// <summary>The ticket was taken, routed or closed in time: no violation.</summary>
    Cleared,
}

/// <summary>
/// Table "pickup_violations" (مخالفات الاستلام). When a ticket arrives at the intake unit, every member of the shift on duty
/// who holds no open ticket at that moment is recorded (Watching). If nobody has taken the ticket when the allowed time
/// runs out, each of those records becomes a violation (Raised) reported to the unit manager; otherwise it is Cleared.
/// </summary>
public class PickupViolation : Entity
{
    public Guid TicketId { get; set; }
    public Ticket Ticket { get; set; } = default!;

    /// <summary>The staff member who was free and on duty when the ticket arrived.</summary>
    public Guid UserId { get; set; }
    public AppUser User { get; set; } = default!;

    public Guid? UnitId { get; set; }
    public Unit? Unit { get; set; }

    public DateTime TicketCreatedAt { get; set; }
    public DateTime DueAt { get; set; }
    public PickupViolationStatus Status { get; set; } = PickupViolationStatus.Watching;
    public DateTime? RaisedAt { get; set; }
    public DateTime? ClearedAt { get; set; }

    /// <summary>How many shift members were on duty in the unit when the ticket arrived (context for the manager).</summary>
    public int OnDutyCount { get; set; }
}
