namespace ServiceDesk.Domain.Constants;

/// <summary>Stable codes for rows in ticket_statuses (labels are editable, codes are not).</summary>
public static class TicketStatusCodes
{
    public const string New = "New";
    public const string InProgress = "InProgress";
    public const string Transferred = "Transferred";
    public const string FieldVisit = "FieldVisit";
    public const string PendingRequester = "PendingRequester";
    public const string AwaitingConfirmation = "AwaitingConfirmation";
    public const string Closed = "Closed";
    public const string Cancelled = "Cancelled";
}

public static class SettingKeys
{
    public const string Tier1MaxMinutes = "Sla.Tier1MaxMinutes";
    public const string SlaWarningPercent = "Sla.WarningPercent";
    public const string AutoCloseAfterDays = "Tickets.AutoCloseAfterDays";
    public const string StaleAfterMinutes = "Tickets.StaleAfterMinutes";
    public const string StandbyCallMinutes = "Shifts.StandbyCallMinutes";
    public const string TimeZone = "System.TimeZone";

    /// <summary>The unit every new ticket lands in first (التقني); it routes tickets to the other units.</summary>
    public const string IntakeUnitId = "Tickets.IntakeUnitId";
    /// <summary>Minutes a free on-duty member has to take a new ticket before a pickup violation is raised.</summary>
    public const string PickupViolationMinutes = "Violations.PickupMinutes";
    /// <summary>The rule applies when at least this many of the unit are on the shift.</summary>
    public const string PickupViolationMinShift = "Violations.MinShiftMembers";

    /// <summary>Days the activity log (سجل النشاط) is kept before the daily maintenance deletes it.</summary>
    public const string ActivityRetentionDays = "Logs.ActivityRetentionDays";

    // KPI targets ("المؤشرات مقابل المستهدفات").
    public const string PortalShareTarget = "Kpi.PortalSharePercentTarget";
    public const string ComplianceTarget = "Kpi.CompliancePercentTarget";
    public const string FcrTarget = "Kpi.FcrPercentTarget";
    public const string SatisfactionTarget = "Kpi.SatisfactionTarget";
}
