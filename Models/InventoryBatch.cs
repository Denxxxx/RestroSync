namespace RestroSync.Models;

/// <summary>
/// A received batch of an inventory item (table: inventory_batches).
/// Stock on hand for an inventory item = sum of QtyRemaining across its batches.
/// </summary>
public class InventoryBatch
{
    public int InvBatchId { get; set; }

    public int InventoryId { get; set; }

    public string? BatchNumber { get; set; }

    public int QtyReceived { get; set; }

    public int QtyRemaining { get; set; }

    public DateTime? ExpDate { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public Inventory Inventory { get; set; } = null!;
}
