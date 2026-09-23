using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using RestroSync.Data;
using RestroSync.Models.ViewModels;
using RestroSync.Services;

namespace RestroSync.Areas.Staff.Controllers;

/// <summary>
/// Role-aware home for the front-of-house roles (Cashier / Kitchen Staff /
/// Inventory Staff). Each role sees the panel relevant to its job. Restricted
/// order actions are enforced server-side by role.
/// </summary>
[Authorize(Roles = "Cashier,Kitchen Staff,Inventory Staff")]
[Area("Staff")]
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

        var rid = restaurant.RestaurantId;
        var todayStart = DateTime.UtcNow.Date;
        var todayEnd = todayStart.AddDays(1);

        var todayOrders = await _db.Orders
            .AsNoTracking()
            .Where(o => o.RestaurantId == rid && o.CreatedAt >= todayStart && o.CreatedAt < todayEnd)
            .Include(o => o.Items).ThenInclude(i => i.MenuItem)
            .Include(o => o.Table)
            .OrderByDescending(o => o.CreatedAt)
            .ToListAsync();

        ViewData["TodayOrders"] = todayOrders;
        ViewData["Revenue"] = todayOrders.Where(o => o.Status is "Paid" or "Completed").Sum(o => o.Total);

        // Inventory alerts for the inventory-staff panel.
        var inventories = await _db.InventoryItems
            .AsNoTracking()
            .Where(i => i.RestaurantId == rid && i.Status == "Active")
            .Include(i => i.Batches)
            .OrderBy(i => i.InventoryName)
            .ToListAsync();

        var today = DateTime.Today;
        var alerts = inventories.Select(i =>
        {
            var stock = i.Batches.Sum(b => b.QtyRemaining);
            var expiring = i.Batches.Any(b => b.ExpDate.HasValue && b.ExpDate <= today.AddDays(3));
            var level = stock <= 0 ? "Out of stock" : stock <= i.ReorderLvl ? "Low stock" : expiring ? "Expiring" : "In stock";
            return new InventoryAlertRow
            {
                Name = i.InventoryName,
                Unit = i.UnitType,
                Stock = stock,
                ReorderLvl = i.ReorderLvl,
                HasExpiring = expiring,
                Level = level
            };
        })
        .Where(a => a.Level != "In stock")
        .OrderBy(a => a.Stock)
        .ToList();

        ViewData["InventoryAlerts"] = alerts;
        return View();
    }

    /// <summary>
    /// Kitchen-only order status change: start a ticket (Open → Preparing) or finish it
    /// (Preparing → Ready). Money is handled on the cashier till — <c>Staff/Orders/Pay</c> —
    /// which also completes the order and consumes its ingredients.
    /// </summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> MarkOrder(int id, string status)
    {
        var userId = _tenant.CurrentUserId;
        if (userId is null)
        {
            return Challenge();
        }

        var restaurant = await _tenant.ResolveRestaurantAsync(userId.Value);
        if (restaurant is null)
        {
            TempData["ErrorMessage"] = await _tenant.GetNoOperableBranchMessageAsync(userId.Value)
                ?? "No branch assigned to your account.";
            return RedirectToAction(nameof(Index));
        }

        var order = await _db.Orders.FirstOrDefaultAsync(o => o.OrderId == id && o.RestaurantId == restaurant.RestaurantId);
        if (order is null)
        {
            TempData["ErrorMessage"] = "Order not found.";
            return RedirectToAction(nameof(Index));
        }

        bool isKitchen = User.IsInRole("Kitchen Staff");
        var allowed = isKitchen
            && ((status == "Preparing" && order.Status == "Open")
                || (status == "Ready" && order.Status == "Preparing"));
        if (!allowed)
        {
            TempData["ErrorMessage"] = "You don't have permission to perform that action.";
            return RedirectToAction(nameof(Index));
        }

        order.Status = status;
        await _db.SaveChangesAsync();

        TempData["SuccessMessage"] = $"Order {order.OrderNumber} was marked {status}.";
        return RedirectToAction(nameof(Index));
    }
}
