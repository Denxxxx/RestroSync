using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using RestroSync.Data;
using RestroSync.Models;
using RestroSync.Models.ViewModels;
using RestroSync.Services;

namespace RestroSync.Areas.Manager.Controllers;

/// <summary>
/// Inventory management for the manager's branch. Each inventory item is a stock
/// master whose on-hand quantity is the sum of its AVAILABLE, non-expired batches'
/// remaining quantities (never a stored number), so stock always matches the batches.
/// Batches are created by confirming a receiving (see Purchasing), and can be written
/// down here through batch-level wastage/adjustments.
/// </summary>
[Authorize(Roles = "Manager,Owner")]
[Area("Manager")]
public class InventoryController : Controller
{
    /// <summary>Batches expiring within this many days are flagged "expiring soon".</summary>
    private const int ExpiryWindowDays = 7;

    private static readonly string[] UnitTypes =
    {
        "pc", "kg", "g", "L", "mL", "pack", "bottle", "can", "sack"
    };

    private readonly AppDbContext _db;
    private readonly TenantService _tenant;
    private readonly InventoryStockService _stock;

    public InventoryController(AppDbContext db, TenantService tenant, InventoryStockService stock)
    {
        _db = db;
        _tenant = tenant;
        _stock = stock;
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

        var items = await _db.InventoryItems
            .AsNoTracking()
            .Where(i => i.RestaurantId == rid)
            .Include(i => i.Batches).ThenInclude(b => b.Purchase)
            .Include(i => i.MenuIngredients)
            .OrderBy(i => i.InventoryName)
            .ToListAsync();

        var today = DateTime.UtcNow.Date;
        var soon = today.AddDays(ExpiryWindowDays);

        var rows = items.Select(i =>
        {
            // On-hand = AVAILABLE, non-expired batches only (the invariant).
            var eligible = i.Batches.Where(b => b.QtyRemaining > 0 && (!b.ExpDate.HasValue || b.ExpDate.Value.Date >= today)).ToList();
            var stock = eligible.Sum(b => b.QtyRemaining);
            var hasExpired = i.Batches.Any(b => b.ExpDate.HasValue && b.ExpDate.Value.Date < today && b.QtyRemaining > 0);
            var hasExpiringSoon = eligible.Any(b => b.ExpDate.HasValue && b.ExpDate.Value.Date <= soon);

            var level = stock <= 0 ? "Out of stock"
                : stock <= i.ReorderLvl ? "Low stock"
                : hasExpired || hasExpiringSoon ? "Expiring"
                : "In stock";

            return new ManagerInventoryItemRow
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
                    .Select(b => new ManagerInventoryBatchRow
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
                        ReceivedAt = b.ReceivedAt,
                        PurchaseNumber = b.Purchase != null ? b.Purchase.PurchaseNumber : null,
                        CreatedAt = b.CreatedAt,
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

        var movementRows = movements.Select(m => new ManagerInventoryMovementRow
        {
            MovementId = m.MovementId,
            InventoryName = m.Inventory.InventoryName,
            BatchNumber = m.Batch != null ? m.Batch.BatchNumber : null,
            MovementType = m.MovementType,
            QuantityChange = m.QuantityChange,
            UnitCost = m.UnitCost,
            TotalCost = m.TotalCost,
            Reason = m.Reason,
            OrderNumber = m.OrderId.HasValue && orderNumbers.TryGetValue(m.OrderId.Value, out var on) ? on : null,
            UserName = m.User != null ? m.User.FullName : null,
            CreatedAt = m.CreatedAt
        }).ToList();

        return View(new ManagerInventoryViewModel
        {
            Restaurant = restaurant,
            Items = rows,
            Movements = movementRows,
            UnitTypes = UnitTypes
        });
    }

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
            TempData["ErrorMessage"] = "Inventory name is required.";
            return RedirectToAction(nameof(Index));
        }

        if (string.IsNullOrWhiteSpace(unitType))
        {
            unitType = "pc";
        }

        if (reorderLvl < 0 || qtyReceived < 0)
        {
            TempData["ErrorMessage"] = "Reorder level and quantity can't be negative.";
            return RedirectToAction(nameof(Index));
        }

        if (await _db.InventoryItems.AnyAsync(i => i.RestaurantId == restaurant.RestaurantId
                                                   && i.InventoryName.ToLower() == inventoryName.ToLower()))
        {
            TempData["ErrorMessage"] = $"\"{inventoryName}\" already exists in this branch.";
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
            await _stock.AddManualBatchAsync(
                restaurant.RestaurantId, item.InventoryId, qtyReceived, 0m,
                batchNumber, expDate, _tenant.CurrentUserId!.Value, "Opening stock");
        }

        TempData["SuccessMessage"] = $"\"{item.InventoryName}\" was added to inventory.";
        return RedirectToAction(nameof(Index));
    }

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
            TempData["ErrorMessage"] = "Inventory item not found on this branch.";
            return RedirectToAction(nameof(Index));
        }

        inventoryName = InputSanitizer.SanitizeText(inventoryName, 150);
        unitType = InputSanitizer.SanitizeText(unitType, 20);
        if (string.IsNullOrWhiteSpace(inventoryName))
        {
            TempData["ErrorMessage"] = "Inventory name is required.";
            return RedirectToAction(nameof(Index));
        }

