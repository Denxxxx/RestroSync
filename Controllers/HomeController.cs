using System.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using RestroSync.Models;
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

        // The landing page IS the site root, so https://restrosync.runasp.net/ is its
        // canonical URL and no bounce is needed (see the "default" route in Program.cs).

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
    /// The target of <c>app.UseExceptionHandler("/Home/Error")</c> in Program.cs. It has to
    /// exist: without this action the handler re-executes a route that matches nothing, so a
    /// production exception surfaced as a bare 404 instead of a page the visitor can read.
    /// Deliberately has no signed-in guard — anyone hitting an error must be able to read it.
    /// </summary>
    [HttpGet]
    [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
    public IActionResult Error()
    {
        return View(new ErrorViewModel
        {
            RequestId = Activity.Current?.Id ?? HttpContext.TraceIdentifier
        });
    }

    /// <summary>
    /// The target of <c>app.UseStatusCodePagesWithReExecute("/Home/StatusCode", "?code={0}")</c> in
    /// Program.cs — the friendly page for a URL that matches nothing (404) or any other error
    /// that is not an exception (400, 405, ...). The status code is preserved, only the body is
    /// replaced, and a signed-in user gets a shortcut back to their own dashboard.
    /// Deliberately has no signed-in guard and accepts every HTTP method (re-execution keeps the
    /// original method, so a POST that 404s must not turn into a 405).
    /// </summary>
    [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
    public async Task<IActionResult> StatusCode(int code = 404)
    {
        ViewData["HomeArea"] = _tenant.CurrentUserId is int userId
            ? await _tenant.ResolveHomeAreaAsync(userId)
            : null;

        return View(code);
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
