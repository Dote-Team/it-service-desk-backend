using FluentValidation;
using ServiceDesk.Application.Features.Auth;
using ServiceDesk.Application.Features.Escalations;
using ServiceDesk.Application.Features.FieldVisits;
using ServiceDesk.Domain.Enums;

namespace ServiceDesk.Application.Features.Tickets;

// ---------------- Requests ----------------

/// <summary>
/// Portal form: مَن (from the account), أين (location), ماذا (description, or a common issue), متى (first seen).
/// The title is taken from the common issue or derived from the description; the category comes from the common
/// issue or the technician's classification.
/// </summary>
public record CreateTicketRequest(
    string Description,
    string? Location = null,
    string? ContactPhone = null,
    DateTime? FirstSeenAt = null,
    Guid? CommonIssueId = null,
    Guid? KbArticleId = null);

/// <summary>A technician opening a ticket on behalf of a caller (phone).</summary>
public record CreateTicketOnBehalfRequest(
    Guid RequesterId,
    string Description,
    string? Location = null,
    string? ContactPhone = null,
    Guid? PriorityId = null,
    DateTime? FirstSeenAt = null,
    TicketChannel Channel = TicketChannel.Phone,
    Guid? CommonIssueId = null,
    Guid? KbArticleId = null);

public record TicketCreatedResponse(Guid Id, string TicketNumber);

/// <summary>Internal unless the technician says otherwise: a note reaches the requester only when marked visible.</summary>
public record AddTicketUpdateRequest(string Body, bool VisibleToRequester = false, Guid? TemplateId = null);

public record RequesterNoteRequest(string Body);

public record ChangeStatusRequest(string StatusCode, string? Note = null);

/// <summary>PriorityId null keeps the current level (set by the AI model; only Tickets.ChangePriority changes it).</summary>
public record ClassifyTicketRequest(Guid? PriorityId, Guid? CategoryId = null, string? Note = null);

/// <summary>Moves execution to a person and/or a specialist team; ownership does not change.</summary>
public record AssignTicketRequest(Guid? AssigneeId, Guid? UnitId, string? Note = null);

public record ResolveTicketRequest(string ResolutionSummary, Guid? TemplateId = null);

public record MarkDuplicateRequest(Guid DuplicateOfId, string? Note = null);

public record ConfirmResolutionRequest(byte? Score = null, string? Comment = null);

public record RejectResolutionRequest(string Reason);

public record RateTicketRequest(byte Score, string? Comment = null);

public class TicketBoardQuery
{
    /// <summary>all | p1 | breached | transferred | awaiting | mine | unassigned | closed</summary>
    public string View { get; set; } = "all";
    public string? Status { get; set; }
    public Guid? PriorityId { get; set; }
    public Guid? CategoryId { get; set; }
    public Guid? UnitId { get; set; }
    public Guid? RequesterId { get; set; }
    public string? Search { get; set; }
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 25;
}

public class MyTicketsQuery
{
    /// <summary>all | open | closed</summary>
    public string State { get; set; } = "all";
    public string? Search { get; set; }
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 20;
}

// ---------------- Shared response parts ----------------

public record PriorityRef(Guid Id, string Code, string Name, byte Level);

public record StatusRef(Guid Id, string Code, string Name, bool IsClosed);

public record UserRef(Guid Id, string FullName, string? RoleTitle);

/// <summary>Minutes are negative when overdue. Remaining values are null when no longer applicable.</summary>
public record SlaInfo(
    DateTime FirstResponseDueAt,
    DateTime ResolutionDueAt,
    bool IsPaused,
    int? ResponseRemainingMinutes,
    int? ResolutionRemainingMinutes,
    bool ResponseBreached,
    bool ResolutionBreached);

public record AttachmentDto(Guid Id, string FileName, string MimeType, long SizeBytes, DateTime CreatedAt, UserRef UploadedBy);

// ---------------- Staff views ----------------

public record TicketListItem(
    Guid Id,
    string TicketNumber,
    string Title,
    UserRef Requester,
    string? RequesterUnit,
    string? Category,
    PriorityRef Priority,
    StatusRef Status,
    UserRef? Owner,
    UserRef? Assignee,
    NamedRef? AssignedUnit,
    byte CurrentTier,
    TicketChannel Channel,
    DateTime CreatedAt,
    DateTime LastActivityAt,
    SlaInfo Sla);

