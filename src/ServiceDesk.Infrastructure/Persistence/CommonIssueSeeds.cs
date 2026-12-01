namespace ServiceDesk.Infrastructure.Persistence;

/// <summary>The center's list of frequent, well-known problems (المشاكل الشائعة), seeded once by title.</summary>
internal static class CommonIssueSeeds
{
    public sealed record Seed(string Group, string Category, string Title, string Solution, string Verification);

    /// <summary>"المستوى المعتاد" by title (slide 9): a switch fault that cuts many users off is P1; one port or a degraded
    /// but working switch is P2/P3. Filled in only while empty: admins' edits stay.</summary>
    public static readonly IReadOnlyDictionary<string, string> TypicalLevels = new Dictionary<string, string>
    {
        ["توقف منفذ السويتش عن إعطاء طاقة (PoE Failure)"] = "P2",
        ["حدوث حلقة في الشبكة (Switching Loop / Broadcast Storm)"] = "P1",
        ["بطء شديد في نقل البيانات على منفذ معين (Port Speed/Duplex Mismatch)"] = "P3",
        ["امتلاء جدول الـ MAC Address Table في السويتش"] = "P2",
        ["توقف السويتش عن الاستجابة تماماً (Switch Freeze / Hang)"] = "P1",
        ["خطأ في إعدادات الـ VLAN على منفذ الوصول"] = "P2",
        ["توقف النظام أو تعطل البرمجية الثابتة (Firmware Crash)"] = "P1",
        ["امتلاء ذاكرة التخزين المؤقت (Buffer Overflow) في السويتش"] = "P3",
        ["توقف بروتوكول الربط الشجري وحظر منفذ رئيسي (STP Blocked Port غير متوقع)"] = "P1",
        ["أعطال في كروت التوسعة أو منافذ الربط (Line Cards / Expansion Modules)"] = "P1",
        ["فقدان إعدادات السويتش بعد انقطاع الكهرباء (Config Loss)"] = "P1",
        ["مشكلة في تفعيل حزم البيانات الكبيرة (Jumbo Frames Mismatch)"] = "P3",
        ["أعطال في مراوح التبريد الداخلية للسويتش"] = "P3",
        ["مشكلة في وحدات الطاقة المزدوجة (Redundant Power Supply Failure)"] = "P3",
    };

    private const string Switch = "السويتش";
    private const string Network = "الشبكة والإنترنت";

