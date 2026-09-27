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
[Authorize(Roles = "Kitchen Staff,Owner")]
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

        // A ticket is the kitchen's problem while it owes a line — which is not the same as its
        // overall status: a bill the kitchen already finished goes back to Preparing the moment the
        // cashier adds a dish, and until then it must stay on the board.
        var active = todayOrders
            .Where(o => o.Status is "Open" or "Preparing" or "Ready" || KitchenTickets.PendingCount(o) > 0 && o.Status == "Served")
            .ToList();

        ViewData["ActiveTickets"] = active;
        ViewData["ReadyCount"] = active.Count(o => o.Status == "Ready" && KitchenTickets.PendingCount(o) == 0);
        ViewData["NewItemCount"] = active.Sum(KitchenTickets.PendingCount);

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

        var order = await _db.Orders
            .Include(o => o.Items)
            .FirstOrDefaultAsync(o => o.OrderId == id && o.RestaurantId == restaurant.RestaurantId);
        if (order is null)
        {
            TempData["ErrorMessage"] = "Order not found.";
            return RedirectToAction(nameof(Index));
        }

        var isKitchen = User.IsInRole("Kitchen Staff");
        var allowed = isKitchen
            && ((status == "Preparing" && order.Status == "Open")
                // "Ready" is also allowed when the ticket is already Ready/Served but gained lines
                // after the kitchen finished it — that is the add-on flow, not a skip.
                || (status == "Ready" && order.Status is "Preparing" or "Ready" or "Served"));
        if (!allowed)
        {
            TempData["ErrorMessage"] = "You don't have permission to perform that action.";
            return RedirectToAction(nameof(Index));
        }

        order.Status = status;
        if (status == "Ready")
        {
            KitchenTickets.MarkReady(order.Items, DateTime.UtcNow);
        }

        await _db.SaveChangesAsync();

        TempData["SuccessMessage"] = $"Order {order.OrderNumber} was marked {status}.";
        return RedirectToAction(nameof(Index));
    }
}
