namespace ServiceDesk.Api.Infrastructure.Activity;

/// <summary>
/// What each API operation means for "سجل النشاط": its area (category code), an Arabic description, and the kind of
/// record its {id} points to. Keyed by "Controller.Action" (controller name without the "Controller" suffix).
/// </summary>
public static class ActivityCatalog
{
    public sealed record Entry(string Category, string Description, string? EntityType = null, bool Skip = false);

    /// <summary>Categories whose rows are about accounts and access (shown only to whoever manages users or roles).</summary>
    public static readonly IReadOnlySet<string> AccountCategories = new HashSet<string> { "Users", "Access", "Auth" };

    private static Entry E(string category, string description, string? entity = null) => new(category, description, entity);

    /// <summary>Automatic background calls (polling, token renewal, reference lists loaded by every screen): not user actions.</summary>
    private static Entry Noise(string category, string description) => new(category, description, Skip: true);

    private static readonly Dictionary<string, Entry> Map = new(StringComparer.Ordinal)
    {
        // Sign-in and own account
        ["Auth.Login"] = E("Auth", "تسجيل الدخول"),
        ["Auth.Refresh"] = Noise("Auth", "تجديد الجلسة"),
        ["Auth.Logout"] = E("Auth", "تسجيل الخروج"),
        ["Auth.LogoutAll"] = E("Auth", "تسجيل الخروج من كل الأجهزة"),
        ["Auth.Register"] = E("Auth", "طلب تسجيل حساب مستفيد"),
        ["Auth.Me"] = Noise("Auth", "بيانات الحساب"),
        ["Auth.ChangePassword"] = E("Auth", "تغيير كلمة المرور"),

        // Users, registrations, roles and permissions
        ["Users.Get"] = E("Users", "عرض قائمة المستخدمين"),
        ["Users.GetById"] = E("Users", "عرض مستخدم", "User"),
        ["Users.Create"] = E("Users", "إنشاء مستخدم", "User"),
        ["Users.Update"] = E("Users", "تعديل مستخدم", "User"),
        ["Users.ResetPassword"] = E("Users", "إعادة تعيين كلمة مرور مستخدم", "User"),
        ["Users.Unlock"] = E("Users", "فك قفل مستخدم", "User"),
        ["Users.Enable"] = E("Users", "تفعيل حساب", "User"),
        ["Users.Disable"] = E("Users", "إيقاف حساب", "User"),
        ["Users.GetPermissions"] = E("Access", "عرض صلاحيات مستخدم", "User"),
        ["Users.SetPermissions"] = E("Access", "تعديل صلاحيات مستخدم", "User"),
        ["Registrations.Get"] = E("Users", "عرض طلبات التسجيل"),
        ["Registrations.Approve"] = E("Users", "اعتماد طلب تسجيل", "User"),
        ["Registrations.Reject"] = E("Users", "رفض طلب تسجيل", "User"),
        ["Requesters.Get"] = E("Users", "عرض قائمة المستفيدين"),
        ["AdminRoles.Get"] = E("Access", "عرض الأدوار"),
        ["AdminRoles.GetById"] = E("Access", "عرض دور", "Role"),
        ["AdminRoles.Create"] = E("Access", "إنشاء دور", "Role"),
        ["AdminRoles.Update"] = E("Access", "تعديل دور", "Role"),
        ["AdminRoles.Delete"] = E("Access", "حذف دور", "Role"),
        ["AdminRoles.SetPermissions"] = E("Access", "تعديل صلاحيات دور", "Role"),
        ["AdminPermissions.Get"] = E("Access", "عرض كتالوج الصلاحيات"),
        ["AdminPermissions.Matrix"] = E("Access", "عرض مصفوفة الصلاحيات"),
        ["AdminPermissions.Update"] = E("Access", "تعديل صلاحية", "Permission"),
        ["Roles.Get"] = Noise("Access", "قائمة الأدوار"),

        // Tickets (support team)
        ["Tickets.Board"] = E("Tickets", "عرض لوحة البلاغات"),
        ["Tickets.Counts"] = Noise("Tickets", "عدادات اللوحة"),
        ["Tickets.Get"] = E("Tickets", "فتح تذكرة", "Ticket"),
        ["Tickets.CreateOnBehalf"] = E("Tickets", "تسجيل بلاغ نيابة عن مستفيد", "Ticket"),
        ["Tickets.Suggestions"] = E("Tickets", "عرض الاقتراحات الذكية لتذكرة", "Ticket"),
        ["Tickets.AcceptSuggestion"] = E("Tickets", "قبول اقتراح ذكي", "Ticket"),
        ["Tickets.RejectSuggestion"] = E("Tickets", "رفض اقتراح ذكي", "Ticket"),
        ["Tickets.Take"] = E("Tickets", "استلام تذكرة", "Ticket"),
        ["Tickets.Assign"] = E("Tickets", "توجيه / إسناد تذكرة", "Ticket"),
        ["Tickets.AddUpdate"] = E("Tickets", "إضافة تحديث على تذكرة", "Ticket"),
        ["Tickets.ChangeStatus"] = E("Tickets", "تغيير حالة تذكرة", "Ticket"),
        ["Tickets.Classify"] = E("Tickets", "تصنيف تذكرة / تغيير مستواها", "Ticket"),
        ["Tickets.Resolve"] = E("Tickets", "تسجيل حل تذكرة", "Ticket"),
        ["Tickets.Extend"] = E("Tickets", "تمديد وقت حل تذكرة", "Ticket"),
        ["Tickets.Escalate"] = E("Tickets", "تصعيد تذكرة", "Ticket"),
        ["Tickets.Escalations"] = E("Tickets", "عرض تصعيدات تذكرة", "Ticket"),
        ["Tickets.ScheduleVisit"] = E("FieldVisits", "جدولة زيارة ميدانية", "Ticket"),
        ["Tickets.MarkDuplicate"] = E("Tickets", "تعليم تذكرة مكررة", "Ticket"),
        ["Tickets.Upload"] = E("Tickets", "رفع مرفق على تذكرة", "Ticket"),
        ["Tickets.Download"] = E("Tickets", "تنزيل مرفق تذكرة", "Ticket"),

        // Tickets (beneficiary)
        ["MyTickets.List"] = E("MyTickets", "عرض بلاغاتي"),
        ["MyTickets.Summary"] = Noise("MyTickets", "ملخص بلاغاتي"),
        ["MyTickets.Get"] = E("MyTickets", "فتح بلاغي", "Ticket"),
        ["MyTickets.Create"] = E("MyTickets", "تقديم بلاغ", "Ticket"),
        ["MyTickets.AddNote"] = E("MyTickets", "إضافة ملاحظة على بلاغي", "Ticket"),
        ["MyTickets.Confirm"] = E("MyTickets", "تأكيد حل البلاغ", "Ticket"),
        ["MyTickets.Reject"] = E("MyTickets", "رفض حل البلاغ (ما زالت المشكلة)", "Ticket"),
        ["MyTickets.Rate"] = E("MyTickets", "تقييم البلاغ", "Ticket"),
        ["MyTickets.Upload"] = E("MyTickets", "رفع مرفق على بلاغي", "Ticket"),
        ["MyTickets.Download"] = E("MyTickets", "تنزيل مرفق من بلاغي", "Ticket"),

        // Extensions and violations
        ["SlaExtensions.List"] = E("Extensions", "عرض تمديدات وقت الحل"),
        ["SlaExtensions.Summary"] = E("Extensions", "عرض ملخص التمديدات"),
        ["Violations.List"] = E("Violations", "عرض مخالفات الاستلام"),
        ["Violations.Summary"] = E("Violations", "عرض ملخص المخالفات"),

        // Field visits
        ["FieldVisits.Get"] = E("FieldVisits", "عرض الزيارات الميدانية"),
        ["FieldVisits.GetById"] = E("FieldVisits", "عرض زيارة ميدانية", "FieldVisit"),
        ["FieldVisits.Reschedule"] = E("FieldVisits", "إعادة جدولة زيارة", "FieldVisit"),
        ["FieldVisits.OnTheWay"] = E("FieldVisits", "الفني في الطريق للزيارة", "FieldVisit"),
        ["FieldVisits.Start"] = E("FieldVisits", "بدء زيارة ميدانية", "FieldVisit"),
        ["FieldVisits.Complete"] = E("FieldVisits", "إنجاز زيارة ميدانية", "FieldVisit"),
        ["FieldVisits.Cancel"] = E("FieldVisits", "إلغاء زيارة ميدانية", "FieldVisit"),

        // Shifts and handovers
        ["Shifts.Get"] = Noise("Shifts", "قائمة الورديات"),
        ["Shifts.Current"] = Noise("Shifts", "الوردية الحالية"),
        ["Shifts.Day"] = E("Shifts", "عرض ورديات يوم"),
        ["Shifts.Schedule"] = E("Shifts", "عرض جدول الورديات"),
        ["Shifts.Staff"] = E("Shifts", "عرض موظفي الورديات"),
        ["Shifts.SetMembers"] = E("Shifts", "تعديل أعضاء وردية"),
        ["Shifts.CallStandby"] = E("Shifts", "استدعاء الاحتياط"),
        ["Shifts.SetSupervisor"] = E("Shifts", "تعيين مشرف وردية"),
        ["Shifts.SupervisorHistory"] = E("Shifts", "عرض سجل مشرفي الورديات"),
        ["Handovers.Draft"] = E("Handovers", "فتح مسودة التسليم"),
        ["Handovers.Submit"] = E("Handovers", "تقديم تسليم الوردية", "Handover"),
        ["Handovers.List"] = E("Handovers", "عرض التسليمات"),
        ["Handovers.Get"] = E("Handovers", "عرض تسليم", "Handover"),
        ["Handovers.Receive"] = E("Handovers", "استلام تسليم الوردية", "Handover"),
        ["Handovers.Approve"] = E("Handovers", "اعتماد تسليم الوردية", "Handover"),
        ["Handovers.Report"] = E("Handovers", "عرض تقرير نهاية الوردية", "Handover"),

        // Knowledge base and ratings
        ["Knowledge.Ask"] = E("Knowledge", "سؤال المساعد الذكي"),
        ["Knowledge.AnswerResolved"] = E("Knowledge", "إجابة المساعد حلّت المشكلة"),
        ["Knowledge.AnswerNotHelpful"] = E("Knowledge", "إجابة المساعد لم تفد"),
        ["Knowledge.Search"] = E("Knowledge", "بحث في قاعدة المعرفة"),
        ["Knowledge.Popular"] = Noise("Knowledge", "المقالات الأكثر قراءة"),
        ["Knowledge.Categories"] = Noise("Knowledge", "أقسام قاعدة المعرفة"),
        ["Knowledge.Suggest"] = Noise("Knowledge", "اقتراح مقالات أثناء الكتابة"),
        ["Knowledge.Get"] = E("Knowledge", "قراءة مقالة", "KbArticle"),
        ["Knowledge.Vote"] = E("Knowledge", "تقييم مقالة", "KbArticle"),
        ["Knowledge.Manage"] = E("Knowledge", "عرض إدارة المقالات"),
        ["Knowledge.Create"] = E("Knowledge", "إنشاء مقالة", "KbArticle"),
        ["Knowledge.FromTicket"] = E("Knowledge", "تحويل تذكرة إلى مقالة", "Ticket"),
        ["Knowledge.Update"] = E("Knowledge", "تعديل مقالة", "KbArticle"),
        ["Knowledge.Submit"] = E("Knowledge", "إرسال مقالة للاعتماد", "KbArticle"),
        ["Knowledge.Approve"] = E("Knowledge", "اعتماد مقالة", "KbArticle"),
        ["Knowledge.SendBack"] = E("Knowledge", "إعادة مقالة للكاتب", "KbArticle"),
        ["Knowledge.Archive"] = E("Knowledge", "أرشفة مقالة", "KbArticle"),
        ["Ratings.Summary"] = E("Reports", "عرض ملخص التقييمات"),
        ["Ratings.List"] = E("Reports", "عرض التقييمات"),

        // Reports, dashboards, audit
        ["Dashboard.Live"] = Noise("Reports", "لوحة المتابعة الحية"),
        ["Reports.Kpis"] = E("Reports", "عرض المؤشرات"),
        ["Reports.Monthly"] = E("Reports", "عرض التقرير الشهري"),
        ["Reports.MonthlyPdf"] = E("Reports", "تنزيل التقرير الشهري PDF"),
        ["AuditLogs.Search"] = E("Audit", "عرض سجل التدقيق"),
        ["ActivityLogs.Search"] = E("Audit", "عرض سجل النشاط"),
        ["ActivityLogs.Get"] = Noise("Audit", "تفاصيل عملية"),
        ["ActivityLogs.Export"] = E("Audit", "تصدير سجل النشاط"),

        // Reference data and settings
        ["Priorities.Get"] = Noise("Lookups", "قائمة المستويات"),
        ["Priorities.Update"] = E("Lookups", "تعديل مستوى وأزمنته", "Priority"),
        ["TicketStatuses.Get"] = Noise("Lookups", "قائمة الحالات"),
        ["TicketStatuses.Update"] = E("Lookups", "تعديل حالة", "TicketStatus"),
        ["Categories.Get"] = Noise("Lookups", "قائمة التصنيفات"),
        ["Categories.Create"] = E("Lookups", "إنشاء تصنيف", "Category"),
        ["Categories.Update"] = E("Lookups", "تعديل تصنيف", "Category"),
        ["Units.Get"] = Noise("Lookups", "قائمة الوحدات"),
        ["Units.Create"] = E("Lookups", "إنشاء وحدة", "Unit"),
        ["Units.Update"] = E("Lookups", "تعديل وحدة", "Unit"),
        ["Organizations.Get"] = Noise("Lookups", "قائمة الجهات"),
        ["Organizations.GetAll"] = Noise("Lookups", "كل الجهات"),
        ["Organizations.Create"] = E("Lookups", "إنشاء جهة", "Organization"),
        ["Organizations.Update"] = E("Lookups", "تعديل جهة", "Organization"),
        ["EscalationReasons.Get"] = Noise("Lookups", "أسباب التصعيد"),
        ["EscalationReasons.Create"] = E("Lookups", "إنشاء سبب تصعيد", "EscalationReason"),
        ["EscalationReasons.Update"] = E("Lookups", "تعديل سبب تصعيد", "EscalationReason"),
        ["CommonIssues.List"] = Noise("Lookups", "قائمة المشاكل الشائعة"),
        ["CommonIssues.Get"] = E("Lookups", "عرض مشكلة شائعة", "CommonIssue"),
        ["CommonIssues.Create"] = E("Lookups", "إضافة مشكلة شائعة", "CommonIssue"),
        ["CommonIssues.Update"] = E("Lookups", "تعديل مشكلة شائعة", "CommonIssue"),
        ["Templates.Get"] = Noise("Lookups", "القوالب"),
        ["Templates.Create"] = E("Lookups", "إنشاء قالب", "Template"),
        ["Templates.Update"] = E("Lookups", "تعديل قالب", "Template"),
        ["Settings.Get"] = E("Settings", "عرض الإعدادات"),
        ["Settings.Update"] = E("Settings", "تعديل إعداد"),

        // Directories (people pickers: typed searches, loaded by forms)
        ["Directory.Requesters"] = Noise("Directory", "بحث عن مستفيد"),
        ["Directory.Agents"] = Noise("Directory", "قائمة الفنيين"),
        ["Directory.FieldTechs"] = Noise("Directory", "قائمة فنيي الزيارات"),
        ["Directory.ShiftStaff"] = Noise("Directory", "قائمة موظفي الورديات"),
        ["Directory.Users"] = Noise("Directory", "بحث عن مستخدم"),

        // Notifications (the bell polls; opening and marking are actions)
        ["Notifications.Get"] = Noise("Notifications", "قائمة الإشعارات"),
        ["Notifications.UnreadCount"] = Noise("Notifications", "عدد الإشعارات"),
        ["Notifications.Popups"] = Noise("Notifications", "الإشعارات المنبثقة"),
        ["Notifications.PopupsShown"] = Noise("Notifications", "عرض الإشعارات المنبثقة"),
        ["Notifications.MarkRead"] = E("Notifications", "قراءة إشعار"),
        ["Notifications.MarkAllRead"] = E("Notifications", "تعليم كل الإشعارات مقروءة"),
    };

    public static Entry Describe(string controller, string action, string method) =>
        Map.TryGetValue($"{controller}.{action}", out var entry)
            ? entry
            : E(controller, $"{method} {controller}/{action}");

    /// <summary>Arabic names of the categories (for exports and messages).</summary>
    public static readonly IReadOnlyDictionary<string, string> CategoryNames = new Dictionary<string, string>
    {
        ["Auth"] = "الدخول والحساب", ["Users"] = "المستخدمون", ["Access"] = "الأدوار والصلاحيات", ["Tickets"] = "البلاغات",
        ["MyTickets"] = "بلاغات المستفيد", ["Extensions"] = "تمديدات الوقت", ["Violations"] = "المخالفات",
        ["FieldVisits"] = "الزيارات الميدانية", ["Shifts"] = "الورديات", ["Handovers"] = "التسليم", ["Knowledge"] = "قاعدة المعرفة",
        ["Reports"] = "التقارير", ["Audit"] = "التدقيق", ["Lookups"] = "البيانات المرجعية", ["Settings"] = "الإعدادات",
        ["Directory"] = "الدليل", ["Notifications"] = "الإشعارات",
    };
}
