namespace RestroSync.Models;

/// <summary>
/// Links a user to a restaurant branch with a role (table: restaurant_members).
/// Role: Manager | Cashier | Kitchen Staff | Inventory Staff (mirrors the global role).
/// </summary>
public class RestaurantMember
{
    public int ResMemberId { get; set; }

    public int RestaurantId { get; set; }

    public int UserId { get; set; }

    public string Role { get; set; } = "Manager";

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public Restaurant Restaurant { get; set; } = null!;

    public ApplicationUser User { get; set; } = null!;
}
