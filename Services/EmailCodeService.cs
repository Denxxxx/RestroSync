using Microsoft.EntityFrameworkCore;
using RestroSync.Data;
using RestroSync.Models;

namespace RestroSync.Services;

/// <summary>What an attempt at a code produced.</summary>
public enum EmailCodeCheck
{
    /// <summary>Correct, unexpired, unused — the caller may trust it.</summary>
    Ok,

    /// <summary>Not the current code. A guess has been charged against the code.</summary>
    Wrong,

    /// <summary>Older than <see cref="EmailCodes.Validity"/>; a new one is needed.</summary>
    Expired,

    /// <summary>Too many wrong guesses; a new one is needed.</summary>
    TooManyAttempts,

    /// <summary>No code is outstanding for this account and purpose (never asked, already used, replaced).</summary>
    None
}

/// <summary>Outcome of one attempt, with how many tries are left so the page can say so.</summary>
public readonly record struct EmailCodeResult(EmailCodeCheck Check, int AttemptsLeft);

/// <summary>
/// Issues and checks the six-digit codes the app emails (sign-up confirmation, password reset).
///
/// Deliberately backed by the database rather than by memory: the attempt counter and the resend
/// cooldown must survive an app restart, and a restart is exactly when an attacker would like the
/// guesses to be reset. Nothing here decides anything about the account itself — callers apply the
/// consequence (confirm the address, allow a password change) once <see cref="EmailCodeCheck.Ok"/>
/// comes back.
/// </summary>
public class EmailCodeService
{
    private readonly AppDbContext _db;
    private readonly ILogger<EmailCodeService> _logger;

    public EmailCodeService(AppDbContext db, ILogger<EmailCodeService> logger)
    {
        _db = db;
        _logger = logger;
    }

    /// <summary>
    /// Issues a fresh code and returns the digits to email. Any code still outstanding for the same
    /// account and purpose is retired first, so exactly one code is ever live — a resent code cannot
    /// be raced against the older message.
    /// </summary>
    public async Task<string> IssueAsync(int userId, string purpose, CancellationToken ct = default)
    {
        var now = DateTime.UtcNow;

        var outstanding = await _db.EmailCodes
            .Where(c => c.UserId == userId && c.Purpose == purpose && c.ConsumedAt == null)
            .ToListAsync(ct);

        foreach (var stale in outstanding)
        {
            stale.ConsumedAt = now;
        }

        var code = EmailCodes.Generate();
        _db.EmailCodes.Add(new EmailCode
        {
            UserId = userId,
            Purpose = purpose,
            CodeHash = EmailCodes.Hash(code),
            ExpiresAt = now + EmailCodes.Validity,
            CreatedAt = now
        });

        await _db.SaveChangesAsync(ct);
        _logger.LogInformation("Issued a {Purpose} code for user {UserId}.", purpose, userId);
        return code;
    }

    /// <summary>Checks one typed code. On success the code is consumed, so it can never be replayed.</summary>
    public async Task<EmailCodeResult> VerifyAsync(int userId, string purpose, string? typed, CancellationToken ct = default)
    {
        var now = DateTime.UtcNow;

        var entry = await _db.EmailCodes
            .Where(c => c.UserId == userId && c.Purpose == purpose && c.ConsumedAt == null)
            .OrderByDescending(c => c.EmailCodeId)
            .FirstOrDefaultAsync(ct);

        if (entry is null)
        {
            return new EmailCodeResult(EmailCodeCheck.None, 0);
        }

        if (entry.ExpiresAt <= now)
        {
            return new EmailCodeResult(EmailCodeCheck.Expired, 0);
        }

        if (entry.Attempts >= EmailCodes.MaxAttempts)
        {
            return new EmailCodeResult(EmailCodeCheck.TooManyAttempts, 0);
        }

        if (!string.Equals(entry.CodeHash, EmailCodes.Hash(typed), StringComparison.Ordinal))
        {
            entry.Attempts++;
            await _db.SaveChangesAsync(ct);

            _logger.LogWarning(
                "Wrong {Purpose} code for user {UserId} ({Attempts} attempt(s)).", purpose, userId, entry.Attempts);

            return entry.Attempts >= EmailCodes.MaxAttempts
                ? new EmailCodeResult(EmailCodeCheck.TooManyAttempts, 0)
                : new EmailCodeResult(EmailCodeCheck.Wrong, EmailCodes.MaxAttempts - entry.Attempts);
        }

        entry.ConsumedAt = now;
        await _db.SaveChangesAsync(ct);
        return new EmailCodeResult(EmailCodeCheck.Ok, EmailCodes.MaxAttempts);
    }

    /// <summary>False while <see cref="EmailCodes.ResendCooldown"/> has not passed since the last issue.</summary>
    public async Task<bool> CanResendAsync(int userId, string purpose, CancellationToken ct = default)
    {
        var lastIssued = await _db.EmailCodes
            .Where(c => c.UserId == userId && c.Purpose == purpose)
            .OrderByDescending(c => c.EmailCodeId)
            .Select(c => (DateTime?)c.CreatedAt)
            .FirstOrDefaultAsync(ct);

        return lastIssued is null || DateTime.UtcNow - lastIssued.Value >= EmailCodes.ResendCooldown;
    }
}
