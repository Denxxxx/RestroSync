using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using RestroSync.Data;
using RestroSync.Models;
using RestroSync.Models.ViewModels;

namespace RestroSync.Areas.Admin.Controllers;

[Authorize(Roles = "Admin")]
[Area("Admin")]
public class PurchasingController : Controller
{
    private readonly AppDbContext _db;
    private readonly ILogger<PurchasingController> _logger;

    public PurchasingController(AppDbContext db, ILogger<PurchasingController> logger)
    {
        _db = db;
        _logger = logger;
    }

    public async Task<IActionResult> Index(string? status, string? search)
    {
        var vm = new PurchasingIndexViewModel
        {
            Orders = await BuildOrderRowsAsync(status, search),
            Suppliers = await _db.Suppliers
                .AsNoTracking()
                .Where(s => s.Status != "Inactive")
                .OrderBy(s => s.SupplierName)
                .ToListAsync(),
            InventoryOptions = await _db.InventoryItems
                .AsNoTracking()
                .Where(i => i.Status == "Active")
                .OrderBy(i => i.InventoryName)
                .Select(i => new InventoryOption { InventoryId = i.InventoryId, Name = i.InventoryName, Unit = i.UnitType })
                .ToListAsync(),
            Restocks = await BuildRestockRowsAsync(),
            StatusFilter = status ?? "",
            Search = search
        };

        return View(vm);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(PurchaseForm form)
    {
        if (!ModelState.IsValid)
        {
            return await ReRenderIndexAsync(form, showCreateModal: true);
        }

        var userId = GetCurrentUserId();
        var lines = ValidLines(form.Items);

        var purchase = new Purchase
        {
            UserId = userId,
            SupplierId = form.SupplierId,
            PurchaseNumber = await NextPurchaseNumberAsync(),
            Status = "Draft",
            PurchaseDate = DateTime.UtcNow,
            TotalAmount = lines.Sum(l => l.Qty * l.UnitCost)
        };
        _db.Purchases.Add(purchase);
        await _db.SaveChangesAsync();

        foreach (var line in lines)
        {
            _db.PurchaseItems.Add(new PurchaseItem
            {
                PurchaseId = purchase.PurchaseId,
                InventoryId = line.InventoryId,
                Qty = line.Qty,
                UnitCost = line.UnitCost,
                Subtotal = line.Qty * line.UnitCost
            });
        }
        await _db.SaveChangesAsync();

        TempData["SuccessMessage"] = $"Purchase order {purchase.PurchaseNumber} was created.";
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(PurchaseForm form)
    {
        if (form.PurchaseId is null)
        {
            return RedirectToAction(nameof(Index));
        }

        var purchase = await _db.Purchases
            .Include(p => p.Items)
            .FirstOrDefaultAsync(p => p.PurchaseId == form.PurchaseId.Value);
        if (purchase is null)
        {
            TempData["ErrorMessage"] = "Purchase order not found.";
            return RedirectToAction(nameof(Index));
        }

        // Only Draft / Pending orders can be edited.
        if (purchase.Status is "Received" or "Cancelled")
        {
            TempData["ErrorMessage"] = $"{purchase.PurchaseNumber} is {purchase.Status} and can no longer be edited.";
            return RedirectToAction(nameof(Index));
        }

        ModelState.Clear();
        TryValidateModel(form);

        if (!ModelState.IsValid)
        {
            return await ReRenderIndexAsync(form, editId: form.PurchaseId.Value);
        }

        var lines = ValidLines(form.Items);

        purchase.SupplierId = form.SupplierId;
        purchase.Status = form.Status;
        purchase.TotalAmount = lines.Sum(l => l.Qty * l.UnitCost);

        // Replace the line items.
        _db.PurchaseItems.RemoveRange(purchase.Items);
        foreach (var line in lines)
        {
            _db.PurchaseItems.Add(new PurchaseItem
            {
                PurchaseId = purchase.PurchaseId,
                InventoryId = line.InventoryId,
                Qty = line.Qty,
                UnitCost = line.UnitCost,
                Subtotal = line.Qty * line.UnitCost
            });
        }
        await _db.SaveChangesAsync();

        TempData["SuccessMessage"] = $"Purchase order {purchase.PurchaseNumber} was updated.";
        return RedirectToAction(nameof(Index));
    }

    /// <summary>
    /// Marks the order as received and restocks inventory: each line item becomes a
    /// new inventory batch (increases stock on hand).
    /// </summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Receive(int id)
    {
        var purchase = await _db.Purchases
            .Include(p => p.Items)
            .FirstOrDefaultAsync(p => p.PurchaseId == id);

        if (purchase is null)
        {
            TempData["ErrorMessage"] = "Purchase order not found.";
            return RedirectToAction(nameof(Index));
        }
        if (purchase.Status == "Received")
        {
            TempData["ErrorMessage"] = $"{purchase.PurchaseNumber} is already received.";
            return RedirectToAction(nameof(Index));
        }

        purchase.Status = "Received";

        foreach (var item in purchase.Items)
        {
            _db.InventoryBatches.Add(new InventoryBatch
            {
                InventoryId = item.InventoryId,
                BatchNumber = purchase.PurchaseNumber,
                QtyReceived = item.Qty,
                QtyRemaining = item.Qty,
                ExpDate = null,
                CreatedAt = DateTime.UtcNow
            });
        }

        // Touch the updated inventory rows.
        var inventoryIds = purchase.Items.Select(i => i.InventoryId).Distinct().ToList();
        var inventories = await _db.InventoryItems.Where(i => inventoryIds.Contains(i.InventoryId)).ToListAsync();
        foreach (var inv in inventories)
        {
            inv.UpdatedAt = DateTime.UtcNow;
        }

        await _db.SaveChangesAsync();

        TempData["SuccessMessage"] = $"{purchase.PurchaseNumber} marked as received — stock updated.";
        return RedirectToAction(nameof(Index));
    }

    /// <summary>Soft delete — cancels the order instead of removing it.</summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Cancel(int id)
    {
        var purchase = await _db.Purchases.FindAsync(id);
        if (purchase is null)
        {
            TempData["ErrorMessage"] = "Purchase order not found.";
            return RedirectToAction(nameof(Index));
        }
        if (purchase.Status != "Cancelled")
        {
            purchase.Status = "Cancelled";
            await _db.SaveChangesAsync();
            TempData["SuccessMessage"] = $"{purchase.PurchaseNumber} was cancelled.";
        }
        return RedirectToAction(nameof(Index));
    }

    // ---------- helpers ----------

    private int GetCurrentUserId()
    {
        var claim = User.FindFirstValue(ClaimTypes.NameIdentifier);
        return int.TryParse(claim, out var id) ? id : 0;
    }

    private static List<PurchaseFormItem> ValidLines(List<PurchaseFormItem>? lines) =>
        (lines ?? new List<PurchaseFormItem>())
            .Where(l => l.InventoryId > 0 && l.Qty > 0)
            .GroupBy(l => l.InventoryId)
            .Select(g => g.First())
            .ToList();

    private async Task<string> NextPurchaseNumberAsync()
    {
        var numbers = await _db.Purchases.AsNoTracking().Select(p => p.PurchaseNumber).ToListAsync();
        var next = 1045;
        foreach (var n in numbers)
        {
            if (!string.IsNullOrEmpty(n) && n.StartsWith("PO-") && int.TryParse(n[3..], out var v) && v >= next)
            {
                next = v + 1;
            }
        }
        return $"PO-{next}";
    }

    private async Task<List<PurchaseOrderRow>> BuildOrderRowsAsync(string? status, string? search)
    {
        IQueryable<Purchase> query = _db.Purchases
            .AsNoTracking()
            .Include(p => p.Supplier)
            .Include(p => p.Items)
            .ThenInclude(i => i.Inventory);

        if (!string.IsNullOrWhiteSpace(status) && !string.Equals(status, "All", StringComparison.OrdinalIgnoreCase))
        {
            query = query.Where(p => p.Status == status);
        }
        if (!string.IsNullOrWhiteSpace(search))
        {
            query = query.Where(p => p.PurchaseNumber.Contains(search) || p.Supplier.SupplierName.Contains(search));
        }

        var purchases = await query.OrderByDescending(p => p.PurchaseDate).ToListAsync();

        return purchases.Select(p => new PurchaseOrderRow
        {
            PurchaseId = p.PurchaseId,
            PurchaseNumber = p.PurchaseNumber,
            SupplierName = p.Supplier?.SupplierName ?? "Unknown supplier",
            PurchaseDate = p.PurchaseDate,
            Status = p.Status,
            TotalAmount = p.TotalAmount,
            Items = p.Items.Select(i => new PurchaseItemRow
            {
                InventoryName = i.Inventory?.InventoryName ?? "Unknown item",
                Qty = i.Qty,
                UnitCost = i.UnitCost,
                Subtotal = i.Subtotal
            }).OrderBy(i => i.InventoryName).ToList()
        }).ToList();
    }

    /// <summary>Inventory items at or below their reorder level (active only).</summary>
    private async Task<List<RestockRow>> BuildRestockRowsAsync()
    {
        var inventory = await _db.InventoryItems
            .AsNoTracking()
            .Where(i => i.Status == "Active")
            .OrderBy(i => i.InventoryName)
            .ToListAsync();
        var ids = inventory.Select(i => i.InventoryId).ToList();

        var stocks = await _db.InventoryBatches
            .AsNoTracking()
            .Where(b => ids.Contains(b.InventoryId))
            .GroupBy(b => b.InventoryId)
            .Select(g => new { InventoryId = g.Key, Stock = g.Sum(b => b.QtyRemaining) })
            .ToDictionaryAsync(x => x.InventoryId, x => x.Stock);

        return inventory
            .Select(i => new RestockRow
            {
                InventoryId = i.InventoryId,
                Item = i.InventoryName,
                Unit = i.UnitType,
                Reorder = i.ReorderLvl,
                Stock = stocks.TryGetValue(i.InventoryId, out var stock) ? stock : 0
            })
            .Where(r => r.Stock <= r.Reorder)
            .OrderBy(r => r.Stock)
            .ToList();
    }

    private async Task<IActionResult> ReRenderIndexAsync(PurchaseForm form, bool showCreateModal = false, int editId = 0)
    {
        var status = HttpContext.Request.Query["status"].ToString();
        var search = HttpContext.Request.Query["search"].ToString();

        var vm = new PurchasingIndexViewModel
        {
            Orders = await BuildOrderRowsAsync(string.IsNullOrWhiteSpace(status) ? null : status, search),
            Suppliers = await _db.Suppliers
                .AsNoTracking()
                .Where(s => s.Status != "Inactive")
                .OrderBy(s => s.SupplierName)
                .ToListAsync(),
            InventoryOptions = await _db.InventoryItems
                .AsNoTracking()
                .Where(i => i.Status == "Active")
                .OrderBy(i => i.InventoryName)
                .Select(i => new InventoryOption { InventoryId = i.InventoryId, Name = i.InventoryName, Unit = i.UnitType })
                .ToListAsync(),
            Restocks = await BuildRestockRowsAsync(),
            StatusFilter = status ?? "",
            Search = search,
            ShowCreateModal = showCreateModal,
            EditId = editId,
            Form = form
        };
        return View(nameof(Index), vm);
    }
}
