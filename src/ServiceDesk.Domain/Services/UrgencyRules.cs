using System.Text.RegularExpressions;

namespace ServiceDesk.Domain.Services;

/// <summary>A priority the wording of a ticket points to, with the phrase that triggered it.</summary>
public sealed record UrgencyCue(string PriorityCode, string Reason, string MatchedPhrase);

/// <summary>
/// "يميّز البلاغات العاجلة من صياغتها", on the proposal's own definitions (slide 9):
/// P1 a whole unit stopped or a security risk · P2 one employee stopped with no alternative · P3 a temporary workaround
/// exists · P4 requests and notes. The text is read after <see cref="IraqiDialect"/> and <see cref="ArabicText"/>
/// normalization, so dialect and spelling variants meet the phrases. What the wording doesn't settle is left to the
/// typical level of the matched problem (article / common issue). It suggests; the unit manager decides.
/// </summary>
public static class UrgencyRules
{
    // ---- What the wording says (normalized phrases; a phrase matches at a word start, after an optional و/ف/ب/ل) ----

    /// <summary>P1: a security risk.</summary>
    private static readonly string[] Security =
    [
        "مشبوه", "احتيال", "تصيد", "فيروس", "فايروس", "اختراق", "مخترق", "اخترق", "فديه", "برمجيه خبيثه", "برنامج خبيث", "تسريب",
        "مشفره", "تشفير الملفات", "فتحت الرابط", "ضغطت على الرابط", "رابط غريب", "رابط مشبوه",
        "تطلب كلمه المرور", "يطلب كلمه المرور", "طلب كلمه المرور", "شخص غريب", "دخل على حسابي", "حد دخل",
        "ادفع حتى", "ادفع لفتح", "ملفاتك مقفله", "ملفاتك مشفره", "رمز التحقق وانطيت", "اعطيتهم الرمز", "مجهول دخل",
    ];

    /// <summary>P1 with a problem: many people or a whole place affected.</summary>
    private static readonly string[] Wide =
    [
        "القسم كله", "كل القسم", "القسم كامل", "القسم بالكامل", "الطابق كله", "كل الطابق", "الشعبه كلها", "كل الشعبه",
        "البنايه كلها", "كل البنايه", "الدائره كلها", "كل الدائره", "الدائره بالكامل", "كل الغرف",
        "كل الحاسبات", "جميع الحاسبات", "كل الاجهزه", "جميع الاجهزه", "كل الموظفين", "جميع الموظفين", "كل المستخدمين",
        "جميع المستخدمين", "لاي موظف", "لاي احد", "لا احد يستطيع", "لا يوجد احد يستطيع", "ما احد يستطيع", "ما احد يقدر",
        "محد يستطيع", "محد يقدر", "ولا احد", "عند الكل", "عند الجميع",
        // Not a bare "الكل": it would match the start of "الكلمه".
        "الكل واقف", "الكل متوقف", "الكل لا", "الكل ما", "كلنا لا", "كلنا ما", "كلنا متوقفين", "اكثر من موظف", "عده موظفين", "عده اجهزه", "اكثر من جهاز", "توقف النظام", "النظام متوقف",
    ];

    /// <summary>P2: the employee can't work and has nothing else to work with.</summary>
    private static readonly string[] Blocked =
    [
        "لا استطيع العمل", "لا استطيع اشتغل", "لا استطيع اكمل", "لا استطيع انجز", "لا استطيع ادخل", "لا استطيع الدخول",
        "لا يمكنني العمل", "لا يمكنني الدخول", "لا اقدر اعمل", "متوقف عن العمل", "توقف عملي", "شغلي متوقف", "شغلي واقف",
        "عملي متوقف", "لا يوجد بديل", "بلا بديل", "ما عندي غيره", "ما عندي غيرها", "ما عندي بديل", "يوقع بدالي", "بدالي",
        "عاجل جدا", "ضروري جدا", "مستعجل", "لازم اوقع", "لازم تخلص", "لازم اخلص", "لازم انجز", "لازم اسلم", "لازم ارسل",
        "يطفي لحاله", "ينطفي لحاله", "كل شغلي", "شغلي كله", "عملي كله",
    ];

    /// <summary>With a problem, these make it a full stop ("لا يعمل أبداً").</summary>
    private static readonly string[] Total = ["ابد", "ابدا", "نهائيا", "تماما", "كليا", "بالمره"];

