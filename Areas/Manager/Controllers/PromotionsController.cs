using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using RestroSync.Data;
using RestroSync.Models;
using RestroSync.Models.ViewModels;
using RestroSync.Services;

namespace RestroSync.Areas.Manager.Controllers;

/// <summary>
/// Promotion management for the manager's branch. Promotions are percentage or
/// fixed-amount discounts that can target the whole menu or a single item, with an
/// optional schedule and minimum order. Deactivated promotions are kept for history.
/// </summary>
[Authorize(Roles = "Manager,Owner")]
[Area("Manager")]
public class PromotionsController : Controller
{
    private static readonly string[] DiscountTypes = { "Percent", "Fixed" };

    private readonly AppDbContext _db;
    private readonly TenantService _tenant;

    public PromotionsController(AppDbContext db, TenantService tenant)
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

        var promotions = await _db.Promotions
            .AsNoTracking()
            .Where(p => p.RestaurantId == rid)
            .Include(p => p.MenuItem)
            .OrderByDescending(p => p.Status == "Active")
            .ThenBy(p => p.PromotionName)
            .ToListAsync();

        var today = DateTime.UtcNow.Date;
        var rows = promotions.Select(p => new ManagerPromotionRow
        {
            PromotionId = p.PromotionId,
            PromotionName = p.PromotionName,
            Code = p.Code,
            Description = p.Description,
            DiscountType = p.DiscountType,
            DiscountValue = p.DiscountValue,
            MinOrderAmount = p.MinOrderAmount,
            MenuItemId = p.MenuItemId,
            MenuItemName = p.MenuItem?.MenuName,
            StartDate = p.StartDate,
            EndDate = p.EndDate,
            Status = p.Status,
            Schedule = p.Status != "Active" ? "Inactive"
                : p.EndDate.HasValue && p.EndDate.Value.Date < today ? "Expired"
                : p.StartDate.HasValue && p.StartDate.Value.Date > today ? "Scheduled"
                : "Active"
        }).ToList();

        var menuOptions = await _db.MenuItems.AsNoTracking()
            .Where(m => m.RestaurantId == rid && m.Status == "Active")
            .OrderBy(m => m.MenuName)
            .Select(m => new ManagerOption { Id = m.MenuItemId, Name = m.MenuName })
            .ToListAsync();

