namespace RestroSync.Models.ViewModels;

// =================================================== Staff → Manage stock
//
// The stock room's workspace: the same numbers the manager sees (on-hand is the sum of
// AVAILABLE, non-expired batches — never a stored number), plus the two things the store
// room actually does all day: take deliveries in, and write stock off.

/// <summary>One batch of an inventory item, shown in the stock detail panel.</summary>
public class StaffStockBatchRow
{
    public int InvBatchId { get; set; }
    public string? BatchNumber { get; set; }
    public string? SupplierLotNumber { get; set; }

    /// <summary>AVAILABLE | EXPIRED | DEPLETED (recomputed for display from qty + expiry).</summary>
    public string Status { get; set; } = "AVAILABLE";

    public int QtyReceived { get; set; }
    public int QtyRemaining { get; set; }
    public decimal UnitCost { get; set; }
    public DateTime? ExpDate { get; set; }

    /// <summary>Purchase number the batch arrived on, or "Manual" when it was added by hand.</summary>
    public string? Source { get; set; }

    public bool IsExpired { get; set; }
    public bool IsExpiringSoon { get; set; }
}

/// <summary>An inventory item row on the stock table.</summary>
public class StaffStockItemRow
{
    public int InventoryId { get; set; }
    public string InventoryName { get; set; } = string.Empty;
    public string UnitType { get; set; } = "pc";
    public int ReorderLvl { get; set; }
    public string Status { get; set; } = "Active";

    /// <summary>On-hand = sum of AVAILABLE, non-expired batches.</summary>
    public int Stock { get; set; }

    /// <summary>Out of stock | Low stock | Expiring | In stock.</summary>
    public string Level { get; set; } = "In stock";

    public int MenuUsageCount { get; set; }
    public DateTime UpdatedAt { get; set; }
    public List<StaffStockBatchRow> Batches { get; set; } = new();
}

/// <summary>A line of the stock movement ledger.</summary>
public class StaffStockMovementRow
{
    public int MovementId { get; set; }
    public string InventoryName { get; set; } = string.Empty;
    public string? BatchNumber { get; set; }
    public string MovementType { get; set; } = string.Empty;
    public int QuantityChange { get; set; }
    public decimal TotalCost { get; set; }
    public string? Reason { get; set; }
    public string? OrderNumber { get; set; }
    public string? UserName { get; set; }
    public DateTime CreatedAt { get; set; }
}

/// <summary>A purchase line the store room can book in against.</summary>
public class StaffReceivableLineRow
{
    public int PurchaseItemId { get; set; }
    public string InventoryName { get; set; } = string.Empty;
    public string UnitType { get; set; } = "pc";
    public int Qty { get; set; }
    public int QtyOutstanding { get; set; }
    public decimal UnitCost { get; set; }
}

/// <summary>An approved purchase order with something still outstanding.</summary>
public class StaffReceivableRow
{
    public int PurchaseId { get; set; }
    public string PurchaseNumber { get; set; } = string.Empty;
    public int SupplierId { get; set; }
    public string SupplierName { get; set; } = string.Empty;
    public string Status { get; set; } = "APPROVED";
    public DateTime? ApprovedAt { get; set; }
    public decimal TotalAmount { get; set; }
    public int OutstandingCount { get; set; }
    public List<StaffReceivableLineRow> Lines { get; set; } = new();
}

/// <summary>A purchase line that still has goods returnable to the supplier.</summary>
public class StaffReturnableLineRow
{
    public int PurchaseItemId { get; set; }
    public string InventoryName { get; set; } = string.Empty;
    public string UnitType { get; set; } = "pc";
    public int QtyReceived { get; set; }
    public int QtyReturned { get; set; }
    public int Returnable { get; set; }
}

/// <summary>A received purchase order that can be returned against.</summary>
public class StaffReturnableRow
{
    public int PurchaseId { get; set; }
    public string PurchaseNumber { get; set; } = string.Empty;
    public string SupplierName { get; set; } = string.Empty;
    public string Status { get; set; } = "FULLY_RECEIVED";
    public DateTime? ReceivedAt { get; set; }
    public List<StaffReturnableLineRow> Lines { get; set; } = new();
}

public class StaffInventoryViewModel
{
    public Restaurant Restaurant { get; set; } = null!;

    public List<StaffStockItemRow> Items { get; set; } = new();

    /// <summary>The newest 100 movements for the branch.</summary>
    public List<StaffStockMovementRow> Movements { get; set; } = new();

    public string[] UnitTypes { get; set; } = { "pc", "kg", "g", "L", "mL", "pack", "bottle", "can", "sack" };

    public string[] WastageReasons { get; set; } = { "EXPIRED", "SPOILED", "DAMAGED", "DROPPED", "PREP_WASTE" };
}

// ============================================== Staff → Deliveries & suppliers

