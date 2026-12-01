namespace ServiceDesk.Application.Features.Attachments;

/// <summary>
/// Whitelist of attachment types, checked by extension AND by the file's leading bytes,
/// so a renamed executable is rejected.
/// </summary>
public static class FileRules
{
    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
    private static readonly byte[] Jpeg = [0xFF, 0xD8, 0xFF];
    private static readonly byte[] Gif = "GIF8"u8.ToArray();
    private static readonly byte[] Pdf = "%PDF"u8.ToArray();
    private static readonly byte[] Zip = [0x50, 0x4B, 0x03, 0x04]; // docx / xlsx / pptx
    private static readonly byte[] Riff = "RIFF"u8.ToArray();
    private static readonly byte[] Webp = "WEBP"u8.ToArray();

    private static readonly Dictionary<string, (string Mime, Func<byte[], bool> Matches)> Types =
        new(StringComparer.OrdinalIgnoreCase)
        {
            [".png"] = ("image/png", h => StartsWith(h, Png)),
            [".jpg"] = ("image/jpeg", h => StartsWith(h, Jpeg)),
            [".jpeg"] = ("image/jpeg", h => StartsWith(h, Jpeg)),
            [".gif"] = ("image/gif", h => StartsWith(h, Gif)),
            [".webp"] = ("image/webp", h => StartsWith(h, Riff) && h.Length >= 12 && h.AsSpan(8, 4).SequenceEqual(Webp)),
            [".pdf"] = ("application/pdf", h => StartsWith(h, Pdf)),
            [".docx"] = ("application/vnd.openxmlformats-officedocument.wordprocessingml.document", h => StartsWith(h, Zip)),
            [".xlsx"] = ("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", h => StartsWith(h, Zip)),
            [".txt"] = ("text/plain", IsText),
            [".log"] = ("text/plain", IsText),
        };

    public const int HeaderLength = 16;

    public static IEnumerable<string> AllowedExtensions => Types.Keys;

    /// <summary>Returns the MIME type to store, or null if the file is not allowed.</summary>
    public static string? Validate(string fileName, ReadOnlySpan<byte> header)
    {
        var ext = Path.GetExtension(fileName);
        if (string.IsNullOrEmpty(ext) || !Types.TryGetValue(ext, out var type)) return null;
        return type.Matches(header.ToArray()) ? type.Mime : null;
    }

    /// <summary>Strips any path and characters that are unsafe in a Content-Disposition header.</summary>
    public static string SafeFileName(string fileName)
    {
        var name = Path.GetFileName(fileName.Replace('\\', '/'));
        // Format characters (RTL override, isolates, zero-width) could disguise "x.exe" as "x.png" when displayed.
        var cleaned = new string(name.Where(c => !char.IsControl(c)
            && char.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.Format && c is not ('"' or '/' or ':' or '*' or '?' or '<' or '>' or '|')).ToArray()).Trim();
        if (cleaned.Length > 200) cleaned = cleaned[^200..];
        return string.IsNullOrWhiteSpace(cleaned) ? "file" : cleaned;
    }

    private static bool StartsWith(byte[] header, byte[] signature) => header.AsSpan().StartsWith(signature);

    // Plain text: no NUL bytes in the first chunk (rejects binaries renamed to .txt).
    private static bool IsText(byte[] header) => !header.Contains((byte)0);
}
