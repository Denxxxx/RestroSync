namespace RestroSync.Models;

/// <summary>
/// A supplier return / credit note (table: purchase_returns). Returning received
/// goods decreases the affected batch and therefore on-hand stock, and records the
/// movement against the original batch/receiving so history stays traceable.
/// The original receiving is never mutated.
/// </summary>
public class PurchaseReturn
{
    public int ReturnId { get; set; }

    public int RestaurantId { get; set; }

    public int PurchaseId { get; set; }

    public int SupplierId { get; set; }

    public int UserId { get; set; }

    /// <summary>Human-readable document number, e.g. RET-0001 (unique per branch).</summary>
    public string ReturnNumber { get; set; } = string.Empty;

    public string? Reason { get; set; }

    public decimal TotalAmount { get; set; }

    /// <summary>POSTED.</summary>
    public string Status { get; set; } = "POSTED";

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public Restaurant Restaurant { get; set; } = null!;

    public Purchase Purchase { get; set; } = null!;

    public Supplier Supplier { get; set; } = null!;

    public ApplicationUser User { get; set; } = null!;

    public ICollection<PurchaseReturnItem> Items { get; set; } = new List<PurchaseReturnItem>();
}
