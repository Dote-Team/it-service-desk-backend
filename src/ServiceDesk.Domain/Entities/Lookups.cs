using ServiceDesk.Domain.Common;

namespace ServiceDesk.Domain.Entities;

public class Organization : Entity
{
    public string Name { get; set; } = default!;
    public string? ContactPhone { get; set; }
    public bool IsActive { get; set; } = true;
}

public class Unit : Entity
{
    public string Name { get; set; } = default!;
    public Guid? ParentId { get; set; }
    public Unit? Parent { get; set; }

    /// <summary>Specialist teams (e.g. systems, networks) that tickets can be transferred to.</summary>
    public bool IsSpecialist { get; set; }
    public string? Location { get; set; }
    public bool IsActive { get; set; } = true;
}

public class Priority : Entity
{
    /// <summary>P1..P4</summary>
    public string Code { get; set; } = default!;
    public string Name { get; set; } = default!;

    /// <summary>1 = most urgent. Used for sorting the ticket board.</summary>
    public byte Level { get; set; }
    public int FirstResponseMinutes { get; set; }
    public int ResolutionMinutes { get; set; }
    public bool NotifyManager { get; set; }
}

public class Category : Entity
{
    public string Name { get; set; } = default!;
    public Guid? ParentId { get; set; }
    public Category? Parent { get; set; }
    public Guid? DefaultPriorityId { get; set; }
    public Priority? DefaultPriority { get; set; }
    public Guid? DefaultUnitId { get; set; }
    public Unit? DefaultUnit { get; set; }
    public bool IsActive { get; set; } = true;
}

public class TicketStatus : Entity
{
    public string Code { get; set; } = default!;
    public string Name { get; set; } = default!;

    /// <summary>Label shown to the requester in the portal (may differ from the team label).</summary>
    public string RequesterLabel { get; set; } = default!;
    public int SortOrder { get; set; }
    public bool PausesSla { get; set; }
    public bool IsClosed { get; set; }
}

public class EscalationReason : Entity
{
    public string Name { get; set; } = default!;
    public bool IsActive { get; set; } = true;
}

/// <summary>Key/value settings editable by admins (SLA thresholds, auto-close days, ...).</summary>
public class SystemSetting
{
    public string Key { get; set; } = default!;
    public string Value { get; set; } = default!;
    public string? Description { get; set; }
    public Guid? UpdatedById { get; set; }
    public DateTime? UpdatedAt { get; set; }
}
