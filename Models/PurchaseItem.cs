namespace RestroSync.Models;

/// <summary>
/// A line item on a purchase order (table: purchase_items).
/// </summary>
public class PurchaseItem
{
    public int PurchaseItemId { get; set; }

    public int PurchaseId { get; set; }

    public int InventoryId { get; set; }

    public int Qty { get; set; }

    public decimal UnitCost { get; set; }

    public decimal Subtotal { get; set; }

    public Purchase Purchase { get; set; } = null!;

    public Inventory Inventory { get; set; } = null!;
}
