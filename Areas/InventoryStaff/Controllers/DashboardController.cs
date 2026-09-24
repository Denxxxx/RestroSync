using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using RestroSync.Data;
using RestroSync.Models.ViewModels;
using RestroSync.Services;

namespace RestroSync.Areas.InventoryStaff.Controllers;

/// <summary>
/// The store room's home: what needs reordering, what is running out and what is about to expire,
/// with a way straight into the full stock workspace (<c>InventoryStaff/Inventory</c>).
///
/// The level shown here uses the same rule as everywhere else — on-hand is the sum of AVAILABLE,
/// non-expired batches, so this panel and the stock page can never disagree.
/// </summary>
[Authorize(Roles = "Inventory Staff,Manager,Owner")]
[Area("InventoryStaff")]
public class DashboardController : Controller
{
    private readonly AppDbContext _db;
    private readonly TenantService _tenant;

    public DashboardController(AppDbContext db, TenantService tenant)
    {
        _db = db;
        _tenant = tenant;
    }

    public async Task<IActionResult> Index()
    {
        var userId = _tenant.CurrentUserId;
        if (userId is null)
        {
            return Challenge();
        }

        var restaurant = await _tenant.ResolveRestaurantAsync(userId.Value);
        if (restaurant is null)
        {
            ViewData["NoBranchMessage"] = await _tenant.GetNoOperableBranchMessageAsync(userId.Value);
            return View("NoBranch");
        }

        ViewData["Restaurant"] = restaurant;
        ViewData["HasRestaurant"] = true;

        var inventories = await _db.InventoryItems
            .AsNoTracking()
            .Where(i => i.RestaurantId == restaurant.RestaurantId && i.Status == "Active")
            .Include(i => i.Batches)
            .OrderBy(i => i.InventoryName)
            .ToListAsync();

        var today = DateTime.Today;
        var soon = today.AddDays(7);

        // Same rule as the stock workspace: on-hand ignores expired batches and the last 7 days
        // count as "expiring", so this panel and the Manage stock page always agree.
        var alerts = inventories.Select(i =>
        {
            var eligible = i.Batches
                .Where(b => b.QtyRemaining > 0 && (!b.ExpDate.HasValue || b.ExpDate.Value.Date >= today))
                .ToList();

            var stock = eligible.Sum(b => b.QtyRemaining);
            var hasExpired = i.Batches.Any(b => b.ExpDate.HasValue && b.ExpDate.Value.Date < today && b.QtyRemaining > 0);
            var hasExpiringSoon = eligible.Any(b => b.ExpDate.HasValue && b.ExpDate.Value.Date <= soon);

            var level = stock <= 0 ? "Out of stock"
                : stock <= i.ReorderLvl ? "Low stock"
                : hasExpired || hasExpiringSoon ? "Expiring"
                : "In stock";

            return new InventoryAlertRow
            {
                Name = i.InventoryName,
                Unit = i.UnitType,
                Stock = stock,
                ReorderLvl = i.ReorderLvl,
                HasExpiring = hasExpired || hasExpiringSoon,
                Level = level
            };
        })
        .Where(a => a.Level != "In stock")
        .OrderBy(a => a.Stock)
        .ToList();

        ViewData["InventoryAlerts"] = alerts;
        ViewData["ActiveItems"] = inventories.Count;
        return View();
    }
}
