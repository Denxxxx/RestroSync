using Microsoft.EntityFrameworkCore;
using RestroSync.Data;
using RestroSync.Models;

namespace RestroSync.Services;

/// <summary>
/// The single place that changes stock. It implements the receiving → batch →
/// FEFO → wastage → return workflow:
///
///   CREATE RECEIVING (draft, no stock effect)
///        ↓
///   CONFIRM RECEIVING  ── one transaction: inventory_batches + inventory_movements
///        ↓                + purchase_items.qty_received + purchase status
///   BATCH AVAILABLE
///        ↓
///   ORDER COMPLETED → FEFO consumption (movements, per-batch cost)
///
/// Guarantees: approving a purchase never touches stock; every stock change runs in
/// a database transaction; a batch's <c>QtyRemaining</c> can never go negative;
/// expired batches are never consumed; consumption is idempotent per order; and the
/// invariant Inventory = SUM(qty_remaining of eligible batches) always holds.
/// </summary>
public sealed class InventoryStockService
{
    private readonly AppDbContext _db;

    public InventoryStockService(AppDbContext db) => _db = db;

    // ------------------------------------------------------------------ contracts

    public sealed record ReceivingLineInput(int PurchaseItemId, int QtyReceived, decimal? UnitCost, string? SupplierLotNumber, DateTime? ExpDate);

    public sealed record ReturnLineInput(int PurchaseItemId, int Qty, decimal? UnitCost);

    /// <summary>Quantity drawn from one specific batch.</summary>
    public sealed record BatchDraw(int InvBatchId, string? BatchNumber, int Quantity, decimal UnitCost);

    public sealed record ReceivingResult(int ReceivingId, string ReceivingNumber, string Status, int LineCount);

    public sealed record ConfirmResult(int ReceivingId, string ReceivingNumber, int BatchCount, int TotalQty, string PurchaseStatus);

    public sealed record ConsumptionResult(int OrderId, int BatchCount, int TotalQuantity, decimal TotalCost, bool ShortageOverride);

    public sealed record ReturnResult(int ReturnId, string ReturnNumber, int TotalQty, decimal TotalAmount);

    /// <summary>Thrown when an order needs more of an ingredient than is available.</summary>
    public sealed class InsufficientInventoryException : InvalidOperationException
    {
        public InsufficientInventoryException(string ingredient, int required, int available)
            : base($"Cannot complete the order — \"{ingredient}\" needs {required} but only {available} is available (expired batches excluded). A manager can override the shortage.")
        {
            Ingredient = ingredient;
            Required = required;
            Available = available;
        }

        public string Ingredient { get; }
        public int Required { get; }
        public int Available { get; }
    }

    // ============================================================== RECEIVING

    /// <summary>
    /// Creates a DRAFT receiving document for a purchase. This records what the
    /// supplier delivered but has NO stock effect — stock is only created by
    /// <see cref="ConfirmReceivingAsync"/>.
    /// </summary>
    public async Task<ReceivingResult> CreateReceivingAsync(
        int restaurantId, int purchaseId, int userId, IReadOnlyList<ReceivingLineInput> lines, string? notes,
        string? supplierInvoiceNumber = null)
    {
        if (lines is null || lines.Count == 0)
        {
            throw new InvalidOperationException("Add at least one line to receive.");
        }

        if (lines.Any(l => l.QtyReceived <= 0))
        {
            throw new InvalidOperationException("Received quantities must be greater than zero.");
        }

        var purchase = await _db.Purchases
            .Include(p => p.Items)
            .FirstOrDefaultAsync(p => p.PurchaseId == purchaseId && p.RestaurantId == restaurantId)
            ?? throw new InvalidOperationException("Purchase order not found on this branch.");

        if (purchase.Status is not ("APPROVED" or "PARTIALLY_RECEIVED"))
        {
            throw new InvalidOperationException($"Only APPROVED purchases can be received. {purchase.PurchaseNumber} is \"{purchase.Status}\".");
        }

        var receiving = new Receiving
        {
            RestaurantId = restaurantId,
            PurchaseId = purchaseId,
            SupplierId = purchase.SupplierId,
            ReceivedByUserId = userId,
            ReceivingNumber = await NextNumberAsync(restaurantId, "RCV"),
            Status = "DRAFT",
            // Paperwork taken down at the door: the supplier's invoice reference, and the fact that
            // nothing has been paid for this delivery yet.
            SupplierInvoiceNumber = string.IsNullOrWhiteSpace(supplierInvoiceNumber)
                ? null
                : InputSanitizer.SanitizeText(supplierInvoiceNumber, 100),
            PaymentStatus = "UNPAID",
            Notes = string.IsNullOrWhiteSpace(notes) ? null : InputSanitizer.SanitizeText(notes, 500),
            CreatedAt = DateTime.UtcNow
        };
        _db.Receivings.Add(receiving);

        foreach (var line in lines)
        {
            var item = purchase.Items.FirstOrDefault(i => i.PurchaseItemId == line.PurchaseItemId)
                ?? throw new InvalidOperationException("A receiving line references a purchase line that does not belong to this purchase.");

            if (line.QtyReceived > item.QtyOutstanding)
            {
                throw new InvalidOperationException(
                    $"Cannot receive {line.QtyReceived} — only {item.QtyOutstanding} unit(s) outstanding on that purchase line.");
            }

            receiving.Items.Add(new ReceivingItem
            {
                PurchaseItemId = item.PurchaseItemId,
                InventoryId = item.InventoryId,
                RestaurantId = restaurantId,
                OrderedQty = item.Qty,
                QtyReceived = line.QtyReceived,
                UnitCost = line.UnitCost is >= 0 ? line.UnitCost!.Value : item.UnitCost,
                SupplierLotNumber = string.IsNullOrWhiteSpace(line.SupplierLotNumber)
                    ? null
                    : InputSanitizer.SanitizeText(line.SupplierLotNumber, 50),
                ExpDate = line.ExpDate?.Date,
                CreatedAt = DateTime.UtcNow
            });
        }

        await _db.SaveChangesAsync();
        return new ReceivingResult(receiving.ReceivingId, receiving.ReceivingNumber, receiving.Status, receiving.Items.Count);
    }

