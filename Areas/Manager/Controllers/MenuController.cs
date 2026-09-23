using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using RestroSync.Data;
using RestroSync.Models;
using RestroSync.Models.ViewModels;
using RestroSync.Services;

namespace RestroSync.Areas.Manager.Controllers;

/// <summary>
/// Menu management for the manager's current branch: create/edit items (with their
/// recipe — the menu_ingredients links to inventory), toggle availability, and
/// activate/deactivate items. Categories live in the shared `categories` catalogue,
/// so a new category typed into the dialog is created once and reused everywhere.
/// </summary>
[Authorize(Roles = "Manager,Owner")]
[Area("Manager")]
public class MenuController : Controller
{
    private readonly AppDbContext _db;
    private readonly TenantService _tenant;

    public MenuController(AppDbContext db, TenantService tenant)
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

        var rid = restaurant.RestaurantId;

        var items = await _db.MenuItems
            .AsNoTracking()
            .Where(m => m.RestaurantId == rid)
            .Include(m => m.Category)
            .Include(m => m.Ingredients).ThenInclude(i => i.Inventory)
            .OrderBy(m => m.Category.CategoryName)
            .ThenBy(m => m.MenuName)
            .ToListAsync();

        var rows = items.Select(m => new ManagerMenuItemRow
        {
            MenuItemId = m.MenuItemId,
            MenuName = m.MenuName,
            Description = m.Description,
            CategoryId = m.CategoryId,
            CategoryName = m.Category.CategoryName,
            Price = m.Price,
            IsAvailable = m.IsAvailable,
            PreparationTime = m.PreparationTime,
            Status = m.Status,
            IngredientCount = m.Ingredients.Count,
            UpdatedAt = m.UpdatedAt,
            Ingredients = m.Ingredients
                .Select(i => new ManagerMenuIngredientRow
                {
                    InventoryId = i.InventoryId,
                    InventoryName = i.Inventory.InventoryName,
                    UnitType = i.Inventory.UnitType,
                    QtyReq = i.QtyReq
                })
                .OrderBy(i => i.InventoryName)
                .ToList()
        }).ToList();

        var categories = await _db.Categories.AsNoTracking()
            .OrderBy(c => c.CategoryName)
            .Select(c => new ManagerOption { Id = c.CategoryId, Name = c.CategoryName })
            .ToListAsync();

        var inventoryOptions = await _db.InventoryItems.AsNoTracking()
            .Where(i => i.RestaurantId == rid)
            .OrderBy(i => i.InventoryName)
            .Select(i => new ManagerOption
            {
                Id = i.InventoryId,
                Name = i.InventoryName,
                Extra = i.Status == "Active" ? i.UnitType : i.UnitType + " · inactive"
            })
            .ToListAsync();

