using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using RestroSync.Data;
using RestroSync.Models;
using RestroSync.Models.ViewModels;
using RestroSync.Services;

namespace RestroSync.Areas.Staff.Controllers;

/// <summary>
/// The stock room — the day-to-day inventory workspace for the Inventory Staff role.
/// Manager and Owner can open it too, because they outrank that role.
///
/// It follows exactly the process the rest of the system uses:
///   • on-hand is NEVER a stored number — it is the sum of AVAILABLE, non-expired batches;
///   • every quantity change goes through <see cref="InventoryStockService"/>, so the movement
///     ledger stays complete (RECEIVING / WASTAGE / ADJUSTMENT / RETURN) and a batch can never
///     be driven below zero;
///   • goods arrive by CONFIRMING a receiving against an APPROVED purchase order. Approving a
///     purchase never changes stock — the receiving is what creates the batches;
///   • stock that did not come from a purchase (opening stock, misc. stock-in) is a manual batch;
///   • spoilage/damage is a wastage write-down, and a shelf count is an ADJUSTMENT of the
///     difference, so "I counted 7" is recorded as the correction, not as a new delivery.
/// </summary>
[Authorize(Roles = "Inventory Staff,Manager,Owner")]
[Area("InventoryStaff")]
public class InventoryController : Controller
{
    /// <summary>Batches expiring within this many days are flagged "expiring soon".</summary>
    private const int ExpiryWindowDays = 7;

    private static readonly string[] UnitTypes = { "pc", "kg", "g", "L", "mL", "pack", "bottle", "can", "sack" };

    private readonly AppDbContext _db;
    private readonly TenantService _tenant;
    private readonly InventoryStockService _stock;

    public InventoryController(AppDbContext db, TenantService tenant, InventoryStockService stock)
    {
        _db = db;
        _tenant = tenant;
        _stock = stock;
    }

    // ------------------------------------------------------------------ the page

    public async Task<IActionResult> Index()
    {
        var (restaurant, error) = await ResolveBranchAsync(redirectOnFailure: false);
        if (restaurant is null)
        {
            return error!;
        }

        var rid = restaurant.RestaurantId;
        var today = DateTime.UtcNow.Date;
        var soon = today.AddDays(ExpiryWindowDays);

        var items = await _db.InventoryItems
            .AsNoTracking()
            .Where(i => i.RestaurantId == rid)
            .Include(i => i.Batches).ThenInclude(b => b.Purchase)
            .Include(i => i.MenuIngredients)
            .OrderBy(i => i.InventoryName)
            .ToListAsync();

        var rows = items.Select(i =>
        {
            var eligible = i.Batches
                .Where(b => b.QtyRemaining > 0 && (!b.ExpDate.HasValue || b.ExpDate.Value.Date >= today))
                .ToList();

            var stock = eligible.Sum(b => b.QtyRemaining);
            var hasExpired = i.Batches.Any(b => b.ExpDate.HasValue && b.ExpDate.Value.Date < today && b.QtyRemaining > 0);
            var hasExpiringSoon = eligible.Any(b => b.ExpDate.HasValue && b.ExpDate.Value.Date <= soon);

            var level = stock <= 0 ? "Out of stock"
                : stock <= i.ReorderLvl ? "Low stock"
                : hasExpired || hasExpiringSoon ? "Expiring"
                : "In stock";

            return new StaffStockItemRow
            {
                InventoryId = i.InventoryId,
                InventoryName = i.InventoryName,
                UnitType = i.UnitType,
                ReorderLvl = i.ReorderLvl,
                Status = i.Status,
                UpdatedAt = i.UpdatedAt,
                Stock = stock,
                Level = level,
                MenuUsageCount = i.MenuIngredients.Count,
                Batches = i.Batches
                    .OrderBy(b => b.ExpDate ?? DateTime.MaxValue)
                    .ThenBy(b => b.InvBatchId)
                    .Select(b => new StaffStockBatchRow
                    {
                        InvBatchId = b.InvBatchId,
                        BatchNumber = b.BatchNumber,
                        SupplierLotNumber = b.SupplierLotNumber,
                        Status = b.QtyRemaining <= 0 ? "DEPLETED"
                            : b.ExpDate.HasValue && b.ExpDate.Value.Date < today ? "EXPIRED" : b.Status,
                        QtyReceived = b.QtyReceived,
                        QtyRemaining = b.QtyRemaining,
                        UnitCost = b.UnitCost,
                        ExpDate = b.ExpDate,
                        Source = b.Purchase != null ? b.Purchase.PurchaseNumber : "Manual",
                        IsExpired = b.ExpDate.HasValue && b.ExpDate.Value.Date < today,
                        IsExpiringSoon = b.ExpDate.HasValue
                                         && b.ExpDate.Value.Date >= today
                                         && b.ExpDate.Value.Date <= soon
                    })
                    .ToList()
            };
        }).ToList();

        var movements = await _db.InventoryMovements
            .AsNoTracking()
            .Where(m => m.RestaurantId == rid)
            .Include(m => m.Inventory)
            .Include(m => m.Batch)
            .Include(m => m.User)
            .OrderByDescending(m => m.CreatedAt)
            .ThenByDescending(m => m.MovementId)
            .Take(100)
            .ToListAsync();

        var orderIds = movements.Where(m => m.OrderId.HasValue).Select(m => m.OrderId!.Value).Distinct().ToList();
        var orderNumbers = orderIds.Count == 0
            ? new Dictionary<int, string>()
            : await _db.Orders.Where(o => orderIds.Contains(o.OrderId))
                .ToDictionaryAsync(o => o.OrderId, o => o.OrderNumber);

        return View(new StaffInventoryViewModel
        {
            Restaurant = restaurant,
            Items = rows,
            UnitTypes = UnitTypes,
            Movements = movements.Select(m => new StaffStockMovementRow
            {
                MovementId = m.MovementId,
                InventoryName = m.Inventory.InventoryName,
                BatchNumber = m.Batch != null ? m.Batch.BatchNumber : null,
                MovementType = m.MovementType,
                QuantityChange = m.QuantityChange,
                TotalCost = m.TotalCost,
                Reason = m.Reason,
                OrderNumber = m.OrderId.HasValue && orderNumbers.TryGetValue(m.OrderId.Value, out var on) ? on : null,
                UserName = m.User != null ? m.User.FullName : null,
                CreatedAt = m.CreatedAt
            }).ToList()
        });
    }

