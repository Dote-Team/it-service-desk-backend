using ServiceDesk.Domain.Common;
using ServiceDesk.Domain.Enums;

namespace ServiceDesk.Domain.Entities;

public class Notification : Entity
{
    public Guid UserId { get; set; }
    public AppUser User { get; set; } = default!;
    public Guid? TicketId { get; set; }
    public Ticket? Ticket { get; set; }
    public NotificationType Type { get; set; }
    public string Message { get; set; } = default!;
    public bool IsRead { get; set; }

    /// <summary>When it was shown on the user's screen (pop-up). Null = not seen yet: shown live if the user is
    /// connected, otherwise as soon as they sign in. Reading it also counts as seen.</summary>
    public DateTime? ShownAt { get; set; }

    public DateTime CreatedAt { get; set; }
}

public class KbArticle : Entity, IHasTimestamps
{
    public string Title { get; set; } = default!;
    public string Body { get; set; } = default!;
    public Guid? CategoryId { get; set; }
    public Category? Category { get; set; }
    public Guid? SourceTicketId { get; set; }
    public Ticket? SourceTicket { get; set; }
    public Guid? AuthorId { get; set; }
    public AppUser? Author { get; set; }
    public KbArticleStatus Status { get; set; }
    public Guid? ApprovedById { get; set; }
    public AppUser? ApprovedBy { get; set; }
    public DateTime? ApprovedAt { get; set; }
    public bool IsAiGenerated { get; set; }
    public int ViewCount { get; set; }
    public int HelpfulCount { get; set; }
    public int NotHelpfulCount { get; set; }

    /// <summary>Manager's note when sending a draft back to its author.</summary>
    public string? ReviewNote { get; set; }

    /// <summary>Normalized title + body (see ArabicText) used for accent/hamza-insensitive search.</summary>
    public string SearchText { get; set; } = string.Empty;

    /// <summary>The common issue this article solves: a ticket opened from the article picks it (title, category, routing),
    /// and tickets opened with that issue count as occurrences of the problem.</summary>
    public Guid? CommonIssueId { get; set; }
    public CommonIssue? CommonIssue { get; set; }

    /// <summary>"المستوى المعتاد": the level this problem usually has (slide 9 definitions). A ticket opened from or matched
    /// to the article takes it unless its wording says otherwise (a whole unit, a security risk, a workaround...).</summary>
    public Guid? PriorityId { get; set; }
    public Priority? Priority { get; set; }

    /// <summary>"تكرار المشكلة": tickets linked to the article (directly or through its common issue), people the assistant
    /// solved it for, and "حلّ مشكلتي" votes. Recomputed by <c>KbStats</c>; drives the "most common" ordering.</summary>
    public int OccurrenceCount { get; set; }

    /// <summary>Extra solutions and comments (kept in step by <c>KbStats</c>) for the list badges.</summary>
    public int SolutionCount { get; set; }
    public int CommentCount { get; set; }

    public DateTime CreatedAt { get; set; }
    public DateTime? UpdatedAt { get; set; }

    public ICollection<KbArticleVote> Votes { get; set; } = [];
    public ICollection<KbSolution> Solutions { get; set; } = [];
    public ICollection<KbComment> Comments { get; set; } = [];
}