    public static readonly IReadOnlyList<Seed> All =
    [
        new(Switch, Network, "توقف منفذ السويتش عن إعطاء طاقة (PoE Failure)",
            "فحص إعدادات الـ PoE في واجهة السويتش وإعادة تشغيل المنفذ (Shutdown ثم No Shutdown).",
            "عودة تشغيل الجهاز المرتبط (مثل كاميرات المراقبة أو نقاط الوصول) وإضاءة مؤشر الطاقة."),
        new(Switch, Network, "حدوث حلقة في الشبكة (Switching Loop / Broadcast Storm)",
            "فحص استخدام المعالج والذاكرة في السويتش وتفعيل بروتوكول حماية الـ Loop (مثل Loop Protect أو STP).",
            "انخفاض ضغط الشبكة واستجابة الأجهزة للـ Ping بشكل طبيعي دون فقدان حزم."),
        new(Switch, Network, "بطء شديد في نقل البيانات على منفذ معين (Port Speed/Duplex Mismatch)",
            "مراجعة إعدادات السرعة ونمط الازدواج ومطابقتها بين السويتش والجهاز المتصل (ضبطها يدويّاً بدل Auto-negotiation عند اللزوم).",
            "استقرار سرعة نقل البيانات وعدم حدوث تزايد في أخطاء الـ CRC والـ Frame Errors."),
        new(Switch, Network, "امتلاء جدول الـ MAC Address Table في السويتش",
            "مسح الجدول المؤقت (Clear MAC Address Table) أو فحص الأجهزة المتصلة وتحديد مصدر تدفق البيانات الوهمية.",
            "استجابة السويتش السريعة لطلبات التوجيه وعدم تجاوزه الحد الأقصى للجدول."),
        new(Switch, Network, "توقف السويتش عن الاستجابة تماماً (Switch Freeze / Hang)",
            "إعادة تشغيل السويتش بشكل آمن (Reboot) عبر وحدة الإدارة بعد التأكد من حفظ الإعدادات الأخيرة.",
            "عودة وصول الإدارة عبر الشبكة (Ping) وإمكانية تسجيل الدخول إليه."),
        new(Switch, Network, "خطأ في إعدادات الـ VLAN على منفذ الوصول",
            "مراجعة رقم الـ VLAN المخصص للمنفذ وتعديل الإعدادات لتتوافق مع شبكة العميل.",
            "انتقال الجهاز إلى الشبكة الفرعية (Subnet) الصحيحة وقدرته على الوصول للخوادم."),
        new(Switch, Network, "توقف النظام أو تعطل البرمجية الثابتة (Firmware Crash)",
            "إعادة تثبيت إصدار مستقر من النظام (Firmware) أو استرجاع النسخة الاحتياطية للإعدادات.",
            "استقرار عمل السويتش وعدم تعرضه لإعادة تشغيل تلقائي مفاجئ."),
        new(Switch, Network, "امتلاء ذاكرة التخزين المؤقت (Buffer Overflow) في السويتش",
            "إعادة ضبط المنفذ المتأثر أو إعادة تشغيل السويتش لتفريغ الذاكرة المؤقتة.",
            "اختفاء أخطاء فقدان الحزم (Drops) في واجهة مراقبة الأداء."),
        new(Switch, Network, "توقف بروتوكول الربط الشجري وحظر منفذ رئيسي (STP Blocked Port غير متوقع)",
            "فحص حالة الـ Root Bridge وتعديل أولوية السويتشات (Priority) لضمان المسار الصحيح.",
            "تحول المنفذ المطلوب إلى الحالة النشطة (Forwarding) في مسار البيانات الأساسي."),
        new(Switch, Network, "أعطال في كروت التوسعة أو منافذ الربط (Line Cards / Expansion Modules)",
            "فحص حالة الكارت من واجهة السويتش وإعادة تثبيته ميكانيكياً في مكانه.",
            "إضاءة مؤشرات الكارت وقراءته بنجاح من النظام دون رسائل خطأ."),
        new(Switch, Network, "فقدان إعدادات السويتش بعد انقطاع الكهرباء (Config Loss)",
            "استعادة آخر نسخة احتياطية محفوظة للإعدادات (Startup Config) وتفعيل الحفظ التلقائي.",
            "عودة جميع الخدمات وتكوينات الشبكة للعمل كما كانت قبل الانقطاع."),
        new(Switch, Network, "مشكلة في تفعيل حزم البيانات الكبيرة (Jumbo Frames Mismatch)",
            "مطابقة حجم الـ MTU والحزم بين السويتش والأجهزة المرتبطة (مثل خوادم التخزين NAS).",
            "ارتفاع سرعة نقل الملفات الكبيرة دون حدوث تجزئة (Fragmentation) أو أخطاء."),
        new(Switch, Network, "أعطال في مراوح التبريد الداخلية للسويتش",
            "تنظيف المراوح من الأتربة أو استبدال التالف منها لمنع ارتفاع حرارة المعالج.",
            "انخفاض صوت الضجيج وعودة درجة حرارة المعالج واللوحة للمعدلات الطبيعية."),
        new(Switch, Network, "مشكلة في وحدات الطاقة المزدوجة (Redundant Power Supply Failure)",
            "فحص وحدتي الـ Power Supply والتأكد من توصيلهما بمصادر كهرباء مختلفة وسليمة.",
            "إضاءة مؤشرات الطاقة الخضراء لكلتا الوحدتين على لوحة السويتش الأمامية."),
    ];
}
