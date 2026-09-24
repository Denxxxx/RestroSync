using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using RestroSync.Data;
using RestroSync.Models;
using RestroSync.Models.ViewModels;
using RestroSync.Services;

namespace RestroSync.Areas.InventoryStaff.Controllers;

/// <summary>
/// Deliveries: what is due to arrive, booking it in, the goods-receipt documents that result, and
/// what goes back to the supplier.
///
/// Booking a delivery in is the one action that creates stock (it confirms a receiving against an
/// APPROVED purchase order, which is what writes the batches). Every confirmed receiving is a
/// SUPPLIER TRANSACTION RECORD: the goods-receipt document carries the supplier, the purchase
/// order, the receiving number, what arrived at what price, who received it, the supplier's own
/// invoice reference and whether it has been paid.
/// </summary>
[Authorize(Roles = "Inventory Staff,Manager,Owner")]
[Area("InventoryStaff")]
public class ReceivingsController : Controller
{
    /// <summary>How many past goods receipts the history holds.</summary>
    private const int HistoryTake = 60;

    private readonly AppDbContext _db;
    private readonly TenantService _tenant;
    private readonly InventoryStockService _stock;
    private readonly GoodsReceiptPdfService _pdf;

    public ReceivingsController(
        AppDbContext db,
        TenantService tenant,
        InventoryStockService stock,
        GoodsReceiptPdfService pdf)
    {
        _db = db;
        _tenant = tenant;
        _stock = stock;
        _pdf = pdf;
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

        return View(new StaffDeliveriesViewModel
        {
            Restaurant = restaurant,
            Receivables = await LoadReceivablesAsync(rid),
            Returnables = await LoadReturnablesAsync(rid),
            Receivings = await LoadReceivingsAsync(rid)
        });
    }

    /// <summary>Goods receipts already booked in — newest first.</summary>
    private async Task<List<StaffReceivingRow>> LoadReceivingsAsync(int restaurantId)
    {
        var receivings = await _db.Receivings
            .AsNoTracking()
            .Where(r => r.RestaurantId == restaurantId && r.Status == "CONFIRMED")
            .Include(r => r.Supplier)
            .Include(r => r.Purchase)
            .Include(r => r.ReceivedBy)
            .Include(r => r.Items)
            .OrderByDescending(r => r.ConfirmedAt ?? r.CreatedAt)
            .Take(HistoryTake)
            .ToListAsync();

        return receivings.Select(r => new StaffReceivingRow
        {
            ReceivingId = r.ReceivingId,
            ReceivingNumber = r.ReceivingNumber,
            PurchaseId = r.PurchaseId,
            PurchaseNumber = r.Purchase != null ? r.Purchase.PurchaseNumber : "—",
            SupplierId = r.SupplierId,
            SupplierName = r.Supplier != null ? r.Supplier.SupplierName : "—",
            Status = r.Status,
            CreatedAt = r.CreatedAt,
            ConfirmedAt = r.ConfirmedAt,
            LineCount = r.Items.Count,
            TotalQty = r.Items.Sum(i => i.QtyReceived),
            TotalAmount = r.Items.Sum(i => i.QtyReceived * i.UnitCost),
            SupplierInvoiceNumber = r.SupplierInvoiceNumber,
            PaymentStatus = NormalizePaymentStatus(r.PaymentStatus),
            AmountPaid = r.AmountPaid,
            ReceivedBy = r.ReceivedBy != null ? r.ReceivedBy.FullName : "—",
            Notes = r.Notes
        }).ToList();
    }

    /// <summary>
    /// A receiving booked in before the payment columns existed carries an empty status; treat anything
    /// that is not PAID/PARTIAL as unpaid so the filter and the unpaid totals stay correct.
    /// </summary>
    private static string NormalizePaymentStatus(string? status)
    {
        var value = (status ?? string.Empty).Trim().ToUpperInvariant();
        return value switch
        {
            "PAID" => "PAID",
            "PARTIAL" => "PARTIAL",
            _ => "UNPAID"
        };
    }

