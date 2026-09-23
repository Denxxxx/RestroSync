using System.ComponentModel.DataAnnotations.Schema;

namespace RestroSync.Models;

/// <summary>
/// A line item on a purchase order (table: purchase_items). <c>Qty</c> is the
/// ordered/authorised quantity; <c>QtyReceived</c> accumulates across confirmed
/// receivings so partial deliveries are tracked precisely.
/// </summary>
public class PurchaseItem
{
    public int PurchaseItemId { get; set; }

    public int PurchaseId { get; set; }

    public int RestaurantId { get; set; }

    public int InventoryId { get; set; }

    /// <summary>Ordered quantity.</summary>
    public int Qty { get; set; }

    public decimal UnitCost { get; set; }

    public decimal Subtotal { get; set; }

    /// <summary>Cumulative quantity received across all CONFIRMED receivings.</summary>
    public int QtyReceived { get; set; }

    /// <summary>Cumulative quantity returned to the supplier.</summary>
    public int QtyReturned { get; set; }

    /// <summary>Ordered but not yet received (derived).</summary>
    [NotMapped]
    public int QtyOutstanding => Math.Max(0, Qty - QtyReceived);

    public Purchase Purchase { get; set; } = null!;

    public Inventory Inventory { get; set; } = null!;

    public Restaurant Restaurant { get; set; } = null!;

    public ICollection<ReceivingItem> ReceivingItems { get; set; } = new List<ReceivingItem>();

    public ICollection<PurchaseReturnItem> ReturnItems { get; set; } = new List<PurchaseReturnItem>();
}
