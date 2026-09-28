namespace RestroSync.Models;

/// <summary>
/// One movement in a guest's loyalty account (table: loyalty_entries).
///
/// Kept as a LEDGER, not as a points column on <see cref="Customer"/>: the balance is SUM(Points) for
/// that customer, so it can never drift away from the history that produced it — the same reasoning as
/// inventory_movements for stock, and the same "no cached roll-ups" rule the CRM already follows.
///
/// The ledger only moves when money actually changes hands. A bill that merely HAS points applied
/// carries the number on the order (orders.PointsRedeemed) and nothing is written here until the sale
/// settles — so voiding an unpaid bill costs nobody anything.
///
/// EntryType: EARN (+ points for a settled bill) | REDEEM (− points spent at the till) |
/// ADJUST (a manager's goodwill or correction, positive or negative).
/// </summary>
public class LoyaltyEntry
{
    public int LoyaltyEntryId { get; set; }

    /// <summary>Owning tenant — the SAME scope as the customer book, never per branch.</summary>
    public int OrgId { get; set; }

    public int CustomerId { get; set; }

    /// <summary>The branch where it happened (a dimension of the record, like on an order).</summary>
    public int? RestaurantId { get; set; }

    /// <summary>The bill that earned or spent the points. Null on a manual adjustment.</summary>
    public int? OrderId { get; set; }

    /// <summary>EARN | REDEEM | ADJUST.</summary>
    public string EntryType { get; set; } = "EARN";

    /// <summary>Signed: positive earns, negative spends. The balance is the sum of these.</summary>
    public int Points { get; set; }

    /// <summary>For EARN: what the guest actually spent (subtotal − discount, tax excluded).</summary>
    public decimal? NetSpend { get; set; }

    /// <summary>For REDEEM: the peso credit the points bought (points × the policy rate).</summary>
    public decimal? PesoValue { get; set; }

    /// <summary>Plain-language note — the order number, or why a manager adjusted the balance.</summary>
    public string? Reason { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public Customer Customer { get; set; } = null!;

    public Order? Order { get; set; }

    public Restaurant? Restaurant { get; set; }
}
