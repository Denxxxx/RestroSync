using Stripe;
using Stripe.Checkout;

namespace RestroSync.Services;

/// <summary>
/// Thin wrapper around the Stripe.NET SDK used for subscription checkout.
/// Keys come from the "Stripe" section of appsettings.json:
///   "Stripe": { "PublishableKey": "pk_test_...", "SecretKey": "sk_test_...", "WebhookSecret": "whsec_..." }
/// Test mode is the default for this project.
/// </summary>
public class StripeService
{
    /// <summary>
    /// How long a Checkout Session stays payable before Stripe expires it. Stripe only accepts
    /// a value from 30 minutes to 24 hours, so 30 is the SHORTEST window possible (the default
    /// would be a full 24 hours). Expiring the page does not cancel the pending subscription
    /// behind it — Stripe expires that itself 23 hours after creation.
    /// </summary>
    private const int CheckoutWindowMinutes = 30;

    private readonly string _secretKey;
    private readonly string _publishableKey;
    private readonly string _webhookSecret;

    public StripeService(IConfiguration config)
    {
        var section = config.GetSection("Stripe");
        _secretKey = (section["SecretKey"] ?? string.Empty).Trim();
        _publishableKey = (section["PublishableKey"] ?? string.Empty).Trim();
        _webhookSecret = (section["WebhookSecret"] ?? string.Empty).Trim();
        StripeConfiguration.ApiKey = _secretKey;
    }

    public string PublishableKey => _publishableKey;

    public string WebhookSecret => _webhookSecret;

    public bool IsConfigured => !string.IsNullOrWhiteSpace(_secretKey) && !string.IsNullOrWhiteSpace(_publishableKey);

    /// <summary>
    /// Creates a hosted Stripe Checkout Session for a subscription (monthly or annual).
    /// Returns the session; the caller redirects the browser to <see cref="Session.Url"/>.
    /// </summary>
    public async Task<Session> CreateSubscriptionCheckoutAsync(
        string customerEmail, int? existingCustomerId, string orgSlug,
        PlanDefinition plan, string billingCycle, string successUrl, string cancelUrl,
        string? customerId = null)
    {
        if (!IsConfigured)
        {
            throw new InvalidOperationException(
                "Stripe is not configured. Add your test Secret & Publishable keys to the \"Stripe\" section of appsettings.json.");
        }

        var product = await GetOrCreateProductAsync(plan);
        var interval = string.Equals(billingCycle, "Annual", StringComparison.OrdinalIgnoreCase)
            ? "year"
            : "month";
        var price = await GetOrCreatePriceAsync(product.Id, plan, interval);

        var sessionOptions = new SessionCreateOptions
        {
            Mode = "subscription",
            SuccessUrl = successUrl,
            CancelUrl = cancelUrl,
            ClientReferenceId = orgSlug,
            AllowPromotionCodes = true,
            // Abandoned checkouts stop being payable after 30 minutes (Stripe's minimum).
            ExpiresAt = DateTime.UtcNow.AddMinutes(CheckoutWindowMinutes),
            LineItems = new List<SessionLineItemOptions>
            {
                new() { Price = price.Id, Quantity = 1 }
            },
            Metadata = new Dictionary<string, string>
            {
                ["orgSlug"] = orgSlug,
                ["plan"] = plan.Key,
                ["cycle"] = billingCycle
            },
            SubscriptionData = new SessionSubscriptionDataOptions
            {
                Metadata = new Dictionary<string, string>
                {
                    ["orgSlug"] = orgSlug,
                    ["plan"] = plan.Key,
                    ["cycle"] = billingCycle
                }
            }
        };

        if (!string.IsNullOrWhiteSpace(customerId))
        {
            // Reuse an existing Stripe customer ("cus_...") so a resumed checkout
            // reuses the same customer instead of creating a duplicate one.
            sessionOptions.Customer = customerId;
        }
        else if (existingCustomerId.HasValue)
        {
            sessionOptions.Customer = $"cus_{existingCustomerId.Value}";
        }
        else
        {
            sessionOptions.CustomerEmail = customerEmail;
        }

        var service = new SessionService();
        return await service.CreateAsync(sessionOptions);
    }