    /// <summary>P3: the work goes on another way, or only partly or sometimes fails.</summary>
    private static readonly string[] Workaround =
    [
        "بس يعمل", "بس تعمل", "بس يشتغل", "بس تشتغل", "بس يفتح", "بس تفتح", "الباقي شغال", "الباقي يعمل", "باقي الشاشات",
        "بس يوصل", "بس توصل", "بس يطبع", "بس تطبع", "دا اطبع", "دا اكمل", "دا اشتغل", "دا اسوي", "اطبع على طابعه", "طابعه ثانيه", "طابعه الغرفه", "جهاز ثاني", "جهاز اخر",
        "شاشه وحده", "شاشه واحده", "احيانا", "بعض الاحيان", "بين فتره", "يقطع ويرجع", "ينقطع ويرجع", "يعلق احيانا",
        "بطيء", "بطيئه", "قليلا", "وقت طويل", "وكت طويل", "تاخذ وكت", "ياخذ وكت", "مؤقتا", "حل مؤقت", "بديل مؤقت",
    ];

    /// <summary>P4 when nothing is broken: asking for something, how-to questions, suggestions, notes.</summary>
    private static readonly string[] Request =
    [
        "اريد", "احتاج", "نحتاج", "اطلب", "نطلب", "طلب", "ممكن", "استفسار", "اقتراح", "اقترح", "نقترح", "ملاحظه", "كيف", "تنصيب", "تثبيت",
        "اضافه", "اضيف", "نضيف", "تفعيل", "افعل", "نقل", "انقل", "تنقلون", "تغيير", "اغير", "حساب جديد", "موظف جديد",
        "صلاحيه على", "صلاحيه وصول", "نفتحلي", "تفتحولي",
    ];

    /// <summary>Something is broken (a request with any of these is a problem, not a request).</summary>
    private static readonly string[] Problem =
    [
        "لا يعمل", "لا تعمل", "لا يظهر", "لا تظهر", "لا يفتح", "لا تفتح", "ما يفتح", "ما تفتح", "لا استطيع", "لا يستطيع",
        "لا يتصل", "لا يرسل", "لا يستلم", "ما يستلم", "لا يسجل", "ما يسجل", "لا يكتب", "ما يكتب", "لا توصل", "ما توصل",
        "لا يوصل", "ما يوصل", "لا يطبع", "ما يطبع", "لا تطبع", "ما تطبع", "متوقف", "متوقفه", "واقف", "معطل", "عطل", "عطلان",
        "خطا", "مشكله", "مقطوع", "مقطوعه", "انقطع", "انقطعت", "فاصل", "فاصله", "عالق", "عالقه", "علقت", "يعلق", "تعلق",
        "انطفا", "يطفي", "طافي", "طفى", "مقفل", "قفل", "محجوب", "ممنوع", "ممتلي", "ممتلئ", "مليان", "باهته", "سوداء", "ميت", "خربان", "خراب",
        "لا يوجد اتصال", "ما بيها", "ما بي",
        // A permission refused is a fault ("يقول ما عندك صلاحية"), unlike asking for one ("احتاج صلاحية").
        "ما عندك صلاحيه", "ليس لديك صلاحيه", "لا تملك صلاحيه", "غير مخول", "مرفوض",
    ];

    private static readonly Regex SecurityRx = Phrases(Security), WideRx = Phrases(Wide), BlockedRx = Phrases(Blocked),
        TotalRx = Phrases(Total), WorkaroundRx = Phrases(Workaround), RequestRx = Phrases(Request), ProblemRx = Phrases(Problem);

    private static Regex Phrases(IEnumerable<string> phrases) => new(
        @"(?:^|\s)[وفبل]?(" + string.Join("|", phrases.Select(ArabicText.Normalize).Distinct()
            .OrderByDescending(p => p.Length).Select(Regex.Escape)) + ")",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    /// <summary>
    /// The level the wording settles, or null when it doesn't (then the matched problem's typical level decides).
    /// <paramref name="typicalLevel"/> is that level when known ("P1".."P4"): a full stop never lowers it.
    /// </summary>
    public static UrgencyCue? Detect(string? text, string? typicalLevel = null)
    {
        var t = ArabicText.Normalize(IraqiDialect.Normalize(text));
        if (t.Length == 0) return null;
        string? Hit(Regex rx) => rx.Match(t) is { Success: true } m ? m.Groups[1].Value : null;

        if (Hit(SecurityRx) is { } security)
            return new("P1", "خطر أمني", security);

        var problem = Hit(ProblemRx);
        var blocked = Hit(BlockedRx) ?? (problem is not null && Hit(TotalRx) is { } total ? $"{problem} {total}" : null);
        var request = Hit(RequestRx);
        var requestOnly = request is not null && problem is null && blocked is null;

        if (Hit(WideRx) is { } wide && !requestOnly)
            return new("P1", "المشكلة تشمل قسماً كاملاً أو عدة موظفين", wide);
        if (requestOnly)
            return new("P4", "طلب أو استفسار، لا يوجد عطل", request!);
        if (Hit(WorkaroundRx) is { } workaround)
            return new("P3", "يوجد طريقة بديلة أو العطل جزئي", workaround);
        if (blocked is not null)
            return typicalLevel == "P1" ? null : new("P2", "الموظف متوقف عن العمل بلا بديل", blocked);
        return null;
    }
}
