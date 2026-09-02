using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using RestroSync.Data;
using RestroSync.Models;
using RestroSync.Models.ViewModels;

namespace RestroSync.Areas.Admin.Controllers;

[Authorize(Roles = "Admin")]
[Area("Admin")]
public class MenuController : Controller
{
    private readonly AppDbContext _db;
    private readonly ILogger<MenuController> _logger;

    public MenuController(AppDbContext db, ILogger<MenuController> logger)
    {
        _db = db;
        _logger = logger;
    }

    public async Task<IActionResult> Index(string? status, string? search)
    {
        status ??= "Active";

        var vm = new MenuIndexViewModel
        {
            Items = await BuildRowsAsync(status, search),
            Categories = await _db.Categories.OrderBy(c => c.CategoryName).ToListAsync(),
            InventoryOptions = await ActiveInventoryOptionsAsync(),
            StatusFilter = status,
            Search = search
        };

        return View(vm);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(MenuItemForm form)
    {
        if (!ModelState.IsValid)
        {
            return await ReRenderIndexAsync(form, showCreateModal: true);
        }

        var item = new MenuItem
        {
            CategoryId = form.CategoryId,
            MenuName = InputSanitizer.SanitizeText(form.MenuName, 150),
            Description = string.IsNullOrWhiteSpace(form.Description) ? null : InputSanitizer.SanitizeText(form.Description, 500),
            Price = form.Price,
            PreparationTime = form.PreparationTime,
            IsAvailable = form.IsAvailable,
            Status = "Active",
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };

        _db.MenuItems.Add(item);
        await _db.SaveChangesAsync();

        await ReplaceIngredientsAsync(item.MenuItemId, form.Ingredients);
        await _db.SaveChangesAsync();

        TempData["SuccessMessage"] = $"Menu item \"{item.MenuName}\" was created.";
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(MenuItemForm form)
    {
        if (form.MenuItemId is null)
        {
            return RedirectToAction(nameof(Index));
        }

        var item = await _db.MenuItems.FirstOrDefaultAsync(m => m.MenuItemId == form.MenuItemId.Value);
        if (item is null)
        {
            TempData["ErrorMessage"] = "Menu item not found.";
            return RedirectToAction(nameof(Index));
        }

        // Re-validate only the MenuItemForm fields the user actually posted.
        ModelState.Clear();
        TryValidateModel(form);

        if (!ModelState.IsValid)
        {
            return await ReRenderIndexAsync(form, editId: form.MenuItemId.Value);
        }

        item.CategoryId = form.CategoryId;
        item.MenuName = InputSanitizer.SanitizeText(form.MenuName, 150);
        item.Description = string.IsNullOrWhiteSpace(form.Description) ? null : InputSanitizer.SanitizeText(form.Description, 500);
        item.Price = form.Price;
        item.PreparationTime = form.PreparationTime;
        item.IsAvailable = form.IsAvailable;
        item.UpdatedAt = DateTime.UtcNow;

        await ReplaceIngredientsAsync(item.MenuItemId, form.Ingredients);

        await _db.SaveChangesAsync();

        TempData["SuccessMessage"] = $"Menu item \"{item.MenuName}\" was updated.";
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ToggleAvailability(int id, bool available)
    {
        var item = await _db.MenuItems.FindAsync(id);
        if (item is not null)
        {
            item.IsAvailable = available;
            item.UpdatedAt = DateTime.UtcNow;
            await _db.SaveChangesAsync();
            TempData["SuccessMessage"] = $"\"{item.MenuName}\" is now {(available ? "available" : "hidden")} on the menu.";
        }
        return RedirectToAction(nameof(Index));
    }

    /// <summary>Soft delete — marks the item inactive instead of removing it.</summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Deactivate(int id)
    {
        var item = await _db.MenuItems.FindAsync(id);
        if (item is not null && item.Status != "Inactive")
        {
            item.Status = "Inactive";
            item.UpdatedAt = DateTime.UtcNow;
            await _db.SaveChangesAsync();
            TempData["SuccessMessage"] = $"\"{item.MenuName}\" was deactivated.";
        }
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Activate(int id)
    {
        var item = await _db.MenuItems.FindAsync(id);
        if (item is not null && item.Status != "Active")
        {
            item.Status = "Active";
            item.UpdatedAt = DateTime.UtcNow;
            await _db.SaveChangesAsync();
            TempData["SuccessMessage"] = $"\"{item.MenuName}\" was reactivated.";
        }
        return RedirectToAction(nameof(Index));
    }

    // ---------- helpers ----------

    private async Task<List<MenuItemRow>> BuildRowsAsync(string status, string? search)
    {
        IQueryable<MenuItem> query = _db.MenuItems
            .AsNoTracking()
            .Include(m => m.Category)
            .Include(m => m.Ingredients)
            .ThenInclude(i => i.Inventory);

        if (!string.Equals(status, "All", StringComparison.OrdinalIgnoreCase))
        {
            query = query.Where(m => m.Status == status);
        }
        if (!string.IsNullOrWhiteSpace(search))
        {
            query = query.Where(m => m.MenuName.Contains(search));
        }

        var items = await query.OrderBy(m => m.MenuName).ToListAsync();

        // Stock on hand per inventory item = sum of qty_remaining across batches.
        var inventoryIds = items.SelectMany(m => m.Ingredients).Select(i => i.InventoryId).Distinct().ToList();
        var stocks = await _db.InventoryBatches
            .AsNoTracking()
            .Where(b => inventoryIds.Contains(b.InventoryId))
            .GroupBy(b => b.InventoryId)
            .Select(g => new { InventoryId = g.Key, Stock = g.Sum(b => b.QtyRemaining) })
            .ToDictionaryAsync(x => x.InventoryId, x => x.Stock);

        return items.Select(m =>
        {
            var ingredients = m.Ingredients
                .Select(i => new IngredientRow
                {
                    InventoryId = i.InventoryId,
                    InventoryName = i.Inventory.InventoryName,
                    Unit = i.Inventory.UnitType,
                    Required = i.QtyReq,
                    Stock = stocks.TryGetValue(i.InventoryId, out var stock) ? stock : 0
                })
                .OrderBy(i => i.InventoryName)
                .ToList();

            var anyOut = ingredients.Any(i => i.Stock == 0);
            var anyLow = ingredients.Any(i => i.Stock > 0 && i.Stock < i.Required);
            var stockState = anyOut ? "out" : anyLow ? "low" : "ok";

            return new MenuItemRow
            {
                MenuItemId = m.MenuItemId,
                MenuName = m.MenuName,
                CategoryId = m.CategoryId,
                CategoryName = m.Category?.CategoryName ?? "Uncategorized",
                Description = m.Description,
                Price = m.Price,
                IsAvailable = m.IsAvailable,
                PreparationTime = m.PreparationTime,
                Status = m.Status,
                Ingredients = ingredients,
                StockState = stockState
            };
        }).ToList();
    }

    private async Task<List<InventoryOption>> ActiveInventoryOptionsAsync() =>
        await _db.InventoryItems
            .AsNoTracking()
            .Where(i => i.Status == "Active")
            .OrderBy(i => i.InventoryName)
            .Select(i => new InventoryOption { InventoryId = i.InventoryId, Name = i.InventoryName, Unit = i.UnitType })
            .ToListAsync();

    /// <summary>Replaces a menu item's recipe (menu_ingredients) with the posted lines.</summary>
    private async Task ReplaceIngredientsAsync(int menuItemId, List<MenuIngredientFormItem>? lines)
    {
        var existing = await _db.MenuIngredients
            .Where(mi => mi.MenuItemId == menuItemId)
            .ToListAsync();
        _db.MenuIngredients.RemoveRange(existing);

        var valid = (lines ?? new List<MenuIngredientFormItem>())
            .Where(l => l.InventoryId > 0 && l.QtyReq > 0)
            .GroupBy(l => l.InventoryId)
            .Select(g => g.First());

        foreach (var line in valid)
        {
            _db.MenuIngredients.Add(new MenuIngredient
            {
                MenuItemId = menuItemId,
                InventoryId = line.InventoryId,
                QtyReq = line.QtyReq
            });
        }
    }

    private async Task<IActionResult> ReRenderIndexAsync(MenuItemForm form, bool showCreateModal = false, int editId = 0)
    {
        var status = HttpContext.Request.Query["status"].ToString();
        if (string.IsNullOrWhiteSpace(status)) status = "Active";
        var search = HttpContext.Request.Query["search"].ToString();

        var vm = new MenuIndexViewModel
        {
            Items = await BuildRowsAsync(status, search),
            Categories = await _db.Categories.OrderBy(c => c.CategoryName).ToListAsync(),
            InventoryOptions = await ActiveInventoryOptionsAsync(),
            StatusFilter = status,
            Search = search,
            ShowCreateModal = showCreateModal,
            EditId = editId,
            Form = form
        };
        return View(nameof(Index), vm);
    }
}
