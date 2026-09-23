namespace RestroSync.Models;

/// <summary>
/// A line on a supplier return (table: purchase_return_items). Ties the returned
/// quantity back to the purchase line and the exact inventory batch it came from.
/// </summary>
public class PurchaseReturnItem
{
    public int ReturnItemId { get; set; }

    public int ReturnId { get; set; }

    public int PurchaseItemId { get; set; }

    public int InventoryId { get; set; }

    public int RestaurantId { get; set; }

    public int? InvBatchId { get; set; }

    public int Qty { get; set; }

    public decimal UnitCost { get; set; }

    public decimal Subtotal { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public PurchaseReturn Return { get; set; } = null!;

    public PurchaseItem PurchaseItem { get; set; } = null!;

    public Inventory Inventory { get; set; } = null!;

    public InventoryBatch? Batch { get; set; }

    public Restaurant Restaurant { get; set; } = null!;
}
