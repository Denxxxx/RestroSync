using RestroSync.Services;

namespace RestroSync.Models.ViewModels;

/// <summary>One row of the CRM customer list (aggregates computed live from orders/bookings).</summary>
public class CustomerRow
{
    public int CustomerId { get; set; }

    public string FullName { get; set; } = string.Empty;

    public string? Phone { get; set; }

    public string? Email { get; set; }

    public string? Tags { get; set; }

    /// <summary>Kept so the edit dialog can prefill itself straight from the row.</summary>
    public DateTime? Birthday { get; set; }

    public int? HomeRestaurantId { get; set; }

    public string? Notes { get; set; }

    public bool MarketingOptIn { get; set; }

    public string Status { get; set; } = "Active";

    /// <summary>The branch this guest usually visits.</summary>
    public string? UsualBranch { get; set; }

    /// <summary>Every branch this guest has actually been served at.</summary>
    public List<string> Branches { get; set; } = new();

    public int Visits { get; set; }

    /// <summary>How many bookings this guest has (even if they never ran a bill).</summary>
    public int Bookings { get; set; }

    public decimal Spend { get; set; }

    /// <summary>Loyalty balance — summed from the guest's ledger, never a stored number.</summary>
    public int Points { get; set; }

    /// <summary>What those points are worth in pesos, at the programme rate.</summary>
    public decimal PointsValue => LoyaltyPolicy.PesoFor(Points);

    public DateTime? LastVisitAt { get; set; }

    public DateTime? FirstSeenAt { get; set; }

    public string BranchLabel => Branches.Count == 0 ? "—" : string.Join(", ", Branches);

    /// <summary>Everything the client-side search matches on.</summary>
    public string SearchText =>
        $"{FullName} {Phone} {Email} {Tags} {UsualBranch} {BranchLabel} {Points} points".ToLowerInvariant();

    /// <summary>Guests whose last visit is older than this many days are "lapsed".</summary>
    public bool IsLapsed(int days, DateTime utcNow) =>
        LastVisitAt is DateTime last && last < utcNow.AddDays(-days);
}

/// <summary>A branch the CRM can filter or assign by.</summary>
public class CustomerBranchOption
{
    public int RestaurantId { get; set; }

    public string Name { get; set; } = string.Empty;
}

/// <summary>The organisation-wide customer list.</summary>
public class CustomerListViewModel
{
    public bool HasRestaurant { get; set; }

    public Restaurant? Restaurant { get; set; }

    /// <summary>all | new | repeat | lapsed | top | opted-in | blocked</summary>
    public string Segment { get; set; } = "all";

    public List<CustomerRow> Customers { get; set; } = new();

    public List<CustomerBranchOption> Branches { get; set; } = new();

    public int TotalCount { get; set; }

    public int NewThisMonth { get; set; }

    public int RepeatCount { get; set; }

    public int OptedInCount { get; set; }

    public int BlockedCount { get; set; }

    public decimal TotalSpend { get; set; }

    public static readonly (string Key, string Label)[] Segments =
    {
        ("all", "All customers"),
        ("new", "New (30 days)"),
        ("repeat", "Repeat guests"),
        ("lapsed", "Lapsed (90 days)"),
        ("top", "Top spenders"),
        ("opted-in", "Marketing opt-in"),
        ("blocked", "Blocked")
    };
}

/// <summary>One order in a customer's history.</summary>
public class CustomerOrderRow
{
    public int OrderId { get; set; }

    public string OrderNumber { get; set; } = string.Empty;

    public DateTime CreatedAt { get; set; }

    public string Branch { get; set; } = string.Empty;

    public string OrderType { get; set; } = string.Empty;

    public string Status { get; set; } = string.Empty;

    public string? PaymentMethod { get; set; }

    public decimal Total { get; set; }
}

/// <summary>One booking in a customer's history.</summary>
public class CustomerBookingRow
{
    public int ReservationId { get; set; }

