using Microsoft.AspNetCore.Mvc;
using RestroSync.Services;

namespace RestroSync.Controllers;

/// <summary>Public marketing pages (no authentication required).</summary>
public class HomeController : Controller
{
    private readonly BillingTracker _tracker;
    private readonly TenantService _tenant;

    public HomeController(BillingTracker tracker, TenantService tenant)
    {
        _tracker = tracker;
        _tenant = tenant;
    }

    [HttpGet]
    public async Task<IActionResult> Index(string? cycle = "Monthly")
    {
        // The landing page is for VISITORS only. A signed-in owner/admin/staff member who
        // opens it gets sent straight to their own dashboard instead.
        if (await RedirectSignedInUserAsync() is { } redirect)
        {
            return redirect;
        }

        // The landing page's canonical URL is /RestroSync (see the "landing" route in
        // Program.cs). When reached at the bare root /, bounce to the canonical URL so the
        // address bar always shows http://localhost:5078/RestroSync.
        var path = Request.Path.Value ?? string.Empty;
        if (path == "/")
        {
            return Redirect("/RestroSync" + Request.QueryString);
        }

        // Features AND pricing live on this one page, so the plan data has to be loaded here.
        await LoadPlansAsync(cycle);
        return View();
    }

    [HttpGet]
    public async Task<IActionResult> Pricing(string? cycle = "Monthly")
    {
        if (await RedirectSignedInUserAsync() is { } redirect)
        {
            return redirect;
        }

        await LoadPlansAsync(cycle);
        return View();
    }

    /// <summary>
    /// Returns a redirect for an already signed-in user (null for anonymous visitors), so the
    /// public pages cannot be browsed while logged in. An account with no membership anywhere
    /// is sent to the login page, which clears the unusable session.
    /// </summary>
    private async Task<IActionResult?> RedirectSignedInUserAsync()
    {
        var userId = _tenant.CurrentUserId;
        if (userId is null)
        {
            return null;
        }

        var area = await _tenant.ResolveHomeAreaAsync(userId.Value);
        return area is null
            ? RedirectToAction("Login", "RestroSync")
            : RedirectToAction("Index", "Dashboard", new { area });
    }

    /// <summary>
    /// Loads the plan catalogue for the pricing section. Public prices come from the DB
    /// catalogue (subscription_prices) so the landing page always matches what billing
    /// records. Plans.All supplies the marketing copy/limits; its built-in prices are only
    /// the fallback for plans with no active DB price yet.
    /// </summary>
    private async Task LoadPlansAsync(string? cycle)
    {
        ViewData["Cycle"] = string.Equals(cycle, "Annual", StringComparison.OrdinalIgnoreCase) ? "Annual" : "Monthly";

        var plans = new PlanDefinition[Plans.All.Length];
        for (var i = 0; i < Plans.All.Length; i++)
        {
            plans[i] = await _tracker.ApplyDbPriceAsync(Plans.All[i]);
        }

        ViewData["Plans"] = plans;
    }
}
