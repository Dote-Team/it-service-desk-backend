using ServiceDesk.Domain.Enums;

namespace ServiceDesk.Domain.Constants;

/// <summary>
/// Codes of the roles the system creates (stored in roles.name). <see cref="GeneralManager"/> and <see cref="SuperAdmin"/>
/// are special in the checks: they hold every permission. The other roles are a name, a rank, a default data scope and permissions:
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

    /// <summary>
    /// المدير العام: absolute authority over the whole system, above the system admins. Fixed by the code (no denial, no
    /// catalog switch restricts it), one account created by the system, and invisible: neither the account nor the role
    /// shows to anyone else anywhere (his name reads «الإدارة»).
    /// </summary>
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
    /// <summary>Kb.View: the common problems and their solutions shown before (and while) opening a ticket.</summary>
    private static readonly string[] Portal = [Permissions.MyTickets.Create, Permissions.MyTickets.View, Permissions.Kb.View];

    /// <summary>Starting point for the unit staff (the system admin adjusts it per role or per user).</summary>
    private static readonly string[] UnitWork =
    [
        .. Portal,
        Permissions.Tickets.View, Permissions.Tickets.CreateOnBehalf, Permissions.Tickets.Work, Permissions.Tickets.Assign,
        Permissions.Tickets.Escalate, Permissions.Tickets.MarkDuplicate,
        Permissions.FieldVisits.View, Permissions.FieldVisits.Schedule,
        Permissions.Shifts.View, Permissions.Handovers.View, Permissions.Handovers.Submit, Permissions.Handovers.Receive,
        Permissions.Kb.Author,
    ];

    /// <summary>Every permission (the checks don't consult it for the general manager: he holds everything).</summary>
    private static readonly string[] Everything = [.. PermissionCatalog.All.Select(p => p.Code)];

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

        new(SystemRoles.GeneralManager, "المدير العام", "صلاحية مطلقة على كل النظام؛ ثابتة ومخفية.",
            90, DataScope.All, true, Everything),

        new(SystemRoles.CenterManager, "مدير المركز", "يدير المركز بالكامل عدا المستخدمين والأدوار (صلاحيات ثابتة).",
            50, DataScope.Center, true, CenterEverything),

        new(SystemRoles.UnitManager, "مسؤول الوحدة", "يتابع بلاغات وحدته وموظفيها؛ صلاحياته يحددها مدير النظام.",
            20, DataScope.Unit, true,
            [
                .. UnitWork,
                Permissions.Tickets.Oversee, Permissions.Tickets.ChangePriority, Permissions.Violations.View, Permissions.SlaExtensions.View,
                Permissions.FieldVisits.Manage, Permissions.Handovers.Approve, Permissions.Users.View,
            ]),

        new(SystemRoles.TechnicalUser, "المستخدم التقني", "يستلم البلاغات ويعالجها ضمن وحدته؛ صلاحياته يحددها مدير النظام.",
            10, DataScope.Unit, true, UnitWork),

        new(SystemRoles.NormalUser, "مستفيد", "يقدّم البلاغ ويتابع بلاغاته، ويتصفح المشاكل الشائعة وحلولها.",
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