    // ------------------------------------------------------- item master data

    /// <summary>Creates an inventory item, optionally with its opening stock as one batch.</summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(
        string inventoryName, string unitType, int reorderLvl,
        string? batchNumber, int qtyReceived, DateTime? expDate)
    {
        var (restaurant, error) = await ResolveBranchAsync();
        if (restaurant is null)
        {
            return error!;
        }

        inventoryName = InputSanitizer.SanitizeText(inventoryName, 150);
        unitType = InputSanitizer.SanitizeText(unitType, 20);

        if (string.IsNullOrWhiteSpace(inventoryName))
        {
            TempData["ErrorMessage"] = "Enter the item name.";
            return RedirectToAction(nameof(Index));
        }

        if (string.IsNullOrWhiteSpace(unitType))
        {
            unitType = "pc";
        }

        if (reorderLvl < 0)
        {
            TempData["ErrorMessage"] = "The reorder level can't be negative.";
            return RedirectToAction(nameof(Index));
        }

        if (qtyReceived < 0)
        {
            TempData["ErrorMessage"] = "The opening quantity can't be negative.";
            return RedirectToAction(nameof(Index));
        }

        if (await _db.InventoryItems.AnyAsync(i => i.RestaurantId == restaurant.RestaurantId
                                                   && i.InventoryName.ToLower() == inventoryName.ToLower()))
        {
            TempData["ErrorMessage"] = $"\"{inventoryName}\" already exists on this branch.";
            return RedirectToAction(nameof(Index));
        }

        var item = new Inventory
        {
            RestaurantId = restaurant.RestaurantId,
            InventoryName = inventoryName,
            UnitType = unitType,
            ReorderLvl = reorderLvl,
            Status = "Active",
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };
        _db.InventoryItems.Add(item);
        await _db.SaveChangesAsync();

        if (qtyReceived > 0)
        {
            try
            {
                await _stock.AddManualBatchAsync(
                    restaurant.RestaurantId, item.InventoryId, qtyReceived, 0m,
                    batchNumber, expDate, _tenant.CurrentUserId!.Value, "Opening stock");
            }
            catch (InvalidOperationException ex)
            {
                TempData["ErrorMessage"] = $"\"{item.InventoryName}\" was created, but the opening batch was refused — {ex.Message}";
                return RedirectToAction(nameof(Index));
            }
        }

        TempData["SuccessMessage"] = qtyReceived > 0
            ? $"\"{item.InventoryName}\" was added with {qtyReceived} {item.UnitType} of opening stock."
            : $"\"{item.InventoryName}\" was added to inventory.";
        return RedirectToAction(nameof(Index));
    }

    /// <summary>Renames an item, changes its unit and its reorder level.</summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(int id, string inventoryName, string unitType, int reorderLvl)
    {
        var (restaurant, error) = await ResolveBranchAsync();
        if (restaurant is null)
        {
            return error!;
        }

        var item = await _db.InventoryItems.FirstOrDefaultAsync(i => i.InventoryId == id && i.RestaurantId == restaurant.RestaurantId);
        if (item is null)
        {
            TempData["ErrorMessage"] = "That item is not on this branch.";
            return RedirectToAction(nameof(Index));
        }

        inventoryName = InputSanitizer.SanitizeText(inventoryName, 150);
        unitType = InputSanitizer.SanitizeText(unitType, 20);

        if (string.IsNullOrWhiteSpace(inventoryName))
        {
            TempData["ErrorMessage"] = "Enter the item name.";
            return RedirectToAction(nameof(Index));
        }

        if (reorderLvl < 0)
        {
            TempData["ErrorMessage"] = "The reorder level can't be negative.";
            return RedirectToAction(nameof(Index));
        }

        var duplicate = await _db.InventoryItems.AnyAsync(i => i.RestaurantId == restaurant.RestaurantId
                                                              && i.InventoryId != id
                                                              && i.InventoryName.ToLower() == inventoryName.ToLower());
        if (duplicate)
        {
            TempData["ErrorMessage"] = $"\"{inventoryName}\" already exists on this branch.";
            return RedirectToAction(nameof(Index));
        }

        item.InventoryName = inventoryName;
        item.UnitType = string.IsNullOrWhiteSpace(unitType) ? item.UnitType : unitType;
        item.ReorderLvl = reorderLvl;
        item.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync();

        TempData["SuccessMessage"] = $"\"{item.InventoryName}\" was updated.";
        return RedirectToAction(nameof(Index));
    }

    /// <summary>
    /// Deactivates or restores an item. Nothing is deleted: batches, recipes and purchase
    /// history stay intact so the ledger and reports keep adding up.
    /// </summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ToggleStatus(int id)
    {
        var (restaurant, error) = await ResolveBranchAsync();
        if (restaurant is null)
        {
            return error!;
        }

        var item = await _db.InventoryItems.FirstOrDefaultAsync(i => i.InventoryId == id && i.RestaurantId == restaurant.RestaurantId);
        if (item is null)
        {
            TempData["ErrorMessage"] = "That item is not on this branch.";
            return RedirectToAction(nameof(Index));
        }

        item.Status = item.Status == "Active" ? "Inactive" : "Active";
        item.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync();

        TempData["SuccessMessage"] = $"\"{item.InventoryName}\" was {(item.Status == "Active" ? "reactivated" : "deactivated")}.";
        return RedirectToAction(nameof(Index));
    }

    // ------------------------------------------------------------- stock in/out

    /// <summary>Books in stock that did not arrive on a purchase order (misc. stock-in).</summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> AddBatch(int id, string? batchNumber, int qtyReceived, DateTime? expDate)
    {
        var (restaurant, error) = await ResolveBranchAsync();
        if (restaurant is null)
        {
            return error!;
        }

        var item = await _db.InventoryItems.FirstOrDefaultAsync(i => i.InventoryId == id && i.RestaurantId == restaurant.RestaurantId);
        if (item is null)
        {
            TempData["ErrorMessage"] = "That item is not on this branch.";
            return RedirectToAction(nameof(Index));
        }

        if (qtyReceived <= 0)
        {
            TempData["ErrorMessage"] = "Enter a quantity greater than zero.";
            return RedirectToAction(nameof(Index));
        }

        try
        {
            var batch = await _stock.AddManualBatchAsync(
                restaurant.RestaurantId, item.InventoryId, qtyReceived, 0m,
                batchNumber, expDate, _tenant.CurrentUserId!.Value, "Manual stock-in");

            TempData["SuccessMessage"] = $"{qtyReceived} {item.UnitType} of \"{item.InventoryName}\" was added as {batch.BatchNumber}.";
        }
        catch (InvalidOperationException ex)
        {
            TempData["ErrorMessage"] = ex.Message;
        }

        return RedirectToAction(nameof(Index));
    }

    /// <summary>
    /// Writes stock off a batch — spoilage, expiry, damage or dropped goods. The batch can
    /// never be driven below zero, and the movement is recorded against the person doing it.
    /// </summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Wastage(int id, int invBatchId, int qty, string reason)
    {
        var (restaurant, error) = await ResolveBranchAsync();
        if (restaurant is null)
        {
            return error!;
        }

        if (qty <= 0)
        {
            TempData["ErrorMessage"] = "Enter a quantity greater than zero.";
            return RedirectToAction(nameof(Index));
        }

        var item = await _db.InventoryItems
            .AsNoTracking()
            .FirstOrDefaultAsync(i => i.InventoryId == id && i.RestaurantId == restaurant.RestaurantId);
        if (item is null)
        {
            TempData["ErrorMessage"] = "That item is not on this branch.";
            return RedirectToAction(nameof(Index));
        }

        var reasonCode = string.IsNullOrWhiteSpace(reason) ? "WASTAGE" : reason.Trim().ToUpperInvariant();

        try
        {
            await _stock.AdjustBatchAsync(
                restaurant.RestaurantId, id, invBatchId, -qty, "WASTAGE", reasonCode,
                _tenant.CurrentUserId!.Value);

            TempData["SuccessMessage"] = $"{qty} {item.UnitType} of \"{item.InventoryName}\" was written off ({reasonCode}).";
        }
        catch (InvalidOperationException ex)
        {
            TempData["ErrorMessage"] = ex.Message;
        }

        return RedirectToAction(nameof(Index));
    }

    /// <summary>
    /// Records a shelf count: the counted quantity is compared with what the system holds and
    /// only the DIFFERENCE is posted as an ADJUSTMENT (positive or negative), so the ledger
    /// explains the change instead of showing a delivery that never happened.
    /// </summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> AdjustCount(int id, int invBatchId, int countedQty)
    {
        var (restaurant, error) = await ResolveBranchAsync();
        if (restaurant is null)
        {
            return error!;
        }

        if (countedQty < 0)
        {
            TempData["ErrorMessage"] = "The counted quantity can't be negative.";
            return RedirectToAction(nameof(Index));
        }

        var item = await _db.InventoryItems
            .AsNoTracking()
            .FirstOrDefaultAsync(i => i.InventoryId == id && i.RestaurantId == restaurant.RestaurantId);
        if (item is null)
        {
            TempData["ErrorMessage"] = "That item is not on this branch.";
            return RedirectToAction(nameof(Index));
        }

        var batch = await _db.InventoryBatches
            .AsNoTracking()
            .FirstOrDefaultAsync(b => b.InvBatchId == invBatchId
                                      && b.RestaurantId == restaurant.RestaurantId
                                      && b.InventoryId == id);
        if (batch is null)
        {
            TempData["ErrorMessage"] = "That batch is not on this branch.";
            return RedirectToAction(nameof(Index));
        }

        var delta = countedQty - batch.QtyRemaining;
        if (delta == 0)
        {
            TempData["SuccessMessage"] = $"\"{item.InventoryName}\" already matches the count ({countedQty} {item.UnitType}). Nothing was changed.";
            return RedirectToAction(nameof(Index));
        }

        try
        {
            await _stock.AdjustBatchAsync(
                restaurant.RestaurantId, id, invBatchId, delta, "ADJUSTMENT", "STOCK_COUNT",
                _tenant.CurrentUserId!.Value);

            TempData["SuccessMessage"] = delta > 0
                ? $"\"{item.InventoryName}\" was corrected up by {delta} {item.UnitType} to {countedQty} ({batch.BatchNumber})."
                : $"\"{item.InventoryName}\" was corrected down by {-delta} {item.UnitType} to {countedQty} ({batch.BatchNumber}).";
        }
        catch (InvalidOperationException ex)
        {
            TempData["ErrorMessage"] = ex.Message;
        }

        return RedirectToAction(nameof(Index));
    }

    /// <summary>Re-classifies stored batch statuses (AVAILABLE → EXPIRED / DEPLETED).</summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> RefreshExpiry()
    {
        var (restaurant, error) = await ResolveBranchAsync();
        if (restaurant is null)
        {
            return error!;
        }

        var changed = await _stock.RefreshBatchStatusesAsync(restaurant.RestaurantId);
        TempData["SuccessMessage"] = changed == 0
            ? "All batch statuses are already up to date."
            : $"{changed} batch(es) reclassified (expired/depleted).";
        return RedirectToAction(nameof(Index));
    }

    // ------------------------------------------------------------------ helpers

    /// <summary>
    /// Resolves the branch the signed-in user works in. <paramref name="redirectOnFailure"/>
    /// false returns the "NoBranch" view (used by the GET), true returns a redirect (POSTs).
    /// </summary>
    private async Task<(Restaurant? Restaurant, IActionResult? Error)> ResolveBranchAsync(bool redirectOnFailure = true)
    {
        var userId = _tenant.CurrentUserId;
        if (userId is null)
        {
            return (null, Challenge());
        }

        var restaurant = await _tenant.ResolveRestaurantAsync(userId.Value);
        if (restaurant is null)
        {
            var message = await _tenant.GetNoOperableBranchMessageAsync(userId.Value)
                          ?? "No branch assigned to your account.";

            if (!redirectOnFailure)
            {
                ViewData["NoBranchMessage"] = message;
                return (null, View("NoBranch"));
            }

            TempData["ErrorMessage"] = message;
            return (null, RedirectToAction(nameof(Index)));
        }

        return (restaurant, null);
    }
}
