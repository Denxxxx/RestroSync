using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using RestroSync.Data;
using RestroSync.Models;
using RestroSync.Models.ViewModels;
using RestroSync.Services;

namespace RestroSync.Controllers;

/// <summary>
/// Self-service signup + Stripe billing for business owners renting RestroSync.
/// Shared login lives in RestroSyncController, served at /Login.
/// </summary>
public class AccountController : Controller
{
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly AppDbContext _db;
    private readonly StripeService _stripe;
    private readonly BillingTracker _tracker;
    private readonly RecaptchaService _recaptcha;
    private readonly ILogger<AccountController> _logger;

    public AccountController(
        UserManager<ApplicationUser> userManager,
        AppDbContext db,
        StripeService stripe,
        BillingTracker tracker,
        RecaptchaService recaptcha,
        ILogger<AccountController> logger)
    {
        _userManager = userManager;
        _db = db;
        _stripe = stripe;
        _tracker = tracker;
        _recaptcha = recaptcha;
        _logger = logger;
    }

    [HttpGet]
    [AllowAnonymous]
    public async Task<IActionResult> Register(string? plan = "Growth", string? cycle = "Monthly")
    {
        var p = Plans.Find(plan) ?? Plans.All.First(x => x.Key == "Growth");
        var normalizedCycle = string.Equals(cycle, "Annual", StringComparison.OrdinalIgnoreCase) ? "Annual" : "Monthly";
        ViewData["DisplayPlan"] = await _tracker.ApplyDbPriceAsync(p);
        return View(new RegisterViewModel
        {
            Plan = p.Key,
            BillingCycle = normalizedCycle
        });
    }