    /// <summary>
    /// CONFIRMS a draft receiving. In ONE transaction it creates an inventory batch
    /// per line, writes the RECEIVING movements, accrues qty_received and rolls the
    /// purchase status to PARTIALLY_RECEIVED / FULLY_RECEIVED. Any failure rolls the
    /// whole receiving back — no partial stock is ever created.
    /// </summary>
    public async Task<ConfirmResult> ConfirmReceivingAsync(int restaurantId, int receivingId, int userId)
    {
        await using var tx = await _db.Database.BeginTransactionAsync();

        var receiving = await _db.Receivings
            .Include(r => r.Items)
            .FirstOrDefaultAsync(r => r.ReceivingId == receivingId && r.RestaurantId == restaurantId)
            ?? throw new InvalidOperationException("Receiving not found on this branch.");

        if (receiving.Status != "DRAFT")
        {
            throw new InvalidOperationException($"This receiving is already {receiving.Status}.");
        }

        var purchase = await _db.Purchases
            .Include(p => p.Items)
            .FirstOrDefaultAsync(p => p.PurchaseId == receiving.PurchaseId)
            ?? throw new InvalidOperationException("Purchase order not found.");

        var now = DateTime.UtcNow;
        var seq = await NextBatchSequenceAsync(restaurantId, now);
        var batchCount = 0;
        var totalQty = 0;

        foreach (var item in receiving.Items)
        {
            var purchaseItem = purchase.Items.FirstOrDefault(i => i.PurchaseItemId == item.PurchaseItemId)
                ?? throw new InvalidOperationException("Receiving line no longer maps to a purchase line.");

            var outstanding = Math.Max(0, purchaseItem.Qty - purchaseItem.QtyReceived);
            if (item.QtyReceived <= 0)
            {
                continue;
            }

            if (item.QtyReceived > outstanding)
            {
                throw new InvalidOperationException(
                    $"Cannot receive {item.QtyReceived} — only {outstanding} unit(s) outstanding on {purchase.PurchaseNumber}.");
            }

            var batch = new InventoryBatch
            {
                RestaurantId = restaurantId,
                InventoryId = item.InventoryId,
                PurchaseId = purchase.PurchaseId,
                PurchaseItemId = purchaseItem.PurchaseItemId,
                ReceivingId = receiving.ReceivingId,
                ReceivingItemId = item.ReceivingItemId,
                BatchNumber = $"BATCH-{now:yyyyMMdd}-{seq++:D4}",
                SupplierLotNumber = item.SupplierLotNumber,
                QtyReceived = item.QtyReceived,
                QtyRemaining = item.QtyReceived,
                UnitCost = item.UnitCost,
                ExpDate = item.ExpDate,
                ReceivedAt = now,
                Status = item.ExpDate.HasValue && item.ExpDate.Value.Date < now.Date ? "EXPIRED" : "AVAILABLE",
                CreatedAt = now
            };
            _db.InventoryBatches.Add(batch);
            await _db.SaveChangesAsync();

            _db.InventoryMovements.Add(new InventoryMovement
            {
                RestaurantId = restaurantId,
                InventoryId = item.InventoryId,
                InvBatchId = batch.InvBatchId,
                PurchaseId = purchase.PurchaseId,
                ReceivingId = receiving.ReceivingId,
                MovementType = "RECEIVING",
                QuantityChange = item.QtyReceived,
                UnitCost = item.UnitCost,
                TotalCost = item.QtyReceived * item.UnitCost,
                Reason = item.SupplierLotNumber is null ? "Goods received" : $"Goods received · supplier lot {item.SupplierLotNumber}",
                UserId = userId,
                CreatedAt = now
            });

            purchaseItem.QtyReceived += item.QtyReceived;
            batchCount++;
            totalQty += item.QtyReceived;
        }

        var fullyReceived = purchase.Items.All(i => i.QtyReceived >= i.Qty);
        purchase.Status = fullyReceived ? "FULLY_RECEIVED" : "PARTIALLY_RECEIVED";
        purchase.ReceivedAt = fullyReceived ? now : null;
        purchase.UpdatedAt = now;

        receiving.Status = "CONFIRMED";
        receiving.ConfirmedAt = now;

        await TouchInventoryAsync(restaurantId, receiving.Items.Select(i => i.InventoryId));
        await _db.SaveChangesAsync();
        await tx.CommitAsync();

        return new ConfirmResult(receiving.ReceivingId, receiving.ReceivingNumber, batchCount, totalQty, purchase.Status);
    }

