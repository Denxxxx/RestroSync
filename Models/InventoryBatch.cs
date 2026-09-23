namespace RestroSync.Models;

/// <summary>
/// A received batch of an inventory item (table: inventory_batches).
/// Stock on hand for an item = SUM(QtyRemaining) of its AVAILABLE, non-expired batches.
/// A batch is created only when a receiving is CONFIRMED, and keeps its own cost,
/// expiry, supplier lot and purchase/receiving links so the same item can hold many
/// batches with different cost/expiry (required for FEFO, costing and recalls).
/// </summary>
public class InventoryBatch
{
    public int InvBatchId { get; set; }

    public int RestaurantId { get; set; }

    public int InventoryId { get; set; }

    public int? PurchaseId { get; set; }

    public int? PurchaseItemId { get; set; }

    public int? ReceivingId { get; set; }

    public int? ReceivingItemId { get; set; }

    /// <summary>Internal batch number, always generated (e.g. BATCH-20260913-0001).</summary>
    public string? BatchNumber { get; set; }

    /// <summary>The supplier's own lot/batch number, preserved verbatim when supplied.</summary>
    public string? SupplierLotNumber { get; set; }

    public int QtyReceived { get; set; }

    public int QtyRemaining { get; set; }

    /// <summary>Actual unit cost of this batch.</summary>
    public decimal UnitCost { get; set; }

    public DateTime? ExpDate { get; set; }

    /// <summary>When the goods were physically received.</summary>
    public DateTime ReceivedAt { get; set; } = DateTime.UtcNow;

    /// <summary>AVAILABLE | EXPIRED | DEPLETED.</summary>
    public string Status { get; set; } = "AVAILABLE";

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public Inventory Inventory { get; set; } = null!;

    public Restaurant Restaurant { get; set; } = null!;

    public Purchase? Purchase { get; set; }

    public PurchaseItem? PurchaseItem { get; set; }

    public Receiving? Receiving { get; set; }

    public ReceivingItem? ReceivingItem { get; set; }

    public ICollection<InventoryMovement> Movements { get; set; } = new List<InventoryMovement>();

    public ICollection<PurchaseReturnItem> ReturnItems { get; set; } = new List<PurchaseReturnItem>();
}
