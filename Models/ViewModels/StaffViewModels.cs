namespace RestroSync.Models.ViewModels;

/// <summary>Low/out-of-stock inventory row shown to Inventory Staff.</summary>
public class InventoryAlertRow
{
    public string Name { get; set; } = string.Empty;
    public string Unit { get; set; } = string.Empty;
    public int Stock { get; set; }
    public int ReorderLvl { get; set; }
    public bool HasExpiring { get; set; }
    public string Level { get; set; } = "In stock"; // Out of stock | Low stock | Expiring | In stock
}
