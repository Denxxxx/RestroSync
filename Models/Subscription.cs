namespace RestroSync.Models;

/// <summary>
/// A tenant organisation's active subscription (table: subscriptions).
/// References the organisation and the chosen subscription_price. Status + billing
/// period are kept in sync with Stripe.
/// </summary>
public class Subscription
{
    public int SubscriptionId { get; set; }

    public int OrgId { get; set; }

    public int PriceId { get; set; }

    /// <summary>incomplete | trialing | active | past_due | canceled | unpaid.</summary>
    public string Status { get; set; } = "incomplete";

    public DateTime StartedAt { get; set; } = DateTime.UtcNow;

    public DateTime? CurrentPeriodStart { get; set; }

    public DateTime? CurrentPeriodEnd { get; set; }

    // ---- Stripe references (nullable extras kept for webhook matching) ----
    public string? StripeCustomerId { get; set; }

    public string? StripeSubscriptionId { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

    public Organization Organization { get; set; } = null!;

    public SubscriptionPrice Price { get; set; } = null!;

    public ICollection<SubscriptionRestaurant> SubscriptionRestaurants { get; set; } = new List<SubscriptionRestaurant>();

    public ICollection<Invoice> Invoices { get; set; } = new List<Invoice>();
}
