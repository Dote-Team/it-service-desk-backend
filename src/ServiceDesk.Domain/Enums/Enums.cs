namespace ServiceDesk.Domain.Enums;

// All enums are persisted as strings (see persistence configuration).

public enum UserStatus { Pending, Active, Suspended, Rejected }

public enum TicketChannel { Portal, Phone }

public enum TicketUpdateType
{
    Comment,
    StatusChange,
    PriorityChange,
    Assignment,
    Escalation,
    FieldVisit,
    Resolution,
    Confirmation,
    Reopen,
    System
}

public enum FieldVisitStatus { Scheduled, OnTheWay, InProgress, Completed, Cancelled }

public enum KbArticleStatus { Draft, PendingApproval, Published, Archived }

public enum TemplateType { ProblemDescription, Escalation, Closure, Reply }

public enum SlaEventType
{
    ResponseWarning,
    ResponseBreached,
    ResolutionWarning,
    ResolutionBreached,
    EscalatedToManager,
    /// <summary>Tier 1 spent longer than the allowed attempt time (default 15 min) without escalating.</summary>
    Tier1TimeExceeded
}

public enum NotificationType
{
    TicketCreated,
    TicketUpdated,
    TicketAssigned,
    TicketEscalated,
    AwaitingConfirmation,
    SlaWarning,
    SlaBreached,
    FieldVisit,
    HandoverPending,
    RegistrationPending,
    KbApprovalPending,
    TicketClosed
}

public enum AiSuggestionType { Category, Priority, Solution, Duplicate, KnowledgeAnswer }

public enum AiSuggestionOutcome { Pending, Accepted, Rejected, Deflected, TicketOpened }

public enum HandoverStatus { Draft, Submitted, Received, Approved }

/// <summary>
/// Which records a user's permissions reach. Center = the whole center (the system serves one center, so it covers
/// the same operational data as All; system configuration is guarded by permissions, not by scope).
/// </summary>
public enum DataScope { Own, Assigned, Unit, Center, All }

public enum PermissionEffect { Grant, Deny }
