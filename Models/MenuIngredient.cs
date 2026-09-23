namespace RestroSync.Models;

/// <summary>
/// Links a menu item to an inventory item with the quantity required per serving
/// (table: menu_ingredients).
/// </summary>
public class MenuIngredient
{
    public int MenuIngId { get; set; }

    public int RestaurantId { get; set; }

    public int InventoryId { get; set; }

    public int MenuItemId { get; set; }

    public int QtyReq { get; set; }

    public Inventory Inventory { get; set; } = null!;

    public MenuItem MenuItem { get; set; } = null!;

    public Restaurant Restaurant { get; set; } = null!;
}