        return View(new ManagerMenuViewModel
        {
            Restaurant = restaurant,
            Items = rows,
            Categories = categories,
            InventoryOptions = inventoryOptions
        });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(
        string menuName, string? description, int? categoryId, string? newCategory,
        decimal price, bool isAvailable, int preparationTime, string status,
        string[]? ingredientId, string[]? qtyReq)
    {
        var (restaurant, error) = await ResolveBranchAsync();
        if (restaurant is null)
        {
            return error!;
        }

        menuName = InputSanitizer.SanitizeText(menuName, 150);
        description = string.IsNullOrWhiteSpace(description) ? null : InputSanitizer.SanitizeText(description, 500);
        status = status == "Inactive" ? "Inactive" : "Active";

        if (string.IsNullOrWhiteSpace(menuName))
        {
            TempData["ErrorMessage"] = "Menu name is required.";
            return RedirectToAction(nameof(Index));
        }

        if (price < 0 || preparationTime < 0)
        {
            TempData["ErrorMessage"] = "Price and preparation time can't be negative.";
            return RedirectToAction(nameof(Index));
        }

        var category = await ResolveCategoryAsync(categoryId, newCategory);
        if (category is null)
        {
            TempData["ErrorMessage"] = "Please choose a category or type a new category name.";
            return RedirectToAction(nameof(Index));
        }

        var item = new MenuItem
        {
            RestaurantId = restaurant.RestaurantId,
            CategoryId = category.CategoryId,
            MenuName = menuName,
            Description = description,
            Price = price,
            IsAvailable = isAvailable,
            PreparationTime = preparationTime,
            Status = status,
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };

        _db.MenuItems.Add(item);
        await _db.SaveChangesAsync();

        var linked = await SyncIngredientsAsync(item, ingredientId, qtyReq, restaurant.RestaurantId);
        await _db.SaveChangesAsync();

        TempData["SuccessMessage"] = $"\"{item.MenuName}\" was created with {linked} ingredient(s).";
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(
        int id, string menuName, string? description, int? categoryId, string? newCategory,
        decimal price, bool isAvailable, int preparationTime, string status,
        string[]? ingredientId, string[]? qtyReq)
    {
        var (restaurant, error) = await ResolveBranchAsync();
        if (restaurant is null)
        {
            return error!;
        }

        var item = await _db.MenuItems
            .Include(m => m.Ingredients)
            .FirstOrDefaultAsync(m => m.MenuItemId == id && m.RestaurantId == restaurant.RestaurantId);

        if (item is null)
        {
            TempData["ErrorMessage"] = "Menu item not found on this branch.";
            return RedirectToAction(nameof(Index));
        }

        menuName = InputSanitizer.SanitizeText(menuName, 150);
        description = string.IsNullOrWhiteSpace(description) ? null : InputSanitizer.SanitizeText(description, 500);
        status = status == "Inactive" ? "Inactive" : "Active";

        if (string.IsNullOrWhiteSpace(menuName))
        {
            TempData["ErrorMessage"] = "Menu name is required.";
            return RedirectToAction(nameof(Index));
        }

        if (price < 0 || preparationTime < 0)
        {
            TempData["ErrorMessage"] = "Price and preparation time can't be negative.";
            return RedirectToAction(nameof(Index));
        }

        var category = await ResolveCategoryAsync(categoryId, newCategory);
        if (category is null)
        {
            TempData["ErrorMessage"] = "Please choose a category or type a new category name.";
            return RedirectToAction(nameof(Index));
        }

        item.MenuName = menuName;
        item.Description = description;
        item.CategoryId = category.CategoryId;
        item.Price = price;
        item.IsAvailable = isAvailable;
        item.PreparationTime = preparationTime;
        item.Status = status;
        item.UpdatedAt = DateTime.UtcNow;

        var linked = await SyncIngredientsAsync(item, ingredientId, qtyReq, restaurant.RestaurantId);
        await _db.SaveChangesAsync();

        TempData["SuccessMessage"] = $"\"{item.MenuName}\" was updated with {linked} ingredient(s).";
        return RedirectToAction(nameof(Index));
    }

    /// <summary>Flips the "available today" flag shown to waiters/kitchen.</summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ToggleAvailable(int id)
    {
        var (restaurant, error) = await ResolveBranchAsync();
        if (restaurant is null)
        {
            return error!;
        }

        var item = await _db.MenuItems.FirstOrDefaultAsync(m => m.MenuItemId == id && m.RestaurantId == restaurant.RestaurantId);
        if (item is null)
        {
            TempData["ErrorMessage"] = "Menu item not found on this branch.";
            return RedirectToAction(nameof(Index));
        }

        item.IsAvailable = !item.IsAvailable;
        item.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync();

        TempData["SuccessMessage"] = $"\"{item.MenuName}\" is now {(item.IsAvailable ? "available" : "unavailable")}.";
        return RedirectToAction(nameof(Index));
    }

    /// <summary>Soft delete / restore — items are never removed from the database.</summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ToggleStatus(int id)
    {
        var (restaurant, error) = await ResolveBranchAsync();
        if (restaurant is null)
        {
            return error!;
        }

        var item = await _db.MenuItems.FirstOrDefaultAsync(m => m.MenuItemId == id && m.RestaurantId == restaurant.RestaurantId);
        if (item is null)
        {
            TempData["ErrorMessage"] = "Menu item not found on this branch.";
            return RedirectToAction(nameof(Index));
        }

        item.Status = item.Status == "Active" ? "Inactive" : "Active";
        item.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync();

        TempData["SuccessMessage"] = $"\"{item.MenuName}\" was {(item.Status == "Active" ? "reactivated" : "deactivated")}.";
        return RedirectToAction(nameof(Index));
    }

    // ---------------------------------------------------------------- helpers

    private async Task<(Restaurant? Restaurant, IActionResult? Error)> ResolveBranchAsync()
    {
        var userId = _tenant.CurrentUserId;
        if (userId is null)
        {
            return (null, Challenge());
        }

        var restaurant = await _tenant.ResolveRestaurantAsync(userId.Value);
        if (restaurant is null)
        {
            TempData["ErrorMessage"] = await _tenant.GetNoOperableBranchMessageAsync(userId.Value)
                ?? "No branch assigned to your account.";
            return (null, RedirectToAction(nameof(Index)));
        }

        return (restaurant, null);
    }

    /// <summary>
    /// Resolves the dialog's category: an explicit id, or a brand-new category name
    /// (matched case-insensitively against the shared catalogue so it is never duplicated).
    /// </summary>
    private async Task<Category?> ResolveCategoryAsync(int? categoryId, string? newCategory)
    {
        var name = InputSanitizer.SanitizeText(newCategory, 100);
        if (!string.IsNullOrWhiteSpace(name))
        {
            var existing = await _db.Categories
                .FirstOrDefaultAsync(c => c.CategoryName.ToLower() == name.ToLower());
            if (existing is not null)
            {
                return existing;
            }

            var created = new Category { CategoryName = name, CreatedAt = DateTime.UtcNow };
            _db.Categories.Add(created);
            // Persist immediately so the new row has a CategoryId before the menu item
            // references it (assigning a 0 FK would violate the menu_items FK constraint).
            await _db.SaveChangesAsync();
            return created;
        }

        if (categoryId is int id and > 0)
        {
            return await _db.Categories.FirstOrDefaultAsync(c => c.CategoryId == id);
        }

        return null;
    }

    /// <summary>
    /// Replaces a menu item's recipe from the posted repeater rows. Only inventory that
    /// belongs to this branch is accepted, and quantities must be positive.
    /// </summary>
    private async Task<int> SyncIngredientsAsync(MenuItem item, string[]? ingredientId, string[]? qtyReq, int restaurantId)
    {
        var existing = await _db.MenuIngredients.Where(mi => mi.MenuItemId == item.MenuItemId).ToListAsync();
        _db.MenuIngredients.RemoveRange(existing);

        if (ingredientId is null || ingredientId.Length == 0)
        {
            return 0;
        }

        var validIds = await _db.InventoryItems
            .Where(i => i.RestaurantId == restaurantId)
            .Select(i => i.InventoryId)
            .ToListAsync();

        var added = 0;
        for (var i = 0; i < ingredientId.Length; i++)
        {
            if (!int.TryParse(ingredientId[i], out var invId) || invId <= 0 || !validIds.Contains(invId))
            {
                continue;
            }

            var qtyRaw = qtyReq is not null && i < qtyReq.Length ? qtyReq[i] : null;
            if (!int.TryParse(qtyRaw, out var qty) || qty <= 0)
            {
                continue;
            }

            _db.MenuIngredients.Add(new MenuIngredient
            {
                MenuItemId = item.MenuItemId,
                InventoryId = invId,
                RestaurantId = restaurantId,
                QtyReq = qty
            });
            added++;
        }

        return added;
    }
}