    /// <summary>Purchase orders the store room can book a delivery in against.</summary>
    private async Task<List<StaffReceivableRow>> LoadReceivablesAsync(int restaurantId)
    {
        var purchases = await _db.Purchases
            .AsNoTracking()
            .Where(p => p.RestaurantId == restaurantId
                        && (p.Status == "APPROVED" || p.Status == "PARTIALLY_RECEIVED"))
            .Include(p => p.Supplier)
            .Include(p => p.Items).ThenInclude(i => i.Inventory)
            .OrderBy(p => p.PurchaseDate)
            .ToListAsync();

        return purchases
            .Select(p => new StaffReceivableRow
            {
                PurchaseId = p.PurchaseId,
                PurchaseNumber = p.PurchaseNumber,
                SupplierId = p.SupplierId,
                SupplierName = p.Supplier != null ? p.Supplier.SupplierName : "—",
                Status = p.Status,
                ApprovedAt = p.ApprovedAt,
                TotalAmount = p.TotalAmount,
                OutstandingCount = p.Items.Count(i => i.QtyOutstanding > 0),
                Lines = p.Items
                    .Where(i => i.QtyOutstanding > 0)
                    .Select(i => new StaffReceivableLineRow
                    {
                        PurchaseItemId = i.PurchaseItemId,
                        InventoryName = i.Inventory.InventoryName,
                        UnitType = i.Inventory.UnitType,
                        Qty = i.Qty,
                        QtyOutstanding = i.QtyOutstanding,
                        UnitCost = i.UnitCost
                    })
                    .ToList()
            })
            .Where(p => p.Lines.Count > 0)
            .ToList();
    }

    /// <summary>Received purchases that still have goods returnable to the supplier.</summary>
    private async Task<List<StaffReturnableRow>> LoadReturnablesAsync(int restaurantId)
    {
        var purchases = await _db.Purchases
            .AsNoTracking()
            .Where(p => p.RestaurantId == restaurantId
                        && (p.Status == "FULLY_RECEIVED" || p.Status == "PARTIALLY_RECEIVED"))
            .Include(p => p.Supplier)
            .Include(p => p.Items).ThenInclude(i => i.Inventory)
            .OrderByDescending(p => p.ReceivedAt ?? p.PurchaseDate)
            .Take(20)
            .ToListAsync();

        return purchases
            .Select(p => new StaffReturnableRow
            {
                PurchaseId = p.PurchaseId,
                PurchaseNumber = p.PurchaseNumber,
                SupplierName = p.Supplier != null ? p.Supplier.SupplierName : "—",
                Status = p.Status,
                ReceivedAt = p.ReceivedAt,
                Lines = p.Items
                    .Where(i => i.QtyReceived - i.QtyReturned > 0)
                    .Select(i => new StaffReturnableLineRow
                    {
                        PurchaseItemId = i.PurchaseItemId,
                        InventoryName = i.Inventory.InventoryName,
                        UnitType = i.Inventory.UnitType,
                        QtyReceived = i.QtyReceived,
                        QtyReturned = i.QtyReturned,
                        Returnable = Math.Max(0, i.QtyReceived - i.QtyReturned)
                    })
                    .ToList()
            })
            .Where(p => p.Lines.Count > 0)
            .ToList();
    }

    // ---------------------------------------------------------------- the document

    /// <summary>The goods-receipt document — the supplier transaction record for one delivery.</summary>
    public async Task<IActionResult> Details(int id)
    {
        var model = await BuildDocumentAsync(id);
        if (model is null)
        {
            TempData["ErrorMessage"] = "That goods receipt is not on this branch.";
            return RedirectToAction(nameof(Index));
        }

        return View(model);
    }

    /// <summary>
    /// The same document as an A4 PDF. Built by the server from the database, so it is the one
    /// artifact that cannot be altered from the browser. Inline tells the browser to display it
    /// instead of downloading it, which is what the print sheet embeds.
    /// </summary>
    public async Task<IActionResult> Pdf(int id, bool inline = false)
    {
        var model = await BuildDocumentAsync(id);
        if (model is null)
        {
            TempData["ErrorMessage"] = "That goods receipt is not on this branch.";
            return RedirectToAction(nameof(Index));
        }

        var bytes = _pdf.Build(model);
        var fileName = $"{model.Receiving.ReceivingNumber}.pdf";

        if (inline)
        {
            Response.Headers.ContentDisposition = $"inline; filename=\"{fileName}\"";
            return File(bytes, "application/pdf");
        }

        return File(bytes, "application/pdf", fileName);
    }

    /// <summary>
    /// The printed sheet, as a picture of the document the server rendered. The print page shows this
    /// image and nothing else, so there is no figure in the page to rewrite before printing. No-store
    /// so the browser can never hand back an older copy.
    /// </summary>
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> PrintImage(int id)
    {
        var model = await BuildDocumentAsync(id);
        if (model is null)
        {
            return NotFound();
        }

        return File(_pdf.BuildImage(model), "image/png");
    }

    /// <summary>
    /// The printing surface. It shows the server-rendered picture of the receipt and sends it straight
    /// to the printer, so the dialog comes up on its own with the saved figures. Deliberately NOT an
    /// HTML copy of the document: cancelling the dialog would otherwise leave an editable page, and a
    /// total changed with "Inspect element" could be printed.
    /// </summary>
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> Print(int id)
    {
        var model = await BuildDocumentAsync(id);
        if (model is null)
        {
            TempData["ErrorMessage"] = "That goods receipt is not on this branch.";
            return RedirectToAction(nameof(Index));
        }

        return View(model);
    }

