namespace RestroSync.Models;

/// <summary>
/// A customer of the ORGANISATION (table: customers) — ONE row per person, shared by every branch
/// of the tenant, so a guest who visits two branches is still a single customer. The branch stays a
/// DIMENSION of their behaviour (<see cref="HomeRestaurantId"/>, plus the orders/bookings that link
/// back to them), never the owner of the record.
///
/// Identity rule: the mobile number is the key (normalized to 11 digits, unique per organisation).
/// A record is only created when a phone or an email is supplied — a bare name from a take-away
/// order would otherwise fill the CRM with one-off rows. Uniqueness is per tenant, never global:
/// the same person may legitimately be a customer of two different restaurant groups on the platform.
///
/// Visits / lifetime spend / last visit are NOT stored here — they are aggregated from the linked
/// orders and bookings when the CRM pages are rendered, so they can never drift out of date.
/// </summary>
public class Customer
{
    public int CustomerId { get; set; }

    /// <summary>Owning tenant. Every CRM query must be scoped by this — never by branch.</summary>
    public int OrgId { get; set; }

    public string FirstName { get; set; } = string.Empty;

    public string? LastName { get; set; }

    /// <summary>Normalized 11-digit mobile number — the identity key (unique per organisation).</summary>
    public string? Phone { get; set; }

    /// <summary>Secondary key (unique per organisation when set).</summary>
    public string? Email { get; set; }

    public DateTime? Birthday { get; set; }

    /// <summary>Free-text CRM notes ("allergic to nuts", "prefers the window table").</summary>
    public string? Notes { get; set; }

    /// <summary>Comma-separated free-text tags ("vip", "regular", "delivery").</summary>
    public string? Tags { get; set; }

    /// <summary>May the restaurant send them marketing? Recorded explicitly, never assumed.</summary>
    public bool MarketingOptIn { get; set; }

    /// <summary>Branch they usually visit — affinity only. SetNull, so removing a branch keeps the customer.</summary>
    public int? HomeRestaurantId { get; set; }

    /// <summary>Active | Blocked. Customers are never deleted — they are referenced by sales history.</summary>
    public string Status { get; set; } = "Active";

    public DateTime? FirstSeenAt { get; set; }

    public DateTime? LastSeenAt { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public DateTime? UpdatedAt { get; set; }

    public Organization Organization { get; set; } = null!;

    public Restaurant? HomeRestaurant { get; set; }

    public ICollection<Order> Orders { get; set; } = new List<Order>();

    public ICollection<Reservation> Reservations { get; set; } = new List<Reservation>();

    /// <summary>
    /// The guest's loyalty movements. The balance is the SUM of these — never a stored number — so it
    /// always reconciles with the bills and adjustments that produced it.
    /// </summary>
    public ICollection<LoyaltyEntry> LoyaltyEntries { get; set; } = new List<LoyaltyEntry>();

    /// <summary>Display label. Read-only on purpose: EF does not map it (there is no such column).</summary>
    public string FullName =>
        string.IsNullOrWhiteSpace(LastName) ? FirstName : $"{FirstName} {LastName}".Trim();
}
