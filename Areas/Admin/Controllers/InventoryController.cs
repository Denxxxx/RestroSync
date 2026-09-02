using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using RestroSync.Data;
using RestroSync.Models;
using RestroSync.Models.ViewModels;

namespace RestroSync.Areas.Admin.Controllers;

[Authorize(Roles = "Admin")]
[Area("Admin")]
public class InventoryController : Controller
{
    private readonly AppDbContext _db;
    private readonly ILogger<InventoryController> _logger;

    public InventoryController(AppDbContext db, ILogger<InventoryController> logger)
    {
        _db = db;
        _logger = logger;
    }

    public async Task<IActionResult> Index(string? status, string? search)
    {
        status ??= "Active";

        var vm = new InventoryIndexViewModel
        {
            Items = await BuildRowsAsync(status, search),
            StatusFilter = status,
            Search = search
        };

        return View(vm);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(InventoryForm form)
    {
        if (!ModelState.IsValid)
        {
            return await ReRenderIndexAsync(form, showCreateModal: true);
        }

        var inv = new Inventory
        {
            InventoryName = InputSanitizer.SanitizeText(form.InventoryName, 150),
            UnitType = InputSanitizer.SanitizeText(form.UnitType, 20),
            ReorderLvl = form.ReorderLvl,
            Status = "Active",
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };
        _db.InventoryItems.Add(inv);
        await _db.SaveChangesAsync();

        if (form.BatchQty > 0)
        {
            _db.InventoryBatches.Add(new InventoryBatch
            {
                InventoryId = inv.InventoryId,
                BatchNumber = string.IsNullOrWhiteSpace(form.BatchNumber) ? null : InputSanitizer.SanitizeText(form.BatchNumber, 50),
                QtyReceived = form.BatchQty,
                QtyRemaining = form.BatchQty,
                ExpDate = form.BatchExp,
                CreatedAt = DateTime.UtcNow
            });
            await _db.SaveChangesAsync();
        }

        TempData["SuccessMessage"] = $"Inventory item \"{inv.InventoryName}\" was created.";
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(InventoryForm form)
    {
        if (form.InventoryId is null)
        {
            return RedirectToAction(nameof(Index));
        }

        var inv = await _db.InventoryItems.FirstOrDefaultAsync(i => i.InventoryId == form.InventoryId.Value);
        if (inv is null)
        {
            TempData["ErrorMessage"] = "Inventory item not found.";
            return RedirectToAction(nameof(Index));
        }

        ModelState.Clear();
        TryValidateModel(form);

        if (!ModelState.IsValid)
        {
            return await ReRenderIndexAsync(form, editId: form.InventoryId.Value);
        }

        inv.InventoryName = InputSanitizer.SanitizeText(form.InventoryName, 150);
        inv.UnitType = InputSanitizer.SanitizeText(form.UnitType, 20);
        inv.ReorderLvl = form.ReorderLvl;
        inv.UpdatedAt = DateTime.UtcNow;

        await _db.SaveChangesAsync();

        TempData["SuccessMessage"] = $"Inventory item \"{inv.InventoryName}\" was updated.";
        return RedirectToAction(nameof(Index));
    }

    /// <summary>Adds a new received batch, increasing stock on hand.</summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ReceiveStock(int id, int qty, DateTime? expDate, string? batchNumber)
    {
        var inv = await _db.InventoryItems.FirstOrDefaultAsync(i => i.InventoryId == id);
        if (inv is null)
        {
            TempData["ErrorMessage"] = "Inventory item not found.";
            return RedirectToAction(nameof(Index));
        }
        if (qty <= 0)
        {
            TempData["ErrorMessage"] = "Received quantity must be greater than zero.";
            return RedirectToAction(nameof(Index));
        }

        _db.InventoryBatches.Add(new InventoryBatch
        {
            InventoryId = inv.InventoryId,
            BatchNumber = string.IsNullOrWhiteSpace(batchNumber) ? null : InputSanitizer.SanitizeText(batchNumber, 50),
            QtyReceived = qty,
            QtyRemaining = qty,
            ExpDate = expDate,
            CreatedAt = DateTime.UtcNow
        });
        inv.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync();

        TempData["SuccessMessage"] = $"Received {qty:N0} {inv.UnitType} of \"{inv.InventoryName}\".";
        return RedirectToAction(nameof(Index));
    }

    /// <summary>Soft delete — marks the item inactive instead of removing it.</summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Deactivate(int id)
    {
        var inv = await _db.InventoryItems.FindAsync(id);
        if (inv is not null && inv.Status != "Inactive")
        {
            inv.Status = "Inactive";
            inv.UpdatedAt = DateTime.UtcNow;
            await _db.SaveChangesAsync();
            TempData["SuccessMessage"] = $"\"{inv.InventoryName}\" was deactivated.";
        }
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Activate(int id)
    {
        var inv = await _db.InventoryItems.FindAsync(id);
        if (inv is not null && inv.Status != "Active")
        {
            inv.Status = "Active";
            inv.UpdatedAt = DateTime.UtcNow;
            await _db.SaveChangesAsync();
            TempData["SuccessMessage"] = $"\"{inv.InventoryName}\" was reactivated.";
        }
        return RedirectToAction(nameof(Index));
    }

    // ---------- helpers ----------

    private async Task<List<InventoryRow>> BuildRowsAsync(string status, string? search)
    {
        IQueryable<Inventory> query = _db.InventoryItems.AsNoTracking();

        if (!string.Equals(status, "All", StringComparison.OrdinalIgnoreCase))
        {
            query = query.Where(i => i.Status == status);
        }
        if (!string.IsNullOrWhiteSpace(search))
        {
            query = query.Where(i => i.InventoryName.Contains(search));
        }

        var items = await query.OrderBy(i => i.InventoryName).ToListAsync();
        var ids = items.Select(i => i.InventoryId).ToList();

        // Stock on hand = sum of qty_remaining across batches.
        var stocks = await _db.InventoryBatches
            .AsNoTracking()
            .Where(b => ids.Contains(b.InventoryId))
            .GroupBy(b => b.InventoryId)
            .Select(g => new { InventoryId = g.Key, Stock = g.Sum(b => b.QtyRemaining) })
            .ToDictionaryAsync(x => x.InventoryId, x => x.Stock);

        // Earliest expiration across batches that still have stock.
        var exps = await _db.InventoryBatches
            .AsNoTracking()
            .Where(b => ids.Contains(b.InventoryId) && b.QtyRemaining > 0 && b.ExpDate != null)
            .GroupBy(b => b.InventoryId)
            .Select(g => new { InventoryId = g.Key, Exp = g.Min(b => b.ExpDate) })
            .ToDictionaryAsync(x => x.InventoryId, x => x.Exp!.Value);

        // Which menu items use each inventory item (flat query + in-memory grouping —
        // the correlated subquery version can't be translated by Pomelo).
        var usedInRows = await _db.MenuIngredients
            .AsNoTracking()
            .Where(mi => ids.Contains(mi.InventoryId))
            .Select(mi => new { mi.InventoryId, mi.MenuItem.MenuName })
            .ToListAsync();

        var usedIn = usedInRows
            .GroupBy(x => x.InventoryId)
            .ToDictionary(
                g => g.Key,
                g => g.Select(x => x.MenuName).Distinct().OrderBy(n => n).ToList());

        return items.Select(i => new InventoryRow
        {
            InventoryId = i.InventoryId,
            Name = i.InventoryName,
            Unit = i.UnitType,
            ReorderLvl = i.ReorderLvl,
            Status = i.Status,
            Stock = stocks.TryGetValue(i.InventoryId, out var stock) ? stock : 0,
            Expiration = exps.TryGetValue(i.InventoryId, out var exp) ? exp : (DateTime?)null,
            UsedIn = usedIn.TryGetValue(i.InventoryId, out var names) ? names : new List<string>()
        }).ToList();
    }

    private async Task<IActionResult> ReRenderIndexAsync(InventoryForm form, bool showCreateModal = false, int editId = 0)
    {
        var status = HttpContext.Request.Query["status"].ToString();
        if (string.IsNullOrWhiteSpace(status)) status = "Active";
        var search = HttpContext.Request.Query["search"].ToString();

        var vm = new InventoryIndexViewModel
        {
            Items = await BuildRowsAsync(status, search),
            StatusFilter = status,
            Search = search,
            ShowCreateModal = showCreateModal,
            EditId = editId,
            Form = form
        };
        return View(nameof(Index), vm);
    }
}
