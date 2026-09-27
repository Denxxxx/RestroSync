using System.Text.RegularExpressions;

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
}
