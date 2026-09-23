namespace RestroSync.Models;

/// <summary>
/// A line on a receiving document (table: receiving_items). It records the
/// ordered quantity and the ACTUAL quantity delivered for one purchase line,
/// plus the lot and expiry the supplier provided. Confirming the receiving
/// turns each line into exactly one inventory batch.
/// </summary>
public class ReceivingItem
{
    public int ReceivingItemId { get; set; }

    public int ReceivingId { get; set; }

    public int PurchaseItemId { get; set; }

    public int InventoryId { get; set; }

    public int RestaurantId { get; set; }

    /// <summary>The ordered quantity on the purchase line at the time of receiving.</summary>
    public int OrderedQty { get; set; }

    /// <summary>The quantity actually delivered and accepted in this receiving.</summary>
    public int QtyReceived { get; set; }

    /// <summary>Actual unit cost paid for this delivery (defaults to the purchase line cost).</summary>
    public decimal UnitCost { get; set; }

    /// <summary>The supplier's own lot/batch number, preserved verbatim when supplied.</summary>
    public string? SupplierLotNumber { get; set; }

    public DateTime? ExpDate { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public Receiving Receiving { get; set; } = null!;

    public PurchaseItem PurchaseItem { get; set; } = null!;

    public Inventory Inventory { get; set; } = null!;

    public Restaurant Restaurant { get; set; } = null!;

    public ICollection<InventoryBatch> Batches { get; set; } = new List<InventoryBatch>();
}
