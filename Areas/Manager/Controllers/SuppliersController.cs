using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using RestroSync.Data;
using RestroSync.Models;
using RestroSync.Models.ViewModels;
using RestroSync.Services;

namespace RestroSync.Areas.Manager.Controllers;

/// <summary>
/// Supplier management for the manager's branch. Suppliers are connected to the
/// inventory audit trail through purchase orders (purchases → purchase_items →
/// inventory), so each row shows how many POs and how much has been bought from
/// that vendor. Suppliers are deactivated, never deleted.
/// </summary>
[Authorize(Roles = "Manager,Owner")]
[Area("Manager")]
public class SuppliersController : Controller
{
    private static readonly string[] Statuses = { "Active", "On hold", "Inactive" };

    private readonly AppDbContext _db;
    private readonly TenantService _tenant;

    public SuppliersController(AppDbContext db, TenantService tenant)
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

        var suppliers = await _db.Suppliers
            .AsNoTracking()
            .Where(s => s.RestaurantId == rid)
            .Include(s => s.Purchases)
            .OrderBy(s => s.SupplierName)
            .ToListAsync();

        var rows = suppliers.Select(s => new ManagerSupplierRow
        {
            SupplierId = s.SupplierId,
            SupplierName = s.SupplierName,
            ContactPerson = s.ContactPerson,
            PhoneNumber = s.PhoneNumber,
            Status = s.Status,
            CreatedAt = s.CreatedAt,
            UpdatedAt = s.UpdatedAt,
            PurchaseCount = s.Purchases.Count,
            TotalPurchased = s.Purchases.Where(p => p.Status != "Cancelled").Sum(p => p.TotalAmount),
            LastPurchaseAt = s.Purchases.Count == 0 ? null : s.Purchases.Max(p => p.PurchaseDate)
        }).ToList();

        return View(new ManagerSuppliersViewModel
        {
            Restaurant = restaurant,
            Suppliers = rows,
            Statuses = Statuses
        });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(string supplierName, string? contactPerson, string? phoneNumber)
    {
        var (restaurant, error) = await ResolveBranchAsync();
        if (restaurant is null)
        {
            return error!;
        }

        supplierName = InputSanitizer.SanitizeText(supplierName, 150);
        if (string.IsNullOrWhiteSpace(supplierName))
        {
            TempData["ErrorMessage"] = "Supplier name is required.";
            return RedirectToAction(nameof(Index));
        }

        if (await _db.Suppliers.AnyAsync(s => s.RestaurantId == restaurant.RestaurantId
                                              && s.SupplierName.ToLower() == supplierName.ToLower()))
        {
            TempData["ErrorMessage"] = $"\"{supplierName}\" already exists in this branch.";
            return RedirectToAction(nameof(Index));
        }

        _db.Suppliers.Add(new Supplier
        {
            RestaurantId = restaurant.RestaurantId,
            SupplierName = supplierName,
            ContactPerson = NullIfBlank(contactPerson, 150),
            PhoneNumber = NullIfBlank(phoneNumber, 50),
            Status = "Active",
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        });
        await _db.SaveChangesAsync();

        TempData["SuccessMessage"] = $"Supplier \"{supplierName}\" was added.";
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(int id, string supplierName, string? contactPerson, string? phoneNumber, string status)
    {
        var (restaurant, error) = await ResolveBranchAsync();
        if (restaurant is null)
        {
            return error!;
        }

        var supplier = await _db.Suppliers.FirstOrDefaultAsync(s => s.SupplierId == id && s.RestaurantId == restaurant.RestaurantId);
        if (supplier is null)
        {
            TempData["ErrorMessage"] = "Supplier not found on this branch.";
            return RedirectToAction(nameof(Index));
        }

        supplierName = InputSanitizer.SanitizeText(supplierName, 150);
        if (string.IsNullOrWhiteSpace(supplierName))
        {
            TempData["ErrorMessage"] = "Supplier name is required.";
            return RedirectToAction(nameof(Index));
        }

        if (!Statuses.Contains(status))
        {
            status = supplier.Status;
        }

        var duplicate = await _db.Suppliers.AnyAsync(s => s.RestaurantId == restaurant.RestaurantId
                                                          && s.SupplierId != id
                                                          && s.SupplierName.ToLower() == supplierName.ToLower());
        if (duplicate)
        {
            TempData["ErrorMessage"] = $"\"{supplierName}\" already exists in this branch.";
            return RedirectToAction(nameof(Index));
        }

        supplier.SupplierName = supplierName;
        supplier.ContactPerson = NullIfBlank(contactPerson, 150);
        supplier.PhoneNumber = NullIfBlank(phoneNumber, 50);
        supplier.Status = status;
        supplier.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync();

        TempData["SuccessMessage"] = $"Supplier \"{supplier.SupplierName}\" was updated.";
        return RedirectToAction(nameof(Index));
    }

    /// <summary>Deactivates/reactivates a supplier (purchase history is preserved).</summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ToggleStatus(int id)
    {
        var (restaurant, error) = await ResolveBranchAsync();
        if (restaurant is null)
        {
            return error!;
        }

        var supplier = await _db.Suppliers.FirstOrDefaultAsync(s => s.SupplierId == id && s.RestaurantId == restaurant.RestaurantId);
        if (supplier is null)
        {
            TempData["ErrorMessage"] = "Supplier not found on this branch.";
            return RedirectToAction(nameof(Index));
        }

        supplier.Status = supplier.Status == "Inactive" ? "Active" : "Inactive";
        supplier.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync();

        TempData["SuccessMessage"] = $"Supplier \"{supplier.SupplierName}\" was {(supplier.Status == "Active" ? "reactivated" : "deactivated")}.";
        return RedirectToAction(nameof(Index));
    }

    // ---------------------------------------------------------------- helpers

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
