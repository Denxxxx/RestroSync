using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using RestroSync.Data;
using RestroSync.Models;
using RestroSync.Services;

namespace RestroSync.Areas.Manager.Controllers;

/// <summary>
/// Read-only orders list for the branch. Managers (and owners with this branch open) can see every
/// order and its lines, but the status is moved by the people who actually handle the order: the
/// cashier till takes payment and completes it, and the kitchen board starts/cooks the ticket.
/// </summary>
[Authorize(Roles = "Manager,Owner")]
[Area("Manager")]
public class OrdersController : Controller
{
    private readonly AppDbContext _db;
    private readonly TenantService _tenant;

    public OrdersController(AppDbContext db, TenantService tenant)
    {
        _db = db;
        _tenant = tenant;
    }

    public async Task<IActionResult> Index(string? status = "All")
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
        ViewData["StatusFilter"] = status;

        var query = (IQueryable<Order>)_db.Orders
            .AsNoTracking()
            .Where(o => o.RestaurantId == restaurant.RestaurantId)
            .Include(o => o.Items).ThenInclude(i => i.MenuItem)
            .Include(o => o.User)
            .Include(o => o.Table);

        if (!string.IsNullOrWhiteSpace(status) && status != "All")
        {
            query = query.Where(o => o.Status == status);
        }

        var orders = await query.OrderByDescending(o => o.CreatedAt).ToListAsync();
        return View(orders);
    }
}