        return View(new ManagerPromotionsViewModel
        {
            Restaurant = restaurant,
            Promotions = rows,
            MenuOptions = menuOptions,
            DiscountTypes = DiscountTypes
        });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(
        string promotionName, string? code, string? description, string discountType, decimal discountValue,
        decimal minOrderAmount, int? menuItemId, DateTime? startDate, DateTime? endDate)
    {
        var (restaurant, error) = await ResolveBranchAsync();
        if (restaurant is null)
        {
            return error!;
        }

        var validation = await ValidateAsync(restaurant.RestaurantId, promotionName, discountType, discountValue, minOrderAmount, menuItemId, startDate, endDate);
        if (validation.Error is not null)
        {
            TempData["ErrorMessage"] = validation.Error;
            return RedirectToAction(nameof(Index));
        }

        _db.Promotions.Add(new Promotion
        {
            RestaurantId = restaurant.RestaurantId,
            PromotionName = validation.Name,
            Code = NullIfBlank(code, 50),
            Description = NullIfBlank(description, 500),
            DiscountType = validation.Type,
            DiscountValue = discountValue,
            MinOrderAmount = minOrderAmount < 0 ? 0 : minOrderAmount,
            MenuItemId = validation.MenuItemId,
            StartDate = startDate?.Date,
            EndDate = endDate?.Date,
            Status = "Active",
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        });
        await _db.SaveChangesAsync();

        TempData["SuccessMessage"] = $"Promotion \"{validation.Name}\" was created.";
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(
        int id, string promotionName, string? code, string? description, string discountType, decimal discountValue,
        decimal minOrderAmount, int? menuItemId, DateTime? startDate, DateTime? endDate, string status)
    {
        var (restaurant, error) = await ResolveBranchAsync();
        if (restaurant is null)
        {
            return error!;
        }

        var promotion = await _db.Promotions.FirstOrDefaultAsync(p => p.PromotionId == id && p.RestaurantId == restaurant.RestaurantId);
        if (promotion is null)
        {
            TempData["ErrorMessage"] = "Promotion not found on this branch.";
            return RedirectToAction(nameof(Index));
        }

        var validation = await ValidateAsync(restaurant.RestaurantId, promotionName, discountType, discountValue, minOrderAmount, menuItemId, startDate, endDate);
        if (validation.Error is not null)
        {
            TempData["ErrorMessage"] = validation.Error;
            return RedirectToAction(nameof(Index));
        }

        promotion.PromotionName = validation.Name;
        promotion.Code = NullIfBlank(code, 50);
        promotion.Description = NullIfBlank(description, 500);
        promotion.DiscountType = validation.Type;
        promotion.DiscountValue = discountValue;
        promotion.MinOrderAmount = minOrderAmount < 0 ? 0 : minOrderAmount;
        promotion.MenuItemId = validation.MenuItemId;
        promotion.StartDate = startDate?.Date;
        promotion.EndDate = endDate?.Date;
        promotion.Status = status == "Inactive" ? "Inactive" : "Active";
        promotion.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync();

        TempData["SuccessMessage"] = $"Promotion \"{promotion.PromotionName}\" was updated.";
        return RedirectToAction(nameof(Index));
    }

    /// <summary>Deactivates/reactivates a promotion (kept for history).</summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ToggleStatus(int id)
    {
        var (restaurant, error) = await ResolveBranchAsync();
        if (restaurant is null)
        {
            return error!;
        }

        var promotion = await _db.Promotions.FirstOrDefaultAsync(p => p.PromotionId == id && p.RestaurantId == restaurant.RestaurantId);
        if (promotion is null)
        {
            TempData["ErrorMessage"] = "Promotion not found on this branch.";
            return RedirectToAction(nameof(Index));
        }

        promotion.Status = promotion.Status == "Active" ? "Inactive" : "Active";
        promotion.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync();

        TempData["SuccessMessage"] = $"Promotion \"{promotion.PromotionName}\" was {(promotion.Status == "Active" ? "activated" : "deactivated")}.";
        return RedirectToAction(nameof(Index));
    }

    // ---------------------------------------------------------------- helpers

    private sealed record ValidationResult(string Name, string Type, int? MenuItemId, string? Error);

    private async Task<ValidationResult> ValidateAsync(
        int restaurantId, string? promotionName, string? discountType, decimal discountValue,
        decimal minOrderAmount, int? menuItemId, DateTime? startDate, DateTime? endDate)
    {
        var name = InputSanitizer.SanitizeText(promotionName, 150);
        var type = DiscountTypes.Contains(discountType) ? discountType! : "Percent";

        if (string.IsNullOrWhiteSpace(name))
        {
            return new ValidationResult(name, type, null, "Promotion name is required.");
        }

        if (discountValue <= 0)
        {
            return new ValidationResult(name, type, null, "Discount value must be greater than zero.");
        }

        if (type == "Percent" && discountValue > 100)
        {
            return new ValidationResult(name, type, null, "A percentage discount can't be more than 100%.");
        }

        if (startDate.HasValue && endDate.HasValue && endDate.Value.Date < startDate.Value.Date)
        {
            return new ValidationResult(name, type, null, "The end date can't be before the start date.");
        }

        int? targetId = null;
        if (menuItemId is int mid and > 0)
        {
            var exists = await _db.MenuItems.AnyAsync(m => m.MenuItemId == mid && m.RestaurantId == restaurantId);
            if (!exists)
            {
                return new ValidationResult(name, type, null, "The selected menu item doesn't belong to this branch.");
            }
            targetId = mid;
        }

        return new ValidationResult(name, type, targetId, null);
    }

    private static string? NullIfBlank(string? value, int maxLength)
    {
        var cleaned = InputSanitizer.SanitizeText(value, maxLength);
        return string.IsNullOrWhiteSpace(cleaned) ? null : cleaned;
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
}
