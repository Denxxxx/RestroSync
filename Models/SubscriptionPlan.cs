namespace RestroSync.Models;

/// <summary>
/// A billable RestroSync plan a tenant can subscribe to (table: subscription_plans).
/// Mirrors the public pricing catalogue; stores the plan limits (branches / users).
/// </summary>
public class SubscriptionPlan
{
    public int PlanId { get; set; }

    public string PlanName { get; set; } = string.Empty;

    public int MaxBranches { get; set; } = 1;

    public int MaxUsers { get; set; } = 5;

    /// <summary>Active | Inactive (soft delete).</summary>
    public string Status { get; set; } = "Active";

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public ICollection<SubscriptionPrice> Prices { get; set; } = new List<SubscriptionPrice>();
}
