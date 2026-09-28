namespace RestroSync.Models;

/// <summary>
/// An invoice for a subscription billing period (table: invoices). Generated when a
/// tenant pays via Stripe; lets the platform admin track invoicing per tenant.
/// </summary>
public class Invoice
{
    public int InvoiceId { get; set; }

    public int SubscriptionId { get; set; }

    public string InvoiceNumber { get; set; } = string.Empty;

    /// <summary>Human label of the billed period, e.g. "Sep 2026 · annual".</summary>
    public string? BillingPeriod { get; set; }

    public decimal Subtotal { get; set; }

    public decimal Discount { get; set; }

    public decimal Tax { get; set; }

    public decimal Total { get; set; }

    /// <summary>Draft | Open | Paid | Void | Uncollectible.</summary>
    public string Status { get; set; } = "Open";

    // ---- Stripe references (nullable extras) ----
    public string? StripeInvoiceId { get; set; }

    public string? StripeChargeId { get; set; }

    public string? ReceiptUrl { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public DateTime? PaidAt { get; set; }

    /// <summary>
    /// When the receipt email was accepted by the email provider (null = not sent yet). A payment can be
    /// recorded by both the Checkout success page and the Stripe webhook, so this marker is what
    /// keeps the owner from getting the same receipt twice.
    /// </summary>
    public DateTime? ReceiptEmailedAt { get; set; }

    public Subscription Subscription { get; set; } = null!;

    public ICollection<Payment> Payments { get; set; } = new List<Payment>();
}
