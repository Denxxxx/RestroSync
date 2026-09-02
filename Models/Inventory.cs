namespace RestroSync.Models;

/// <summary>
/// Inventory master record (table: inventory).
/// Current stock is derived from the sum of qty_remaining on its InventoryBatches.
/// </summary>
public class Inventory
{
    public int InventoryId { get; set; }

    public string InventoryName { get; set; } = string.Empty;

    public string UnitType { get; set; } = "pc";

    public int ReorderLvl { get; set; }

    /// <summary>Active | Inactive (soft delete).</summary>
    public string Status { get; set; } = "Active";

    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public ICollection<InventoryBatch> Batches { get; set; } = new List<InventoryBatch>();

    public ICollection<MenuIngredient> MenuIngredients { get; set; } = new List<MenuIngredient>();

    public ICollection<PurchaseItem> PurchaseItems { get; set; } = new List<PurchaseItem>();
}