/// <summary>A goods receipt (a delivery that was booked in) as listed in the history.</summary>
public class StaffReceivingRow
{
    public int ReceivingId { get; set; }
    public string ReceivingNumber { get; set; } = string.Empty;
    public int PurchaseId { get; set; }
    public string PurchaseNumber { get; set; } = string.Empty;
    public int SupplierId { get; set; }
    public string SupplierName { get; set; } = string.Empty;
    public string Status { get; set; } = "CONFIRMED";
    public DateTime CreatedAt { get; set; }
    public DateTime? ConfirmedAt { get; set; }
    public int LineCount { get; set; }
    public int TotalQty { get; set; }
    public decimal TotalAmount { get; set; }

    /// <summary>The supplier's own invoice / reference number for this delivery.</summary>
    public string? SupplierInvoiceNumber { get; set; }

    /// <summary>UNPAID | PARTIAL | PAID.</summary>
    public string PaymentStatus { get; set; } = "UNPAID";

    public decimal AmountPaid { get; set; }
    public string ReceivedBy { get; set; } = string.Empty;
    public string? Notes { get; set; }
}

/// <summary>One line of a goods-receipt document.</summary>
public class StaffReceivingLineRow
{
    public string InventoryName { get; set; } = string.Empty;
    public string UnitType { get; set; } = "pc";
    public int QtyReceived { get; set; }
    public decimal UnitCost { get; set; }
    public string? SupplierLotNumber { get; set; }
    public DateTime? ExpDate { get; set; }

    /// <summary>Quantity × unit price — what the line is worth.</summary>
    public decimal Amount => QtyReceived * UnitCost;
}

/// <summary>
/// The goods-receipt document (the "supplier transaction record"): who delivered what, against
/// which purchase order, at what price, recorded by whom, and whether it has been paid.
/// </summary>
public class StaffGoodsReceiptViewModel
{
    public Restaurant Restaurant { get; set; } = null!;
    public StaffReceivingRow Receiving { get; set; } = new();
    public List<StaffReceivingLineRow> Lines { get; set; } = new();
    public decimal Total { get; set; }

    public string ReceivedByName { get; set; } = string.Empty;
    public string? SupplierContact { get; set; }
    public string? SupplierPhone { get; set; }

    /// <summary>The printed note that keeps this out of "official document" territory.</summary>
    public string DocumentNote { get; set; } = "This is not an official receipt — it records the goods received against the purchase order.";
}

/// <summary>One delivery received (or returned) from a supplier, for that supplier's ledger.</summary>
public class StaffSupplierTransactionRow
{
    public int ReceivingId { get; set; }
    public string DocumentNumber { get; set; } = string.Empty;
    public string PurchaseNumber { get; set; } = string.Empty;
    public DateTime Date { get; set; }
    public int TotalQty { get; set; }
    public decimal TotalAmount { get; set; }
    public string PaymentStatus { get; set; } = "UNPAID";
    public string? SupplierInvoiceNumber { get; set; }
    public string ReceivedBy { get; set; } = string.Empty;

    /// <summary>True for a supplier return, which is money going the other way.</summary>
    public bool IsReturn { get; set; }
}

/// <summary>A supplier of this branch plus its delivery history.</summary>
public class StaffSupplierRow
{
    public int SupplierId { get; set; }
    public string SupplierName { get; set; } = string.Empty;
    public string? ContactPerson { get; set; }
    public string? PhoneNumber { get; set; }
    public string Status { get; set; } = "Active";

    public int DeliveryCount { get; set; }
    public decimal TotalReceived { get; set; }

    /// <summary>Value of deliveries of this supplier that are not settled yet.</summary>
    public decimal UnpaidAmount { get; set; }

    public int UnpaidCount { get; set; }
    public DateTime? LastDeliveryAt { get; set; }
    public List<StaffSupplierTransactionRow> Transactions { get; set; } = new();
}

public class StaffSuppliersViewModel
{
    public Restaurant Restaurant { get; set; } = null!;
    public List<StaffSupplierRow> Suppliers { get; set; } = new();
    public decimal UnpaidTotal { get; set; }
    public int UnpaidCount { get; set; }
}

/// <summary>The deliveries workspace: what to book in, what was booked in, and what goes back.</summary>
public class StaffDeliveriesViewModel
{
    public Restaurant Restaurant { get; set; } = null!;

    /// <summary>APPROVED / PARTIALLY_RECEIVED purchase orders waiting for a delivery.</summary>
    public List<StaffReceivableRow> Receivables { get; set; } = new();

    /// <summary>Received purchase orders that can still be sent back.</summary>
    public List<StaffReturnableRow> Returnables { get; set; } = new();

    /// <summary>Goods receipts already booked in — the supplier transaction records.</summary>
    public List<StaffReceivingRow> Receivings { get; set; } = new();

    public string[] ReturnReasons { get; set; } = { "DAMAGED", "EXPIRED", "WRONG_ITEM", "QUALITY", "OVERDELIVERY" };
}
