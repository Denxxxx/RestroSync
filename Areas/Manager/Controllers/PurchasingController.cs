using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using RestroSync.Data;
using RestroSync.Models;
using RestroSync.Models.ViewModels;
using RestroSync.Services;

namespace RestroSync.Areas.Manager.Controllers;

/// <summary>
/// Purchasing workflow for the manager's branch:
///   DRAFT → PENDING_APPROVAL → APPROVED → PARTIALLY_RECEIVED → FULLY_RECEIVED
///   (or CANCELLED before anything is received).
/// Approving only authorises the order — it never creates stock. Stock is created
/// exclusively by CONFIRMING a receiving, which runs through InventoryStockService.
/// </summary>
[Authorize(Roles = "Manager,Owner")]
[Area("Manager")]
public class PurchasingController : Controller
{
    private const string Draft = "DRAFT";
    private const string Pending = "PENDING_APPROVAL";
    private const string Approved = "APPROVED";
    private const string Partially = "PARTIALLY_RECEIVED";
    private const string Fully = "FULLY_RECEIVED";
    private const string Cancelled = "CANCELLED";

    private static readonly string[] Statuses = { Draft, Pending, Approved, Partially, Fully, Cancelled };

    private readonly AppDbContext _db;
    private readonly TenantService _tenant;
    private readonly InventoryStockService _stock;

    public PurchasingController(AppDbContext db, TenantService tenant, InventoryStockService stock)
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

        var purchases = await _db.Purchases
            .AsNoTracking()
            .Where(p => p.RestaurantId == rid)
            .Include(p => p.Supplier)
            .Include(p => p.User)
            .Include(p => p.ApprovedBy)
            .Include(p => p.Items).ThenInclude(i => i.Inventory)
            .OrderByDescending(p => p.PurchaseDate)
            .ThenByDescending(p => p.PurchaseId)
            .ToListAsync();

        var receivings = await _db.Receivings
            .AsNoTracking()
            .Where(r => r.RestaurantId == rid)
            .Include(r => r.Purchase)
            .Include(r => r.ReceivedBy)
            .Include(r => r.Items)
            .OrderByDescending(r => r.CreatedAt)
            .ThenByDescending(r => r.ReceivingId)
            .Take(50)
            .ToListAsync();

        var returns = await _db.PurchaseReturns
            .AsNoTracking()
            .Where(r => r.RestaurantId == rid)
            .Include(r => r.Purchase)
            .Include(r => r.Supplier)
            .Include(r => r.Items)
            .OrderByDescending(r => r.CreatedAt)
            .ThenByDescending(r => r.ReturnId)
            .Take(50)
            .ToListAsync();

        var receivingCounts = receivings.GroupBy(r => r.PurchaseId).ToDictionary(g => g.Key, g => g.Count());
        var returnCounts = returns.GroupBy(r => r.PurchaseId).ToDictionary(g => g.Key, g => g.Count());

        var rows = purchases.Select(p => new ManagerPurchaseRow
        {
            PurchaseId = p.PurchaseId,
            PurchaseNumber = p.PurchaseNumber,
            SupplierId = p.SupplierId,
            SupplierName = p.Supplier.SupplierName,
            RequestedBy = p.User.FullName,
            ApprovedBy = p.ApprovedBy != null ? p.ApprovedBy.FullName : null,
            ApprovedAt = p.ApprovedAt,
            ReceivedAt = p.ReceivedAt,
            TotalAmount = p.TotalAmount,
            Status = p.Status,
            PurchaseDate = p.PurchaseDate,
            ItemCount = p.Items.Count,
            ReceivedCount = p.Items.Count(i => i.QtyReceived >= i.Qty),
            OutstandingCount = p.Items.Count(i => i.QtyReceived < i.Qty),
            ReceivingCount = receivingCounts.TryGetValue(p.PurchaseId, out var rc) ? rc : 0,
            ReturnCount = returnCounts.TryGetValue(p.PurchaseId, out var retc) ? retc : 0,
            Items = p.Items.Select(i => new ManagerPurchaseItemRow
            {
                PurchaseItemId = i.PurchaseItemId,
                InventoryName = i.Inventory.InventoryName,
                UnitType = i.Inventory.UnitType,
                Qty = i.Qty,
                QtyReceived = i.QtyReceived,
                QtyReturned = i.QtyReturned,
                QtyOutstanding = i.QtyOutstanding,
                UnitCost = i.UnitCost,
                Subtotal = i.Subtotal
            }).ToList()
        }).ToList();

