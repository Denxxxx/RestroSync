using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using RestroSync.Data;
using RestroSync.Models;

namespace RestroSync.Areas.Admin.Controllers;

[Authorize(Roles = "PlatformAdmin")]
[Area("Admin")]
public class BillingController : Controller
{
    private readonly AppDbContext _db;

    public BillingController(AppDbContext db)
    {
        _db = db;
    }

    public async Task<IActionResult> Index()
    {
        var plans = await _db.SubscriptionPlans
            .AsNoTracking()
            .Include(p => p.Prices)
            .OrderBy(p => p.PlanName)
            .ToListAsync();

        var subscriptions = await _db.Subscriptions
            .AsNoTracking()
            .Include(s => s.Organization)
            .Include(s => s.Price).ThenInclude(p => p.Plan)
            .OrderByDescending(s => s.CreatedAt)
            .ToListAsync();

        var invoices = await _db.Invoices
            .AsNoTracking()
            .Include(i => i.Subscription).ThenInclude(s => s.Organization)
            .Include(i => i.Subscription).ThenInclude(s => s.Price)
            .OrderByDescending(i => i.CreatedAt)
            .ToListAsync();

        var payments = await _db.Payments
            .AsNoTracking()
            .Include(p => p.Invoice).ThenInclude(i => i.Subscription).ThenInclude(s => s.Organization)
            .OrderByDescending(p => p.PaidAt)
            .ToListAsync();

        var covered = await _db.SubscriptionRestaurants
            .GroupBy(sr => sr.SubscriptionId)
            .Select(g => new { SubscriptionId = g.Key, Count = g.Count(sr => sr.Status == "Active") })
            .ToDictionaryAsync(x => x.SubscriptionId, x => x.Count);

        var active = subscriptions.Where(s => s.Status is "active" or "trialing").ToList();
        var mrr = active.Sum(s => s.Price.BillingInterval == "month" ? s.Price.Price : s.Price.Price / 12m);
        var totalCollected = payments.Where(p => p.Status == "paid").Sum(p => p.Amount);

        ViewData["Plans"] = plans;
        ViewData["Subscriptions"] = subscriptions;
        ViewData["Invoices"] = invoices;
        ViewData["Payments"] = payments;
        ViewData["Covered"] = covered;
        ViewData["ActiveSubscriptions"] = active.Count;
        ViewData["Mrr"] = mrr;
        ViewData["TotalCollected"] = totalCollected;
        return View();
    }

}