    /// <summary>Cancels a draft receiving (no stock was ever created for it).</summary>
    public async Task CancelReceivingAsync(int restaurantId, int receivingId)
    {
        var receiving = await _db.Receivings
            .FirstOrDefaultAsync(r => r.ReceivingId == receivingId && r.RestaurantId == restaurantId)
            ?? throw new InvalidOperationException("Receiving not found on this branch.");

        if (receiving.Status != "DRAFT")
        {
            throw new InvalidOperationException("Only a draft receiving can be cancelled.");
        }

        receiving.Status = "CANCELLED";
        await _db.SaveChangesAsync();
    }

    /// <summary>The value of a goods receipt: the sum of its lines at the price actually paid.</summary>
    public async Task<decimal> GetReceivingTotalAsync(int restaurantId, int receivingId)
    {
        var lines = await _db.ReceivingItems
            .AsNoTracking()
            .Where(i => i.ReceivingId == receivingId && i.RestaurantId == restaurantId)
            .Select(i => new { i.QtyReceived, i.UnitCost })
            .ToListAsync();

        return lines.Sum(l => l.QtyReceived * l.UnitCost);
    }

    /// <summary>
    /// Records the supplier paperwork for a goods receipt: their invoice reference and how far the
    /// delivery has been settled (UNPAID / PARTIAL / PAID). This is bookkeeping only — no batch,
    /// movement or stock quantity is touched, so it can be changed at any time without rewriting
    /// inventory history.
    /// </summary>
    public async Task<decimal> SetReceivingPaymentAsync(
        int restaurantId, int receivingId, string paymentStatus, string? supplierInvoiceNumber, decimal amountPaid)
    {
        var status = (paymentStatus ?? string.Empty).Trim().ToUpperInvariant();
        if (status is not ("UNPAID" or "PARTIAL" or "PAID"))
        {
            throw new InvalidOperationException("Payment status must be Unpaid, Partially paid or Paid.");
        }

        var receiving = await _db.Receivings
            .Include(r => r.Items)
            .FirstOrDefaultAsync(r => r.ReceivingId == receivingId && r.RestaurantId == restaurantId)
            ?? throw new InvalidOperationException("Receiving not found on this branch.");

        if (receiving.Status != "CONFIRMED")
        {
            throw new InvalidOperationException("Only a confirmed goods receipt can be settled.");
        }

        var total = receiving.Items.Sum(i => i.QtyReceived * i.UnitCost);
        var now = DateTime.UtcNow;

        receiving.SupplierInvoiceNumber = string.IsNullOrWhiteSpace(supplierInvoiceNumber)
            ? null
            : InputSanitizer.SanitizeText(supplierInvoiceNumber, 100);

        switch (status)
        {
            case "PAID":
                receiving.PaymentStatus = "PAID";
                receiving.AmountPaid = total;
                receiving.PaidAt = now;
                break;

            case "PARTIAL":
                // Never let the paid amount drift outside 0..total.
                receiving.AmountPaid = Math.Clamp(amountPaid, 0m, total);
                receiving.PaymentStatus = receiving.AmountPaid >= total && total > 0 ? "PAID" : "PARTIAL";
                receiving.PaidAt = receiving.PaymentStatus == "PAID" ? now : null;
                break;

            default:
                receiving.PaymentStatus = "UNPAID";
                receiving.AmountPaid = 0m;
                receiving.PaidAt = null;
                break;
        }

        await _db.SaveChangesAsync();
        return total;
    }