        var receivingRows = receivings.Select(r => new ManagerReceivingRow
        {
            ReceivingId = r.ReceivingId,
            ReceivingNumber = r.ReceivingNumber,
            PurchaseId = r.PurchaseId,
            PurchaseNumber = r.Purchase.PurchaseNumber,
            Status = r.Status,
            ReceivedBy = r.ReceivedBy.FullName,
            LineCount = r.Items.Count,
            TotalQty = r.Items.Sum(i => i.QtyReceived),
            CreatedAt = r.CreatedAt,
            ConfirmedAt = r.ConfirmedAt,
            Notes = r.Notes
        }).ToList();

        var returnRows = returns.Select(r => new ManagerPurchaseReturnRow
        {
            ReturnId = r.ReturnId,
            ReturnNumber = r.ReturnNumber,
            PurchaseId = r.PurchaseId,
            PurchaseNumber = r.Purchase.PurchaseNumber,
            SupplierName = r.Supplier.SupplierName,
            LineCount = r.Items.Count,
            TotalQty = r.Items.Sum(i => i.Qty),
            TotalAmount = r.TotalAmount,
            CreatedAt = r.CreatedAt,
            Reason = r.Reason
        }).ToList();

        var suppliers = await _db.Suppliers.AsNoTracking()
            .Where(s => s.RestaurantId == rid && s.Status == "Active")
            .OrderBy(s => s.SupplierName)
            .Select(s => new ManagerOption { Id = s.SupplierId, Name = s.SupplierName })
            .ToListAsync();

        var inventoryOptions = await _db.InventoryItems.AsNoTracking()
            .Where(i => i.RestaurantId == rid && i.Status == "Active")
            .OrderBy(i => i.InventoryName)
            .Select(i => new ManagerOption { Id = i.InventoryId, Name = i.InventoryName, Extra = i.UnitType })
            .ToListAsync();

