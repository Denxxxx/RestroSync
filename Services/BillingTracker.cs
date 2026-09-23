using Microsoft.EntityFrameworkCore;
using RestroSync.Data;
using RestroSync.Models;

namespace RestroSync.Services;

/// <summary>
/// Writes the billing chain exactly like the provided billing ERD:
/// subscriptions (org + price) → subscription_restaurants (covered branches)
/// → invoices → payments. Used by the checkout-success page and the Stripe webhook
/// so the platform admin can track plans, subscriptions, invoices and payments.
/// </summary>
public class BillingTracker
{
    private readonly AppDbContext _db;

    public BillingTracker(AppDbContext db)
    {
        _db = db;
    }

    /// <summary>Finds the DB subscription_price for a plan key + billing interval.</summary>
    public async Task<SubscriptionPrice?> FindPriceAsync(string planKey, string interval)
    {
        var intervalKey = NormalizeInterval(interval);
        return await _db.SubscriptionPrices
            .AsNoTracking()
            .OrderByDescending(p => p.PriceId) // newest Active price wins if duplicates exist
            .FirstOrDefaultAsync(p =>
                p.Plan.PlanName == planKey
                && p.BillingInterval == intervalKey
                && p.Status == "Active");
    }

    /// <summary>
    /// Maps any spelling of a billing interval used in this codebase to the value stored in
    /// subscription_prices.billing_interval ("year" / "month"). Both styles appear in callers:
    /// the UI passes "Annual"/"Monthly" (AccountController.Register), while the DB-facing
    /// helpers (ApplyDbPriceAsync) already pass "year"/"month".
    /// </summary>
    public static string NormalizeInterval(string? interval)
    {
        var value = interval?.Trim();
        if (value is null)
        {
            return "month";
        }

        return value.Equals("year", StringComparison.OrdinalIgnoreCase)
               || value.Equals("yearly", StringComparison.OrdinalIgnoreCase)
               || value.Equals("annual", StringComparison.OrdinalIgnoreCase)
               || value.Equals("annually", StringComparison.OrdinalIgnoreCase)
            ? "year"
            : "month";
    }

    /// <summary>
    /// Stripe serialises "not set" timestamps as Unix 0, which Stripe.net surfaces as
    /// 1970-01-01 (DateTime.UnixEpoch) instead of null — e.g. the period fields of a freshly
    /// created "incomplete" subscription. Treat epoch/default values as "no value" so we
    /// store NULL rather than a bogus 1970 date.
    /// </summary>
    public static DateTime? NormalizePeriod(DateTime? value) =>
        value is null || value.Value <= DateTime.UnixEpoch ? null : value;

    /// <summary>Finds an organisation's current subscription, or creates one for the given price.</summary>
    public async Task<Subscription> EnsureSubscriptionAsync(
        int orgId, int priceId, string status,
        string? customerId, string? stripeSubscriptionId,
        DateTime? periodStart, DateTime? periodEnd)
    {
        // Match the org's existing subscription: prefer the row tied to this Stripe
        // subscription, otherwise adopt the newest pending row created at registration
        // (status "incomplete" with no Stripe id yet) so activation never duplicates rows.
        var subscription = await _db.Subscriptions
            .OrderByDescending(s => s.CreatedAt)
            .FirstOrDefaultAsync(s => s.OrgId == orgId
                                      && (s.StripeSubscriptionId == stripeSubscriptionId
                                          || (string.IsNullOrEmpty(s.StripeSubscriptionId) && s.Status == "incomplete")));

        if (subscription is null)
        {
            subscription = new Subscription
            {
                OrgId = orgId,
                PriceId = priceId,
                Status = status,
                StripeCustomerId = customerId,
                StripeSubscriptionId = stripeSubscriptionId,
                StartedAt = DateTime.UtcNow,
                CurrentPeriodStart = NormalizePeriod(periodStart),
                CurrentPeriodEnd = NormalizePeriod(periodEnd),
                CreatedAt = DateTime.UtcNow,
                UpdatedAt = DateTime.UtcNow
            };
            _db.Subscriptions.Add(subscription);
        }
        else
        {
            subscription.PriceId = priceId;
            subscription.Status = status;
            subscription.StripeCustomerId = customerId;
            subscription.StripeSubscriptionId = stripeSubscriptionId;
            subscription.CurrentPeriodStart = NormalizePeriod(periodStart);
            subscription.CurrentPeriodEnd = NormalizePeriod(periodEnd);
            subscription.UpdatedAt = DateTime.UtcNow;
        }

        await _db.SaveChangesAsync();
        return subscription;
    }

    /// <summary>Adds subscription_restaurant links for every branch the organisation owns (idempotent).</summary>
    public async Task LinkRestaurantsAsync(Subscription subscription)
    {
        var orgRestaurantIds = await _db.Restaurants
            .Where(r => r.OrgId == subscription.OrgId)
            .Select(r => r.RestaurantId)
            .ToListAsync();

        var linked = await _db.SubscriptionRestaurants
            .Where(sr => sr.SubscriptionId == subscription.SubscriptionId)
            .Select(sr => sr.RestaurantId)
            .ToListAsync();

        var missing = orgRestaurantIds.Where(id => !linked.Contains(id)).ToList();
        foreach (var restaurantId in missing)
        {
            _db.SubscriptionRestaurants.Add(new SubscriptionRestaurant
            {
                SubscriptionId = subscription.SubscriptionId,
                RestaurantId = restaurantId,
                Status = "Active",
                StartedAt = DateTime.UtcNow
            });
        }

        if (missing.Count > 0)
        {
            await _db.SaveChangesAsync();
        }
    }

