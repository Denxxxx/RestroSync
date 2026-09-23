namespace RestroSync.Models;

/// <summary>
/// A purchasable price for a plan (table: subscription_prices). A plan has a monthly
/// and an annual price; annual prices usually carry a discount_percent.
/// </summary>
public class SubscriptionPrice
{
    public int PriceId { get; set; }

    public int PlanId { get; set; }

    /// <summary>month | year</summary>
    public string BillingInterval { get; set; } = "month";

    public decimal Price { get; set; }

    /// <summary>Discount off the monthly-equivalent, e.g. 17 for annual.</summary>
    public decimal DiscountPercent { get; set; }

    /// <summary>Active | Inactive.</summary>
    public string Status { get; set; } = "Active";

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public SubscriptionPlan Plan { get; set; } = null!;

    public ICollection<Subscription> Subscriptions { get; set; } = new List<Subscription>();
}