    // ============================================================ CONSUMPTION

    /// <summary>True when this order has already been consumed (completion was run before).</summary>
    public Task<bool> HasConsumedAsync(int orderId) =>
        _db.InventoryMovements.AnyAsync(m => m.OrderId == orderId && m.MovementType == "CONSUMPTION");

    /// <summary>
    /// Consumes every ingredient required by a completed order, FEFO, and records a
    /// CONSUMPTION movement per batch with the batch's own unit cost, so the actual
    /// food cost of the order can be derived. Idempotent per order. If stock is short
    /// it throws unless <paramref name="allowShortageOverride"/> is set (authorized
    /// manager override) — in which case what is available is consumed, a SHORTAGE
    /// note is recorded, and no batch is ever driven below zero.
    /// </summary>
    public async Task<ConsumptionResult> ConsumeOrderAsync(
        int restaurantId, int orderId, int? userId = null, bool allowShortageOverride = false)
    {
        await using var tx = await _db.Database.BeginTransactionAsync();

        // Idempotency: an order that already has consumption movements is not deducted again.
        if (await _db.InventoryMovements.AnyAsync(m => m.OrderId == orderId && m.MovementType == "CONSUMPTION"))
        {
            var existing = await _db.InventoryMovements
                .Where(m => m.OrderId == orderId && m.MovementType == "CONSUMPTION")
                .ToListAsync();

            await tx.CommitAsync();
            return new ConsumptionResult(orderId, existing.Count, -existing.Sum(m => m.QuantityChange),
                existing.Sum(m => m.TotalCost), false);
        }

        var order = await _db.Orders
            .Include(o => o.Items)
            .FirstOrDefaultAsync(o => o.OrderId == orderId && o.RestaurantId == restaurantId)
            ?? throw new InvalidOperationException("Order not found on this branch.");

        if (order.Items.Count == 0)
        {
            await tx.CommitAsync();
            return new ConsumptionResult(orderId, 0, 0, 0m, false);
        }

        var menuItemIds = order.Items.Select(i => i.MenuItemId).Distinct().ToList();
        var recipe = await _db.MenuIngredients
            .Where(mi => mi.RestaurantId == restaurantId && menuItemIds.Contains(mi.MenuItemId))
            .Select(mi => new { mi.MenuItemId, mi.InventoryId, mi.QtyReq })
            .ToListAsync();

        var requirements = new List<(int OrderItemId, int MenuItemId, int InventoryId, int Qty)>();
        foreach (var item in order.Items)
        {
            foreach (var line in recipe.Where(r => r.MenuItemId == item.MenuItemId))
            {
                if (line.QtyReq <= 0)
                {
                    continue;
                }

                requirements.Add((item.OrderItemId, item.MenuItemId, line.InventoryId, line.QtyReq * item.Qty));
            }
        }

        if (requirements.Count == 0)
        {
            await tx.CommitAsync();
            return new ConsumptionResult(orderId, 0, 0, 0m, false);
        }

        var inventoryIds = requirements.Select(r => r.InventoryId).Distinct().ToList();
        var inventoryNames = await _db.InventoryItems
            .Where(i => inventoryIds.Contains(i.InventoryId))
            .ToDictionaryAsync(i => i.InventoryId, i => i.InventoryName);

        var today = DateTime.UtcNow.Date;
        var now = DateTime.UtcNow;

        // Lock the eligible batches for the ingredients this order needs.
        var batchesByInventory = new Dictionary<int, List<InventoryBatch>>();
        foreach (var inventoryId in inventoryIds)
        {
            batchesByInventory[inventoryId] = await LockEligibleBatchesAsync(restaurantId, inventoryId, today);
        }

        // Validate the TOTAL requirement per ingredient (order lines can share one).
        foreach (var group in requirements.GroupBy(r => r.InventoryId))
        {
            var required = group.Sum(r => r.Qty);
            var available = batchesByInventory[group.Key].Sum(b => b.QtyRemaining);
            if (available < required && !allowShortageOverride)
            {
                var name = inventoryNames.TryGetValue(group.Key, out var n) ? n : $"inventory #{group.Key}";
                throw new InsufficientInventoryException(name, required, available);
            }
        }

        var batchCount = 0;
        var totalQuantity = 0;
        var totalCost = 0m;
        var shortage = false;

        foreach (var requirement in requirements)
        {
            var batches = batchesByInventory[requirement.InventoryId];
            var remaining = requirement.Qty;

            foreach (var batch in batches)
            {
                if (remaining == 0)
                {
                    break;
                }

                var take = Math.Min(batch.QtyRemaining, remaining);
                if (take <= 0)
                {
                    continue;
                }

                batch.QtyRemaining -= take;
                ApplyBatchStatus(batch, today);
                remaining -= take;

                var cost = take * batch.UnitCost;
                _db.InventoryMovements.Add(new InventoryMovement
                {
                    RestaurantId = restaurantId,
                    InventoryId = requirement.InventoryId,
                    InvBatchId = batch.InvBatchId,
                    OrderId = order.OrderId,
                    OrderItemId = requirement.OrderItemId,
                    MenuItemId = requirement.MenuItemId,
                    MovementType = "CONSUMPTION",
                    QuantityChange = -take,
                    UnitCost = batch.UnitCost,
                    TotalCost = cost,
                    Reason = $"Order {order.OrderNumber}",
                    UserId = userId,
                    CreatedAt = now
                });

                batchCount++;
                totalQuantity += take;
                totalCost += cost;
            }

            if (remaining > 0)
            {
                // Authorized override: record the unmet quantity, never negative stock.
                shortage = true;
                _db.InventoryMovements.Add(new InventoryMovement
                {
                    RestaurantId = restaurantId,
                    InventoryId = requirement.InventoryId,
                    OrderId = order.OrderId,
                    OrderItemId = requirement.OrderItemId,
                    MenuItemId = requirement.MenuItemId,
                    MovementType = "SHORTAGE",
                    QuantityChange = 0,
                    UnitCost = 0m,
                    TotalCost = 0m,
                    Reason = $"Inventory shortage override: {remaining} unit(s) of \"{(inventoryNames.TryGetValue(requirement.InventoryId, out var nm) ? nm : requirement.InventoryId.ToString())}\" not available",
                    UserId = userId,
                    CreatedAt = now
                });
            }
        }

        await TouchInventoryAsync(restaurantId, inventoryIds);
        await _db.SaveChangesAsync();
        await tx.CommitAsync();

        return new ConsumptionResult(order.OrderId, batchCount, totalQuantity, totalCost, shortage);
    }

