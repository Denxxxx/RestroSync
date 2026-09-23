namespace RestroSync.Models.ViewModels;

/// <summary>
/// Everything the profile page shows about the signed-in account, plus what the page is allowed
/// to offer — the password rule differs by role (staff may change it once, Manager/Owner/Admin
/// as often as they like).
/// </summary>
public class ProfileViewModel
{
    public string FullName { get; set; } = string.Empty;

    public string Email { get; set; } = string.Empty;

    /// <summary>Role label derived from the account's memberships (Owner, Manager, Cashier, …).</summary>
    public string RoleLabel { get; set; } = string.Empty;

    /// <summary>Human readable membership, e.g. "Cashier at Test Resto" or "Owner of Testing Account".</summary>
    public string? MembershipSummary { get; set; }

    public string? ProfilePictureUrl { get; set; }

    public DateTime CreatedAt { get; set; }

    public bool IsActive { get; set; } = true;

    /// <summary>When the user last changed their own password (null = never changed here).</summary>
    public DateTime? PasswordChangedAt { get; set; }

    /// <summary>Manager / Owner / Platform admin — no limit on password changes.</summary>
    public bool UnlimitedPasswordChanges { get; set; }

    /// <summary>False once a staff account has used up its single password change.</summary>
    public bool CanChangePassword { get; set; } = true;

    /// <summary>True when the photo upload form should be offered.</summary>
    public bool CanUploadPicture { get; set; } = true;

    /// <summary>Set when uploading cannot work at all (e.g. Cloudinary keys missing) to explain why.</summary>
    public string? PictureUploadProblem { get; set; }
}
