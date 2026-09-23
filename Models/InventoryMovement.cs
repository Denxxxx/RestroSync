namespace RestroSync.Models;

/// <summary>
/// The inventory movement ledger (table: inventory_movements) — one row for every
/// change to a batch's remaining quantity (receiving, FEFO consumption, wastage,
/// adjustment, supplier return). This is what answers "which batch of chicken did
/// this order consume?" and "what did this order cost in ingredients?".
/// <c>QuantityChange</c> is signed: positive = stock in, negative = stock out.
/// </summary>
public class InventoryMovement
{
    public int MovementId { get; set; }

    public int RestaurantId { get; set; }

    public int InventoryId { get; set; }

    public int? InvBatchId { get; set; }

    public int? PurchaseId { get; set; }

    public int? ReceivingId { get; set; }

    public int? OrderId { get; set; }

    public int? OrderItemId { get; set; }

    public int? MenuItemId { get; set; }

    /// <summary>RECEIVING | CONSUMPTION | WASTAGE | ADJUSTMENT | RETURN.</summary>
    public string MovementType { get; set; } = string.Empty;

    /// <summary>Signed quantity change applied to the batch.</summary>
    public int QuantityChange { get; set; }

    public decimal UnitCost { get; set; }

    public decimal TotalCost { get; set; }

    /// <summary>Free-text reason, e.g. SPOILED | EXPIRED | STOCK_COUNT | a recipe note.</summary>
    public string? Reason { get; set; }

    public int? UserId { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public Restaurant Restaurant { get; set; } = null!;

    public Inventory Inventory { get; set; } = null!;

    public InventoryBatch? Batch { get; set; }

    public ApplicationUser? User { get; set; }
}
