using FluentValidation;
using Microsoft.EntityFrameworkCore;
using ServiceDesk.Application.Common;
using ServiceDesk.Domain.Entities;
using ServiceDesk.Domain.Services;

namespace ServiceDesk.Application.Features.Lookups;

// ---------------- DTOs ----------------

/// <summary>A common issue. Solution and verification are for staff; requesters get them empty.</summary>
/// <param name="Priority">"المستوى المعتاد" ("P2 عالٍ"), for staff.</param>
public record CommonIssueDto(
    Guid Id, string Title, string? Group, NamedRefLite? Category, string? Solution, string? Verification, int SortOrder, bool IsActive,
    NamedRefLite? Priority = null);

public record NamedRefLite(Guid Id, string Name);

public record SaveCommonIssueRequest(
    string Title, string Solution, string? Verification, string? Group, Guid? CategoryId, int SortOrder = 0, bool IsActive = true,
    Guid? PriorityId = null);

public class CommonIssueQuery
{
    /// <summary>Words from the title, group, solution or verification (Arabic spelling variants match).</summary>
    public string? Search { get; set; }
    public string? Group { get; set; }
    /// <summary>Only honoured for those who manage the list.</summary>
    public bool IncludeInactive { get; set; }
}

public class SaveCommonIssueRequestValidator : AbstractValidator<SaveCommonIssueRequest>
{
    public SaveCommonIssueRequestValidator()
    {
        RuleFor(x => x.Title).NotEmpty().WithMessage("اكتب عنوان المشكلة.").MaximumLength(200);
        RuleFor(x => x.Solution).NotEmpty().WithMessage("اكتب الحل.").MaximumLength(2000);
        RuleFor(x => x.Verification).MaximumLength(1000);
        RuleFor(x => x.Group).MaximumLength(100);
        RuleFor(x => x.SortOrder).InclusiveBetween(0, 100000);
    }
}

// ---------------- Service ----------------

public interface ICommonIssueService
{
    Task<IReadOnlyList<CommonIssueDto>> ListAsync(CommonIssueQuery query, CancellationToken ct);
    Task<CommonIssueDto> GetAsync(Guid id, CancellationToken ct);
    Task<CommonIssueDto> CreateAsync(SaveCommonIssueRequest request, CancellationToken ct);
    Task<CommonIssueDto> UpdateAsync(Guid id, SaveCommonIssueRequest request, CancellationToken ct);
}

public class CommonIssueService(IAppDbContext db, ICurrentUser me, TimeProvider clock) : ICommonIssueService
{
    /// <summary>Staff see the solution; a requester (portal only) picks by title.</summary>
    private bool SeesSolution => me.Access is { } a && (a.IsSuperAdmin || a.Has(Domain.Constants.Permissions.Tickets.View)
                                                        || a.Has(Domain.Constants.Permissions.Lookups.CommonIssues));

    private bool Manages => me.Access?.Has(Domain.Constants.Permissions.Lookups.CommonIssues) == true;

    public async Task<IReadOnlyList<CommonIssueDto>> ListAsync(CommonIssueQuery q, CancellationToken ct)
    {
        var query = db.CommonIssues.AsNoTracking();
        if (!(q.IncludeInactive && Manages)) query = query.Where(i => i.IsActive);
        if (!string.IsNullOrWhiteSpace(q.Group)) query = query.Where(i => i.Group == q.Group.Trim());
        foreach (var term in ArabicText.Terms(q.Search))
            query = query.Where(i => i.SearchText.Contains(term));

        var showSolution = SeesSolution;
        return await query.OrderBy(i => i.Group).ThenBy(i => i.SortOrder).ThenBy(i => i.Title)
            .Select(i => new CommonIssueDto(i.Id, i.Title, i.Group,
                i.Category == null ? null : new NamedRefLite(i.Category.Id, i.Category.Name),
                showSolution ? i.Solution : null, showSolution ? i.Verification : null, i.SortOrder, i.IsActive,
                !showSolution || i.Priority == null ? null : new NamedRefLite(i.Priority.Id, i.Priority.Code + " " + i.Priority.Name)))
            .ToListAsync(ct);
    }

    public async Task<CommonIssueDto> GetAsync(Guid id, CancellationToken ct)
    {
        var showSolution = SeesSolution;
        return await db.CommonIssues.AsNoTracking().Where(i => i.Id == id && (i.IsActive || Manages))
                   .Select(i => new CommonIssueDto(i.Id, i.Title, i.Group,
                       i.Category == null ? null : new NamedRefLite(i.Category.Id, i.Category.Name),
                       showSolution ? i.Solution : null, showSolution ? i.Verification : null, i.SortOrder, i.IsActive,
                       !showSolution || i.Priority == null ? null : new NamedRefLite(i.Priority.Id, i.Priority.Code + " " + i.Priority.Name)))
                   .FirstOrDefaultAsync(ct)
               ?? throw new NotFoundException("المشكلة الشائعة", id);
    }

    public async Task<CommonIssueDto> CreateAsync(SaveCommonIssueRequest r, CancellationToken ct)
    {
        await EnsureCategoryAsync(r.CategoryId, ct);
        await EnsurePriorityAsync(r.PriorityId, ct);
        var issue = new CommonIssue { CreatedAt = clock.GetUtcNow().UtcDateTime };
        Apply(issue, r);
        db.CommonIssues.Add(issue);
        await db.SaveChangesAsync(ct);
        return await GetAsync(issue.Id, ct);
    }

    public async Task<CommonIssueDto> UpdateAsync(Guid id, SaveCommonIssueRequest r, CancellationToken ct)
    {
        var issue = await db.CommonIssues.FirstOrDefaultAsync(i => i.Id == id, ct) ?? throw new NotFoundException("المشكلة الشائعة", id);
        await EnsureCategoryAsync(r.CategoryId, ct);
        await EnsurePriorityAsync(r.PriorityId, ct);
        Apply(issue, r);
        issue.UpdatedAt = clock.GetUtcNow().UtcDateTime;
        await db.SaveChangesAsync(ct);
        return await GetAsync(id, ct);
    }

    private static void Apply(CommonIssue issue, SaveCommonIssueRequest r)
    {
        issue.Title = r.Title.Trim();
        issue.Solution = r.Solution.Trim();
        issue.Verification = string.IsNullOrWhiteSpace(r.Verification) ? null : r.Verification.Trim();
        issue.Group = string.IsNullOrWhiteSpace(r.Group) ? null : r.Group.Trim();
        issue.CategoryId = r.CategoryId;
        issue.PriorityId = r.PriorityId;
        issue.SortOrder = r.SortOrder;
        issue.IsActive = r.IsActive;
        issue.SearchText = SearchTextOf(issue);
    }

    public static string SearchTextOf(CommonIssue i) =>
        ArabicText.Normalize(string.Join("\n", i.Title, i.Group, i.Solution, i.Verification));

    private async Task EnsurePriorityAsync(Guid? priorityId, CancellationToken ct)
    {
        if (priorityId is not null && !await db.Priorities.AnyAsync(p => p.Id == priorityId, ct))
            throw RequestValidationException.For("priorityId", "الأولوية غير موجودة.");
    }

    private async Task EnsureCategoryAsync(Guid? categoryId, CancellationToken ct)
    {
        if (categoryId is not null && !await db.Categories.AnyAsync(c => c.Id == categoryId, ct))
            throw RequestValidationException.For("categoryId", "التصنيف غير موجود.");
    }
}