    // ======================================================= WASTAGE/ADJUSTMENT

    /// <summary>
    /// Opens a manual/opening batch for stock that did not arrive through a purchase
    /// (opening stock, manual stock-in). Generates an internal batch number and writes
    /// a matching positive ADJUSTMENT movement.
    /// </summary>
    public async Task<InventoryBatch> AddManualBatchAsync(
        int restaurantId, int inventoryId, int qty, decimal unitCost,
        string? supplierLot, DateTime? expDate, int userId, string reason = "Opening stock")
    {
        if (qty <= 0)
        {
            throw new InvalidOperationException("Quantity must be greater than zero.");
        }

        await using var tx = await _db.Database.BeginTransactionAsync();

        var item = await _db.InventoryItems
            .FirstOrDefaultAsync(i => i.InventoryId == inventoryId && i.RestaurantId == restaurantId)
            ?? throw new InvalidOperationException("Inventory item not found on this branch.");

        var now = DateTime.UtcNow;
        var seq = await NextBatchSequenceAsync(restaurantId, now);
        var lot = string.IsNullOrWhiteSpace(supplierLot) ? null : InputSanitizer.SanitizeText(supplierLot, 50);

        var batch = new InventoryBatch
        {
            RestaurantId = restaurantId,
            InventoryId = inventoryId,
            BatchNumber = $"BATCH-{now:yyyyMMdd}-{seq:D4}",
            SupplierLotNumber = lot,
            QtyReceived = qty,
            QtyRemaining = qty,
            UnitCost = unitCost,
            ExpDate = expDate?.Date,
            ReceivedAt = now,
            Status = expDate.HasValue && expDate.Value.Date < now.Date ? "EXPIRED" : "AVAILABLE",
            CreatedAt = now
        };
        _db.InventoryBatches.Add(batch);
        await _db.SaveChangesAsync();

        _db.InventoryMovements.Add(new InventoryMovement
        {
            RestaurantId = restaurantId,
            InventoryId = inventoryId,
            InvBatchId = batch.InvBatchId,
            MovementType = "ADJUSTMENT",
            QuantityChange = qty,
            UnitCost = unitCost,
            TotalCost = qty * unitCost,
            Reason = reason,
            UserId = userId,
            CreatedAt = now
        });

        item.UpdatedAt = now;
        await _db.SaveChangesAsync();
        await tx.CommitAsync();

        return batch;
    }