    [HttpPost]
    [AllowAnonymous]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Register(RegisterViewModel model)
    {
        // Normalise/validate plan + cycle before doing anything.
        var plan = Plans.Find(model.Plan) ?? Plans.All.First(p => p.Key == "Growth");
        var cycle = string.Equals(model.BillingCycle, "Annual", StringComparison.OrdinalIgnoreCase) ? "Annual" : "Monthly";
        model.Plan = plan.Key;
        model.BillingCycle = cycle;

        // Overlay the DB catalogue price so the order summary AND the Stripe Checkout amount
        // match what is stored in subscription_prices (single source for money).
        var pricedPlan = await _tracker.ApplyDbPriceAsync(plan);
        ViewData["DisplayPlan"] = pricedPlan;

        model.FirstName = InputSanitizer.SanitizeText(model.FirstName, 100);
        model.LastName = InputSanitizer.SanitizeText(model.LastName, 100);
        model.OrganizationName = InputSanitizer.SanitizeText(model.OrganizationName, 150);
        model.Email = InputSanitizer.SanitizeEmail(model.Email);

        if (!ModelState.IsValid)
        {
            return View(model);
        }

        // reCAPTCHA (skipped entirely until the keys are set in appsettings.json "Recaptcha").
        var captchaOk = await _recaptcha.VerifyAsync(
            model.RecaptchaToken,
            HttpContext.Connection.RemoteIpAddress?.ToString());
        if (!captchaOk)
        {
            ModelState.AddModelError(string.Empty, "Please confirm you are not a robot.");
            return View(model);
        }

        if (await FindByEmailAsync(model.Email) is not null)
        {
            ModelState.AddModelError(nameof(model.Email),
                "An account with this email address already exists. Please sign in instead.");
            return View(model);
        }

        // 1) Create the owner account (global role = Owner).
        var user = new ApplicationUser
        {
            UserName = model.Email,
            Email = model.Email,
            EmailConfirmed = true,
            FirstName = model.FirstName,
            LastName = model.LastName,
            IsActive = true
        };
        var result = await _userManager.CreateAsync(user, model.Password);
        if (!result.Succeeded)
        {
            foreach (var error in result.Errors)
            {
                ModelState.AddModelError(string.Empty, error.Description);
            }
            return View(model);
        }

        // 2) Create the organisation (tenant) + default branch + owner membership.
        var slug = await MakeUniqueSlugAsync(model.OrganizationName);
        var org = new Organization
        {
            OrgName = model.OrganizationName,
            Slug = slug,
            Status = "Pending",
            Plan = plan.Key,
            BillingCycle = cycle,
            SubscriptionStatus = "incomplete",
            BranchLimit = plan.BranchLimit,
            SeatLimit = plan.SeatLimit,
            CreatedAt = DateTime.UtcNow
        };
        _db.Organizations.Add(org);
        await _db.SaveChangesAsync();

        _db.OrganizationMembers.Add(new OrganizationMember
        {
            OrgId = org.OrgId,
            UserId = user.Id,
            Role = "Owner"
        });
        await _db.SaveChangesAsync();

        // NOTE: no branch is created here on purpose — the owner adds their own branches
        // from Owner → Branches after signing in.

        // Record the pending subscription (chosen plan price) per the billing ERD.
        var subPrice = await _tracker.FindPriceAsync(plan.Key, cycle);
        if (subPrice is not null)
        {
            var pendingSub = await _tracker.EnsureSubscriptionAsync(
                org.OrgId, subPrice.PriceId, "incomplete", null, null, null, null);
            await _tracker.LinkRestaurantsAsync(pendingSub);
        }

        // 3) Send them to Stripe Checkout (hosted) to pay for their plan.
        if (!_stripe.IsConfigured)
        {
            // Development convenience: without keys we still let the demo flow continue
            // by activating the tenant locally (the app tells the user how to add keys).
            _logger.LogWarning("Stripe keys are not configured — activating tenant {Org} locally for testing.", slug);
            org.Status = "Active";
            org.SubscriptionStatus = "trialing";
            org.ActivatedAt = DateTime.UtcNow;
            await _db.SaveChangesAsync();
            TempData["SetupMessage"] = "Stripe billing is not configured yet, so this account was activated for testing.";
            return RedirectToAction(nameof(PaymentSuccess), new { demo = true });
        }

        try
        {
            var baseUrl = PublicUrl.BaseUrl(Request);
            var successUrl = $"{baseUrl}/Account/PaymentSuccess?session_id={{CHECKOUT_SESSION_ID}}";
            var cancelUrl = $"{baseUrl}/Account/PaymentCancelled?plan={plan.Key}&cycle={cycle}";

            var session = await _stripe.CreateSubscriptionCheckoutAsync(
                model.Email, null, org.Slug, pricedPlan, cycle, successUrl, cancelUrl);

            return Redirect(session.Url);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to start Stripe Checkout for new tenant {Slug}.", slug);
            ModelState.AddModelError(string.Empty,
                "We could not start payment right now. Please try again in a moment.");
            return View(model);
        }
    }

