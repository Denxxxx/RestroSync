using RestroSync.Services;

namespace RestroSync.Models.ViewModels;

/// <summary>
/// Payment methods the cashier till accepts. Stored on <see cref="Order.PaymentMethod"/>,
/// so the value must fit the 20 character column and stay stable — the reports page groups
/// the takings by this string.
/// </summary>
public static class CashierPaymentMethods
{
    public const string Cash = "Cash";
    public const string GCash = "GCash";
    public const string Maya = "Maya";
    public const string Card = "Card";

    public static readonly string[] All = { Cash, GCash, Maya, Card };

    /// <summary>Cash is the only method that needs an amount tendered / change back.</summary>
    public static bool IsCash(string? method) => string.Equals(method, Cash, StringComparison.OrdinalIgnoreCase);

    /// <summary>Cashless methods must quote a reference / approval number so the till can be reconciled.</summary>
    public static bool NeedsReference(string? method) => !IsCash(method);

    public static bool IsValid(string? method) =>
        !string.IsNullOrWhiteSpace(method) && All.Contains(method, StringComparer.OrdinalIgnoreCase);

    /// <summary>Short helper line shown under each method tile on the payment page.</summary>
    public static string Hint(string method) => method switch
    {
        Cash => "Counter cash · change is computed for you",
        GCash => "GCash transfer · reference number required",
        Maya => "Maya wallet · reference number required",
        Card => "Card terminal · approval code required",
        _ => string.Empty
    };
}

/// <summary>Everything the cashier's Orders list needs: filters, the orders and today's takings.</summary>
public class CashierOrdersViewModel
{
    public bool HasRestaurant { get; set; }

    public Restaurant? Restaurant { get; set; }

    public string StatusFilter { get; set; } = "All";

    public string TypeFilter { get; set; } = "All";

    public List<Order> Orders { get; set; } = new();

    public decimal TodayRevenue { get; set; }

    public int TodayOrderCount { get; set; }

    public int AwaitingPaymentCount { get; set; }

    public int OccupiedTableCount { get; set; }

    public static readonly string[] Statuses =
        { "All", "Open", "Preparing", "Ready", "Served", "Paid", "Completed", "Cancelled" };

    public static readonly string[] Types = { "All", "Dine-in", "Takeaway" };
}

/// <summary>The point-of-sale screen: what can be sold, on which table, for which booking.</summary>
public class CashierPosViewModel
{
    public Restaurant Restaurant { get; set; } = null!;

    public List<PosMenuItemRow> Menu { get; set; } = new();

    public List<PosTableRow> Tables { get; set; } = new();

    public List<PosReservationRow> Reservations { get; set; } = new();

    /// <summary>Preselected reservation id when the cashier starts an order from the reservations board.</summary>
    public int? ReservationId { get; set; }

    public string OrderType { get; set; } = "Dine-in";

    /// <summary>
    /// Dishes withheld from the grid because the branch cannot make a single serving of them right now
    /// (an ingredient is too low). They are surfaced as a warning instead of being sold and then
    /// refused at billing time with "cannot complete the order — not enough ingredients".
    /// </summary>
    public List<PosMenuItemRow> UnavailableItems { get; set; } = new();

    /// <summary>
    /// The ingredient maths for the browser: on-hand stock per inventory item, each dish's recipe, and
    /// the reason a dish is withheld. It lets the till deduct the cart from the estimate LIVE (nobody
    /// has to wait for a round trip) while the database stays untouched — stock really moves only when
    /// the bill is settled.
    /// </summary>
    public string AvailabilityJson { get; set; } = "{}";

    public List<string> Categories => Menu.Select(m => m.Category).Distinct().OrderBy(c => c).ToList();
}

/// <summary>One sellable menu item on the POS grid.</summary>
public class PosMenuItemRow
{
    public int MenuItemId { get; set; }

    public string Name { get; set; } = string.Empty;

    public string Category { get; set; } = "Uncategorised";

    public decimal Price { get; set; }

    public int PreparationTime { get; set; }

    /// <summary>
    /// The dish photo shown on the till's menu card. Always usable: a dish with no photo of its own
    /// resolves to the shared placeholder rather than a broken image.
    /// </summary>
    public string ImageUrl { get; set; } = MenuImages.Placeholder;
    public Dictionary<int, int> Recipe { get; set; } = new();

    /// <summary>
    /// How many servings today's on-hand ingredients still allow, after nothing but the kitchen's own
    /// stock is taken into account. Null when the dish has no recipe (nothing to run out of).
    /// </summary>
    public int? MaxPortions { get; set; }

    /// <summary>Why the dish cannot be made right now (null when it can).</summary>
    public string? UnavailableReason { get; set; }
}

/// <summary>One table the cashier can open a dine-in order on.</summary>
public class PosTableRow
{
    public int TableId { get; set; }

    public string TableNumber { get; set; } = string.Empty;

    public int Capacity { get; set; }

    public string Status { get; set; } = "Available";

    public bool IsFree => Status is not "Occupied";
}

/// <summary>A booking the cashier can attach an order to.</summary>
public class PosReservationRow
{
    public int ReservationId { get; set; }

    public string GuestName { get; set; } = string.Empty;

    public string? GuestPhone { get; set; }

    public int PartySize { get; set; }

