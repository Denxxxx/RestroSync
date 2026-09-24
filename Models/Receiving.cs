namespace RestroSync.Models;

/// <summary>
/// A goods-receiving document (table: receivings) — one physical delivery against
/// a purchase order. Created as DRAFT (no stock effect) and only becomes CONFIRMED
/// when the receiving clerk confirms it; confirmation is the single transactional
/// action that creates inventory batches and increases stock.
/// </summary>
public class Receiving
{
    public int ReceivingId { get; set; }

    public int RestaurantId { get; set; }

    public int PurchaseId { get; set; }

    public int SupplierId { get; set; }

    /// <summary>The user who recorded/confirmed the delivery.</summary>
    public int ReceivedByUserId { get; set; }

    /// <summary>Human-readable document number, e.g. RCV-0001 (unique per branch).</summary>
    public string ReceivingNumber { get; set; } = string.Empty;

    /// <summary>DRAFT | CONFIRMED | CANCELLED.</summary>
    public string Status { get; set; } = "DRAFT";

    /// <summary>
    /// The supplier's own invoice / reference number for this delivery, written down from their
    /// paperwork. It is what the accounts team matches the delivery against when they pay.
    /// </summary>
    public string? SupplierInvoiceNumber { get; set; }

    /// <summary>UNPAID | PARTIAL | PAID — how far this delivery has been settled with the supplier.</summary>
    public string PaymentStatus { get; set; } = "UNPAID";

    /// <summary>How much of this delivery has been paid to the supplier so far.</summary>
    public decimal AmountPaid { get; set; }

    /// <summary>Set when the delivery is marked PAID.</summary>
    public DateTime? PaidAt { get; set; }

    public string? Notes { get; set; }

    /// <summary>Set when the receiving is confirmed and stock is created.</summary>
    public DateTime? ConfirmedAt { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public Restaurant Restaurant { get; set; } = null!;

    public Purchase Purchase { get; set; } = null!;

    public Supplier Supplier { get; set; } = null!;

    public ApplicationUser ReceivedBy { get; set; } = null!;

    public ICollection<ReceivingItem> Items { get; set; } = new List<ReceivingItem>();
}
