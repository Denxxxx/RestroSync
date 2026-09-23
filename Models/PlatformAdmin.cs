namespace RestroSync.Models;

/// <summary>
/// Marks a user in the <c>users</c> table as a RestroSync platform administrator (the SaaS
/// operator). The admin's account and credentials live in <c>users</c> exactly like every
/// other account; this table only stores the admin ROLE separation through a foreign key to
/// <c>users</c> — mirroring how <c>organization_members</c> marks an organisation Owner.
/// </summary>
public class PlatformAdmin
{
    /// <summary>platform_admin_id</summary>
    public int Id { get; set; }

    /// <summary>FK → users.user_id of the platform administrator account.</summary>
    public int UserId { get; set; }

    public ApplicationUser? User { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