    /// <summary>
    /// Records a batch-level wastage/adjustment. <paramref name="movementType"/> is
    /// WASTAGE or ADJUSTMENT and <paramref name="reason"/> e.g. EXPIRED / SPOILED /
    /// DAMAGED / DROPPED / PREP_WASTE / STOCK_COUNT. <paramref name="quantityChange"/>
    /// is signed; a batch can never be driven below zero.
    /// </summary>
    public async Task AdjustBatchAsync(
        int restaurantId, int inventoryId, int? invBatchId, int quantityChange,
        string movementType, string reason, int userId)
    {
        if (quantityChange == 0)
        {
            throw new InvalidOperationException("Enter a non-zero quantity to adjust.");
        }

        await using var tx = await _db.Database.BeginTransactionAsync();

        var item = await _db.InventoryItems
            .FirstOrDefaultAsync(i => i.InventoryId == inventoryId && i.RestaurantId == restaurantId)
            ?? throw new InvalidOperationException("Inventory item not found on this branch.");

        var now = DateTime.UtcNow;
        var today = now.Date;

        if (invBatchId is int batchId)
        {
            var batch = await _db.InventoryBatches
                .FirstOrDefaultAsync(b => b.InvBatchId == batchId && b.RestaurantId == restaurantId && b.InventoryId == inventoryId)
                ?? throw new InvalidOperationException("Batch not found for this inventory item.");

            if (batch.QtyRemaining + quantityChange < 0)
            {
                throw new InvalidOperationException($"Adjustment would make the batch negative (only {batch.QtyRemaining} remaining).");
            }

            batch.QtyRemaining += quantityChange;
            ApplyBatchStatus(batch, today);

            _db.InventoryMovements.Add(new InventoryMovement
            {
                RestaurantId = restaurantId,
                InventoryId = inventoryId,
                InvBatchId = batch.InvBatchId,
                MovementType = movementType,
                QuantityChange = quantityChange,
                UnitCost = batch.UnitCost,
                TotalCost = quantityChange * batch.UnitCost,
                Reason = reason,
                UserId = userId,
                CreatedAt = now
            });
        }
        else
        {
            if (quantityChange >= 0)
            {
                throw new InvalidOperationException("Select a batch when adjusting stock upward.");
            }

            // Draw FEFO across the item's batches (never below zero).
            var batches = await LoadFefoBatchesAsync(restaurantId, inventoryId, today);
            var available = batches.Sum(b => b.QtyRemaining);
            if (available < -quantityChange)
            {
                throw new InvalidOperationException($"Not enough stock: {available} available, {-quantityChange} requested.");
            }

            var remaining = -quantityChange;
            foreach (var batch in batches)
            {
                if (remaining == 0)
                {
                    break;
                }

                var take = Math.Min(batch.QtyRemaining, remaining);
                if (take <= 0)
                {
                    continue;
                }

                batch.QtyRemaining -= take;
                ApplyBatchStatus(batch, today);
                remaining -= take;

                _db.InventoryMovements.Add(new InventoryMovement
                {
                    RestaurantId = restaurantId,
                    InventoryId = inventoryId,
                    InvBatchId = batch.InvBatchId,
                    MovementType = movementType,
                    QuantityChange = -take,
                    UnitCost = batch.UnitCost,
                    TotalCost = -take * batch.UnitCost,
                    Reason = reason,
                    UserId = userId,
                    CreatedAt = now
                });
            }
        }

        item.UpdatedAt = now;
        await _db.SaveChangesAsync();
        await tx.CommitAsync();
    }

    // ================================================================= RETURNS

