using Microsoft.AspNetCore.Identity;
using RestroSync.Models;

namespace RestroSync.Services;

/// <summary>
/// Builds and sends the two account emails that carry a single-use link: "confirm your email"
/// (staff accounts created by an owner or manager) and "reset your password" (the login page's
/// "Forgot password?" form).
///
/// The tokens come from ASP.NET Identity's default providers, which are DataProtector-based — the
/// app deliberately has no AspNetUserTokens table and none is needed. The flip side is that the
/// protection keys must survive an app restart, which is why Program.cs persists the key ring;
/// if the ring is ever lost, already-emailed links stop working and a new one has to be sent.
///
/// Both methods report whether the mail actually went out, so callers can tell the user the truth
/// instead of claiming a link was sent when the email provider was not configured.
/// </summary>
public class AccountMailer
{
    private readonly UserManager<ApplicationUser> _users;
    private readonly IEmailService _email;

    public AccountMailer(UserManager<ApplicationUser> users, IEmailService email)
    {
        _users = users;
        _email = email;
    }

    public bool IsConfigured => _email.IsConfigured;

    /// <summary>Emails the "confirm your address" link. <paramref name="baseUrl"/> comes from PublicUrl.</summary>
    public async Task<bool> SendVerificationAsync(ApplicationUser user, string baseUrl)
    {
        if (string.IsNullOrWhiteSpace(user.Email))
        {
            return false;
        }

        var token = await _users.GenerateEmailConfirmationTokenAsync(user);
        var link = $"{baseUrl}/Account/VerifyEmail?userId={user.Id}&token={Uri.EscapeDataString(token)}";

        return await _email.SendAsync(
            EmailTemplates.VerifyEmail(user.Email, Greeting(user), link));
    }

    /// <summary>Emails the six-digit code for the given purpose (sign-up confirmation or password reset).</summary>
    public async Task<bool> SendCodeAsync(ApplicationUser user, string code, string purpose)
    {
        if (string.IsNullOrWhiteSpace(user.Email))
        {
            return false;
        }

        return await _email.SendAsync(EmailTemplates.SecurityCode(user.Email, Greeting(user), code, purpose));
    }

    /// <summary>Emails the "choose a new password" link.</summary>
    public async Task<bool> SendPasswordResetAsync(ApplicationUser user, string baseUrl)
    {
        if (string.IsNullOrWhiteSpace(user.Email))
        {
            return false;
        }

        var token = await _users.GeneratePasswordResetTokenAsync(user);
        var link = $"{baseUrl}/Account/ResetPassword?userId={user.Id}&token={Uri.EscapeDataString(token)}";

        return await _email.SendAsync(
            EmailTemplates.ResetPassword(user.Email, Greeting(user), link));
    }

    /// <summary>Greet people by first name; fall back to the full name, then to nothing.</summary>
    private static string? Greeting(ApplicationUser user) =>
        !string.IsNullOrWhiteSpace(user.FirstName) ? user.FirstName
        : !string.IsNullOrWhiteSpace(user.FullName) ? user.FullName
        : null;
}