    /// <summary>Fetches a completed Checkout Session (used by the success page to activate the tenant).</summary>
    public async Task<Session?> GetSessionAsync(string sessionId)
    {
        if (!IsConfigured || string.IsNullOrWhiteSpace(sessionId))
        {
            return null;
        }

        var service = new SessionService();
        return await service.GetAsync(sessionId);
    }

    /// <summary>
    /// Billing facts Stripe knows about a paid Checkout Session (invoice, charge, receipt,
    /// billing period). Used to enrich our subscription / invoice / payment rows on the success
    /// redirect so the billing tables are complete even when the webhook isn't running.
    /// </summary>
    public sealed record CheckoutBillingInfo(
        string? InvoiceId,
        string? ChargeId,
        string? ReceiptUrl,
        DateTime? PeriodStart,
        DateTime? PeriodEnd,
        string? PaymentReference,
        decimal? AmountPaid);

    /// <summary>
    /// Reads the invoice / charge / receipt / period details for a completed Checkout Session.
    /// Best-effort: never throws, so activation is never blocked by a Stripe lookup failure.
    /// </summary>
    public async Task<CheckoutBillingInfo> GetCheckoutBillingInfoAsync(Session session)
    {
        var invoiceId = session.InvoiceId;
        string? chargeId = null;
        string? receiptUrl = null;
        DateTime? periodStart = null;
        DateTime? periodEnd = null;
        decimal? amountPaid = null;

        if (!IsConfigured)
        {
            return new CheckoutBillingInfo(invoiceId, null, null, null, null, session.PaymentIntentId, null);
        }

        try
        {
            if (!string.IsNullOrWhiteSpace(session.SubscriptionId))
            {
                var sub = await new SubscriptionService().GetAsync(session.SubscriptionId);
                periodStart = BillingTracker.NormalizePeriod(sub.CurrentPeriodStart);
                periodEnd = BillingTracker.NormalizePeriod(sub.CurrentPeriodEnd);
                invoiceId ??= sub.LatestInvoiceId;
            }

            if (!string.IsNullOrWhiteSpace(invoiceId))
            {
                var inv = await new InvoiceService().GetAsync(invoiceId);
                chargeId = inv.ChargeId;
                receiptUrl = inv.HostedInvoiceUrl;
                if (inv.AmountPaid > 0)
                {
                    amountPaid = inv.AmountPaid / 100m;
                }

                if (!string.IsNullOrWhiteSpace(inv.ChargeId))
                {
                    try
                    {
                        var charge = await new ChargeService().GetAsync(inv.ChargeId);
                        receiptUrl = charge.ReceiptUrl ?? receiptUrl;
                    }
                    catch (StripeException)
                    {
                        // Receipt lookup is best-effort.
                    }
                }
            }
        }
        catch (StripeException)
        {
            // Enrichment is best-effort — the caller still activates the organisation.
        }

        return new CheckoutBillingInfo(
            invoiceId,
            chargeId,
            receiptUrl,
            periodStart,
            periodEnd,
            chargeId ?? session.PaymentIntentId,
            amountPaid);
    }

    /// <summary>Opens the Stripe billing portal so an owner can review/manage/cancel their subscription.</summary>
    public async Task<string?> CreateBillingPortalUrlAsync(string customerId, string returnUrl)
    {
        if (!IsConfigured || string.IsNullOrWhiteSpace(customerId))
        {
            return null;
        }

        var service = new Stripe.BillingPortal.SessionService();
        var session = await service.CreateAsync(new Stripe.BillingPortal.SessionCreateOptions
        {
            Customer = customerId,
            ReturnUrl = returnUrl
        });
        return session.Url;
    }

