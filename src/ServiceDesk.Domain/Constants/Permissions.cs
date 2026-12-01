namespace ServiceDesk.Domain.Constants;

/// <summary>
/// The permission codes the API checks. Each code guards real code paths, so the list itself lives here; who holds
/// which permission (roles, per-user grants and denials), their labels and whether they are active are data,
/// managed at runtime (tables permissions, role_permissions, user_permissions). New features add their codes here and
/// the seeder adds them to the catalog on start-up.
/// </summary>
public static class Permissions
{
    public static class Tickets
    {
        public const string View = "Tickets.View";
        public const string CreateOnBehalf = "Tickets.CreateOnBehalf";
        public const string Work = "Tickets.Work";
        public const string Assign = "Tickets.Assign";
        public const string Escalate = "Tickets.Escalate";
        public const string MarkDuplicate = "Tickets.MarkDuplicate";
        public const string Oversee = "Tickets.Oversee";
        public const string Cancel = "Tickets.Cancel";
        /// <summary>Change the level (priority) the AI model set: the unit manager's call.</summary>
        public const string ChangePriority = "Tickets.ChangePriority";
    }

    public static class MyTickets
    {
        public const string Create = "MyTickets.Create";
        public const string View = "MyTickets.View";
    }

    public static class FieldVisits
    {
        public const string View = "FieldVisits.View";
        public const string Schedule = "FieldVisits.Schedule";
        public const string Perform = "FieldVisits.Perform";
        public const string Manage = "FieldVisits.Manage";
    }

    public static class Shifts
    {
        public const string View = "Shifts.View";
        public const string ManageSchedule = "Shifts.ManageSchedule";
        public const string AssignSupervisor = "Shifts.AssignSupervisor";
        public const string CallStandby = "Shifts.CallStandby";
    }

    public static class Handovers
    {
        public const string View = "Handovers.View";
        public const string Submit = "Handovers.Submit";
        public const string Receive = "Handovers.Receive";
        public const string Approve = "Handovers.Approve";
    }

    public static class Kb
    {
        public const string View = "Kb.View";
        public const string Author = "Kb.Author";
        public const string Approve = "Kb.Approve";
    }

    public static class Templates { public const string Manage = "Templates.Manage"; }
    public static class Ratings { public const string View = "Ratings.View"; }

    public static class Reports
    {
        public const string Dashboard = "Reports.Dashboard";
        public const string View = "Reports.View";
        public const string Export = "Reports.Export";
    }

    public static class AuditLogs { public const string View = "AuditLogs.View"; }
    public static class ActivityLogs { public const string View = "ActivityLogs.View"; }
    public static class Violations { public const string View = "Violations.View"; }
    public static class SlaExtensions { public const string View = "SlaExtensions.View"; }

    public static class Users
    {
        public const string View = "Users.View";
        public const string Create = "Users.Create";
        public const string Edit = "Users.Edit";
        public const string Disable = "Users.Disable";
        public const string ResetPassword = "Users.ResetPassword";
        public const string Unlock = "Users.Unlock";
        /// <summary>Give a role other than the normal user (always below the actor's own rank).</summary>
        public const string AssignRoles = "Users.AssignRoles";
        /// <summary>Per-user grants/denials and data scope.</summary>
        public const string ManagePermissions = "Users.ManagePermissions";
    }

    public static class Registrations
    {
        public const string View = "Registrations.View";
        public const string Approve = "Registrations.Approve";
    }

    public static class Roles
    {
        public const string View = "Roles.View";
        public const string Create = "Roles.Create";
        public const string Edit = "Roles.Edit";
        public const string Delete = "Roles.Delete";
    }

    public static class PermissionCatalog
    {
        public const string View = "Permissions.View";
        public const string Manage = "Permissions.Manage";
    }

    public static class Lookups
    {
        public const string Units = "Units.Manage";
        public const string Organizations = "Organizations.Manage";
        public const string CommonIssues = "CommonIssues.Manage";
        public const string Categories = "Categories.Manage";
        public const string Priorities = "Priorities.Manage";
        public const string TicketStatuses = "TicketStatuses.Manage";
        public const string EscalationReasons = "EscalationReasons.Manage";
    }

