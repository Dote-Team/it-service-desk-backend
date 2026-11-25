using System.Text;

namespace ServiceDesk.Domain.Services;

/// <summary>
/// Arabic-aware normalization for search (works on any SQL Server edition, no Full-Text needed):
/// removes diacritics and tatweel, unifies hamza/alef forms, ة→ه, ى→ي, Arabic-Indic digits → 0-9.
/// The same function is applied to stored text and to queries, so spelling variants match.
/// </summary>
public static class ArabicText
{
    // Stored normalized, because queries are normalized before the lookup ("على" → "علي").
    private static readonly HashSet<string> StopWords = new string[]
    {
        "في", "من", "على", "عن", "الى", "إلى", "الي", "ما", "لا", "هل", "او", "أو", "و", "مع", "ان", "إن", "أن",
        "هذا", "هذه", "ذلك", "تلك", "كان", "عند", "كل", "بعد", "قبل", "ثم", "قد", "لم", "لن", "حتى", "اي", "أي",
        "the", "a", "an", "is", "to", "of", "and", "or", "in", "on", "not",
    }.Select(Normalize).ToHashSet();

    // Definite-article prefixes, longest first: "والطابعة" → "طابعه".
    private static readonly string[] ArticlePrefixes = ["وال", "بال", "كال", "فال", "لل", "ال"];

    public static string Normalize(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return string.Empty;

        var sb = new StringBuilder(text.Length);
        var lastWasSpace = true;
        foreach (var raw in text)
        {
            var c = raw switch
            {
                'أ' or 'إ' or 'آ' or 'ٱ' => 'ا',
                'ة' => 'ه',
                'ى' => 'ي',
                'ؤ' => 'و',
                'ئ' => 'ي',
                >= '٠' and <= '٩' => (char)('0' + (raw - '٠')),
                >= '۰' and <= '۹' => (char)('0' + (raw - '۰')),
                _ => char.ToLowerInvariant(raw),
            };

            // Diacritics (tashkeel), superscript alef and tatweel carry no meaning for search.
            if (c is >= 'ً' and <= 'ٟ' || c == 'ٰ' || c == 'ـ') continue;

            if (char.IsLetterOrDigit(c))
            {
                sb.Append(c);
                lastWasSpace = false;
            }
            else if (!lastWasSpace)
            {
                sb.Append(' ');
                lastWasSpace = true;
            }
        }
        return sb.ToString().TrimEnd();
    }

    /// <summary>Search terms: normalized words without stop words, with the definite article stripped.</summary>
    public static IReadOnlyList<string> Terms(string? query) => AllTerms(query).Distinct().Take(8).ToList();

    /// <summary>Every content word of a text (normalized, no stop words, article stripped), repeats included.</summary>
    public static IEnumerable<string> AllTerms(string? text) =>
        Normalize(text)
            .Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Where(w => !StopWords.Contains(w))
            .Select(StripArticle)
            .Where(w => w.Length >= 2);

    private static string StripArticle(string word)
    {
        foreach (var prefix in ArticlePrefixes)
        {
            // Keep at least 3 letters so short words like "الة" are not destroyed.
            if (word.StartsWith(prefix, StringComparison.Ordinal) && word.Length - prefix.Length >= 3)
                return word[prefix.Length..];
        }
        return word;
    }
}