    public DateTime StartAt { get; set; }

    public DateTime EndAt { get; set; }

    public string Branch { get; set; } = string.Empty;

    public int PartySize { get; set; }

    public string Status { get; set; } = string.Empty;
}

/// <summary>What this guest orders most.</summary>
public class CustomerFavouriteRow
{
    public string Name { get; set; } = string.Empty;

    public int Quantity { get; set; }

    public decimal Spend { get; set; }
}

/// <summary>The customer profile: who they are + everything they have done at every branch.</summary>
public class CustomerProfileViewModel
{
    public bool HasRestaurant { get; set; }

    public Restaurant? Restaurant { get; set; }

    public Customer Customer { get; set; } = null!;

    public string? UsualBranch { get; set; }

    public List<string> Branches { get; set; } = new();

    public int Visits { get; set; }

    public decimal Spend { get; set; }

    public decimal AverageTicket { get; set; }

    public DateTime? FirstVisitAt { get; set; }

    public DateTime? LastVisitAt { get; set; }

    public List<CustomerOrderRow> Orders { get; set; } = new();

    public List<CustomerBookingRow> Bookings { get; set; } = new();

    public List<CustomerFavouriteRow> Favourites { get; set; } = new();

    public List<CustomerBranchOption> BranchesOptions { get; set; } = new();

    // ---- Loyalty (the points ledger) ----

    /// <summary>Points available to spend right now.</summary>
    public int Points { get; set; }

    public decimal PointsValue => LoyaltyPolicy.PesoFor(Points);

    /// <summary>Every point this guest has ever earned, and every point they have spent.</summary>
    public int LifetimeEarned { get; set; }

    public int LifetimeRedeemed { get; set; }

    /// <summary>What the redeemed points have been worth to the guest so far.</summary>
    public decimal LifetimeRedeemedValue { get; set; }

    /// <summary>The most recent movements, newest first.</summary>
    public List<CustomerLoyaltyRow> LoyaltyEntries { get; set; } = new();

    public string BranchLabel => Branches.Count == 0 ? "—" : string.Join(", ", Branches);
}

/// <summary>One movement in a guest's loyalty ledger, as the CRM profile shows it.</summary>
public class CustomerLoyaltyRow
{
    public DateTime CreatedAt { get; set; }

    /// <summary>EARN | REDEEM | ADJUST.</summary>
    public string EntryType { get; set; } = "EARN";

    /// <summary>Signed — the balance is the sum of these.</summary>
    public int Points { get; set; }

    /// <summary>For a redemption: the peso credit the points bought.</summary>
    public decimal? PesoValue { get; set; }

    /// <summary>For an earn: what the guest spent (net of discount, tax excluded).</summary>
    public decimal? NetSpend { get; set; }

    public string? Reason { get; set; }

    public string Label => EntryType switch
    {
        "REDEEM" => "Redeemed",
        "ADJUST" => "Adjusted",
        _ => "Earned"
    };

    /// <summary>"+12" / "−100" — the sign is what staff scan for.</summary>
    public string PointsLabel => Points >= 0 ? $"+{Points}" : $"\u2212{Math.Abs(Points)}";

    public string BadgeClasses => EntryType switch
    {
        "REDEEM" => "bg-sky-100 text-sky-700 dark:bg-sky-500/15 dark:text-sky-400",
        "ADJUST" => "bg-amber-100 text-amber-700 dark:bg-amber-500/15 dark:text-amber-400",
        _ => "bg-emerald-100 text-emerald-700 dark:bg-emerald-500/15 dark:text-emerald-400"
    };

    /// <summary>What the movement was worth, and the bill or note it came from.</summary>
    public string Detail => PesoValue is decimal value && value > 0
        ? $"₱{value:N2} off · {Reason}"
        : NetSpend is decimal spend && spend > 0
            ? $"₱{spend:N2} spent · {Reason}"
            : Reason ?? string.Empty;
}
