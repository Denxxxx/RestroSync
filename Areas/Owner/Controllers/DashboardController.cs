using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using RestroSync.Data;
using RestroSync.Services;

namespace RestroSync.Areas.Owner.Controllers;

[Authorize(Roles = "Owner")]
[Area("Owner")]
public class DashboardController : Controller
{
    private readonly AppDbContext _db;
    private readonly TenantService _tenant;
    private readonly Services.StripeService _stripe;
    private readonly BillingTracker _tracker;
    private readonly RecaptchaService _recaptcha;

    public DashboardController(AppDbContext db, TenantService tenant, Services.StripeService stripe, BillingTracker tracker, RecaptchaService recaptcha)
    {
        _db = db;
        _tenant = tenant;
        _stripe = stripe;
        _tracker = tracker;
        _recaptcha = recaptcha;
    }

    public async Task<IActionResult> Index()
    {
        var userId = _tenant.CurrentUserId;
        if (userId is null)
        {
            return Challenge();
        }

        var org = await _tenant.GetOrgForUserAsync(userId.Value);
        if (org is null)
        {
            ViewData["HasOrg"] = false;
            return View();
        }

        var restaurants = await _db.Restaurants
            .AsNoTracking()
            .Where(r => r.OrgId == org.OrgId)
            .OrderBy(r => r.RestaurantName)
            .ToListAsync();

        var staffSeats = await _db.RestaurantMembers
            .CountAsync(m => m.Restaurant.OrgId == org.OrgId);

        var restaurantIds = restaurants.Select(r => r.RestaurantId).ToList();

        var todayStart = DateTime.UtcNow.Date;
        var todayEnd = todayStart.AddDays(1);
        var todayOrders = restaurantIds.Count == 0
            ? 0
            : await _db.Orders.CountAsync(o => restaurantIds.Contains(o.RestaurantId) && o.CreatedAt >= todayStart && o.CreatedAt < todayEnd);

        var upcomingReservations = restaurantIds.Count == 0
            ? 0
            : await _db.Reservations.CountAsync(r => restaurantIds.Contains(r.RestaurantId) && r.StartAt >= todayStart && r.StartAt < todayEnd && r.Status != "Cancelled");

        ViewData["HasOrg"] = true;
        ViewData["Org"] = org;
        ViewData["Restaurants"] = restaurants;
        ViewData["StaffSeats"] = staffSeats;
        ViewData["TodayOrders"] = todayOrders;
        ViewData["UpcomingReservations"] = upcomingReservations;
        return View();
    }

    /// <summary>
    /// Resumes Stripe Checkout for an organisation whose payment was never completed
    /// (e.g. the owner signed up, then closed the payment page before paying). Reached from
    /// the "Finish setting up your subscription" banner on the owner dashboard.
    /// POST only, and gated by the same reCAPTCHA as the sign-up form.
    /// </summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CompletePayment()
    {
        // reCAPTCHA (skipped entirely until the keys are set in appsettings.json "Recaptcha").
        var captchaOk = await _recaptcha.VerifyAsync(
            Request.Form["g-recaptcha-response"],
            HttpContext.Connection.RemoteIpAddress?.ToString());
        if (!captchaOk)
        {
            TempData["ErrorMessage"] = "Please confirm you are not a robot, then try again.";
            return RedirectToAction(nameof(Index));
        }

        var userId = _tenant.CurrentUserId;
        if (userId is null)
        {
            return Challenge();
        }

        var org = await _tenant.GetOrgForUserAsync(userId.Value);
        if (org is null)
        {
            TempData["ErrorMessage"] = "Your account isn't linked to an organisation yet.";
            return RedirectToAction(nameof(Index));
        }

        if (org.SubscriptionIsActive())
        {
            TempData["SuccessMessage"] = "Your subscription is already active.";
            return RedirectToAction(nameof(Index));
        }

        if (!_stripe.IsConfigured)
        {
            TempData["ErrorMessage"] = "Stripe isn't configured yet, so checkout can't be started. Please contact support.";
            return RedirectToAction(nameof(Index));
        }

        // Use the DB-priced plan so the amount charged matches the current catalogue.
        var planDef = Plans.Find(org.Plan) ?? Plans.All.First(p => p.Key == "Growth");
        var pricedPlan = await _tracker.ApplyDbPriceAsync(planDef);
        var cycle = string.Equals(org.BillingCycle, "Annual", StringComparison.OrdinalIgnoreCase) ? "Annual" : "Monthly";

        var email = await _db.Users
            .Where(u => u.Id == userId.Value)
            .Select(u => u.Email)
            .FirstOrDefaultAsync() ?? string.Empty;
        var customerId = !string.IsNullOrWhiteSpace(org.StripeCustomerId) && org.StripeCustomerId!.StartsWith("cus_")
            ? org.StripeCustomerId
            : null;

        var baseUrl = PublicUrl.BaseUrl(Request);
        // The success page verifies the session and activates the organisation (works with
        // or without the webhook), so reuse the same endpoint as the sign-up checkout.
        var successUrl = $"{baseUrl}/Account/PaymentSuccess?session_id={{CHECKOUT_SESSION_ID}}";
        var cancelUrl = $"{baseUrl}{Url.Action(nameof(Index))}";

        try
        {
            var session = await _stripe.CreateSubscriptionCheckoutAsync(
                email, null, org.Slug, pricedPlan, cycle, successUrl, cancelUrl, customerId);
            return Redirect(session.Url);
        }
        catch (Exception)
        {
            TempData["ErrorMessage"] = "We couldn't start the payment page right now. Please try again in a moment.";
            return RedirectToAction(nameof(Index));
        }
    }

    /// <summary>Opens Stripe's billing portal so the owner can review/manage/cancel their subscription.</summary>
    [HttpGet]
    public async Task<IActionResult> Subscription()
    {
        var userId = _tenant.CurrentUserId;
        if (userId is null)
        {
            return Challenge();
        }

        var org = await _tenant.GetOrgForUserAsync(userId.Value);
        if (org is null)
        {
            return View("NoOrg");
        }

        if (!org.SubscriptionIsActive())
        {
            TempData["ErrorMessage"] = org.SubscriptionProblemMessage();
            return RedirectToAction(nameof(Index));
        }

        var customerId = org.StripeCustomerId;
        if (string.IsNullOrWhiteSpace(customerId) || !customerId.StartsWith("cus_"))
        {
            TempData["ErrorMessage"] = "No live Stripe subscription is linked to this organisation yet. Complete checkout on the sign-up page to link one.";
            return RedirectToAction(nameof(Index));
        }

        var returnUrl = $"{Request.Scheme}://{Request.Host}{Url.Action(nameof(Index))}";
        string? portalUrl = null;
        try
        {
            portalUrl = await _stripe.CreateBillingPortalUrlAsync(customerId, returnUrl);
        }
        catch (Exception)
        {
            portalUrl = null;
        }

        if (portalUrl is null)
        {
            TempData["ErrorMessage"] = "We couldn't open the billing portal for this organisation. Please contact RestroSync support.";
            return RedirectToAction(nameof(Index));
        }

        return Redirect(portalUrl);
    }
}