    public DateTime StartAt { get; set; }

    /// <summary>When the table is released again — the booking's own length of stay.</summary>
    public DateTime EndAt { get; set; }

    public string Status { get; set; } = "Confirmed";

    public string TableLabel { get; set; } = string.Empty;

    public int? TableId { get; set; }

    /// <summary>"Sep 23, 7:00 PM – 10:00 PM" — the window this booking holds its table for.</summary>
    public string WindowLabel =>
        $"{StartAt.ToLocalTime():MMM d, h:mm tt} – {EndAt.ToLocalTime():h:mm tt}";
}

/// <summary>
/// A promotion the till can offer on one bill, already priced: <see cref="Amount"/> is what it would
/// take off THIS bill, so the cashier never has to work out a percentage in their head.
/// </summary>
public class PromotionOption
{
    public int PromotionId { get; set; }

    public string Name { get; set; } = string.Empty;

    public string? Code { get; set; }

    /// <summary>Percent | Fixed.</summary>
    public string DiscountType { get; set; } = "Percent";

    public decimal DiscountValue { get; set; }

    /// <summary>What this promotion takes off the bill it was priced against.</summary>
    public decimal Amount { get; set; }

    /// <summary>The offer itself, e.g. "10% off" — for the picker."</summary>
    public string Label => DiscountType == "Fixed"
        ? $"₱{DiscountValue:N2} off"
        : $"{DiscountValue:0.##}% off";

    /// <summary>"Weekend Saver (WEEKEND10)" — name plus the code staff quote.</summary>
    public string DisplayName => string.IsNullOrWhiteSpace(Code) ? Name : $"{Name} ({Code})";
}

/// <summary>
/// The loyalty position of the guest this bill belongs to — what the till shows and what
/// "redeem points" acts on. Null on a bill with no CRM customer (an anonymous walk-in).
/// </summary>
public class LoyaltyPanel
{
    public int CustomerId { get; set; }

    public string CustomerName { get; set; } = string.Empty;

    /// <summary>A blocked guest may earn, but may not spend — same rule as the other blocked screens.</summary>
    public bool Blocked { get; set; }

    /// <summary>Points available right now.</summary>
    public int Balance { get; set; }

    public decimal BalanceValue => LoyaltyPolicy.PesoFor(Balance);

    /// <summary>Points this bill is already spending (0 = none).</summary>
    public int PointsRedeemed { get; set; }

    /// <summary>What those points took off the bill.</summary>
    public decimal RedeemedValue { get; set; }

    /// <summary>What the guest will earn once this bill is paid.</summary>
    public int PointsToEarn { get; set; }

    public bool CanRedeem => !Blocked && Balance >= LoyaltyPolicy.MinRedeemPoints;

    /// <summary>The most this bill could use: the balance, or what the subtotal can absorb.</summary>
    public int MaxRedeemable(decimal subtotal)
    {
        var capped = Math.Min(Balance, LoyaltyPolicy.PointsForAmount(subtotal));
        return Math.Max(0, capped);
    }
}

/// <summary>The bill / receipt for one order, with the menu needed by the "add item" control.</summary>
public class CashierBillViewModel
{
    public Restaurant Restaurant { get; set; } = null!;

    public Order Order { get; set; } = null!;

    public List<PosMenuItemRow> Menu { get; set; } = new();

    /// <summary>Promotions this bill can avail right now, best offer first (empty on a closed bill).</summary>
    public List<PromotionOption> EligiblePromotions { get; set; } = new();

    /// <summary>The guest's loyalty position, when the bill has a CRM customer on it.</summary>
    public LoyaltyPanel? Loyalty { get; set; }

    public string? ReservationLabel { get; set; }

    /// <summary>Paid or cancelled bills can no longer be edited.</summary>
    public bool IsClosed => Order.Status is "Paid" or "Completed" or "Cancelled";

    public bool CanTakePayment => Order.Status is not ("Paid" or "Completed" or "Cancelled");
}

/// <summary>The take-payment screen for one bill.</summary>
public class CashierPaymentViewModel
{
    public Restaurant Restaurant { get; set; } = null!;

    public Order Order { get; set; } = null!;

    public string Method { get; set; } = CashierPaymentMethods.Cash;

    /// <summary>Promotions this bill can still avail, priced against it, best offer first.</summary>
    public List<PromotionOption> EligiblePromotions { get; set; } = new();

    /// <summary>The guest's loyalty position, so the pay screen can name the redemption and the earn.</summary>
    public LoyaltyPanel? Loyalty { get; set; }

    /// <summary>Amount typed into the cash field before it is posted (null ⇒ exact total).</summary>
    public decimal? Tendered { get; set; }

    /// <summary>Reference / approval number kept on a validation error so the form stays filled in.</summary>
    public string? Reference { get; set; }
}

/// <summary>The reservations board for the cashier: floor plan, booking list and today's arrivals.</summary>
public class CashierReservationsViewModel
{
    public bool HasRestaurant { get; set; }

    public Restaurant? Restaurant { get; set; }

    public List<RestaurantTable> Tables { get; set; } = new();

    public List<Reservation> Reservations { get; set; } = new();

    public int TodayCount { get; set; }

    public int ConfirmedCount { get; set; }

    public int SeatedCount { get; set; }

    public int AvailableTableCount { get; set; }
}
