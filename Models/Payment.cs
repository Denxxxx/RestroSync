namespace RestroSync.Models;

/// <summary>
/// A payment received for an invoice (table: payments). Written after a successful
/// Stripe transaction so the admin can see how/when each invoice was paid.
/// </summary>
public class Payment
{
    public int PaymentId { get; set; }

    public int InvoiceId { get; set; }

    public decimal Amount { get; set; }

    /// <summary>Cash | Card | Stripe | etc.</summary>
    public string PaymentMethod { get; set; } = "Stripe";

    /// <summary>Stripe charge / payment intent reference.</summary>
    public string? TransactionReference { get; set; }

    /// <summary>paid | pending | failed | refunded.</summary>
    public string Status { get; set; } = "paid";

    public DateTime PaidAt { get; set; } = DateTime.UtcNow;

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public Invoice Invoice { get; set; } = null!;
}
