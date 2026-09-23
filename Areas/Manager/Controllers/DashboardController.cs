using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using RestroSync.Data;
using RestroSync.Services;

namespace RestroSync.Areas.Manager.Controllers;

[Authorize(Roles = "Manager,Owner")]
[Area("Manager")]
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

        ViewData["HasRestaurant"] = true;
        ViewData["Restaurant"] = restaurant;

        var rid = restaurant.RestaurantId;
        var todayStart = DateTime.UtcNow.Date;
        var todayEnd = todayStart.AddDays(1);

        // KPIs for this branch.
        var todayOrders = await _db.Orders
            .Where(o => o.RestaurantId == rid && o.CreatedAt >= todayStart && o.CreatedAt < todayEnd)
            .ToListAsync();
        var revenue = todayOrders.Where(o => o.Status is "Paid" or "Completed").Sum(o => o.Total);
        var activeOrders = todayOrders.Count(o => o.Status is "Open" or "Preparing" or "Ready" or "Served");
        var openTables = await _db.Tables.CountAsync(t => t.RestaurantId == rid && t.Status == "Available");

        // The dashboard lists page on the client (wwwroot/js/live-filter.js + _TablePager),
        // so load a generous window and keep the KPI count separate from the current page.
        var upcomingCount = await _db.Reservations
            .CountAsync(r => r.RestaurantId == rid
                        && r.StartAt >= DateTime.UtcNow
                        && (r.Status == "Confirmed" || r.Status == "Seated"));

        var upcoming = await _db.Reservations
            .AsNoTracking()
            .Where(r => r.RestaurantId == rid
                        && r.StartAt >= DateTime.UtcNow
                        && (r.Status == "Confirmed" || r.Status == "Seated"))
            .Include(r => r.ReservationTables).ThenInclude(rt => rt.Table)
            .OrderBy(r => r.StartAt)
            .Take(50)
            .ToListAsync();

        var recentOrders = await _db.Orders
            .AsNoTracking()
            .Where(o => o.RestaurantId == rid)
            .Include(o => o.Items).ThenInclude(i => i.MenuItem)
            .OrderByDescending(o => o.CreatedAt)
            .Take(50)
            .ToListAsync();

        ViewData["Revenue"] = revenue;
        ViewData["ActiveOrders"] = activeOrders;
        ViewData["TodayOrders"] = todayOrders.Count;
        ViewData["OpenTables"] = openTables;
        ViewData["UpcomingCount"] = upcomingCount;
        ViewData["Upcoming"] = upcoming;
        ViewData["RecentOrders"] = recentOrders;
        return View();
    }
}
