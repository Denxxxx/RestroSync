namespace RestroSync.Models;

/// <summary>
/// A tenant on the RestroSync platform (table: organizations). A business/company
/// that rents RestroSync and owns one or more restaurant branches (restaurants).
/// Holds the SaaS subscription/billing state (Stripe).
/// </summary>
public class Organization
{
    public int OrgId { get; set; }

    public string OrgName { get; set; } = string.Empty;

    /// <summary>Unique URL-safe slug (used as an identifier when talking to Stripe).</summary>
    public string Slug { get; set; } = string.Empty;

    /// <summary>Pending | Trial | Active | Suspended | Cancelled.</summary>
    public string Status { get; set; } = "Pending";

    // ---- SaaS plan / billing (Stripe) ----
    /// <summary>Starter | Growth | Scale (see the public pricing page).</summary>
    public string Plan { get; set; } = "Starter";

    /// <summary>Monthly | Annual.</summary>
    public string BillingCycle { get; set; } = "Monthly";

    public string? StripeCustomerId { get; set; }

    public string? StripeSubscriptionId { get; set; }

    /// <summary>Stripe subscription status: incomplete | active | trialing | past_due | canceled | unpaid.</summary>
    public string SubscriptionStatus { get; set; } = "incomplete";

    /// <summary>Maximum number of restaurant branches allowed by the plan.</summary>
    public int BranchLimit { get; set; } = 1;

    /// <summary>Maximum number of staff seats allowed by the plan.</summary>
    public int SeatLimit { get; set; } = 5;

    public DateTime? TrialEndsAt { get; set; }

    /// <summary>End of the currently billed period.</summary>
    public DateTime? CurrentPeriodEnd { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public DateTime? ActivatedAt { get; set; }

    // ===================== Derived subscription state (UI + enforcement) =====================

    /// <summary>
    /// Computes the effective, user-facing subscription state from the org status, the Stripe
    /// subscription status and the current billing period.
    /// One of: active | expired | payment_required | inactive | pending | suspended | cancelled.
    /// </summary>
    public string EffectiveSubscriptionState(DateTime utcNow)
    {
        if (Status == "Suspended") return "suspended";
        if (Status == "Cancelled") return "cancelled";

        var sub = (SubscriptionStatus ?? string.Empty).Trim().ToLowerInvariant();
        if (Status != "Active")
        {
            return "pending"; // payment not completed yet
        }

        switch (sub)
        {
            case "incomplete":
            case "unpaid":
                return "payment_required";
            case "canceled":
            case "uncollectible":
            case "past_due":
                return "inactive";
            case "active":
            case "trialing":
                if (CurrentPeriodEnd.HasValue && CurrentPeriodEnd.Value < utcNow)
                {
                    return "expired";
                }
                return "active";
            default:
                return "pending";
        }
    }

    /// <summary>True when the organisation may use its restaurant features.</summary>
    public bool SubscriptionIsActive() => EffectiveSubscriptionState(DateTime.UtcNow) == "active";

    /// <summary>Human explanation shown when the organisation can't use its features (null when active).</summary>
    public string? SubscriptionProblemMessage()
    {
        var state = EffectiveSubscriptionState(DateTime.UtcNow);
        return state switch
        {
            "active" => null,
            "pending" => "Your subscription hasn't been activated yet. Complete your payment to get started.",
            "payment_required" => "Your payment is incomplete. Please finish paying to keep using RestroSync.",
            "expired" => "Your subscription period has ended. Please renew to continue using RestroSync.",
            "inactive" => "Your subscription is inactive. Please renew to continue using RestroSync.",
            "suspended" => "Your organisation has been suspended. Contact RestroSync support to restore access.",
            "cancelled" => "Your subscription was cancelled. Subscribe again to reactivate your organisation.",
            _ => "Your subscription is not active. Please renew to continue."
        };
    }

    public ICollection<OrganizationMember> Members { get; set; } = new List<OrganizationMember>();

    public ICollection<Restaurant> Restaurants { get; set; } = new List<Restaurant>();

    public ICollection<Subscription> Subscriptions { get; set; } = new List<Subscription>();
}
