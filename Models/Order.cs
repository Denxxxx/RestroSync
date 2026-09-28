namespace RestroSync.Models;

/// <summary>
/// A sales order (table: orders). Created by a cashier/manager for a table,
/// a reservation, or a takeaway/delivery.
/// </summary>
public class Order
{
    public int OrderId { get; set; }

    /// <summary>User (cashier/manager) who created the order.</summary>
    public int UserId { get; set; }

    public int? ReservationId { get; set; }

    public int? TableId { get; set; }

    public int RestaurantId { get; set; }

    public string OrderNumber { get; set; } = string.Empty;

    /// <summary>Dine-in | Takeaway | Delivery.</summary>
    public string OrderType { get; set; } = "Dine-in";

    /// <summary>Open | Preparing | Ready | Served | Paid | Completed | Cancelled.</summary>
    public string Status { get; set; } = "Open";

    public decimal Subtotal { get; set; }

    /// <summary>
    /// Taken off the subtotal before tax. It carries the value of <see cref="PromotionId"/>, a
    /// hand-typed discount, or <see cref="PointsRedeemed"/> — never more than one (applying any of
    /// them clears the others), so a bill can never stack discounts.
    /// </summary>
    public decimal Discount { get; set; }

    public decimal Tax { get; set; }

    public decimal Total { get; set; }

    /// <summary>Cash | GCash | Maya | Card.</summary>
    public string? PaymentMethod { get; set; }

    /// <summary>Reference / approval number for a cashless payment (GCash, Maya, card terminal).</summary>
    public string? PaymentReference { get; set; }

    /// <summary>Guest name for take-away orders so the counter can call the order out.</summary>
    public string? CustomerName { get; set; }

    /// <summary>Free-text note for the kitchen or the till (e.g. "no onions").</summary>
    public string? Notes { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public DateTime? PaidAt { get; set; }

    /// <summary>The promotion the guest availed (null = no promotion, or a manual discount).</summary>
    public int? PromotionId { get; set; }

    /// <summary>
    /// Loyalty points the guest is spending on this bill (0 = none). Only a RESERVATION: the ledger is
    /// not touched until the bill is paid, so voiding an unpaid bill costs the guest nothing. Like a
    /// promotion it lives in the single <see cref="Discount"/> slot — applying a promotion or a manual
    /// discount clears it, and redeeming points clears them.
    /// </summary>
    public int PointsRedeemed { get; set; }

    /// <summary>
    /// The CRM customer this sale belongs to. Null for an anonymous walk-in — a customer row is only
    /// created when the guest gives a phone number or an email. SetNull on delete, so a customer can
    /// never take a sale with them. <see cref="CustomerName"/> stays as the free-text name printed on
    /// the receipt (and as the label for walk-ins with no CRM record).
    /// </summary>
    public int? CustomerId { get; set; }

    public Customer? Customer { get; set; }

    public ApplicationUser User { get; set; } = null!;

    public Reservation? Reservation { get; set; }

    public Promotion? Promotion { get; set; }

    public RestaurantTable? Table { get; set; }

    public Restaurant Restaurant { get; set; } = null!;

    public ICollection<OrderItem> Items { get; set; } = new List<OrderItem>();
}
