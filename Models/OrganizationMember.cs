namespace RestroSync.Models;

/// <summary>
/// Links a user to an organization (table: organization_members).
/// Role is normally "Owner" for the person who registered the organization.
/// </summary>
public class OrganizationMember
{
    public int OrgMemberId { get; set; }

    public int OrgId { get; set; }

    public int UserId { get; set; }

    /// <summary>Owner | Admin (organisation level).</summary>
    public string Role { get; set; } = "Owner";

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public Organization Organization { get; set; } = null!;

    public ApplicationUser User { get; set; } = null!;
}
