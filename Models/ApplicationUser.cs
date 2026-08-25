using Microsoft.AspNetCore.Identity;

namespace RestroSync.Models;

/// <summary>
/// Application user (ASP.NET Core Identity). Currently only the Admin role is in use.
/// </summary>
public class ApplicationUser : IdentityUser
{
    /// <summary>Display name (full name) of the user.</summary>
    public string FullName { get; set; } = string.Empty;

    /// <summary>
    /// Whether the account is active. Deactivated accounts are blocked from signing in
    /// and their existing sessions are revoked (via security stamp rotation).
    /// </summary>
    public bool IsActive { get; set; } = true;
}
