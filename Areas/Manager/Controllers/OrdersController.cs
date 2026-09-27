using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using RestroSync.Data;
using RestroSync.Models;
using RestroSync.Services;

namespace RestroSync.Areas.Manager.Controllers;

[Authorize(Roles = "Manager,Owner")]
[Area("Manager")]
public class OrdersController : Controller
{
    private readonly AppDbContext _db;
    private readonly TenantService _tenant;
    private readonly InventoryStockService _stock;

    public OrdersController(AppDbContext db, TenantService tenant, InventoryStockService stock)
    {
        _db = db;
        _tenant = tenant;
        _stock = stock;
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

    /// <summary>Moves an order to the next stage, or cancels it. Completing an order consumes its recipe ingredients FEFO.</summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SetStatus(int id, string status, bool overrideShortage = false)
    {
        var userId = _tenant.CurrentUserId;
        if (userId is null)
        {
            return Challenge();
        }

        var restaurant = await _tenant.ResolveRestaurantAsync(userId.Value);
        if (restaurant is null)
        {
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

        var valid = new[] { "Open", "Preparing", "Ready", "Served", "Paid", "Completed", "Cancelled" };
        if (!valid.Contains(status))
        {
            TempData["ErrorMessage"] = "Invalid status.";
            return RedirectToAction(nameof(Index));
        }

        if (order.Status == status)
        {
            TempData["ErrorMessage"] = $"Order {order.OrderNumber} is already {status}.";
            return RedirectToAction(nameof(Index));
        }

        // Completing an order consumes its recipe ingredients from inventory, FEFO.
        // Runs BEFORE the status change so insufficient stock leaves the order uncompleted
        // (unless an authorized manager explicitly overrides the shortage).
        InventoryStockService.ConsumptionResult? consumption = null;
        if (status == "Completed")
        {
            try
            {
                consumption = await _stock.ConsumeOrderAsync(
                    restaurant.RestaurantId, order.OrderId, _tenant.CurrentUserId, overrideShortage);
            }
            catch (InventoryStockService.InsufficientInventoryException ex)
            {
                TempData["ErrorMessage"] = ex.Message;
                return RedirectToAction(nameof(Index), new { status = Request.Query["status"] });
            }
            catch (InvalidOperationException ex)
            {
                TempData["ErrorMessage"] = ex.Message;
                return RedirectToAction(nameof(Index), new { status = Request.Query["status"] });
            }
        }

        order.Status = status;
        if (status == "Ready")
        {
            // Same rule as the kitchen board: finishing a ticket stamps its unfinished lines, so an
            // add-on ordered afterwards shows up as new work instead of riding along as ready.
            KitchenTickets.MarkReady(order.Items, DateTime.UtcNow);
        }

        if (status is "Paid" or "Completed")
        {
            order.PaidAt = DateTime.UtcNow;
            order.PaymentMethod ??= "Cash";
            if (order.TableId.HasValue)
            {
                var table = await _db.Tables.FindAsync(order.TableId.Value);
                if (table is not null && table.Status == "Occupied")
                {
                    table.Status = "Available";
                }
            }
        }
        else if (status == "Cancelled" && order.TableId.HasValue)
        {
            var table = await _db.Tables.FindAsync(order.TableId.Value);
            if (table is not null && table.Status == "Occupied")
            {
                table.Status = "Available";
            }
        }

        await _db.SaveChangesAsync();
        TempData["SuccessMessage"] = consumption is { TotalQuantity: > 0 }
            ? $"Order {order.OrderNumber} completed — {consumption.TotalQuantity} unit(s) consumed across {consumption.BatchCount} batch(es), ingredient cost ₱{consumption.TotalCost:N2}."
                + (consumption.ShortageOverride ? " A shortage was overridden and recorded." : string.Empty)
            : $"Order {order.OrderNumber} marked as {status}.";
        return RedirectToAction(nameof(Index), new { status = Request.Query["status"] });
    }
}