        if (reorderLvl < 0)
        {
            TempData["ErrorMessage"] = "Reorder level can't be negative.";
            return RedirectToAction(nameof(Index));
        }

        var duplicate = await _db.InventoryItems.AnyAsync(i => i.RestaurantId == restaurant.RestaurantId
                                                              && i.InventoryId != id
                                                              && i.InventoryName.ToLower() == inventoryName.ToLower());
        if (duplicate)
        {
            TempData["ErrorMessage"] = $"\"{inventoryName}\" already exists in this branch.";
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
    /// Soft delete / restore. Deactivated items keep their batches, recipes and
    /// purchase history so audit trails are never broken.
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
            TempData["ErrorMessage"] = "Inventory item not found on this branch.";
            return RedirectToAction(nameof(Index));
        }

        item.Status = item.Status == "Active" ? "Inactive" : "Active";
        item.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync();

        TempData["SuccessMessage"] = $"\"{item.InventoryName}\" was {(item.Status == "Active" ? "reactivated" : "deactivated")}.";
        return RedirectToAction(nameof(Index));
    }

    /// <summary>Adds a manual/opening batch (stock that did not arrive through a purchase).</summary>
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
            TempData["ErrorMessage"] = "Inventory item not found on this branch.";
            return RedirectToAction(nameof(Index));
        }

        try
        {
            await _stock.AddManualBatchAsync(
                restaurant.RestaurantId, item.InventoryId, qtyReceived, 0m,
                batchNumber, expDate, _tenant.CurrentUserId!.Value, "Manual batch");
            TempData["SuccessMessage"] = $"A batch of {qtyReceived} {item.UnitType} was added to \"{item.InventoryName}\".";
        }
        catch (InvalidOperationException ex)
        {
            TempData["ErrorMessage"] = ex.Message;
        }

        return RedirectToAction(nameof(Index));
    }

    /// <summary>Edits a batch's reference, remaining quantity and expiry date.</summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> EditBatch(int id, string? batchNumber, int qtyReceived, int qtyRemaining, DateTime? expDate)
    {
        var (restaurant, error) = await ResolveBranchAsync();
        if (restaurant is null)
        {
            return error!;
        }

        var batch = await _db.InventoryBatches
            .Include(b => b.Inventory)
            .FirstOrDefaultAsync(b => b.InvBatchId == id && b.RestaurantId == restaurant.RestaurantId);

        if (batch is null)
        {
            TempData["ErrorMessage"] = "Batch not found on this branch.";
            return RedirectToAction(nameof(Index));
        }

        if (qtyReceived < 0 || qtyRemaining < 0)
        {
            TempData["ErrorMessage"] = "Batch quantities can't be negative.";
            return RedirectToAction(nameof(Index));
        }

        if (qtyRemaining > qtyReceived)
        {
            TempData["ErrorMessage"] = "Remaining quantity can't exceed the quantity received.";
            return RedirectToAction(nameof(Index));
        }

        var delta = qtyRemaining - batch.QtyRemaining;
        batch.BatchNumber = string.IsNullOrWhiteSpace(batchNumber) ? null : InputSanitizer.SanitizeText(batchNumber, 50);
        batch.QtyReceived = qtyReceived;
        batch.QtyRemaining = qtyRemaining;
        batch.ExpDate = expDate?.Date;
        batch.Status = qtyRemaining <= 0 ? "DEPLETED"
            : expDate.HasValue && expDate.Value.Date < DateTime.UtcNow.Date ? "EXPIRED" : "AVAILABLE";
        batch.Inventory.UpdatedAt = DateTime.UtcNow;

        // A change to the remaining quantity is a stock-count correction — keep the ledger honest.
        if (delta != 0)
        {
            _db.InventoryMovements.Add(new InventoryMovement
            {
                RestaurantId = batch.RestaurantId,
                InventoryId = batch.InventoryId,
                InvBatchId = batch.InvBatchId,
                MovementType = "ADJUSTMENT",
                QuantityChange = delta,
                UnitCost = batch.UnitCost,
                TotalCost = delta * batch.UnitCost,
                Reason = "STOCK_COUNT",
                UserId = _tenant.CurrentUserId,
                CreatedAt = DateTime.UtcNow
            });
        }

        await _db.SaveChangesAsync();

        TempData["SuccessMessage"] = $"The batch for \"{batch.Inventory.InventoryName}\" was updated.";
        return RedirectToAction(nameof(Index));
    }

    /// <summary>
    /// Records batch-level wastage (EXPIRED / SPOILED / DAMAGED / DROPPED / PREP_WASTE /
    /// STOCK_COUNT). Reduces the batch's remaining quantity — never below zero.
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

        try
        {
            var type = reason is "STOCK_COUNT" ? "ADJUSTMENT" : "WASTAGE";
            await _stock.AdjustBatchAsync(
                restaurant.RestaurantId, id, invBatchId, -qty, type,
                string.IsNullOrWhiteSpace(reason) ? "WASTAGE" : reason.Trim().ToUpperInvariant(),
                _tenant.CurrentUserId!.Value);

            TempData["SuccessMessage"] = $"Wastage of {qty} recorded ({reason}).";
        }
        catch (InvalidOperationException ex)
        {
            TempData["ErrorMessage"] = ex.Message;
        }

        return RedirectToAction(nameof(Index));
    }

    /// <summary>Re-evaluates stored batch statuses (AVAILABLE → EXPIRED / DEPLETED).</summary>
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
}
