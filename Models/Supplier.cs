namespace RestroSync.Models;

/// <summary>
/// Vendor/supplier (table: suppliers).
/// </summary>
public class Supplier
{
    public int SupplierId { get; set; }

    public int RestaurantId { get; set; }

    public string SupplierName { get; set; } = string.Empty;

    public string? ContactPerson { get; set; }

    public string? PhoneNumber { get; set; }

    /// <summary>Active | On hold | Inactive (soft delete).</summary>
    public string Status { get; set; } = "Active";

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

    public Restaurant Restaurant { get; set; } = null!;

    public ICollection<Purchase> Purchases { get; set; } = new List<Purchase>();

    public ICollection<PurchaseReturn> PurchaseReturns { get; set; } = new List<PurchaseReturn>();
}
