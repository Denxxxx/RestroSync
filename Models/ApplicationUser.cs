using Microsoft.AspNetCore.Identity;

namespace RestroSync.Models;

/// <summary>
/// Application user (ASP.NET Core Identity). Currently only the Admin role is in use.
/// </summary>
public class ApplicationUser : IdentityUser<int>
{
    /// <summary>Display name (full name) of the user.</summary>
    public string FullName { get; set; } = string.Empty;

    /// <summary>
    /// Whether the account is active. Deactivated accounts are blocked from signing in
    /// and their existing sessions are revoked (via security stamp rotation).
    /// </summary>
    public bool IsActive { get; set; } = true;

    /// <summary>
    /// UserName is not stored in the database — email is the login identifier, so
    /// UserName simply mirrors Email. This keeps Identity's claims factory (which
    /// emits the Name claim from UserName) working without a username column.
    /// The columns (UserName/NormalizedUserName/NormalizedEmail) are excluded from
    /// the model in AppDbContext.OnModelCreating via Ignore.
    /// </summary>
    public override string? UserName
    {
        get => Email;
        set => Email = value;
    }
}