    /// <summary>
    /// Returns received goods to the supplier: decreases the batch (and therefore
    /// stock), records the return + RETURN movements, and never returns more than
    /// what remains returnable. The original receiving is untouched.
    /// </summary>
    public async Task<ReturnResult> CreatePurchaseReturnAsync(
        int restaurantId, int purchaseId, int userId, IReadOnlyList<ReturnLineInput> lines, string? reason)
    {
        if (lines is null || lines.Count == 0)
        {
            throw new InvalidOperationException("Add at least one line to return.");
        }

        await using var tx = await _db.Database.BeginTransactionAsync();

        var purchase = await _db.Purchases
            .Include(p => p.Items)
            .FirstOrDefaultAsync(p => p.PurchaseId == purchaseId && p.RestaurantId == restaurantId)
            ?? throw new InvalidOperationException("Purchase order not found on this branch.");

        if (purchase.Status is "DRAFT" or "PENDING_APPROVAL" or "APPROVED" or "CANCELLED")
        {
            throw new InvalidOperationException("Only received purchase orders can be returned.");
        }

        var now = DateTime.UtcNow;
        var today = now.Date;
        var ret = new PurchaseReturn
        {
            RestaurantId = restaurantId,
            PurchaseId = purchaseId,
            SupplierId = purchase.SupplierId,
            UserId = userId,
            ReturnNumber = await NextNumberAsync(restaurantId, "RET"),
            Reason = string.IsNullOrWhiteSpace(reason) ? null : InputSanitizer.SanitizeText(reason, 300),
            Status = "POSTED",
            CreatedAt = now
        };
        _db.PurchaseReturns.Add(ret);
        await _db.SaveChangesAsync();

        var totalQty = 0;
        var totalAmount = 0m;

        foreach (var line in lines)
        {
            if (line.Qty <= 0)
            {
                continue;
            }

            var item = purchase.Items.FirstOrDefault(i => i.PurchaseItemId == line.PurchaseItemId)
                ?? throw new InvalidOperationException("A return line references a purchase line that does not belong to this purchase.");

            var returnable = item.QtyReceived - item.QtyReturned;
            if (line.Qty > returnable)
            {
                throw new InvalidOperationException($"Cannot return {line.Qty} — only {Math.Max(0, returnable)} unit(s) still returnable.");
            }

            var unitCost = line.UnitCost is >= 0 ? line.UnitCost!.Value : item.UnitCost;

            // Prefer batches from this purchase line, FEFO; otherwise any batch of the item.
            var batches = await _db.InventoryBatches
                .Where(b => b.RestaurantId == restaurantId && b.InventoryId == item.InventoryId
                            && b.PurchaseItemId == item.PurchaseItemId && b.QtyRemaining > 0)
                .OrderBy(b => b.ExpDate == null).ThenBy(b => b.ExpDate).ThenBy(b => b.CreatedAt).ThenBy(b => b.InvBatchId)
                .ToListAsync();

            if (batches.Sum(b => b.QtyRemaining) < line.Qty)
            {
                batches = await LoadFefoBatchesAsync(restaurantId, item.InventoryId, today);
            }

            var remaining = line.Qty;
            int? firstBatchId = null;
            foreach (var batch in batches)
            {
                if (remaining == 0)
                {
                    break;
                }

                var take = Math.Min(batch.QtyRemaining, remaining);
                if (take <= 0)
                {
                    continue;
                }

                batch.QtyRemaining -= take;
                ApplyBatchStatus(batch, today);
                remaining -= take;
                firstBatchId ??= batch.InvBatchId;

                _db.InventoryMovements.Add(new InventoryMovement
                {
                    RestaurantId = restaurantId,
                    InventoryId = item.InventoryId,
                    InvBatchId = batch.InvBatchId,
                    PurchaseId = purchaseId,
                    MovementType = "RETURN",
                    QuantityChange = -take,
                    UnitCost = batch.UnitCost,
                    TotalCost = -take * batch.UnitCost,
                    Reason = string.IsNullOrWhiteSpace(ret.Reason) ? "Supplier return" : ret.Reason!,
                    UserId = userId,
                    CreatedAt = now
                });
            }

            if (remaining > 0)
            {
                throw new InvalidOperationException("Not enough batch stock remaining to complete the return.");
            }

            _db.PurchaseReturnItems.Add(new PurchaseReturnItem
            {
                ReturnId = ret.ReturnId,
                PurchaseItemId = item.PurchaseItemId,
                InventoryId = item.InventoryId,
                RestaurantId = restaurantId,
                InvBatchId = firstBatchId,
                Qty = line.Qty,
                UnitCost = unitCost,
                Subtotal = line.Qty * unitCost,
                CreatedAt = now
            });

            item.QtyReturned += line.Qty;
            totalQty += line.Qty;
            totalAmount += line.Qty * unitCost;
        }

        if (totalQty == 0)
        {
            throw new InvalidOperationException("Add at least one line with a quantity to return.");
        }

        ret.TotalAmount = totalAmount;
        await TouchInventoryAsync(restaurantId, purchase.Items.Select(i => i.InventoryId));

        await _db.SaveChangesAsync();
        await tx.CommitAsync();

        return new ReturnResult(ret.ReturnId, ret.ReturnNumber, totalQty, totalAmount);
    }

    // ============================================================ READ/MAINTENANCE

    /// <summary>
    /// On-hand stock = SUM(qty_remaining) of the item's AVAILABLE, non-expired batches.
    /// This is the invariant the UI and ordering logic rely on.
    /// </summary>
    public async Task<int> GetAvailableQtyAsync(int restaurantId, int inventoryId)
    {
        var today = DateTime.UtcNow.Date;
        return await _db.InventoryBatches
            .Where(b => b.RestaurantId == restaurantId && b.InventoryId == inventoryId
                        && b.QtyRemaining > 0
                        && (b.ExpDate == null || b.ExpDate >= today))
            .SumAsync(b => (int?)b.QtyRemaining) ?? 0;
    }

