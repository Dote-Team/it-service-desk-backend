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
    DateTime UpdatedOrCreatedAt);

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
    DateTime? UpdatedAt);

public record KbCategorySummary(Guid Id, string Name, int ArticleCount);

public record KbSearchQuery(string? Q, Guid? CategoryId, int Page = 1, int PageSize = 20);

public class KbManageQuery
{
    public KbArticleStatus? Status { get; set; }
    public bool Mine { get; set; }
    public string? Q { get; set; }
}

public record SaveKbArticleRequest(string Title, string Body, Guid? CategoryId = null, Guid? SourceTicketId = null);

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
