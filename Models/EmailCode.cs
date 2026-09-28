namespace RestroSync.Models;

/// <summary>
/// A short numeric code emailed to a user — sign-up confirmation or password reset — with a hard
/// expiry, an attempt counter and a single use.
///
/// Stored in the database (not in memory) on purpose: a restart must not forget how many guesses a
/// code has had, and a resend has to be rate-limited. The code itself is never stored — only its
/// SHA-256 hash — so a leaked table cannot be turned into working codes.
/// </summary>
public class EmailCode
{
    public int EmailCodeId { get; set; }

    public int UserId { get; set; }

    public ApplicationUser? User { get; set; }

    /// <summary><see cref="Services.EmailCodePurposes"/> — what the code proves.</summary>
    public string Purpose { get; set; } = string.Empty;

    /// <summary>SHA-256 (uppercase hex) of the digits that were emailed.</summary>
    public string CodeHash { get; set; } = string.Empty;

    public DateTime ExpiresAt { get; set; }

    /// <summary>Wrong guesses so far — the code stops working at <see cref="Services.EmailCodes.MaxAttempts"/>.</summary>
    public int Attempts { get; set; }

    /// <summary>Set when the code succeeds, or when a newer code replaces it.</summary>
    public DateTime? ConsumedAt { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
