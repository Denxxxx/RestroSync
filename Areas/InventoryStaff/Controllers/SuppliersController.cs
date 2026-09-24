using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using RestroSync.Data;
using RestroSync.Models.ViewModels;
using RestroSync.Services;

namespace RestroSync.Areas.InventoryStaff.Controllers;

/// <summary>
/// Suppliers, seen from the store room: who this branch buys from, and what has actually been
/// received from each of them.
///
/// Every confirmed goods receipt is a supplier transaction record, so this page is the suppliers'
/// side of the ledger: deliveries, quantities, value, how much of it is still unpaid, and the
/// supplier's own invoice reference — each row opening the goods-receipt document. Adding or
/// editing a supplier stays with the manager (Manager → Suppliers); the store room only needs to
/// know who delivered what.
/// </summary>
[Authorize(Roles = "Inventory Staff,Manager,Owner")]
[Area("InventoryStaff")]
public class SuppliersController : Controller
{
    /// <summary>How many recent deliveries per supplier the ledger shows.</summary>
    private const int TransactionsPerSupplier = 25;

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
            .OrderBy(s => s.SupplierName)
            .ToListAsync();

        // Deliveries received from each supplier (the transaction records).
        var receivings = await _db.Receivings
            .AsNoTracking()
            .Where(r => r.RestaurantId == rid && r.Status == "CONFIRMED")
            .Include(r => r.Purchase)
            .Include(r => r.ReceivedBy)
            .Include(r => r.Items)
            .OrderByDescending(r => r.ConfirmedAt ?? r.CreatedAt)
            .ToListAsync();

        // Goods sent back, so a supplier card shows both directions of the relationship.
        var returns = await _db.PurchaseReturns
            .AsNoTracking()
            .Where(r => r.RestaurantId == rid)
            .Include(r => r.Purchase)
            .Include(r => r.Items)
            .OrderByDescending(r => r.CreatedAt)
            .ToListAsync();

        var bySupplier = receivings
            .GroupBy(r => r.SupplierId)
            .ToDictionary(g => g.Key, g => g.ToList());

        var returnsBySupplier = returns
            .GroupBy(r => r.SupplierId)
            .ToDictionary(g => g.Key, g => g.ToList());

        var rows = suppliers.Select(s =>
        {
            bySupplier.TryGetValue(s.SupplierId, out var mine);
            mine ??= new();
            returnsBySupplier.TryGetValue(s.SupplierId, out var back);
            back ??= new();

            var transactions = mine
                .Take(TransactionsPerSupplier)
                .Select(r => new StaffSupplierTransactionRow
                {
                    ReceivingId = r.ReceivingId,
                    DocumentNumber = r.ReceivingNumber,
                    PurchaseNumber = r.Purchase != null ? r.Purchase.PurchaseNumber : "—",
                    Date = r.ConfirmedAt ?? r.CreatedAt,
                    TotalQty = r.Items.Sum(i => i.QtyReceived),
                    TotalAmount = r.Items.Sum(i => i.QtyReceived * i.UnitCost),
                    PaymentStatus = NormalizePaymentStatus(r.PaymentStatus),
                    SupplierInvoiceNumber = r.SupplierInvoiceNumber,
                    ReceivedBy = r.ReceivedBy != null ? r.ReceivedBy.FullName : "—"
                })
                .ToList();

            // Returns are money going the other way, so they enter the ledger as negatives.
            transactions.AddRange(back.Take(10).Select(r => new StaffSupplierTransactionRow
            {
                ReceivingId = 0,
                DocumentNumber = r.ReturnNumber,
                PurchaseNumber = r.Purchase != null ? r.Purchase.PurchaseNumber : "—",
                Date = r.CreatedAt,
                TotalQty = r.Items.Sum(i => i.Qty),
                TotalAmount = r.TotalAmount,
                PaymentStatus = "RETURN",
                SupplierInvoiceNumber = null,
                ReceivedBy = "—",
                IsReturn = true
            }));

            var totalReceived = transactions.Where(t => !t.IsReturn).Sum(t => t.TotalAmount);
            var unpaid = mine.Where(r => NormalizePaymentStatus(r.PaymentStatus) != "PAID").ToList();

            return new StaffSupplierRow
            {
                SupplierId = s.SupplierId,
                SupplierName = s.SupplierName,
                ContactPerson = s.ContactPerson,
                PhoneNumber = s.PhoneNumber,
                Status = s.Status,
                DeliveryCount = mine.Count,
                TotalReceived = totalReceived,
                UnpaidCount = unpaid.Count,
                UnpaidAmount = unpaid.Sum(r => r.Items.Sum(i => i.QtyReceived * i.UnitCost) - r.AmountPaid),
                LastDeliveryAt = mine.Count > 0 ? mine.Max(r => r.ConfirmedAt ?? r.CreatedAt) : null,
                Transactions = transactions.OrderByDescending(t => t.Date).ToList()
            };
        }).ToList();

        return View(new StaffSuppliersViewModel
        {
            Restaurant = restaurant,
            Suppliers = rows,
            UnpaidCount = rows.Sum(r => r.UnpaidCount),
            UnpaidTotal = rows.Sum(r => r.UnpaidAmount)
        });
    }

    /// <summary>
    /// Receivings booked in before the payment columns existed carry an empty status; anything that is
    /// not PAID/PARTIAL reads as unpaid.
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
}