/// <summary>
/// Table "kb_solutions": another way to solve an article's problem, written by the support team. The article body is the
/// approved solution; these follow it, ordered by the readers' votes (like answers under a question).
/// </summary>
public class KbSolution : Entity, IHasTimestamps
{
    public Guid ArticleId { get; set; }
    public KbArticle Article { get; set; } = default!;
    public string Body { get; set; } = default!;
    public Guid AuthorId { get; set; }
    public AppUser Author { get; set; } = default!;
    public int UpCount { get; set; }
    public int DownCount { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? UpdatedAt { get; set; }

    public ICollection<KbSolutionVote> Votes { get; set; } = [];
}

/// <summary>One vote per reader per solution (up = it worked for me).</summary>
public class KbSolutionVote : Entity
{
    public Guid SolutionId { get; set; }
    public KbSolution Solution { get; set; } = default!;
    public Guid UserId { get; set; }
    public AppUser User { get; set; } = default!;
    public bool IsUp { get; set; }
    public DateTime CreatedAt { get; set; }
}

/// <summary>Table "kb_comments": a reader's remark on an article, or on one of its solutions when <see cref="SolutionId"/> is set.</summary>
public class KbComment : Entity
{
    public Guid ArticleId { get; set; }
    public KbArticle Article { get; set; } = default!;
    public Guid? SolutionId { get; set; }
    public KbSolution? Solution { get; set; }
    public Guid UserId { get; set; }
    public AppUser User { get; set; } = default!;
    public string Body { get; set; } = default!;
    public DateTime CreatedAt { get; set; }
}

/// <summary>"هل أفادك؟" — one vote per user per article.</summary>
public class KbArticleVote : Entity
{
    public Guid ArticleId { get; set; }
    public KbArticle Article { get; set; } = default!;
    public Guid UserId { get; set; }
    public AppUser User { get; set; } = default!;
    public bool IsHelpful { get; set; }
    public DateTime CreatedAt { get; set; }
}

/// <summary>
/// AI suggestions for a ticket, or for a requester before a ticket exists
/// (portal assistant / "try these solutions first"), hence nullable TicketId.
/// </summary>
public class AiSuggestion : Entity
{
    public Guid? TicketId { get; set; }
    public Ticket? Ticket { get; set; }
    public Guid? UserId { get; set; }
    public AppUser? User { get; set; }
    public string? QueryText { get; set; }
    public AiSuggestionType SuggestionType { get; set; }
    public string SuggestedValue { get; set; } = default!;
    public Guid? SourceTicketId { get; set; }
    public Ticket? SourceTicket { get; set; }
    public Guid? SourceArticleId { get; set; }
    public KbArticle? SourceArticle { get; set; }
    public decimal? Confidence { get; set; }
    public string? ModelName { get; set; }
    public AiSuggestionOutcome Outcome { get; set; }
    public Guid? DecidedById { get; set; }
    public AppUser? DecidedBy { get; set; }
    public DateTime CreatedAt { get; set; }
}

public class Shift : Entity
{
    public string Name { get; set; } = default!;
    public TimeOnly StartTime { get; set; }
    /// <summary>May be earlier than StartTime for overnight shifts (23:00 – 07:00).</summary>
    public TimeOnly EndTime { get; set; }
    public int SortOrder { get; set; }
}

public class ShiftAssignment : Entity
{
    public Guid ShiftId { get; set; }
    public Shift Shift { get; set; } = default!;
    public Guid UserId { get; set; }
    public AppUser User { get; set; } = default!;
    /// <summary>The date the shift STARTS on (local time).</summary>
    public DateOnly WorkDate { get; set; }
    public bool IsStandby { get; set; }
}

/// <summary>
/// Supervisor of one shift occurrence (shift + work date). Supervising is an assignment, not a role: it gives powers
/// over that shift only. Changes end the current row (EndedAt) and add a new one, so the history stays.
/// </summary>
public class ShiftSupervisor : Entity
{
    public Guid ShiftId { get; set; }
    public Shift Shift { get; set; } = default!;
    public DateOnly WorkDate { get; set; }
    public Guid UserId { get; set; }
    public AppUser User { get; set; } = default!;
    public Guid? AssignedById { get; set; }
    public AppUser? AssignedBy { get; set; }
    public DateTime AssignedAt { get; set; }
    public DateTime? EndedAt { get; set; }
    public Guid? EndedById { get; set; }
    public AppUser? EndedBy { get; set; }
}

public class ShiftHandover : Entity
{
    public Guid FromShiftId { get; set; }
    public Shift FromShift { get; set; } = default!;
    public Guid ToShiftId { get; set; }
    public Shift ToShift { get; set; } = default!;
    public DateOnly HandoverDate { get; set; }
    public Guid FromUserId { get; set; }
    public AppUser FromUser { get; set; } = default!;
    public Guid? ToUserId { get; set; }
    public AppUser? ToUser { get; set; }
    public Guid? SupervisorId { get; set; }
    public AppUser? Supervisor { get; set; }
    public HandoverStatus Status { get; set; }
    public string? Summary { get; set; }
    /// <summary>End-of-shift report snapshot (JSON), generated when the supervisor approves.</summary>
    public string? Report { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? SubmittedAt { get; set; }
    public DateTime? ReceivedAt { get; set; }
    public DateTime? ApprovedAt { get; set; }

    public ICollection<HandoverItem> Items { get; set; } = [];
}

public class HandoverItem : Entity
{
    public Guid HandoverId { get; set; }
    public ShiftHandover Handover { get; set; } = default!;
    public Guid TicketId { get; set; }
    public Ticket Ticket { get; set; } = default!;
    public string Note { get; set; } = default!;
}

/// <summary>
/// "سجل النشاط": one row per operation a person (or an anonymous caller, e.g. a failed sign-in) performed through the
/// API — who, what, on which record, from where, with what result and how long it took. Written in the background.
/// Secrets (passwords, tokens) never reach it; request bodies are stored redacted and truncated.
/// </summary>
public class ActivityLog
{
    public long Id { get; set; }
    public DateTime OccurredAt { get; set; }
    public Guid? UserId { get; set; }
    /// <summary>The account name as typed or known (also for failed sign-ins, where no user is identified).</summary>
    public string? UserName { get; set; }
    public string? FullName { get; set; }
    public string? Role { get; set; }
    public string? IpAddress { get; set; }
    public string? UserAgent { get; set; }
    public string Method { get; set; } = default!;
    public string Path { get; set; } = default!;
    public string? Query { get; set; }
    /// <summary>"Controller.Action" (e.g. Tickets.Take): stable key for filters.</summary>
    public string Action { get; set; } = default!;
    /// <summary>Area of the system: tickets, users, auth, reports...</summary>
    public string Category { get; set; } = default!;
    /// <summary>What happened, in Arabic ("استلام تذكرة").</summary>
    public string Description { get; set; } = default!;
    /// <summary>Read (viewing) or write (changing something).</summary>
    public bool IsWrite { get; set; }
    public string? EntityType { get; set; }
    public string? EntityId { get; set; }
    public int StatusCode { get; set; }
    public bool Succeeded { get; set; }
    /// <summary>The error code the API answered with (validation, permission_required, already_taken...).</summary>
    public string? ErrorCode { get; set; }
    public string? ErrorMessage { get; set; }
    public int DurationMs { get; set; }
    /// <summary>Request body, secrets redacted, truncated.</summary>
    public string? RequestBody { get; set; }
    public string? TraceId { get; set; }
}

public class AuditLog
{
    public Guid Id { get; set; }
    public Guid? UserId { get; set; }
    public AppUser? User { get; set; }
    public string Entity { get; set; } = default!;
    public string? EntityId { get; set; }
    public string Action { get; set; } = default!;
    /// <summary>JSON: changed values.</summary>
    public string? Details { get; set; }
    public string? IpAddress { get; set; }
    public DateTime CreatedAt { get; set; }
}
