namespace RestroSync.Models;

/// <summary>
/// A restaurant promotion/discount (table: promotions). Scoped to a branch and
/// optionally targeted at a single menu item. The promotions table is an
/// extension to the core ERD (the ERD has no promotions table) so managers can
/// run percentage or fixed-amount offers on a schedule.
/// </summary>
public class Promotion
{
    public int PromotionId { get; set; }

    public int RestaurantId { get; set; }

    public string PromotionName { get; set; } = string.Empty;

    /// <summary>Optional short code shown to staff (e.g. WEEKEND10).</summary>
    public string? Code { get; set; }

    public string? Description { get; set; }

    /// <summary>Percent | Fixed — how DiscountValue is interpreted.</summary>
    public string DiscountType { get; set; } = "Percent";

    public decimal DiscountValue { get; set; }

    /// <summary>Minimum order subtotal before the promotion applies (0 = no minimum).</summary>
    public decimal MinOrderAmount { get; set; }

    /// <summary>Optional single menu item the promotion applies to (null = whole menu).</summary>
    public int? MenuItemId { get; set; }

    public DateTime? StartDate { get; set; }

    public DateTime? EndDate { get; set; }

    /// <summary>Active | Inactive (soft delete).</summary>
    public string Status { get; set; } = "Active";

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

    public Restaurant Restaurant { get; set; } = null!;

    public MenuItem? MenuItem { get; set; }
}
