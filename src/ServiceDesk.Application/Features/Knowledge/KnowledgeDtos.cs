using FluentValidation;
using ServiceDesk.Application.Features.Auth;
using ServiceDesk.Domain.Enums;

namespace ServiceDesk.Application.Features.Knowledge;

public record KbArticleListItem(
    Guid Id,
    string Title,
    string Excerpt,
    NamedRef? Category,
    string? SourceTicketNumber,
    KbArticleStatus Status,
    bool IsApproved,
    int HelpfulCount,
    int ViewCount,
    DateTime? ApprovedAt,
    DateTime UpdatedOrCreatedAt,
    int NotHelpfulCount = 0,
    /// <summary>"تكرار المشكلة" (see KbStats).</summary>
    int OccurrenceCount = 0,
    int SolutionCount = 0,
    int CommentCount = 0,
    NamedRef? CommonIssue = null);

public record KbArticleDetail(
    Guid Id,
    string Title,
    string Body,
    NamedRef? Category,
    Guid? SourceTicketId,
    string? SourceTicketNumber,
    KbArticleStatus Status,
    string? AuthorName,
    string? ApprovedByName,
    DateTime? ApprovedAt,
    bool IsAiGenerated,
    int HelpfulCount,
    int NotHelpfulCount,
    int ViewCount,
    string? ReviewNote,
    bool? MyVote, // true / false = my vote; null = not voted
    DateTime CreatedAt,
    DateTime? UpdatedAt,
    int OccurrenceCount = 0,
    int SolutionCount = 0,
    int CommentCount = 0,
    NamedRef? CommonIssue = null,
    /// <summary>"المستوى المعتاد" (staff see and edit it).</summary>
    NamedRef? Priority = null);

public record KbCategorySummary(Guid Id, string Name, int ArticleCount);

/// <param name="Sort">Order when browsing (no search words): most common first by default.</param>
public record KbSearchQuery(string? Q, Guid? CategoryId, int Page = 1, int PageSize = 20, KbSort Sort = KbSort.Popular);

public class KbManageQuery
{
    public KbArticleStatus? Status { get; set; }
    public bool Mine { get; set; }
    public string? Q { get; set; }
}

public record SaveKbArticleRequest(string Title, string Body, Guid? CategoryId = null, Guid? SourceTicketId = null, Guid? CommonIssueId = null,
    Guid? PriorityId = null);

// ---------------- Discussion: solutions, votes, comments ----------------

/// <param name="Score">Up minus down votes.</param>
/// <param name="MyVote">true = up, false = down, null = not voted.</param>
/// <param name="AuthorIsStaff">Written by the support team (a unit member), shown as a badge.</param>
public record KbSolutionDto(
    Guid Id, string Body, string AuthorName, bool AuthorIsStaff, int Score, int UpCount, int DownCount,
    bool? MyVote, bool CanDelete, DateTime CreatedAt);

/// <param name="SolutionId">Null = a comment on the article (its approved solution).</param>
public record KbCommentDto(
    Guid Id, Guid? SolutionId, string Body, string AuthorName, bool AuthorIsStaff, bool CanDelete, DateTime CreatedAt);

/// <summary>Everything under an article: the other solutions (best voted first) and the comments (oldest first).</summary>
public record KbDiscussion(IReadOnlyList<KbSolutionDto> Solutions, IReadOnlyList<KbCommentDto> Comments, bool CanAddSolution);

public record AddKbSolutionRequest(string Body);

/// <summary>Up = true, down = false, null withdraws the vote.</summary>
public record KbSolutionVoteRequest(bool? Up);

public record AddKbCommentRequest(string Body, Guid? SolutionId = null);

public class AddKbSolutionRequestValidator : AbstractValidator<AddKbSolutionRequest>
{
    public AddKbSolutionRequestValidator() =>
        RuleFor(x => x.Body).NotEmpty().WithMessage("اكتب الحل.").MaximumLength(8000);
}

public class AddKbCommentRequestValidator : AbstractValidator<AddKbCommentRequest>
{
    public AddKbCommentRequestValidator() =>
        RuleFor(x => x.Body).NotEmpty().WithMessage("اكتب تعليقك.").MaximumLength(1000);
}

public record KbReviewRequest(string Note);

/// <summary>Helpful is required: an empty body must not count as "not helpful".</summary>
public record KbVoteRequest(bool? Helpful);

/// <summary>"قبل أن ترسل: جرّب هذه الحلول" — the text the requester is typing.</summary>
public record KbSuggestRequest(string Text, int Take = 3);

public class SaveKbArticleRequestValidator : AbstractValidator<SaveKbArticleRequest>
{
    public SaveKbArticleRequestValidator()
    {
        RuleFor(x => x.Title).NotEmpty().WithMessage("العنوان مطلوب.").MaximumLength(200);
        RuleFor(x => x.Body).NotEmpty().WithMessage("نص المقالة مطلوب.").MaximumLength(20000);
    }
}

public class KbVoteRequestValidator : AbstractValidator<KbVoteRequest>
{
    public KbVoteRequestValidator()
    {
        RuleFor(x => x.Helpful).NotNull().WithMessage("حدد هل أفادتك المقالة.");
    }
}

public class KbReviewRequestValidator : AbstractValidator<KbReviewRequest>
{
    public KbReviewRequestValidator() => RuleFor(x => x.Note).NotEmpty().WithMessage("اكتب ملاحظة المراجعة.").MaximumLength(1000);
}

public class KbSuggestRequestValidator : AbstractValidator<KbSuggestRequest>
{
    public KbSuggestRequestValidator()
    {
        RuleFor(x => x.Text).NotEmpty().MaximumLength(4000);
        RuleFor(x => x.Take).InclusiveBetween(1, 10);
    }
}