    private async Task<StaffGoodsReceiptViewModel?> BuildDocumentAsync(int receivingId)
    {
        var userId = _tenant.CurrentUserId;
        if (userId is null)
        {
            return null;
        }

        var restaurant = await _tenant.ResolveRestaurantAsync(userId.Value);
        if (restaurant is null)
        {
            return null;
        }

        var receiving = await _db.Receivings
            .AsNoTracking()
            .Where(r => r.ReceivingId == receivingId && r.RestaurantId == restaurant.RestaurantId)
            .Include(r => r.Supplier)
            .Include(r => r.Purchase)
            .Include(r => r.ReceivedBy)
            .Include(r => r.Items).ThenInclude(i => i.Inventory)
            .FirstOrDefaultAsync();

        if (receiving is null)
        {
            return null;
        }

        var lines = receiving.Items
            .OrderBy(i => i.ReceivingItemId)
            .Select(i => new StaffReceivingLineRow
            {
                InventoryName = i.Inventory != null ? i.Inventory.InventoryName : "—",
                UnitType = i.Inventory != null ? i.Inventory.UnitType : "pc",
                QtyReceived = i.QtyReceived,
                UnitCost = i.UnitCost,
                SupplierLotNumber = i.SupplierLotNumber,
                ExpDate = i.ExpDate
            })
            .ToList();

        return new StaffGoodsReceiptViewModel
        {
            Restaurant = restaurant,
            Lines = lines,
            Total = lines.Sum(l => l.Amount),
            ReceivedByName = receiving.ReceivedBy != null ? receiving.ReceivedBy.FullName : "—",
            SupplierContact = receiving.Supplier?.ContactPerson,
            SupplierPhone = receiving.Supplier?.PhoneNumber,
            Receiving = new StaffReceivingRow
            {
                ReceivingId = receiving.ReceivingId,
                ReceivingNumber = receiving.ReceivingNumber,
                PurchaseId = receiving.PurchaseId,
                PurchaseNumber = receiving.Purchase != null ? receiving.Purchase.PurchaseNumber : "—",
                SupplierId = receiving.SupplierId,
                SupplierName = receiving.Supplier != null ? receiving.Supplier.SupplierName : "—",
                Status = receiving.Status,
                CreatedAt = receiving.CreatedAt,
                ConfirmedAt = receiving.ConfirmedAt,
                LineCount = lines.Count,
                TotalQty = lines.Sum(l => l.QtyReceived),
                TotalAmount = lines.Sum(l => l.Amount),
                SupplierInvoiceNumber = receiving.SupplierInvoiceNumber,
                PaymentStatus = NormalizePaymentStatus(receiving.PaymentStatus),
                AmountPaid = receiving.AmountPaid,
                ReceivedBy = receiving.ReceivedBy != null ? receiving.ReceivedBy.FullName : "—",
                Notes = receiving.Notes
            }
        };
    }

    /// <summary>
    /// Records the supplier paperwork for a delivery: their invoice reference and whether it has
    /// been settled. Bookkeeping only — stock is never touched here.
    /// </summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SetPayment(int id, string paymentStatus, string? supplierInvoiceNumber, decimal amountPaid)
    {
        var (restaurant, error) = await ResolveBranchAsync();
        if (restaurant is null)
        {
            return error!;
        }

        if (amountPaid < 0)
        {
            TempData["ErrorMessage"] = "The amount paid can't be negative.";
            return RedirectToAction(nameof(Details), new { id });
        }

        try
        {
            var total = await _stock.SetReceivingPaymentAsync(
                restaurant.RestaurantId, id, paymentStatus, supplierInvoiceNumber, amountPaid);

            TempData["SuccessMessage"] = paymentStatus.Trim().ToUpperInvariant() switch
            {
                "PAID" => $"This delivery is marked paid (₱{total:N2}) to the supplier.",
                "PARTIAL" => $"A partial payment of ₱{amountPaid:N2} was recorded (of ₱{total:N2}).",
                _ => "This delivery is marked unpaid."
            };
        }
        catch (InvalidOperationException ex)
        {
            TempData["ErrorMessage"] = ex.Message;
        }

        return RedirectToAction(nameof(Details), new { id });
    }

    // ------------------------------------------------- deliveries in and out

