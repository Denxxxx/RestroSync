namespace RestroSync.Models;

/// <summary>
/// Purchase order header (table: purchases). user_id references AspNetUsers.Id
/// (the signed-in admin who created the order).
/// </summary>
public class Purchase
{
    public int PurchaseId { get; set; }

    public int UserId { get; set; }

    public int SupplierId { get; set; }

    public string PurchaseNumber { get; set; } = string.Empty;

    public decimal TotalAmount { get; set; }

    /// <summary>Draft | Pending | Received | Cancelled.</summary>
    public string Status { get; set; } = "Draft";

    public DateTime PurchaseDate { get; set; } = DateTime.UtcNow;

    public ApplicationUser User { get; set; } = null!;

    public Supplier Supplier { get; set; } = null!;

    public ICollection<PurchaseItem> Items { get; set; } = new List<PurchaseItem>();
}
