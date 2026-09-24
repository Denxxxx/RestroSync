using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using RestroSync.Data;
using RestroSync.Services;

namespace RestroSync.Areas.CashierStaff.Controllers;

/// <summary>
/// The cashier's home: today's takings and the open bills that still need paying.
///
/// This area is the till — the POS, the bill and the payment screens (OrdersController) and the
/// booking board (ReservationsController) live here. Kitchen tickets appear READ-ONLY, because
/// only Kitchen Staff move a ticket along (that lives in the KitchenStaff area); the cashier still
/// needs to see what is cooking in order to answer the floor.
/// </summary>
[Authorize(Roles = "Cashier,Manager,Owner")]
[Area("CashierStaff")]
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

        return View();
    }
}
