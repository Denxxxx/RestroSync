namespace RestroSync.Models;

/// <summary>
/// Purchase order header (table: purchases).
/// Status flow: DRAFT → PENDING_APPROVAL → APPROVED → PARTIALLY_RECEIVED →
/// FULLY_RECEIVED, or CANCELLED. Approving a purchase authorises the order but
/// NEVER changes stock — stock only changes when a receiving is CONFIRMED.
/// </summary>
public class Purchase
{
    public int PurchaseId { get; set; }

    public int UserId { get; set; }

    public int RestaurantId { get; set; }

    public int SupplierId { get; set; }

    public string PurchaseNumber { get; set; } = string.Empty;

    public decimal TotalAmount { get; set; }

    /// <summary>DRAFT | PENDING_APPROVAL | APPROVED | PARTIALLY_RECEIVED | FULLY_RECEIVED | CANCELLED.</summary>
    public string Status { get; set; } = "DRAFT";

    public DateTime PurchaseDate { get; set; } = DateTime.UtcNow;

    /// <summary>The user who approved the purchase (audit trail).</summary>
    public int? ApprovedByUserId { get; set; }

    public DateTime? ApprovedAt { get; set; }

    /// <summary>Set when every line has been fully received.</summary>
    public DateTime? ReceivedAt { get; set; }

    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

    public ApplicationUser User { get; set; } = null!;

    public ApplicationUser? ApprovedBy { get; set; }

    public Restaurant Restaurant { get; set; } = null!;

    public Supplier Supplier { get; set; } = null!;

    public ICollection<PurchaseItem> Items { get; set; } = new List<PurchaseItem>();

    public ICollection<Receiving> Receivings { get; set; } = new List<Receiving>();

    public ICollection<PurchaseReturn> Returns { get; set; } = new List<PurchaseReturn>();
}
