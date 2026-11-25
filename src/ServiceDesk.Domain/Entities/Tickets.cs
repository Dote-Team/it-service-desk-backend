using ServiceDesk.Domain.Common;
using ServiceDesk.Domain.Enums;

namespace ServiceDesk.Domain.Entities;

public class Ticket : Entity, IHasTimestamps
{
    public string TicketNumber { get; set; } = default!;
    public string Title { get; set; } = default!;
    public string Description { get; set; } = default!;

    // مَن
    public Guid RequesterId { get; set; }
    public AppUser Requester { get; set; } = default!;
    /// <summary>Staff member who opened the ticket on behalf of a caller (null = self-service).</summary>
    public Guid? OpenedById { get; set; }
    public AppUser? OpenedBy { get; set; }
    public string? ContactPhone { get; set; }
    public TicketChannel Channel { get; set; }

    // أين / ماذا / متى
    public string? Location { get; set; }
    public Guid? CategoryId { get; set; }
    public Category? Category { get; set; }

    /// <summary>The common issue the requester picked (المشاكل الشائعة), if any.</summary>
    public Guid? CommonIssueId { get; set; }
    public CommonIssue? CommonIssue { get; set; }
    public DateTime? FirstSeenAt { get; set; }

    public Guid PriorityId { get; set; }
    public Priority Priority { get; set; } = default!;
    public Guid StatusId { get; set; }
    public TicketStatus Status { get; set; } = default!;

    /// <summary>Accountable until closure; transfers move execution (assignee) only.</summary>
    public Guid? OwnerId { get; set; }
    public AppUser? Owner { get; set; }
    public Guid? AssigneeId { get; set; }
    public AppUser? Assignee { get; set; }
    public Guid? AssignedUnitId { get; set; }
    public Unit? AssignedUnit { get; set; }
    public Guid? DuplicateOfId { get; set; }
    public Ticket? DuplicateOf { get; set; }

    public byte CurrentTier { get; set; } = 1;
    /// <summary>When the current tier started working (drives the Tier 1 "15 minutes" timer).</summary>
    public DateTime? TierStartedAt { get; set; }

    // SLA
    public DateTime FirstResponseDueAt { get; set; }
    public DateTime ResolutionDueAt { get; set; }
    public DateTime? FirstRespondedAt { get; set; }
    public DateTime? SlaPausedAt { get; set; }
    public int SlaPausedMinutes { get; set; }
    public bool ResponseBreached { get; set; }
    public bool ResolutionBreached { get; set; }

    // KPIs
    public int EscalationCount { get; set; }
    public int ReopenCount { get; set; }

    public string? ResolutionSummary { get; set; }
    public DateTime? ResolvedAt { get; set; }
    public DateTime? ConfirmedAt { get; set; }
    public DateTime? ClosedAt { get; set; }
    public DateTime LastActivityAt { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? UpdatedAt { get; set; }

    /// <summary>Optimistic concurrency (two technicians picking the same ticket).</summary>
    public byte[] RowVersion { get; set; } = default!;

    public ICollection<TicketUpdate> Updates { get; set; } = [];
    public ICollection<TicketAttachment> Attachments { get; set; } = [];
}

public class TicketUpdate : Entity
{
    public Guid TicketId { get; set; }
    public Ticket Ticket { get; set; } = default!;
    /// <summary>Null for system-generated entries.</summary>
    public Guid? AuthorId { get; set; }
    public AppUser? Author { get; set; }
    public TicketUpdateType UpdateType { get; set; }
    public string? Body { get; set; }
    public Guid? OldStatusId { get; set; }
    public TicketStatus? OldStatus { get; set; }
    public Guid? NewStatusId { get; set; }
    public TicketStatus? NewStatus { get; set; }
    public Guid? OldPriorityId { get; set; }
    public Priority? OldPriority { get; set; }
    public Guid? NewPriorityId { get; set; }
    public Priority? NewPriority { get; set; }
    public Guid? TemplateId { get; set; }
    public Template? Template { get; set; }
    public bool VisibleToRequester { get; set; }
    public DateTime CreatedAt { get; set; }
}

public class TicketAttachment : Entity
{
    public Guid TicketId { get; set; }
    public Ticket Ticket { get; set; } = default!;
    public Guid? UpdateId { get; set; }
    public TicketUpdate? Update { get; set; }
    public Guid UploadedById { get; set; }
    public AppUser UploadedBy { get; set; } = default!;
    /// <summary>Original file name shown to users.</summary>
    public string FileName { get; set; } = default!;
    /// <summary>Storage key (GUID-based), never derived from user input.</summary>
    public string FilePath { get; set; } = default!;
    public string MimeType { get; set; } = default!;
    public long SizeBytes { get; set; }
    public string Checksum { get; set; } = default!;
    public DateTime CreatedAt { get; set; }
}

public class Escalation : Entity
{
    public Guid TicketId { get; set; }
    public Ticket Ticket { get; set; } = default!;
    public Guid FromUserId { get; set; }
    public AppUser FromUser { get; set; } = default!;
    public Guid? ToUserId { get; set; }
    public AppUser? ToUser { get; set; }
    public Guid? ToUnitId { get; set; }
    public Unit? ToUnit { get; set; }
    public byte FromTier { get; set; }
    public byte ToTier { get; set; }
    public Guid? ReasonId { get; set; }
    public EscalationReason? Reason { get; set; }
    public string? ReasonNote { get; set; }
    public string? StepsTried { get; set; }
    public int MinutesSpent { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? AcceptedAt { get; set; }
}

public class FieldVisit : Entity
{
    public Guid TicketId { get; set; }
    public Ticket Ticket { get; set; } = default!;
    public Guid TechnicianId { get; set; }
    public AppUser Technician { get; set; } = default!;
    public DateTime ScheduledAt { get; set; }
    public FieldVisitStatus Status { get; set; }
    public string? Location { get; set; }
    public DateTime? StartedAt { get; set; }
    public DateTime? CompletedAt { get; set; }
    public string? Report { get; set; }
    public DateTime CreatedAt { get; set; }
}

public class SlaEvent : Entity
{
    public Guid TicketId { get; set; }
    public Ticket Ticket { get; set; } = default!;
    public SlaEventType EventType { get; set; }
    public DateTime OccurredAt { get; set; }
    public Guid? NotifiedUserId { get; set; }
    public AppUser? NotifiedUser { get; set; }
}

public class TicketRating : Entity
{
    public Guid TicketId { get; set; }
    public Ticket Ticket { get; set; } = default!;
    public Guid UserId { get; set; }
    public AppUser User { get; set; } = default!;
    public byte Score { get; set; }
    public string? Comment { get; set; }
    public DateTime CreatedAt { get; set; }
}

public class Template : Entity
{
    public TemplateType Type { get; set; }
    public string Name { get; set; } = default!;
    public string Body { get; set; } = default!;
    public bool IsActive { get; set; } = true;
}
