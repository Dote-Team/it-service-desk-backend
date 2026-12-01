using ServiceDesk.Domain.Common;

namespace ServiceDesk.Domain.Entities;

/// <summary>
/// Table "common_issues" (المشاكل الشائعة): frequent, well-known problems with their tested solution. A requester picks one
/// when opening a ticket (the ticket keeps the link), and the technician sees the solution and how to verify it.
/// </summary>
public class CommonIssue : Entity, IHasTimestamps
{
    public string Title { get; set; } = default!;

    /// <summary>What the technician does (الحل).</summary>
    public string Solution { get; set; } = default!;

    /// <summary>How to confirm it worked (التحقق).</summary>
    public string? Verification { get; set; }

    /// <summary>The device or area it belongs to, for grouping in the picker (e.g. "السويتش").</summary>
    public string? Group { get; set; }

    /// <summary>Category given to a ticket opened from this issue (routes it to the category's unit).</summary>
    public Guid? CategoryId { get; set; }
    public Category? Category { get; set; }

    /// <summary>"المستوى المعتاد" of a ticket opened with this issue (its wording can still raise or lower it).</summary>
    public Guid? PriorityId { get; set; }
    public Priority? Priority { get; set; }

    public int SortOrder { get; set; }
    public bool IsActive { get; set; } = true;

    /// <summary>Normalized Arabic text of title, group, solution and verification, for search.</summary>
    public string SearchText { get; set; } = "";

    public DateTime CreatedAt { get; set; }
    public DateTime? UpdatedAt { get; set; }
}
