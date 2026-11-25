using ServiceDesk.Domain.Enums;

namespace ServiceDesk.Domain.Constants;

/// <summary>
/// Codes of the roles the system creates (stored in roles.name). Only <see cref="SuperAdmin"/> is special in the checks:
/// it holds every permission. The other roles are a name, a rank, a default data scope and permissions:
/// <list type="bullet">
/// <item><b>Fixed</b> roles (<see cref="Fixed"/>) get their permissions from <see cref="RoleCatalog"/> on every start;
/// nobody edits them and their holders get no per-user grants or denials.</item>
/// <item><b>Customizable</b> roles (the unit roles and any role the system admin adds) get their permissions from the
/// system admin, per role and per user.</item>
/// </list>
/// </summary>
public static class SystemRoles
{
    /// <summary>
    /// مدير النظام: every permission. The first (protected) account can't be restricted; a system admin may add other
    /// system admins with the same permissions or fewer (per-user denials).
    /// </summary>
    public const string SuperAdmin = "SuperAdmin";

    /// <summary>المدير العام: sees every page and report, changes nothing. One account only.</summary>
    public const string GeneralManager = "GeneralManager";

    /// <summary>مدير المركز: runs the whole center, except users, roles and permissions.</summary>
    public const string CenterManager = "CenterManager";

    /// <summary>مسؤول الوحدة: leads one unit; permissions given by the system admin.</summary>
    public const string UnitManager = "UnitManager";

    /// <summary>المستخدم التقني: works the unit's tickets; permissions given by the system admin.</summary>
    public const string TechnicalUser = "TechnicalUser";

    /// <summary>المستفيد: opens tickets and follows their own, nothing else.</summary>
    public const string NormalUser = "NormalUser";

    /// <summary>The structure's roles: they can't be deleted and their rank doesn't move.</summary>
    public static readonly IReadOnlyList<string> Core = [SuperAdmin, GeneralManager, CenterManager, UnitManager, TechnicalUser, NormalUser];

    /// <summary>Roles whose permissions are set by the code (re-applied on every start) and can't be customized.</summary>
    public static readonly IReadOnlyList<string> Fixed = [GeneralManager, CenterManager, NormalUser];

    /// <summary>Roles held by one account at most.</summary>
    public static readonly IReadOnlyList<string> Single = [GeneralManager];

    public static bool IsFixed(string? code) => code is not null && Fixed.Contains(code);

    /// <summary>Roles that work inside one unit: their holders must belong to a unit.</summary>
    public static readonly IReadOnlyList<string> UnitBound = [UnitManager, TechnicalUser];

    public const int SuperAdminRank = 100;
}

/// <summary>Seed definition of a role. Fixed roles are re-synced on every start; the others only once.</summary>
public sealed record RoleDefinition(
    string Code, string DisplayName, string Description, int Rank, DataScope Scope, bool IsSystem,
    IReadOnlyList<string> DefaultPermissions);

public static class RoleCatalog
{
    /// <summary>The beneficiary: open a ticket and follow their own tickets.</summary>
    private static readonly string[] Portal = [Permissions.MyTickets.Create, Permissions.MyTickets.View];

    /// <summary>Starting point for the unit staff (the system admin adjusts it per role or per user).</summary>
    private static readonly string[] UnitWork =
    [
        .. Portal, Permissions.Kb.View,
        Permissions.Tickets.View, Permissions.Tickets.CreateOnBehalf, Permissions.Tickets.Work, Permissions.Tickets.Assign,
        Permissions.Tickets.Escalate, Permissions.Tickets.MarkDuplicate,
        Permissions.FieldVisits.View, Permissions.FieldVisits.Schedule,
        Permissions.Shifts.View, Permissions.Handovers.View, Permissions.Handovers.Submit, Permissions.Handovers.Receive,
        Permissions.Kb.Author,
    ];

    /// <summary>Everything that only reads: every page and report, no action.</summary>
    private static readonly string[] ViewEverything =
    [
        .. PermissionCatalog.All.Select(p => p.Code).Where(c => c.EndsWith(".View", StringComparison.Ordinal) && !c.StartsWith("MyTickets.", StringComparison.Ordinal)),
        Permissions.Reports.Dashboard, Permissions.Reports.Export,
    ];

    /// <summary>The whole center except users, roles and permissions (those stay with the system admin).</summary>
    private static readonly string[] CenterEverything =
    [
        .. PermissionCatalog.All.Select(p => p.Code).Where(c =>
            !c.StartsWith("Users.", StringComparison.Ordinal) && !c.StartsWith("Roles.", StringComparison.Ordinal)
            && !c.StartsWith("Permissions.", StringComparison.Ordinal)),
    ];

    public static readonly IReadOnlyList<RoleDefinition> All =
    [
        new(SystemRoles.SuperAdmin, "مدير النظام", "كل الصلاحيات، ويخصّص صلاحيات الأدوار والمستخدمين.",
            SystemRoles.SuperAdminRank, DataScope.All, true,
            // The checks never consult it (it holds everything); these are the alerts it subscribes to.
            [Permissions.Alerts.Registrations]),

        new(SystemRoles.GeneralManager, "المدير العام", "مشاهدة كل صفحات النظام وتقاريره دون أي تعديل.",
            90, DataScope.All, true, ViewEverything),

        new(SystemRoles.CenterManager, "مدير المركز", "يدير المركز بالكامل عدا المستخدمين والأدوار (صلاحيات ثابتة).",
            50, DataScope.Center, true, CenterEverything),

        new(SystemRoles.UnitManager, "مسؤول الوحدة", "يتابع بلاغات وحدته وموظفيها؛ صلاحياته يحددها مدير النظام.",
            20, DataScope.Unit, true,
            [
                .. UnitWork,
                Permissions.Tickets.Oversee, Permissions.Tickets.ChangePriority, Permissions.Violations.View,
                Permissions.FieldVisits.Manage, Permissions.Handovers.Approve, Permissions.Users.View,
            ]),

        new(SystemRoles.TechnicalUser, "المستخدم التقني", "يستلم البلاغات ويعالجها ضمن وحدته؛ صلاحياته يحددها مدير النظام.",
            10, DataScope.Unit, true, UnitWork),

        new(SystemRoles.NormalUser, "مستفيد", "يقدّم البلاغ ويتابع بلاغاته فقط.",
            0, DataScope.Own, true, Portal),
    ];

    public static RoleDefinition? Find(string code) => All.FirstOrDefault(r => r.Code == code);
}

/// <summary>The three units of the center (seeded; their names can be edited).</summary>
public static class CenterUnits
{
    public static readonly IReadOnlyList<string> Names = ["الكور", "الفني", "التقني"];

    /// <summary>Every new ticket lands here first (setting Tickets.IntakeUnitId points at it).</summary>
    public const string Intake = "التقني";
}