    /// <summary>
    /// Landing page after payment. When a valid Checkout session is present it
    /// verifies the payment and activates the tenant (the webhook also does this
    /// in production); the owner then signs in via the shared login page.
    /// </summary>
    [HttpGet]
    [AllowAnonymous]
    public async Task<IActionResult> PaymentSuccess(string? session_id = null, bool demo = false)
    {
        ViewData["Demo"] = demo;
        ViewData["SetupMessage"] = TempData["SetupMessage"];

        if (!demo && !string.IsNullOrWhiteSpace(session_id))
        {
            try
            {
                var session = await _stripe.GetSessionAsync(session_id);
                if (session is not null && session.PaymentStatus == "paid")
                {
                    var slug = session.ClientReferenceId
                               ?? (session.Metadata != null && session.Metadata.TryGetValue("orgSlug", out var s) ? s : null);
                    if (!string.IsNullOrWhiteSpace(slug))
                    {
                        // Pull the real invoice / charge / receipt / period data from Stripe so
                        // the billing records are complete even if the webhook isn't running.
                        var billing = await _stripe.GetCheckoutBillingInfoAsync(session);

                        await ActivateOrgAsync(slug, session.CustomerId, session.SubscriptionId, billing.PeriodEnd);

                        // Record the subscription + this payment so the admin has billing history.
                        var org = await _db.Organizations.FirstOrDefaultAsync(o => o.Slug == slug);
                        if (org is not null)
                        {
                            var plan = session.Metadata != null && session.Metadata.TryGetValue("plan", out var pl) && !string.IsNullOrWhiteSpace(pl)
                                ? pl
                                : org.Plan;
                            var cycle = session.Metadata != null && session.Metadata.TryGetValue("cycle", out var cy) && !string.IsNullOrWhiteSpace(cy)
                                ? cy
                                : org.BillingCycle;

                        // Record subscription → subscription_restaurants → invoice → payment (billing ERD).
                        var price = await _tracker.FindPriceAsync(plan, cycle);
                        if (price is not null)
                        {
                            var sub = await _tracker.EnsureSubscriptionAsync(
                                org.OrgId, price.PriceId, "active",
                                session.CustomerId, session.SubscriptionId, billing.PeriodStart, billing.PeriodEnd);
                            await _tracker.LinkRestaurantsAsync(sub);

                            // Idempotent: the Stripe webhook may also record this same
                            // purchase, so only create one invoice/payment per month.
                            if (!await _tracker.HasInvoiceForMonthAsync(sub.SubscriptionId, DateTime.UtcNow))
                            {
                                var invoice = await _tracker.IssueInvoiceAsync(
                                    sub, billing.InvoiceId, 0m, $"{DateTime.UtcNow:MMM yyyy} · {cycle}");
                                await _tracker.RecordPaymentAsync(
                                    invoice, billing.AmountPaid ?? invoice.Total, "Stripe",
                                    billing.PaymentReference ?? session.PaymentIntentId, DateTime.UtcNow,
                                    billing.ReceiptUrl, billing.ChargeId);
                            }
                        }
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Could not confirm Stripe session {SessionId}.", session_id);
            }
        }

        return View();
    }

    [HttpGet]
    [AllowAnonymous]
    public IActionResult PaymentCancelled(string? plan = "Growth", string? cycle = "Monthly")
    {
        ViewData["Plan"] = plan;
        ViewData["Cycle"] = cycle;
        return View();
    }

    private async Task ActivateOrgAsync(string slug, string? customerId, string? subscriptionId, DateTime? periodEnd = null)
    {
        var org = await _db.Organizations.FirstOrDefaultAsync(o => o.Slug == slug);
        if (org is null)
        {
            return;
        }

        // Keep the renewal date fresh even when the org is already active (e.g. the success
        // page re-runs), so the owner dashboard shows the real period end.
        if (periodEnd.HasValue)
        {
            org.CurrentPeriodEnd = periodEnd;
        }

        if (org.Status != "Active")
        {
            org.Status = "Active";
            org.SubscriptionStatus = "active";
            org.ActivatedAt = DateTime.UtcNow;
            org.StripeCustomerId = customerId;
            org.StripeSubscriptionId = subscriptionId;
        }

        await _db.SaveChangesAsync();
    }

    private async Task<string> MakeUniqueSlugAsync(string name)
    {
        var baseSlug = Slugify(name);
        if (string.IsNullOrWhiteSpace(baseSlug))
        {
            baseSlug = "organization";
        }

        var slug = baseSlug;
        var i = 2;
        while (await _db.Organizations.AnyAsync(o => o.Slug == slug))
        {
            slug = $"{baseSlug}-{i++}";
        }
        return slug;
    }

    private static string Slugify(string value)
    {
        var sb = new System.Text.StringBuilder();
        foreach (var ch in value.ToLowerInvariant().Trim())
        {
            if (char.IsLetterOrDigit(ch))
            {
                sb.Append(ch);
            }
            else if (sb.Length > 0 && sb[^1] != '-')
            {
                sb.Append('-');
            }
        }
        return sb.ToString().Trim('-');
    }

    private Task<ApplicationUser?> FindByEmailAsync(string email) =>
        _userManager.Users.FirstOrDefaultAsync(u => u.Email != null && u.Email.ToLower() == email.ToLower());
}
