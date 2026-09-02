using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using RestroSync.Data;
using RestroSync.Models;
using RestroSync.Models.ViewModels;

namespace RestroSync.Areas.Admin.Controllers;

[Authorize(Roles = "Admin")]
[Area("Admin")]
public class SuppliersController : Controller
{
    private readonly AppDbContext _db;
    private readonly ILogger<SuppliersController> _logger;

    public SuppliersController(AppDbContext db, ILogger<SuppliersController> logger)
    {
        _db = db;
        _logger = logger;
    }

    public async Task<IActionResult> Index(string? status, string? search)
    {
        status ??= "Active";

        var vm = new SuppliersIndexViewModel
        {
            Suppliers = await BuildRowsAsync(status, search),
            StatusFilter = status,
            Search = search
        };

        return View(vm);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(SupplierForm form)
    {
        if (!ModelState.IsValid)
        {
            return await ReRenderIndexAsync(form, showCreateModal: true);
        }

        var supplier = new Supplier
        {
            SupplierName = InputSanitizer.SanitizeText(form.SupplierName, 150),
            ContactPerson = string.IsNullOrWhiteSpace(form.ContactPerson) ? null : InputSanitizer.SanitizeText(form.ContactPerson, 150),
            PhoneNumber = string.IsNullOrWhiteSpace(form.PhoneNumber) ? null : InputSanitizer.SanitizeText(form.PhoneNumber, 50),
            Status = form.Status == "Inactive" ? "Active" : form.Status,
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };
        _db.Suppliers.Add(supplier);
        await _db.SaveChangesAsync();

        TempData["SuccessMessage"] = $"Supplier \"{supplier.SupplierName}\" was created.";
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(SupplierForm form)
    {
        if (form.SupplierId is null)
        {
            return RedirectToAction(nameof(Index));
        }

        var supplier = await _db.Suppliers.FirstOrDefaultAsync(s => s.SupplierId == form.SupplierId.Value);
        if (supplier is null)
        {
            TempData["ErrorMessage"] = "Supplier not found.";
            return RedirectToAction(nameof(Index));
        }

        ModelState.Clear();
        TryValidateModel(form);

        if (!ModelState.IsValid)
        {
            return await ReRenderIndexAsync(form, editId: form.SupplierId.Value);
        }

        supplier.SupplierName = InputSanitizer.SanitizeText(form.SupplierName, 150);
        supplier.ContactPerson = string.IsNullOrWhiteSpace(form.ContactPerson) ? null : InputSanitizer.SanitizeText(form.ContactPerson, 150);
        supplier.PhoneNumber = string.IsNullOrWhiteSpace(form.PhoneNumber) ? null : InputSanitizer.SanitizeText(form.PhoneNumber, 50);
        supplier.Status = form.Status == "Inactive" ? "Inactive" : form.Status;
        supplier.UpdatedAt = DateTime.UtcNow;

        await _db.SaveChangesAsync();

        TempData["SuccessMessage"] = $"Supplier \"{supplier.SupplierName}\" was updated.";
        return RedirectToAction(nameof(Index));
    }

    /// <summary>Soft delete — marks the supplier inactive instead of removing it.</summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Deactivate(int id)
    {
        var supplier = await _db.Suppliers.FindAsync(id);
        if (supplier is not null && supplier.Status != "Inactive")
        {
            supplier.Status = "Inactive";
            supplier.UpdatedAt = DateTime.UtcNow;
            await _db.SaveChangesAsync();
            TempData["SuccessMessage"] = $"Supplier \"{supplier.SupplierName}\" was deactivated.";
        }
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Activate(int id)
    {
        var supplier = await _db.Suppliers.FindAsync(id);
        if (supplier is not null && supplier.Status == "Inactive")
        {
            supplier.Status = "Active";
            supplier.UpdatedAt = DateTime.UtcNow;
            await _db.SaveChangesAsync();
            TempData["SuccessMessage"] = $"Supplier \"{supplier.SupplierName}\" was reactivated.";
        }
        return RedirectToAction(nameof(Index));
    }

    // ---------- helpers ----------

    private async Task<List<SupplierRow>> BuildRowsAsync(string status, string? search)
    {
        IQueryable<Supplier> query = _db.Suppliers.AsNoTracking();

        if (!string.Equals(status, "All", StringComparison.OrdinalIgnoreCase))
        {
            query = query.Where(s => s.Status == status);
        }
        if (!string.IsNullOrWhiteSpace(search))
        {
            query = query.Where(s => s.SupplierName.Contains(search) || (s.ContactPerson != null && s.ContactPerson.Contains(search)));
        }

        return await query
            .OrderBy(s => s.SupplierName)
            .Select(s => new SupplierRow
            {
                SupplierId = s.SupplierId,
                SupplierName = s.SupplierName,
                ContactPerson = s.ContactPerson,
                PhoneNumber = s.PhoneNumber,
                Status = s.Status
            })
            .ToListAsync();
    }

    private async Task<IActionResult> ReRenderIndexAsync(SupplierForm form, bool showCreateModal = false, int editId = 0)
    {
        var status = HttpContext.Request.Query["status"].ToString();
        if (string.IsNullOrWhiteSpace(status)) status = "Active";
        var search = HttpContext.Request.Query["search"].ToString();

        var vm = new SuppliersIndexViewModel
        {
            Suppliers = await BuildRowsAsync(status, search),
            StatusFilter = status,
            Search = search,
            ShowCreateModal = showCreateModal,
            EditId = editId,
            Form = form
        };
        return View(nameof(Index), vm);
    }
}