    public static class Units { public const string Manage = Lookups.Units; }
    public static class Settings { public const string Manage = "Settings.Manage"; }

    /// <summary>Notification subscriptions: who is told about what (no endpoint is opened by them).</summary>
    public static class Alerts
    {
        public const string Registrations = "Alerts.Registrations";
        public const string SlaEscalation = "Alerts.SlaEscalation";
        public const string CriticalTickets = "Alerts.CriticalTickets";
        public const string LowRatings = "Alerts.LowRatings";
        public const string KbApproval = "Alerts.KbApproval";
    }
}

/// <param name="Sensitive">Only the super admin may grant it (to a role or a user).</param>
public sealed record PermissionDefinition(string Code, string Module, string Name, string Description, bool Sensitive = false);

/// <summary>Every permission with its default Arabic label, grouped by module for the permission matrix.</summary>
public static class PermissionCatalog
{
    public static readonly IReadOnlyList<PermissionDefinition> All =
    [
        new(Permissions.Tickets.View, "البلاغات", "عرض لوحة البلاغات وتفاصيلها", "لوحة البلاغات وعداداتها وتفاصيل البلاغ وسجل تصعيداته، ضمن نطاق البيانات."),
        new(Permissions.Tickets.CreateOnBehalf, "البلاغات", "فتح بلاغ نيابة عن متصل", "تسجيل بلاغ هاتفي باسم مستفيد."),
        new(Permissions.Tickets.Work, "البلاغات", "معالجة البلاغات", "الاستلام والرد والملاحظات وتغيير الحالة والتصنيف والحل والمرفقات واقتراحات الذكاء."),
        new(Permissions.Tickets.Assign, "البلاغات", "تحويل التنفيذ", "تحويل تنفيذ البلاغ إلى فني أو فريق."),
        new(Permissions.Tickets.Escalate, "البلاغات", "تصعيد البلاغات", "تصعيد البلاغ إلى شخص أو فريق."),
        new(Permissions.Tickets.MarkDuplicate, "البلاغات", "تعليم كمكرر", "دمج البلاغ المكرر بالأصل."),
        new(Permissions.Tickets.Oversee, "البلاغات", "الإشراف على البلاغات", "التصرف في أي بلاغ ضمن النطاق وإن لم يكن مالكه أو منفّذه."),
        new(Permissions.Tickets.Cancel, "البلاغات", "إلغاء البلاغات", "تحويل البلاغ إلى ملغى."),
        new(Permissions.Tickets.ChangePriority, "البلاغات", "تغيير مستوى المشكلة", "تغيير الأولوية التي حددها النموذج الذكي (لمسؤول الوحدة)."),

        new(Permissions.MyTickets.Create, "بوابة المستفيد", "فتح بلاغ", "فتح بلاغ جديد من البوابة."),
        new(Permissions.MyTickets.View, "بوابة المستفيد", "بلاغاتي", "متابعة البلاغات التي أنشأها المستخدم: التفاصيل والردود والتأكيد والتقييم والمرفقات."),

        new(Permissions.FieldVisits.View, "الزيارات الميدانية", "عرض الزيارات", "قائمة الزيارات الميدانية وتفاصيلها."),
        new(Permissions.FieldVisits.Schedule, "الزيارات الميدانية", "جدولة زيارة", "جدولة زيارة ميدانية لبلاغ."),
        new(Permissions.FieldVisits.Perform, "الزيارات الميدانية", "تنفيذ الزيارات", "يمكن إسناد الزيارات إليه وتحديث حالتها وإكمالها."),
        new(Permissions.FieldVisits.Manage, "الزيارات الميدانية", "إدارة كل الزيارات", "إعادة جدولة أو إلغاء أو تحديث زيارة فني آخر."),

        new(Permissions.Shifts.View, "الورديات", "عرض الورديات", "الوردية الحالية وجدول الورديات ولوحة اليوم."),
        new(Permissions.Shifts.ManageSchedule, "الورديات", "إدارة جدول الورديات", "تحديد أعضاء كل وردية."),
        new(Permissions.Shifts.AssignSupervisor, "الورديات", "تعيين مشرف الوردية", "تعيين أو تغيير مشرف وردية."),
        new(Permissions.Shifts.CallStandby, "الورديات", "استدعاء الاحتياط", "استدعاء احتياطي الوردية الحالية (مشرف الوردية يملكها لورديته)."),

        new(Permissions.Handovers.View, "تسليم الورديات", "عرض التسليمات", "قائمة تسليمات الورديات وتقاريرها."),
        new(Permissions.Handovers.Submit, "تسليم الورديات", "إرسال التسليم", "إعداد تسليم الوردية وإرساله."),
        new(Permissions.Handovers.Receive, "تسليم الورديات", "استلام التسليم", "استلام وردية مسلّمة إليه."),
        new(Permissions.Handovers.Approve, "تسليم الورديات", "اعتماد أي تسليم", "اعتماد التسليمات (مشرف الوردية يعتمد تسليمات ورديته دون هذه الصلاحية)."),

        new(Permissions.Kb.View, "قاعدة المعرفة", "قراءة قاعدة المعرفة", "البحث في المقالات المنشورة ومساعد «اسأل قبل أن تفتح بلاغاً»."),
        new(Permissions.Kb.Author, "قاعدة المعرفة", "كتابة المقالات", "إنشاء المسودات وتعديلها وإرسالها للاعتماد."),
        new(Permissions.Kb.Approve, "قاعدة المعرفة", "اعتماد المقالات", "نشر المقالات أو إرجاعها أو أرشفتها."),

        new(Permissions.Templates.Manage, "القوالب", "إدارة القوالب", "إضافة قوالب الرد والتصعيد والإغلاق وتعديلها."),
        new(Permissions.Ratings.View, "التقييمات", "عرض التقييمات", "تقييمات المستفيدين وملخصها."),
        new(Permissions.Reports.Dashboard, "التقارير", "اللوحة الحية", "لوحة المؤشرات الحية."),
        new(Permissions.Reports.View, "التقارير", "عرض التقارير", "المؤشرات والتقرير الشهري."),
        new(Permissions.Reports.Export, "التقارير", "تصدير التقارير", "تنزيل التقرير الشهري PDF."),
        new(Permissions.Violations.View, "المخالفات", "عرض مخالفات الاستلام", "من كان متاحاً في الوردية ولم يستلم تذكرة جديدة خلال المهلة (ضمن نطاق وحدته)."),
        new(Permissions.SlaExtensions.View, "المخالفات", "عرض تمديدات وقت الحل", "من مدّد وقت حل تذكرة، وكم، ولماذا (ضمن نطاق وحدته)."),
        new(Permissions.AuditLogs.View, "التدقيق", "سجل التدقيق", "عرض سجل التدقيق."),
        new(Permissions.ActivityLogs.View, "التدقيق", "سجل النشاط", "كل عمليات المستخدمين داخل النظام: من، ماذا، متى، من أين، والنتيجة."),

        new(Permissions.Users.View, "المستخدمون", "عرض المستخدمين", "قائمة المستخدمين وتفاصيلهم ضمن نطاق البيانات."),
        new(Permissions.Users.Create, "المستخدمون", "إضافة مستخدم", "إنشاء حسابات المستخدمين العاديين (والأدوار الأخرى مع صلاحية منح الأدوار)."),
        new(Permissions.Users.Edit, "المستخدمون", "تعديل مستخدم", "تعديل بيانات المستخدمين الأدنى رتبة."),
        new(Permissions.Users.Disable, "المستخدمون", "تفعيل وإيقاف الحسابات", "تشغيل الحساب أو إطفاؤه (الموقوف لا يستطيع الدخول وتنتهي جلساته فوراً)."),
        new(Permissions.Users.ResetPassword, "المستخدمون", "إعادة تعيين كلمة المرور", "وضع كلمة مرور جديدة لمستخدم أدنى رتبة."),
        new(Permissions.Users.Unlock, "المستخدمون", "فك قفل الحساب", "فك القفل بعد محاولات الدخول الفاشلة."),
        new(Permissions.Users.AssignRoles, "المستخدمون", "منح الأدوار", "إعطاء مستخدم دوراً غير المستخدم العادي (أدنى من رتبة المانح دائماً).", true),
        new(Permissions.Users.ManagePermissions, "المستخدمون", "صلاحيات المستخدم المخصصة", "منح صلاحيات إضافية أو سحبها لمستخدم وتحديد نطاق بياناته.", true),

        new(Permissions.Registrations.View, "اعتماد المستفيدين", "عرض طلبات التسجيل", "طلبات تسجيل المستفيدين الخارجيين."),
        new(Permissions.Registrations.Approve, "اعتماد المستفيدين", "اعتماد أو رفض التسجيل", "تفعيل حساب المستفيد الخارجي أو رفضه."),

        new(Permissions.Roles.View, "الأدوار والصلاحيات", "عرض الأدوار", "قائمة الأدوار وصلاحياتها."),
        new(Permissions.Roles.Create, "الأدوار والصلاحيات", "إنشاء دور", "إضافة دور جديد.", true),
        new(Permissions.Roles.Edit, "الأدوار والصلاحيات", "تعديل دور", "تعديل اسم الدور ورتبته ونطاقه.", true),
        new(Permissions.Roles.Delete, "الأدوار والصلاحيات", "حذف دور", "حذف دور إضافي لا يحمله أحد.", true),
        new(Permissions.PermissionCatalog.View, "الأدوار والصلاحيات", "عرض الصلاحيات", "كتالوج الصلاحيات."),
        new(Permissions.PermissionCatalog.Manage, "الأدوار والصلاحيات", "إدارة الصلاحيات", "توزيع الصلاحيات على الأدوار وتفعيلها وتعطيلها وتسميتها.", true),

        new(Permissions.Lookups.Units, "البيانات المرجعية", "إدارة الوحدات", "إضافة الوحدات وتعديلها وتفعيلها."),
        new(Permissions.Lookups.CommonIssues, "البيانات المرجعية", "إدارة المشاكل الشائعة", "إضافة المشاكل الشائعة وحلولها وتعديلها وتفعيلها."),
        new(Permissions.Lookups.Organizations, "البيانات المرجعية", "إدارة الجهات", "إضافة الجهات الخارجية وتعديلها."),
        new(Permissions.Lookups.Categories, "البيانات المرجعية", "إدارة الفئات", "إضافة فئات البلاغات وتعديلها."),
        new(Permissions.Lookups.Priorities, "البيانات المرجعية", "إدارة الأولويات", "تعديل الأولويات وأزمنة SLA."),
        new(Permissions.Lookups.TicketStatuses, "البيانات المرجعية", "إدارة الحالات", "تعديل أسماء حالات البلاغ."),
        new(Permissions.Lookups.EscalationReasons, "البيانات المرجعية", "إدارة أسباب التصعيد", "إضافة أسباب التصعيد وتعديلها."),
        new(Permissions.Settings.Manage, "النظام", "إعدادات النظام", "تعديل إعدادات النظام.", true),

        new(Permissions.Alerts.Registrations, "التنبيهات", "تنبيه طلبات التسجيل", "يُبلَّغ بكل طلب تسجيل خارجي جديد."),
        new(Permissions.Alerts.SlaEscalation, "التنبيهات", "تنبيه تجاوز SLA", "يُبلَّغ بالتصعيد التلقائي عند تجاوز أزمنة الحل."),
        new(Permissions.Alerts.CriticalTickets, "التنبيهات", "تنبيه البلاغات الحرجة", "يُبلَّغ بالبلاغات ذات الأولوية التي تتطلب إبلاغ المدير."),
        new(Permissions.Alerts.LowRatings, "التنبيهات", "تنبيه التقييم المنخفض", "يُبلَّغ بالتقييمات 1–2 للمتابعة."),
        new(Permissions.Alerts.KbApproval, "التنبيهات", "تنبيه مقالات بانتظار الاعتماد", "يُبلَّغ بالمقالات المرسلة للاعتماد."),
    ];

    private static readonly Dictionary<string, PermissionDefinition> ByCode = All.ToDictionary(p => p.Code, StringComparer.Ordinal);

    public static bool Exists(string code) => ByCode.ContainsKey(code);
    public static PermissionDefinition? Find(string code) => ByCode.GetValueOrDefault(code);
}
