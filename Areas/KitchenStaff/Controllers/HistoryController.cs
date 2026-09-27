using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using RestroSync.Data;
using RestroSync.Models.ViewModels;
using RestroSync.Services;

namespace RestroSync.Areas.KitchenStaff.Controllers;

/// <summary>
/// The kitchen's own record of what it cooked: every ticket in a date range with the lines on it
/// and when the kitchen finished it. Read-only — nothing on this page changes an order.
/// </summary>
[Authorize(Roles = "Kitchen Staff,Owner")]
[Area("KitchenStaff")]
public class HistoryController : Controller
{
    /// <summary>Longest window one view may ask for, so a single request can't read the whole history.</summary>
    private const int MaxRangeDays = 92;

    private static readonly string[] Statuses =
        { "Open", "Preparing", "Ready", "Served", "Paid", "Completed", "Cancelled" };

    private readonly AppDbContext _db;
    private readonly TenantService _tenant;

    public HistoryController(AppDbContext db, TenantService tenant)
    {
        _db = db;
        _tenant = tenant;
    }

    public async Task<IActionResult> Index(DateTime? from, DateTime? to, string? status)
    {
        ViewData["ActiveMenu"] = "History";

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

        // The pickers hold plain dates; times are stored UTC, so widen both ends to the UTC window
        // that covers the two boundary days.
        var fromLocal = (from ?? DateTime.Today.AddDays(-6)).Date;
        var toLocal = (to ?? DateTime.Today).Date;
        if (toLocal < fromLocal)
        {
            (fromLocal, toLocal) = (toLocal, fromLocal);
        }

        var clamped = false;
        if ((toLocal - fromLocal).TotalDays >= MaxRangeDays)
        {
            fromLocal = toLocal.AddDays(-(MaxRangeDays - 1));
            clamped = true;
        }

        var fromUtc = DateTime.SpecifyKind(fromLocal, DateTimeKind.Local).ToUniversalTime();
        var toUtc = DateTime.SpecifyKind(toLocal.AddDays(1), DateTimeKind.Local).ToUniversalTime();
        var statusFilter = Statuses.Contains(status) ? status : null;

        var query = _db.Orders.AsNoTracking()
            .Where(o => o.RestaurantId == restaurant.RestaurantId && o.CreatedAt >= fromUtc && o.CreatedAt < toUtc);
        if (statusFilter is not null)
        {
            query = query.Where(o => o.Status == statusFilter);
        }

        var orders = await query
            .Include(o => o.Items).ThenInclude(i => i.MenuItem)
            .Include(o => o.Table)
            .OrderByDescending(o => o.CreatedAt)
            .ToListAsync();

        var rows = orders.Select(o =>
        {
            var lines = string.Join(", ", o.Items.Select(i => $"{i.Qty}× {i.MenuItem.MenuName}"));
            return new KitchenHistoryRow
            {
                OrderId = o.OrderId,
                OrderNumber = o.OrderNumber,
                OrderType = o.OrderType,
                TableNumber = o.Table?.TableNumber,
                CustomerName = o.CustomerName,
                Status = o.Status,
                CreatedAt = o.CreatedAt,
                ReadyAt = o.Items.Count > 0 ? o.Items.Max(i => i.KitchenReadyAt) : null,
                PaidAt = o.PaidAt,
                ItemsSold = o.Items.Sum(i => i.Qty),
                Total = o.Total,
                Lines = lines,
                SearchText = $"{o.OrderNumber} {o.OrderType} {o.Table?.TableNumber} {o.CustomerName} {lines}"
            };
        }).ToList();

        var live = rows.Where(r => r.Status != "Cancelled").ToList();

        return View(new KitchenHistoryViewModel
        {
            Rows = rows,
            From = fromLocal,
            To = toLocal,
            Status = statusFilter,
            RangeClamped = clamped,
            TotalOrders = rows.Count,
            ItemsSold = live.Sum(r => r.ItemsSold),
            Revenue = live.Sum(r => r.Total),
            CancelledCount = rows.Count - live.Count
        });
    }
}