    /// <summary>
    /// Makes the stored batch status reflect reality (AVAILABLE → EXPIRED / DEPLETED).
    /// Expiry is also enforced dynamically at consumption time, so this is a
    /// housekeeping/visibility pass rather than the only guard.
    /// </summary>
    public async Task<int> RefreshBatchStatusesAsync(int restaurantId)
    {
        var today = DateTime.UtcNow.Date;
        var batches = await _db.InventoryBatches
            .Where(b => b.RestaurantId == restaurantId && b.Status != "RETURNED")
            .ToListAsync();

        var changed = 0;
        foreach (var batch in batches)
        {
            var before = batch.Status;
            ApplyBatchStatus(batch, today);
            if (before != batch.Status)
            {
                changed++;
            }
        }

        if (changed > 0)
        {
            await _db.SaveChangesAsync();
        }

        return changed;
    }

    // ------------------------------------------------------------------ internals

    private static void ApplyBatchStatus(InventoryBatch batch, DateTime today)
    {
        batch.Status = batch.QtyRemaining <= 0
            ? "DEPLETED"
            : batch.ExpDate.HasValue && batch.ExpDate.Value.Date < today ? "EXPIRED" : "AVAILABLE";
    }

    /// <summary>
    /// Locks the batches eligible for normal consumption, FEFO: unexpired, still holding
    /// stock, earliest expiry first, undated last, then oldest-created. FOR UPDATE holds
    /// the rows for the transaction so concurrent orders cannot over-draw a batch.
    /// </summary>
    private Task<List<InventoryBatch>> LockEligibleBatchesAsync(int restaurantId, int inventoryId, DateTime today)
    {
        return _db.InventoryBatches
            .FromSqlInterpolated($@"
SELECT *
FROM inventory_batches
WHERE RestaurantId = {restaurantId}
  AND InventoryId = {inventoryId}
  AND QtyRemaining > 0
  AND (ExpDate IS NULL OR ExpDate >= {today})
ORDER BY (ExpDate IS NULL), ExpDate, CreatedAt, InvBatchId
FOR UPDATE")
            .ToListAsync();
    }

    private Task<List<InventoryBatch>> LoadFefoBatchesAsync(int restaurantId, int inventoryId, DateTime today)
    {
        return _db.InventoryBatches
            .Where(b => b.RestaurantId == restaurantId && b.InventoryId == inventoryId
                        && b.QtyRemaining > 0
                        && (b.ExpDate == null || b.ExpDate >= today))
            .OrderBy(b => b.ExpDate == null).ThenBy(b => b.ExpDate).ThenBy(b => b.CreatedAt).ThenBy(b => b.InvBatchId)
            .ToListAsync();
    }

    private async Task TouchInventoryAsync(int restaurantId, IEnumerable<int> inventoryIds)
    {
        var ids = inventoryIds.Distinct().ToList();
        if (ids.Count == 0)
        {
            return;
        }

        var now = DateTime.UtcNow;
        var items = await _db.InventoryItems
            .Where(i => i.RestaurantId == restaurantId && ids.Contains(i.InventoryId))
            .ToListAsync();

        foreach (var item in items)
        {
            item.UpdatedAt = now;
        }
    }

    private async Task<string> NextNumberAsync(int restaurantId, string prefix)
    {
        var numbers = prefix == "RCV"
            ? await _db.Receivings.Where(r => r.RestaurantId == restaurantId).Select(r => r.ReceivingNumber).ToListAsync()
            : await _db.PurchaseReturns.Where(r => r.RestaurantId == restaurantId).Select(r => r.ReturnNumber).ToListAsync();

        return $"{prefix}-{NextSequence(numbers):D4}";
    }

    private async Task<int> NextBatchSequenceAsync(int restaurantId, DateTime day)
    {
        var prefix = $"BATCH-{day:yyyyMMdd}-";
        var numbers = await _db.InventoryBatches
            .Where(b => b.RestaurantId == restaurantId && b.BatchNumber != null && b.BatchNumber.StartsWith(prefix))
            .Select(b => b.BatchNumber!)
            .ToListAsync();

        var max = 0;
        foreach (var number in numbers)
        {
            var suffix = number[prefix.Length..];
            if (int.TryParse(suffix, out var value) && value > max)
            {
                max = value;
            }
        }

        return max + 1;
    }

    private static int NextSequence(IEnumerable<string> numbers)
    {
        var max = 0;
        foreach (var number in numbers)
        {
            if (string.IsNullOrWhiteSpace(number))
            {
                continue;
            }

            var digits = new string(number.Where(char.IsDigit).ToArray());
            if (int.TryParse(digits, out var value) && value > max)
            {
                max = value;
            }
        }

        return max + 1;
    }
}
