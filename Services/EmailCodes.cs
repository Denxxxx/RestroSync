using System.Security.Cryptography;
using System.Text;

namespace RestroSync.Services;

/// <summary>What a code proves, so one table serves both flows without them colliding.</summary>
public static class EmailCodePurposes
{
    /// <summary>Confirming a brand-new account (sign-up, or a staff account made by an owner/manager).</summary>
    public const string VerifyEmail = "VerifyEmail";

    /// <summary>Authorising a password change from the "Forgot password?" form.</summary>
    public const string ResetPassword = "ResetPassword";
}

/// <summary>
/// The rules for the six-digit codes, in one place so the sign-up and password-reset flows can never
/// disagree about how long a code lives or how many guesses it allows.
///
/// A six-digit code is only 1,000,000 possibilities, so the protections that matter are the SHORT
/// expiry, the attempt cap and the single use — all enforced server-side in
/// <see cref="EmailCodeService"/>, never in the browser.
/// </summary>
public static class EmailCodes
{
    public const int Digits = 6;

    /// <summary>Wrong guesses allowed before the code is dead and a new one must be sent.</summary>
    public const int MaxAttempts = 5;

    /// <summary>How long a code stays valid. Short on purpose — it is typed straight after it arrives.</summary>
    public static readonly TimeSpan Validity = TimeSpan.FromMinutes(15);

    /// <summary>Minimum gap between two codes for the same account and purpose (mail-provider guard).</summary>
    public static readonly TimeSpan ResendCooldown = TimeSpan.FromSeconds(60);

    /// <summary>A cryptographically random six-digit code (never <c>Random</c> — this is a credential).</summary>
    public static string Generate() => RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6");

    /// <summary>What gets stored: SHA-256 of the digits, uppercase hex.</summary>
    public static string Hash(string? code) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Clean(code))));

    /// <summary>Digits only, so "12 34 56" and "123456" are the same code and stray characters are ignored.</summary>
    public static string Clean(string? code) =>
        new((code ?? string.Empty).Where(char.IsAsciiDigit).ToArray());

    public static bool IsWellFormed(string? code) => Clean(code).Length == Digits;

    /// <summary>Wording for the joined emails and pages ("confirmation" / "password reset").</summary>
    public static string Describe(string purpose) =>
        purpose == EmailCodePurposes.ResetPassword ? "password reset" : "confirmation";
}
