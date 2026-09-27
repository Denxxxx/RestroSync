using System.Text.RegularExpressions;
using RestroSync.Data;

namespace RestroSync.Services;

/// <summary>
/// Shared rules for the guest details typed at the till and on the booking boards, so the POS, the
/// cashier reservations board and the Manager floor plan can never drift apart.
///
/// * A NAME is letters only (any language), with the punctuation real names use — spaces, hyphens,
///   apostrophes and full stops. No digits, no symbols.
/// * A PHONE NUMBER is optional, but when one is given it must be exactly 11 digits. Numbers only.
///
/// The same rules run in the browser (see <c>data-name-only</c> / <c>data-phone-only</c> in
/// <c>wwwroot/js/live-filter.js</c>) and here — the server side is the authority, the browser side is
/// only there to tell the cashier immediately.
/// </summary>
public static class ContactPolicy
{
    /// <summary>How many digits a phone number must have (PH mobile numbers: 09XXXXXXXXX).</summary>
    public const int PhoneDigits = 11;

    public const string NameMessage =
        "A name can only use letters, spaces, hyphens and apostrophes — no numbers or special characters.";

    public const string PhoneMessage = "A phone number must be exactly 11 digits — numbers only.";

    /// <summary>Must start with a letter, then letters / combining marks / spaces / . ' - only.</summary>
    private static readonly Regex NameShape = new(
        @"^[\p{L}][\p{L}\p{M} .'’\-]*$", RegexOptions.Compiled);

    public static bool IsValidName(string? value) =>
        !string.IsNullOrWhiteSpace(value) && NameShape.IsMatch(value.Trim());

    /// <summary>
    /// Null when the name is acceptable. A blank value is only a problem when
    /// <paramref name="required"/> is set (the customer name at the till is optional).
    /// </summary>
    public static string? NameProblem(string? value, bool required)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return required ? "A name is required." : null;
        }

        return IsValidName(value) ? null : NameMessage;
    }

    public static bool IsValidPhone(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        var trimmed = value.Trim();
        if (trimmed.Length != PhoneDigits)
        {
            return false;
        }

        foreach (var character in trimmed)
        {
            if (character is < '0' or > '9')
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Null when the phone is acceptable — a blank phone is always fine (it is optional).</summary>
    public static string? PhoneProblem(string? value) =>
        string.IsNullOrWhiteSpace(value) || IsValidPhone(value) ? null : PhoneMessage;

    /// <summary>
    /// The CRM identity key: every digit of a phone number, or null when there is not exactly
    /// <see cref="PhoneDigits"/> of them. "0917-123 4567" and "09171234567" become the same customer.
    /// </summary>
    public static string? NormalizePhone(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var digits = new string(value.Where(char.IsDigit).ToArray());
        return digits.Length == PhoneDigits ? digits : null;
    }

    /// <summary>
    /// Splits a typed name into first + last (used when a customer is created from a booking or a
    /// till entry that carries one free-text name). "Maria Dela Cruz" → ("Maria", "Dela Cruz").
    /// </summary>
    public static (string First, string? Last) SplitName(string? name)
    {
        var cleaned = InputSanitizer.SanitizeText(name ?? string.Empty, 150);
        if (cleaned.Length == 0)
        {
            return (string.Empty, null);
        }

        var space = cleaned.IndexOf(' ');
        return space < 0
            ? (cleaned, null)
            : (cleaned[..space], cleaned[(space + 1)..]);
    }
}