    /// <summary>Creates an invoice for the subscription billing period.</summary>
    public async Task<Invoice> IssueInvoiceAsync(
        Subscription subscription, string? stripeInvoiceId = null,
        decimal tax = 0m, string? periodLabel = null)
    {
        var sub = await _db.Subscriptions
            .Include(s => s.Price)
            .FirstAsync(s => s.SubscriptionId == subscription.SubscriptionId);

        var price = sub.Price;
        var discount = price.DiscountPercent > 0
            ? Math.Round(price.Price * (price.DiscountPercent / 100m), 2)
            : 0m;

        var invoice = new Invoice
        {
            SubscriptionId = sub.SubscriptionId,
            InvoiceNumber = await NextInvoiceNumberAsync(),
            BillingPeriod = periodLabel ?? $"{DateTime.UtcNow:MMM yyyy} · {price.BillingInterval}",
            Subtotal = price.Price,
            Discount = discount,
            Tax = tax,
            Total = Math.Round(price.Price - discount + tax, 2),
            Status = "Open",
            StripeInvoiceId = stripeInvoiceId,
            CreatedAt = DateTime.UtcNow
        };
        _db.Invoices.Add(invoice);
        await _db.SaveChangesAsync();
        return invoice;
    }

    /// <summary>Records a payment against an invoice and marks it paid.</summary>
    public async Task<Payment> RecordPaymentAsync(
        Invoice invoice, decimal amount, string method = "Stripe",
        string? transactionReference = null, DateTime? paidAt = null,
        string? receiptUrl = null, string? stripeChargeId = null)
    {
        // Idempotency: never record the same Stripe charge twice (the success page and the
        // webhook can both report the same purchase). Return the existing payment instead.
        if (!string.IsNullOrWhiteSpace(transactionReference))
        {
            var existingPayment = await _db.Payments
                .FirstOrDefaultAsync(p => p.TransactionReference == transactionReference);
            if (existingPayment is not null)
            {
                invoice.Status = "Paid";
                invoice.PaidAt ??= existingPayment.PaidAt;
                invoice.StripeChargeId ??= stripeChargeId;
                invoice.ReceiptUrl ??= receiptUrl;
                await _db.SaveChangesAsync();
                return existingPayment;
            }
        }

        var payment = new Payment
        {
            InvoiceId = invoice.InvoiceId,
            Amount = amount,
            PaymentMethod = method,
            TransactionReference = transactionReference,
            Status = "paid",
            PaidAt = paidAt ?? DateTime.UtcNow,
            CreatedAt = DateTime.UtcNow
        };
        _db.Payments.Add(payment);

        invoice.Status = "Paid";
        invoice.PaidAt = payment.PaidAt;
        invoice.StripeChargeId = stripeChargeId;
        invoice.ReceiptUrl = receiptUrl;
        await _db.SaveChangesAsync();
        return payment;
    }

    /// <summary>
    /// True when the subscription already has an invoice for the same calendar month (matched
    /// on the "MMM yyyy" prefix of BillingPeriod). Lets the checkout-success page and the
    /// webhook each record a charge exactly once, regardless of which runs first.
    /// </summary>
    public async Task<bool> HasInvoiceForMonthAsync(int subscriptionId, DateTime when)
    {
        var prefix = $"{when:MMM yyyy}";
        return await _db.Invoices.AnyAsync(i =>
            i.SubscriptionId == subscriptionId
            && i.BillingPeriod != null
            && i.BillingPeriod.StartsWith(prefix));
    }

    /// <summary>
    /// Overlays the DB catalogue price (subscription_prices) onto a PlanDefinition so the
    /// public pricing page and Stripe Checkout show/charge exactly what is stored in the DB.
    /// Falls back to the plan's built-in price when no active DB price exists for it.
    /// </summary>
    public async Task<PlanDefinition> ApplyDbPriceAsync(PlanDefinition plan)
    {
        var monthly = await FindPriceAsync(plan.Key, "month");
        var annual = await FindPriceAsync(plan.Key, "year");
        if (monthly is null && annual is null)
        {
            return plan;
        }

        return new PlanDefinition
        {
            Key = plan.Key,
            Name = plan.Name,
            Tagline = plan.Tagline,
            Highlight = plan.Highlight,
            BranchLimit = plan.BranchLimit,
            SeatLimit = plan.SeatLimit,
            Features = plan.Features,
            MonthlyPrice = monthly?.Price ?? plan.MonthlyPrice,
            AnnualPrice = annual?.Price ?? plan.AnnualPrice
        };
    }

    private async Task<string> NextInvoiceNumberAsync()
    {
        var count = await _db.Invoices.CountAsync();
        return $"INV-{count + 1001:D4}";
    }
}
