using System.ComponentModel.DataAnnotations.Schema;
using Microsoft.AspNetCore.Identity;

namespace RestroSync.Models;

/// <summary>
/// Application user (ASP.NET Core Identity). One account is shared across every
/// product role — SaaS platform Admin, business Owner, and restaurant staff
/// (Manager / Cashier / Kitchen Staff / Inventory Staff) — selected by role and
/// organisation/restaurant membership.
/// </summary>
public class ApplicationUser : IdentityUser<int>
{
    /// <summary>User's first name.</summary>
    public string FirstName { get; set; } = string.Empty;

    /// <summary>User's last name.</summary>
    public string LastName { get; set; } = string.Empty;

    /// <summary>
    /// Convenience display name (not stored — derived from FirstName/LastName).
    /// </summary>
    [NotMapped]
    public string FullName
    {
        get
        {
            var full = $"{FirstName} {LastName}".Trim();
            return string.IsNullOrWhiteSpace(full) ? (Email ?? "Account") : full;
        }
    }

    /// <summary>
    /// Whether the account is active. Deactivated accounts are blocked from signing
    /// in and their existing sessions are revoked (via security stamp rotation).
    /// </summary>
    public bool IsActive { get; set; } = true;

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

    /// <summary>Cloudinary URL of the user's profile picture — null until they upload one.</summary>
    public string? ProfilePictureUrl { get; set; }

    /// <summary>Cloudinary public id of that picture, kept so a re-upload can dispose of it.</summary>
    public string? ProfilePicturePublicId { get; set; }

    /// <summary>
    /// When this user last changed their own password from the profile page (null = never).
    /// Staff accounts are limited to a single self-service change, so this is what enforces it.
    /// </summary>
    public DateTime? PasswordChangedAt { get; set; }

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

    public ICollection<OrganizationMember> OrganizationMembers { get; set; } = new List<OrganizationMember>();

    public ICollection<RestaurantMember> RestaurantMembers { get; set; } = new List<RestaurantMember>();
}