    /// <summary>Activates a tenant organisation once Stripe reports a completed checkout/subscription.</summary>
    public async Task<string?> ActivateFromCheckoutAsync(
        string sessionId,
        Func<string, Task<Models.Organization?>> findOrgBySlug,
        Action<Models.Organization, string, string, string, DateTime?> apply)
    {
        var session = await GetSessionAsync(sessionId);
        if (session is null || session.PaymentStatus != "paid")
        {
            return null;
        }

        var slug = session.ClientReferenceId
                   ?? (session.Metadata != null && session.Metadata.TryGetValue("orgSlug", out var s) ? s : null);
        if (string.IsNullOrWhiteSpace(slug))
        {
            return null;
        }

        var org = await findOrgBySlug(slug);
        if (org is null)
        {
            return null;
        }

        var customerId = session.CustomerId; // "cus_..."
        var subscriptionId = session.SubscriptionId; // "sub_..." (nullable)
        var periodEnd = subscriptionId is not null ? await GetSubscriptionPeriodEndAsync(subscriptionId) : null;
        apply(org, customerId, subscriptionId ?? string.Empty, "active", periodEnd);
        return slug;
    }

    private async Task<DateTime?> GetSubscriptionPeriodEndAsync(string subscriptionId)
    {
        try
        {
            var sub = await new SubscriptionService().GetAsync(subscriptionId);
            return BillingTracker.NormalizePeriod(sub.CurrentPeriodEnd);
        }
        catch (StripeException)
        {
            return null;
        }
    }

    private async Task<Product> GetOrCreateProductAsync(PlanDefinition plan)
    {
        var key = $"restrosync-product-{plan.Key.ToLowerInvariant()}";
        try
        {
            var product = await new ProductService().CreateAsync(new ProductCreateOptions
            {
                Name = $"RestroSync {plan.Name}",
                Description = plan.Tagline,
                Metadata = new Dictionary<string, string> { ["plan"] = plan.Key }
            }, new RequestOptions { IdempotencyKey = key });
            return product;
        }
        catch (StripeException) when (!IsConfigured)
        {
            throw;
        }
        catch (StripeException)
        {
            // Product already exists from a previous run — fetch it by name/metadata.
            var products = await new ProductService().ListAsync(new ProductListOptions { Limit = 100 });
            var existing = products.Data.FirstOrDefault(p =>
                p.Name == $"RestroSync {plan.Name}" || (p.Metadata != null && p.Metadata.TryGetValue("plan", out var v) && v == plan.Key));
            if (existing is not null)
            {
                return existing;
            }

            // The idempotency key may be stale (e.g. the description changed) — create a
            // fresh product without one so checkout is never blocked.
            return await new ProductService().CreateAsync(new ProductCreateOptions
            {
                Name = $"RestroSync {plan.Name}",
                Description = plan.Tagline,
                Metadata = new Dictionary<string, string> { ["plan"] = plan.Key }
            });
        }
    }

    private async Task<Price> GetOrCreatePriceAsync(string productId, PlanDefinition plan, string interval)
    {
        var amount = interval == "year" ? (long)(plan.AnnualPrice * 100) : (long)(plan.MonthlyPrice * 100);

        // The idempotency key INCLUDES the amount. Stripe prices are immutable, so when the
        // catalogue price changes we must create a new price — reusing the old key would make
        // Stripe reject the request ("keys can only be reused with the same parameters").
        var key = $"restrosync-price-{plan.Key.ToLowerInvariant()}-{interval}-php-{amount}";
        var options = new PriceCreateOptions
        {
            Product = productId,
            UnitAmount = amount,
            Currency = "php",
            Recurring = new PriceRecurringOptions { Interval = interval }
        };

        try
        {
            return await new PriceService().CreateAsync(options, new RequestOptions { IdempotencyKey = key });
        }
        catch (StripeException)
        {
            // A price for this exact amount/interval may already exist — reuse it.
            var prices = await new PriceService().ListAsync(new PriceListOptions { Product = productId, Limit = 100 });
            var existing = prices.Data.FirstOrDefault(p =>
                p.Currency == "php" && p.Recurring?.Interval == interval && p.UnitAmount == amount);
            if (existing is not null)
            {
                return existing;
            }

            // Otherwise create a fresh price (no idempotency key) so the new amount is used.
            return await new PriceService().CreateAsync(options);
        }
    }
}