    /// <summary>
    /// Books a delivery in against an APPROVED purchase order: the receiving is created and
    /// confirmed in one step, which is what actually creates the batches and moves stock.
    /// If the confirm is refused the draft receiving is cancelled, so no orphan document is
    /// left behind and nothing half-applied.
    /// </summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Receive(
        int id, string[]? purchaseItemId, string[]? qtyReceived,
        string[]? supplierLot, string[]? expDate, string? supplierInvoiceNumber, string? notes)
    {
        var (restaurant, error) = await ResolveBranchAsync();
        if (restaurant is null)
        {
            return error!;
        }

        var purchase = await _db.Purchases
            .AsNoTracking()
            .FirstOrDefaultAsync(p => p.PurchaseId == id && p.RestaurantId == restaurant.RestaurantId);
        if (purchase is null)
        {
            TempData["ErrorMessage"] = "That purchase order is not on this branch.";
            return RedirectToAction(nameof(Index));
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

                // A blank or zero line simply means "not delivered this time" — partial
                // deliveries are normal, so only lines with a quantity are sent.
                var qtyRaw = qtyReceived is not null && i < qtyReceived.Length ? qtyReceived[i] : null;
                if (!int.TryParse(qtyRaw, out var qty) || qty <= 0)
                {
                    continue;
                }

                DateTime? expiry = null;
                var expRaw = expDate is not null && i < expDate.Length ? expDate[i] : null;
                if (DateTime.TryParse(expRaw, out var parsedExp))
                {
                    expiry = parsedExp;
                }

                lines.Add(new InventoryStockService.ReceivingLineInput(
                    itemId, qty, null,
                    supplierLot is not null && i < supplierLot.Length ? supplierLot[i] : null,
                    expiry));
            }
        }

        if (lines.Count == 0)
        {
            TempData["ErrorMessage"] = "Enter a received quantity for at least one line.";
            return RedirectToAction(nameof(Index));
        }

        var userId = _tenant.CurrentUserId!.Value;
        int? draftId = null;

        try
        {
            var created = await _stock.CreateReceivingAsync(
                restaurant.RestaurantId, purchase.PurchaseId, userId, lines, notes, supplierInvoiceNumber);
            draftId = created.ReceivingId;

            var result = await _stock.ConfirmReceivingAsync(restaurant.RestaurantId, created.ReceivingId, userId);

            TempData["SuccessMessage"] = result.PurchaseStatus == "FULLY_RECEIVED"
                ? $"{purchase.PurchaseNumber} fully received — {result.ReceivingNumber} created {result.BatchCount} batch(es), {result.TotalQty} unit(s) added to stock. Goods receipt {result.ReceivingNumber} is ready."
                : $"{purchase.PurchaseNumber} partially received — {result.ReceivingNumber} created {result.BatchCount} batch(es), {result.TotalQty} unit(s). The rest stays outstanding.";
        }
        catch (InvalidOperationException ex)
        {
            await DiscardDraftReceivingAsync(draftId, restaurant.RestaurantId);
            TempData["ErrorMessage"] = ex.Message;
        }

        return RedirectToAction(nameof(Index));
    }

    /// <summary>
    /// Sends received goods back to the supplier. The stock leaves the batch that brought it
    /// in, a RETURN movement is written, and a line can never be returned twice.
    /// </summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Return(int id, string[]? purchaseItemId, string[]? qty, string? reason)
    {
        var (restaurant, error) = await ResolveBranchAsync();
        if (restaurant is null)
        {
            return error!;
        }

        var purchase = await _db.Purchases
            .AsNoTracking()
            .FirstOrDefaultAsync(p => p.PurchaseId == id && p.RestaurantId == restaurant.RestaurantId);
        if (purchase is null)
        {
            TempData["ErrorMessage"] = "That purchase order is not on this branch.";
            return RedirectToAction(nameof(Index));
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
                restaurant.RestaurantId, purchase.PurchaseId, _tenant.CurrentUserId!.Value, lines, reason);

            TempData["SuccessMessage"] = $"{result.ReturnNumber} recorded — {result.TotalQty} unit(s) returned to the supplier and removed from stock.";
        }
        catch (InvalidOperationException ex)
        {
            TempData["ErrorMessage"] = ex.Message;
        }

        return RedirectToAction(nameof(Index));
    }

    /// <summary>
    /// Throws a failed draft receiving away. Only reached when a receiving was created but the
    /// confirm was refused, so the page never shows a document that can't be completed.
    /// </summary>
    private async Task DiscardDraftReceivingAsync(int? receivingId, int restaurantId)
    {
        if (receivingId is not int id)
        {
            return;
        }

        try
        {
            await _stock.CancelReceivingAsync(restaurantId, id);
        }
        catch (InvalidOperationException)
        {
            // The draft stays untouched — nothing was ever applied to stock either way.
        }
    }

    // ------------------------------------------------------------------ helpers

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
