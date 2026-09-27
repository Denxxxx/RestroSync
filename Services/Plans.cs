namespace RestroSync.Services;

/// <summary>
/// A purchasable RestroSync plan shown on the public pricing page.
/// Prices are in Philippine pesos (PHP) and stored here so billing (Stripe) and the landing page stay in sync.
/// </summary>
public sealed class PlanDefinition
{
    public required string Key { get; init; }
    public required string Name { get; init; }
    public required string Tagline { get; init; }
    public required decimal MonthlyPrice { get; init; }
    public required decimal AnnualPrice { get; init; }
    public required int BranchLimit { get; init; }
    public required int SeatLimit { get; init; }
    public required bool Highlight { get; init; }
    public required string[] Features { get; init; }

    /// <summary>Convenience for templates.</summary>
    public decimal PriceFor(string cycle) =>
        string.Equals(cycle, "Annual", StringComparison.OrdinalIgnoreCase) ? AnnualPrice : MonthlyPrice;
}

/// <summary>Static plan catalogue (single source of truth for pricing).</summary>
public static class Plans
{
    public static readonly PlanDefinition[] All =
    {
        new()
        {
            Key = "Starter", Name = "Starter", Tagline = "For a single restaurant just getting started.",
            MonthlyPrice = 1490m, AnnualPrice = 14900m, BranchLimit = 1, SeatLimit = 5, Highlight = false,
            Features = new[]
            {
                "1 branch, up to 5 staff accounts",
                "Cashier till with printable receipts",
                "Menu, categories & recipes",
                "Tables, reservations & seating",
                "Kitchen order board",
                "Inventory batches with expiry tracking",
                "Sales & stock reports"
            }
        },
        new()
        {
            Key = "Growth", Name = "Growth", Tagline = "For growing groups running a few branches.",
            MonthlyPrice = 3990m, AnnualPrice = 39900m, BranchLimit = 5, SeatLimit = 25, Highlight = true,
            Features = new[]
            {
                "Up to 5 branches, 25 staff accounts",
                "Everything in Starter",
                "Purchasing with approvals & partial deliveries",
                "Supplier price lists & goods receipts",
                "Stock transfers between branches",
                "Promotions & till discounts",
                "Reports export to PDF & CSV"
            }
        },
        new()
        {
            Key = "Scale", Name = "Scale", Tagline = "For established restaurant groups and chains.",
            MonthlyPrice = 9990m, AnnualPrice = 99900m, BranchLimit = 25, SeatLimit = 100, Highlight = false,
            Features = new[]
            {
                "Up to 25 branches, 100 staff accounts",
                "Everything in Growth",
                "Purchase requisitions with approval workflow",
                "Accounts payable aging per supplier",
                "Supplier delivery scorecards",
                "Branch-by-branch performance reporting",
                "Priority support"
            }
        }
    };

    public static PlanDefinition? Find(string? key) =>
        string.IsNullOrWhiteSpace(key)
            ? null
            : All.FirstOrDefault(p => string.Equals(p.Key, key, StringComparison.OrdinalIgnoreCase));
}
