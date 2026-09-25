namespace RestroSync.Models;

/// <summary>
/// Menu item (table: menu_items). Links to a Category and to Inventory via
/// MenuIngredients (the recipe of each serving).
/// </summary>
public class MenuItem
{
    public int MenuItemId { get; set; }

    public int RestaurantId { get; set; }

    public int CategoryId { get; set; }

    public string MenuName { get; set; } = string.Empty;

    public string? Description { get; set; }

    public decimal Price { get; set; }

    public string? MenuImg { get; set; }

    /// <summary>
    /// Cloudinary public id of the photo in <see cref="MenuImg"/>. Kept so replacing the photo can
    /// destroy the previous asset instead of leaving it orphaned in storage. Null = no photo, and
    /// the UI falls back to the shared placeholder image.
    /// </summary>
    public string? MenuImgPublicId { get; set; }

    public bool IsAvailable { get; set; } = true;

    /// <summary>Preparation time in minutes.</summary>
    public int PreparationTime { get; set; }

    /// <summary>Active | Inactive (soft delete).</summary>
    public string Status { get; set; } = "Active";

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

    public Category Category { get; set; } = null!;

    public Restaurant Restaurant { get; set; } = null!;

    public ICollection<MenuIngredient> Ingredients { get; set; } = new List<MenuIngredient>();

    public ICollection<OrderItem> OrderItems { get; set; } = new List<OrderItem>();
}
