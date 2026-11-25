namespace ServiceDesk.Domain.Services;

/// <summary>A priority the wording of a ticket points to, with the phrase that triggered it.</summary>
public sealed record UrgencyCue(string PriorityCode, string Reason, string MatchedPhrase);

/// <summary>
/// "يميّز البلاغات العاجلة من صياغتها": phrases that, in the proposal's own priority definitions, mean
/// P1 (a whole unit stopped, or a security risk) or P2 (one employee stopped with no workaround).
/// Matching runs on <see cref="ArabicText.Normalize"/>d text, so spelling variants match. It only suggests.
/// </summary>
public static class UrgencyRules
{
    private static readonly (string Code, string Reason, string[] Phrases)[] Rules =
    [
        ("P1", "صياغة البلاغ تدل على توقف قسم كامل أو خطر أمني",
        [
            "قسم كامل", "القسم كامل", "القسم بالكامل", "كل القسم", "جميع الموظفين", "كل الموظفين", "كل الاجهزه", "جميع الاجهزه",
            "لا احد يستطيع", "محدش يقدر", "توقف النظام", "النظام متوقف", "النظام واقف", "توقف العمل في", "الشبكه مقطوعه عن",
            "خطر امني", "اختراق", "مخترق", "فيروس", "فدية", "برمجيه خبيثه", "تسريب", "رساله احتيال", "تصيد",
        ]),
        ("P2", "صياغة البلاغ تدل على موظف متوقف عن العمل بلا بديل",
        [
            "لا استطيع العمل", "لا يمكنني العمل", "متوقف عن العمل", "توقف عملي", "ما اقدر اشتغل", "لا اقدر اعمل",
            "لا يوجد بديل", "بلا بديل", "عاجل جدا", "ضروري جدا",
        ]),
    ];

    private static readonly (string Code, string Reason, string Phrase)[] Normalized =
        Rules.SelectMany(r => r.Phrases.Select(p => (r.Code, r.Reason, ArabicText.Normalize(p)))).ToArray();

    /// <summary>The most urgent cue found, or null.</summary>
    public static UrgencyCue? Detect(string? text)
    {
        // Plain containment, not word boundaries: Arabic attaches prefixes ("لقسم كامل", "وتوقف النظام").
        var normalized = ArabicText.Normalize(text);
        foreach (var (code, reason, phrase) in Normalized)
        {
            if (normalized.Contains(phrase, StringComparison.Ordinal))
                return new UrgencyCue(code, reason, phrase);
        }
        return null;
    }
}