public record BoardCounts(int All, int P1, int Breached, int Transferred, int Awaiting, int Mine, int Unassigned);

public record TicketUpdateDto(
    Guid Id,
    TicketUpdateType Type,
    string? Body,
    UserRef? Author,
    bool ByRequester,
    string? OldStatus,
    string? NewStatus,
    string? OldPriority,
    string? NewPriority,
    bool VisibleToRequester,
    DateTime CreatedAt,
    IReadOnlyList<AttachmentDto> Attachments);

/// <summary>Tier timer from the design: "محاولتك: 3 د من 15 د".</summary>
public record TierTimer(byte Tier, DateTime? StartedAt, int? ElapsedMinutes, int? LimitMinutes);

public record TicketDetail(
    Guid Id,
    string TicketNumber,
    string Title,
    string Description,
    UserRef Requester,
    string? RequesterUnit,
    string? RequesterOrganization,
    UserRef? OpenedBy,
    string? ContactPhone,
    TicketChannel Channel,
    string? Location,
    NamedRef? Category,
    DateTime? FirstSeenAt,
    PriorityRef Priority,
    StatusRef Status,
    UserRef? Owner,
    UserRef? Assignee,
    NamedRef? AssignedUnit,
    TierTimer Tier,
    SlaInfo Sla,
    DateTime? FirstRespondedAt,
    string? ResolutionSummary,
    DateTime? ResolvedAt,
    DateTime? ConfirmedAt,
    DateTime? ClosedAt,
    int EscalationCount,
    int ReopenCount,
    TicketRef? DuplicateOf,
    DateTime CreatedAt,
    IReadOnlyList<TicketUpdateDto> Updates,
    IReadOnlyList<AttachmentDto> Attachments,
    IReadOnlyList<EscalationDto> Escalations,
    IReadOnlyList<FieldVisitDto> FieldVisits)
{
    /// <summary>The one-time resolution-time extension, if any (staff only; the requester never sees it).</summary>
    public ServiceDesk.Application.Features.SlaExtensions.SlaExtensionDto? Extension { get; init; }

    /// <summary>The common issue the requester picked, with its solution and verification for the technician.</summary>
    public ServiceDesk.Application.Features.Lookups.CommonIssueDto? CommonIssue { get; init; }
}

public record TicketRef(Guid Id, string TicketNumber, string Title);

// ---------------- Requester (portal) views ----------------

public record RequesterStatus(string Code, string Label, bool IsClosed);

public record MyTicketItem(
    Guid Id,
    string TicketNumber,
    string Title,
    RequesterStatus Status,
    PriorityRef Priority,
    DateTime CreatedAt,
    DateTime LastActivityAt,
    DateTime? ClosedAt,
    string? ResolutionSummary,
    bool AwaitingMyConfirmation);

public record MyTicketsSummary(int All, int Open, int Closed, int AwaitingConfirmation);

public record TimelineStep(string Code, string Label, DateTime At);

public record MyTicketUpdate(Guid Id, TicketUpdateType Type, string? Body, string AuthorLabel, bool ByMe, DateTime CreatedAt,
    IReadOnlyList<AttachmentDto> Attachments);

public record MyTicketDetail(
    Guid Id,
    string TicketNumber,
    string Title,
    string Description,
    string? Location,
    DateTime? FirstSeenAt,
    RequesterStatus Status,
    PriorityRef Priority,
    string? OwnerTitle, // a role title ("أخصائي الأنظمة"), per the design — not the person's name
    string? ResolutionSummary,
    bool CanConfirm,
    bool CanRate,
    byte? MyRating,
    DateTime CreatedAt,
    DateTime? ClosedAt,
    IReadOnlyList<TimelineStep> Timeline,
    IReadOnlyList<MyTicketUpdate> Updates,
    RequesterVisitInfo? Visit);

// ---------------- Validators ----------------

public class CreateTicketRequestValidator : AbstractValidator<CreateTicketRequest>
{
    public CreateTicketRequestValidator(TimeProvider clock)
    {
        RuleFor(x => x.Description).NotEmpty().WithMessage("صف المشكلة.").MaximumLength(4000);
        RuleFor(x => x.Location).MaximumLength(200);
        RuleFor(x => x.ContactPhone).MaximumLength(30);
        RuleFor(x => x.FirstSeenAt).Must(d => d is null || d <= clock.GetUtcNow().UtcDateTime.AddMinutes(5))
            .WithMessage("وقت ظهور المشكلة لا يمكن أن يكون في المستقبل.");
    }
}

