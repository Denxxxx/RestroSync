using System.Text.RegularExpressions;

namespace RestroSync.Data;

/// <summary>
/// Lightweight input sanitizer (defense-in-depth). Razor's default HTML encoding
/// already prevents XSS on output; this additionally strips HTML markup and
/// control characters from free-text input before it is stored, and normalizes
/// email addresses.
/// </summary>
public static class InputSanitizer
{
    private static readonly Regex HtmlTagsRegex = new(@"<[^>]*>", RegexOptions.Compiled);
    private static readonly Regex ControlCharsRegex = new(@"[\u0000-\u0008\u000B\u000C\u000E-\u001F\u007F]", RegexOptions.Compiled);
    private static readonly Regex WhitespaceRegex = new(@"\s+", RegexOptions.Compiled);

    /// <summary>
    /// Sanitize a free-text value: strip HTML tags and control characters,
    /// collapse whitespace, trim, and clamp to <paramref name="maxLength"/>.
    /// </summary>
    public static string SanitizeText(string? value, int maxLength = 100)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return string.Empty;
        }

        var cleaned = ControlCharsRegex.Replace(value, string.Empty);
        cleaned = HtmlTagsRegex.Replace(cleaned, string.Empty);
        cleaned = WhitespaceRegex.Replace(cleaned, " ").Trim();

        return cleaned.Length > maxLength ? cleaned[..maxLength] : cleaned;
    }

    /// <summary>
    /// Sanitize an email address: trim, strip control characters, and lowercase.
    /// </summary>
    public static string SanitizeEmail(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return string.Empty;
        }

        var cleaned = ControlCharsRegex.Replace(value.Trim(), string.Empty);
        return cleaned.ToLowerInvariant();
    }
}
