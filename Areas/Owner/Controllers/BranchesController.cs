using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using RestroSync.Data;
using RestroSync.Models;
using RestroSync.Models.ViewModels;
using RestroSync.Services;

namespace RestroSync.Areas.Owner.Controllers;

[Authorize(Roles = "Owner")]
[Area("Owner")]
public class BranchesController : Controller
{
    private readonly AppDbContext _db;
    private readonly TenantService _tenant;

    public BranchesController(AppDbContext db, TenantService tenant)
    {
        _db = db;
        _tenant = tenant;
    }

    private async Task<Organization?> GetOrgOrRedirectAsync(int? userId = null)
    {
        userId ??= _tenant.CurrentUserId;
        if (userId is null)
        {
            return null;
        }
        return await _tenant.GetOrgForUserAsync(userId.Value);
    }

    public async Task<IActionResult> Index()
    {
        var org = await GetOrgOrRedirectAsync();
        if (org is null)
        {
            return View("NoOrg");
        }

        var restaurants = await _db.Restaurants.AsNoTracking()
            .Where(r => r.OrgId == org.OrgId)
            .OrderBy(r => r.RestaurantName)
            .ToListAsync();

        var restaurantIds = restaurants.Select(r => r.RestaurantId).ToList();

        var staffCounts = await _db.RestaurantMembers
            .Where(m => restaurantIds.Contains(m.RestaurantId))
            .GroupBy(m => m.RestaurantId)
            .Select(g => new { RestaurantId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.RestaurantId, x => x.Count);
        var tableCounts = await _db.Tables
            .Where(t => restaurantIds.Contains(t.RestaurantId))
            .GroupBy(t => t.RestaurantId)
            .Select(g => new { RestaurantId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.RestaurantId, x => x.Count);
        var menuCounts = await _db.MenuItems
            .Where(m => restaurantIds.Contains(m.RestaurantId) && m.Status == "Active")
            .GroupBy(m => m.RestaurantId)
            .Select(g => new { RestaurantId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.RestaurantId, x => x.Count);

        var rows = restaurants.Select(r => new OwnerBranchRow
        {
            RestaurantId = r.RestaurantId,
            RestaurantName = r.RestaurantName,
            Address = r.Address,
            Status = r.Status,
            StaffCount = staffCounts.TryGetValue(r.RestaurantId, out var sc) ? sc : 0,
            TableCount = tableCounts.TryGetValue(r.RestaurantId, out var tc) ? tc : 0,
            MenuCount = menuCounts.TryGetValue(r.RestaurantId, out var mc) ? mc : 0
        }).ToList();

        ViewData["Org"] = org;
        ViewData["Branches"] = rows;
        return View();
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(string restaurantName, string? address)
    {
        var org = await GetOrgOrRedirectAsync();
        if (org is null)
        {
            return View("NoOrg");
        }

        restaurantName = Data.InputSanitizer.SanitizeText(restaurantName ?? "", 200);

        if (!org.SubscriptionIsActive())
        {
            TempData["ErrorMessage"] = org.SubscriptionProblemMessage();
            return RedirectToAction(nameof(Index));
        }

        var activeCount = await _db.Restaurants.CountAsync(r => r.OrgId == org.OrgId && r.Status == "Active");
        if (activeCount >= org.BranchLimit)
        {
            TempData["ErrorMessage"] = $"You've reached the {org.BranchLimit}-branch limit on your {org.Plan} plan. Upgrade your plan (see Pricing) or deactivate an existing branch before adding another.";
            return RedirectToAction(nameof(Index));
        }

        if (string.IsNullOrWhiteSpace(restaurantName))
        {
            TempData["ErrorMessage"] = "Branch name is required.";
            return RedirectToAction(nameof(Index));
        }

        _db.Restaurants.Add(new Restaurant
        {
            OrgId = org.OrgId,
            RestaurantName = restaurantName,
            Address = string.IsNullOrWhiteSpace(address) ? null : Data.InputSanitizer.SanitizeText(address, 300),
            Status = "Active"
        });
        await _db.SaveChangesAsync();

        TempData["SuccessMessage"] = $"Branch \"{restaurantName}\" was created. You can now add staff and open its workspace.";
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(int id, string restaurantName, string? address)
    {
        var org = await GetOrgOrRedirectAsync();
        if (org is null)
        {
            return View("NoOrg");
        }

        var restaurant = await _db.Restaurants.FirstOrDefaultAsync(r => r.RestaurantId == id && r.OrgId == org.OrgId);
        if (restaurant is null)
        {
            TempData["ErrorMessage"] = "Branch not found.";
            return RedirectToAction(nameof(Index));
        }

        if (!org.SubscriptionIsActive())
        {
            TempData["ErrorMessage"] = org.SubscriptionProblemMessage();
            return RedirectToAction(nameof(Index));
        }

        restaurantName = Data.InputSanitizer.SanitizeText(restaurantName ?? "", 200);
        if (string.IsNullOrWhiteSpace(restaurantName))
        {
            TempData["ErrorMessage"] = "Branch name is required.";
            return RedirectToAction(nameof(Index));
        }

        restaurant.RestaurantName = restaurantName;
        restaurant.Address = string.IsNullOrWhiteSpace(address) ? null : Data.InputSanitizer.SanitizeText(address, 300);
        restaurant.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync();

        TempData["SuccessMessage"] = $"Branch \"{restaurantName}\" was updated.";
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ToggleStatus(int id)
    {
        var org = await GetOrgOrRedirectAsync();
        if (org is null)
        {
            return View("NoOrg");
        }

        var restaurant = await _db.Restaurants.FirstOrDefaultAsync(r => r.RestaurantId == id && r.OrgId == org.OrgId);
        if (restaurant is null)
        {
            TempData["ErrorMessage"] = "Branch not found.";
            return RedirectToAction(nameof(Index));
        }

        var activating = restaurant.Status != "Active";
        if (activating)
        {
            if (!org.SubscriptionIsActive())
            {
                TempData["ErrorMessage"] = org.SubscriptionProblemMessage();
                return RedirectToAction(nameof(Index));
            }

            var activeCount = await _db.Restaurants.CountAsync(r => r.OrgId == org.OrgId && r.Status == "Active");
            if (activeCount >= org.BranchLimit)
            {
                TempData["ErrorMessage"] = $"You've reached the {org.BranchLimit}-branch limit on your {org.Plan} plan. Upgrade your plan (see Pricing) to activate more branches.";
                return RedirectToAction(nameof(Index));
            }
        }

        restaurant.Status = activating ? "Active" : "Inactive";
        await _db.SaveChangesAsync();

        TempData["SuccessMessage"] = activating
            ? $"Branch \"{restaurant.RestaurantName}\" is now active."
            : $"Branch \"{restaurant.RestaurantName}\" was deactivated.";
        return RedirectToAction(nameof(Index));
    }

    /// <summary>
    /// Remembers the branch the owner clicked, then shows its workspace right inside the
    /// Owner area — no redirect into the Manager area. The owner can switch between
    /// branches and still keep their owner navigation while viewing that branch's sales,
    /// orders, reservations and inventory.
    /// </summary>
    public async Task<IActionResult> Open(int id)
    {
        var org = await GetOrgOrRedirectAsync();
        if (org is null)
        {
            return View("NoOrg");
        }

        var restaurant = await _db.Restaurants.FirstOrDefaultAsync(r => r.RestaurantId == id && r.OrgId == org.OrgId);
        if (restaurant is null)
        {
            TempData["ErrorMessage"] = "Branch not found.";
            return RedirectToAction(nameof(Index));
        }

        if (restaurant.Status != "Active")
        {
            TempData["ErrorMessage"] = "This branch is inactive. Reactivate it before opening its workspace.";
            return RedirectToAction(nameof(Index));
        }

        if (!org.SubscriptionIsActive())
        {
            TempData["ErrorMessage"] = org.SubscriptionProblemMessage();
            return RedirectToAction(nameof(Index));
        }

        // Remember this branch so the Owner area is scoped to it.
        _tenant.SetCurrentRestaurant(restaurant.RestaurantId);

        // Branches this owner can switch to (active only).
        var branchList = await _db.Restaurants
            .AsNoTracking()
            .Where(r => r.OrgId == org.OrgId && r.Status == "Active")
            .OrderBy(r => r.RestaurantName)
            .ToListAsync();

        var rid = restaurant.RestaurantId;
        var todayStart = DateTime.UtcNow.Date;
        var todayEnd = todayStart.AddDays(1);

        // Sales snapshot for this branch.
        var todayOrders = await _db.Orders
            .AsNoTracking()
            .Where(o => o.RestaurantId == rid && o.CreatedAt >= todayStart && o.CreatedAt < todayEnd)
            .Include(o => o.Items)
            .Include(o => o.Table)
            .OrderByDescending(o => o.CreatedAt)
            .ToListAsync();
        var revenue = todayOrders.Where(o => o.Status is "Paid" or "Completed").Sum(o => o.Total);
        var activeOrders = todayOrders.Count(o => o.Status is "Open" or "Preparing" or "Ready" or "Served");

        var tablesAvailable = await _db.Tables.CountAsync(t => t.RestaurantId == rid && t.Status == "Available");

        var upcomingReservations = await _db.Reservations
            .AsNoTracking()
            .Where(r => r.RestaurantId == rid
                        && r.StartAt >= DateTime.UtcNow
                        && (r.Status == "Confirmed" || r.Status == "Seated"))
            .Include(r => r.ReservationTables).ThenInclude(rt => rt.Table)
            .OrderBy(r => r.StartAt)
            .Take(8)
            .ToListAsync();

        var recentOrders = await _db.Orders
            .AsNoTracking()
            .Where(o => o.RestaurantId == rid)
            .Include(o => o.Items).ThenInclude(i => i.MenuItem)
            .Include(o => o.Table)
            .OrderByDescending(o => o.CreatedAt)
            .Take(8)
            .ToListAsync();

        // Inventory health for this branch (low / out-of-stock items).
        var inventories = await _db.InventoryItems
            .AsNoTracking()
            .Where(i => i.RestaurantId == rid && i.Status == "Active")
            .Include(i => i.Batches)
            .OrderBy(i => i.InventoryName)
            .ToListAsync();

        // Team members assigned to THIS branch (for the team card in the workspace).
        var branchMembers = await _db.RestaurantMembers
            .AsNoTracking()
            .Where(m => m.RestaurantId == rid)
            .Include(m => m.User)
            .OrderBy(m => m.Role).ThenBy(m => m.User.FirstName).ThenBy(m => m.User.LastName)
            .ToListAsync();

        var today = DateTime.Today;
        var inventoryAlerts = inventories
            .Select(i =>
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

        ViewData["Org"] = org;
        ViewData["Restaurant"] = restaurant;
        ViewData["BranchList"] = branchList;
        ViewData["TodayOrders"] = todayOrders;
        ViewData["Revenue"] = revenue;
        ViewData["ActiveOrders"] = activeOrders;
        ViewData["TablesAvailable"] = tablesAvailable;
        ViewData["UpcomingReservations"] = upcomingReservations;
        ViewData["RecentOrders"] = recentOrders;
        ViewData["InventoryAlerts"] = inventoryAlerts;
        ViewData["InventoryCount"] = inventories.Count;
        ViewData["BranchMembers"] = branchMembers;
        return View("Workspace");
    }
}
