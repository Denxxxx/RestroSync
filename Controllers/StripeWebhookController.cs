using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using RestroSync.Data;
using RestroSync.Services;
using Stripe;
using Stripe.Checkout;

namespace RestroSync.Controllers;

/// <summary>
/// Stripe webhook endpoint. Keeps the ERD billing chain in sync: subscriptions →
/// subscription_restaurants → invoices → payments, plus the organisation status.
/// During local development the PaymentSuccess page also records billing, so a
/// reachable webhook is not required to test the flow.
/// </summary>
[Route("api/webhooks/stripe")]
public class StripeWebhookController : Controller
{
    private readonly AppDbContext _db;
    private readonly StripeService _stripe;
    private readonly BillingTracker _tracker;
    private readonly BillingMailer _billingMailer;
    private readonly ILogger<StripeWebhookController> _logger;

    public StripeWebhookController(AppDbContext db, StripeService stripe, BillingTracker tracker,
        BillingMailer billingMailer, ILogger<StripeWebhookController> logger)
    {
        _db = db;
        _stripe = stripe;
        _tracker = tracker;
        _billingMailer = billingMailer;
        _logger = logger;
    }

    [HttpPost]
    [AllowAnonymous]
    [IgnoreAntiforgeryToken]
    public async Task<IActionResult> Index()
    {
        var json = await new StreamReader(Request.Body).ReadToEndAsync();
        var signature = Request.Headers["Stripe-Signature"].ToString();

        if (string.IsNullOrWhiteSpace(_stripe.WebhookSecret))
        {
            _logger.LogWarning("Stripe webhook secret is not configured — skipping webhook verification.");
            return Ok();
        }

        // 1) SECURITY GATE — verify the signature first. An unverifiable event is rejected
        //    with 400 (no retry) and never reaches any handler. Never process unsigned payloads.
        Event evt;
        try
        {
            // throwOnApiVersionMismatch:false — the Stripe CLI forwards the account's
            // latest API version (e.g. 2026-08-26.dahlia) while Stripe.net is pinned to an
            // older version. We only read stable fields, so accept the newer version instead
            // of rejecting every event with a version-mismatch exception.
            evt = EventUtility.ConstructEvent(json, signature, _stripe.WebhookSecret,
                throwOnApiVersionMismatch: false);
        }
        catch (StripeException ex)
        {
            _logger.LogError(ex, "Invalid Stripe webhook signature.");
            return BadRequest();
        }
        catch (Exception ex)
        {
            // Stripe.net's own event converter can throw something other than a StripeException
            // when a payload does not match the model it expects (seen: a NullReferenceException
            // inside EventConverter). An unparseable payload is the SENDER's problem, so answer 400
            // instead of a 500 — a 500 makes Stripe retry the same bad event for days.
            _logger.LogError(ex, "Could not parse the Stripe webhook payload.");
            return BadRequest();
        }

        // 2) Process the verified event. Any failure while writing the billing chain is logged
        //    (event type + id only, never the payload) and surfaced as a 500 so Stripe retries
        //    the delivery. This is safe because all BillingTracker writes are idempotent
        //    (EnsureSubscription/LinkRestaurants/RecordPayment guard against duplicates).
        try
        {
            switch (evt.Type)
            {
                case "checkout.session.completed":
                    await HandleCheckoutCompletedAsync((Session)evt.Data.Object);
                    break;
                case "invoice.paid":
                    await HandleInvoicePaidAsync((Invoice)evt.Data.Object);
                    break;
                case "customer.subscription.updated":
                case "customer.subscription.created":
                    await HandleSubscriptionChangedAsync((Subscription)evt.Data.Object);
                    break;
                case "customer.subscription.deleted":
                    await HandleSubscriptionDeletedAsync((Subscription)evt.Data.Object);
                    break;
            }

            return Ok();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex,
                "Stripe webhook processing failed for event {EventType} ({EventId}).",
                evt.Type, evt.Id);
            return StatusCode(StatusCodes.Status500InternalServerError);
        }
    }

    private async Task HandleCheckoutCompletedAsync(Session session)
    {
        var slug = session.ClientReferenceId
                   ?? (session.Metadata != null && session.Metadata.TryGetValue("orgSlug", out var s) ? s : null);
        if (string.IsNullOrWhiteSpace(slug))
        {
            return;
        }

        var org = await _db.Organizations.FirstOrDefaultAsync(o => o.Slug == slug);
        if (org is null)
        {
            return;
        }

        var plan = session.Metadata != null && session.Metadata.TryGetValue("plan", out var pl) && !string.IsNullOrWhiteSpace(pl) ? pl : org.Plan;
        var cycle = session.Metadata != null && session.Metadata.TryGetValue("cycle", out var cy) && !string.IsNullOrWhiteSpace(cy) ? cy : org.BillingCycle;

        org.Status = "Active";
        org.SubscriptionStatus = "active";
        org.ActivatedAt = DateTime.UtcNow;
        org.StripeCustomerId = session.CustomerId;
        org.StripeSubscriptionId = session.SubscriptionId;
        await _db.SaveChangesAsync();

        var price = await _tracker.FindPriceAsync(plan, cycle);
        if (price is null)
        {
            return;
        }

        var sub = await _tracker.EnsureSubscriptionAsync(org.OrgId, price.PriceId, "active",
            session.CustomerId, session.SubscriptionId, null, null);
        await _tracker.LinkRestaurantsAsync(sub);

        // Idempotent: the success page and repeated webhook deliveries can also reach this
        // for the same purchase — only record one invoice/payment per calendar month.
        if (!await _tracker.HasInvoiceForMonthAsync(sub.SubscriptionId, DateTime.UtcNow))
        {
            var invoice = await _tracker.IssueInvoiceAsync(sub, null, 0m, $"{DateTime.UtcNow:MMM yyyy} · {cycle}");
            await _tracker.RecordPaymentAsync(invoice, invoice.Total, "Stripe", session.PaymentIntentId, DateTime.UtcNow);

            // Receipt for the owner. Renewals arrive HERE and never touch the success page, so the
            // webhook is the only place a recurring payment can be emailed from.
            await _billingMailer.SendReceiptIfNeededAsync(invoice.InvoiceId, PublicUrl.BaseUrl(Request));
        }
    }

    private async Task HandleInvoicePaidAsync(Invoice invoice)
    {
        if (string.IsNullOrWhiteSpace(invoice.SubscriptionId))
        {
            return;
        }

        var org = await _db.Organizations.FirstOrDefaultAsync(o => o.StripeSubscriptionId == invoice.SubscriptionId);
        if (org is null)
        {
            return;
        }

        var price = await _tracker.FindPriceAsync(org.Plan, org.BillingCycle);
        if (price is null)
        {
            return;
        }

        var sub = await _tracker.EnsureSubscriptionAsync(org.OrgId, price.PriceId, "active",
            org.StripeCustomerId, invoice.SubscriptionId, invoice.PeriodStart, invoice.PeriodEnd);
        await _tracker.LinkRestaurantsAsync(sub);

        var paidWhen = invoice.StatusTransitions?.PaidAt ?? DateTime.UtcNow;
        var existingInvoice = await _db.Invoices.FirstOrDefaultAsync(i =>
            i.SubscriptionId == sub.SubscriptionId
            && (i.StripeInvoiceId == invoice.Id
                || (i.BillingPeriod != null && i.BillingPeriod.StartsWith($"{paidWhen:MMM yyyy}"))));
        var amount = invoice.AmountPaid / 100m;
        if (existingInvoice is null)
        {
            if (amount > 0)
            {
                var issued = await _tracker.IssueInvoiceAsync(sub, invoice.Id, 0m,
                    $"{paidWhen:MMM yyyy} · {price.BillingInterval}");
                await _tracker.RecordPaymentAsync(issued, amount, "Stripe",
                    invoice.ChargeId ?? invoice.Id, paidWhen,
                    invoice.HostedInvoiceUrl, invoice.ChargeId);

                await _billingMailer.SendReceiptIfNeededAsync(issued.InvoiceId, PublicUrl.BaseUrl(Request));
            }
        }
        else
        {
            // Reconcile with an invoice the success page / checkout handler already created:
            // attach the real Stripe ids and mark it paid instead of creating a duplicate.
            existingInvoice.StripeInvoiceId ??= invoice.Id;
            existingInvoice.StripeChargeId ??= invoice.ChargeId;
            existingInvoice.ReceiptUrl ??= invoice.HostedInvoiceUrl;
            if (existingInvoice.Status != "Paid" && amount > 0)
            {
                await _tracker.RecordPaymentAsync(existingInvoice, amount, "Stripe",
                    invoice.ChargeId ?? invoice.Id, paidWhen,
                    invoice.HostedInvoiceUrl, invoice.ChargeId);
            }
            else
            {
                await _db.SaveChangesAsync();
            }

            // Already-recorded invoice (the success page got there first): the receipt marker on the
            // row decides — if it was never emailed, this is the last chance to send it.
            await _billingMailer.SendReceiptIfNeededAsync(existingInvoice.InvoiceId, PublicUrl.BaseUrl(Request));
        }
    }

    private async Task HandleSubscriptionChangedAsync(Subscription subscription)
    {
        var org = await _db.Organizations.FirstOrDefaultAsync(o => o.StripeSubscriptionId == subscription.Id);
        if (org is null)
        {
            return;
        }

        org.SubscriptionStatus = subscription.Status;
        // Stripe reports 1970-01-01 for "not set"; don't persist the epoch as a real date.
        org.CurrentPeriodEnd = BillingTracker.NormalizePeriod(subscription.CurrentPeriodEnd);
        if (subscription.Status == "active" && org.Status != "Active")
        {
            org.Status = "Active";
            org.ActivatedAt = DateTime.UtcNow;
        }
        await _db.SaveChangesAsync();

        var price = await _tracker.FindPriceAsync(org.Plan, org.BillingCycle);
        if (price is null)
        {
            return;
        }

        await _tracker.EnsureSubscriptionAsync(org.OrgId, price.PriceId, subscription.Status,
            org.StripeCustomerId, subscription.Id, subscription.CurrentPeriodStart, subscription.CurrentPeriodEnd);
    }

    private async Task HandleSubscriptionDeletedAsync(Subscription subscription)
    {
        var org = await _db.Organizations.FirstOrDefaultAsync(o => o.StripeSubscriptionId == subscription.Id);
        if (org is null)
        {
            return;
        }

        org.SubscriptionStatus = "canceled";
        org.Status = "Cancelled";
        await _db.SaveChangesAsync();

        var price = await _tracker.FindPriceAsync(org.Plan, org.BillingCycle);
        if (price is not null)
        {
            await _tracker.EnsureSubscriptionAsync(org.OrgId, price.PriceId, "canceled",
                org.StripeCustomerId, subscription.Id, null, null);
        }
    }
}