public class CreateTicketOnBehalfRequestValidator : AbstractValidator<CreateTicketOnBehalfRequest>
{
    public CreateTicketOnBehalfRequestValidator(TimeProvider clock)
    {
        RuleFor(x => x.RequesterId).NotEmpty().WithMessage("حدد المستفيد.");
        RuleFor(x => x.Description).NotEmpty().WithMessage("صف المشكلة.").MaximumLength(4000);
        RuleFor(x => x.Location).MaximumLength(200);
        RuleFor(x => x.ContactPhone).MaximumLength(30);
        RuleFor(x => x.Channel).IsInEnum();
        RuleFor(x => x.FirstSeenAt).Must(d => d is null || d <= clock.GetUtcNow().UtcDateTime.AddMinutes(5))
            .WithMessage("وقت ظهور المشكلة لا يمكن أن يكون في المستقبل.");
    }
}

public class AddTicketUpdateRequestValidator : AbstractValidator<AddTicketUpdateRequest>
{
    public AddTicketUpdateRequestValidator() => RuleFor(x => x.Body).NotEmpty().WithMessage("اكتب التحديث.").MaximumLength(4000);
}

public class RequesterNoteRequestValidator : AbstractValidator<RequesterNoteRequest>
{
    public RequesterNoteRequestValidator() => RuleFor(x => x.Body).NotEmpty().WithMessage("اكتب الملاحظة.").MaximumLength(4000);
}

public class ChangeStatusRequestValidator : AbstractValidator<ChangeStatusRequest>
{
    public ChangeStatusRequestValidator()
    {
        RuleFor(x => x.StatusCode).NotEmpty();
        RuleFor(x => x.Note).MaximumLength(4000);
        RuleFor(x => x.Note).NotEmpty().When(x => x.StatusCode == Domain.Constants.TicketStatusCodes.Cancelled)
            .WithMessage("اذكر سبب الإلغاء.");
    }
}

public class ClassifyTicketRequestValidator : AbstractValidator<ClassifyTicketRequest>
{
    public ClassifyTicketRequestValidator()
    {
        RuleFor(x => x.PriorityId).NotEqual(Guid.Empty);
        RuleFor(x => x.Note).MaximumLength(1000);
    }
}

public class AssignTicketRequestValidator : AbstractValidator<AssignTicketRequest>
{
    public AssignTicketRequestValidator()
    {
        RuleFor(x => x).Must(x => x.AssigneeId is not null || x.UnitId is not null)
            .WithName("assigneeId").WithMessage("حدد الفني أو الفريق المختص.");
        RuleFor(x => x.Note).MaximumLength(1000);
    }
}

public class ResolveTicketRequestValidator : AbstractValidator<ResolveTicketRequest>
{
    public ResolveTicketRequestValidator() =>
        RuleFor(x => x.ResolutionSummary).NotEmpty().WithMessage("اكتب الحل المطبّق.").MaximumLength(2000);
}

public class MarkDuplicateRequestValidator : AbstractValidator<MarkDuplicateRequest>
{
    public MarkDuplicateRequestValidator()
    {
        RuleFor(x => x.DuplicateOfId).NotEmpty();
        RuleFor(x => x.Note).MaximumLength(1000);
    }
}

public class ConfirmResolutionRequestValidator : AbstractValidator<ConfirmResolutionRequest>
{
    public ConfirmResolutionRequestValidator()
    {
        RuleFor(x => x.Score).InclusiveBetween((byte)1, (byte)5).When(x => x.Score is not null)
            .WithMessage("التقييم من 1 إلى 5.");
        RuleFor(x => x.Comment).MaximumLength(1000);
    }
}

public class RejectResolutionRequestValidator : AbstractValidator<RejectResolutionRequest>
{
    public RejectResolutionRequestValidator() =>
        RuleFor(x => x.Reason).NotEmpty().WithMessage("أخبرنا ما الذي ما زال قائماً.").MaximumLength(2000);
}

public class RateTicketRequestValidator : AbstractValidator<RateTicketRequest>
{
    public RateTicketRequestValidator()
    {
        RuleFor(x => x.Score).InclusiveBetween((byte)1, (byte)5).WithMessage("التقييم من 1 إلى 5.");
        RuleFor(x => x.Comment).MaximumLength(1000);
    }
}
