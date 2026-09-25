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
    private readonly CloudinaryService _cloudinary;
    private readonly ILogger<MenuController> _logger;

    /// <summary>Photos bigger than this are refused before Cloudinary is ever called.</summary>
    private const long MaxImageBytes = 5 * 1024 * 1024;

    public MenuController(AppDbContext db, TenantService tenant, CloudinaryService cloudinary, ILogger<MenuController> logger)
    {
        _db = db;
        _tenant = tenant;
        _cloudinary = cloudinary;
        _logger = logger;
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
            MenuImg = m.MenuImg,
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
        string[]? ingredientId, string[]? qtyReq, IFormFile? image)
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

        // The photo is uploaded BEFORE the row is written: if Cloudinary refuses the file the item is
        // not created either, so a manager never ends up with a dish that silently lost its picture.
        var upload = await TryUploadImageAsync(image, restaurant.RestaurantId);
        if (upload.Error is not null)
        {
            TempData["ErrorMessage"] = upload.Error;
            return RedirectToAction(nameof(Index));
        }

        var item = new MenuItem
        {
            RestaurantId = restaurant.RestaurantId,
            CategoryId = category.CategoryId,
            MenuName = menuName,
            Description = description,
            Price = price,
            MenuImg = upload.Photo?.SecureUrl,
            MenuImgPublicId = upload.Photo?.PublicId,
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
        string[]? ingredientId, string[]? qtyReq, IFormFile? image, bool removeImage)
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

        // A new file REPLACES the photo; ticking "remove" clears it back to the shared placeholder.
        // Either way the asset we stop referencing is destroyed AFTER the row is saved below.
        var previousPublicId = item.MenuImgPublicId;

        if (image is { Length: > 0 })
        {
            var upload = await TryUploadImageAsync(image, restaurant.RestaurantId);
            if (upload.Error is not null)
            {
                TempData["ErrorMessage"] = upload.Error;
                return RedirectToAction(nameof(Index));
            }

            item.MenuImg = upload.Photo!.SecureUrl;
            item.MenuImgPublicId = upload.Photo.PublicId;
        }
        else if (removeImage)
        {
            item.MenuImg = null;
            item.MenuImgPublicId = null;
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

        // Only once the row has let go of the old asset: an image must never be destroyed while the
        // item still points at it.
        if (item.MenuImgPublicId != previousPublicId)
        {
            await DeleteImageAsync(previousPublicId);
        }

        TempData["SuccessMessage"] = $"\"{item.MenuName}\" was updated with {linked} ingredient(s).";
        return RedirectToAction(nameof(Index));
    }

    /// <summary>
    /// Drops a dish's photo: the item stops pointing at it AND the asset is destroyed on Cloudinary, so
    /// removing a picture frees the storage instead of leaving an orphan behind. The shared placeholder
    /// takes over on the menu list and on the till.
    /// </summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> RemoveImage(int id)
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

        if (string.IsNullOrWhiteSpace(item.MenuImg) && string.IsNullOrWhiteSpace(item.MenuImgPublicId))
        {
            TempData["ErrorMessage"] = $"\"{item.MenuName}\" has no photo to remove.";
            return RedirectToAction(nameof(Index));
        }

        var previousPublicId = item.MenuImgPublicId;
        item.MenuImg = null;
        item.MenuImgPublicId = null;
        item.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync();

        await DeleteImageAsync(previousPublicId);

        TempData["SuccessMessage"] = $"The photo of \"{item.MenuName}\" was removed — the default image is shown now.";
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

    /// <summary>
    /// Uploads an optional dish photo. Returns the uploaded asset and a ready-to-show error message —
    /// exactly one of the two is ever set, and no photo at all (null file) is not an error.
    /// </summary>
    private async Task<(CloudinaryUpload? Photo, string? Error)> TryUploadImageAsync(IFormFile? image, int restaurantId)
    {
        if (image is null || image.Length == 0)
        {
            return (null, null);
        }

        if (image.Length > MaxImageBytes)
        {
            return (null, "That photo is larger than 5 MB. Please pick a smaller one.");
        }

        if (image.ContentType is null || !image.ContentType.StartsWith("image/", StringComparison.OrdinalIgnoreCase))
        {
            return (null, "Only image files (JPG, PNG or WebP) can be used as a menu photo.");
        }

        if (!_cloudinary.IsConfigured)
        {
            return (null, "Photo uploads are not configured yet — ask the platform admin to add the Cloudinary keys.");
        }

        try
        {
            await using var stream = image.OpenReadStream();
            var photo = await _cloudinary.UploadMenuImageAsync(
                stream, image.FileName, image.ContentType, restaurantId, HttpContext.RequestAborted);

            return (photo, null);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Uploading a menu photo for branch {RestaurantId} failed.", restaurantId);

            return (null, ex is InvalidOperationException
                ? $"The photo could not be uploaded — {ex.Message}"
                : "The photo could not be uploaded. Please try again.");
        }
    }

    /// <summary>
    /// Destroys a Cloudinary asset we have stopped referencing. Best effort on purpose: a storage hiccup
    /// must never undo a change the manager already made, so it only logs.
    /// </summary>
    private async Task DeleteImageAsync(string? publicId)
    {
        if (string.IsNullOrWhiteSpace(publicId))
        {
            return;
        }

        try
        {
            await _cloudinary.DeleteAsync(publicId, HttpContext.RequestAborted);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Deleting Cloudinary asset {PublicId} failed.", publicId);
        }
    }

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