        return View(new ManagerPurchasingViewModel
        {
            Restaurant = restaurant,
            Purchases = rows,
            Receivings = receivingRows,
            Returns = returnRows,
            Suppliers = suppliers,
            InventoryOptions = inventoryOptions,
            Statuses = Statuses
        });
    }

    /// <summary>Raises a purchase order (DRAFT or PENDING_APPROVAL). No inventory effect.</summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(
        int supplierId, string? status, int[]? inventoryId, string[]? qty, string[]? unitCost)
    {
        var (restaurant, error) = await ResolveBranchAsync();
        if (restaurant is null)
        {
            return error!;
        }

        var userId = _tenant.CurrentUserId!.Value;

        var supplier = await _db.Suppliers.FirstOrDefaultAsync(s => s.SupplierId == supplierId && s.RestaurantId == restaurant.RestaurantId);
        if (supplier is null)
        {
            TempData["ErrorMessage"] = "Please choose a valid supplier.";
            return RedirectToAction(nameof(Index));
        }

        var lines = BuildLines(inventoryId, qty, unitCost);
        if (lines.Count == 0)
        {
            TempData["ErrorMessage"] = "Add at least one purchase line with a quantity and unit cost.";
            return RedirectToAction(nameof(Index));
        }

        if (lines.Any(l => l.Qty <= 0 || l.UnitCost < 0))
        {
            TempData["ErrorMessage"] = "Line quantities must be positive and unit costs can't be negative.";
            return RedirectToAction(nameof(Index));
        }

        var validIds = await _db.InventoryItems
            .Where(i => i.RestaurantId == restaurant.RestaurantId)
            .Select(i => i.InventoryId)
            .ToListAsync();

        lines = lines.Where(l => validIds.Contains(l.InventoryId)).ToList();
        if (lines.Count == 0)
        {
            TempData["ErrorMessage"] = "None of the selected inventory items belong to this branch.";
            return RedirectToAction(nameof(Index));
        }

        var purchase = new Purchase
        {
            RestaurantId = restaurant.RestaurantId,
            SupplierId = supplier.SupplierId,
            UserId = userId,
            PurchaseNumber = await NextPurchaseNumberAsync(restaurant.RestaurantId),
            Status = status == Draft ? Draft : Pending,
            PurchaseDate = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };
        _db.Purchases.Add(purchase);
        await _db.SaveChangesAsync();

        foreach (var line in lines)
        {
            _db.PurchaseItems.Add(new PurchaseItem
            {
                PurchaseId = purchase.PurchaseId,
                RestaurantId = restaurant.RestaurantId,
                InventoryId = line.InventoryId,
                Qty = line.Qty,
                UnitCost = line.UnitCost,
                Subtotal = line.Qty * line.UnitCost
            });
        }

        purchase.TotalAmount = lines.Sum(l => l.Qty * l.UnitCost);
        await _db.SaveChangesAsync();

        TempData["SuccessMessage"] =
            $"{purchase.PurchaseNumber} was raised for \"{supplier.SupplierName}\" ({lines.Count} line(s), ₱{purchase.TotalAmount:N2}).";
        return RedirectToAction(nameof(Index));
    }

    /// <summary>Submits a draft for approval.</summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Submit(int id)
    {
        var (restaurant, purchase, error) = await ResolvePurchaseAsync(id);
        if (purchase is null)
        {
            return error!;
        }

        if (purchase.Status != Draft)
        {
            TempData["ErrorMessage"] = $"{purchase.PurchaseNumber} is {purchase.Status} — only a draft can be submitted.";
            return RedirectToAction(nameof(Index));
        }

        purchase.Status = Pending;
        purchase.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync();

        TempData["SuccessMessage"] = $"{purchase.PurchaseNumber} was submitted for approval.";
        return RedirectToAction(nameof(Index));
    }

    /// <summary>
    /// Approves a purchase. This authorises the order only: no inventory batch is
    /// created, no qty_remaining changes and no stock is increased.
    /// </summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Approve(int id)
    {
        var (restaurant, purchase, error) = await ResolvePurchaseAsync(id);
        if (purchase is null)
        {
            return error!;
        }

        if (purchase.Status is not (Draft or Pending))
        {
            TempData["ErrorMessage"] = $"{purchase.PurchaseNumber} is already {purchase.Status}.";
            return RedirectToAction(nameof(Index));
        }

        purchase.Status = Approved;
        purchase.ApprovedByUserId = _tenant.CurrentUserId;
        purchase.ApprovedAt = DateTime.UtcNow;
        purchase.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync();

        TempData["SuccessMessage"] = $"{purchase.PurchaseNumber} was approved. Stock is unchanged — inventory only changes when a receiving is confirmed.";
        return RedirectToAction(nameof(Index));
    }

    /// <summary>Cancels a purchase that has not been received.</summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Cancel(int id)
    {
        var (restaurant, purchase, error) = await ResolvePurchaseAsync(id);
        if (purchase is null)
        {
            return error!;
        }

        if (purchase.Status is Partially or Fully)
        {
            TempData["ErrorMessage"] = $"{purchase.PurchaseNumber} already has received stock — record a supplier return instead.";
            return RedirectToAction(nameof(Index));
        }

        purchase.Status = Cancelled;
        purchase.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync();

        TempData["SuccessMessage"] = $"{purchase.PurchaseNumber} was cancelled.";
        return RedirectToAction(nameof(Index));
    }

    /// <summary>
    /// Receives goods against an approved purchase and confirms immediately. Each line
    /// takes the ACTUAL delivered quantity (partial receiving supported); confirming
    /// creates the inventory batches and increases stock in one transaction.
    /// </summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Receive(
        int id, string[]? purchaseItemId, string[]? qtyReceived,
        string[]? unitCost, string[]? supplierLot, string[]? expDate, string? notes)
    {
        var (restaurant, purchase, error) = await ResolvePurchaseAsync(id);
        if (purchase is null)
        {
            return error!;
        }

        var lines = new List<InventoryStockService.ReceivingLineInput>();
        if (purchaseItemId is not null)
        {
            for (var i = 0; i < purchaseItemId.Length; i++)
            {
                if (!int.TryParse(purchaseItemId[i], out var itemId) || itemId <= 0)
                {
                    continue;
                }

                var qtyRaw = qtyReceived is not null && i < qtyReceived.Length ? qtyReceived[i] : null;
                if (!int.TryParse(qtyRaw, out var qty) || qty <= 0)
                {
                    continue;
                }

                decimal? cost = null;
                var costRaw = unitCost is not null && i < unitCost.Length ? unitCost[i] : null;
                if (decimal.TryParse(costRaw, out var parsedCost))
                {
                    cost = parsedCost;
                }

                DateTime? expiry = null;
                var expRaw = expDate is not null && i < expDate.Length ? expDate[i] : null;
                if (DateTime.TryParse(expRaw, out var parsedExp))
                {
                    expiry = parsedExp;
                }

                lines.Add(new InventoryStockService.ReceivingLineInput(
                    itemId, qty, cost,
                    supplierLot is not null && i < supplierLot.Length ? supplierLot[i] : null,
                    expiry));
            }
        }

        if (lines.Count == 0)
        {
            TempData["ErrorMessage"] = "Enter a received quantity for at least one line.";
            return RedirectToAction(nameof(Index));
        }

        try
        {
            var created = await _stock.CreateReceivingAsync(
                restaurant!.RestaurantId, purchase.PurchaseId, _tenant.CurrentUserId!.Value, lines, notes);

            var result = await _stock.ConfirmReceivingAsync(
                restaurant.RestaurantId, created.ReceivingId, _tenant.CurrentUserId!.Value);

            TempData["SuccessMessage"] = result.PurchaseStatus == Fully
                ? $"{purchase.PurchaseNumber} fully received — {result.ReceivingNumber} created {result.BatchCount} batch(es), {result.TotalQty} unit(s) added to inventory."
                : $"{purchase.PurchaseNumber} partially received — {result.ReceivingNumber} created {result.BatchCount} batch(es), {result.TotalQty} unit(s). The rest stays outstanding.";
        }
        catch (InvalidOperationException ex)
        {
            TempData["ErrorMessage"] = ex.Message;
        }

        return RedirectToAction(nameof(Index));
    }

    /// <summary>Confirms a draft receiving (creates batches + increases inventory).</summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ConfirmReceiving(int id)
    {
        var (restaurant, error) = await ResolveBranchAsync();
        if (restaurant is null)
        {
            return error!;
        }

        try
        {
            var result = await _stock.ConfirmReceivingAsync(restaurant.RestaurantId, id, _tenant.CurrentUserId!.Value);
            TempData["SuccessMessage"] = $"{result.ReceivingNumber} confirmed — {result.BatchCount} batch(es), {result.TotalQty} unit(s) added to inventory.";
        }
        catch (InvalidOperationException ex)
        {
            TempData["ErrorMessage"] = ex.Message;
        }

        return RedirectToAction(nameof(Index));
    }

    /// <summary>Cancels a draft receiving (it never affected stock).</summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CancelReceiving(int id)
    {
        var (restaurant, error) = await ResolveBranchAsync();
        if (restaurant is null)
        {
            return error!;
        }

        try
        {
            await _stock.CancelReceivingAsync(restaurant.RestaurantId, id);
            TempData["SuccessMessage"] = "The draft receiving was cancelled.";
        }
        catch (InvalidOperationException ex)
        {
            TempData["ErrorMessage"] = ex.Message;
        }

        return RedirectToAction(nameof(Index));
    }

    /// <summary>
    /// Returns received goods to the supplier: decreases the batch/stock and records
    /// the return against the original batch for traceability.
    /// </summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Return(int id, string[]? purchaseItemId, string[]? qty, string? reason)
    {
        var (restaurant, purchase, error) = await ResolvePurchaseAsync(id);
        if (purchase is null)
        {
            return error!;
        }

        var lines = new List<InventoryStockService.ReturnLineInput>();
        if (purchaseItemId is not null)
        {
            for (var i = 0; i < purchaseItemId.Length; i++)
            {
                if (!int.TryParse(purchaseItemId[i], out var itemId) || itemId <= 0)
                {
                    continue;
                }

                var qtyRaw = qty is not null && i < qty.Length ? qty[i] : null;
                if (!int.TryParse(qtyRaw, out var q) || q <= 0)
                {
                    continue;
                }

                lines.Add(new InventoryStockService.ReturnLineInput(itemId, q, null));
            }
        }

        if (lines.Count == 0)
        {
            TempData["ErrorMessage"] = "Enter a return quantity for at least one line.";
            return RedirectToAction(nameof(Index));
        }

        try
        {
            var result = await _stock.CreatePurchaseReturnAsync(
                restaurant!.RestaurantId, purchase.PurchaseId, _tenant.CurrentUserId!.Value, lines, reason);

            TempData["SuccessMessage"] = $"{result.ReturnNumber} recorded — {result.TotalQty} unit(s) returned (₱{result.TotalAmount:N2}) and removed from inventory.";
        }
        catch (InvalidOperationException ex)
        {
            TempData["ErrorMessage"] = ex.Message;
        }

        return RedirectToAction(nameof(Index));
    }

    // ---------------------------------------------------------------- helpers

    private sealed record PurchaseLine(int InventoryId, int Qty, decimal UnitCost);

    private static List<PurchaseLine> BuildLines(int[]? inventoryId, string[]? qty, string[]? unitCost)
    {
        var lines = new List<PurchaseLine>();
        if (inventoryId is null)
        {
            return lines;
        }

        for (var i = 0; i < inventoryId.Length; i++)
        {
            if (inventoryId[i] <= 0)
            {
                continue;
            }

            var qtyRaw = qty is not null && i < qty.Length ? qty[i] : null;
            var costRaw = unitCost is not null && i < unitCost.Length ? unitCost[i] : null;

            if (!int.TryParse(qtyRaw, out var q) || q <= 0)
            {
                continue;
            }

            decimal.TryParse(costRaw, out var c);
            lines.Add(new PurchaseLine(inventoryId[i], q, c));
        }

        return lines;
    }

    private async Task<string> NextPurchaseNumberAsync(int restaurantId)
    {
        var existing = await _db.Purchases
            .Where(p => p.RestaurantId == restaurantId)
            .Select(p => p.PurchaseNumber)
            .ToListAsync();

        var max = 0;
        foreach (var number in existing)
        {
            var digits = new string(number.Where(char.IsDigit).ToArray());
            if (int.TryParse(digits, out var value) && value > max)
            {
                max = value;
            }
        }

        return $"PO-{max + 1:D4}";
    }

    private async Task<(Restaurant? Restaurant, Purchase? Purchase, IActionResult? Error)> ResolvePurchaseAsync(int id)
    {
        var userId = _tenant.CurrentUserId;
        if (userId is null)
        {
            return (null, null, Challenge());
        }

        var restaurant = await _tenant.ResolveRestaurantAsync(userId.Value);
        if (restaurant is null)
        {
            TempData["ErrorMessage"] = await _tenant.GetNoOperableBranchMessageAsync(userId.Value)
                ?? "No branch assigned to your account.";
            return (null, null, RedirectToAction(nameof(Index)));
        }

        var purchase = await _db.Purchases.FirstOrDefaultAsync(p => p.PurchaseId == id && p.RestaurantId == restaurant.RestaurantId);
        if (purchase is null)
        {
            TempData["ErrorMessage"] = "Purchase order not found on this branch.";
            return (restaurant, null, RedirectToAction(nameof(Index)));
        }

        return (restaurant, purchase, null);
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
