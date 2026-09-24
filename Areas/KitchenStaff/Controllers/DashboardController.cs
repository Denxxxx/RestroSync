using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using RestroSync.Data;
using RestroSync.Services;

namespace RestroSync.Areas.KitchenStaff.Controllers;

/// <summary>
/// The kitchen board: today's tickets in the order they were placed, with the two moves the
/// kitchen owns — start preparing (Open → Preparing) and mark ready (Preparing → Ready).
///
/// Nothing about money happens here. Paying a bill, which is also what completes an order and
/// consumes its ingredients, belongs to the till (<c>CashierStaff/Orders/Pay</c>), so a kitchen
/// ticket is never closed from this screen.
/// </summary>
[Authorize(Roles = "Kitchen Staff,Manager,Owner")]
[Area("KitchenStaff")]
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

        // Oldest first: a kitchen works the queue from the front.
        var todayOrders = await _db.Orders
            .AsNoTracking()
            .Where(o => o.RestaurantId == rid && o.CreatedAt >= todayStart && o.CreatedAt < todayEnd)
            .Include(o => o.Items).ThenInclude(i => i.MenuItem)
            .Include(o => o.Table)
            .OrderBy(o => o.CreatedAt)
            .ToListAsync();

        ViewData["TodayOrders"] = todayOrders;
        ViewData["ActiveTickets"] = todayOrders.Where(o => o.Status is "Open" or "Preparing" or "Ready").ToList();
        ViewData["ReadyCount"] = todayOrders.Count(o => o.Status == "Ready");

        return View();
    }

    /// <summary>
    /// Starts or finishes one ticket. Only Kitchen Staff may move a ticket, and only along the
    /// two allowed transitions — a stale page or a hand-crafted POST can't skip a step.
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

        var isKitchen = User.IsInRole("Kitchen Staff");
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
