namespace RestroSync.Models;

/// <summary>
/// Links a subscription to the restaurant branches it covers (table: subscription_restaurants).
/// Created when a tenant subscribes and whenever the owner adds a new branch.
/// </summary>
public class SubscriptionRestaurant
{
    public int SubResId { get; set; }

    public int SubscriptionId { get; set; }

    public int RestaurantId { get; set; }

    /// <summary>Active | Removed.</summary>
    public string Status { get; set; } = "Active";

    public DateTime StartedAt { get; set; } = DateTime.UtcNow;

    public Subscription Subscription { get; set; } = null!;

    public Restaurant Restaurant { get; set; } = null!;
}
