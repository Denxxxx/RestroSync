namespace RestroSync.Models.ViewModels;

// ============================================================ Manage employees

/// <summary>A branch employee row on the manager's "Manage employee" page.</summary>
public class ManagerEmployeeRow
{
    public int ResMemberId { get; set; }
    public int UserId { get; set; }
    public string FirstName { get; set; } = string.Empty;
    public string LastName { get; set; } = string.Empty;
    public string FullName { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string Role { get; set; } = string.Empty;
    public bool IsActive { get; set; } = true;
    public DateTime AddedAt { get; set; }

    /// <summary>The employee's own Cloudinary avatar (set from their /Profile page), if any.</summary>
    public string? ProfilePictureUrl { get; set; }
}

public class ManagerEmployeesViewModel
{
    public Restaurant Restaurant { get; set; } = null!;

    /// <summary>Every membership row for the current branch (active and deactivated).</summary>
    public List<ManagerEmployeeRow> Employees { get; set; } = new();

    /// <summary>Roles a manager may assign (Manager, Cashier, Kitchen Staff, Inventory Staff).</summary>
    public string[] Roles { get; set; } = Array.Empty<string>();
}

// ================================================================ Manage menu

/// <summary>A menu item row (with its linked-ingredient count) for the menu table.</summary>
public class ManagerMenuItemRow
{
    public int MenuItemId { get; set; }
    public string MenuName { get; set; } = string.Empty;
    public string? Description { get; set; }
    public int CategoryId { get; set; }
    public string CategoryName { get; set; } = string.Empty;
    public decimal Price { get; set; }

    /// <summary>Cloudinary url of the dish photo, or null when the placeholder is shown instead.</summary>
    public string? MenuImg { get; set; }

    public bool IsAvailable { get; set; }
    public int PreparationTime { get; set; }
    public string Status { get; set; } = "Active";
    public int IngredientCount { get; set; }
    public DateTime UpdatedAt { get; set; }
    public List<ManagerMenuIngredientRow> Ingredients { get; set; } = new();
}

/// <summary>An ingredient link shown/edited on a menu item (inventory item + qty per serving).</summary>
public class ManagerMenuIngredientRow
{
    public int InventoryId { get; set; }
    public string InventoryName { get; set; } = string.Empty;
    public string UnitType { get; set; } = string.Empty;
    public int QtyReq { get; set; }
}

/// <summary>Simple id + display-name option (categories, inventory items, menu items).</summary>
public class ManagerOption
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;

    public string? Extra { get; set; }
}

public class ManagerMenuViewModel
{
    public Restaurant Restaurant { get; set; } = null!;
    public List<ManagerMenuItemRow> Items { get; set; } = new();
    public List<ManagerOption> Categories { get; set; } = new();

    /// <summary>Active inventory items the recipe editor can link a menu item to.</summary>
    public List<ManagerOption> InventoryOptions { get; set; } = new();
}

// =========================================================== Manage inventory

/// <summary>A stock batch (expiry + remaining quantity) on the inventory page.</summary>
public class ManagerInventoryBatchRow
{
    public int InvBatchId { get; set; }
    public string? BatchNumber { get; set; }
    public string? SupplierLotNumber { get; set; }
    public string Status { get; set; } = "AVAILABLE";
    public int QtyReceived { get; set; }
    public int QtyRemaining { get; set; }
    public decimal UnitCost { get; set; }
    public DateTime? ExpDate { get; set; }
    public DateTime ReceivedAt { get; set; }
    public string? PurchaseNumber { get; set; }
    public DateTime CreatedAt { get; set; }

    /// <summary>Expired (before today).</summary>
    public bool IsExpired { get; set; }

    /// <summary>Expires within the next 7 days (and not already expired).</summary>
    public bool IsExpiringSoon { get; set; }
}

/// <summary>A row of the inventory movement ledger (receiving, consumption, wastage, return).</summary>
public class ManagerInventoryMovementRow
{
    public int MovementId { get; set; }
    public string InventoryName { get; set; } = string.Empty;
    public string? BatchNumber { get; set; }
    public string MovementType { get; set; } = string.Empty;
    public int QuantityChange { get; set; }
    public decimal UnitCost { get; set; }
    public decimal TotalCost { get; set; }
    public string? Reason { get; set; }
    public string? OrderNumber { get; set; }
    public string? UserName { get; set; }
    public DateTime CreatedAt { get; set; }
}

/// <summary>An inventory item row: master data + rolled-up stock and batch detail.</summary>
public class ManagerInventoryItemRow
{
    public int InventoryId { get; set; }
    public string InventoryName { get; set; } = string.Empty;
    public string UnitType { get; set; } = "pc";
    public int ReorderLvl { get; set; }
    public string Status { get; set; } = "Active";
    public DateTime UpdatedAt { get; set; }

    public int Stock { get; set; }

    /// <summary>Out of stock | Low stock | Expiring | In stock.</summary>
    public string Level { get; set; } = "In stock";

    /// <summary>How many menu items use this inventory item as an ingredient.</summary>
    public int MenuUsageCount { get; set; }

    public List<ManagerInventoryBatchRow> Batches { get; set; } = new();
}

public class ManagerInventoryViewModel
{
    public Restaurant Restaurant { get; set; } = null!;
    public List<ManagerInventoryItemRow> Items { get; set; } = new();

    /// <summary>Recent movement ledger rows (receiving, consumption, wastage, return).</summary>
    public List<ManagerInventoryMovementRow> Movements { get; set; } = new();

    /// <summary>Wastage/adjustment reasons offered in the batch adjustment dialog.</summary>
    public string[] WastageReasons { get; set; } = { "EXPIRED", "SPOILED", "DAMAGED", "DROPPED", "PREP_WASTE", "STOCK_COUNT" };

    /// <summary>Common unit labels offered in the item dialog.</summary>
    public string[] UnitTypes { get; set; } = { "pc", "kg", "g", "L", "mL", "pack", "bottle", "can", "sack" };
}

// =========================================================== Manage suppliers

public class ManagerSupplierRow
{
    public int SupplierId { get; set; }
    public string SupplierName { get; set; } = string.Empty;
    public string? ContactPerson { get; set; }
    public string? PhoneNumber { get; set; }
    public string Status { get; set; } = "Active";
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }

    /// <summary>Purchase-order audit: how many POs this supplier has.</summary>
    public int PurchaseCount { get; set; }

    public decimal TotalPurchased { get; set; }
    public DateTime? LastPurchaseAt { get; set; }
}

public class ManagerSuppliersViewModel
{
    public Restaurant Restaurant { get; set; } = null!;
    public List<ManagerSupplierRow> Suppliers { get; set; } = new();
    public string[] Statuses { get; set; } = { "Active", "On hold", "Inactive" };
}

// ========================================================== Approve purchases

public class ManagerPurchaseItemRow
{
    public int PurchaseItemId { get; set; }
    public string InventoryName { get; set; } = string.Empty;
    public string UnitType { get; set; } = string.Empty;
    public int Qty { get; set; }
    public int QtyReceived { get; set; }
    public int QtyReturned { get; set; }
    public int QtyOutstanding { get; set; }
    public decimal UnitCost { get; set; }
    public decimal Subtotal { get; set; }
}

/// <summary>A receiving (delivery) document shown on the purchasing page.</summary>
public class ManagerReceivingRow
{
    public int ReceivingId { get; set; }
    public string ReceivingNumber { get; set; } = string.Empty;
    public int PurchaseId { get; set; }
    public string PurchaseNumber { get; set; } = string.Empty;
    public string Status { get; set; } = "DRAFT";
    public string ReceivedBy { get; set; } = string.Empty;
    public int LineCount { get; set; }
    public int TotalQty { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? ConfirmedAt { get; set; }
    public string? Notes { get; set; }
}

/// <summary>A supplier return shown on the purchasing page.</summary>
public class ManagerPurchaseReturnRow
{
    public int ReturnId { get; set; }
    public string ReturnNumber { get; set; } = string.Empty;
    public int PurchaseId { get; set; }
    public string PurchaseNumber { get; set; } = string.Empty;
    public string SupplierName { get; set; } = string.Empty;
    public int LineCount { get; set; }
    public int TotalQty { get; set; }
    public decimal TotalAmount { get; set; }
    public DateTime CreatedAt { get; set; }
    public string? Reason { get; set; }
}

public class ManagerPurchaseRow
{
    public int PurchaseId { get; set; }
    public string PurchaseNumber { get; set; } = string.Empty;
    public int SupplierId { get; set; }
    public string SupplierName { get; set; } = string.Empty;
    public string RequestedBy { get; set; } = string.Empty;
    public string? ApprovedBy { get; set; }
    public DateTime? ApprovedAt { get; set; }
    public DateTime? ReceivedAt { get; set; }
    public decimal TotalAmount { get; set; }
    public string Status { get; set; } = "DRAFT";
    public DateTime PurchaseDate { get; set; }
    public int ItemCount { get; set; }
    public int ReceivedCount { get; set; }
    public int OutstandingCount { get; set; }
    public int ReceivingCount { get; set; }
    public int ReturnCount { get; set; }
    public List<ManagerPurchaseItemRow> Items { get; set; } = new();
}

public class ManagerPurchasingViewModel
{
    public Restaurant Restaurant { get; set; } = null!;
    public List<ManagerPurchaseRow> Purchases { get; set; } = new();

    /// <summary>Recent receiving documents across the branch.</summary>
    public List<ManagerReceivingRow> Receivings { get; set; } = new();

    /// <summary>Recent supplier returns across the branch.</summary>
    public List<ManagerPurchaseReturnRow> Returns { get; set; } = new();

    /// <summary>Active suppliers a purchase order can be raised against.</summary>
    public List<ManagerOption> Suppliers { get; set; } = new();

    /// <summary>Active inventory items a purchase line can reference.</summary>
    public List<ManagerOption> InventoryOptions { get; set; } = new();

    public string[] Statuses { get; set; } = { "DRAFT", "PENDING_APPROVAL", "APPROVED", "PARTIALLY_RECEIVED", "FULLY_RECEIVED", "CANCELLED" };
}

// =========================================================== Manage promotions

public class ManagerPromotionRow
{
    public int PromotionId { get; set; }
    public string PromotionName { get; set; } = string.Empty;
    public string? Code { get; set; }
    public string? Description { get; set; }
    public string DiscountType { get; set; } = "Percent";
    public decimal DiscountValue { get; set; }
    public decimal MinOrderAmount { get; set; }
    public int? MenuItemId { get; set; }
    public string? MenuItemName { get; set; }
    public DateTime? StartDate { get; set; }
    public DateTime? EndDate { get; set; }
    public string Status { get; set; } = "Active";

    /// <summary>Scheduled | Active | Expired | Inactive — derived from the dates.</summary>
    public string Schedule { get; set; } = "Active";
}

public class ManagerPromotionsViewModel
{
    public Restaurant Restaurant { get; set; } = null!;
    public List<ManagerPromotionRow> Promotions { get; set; } = new();
    public List<ManagerOption> MenuOptions { get; set; } = new();
    public string[] DiscountTypes { get; set; } = { "Percent", "Fixed" };
}

// ================================================================== Reports

public class ReportDayRow
{
    public DateTime Day { get; set; }
    public int Orders { get; set; }
    public decimal Revenue { get; set; }
}

public class ReportItemRow
{
    public string Name { get; set; } = string.Empty;
    public string CategoryName { get; set; } = string.Empty;
    public int QtySold { get; set; }
    public decimal Revenue { get; set; }
}

public class ReportMixRow
{
    public string Label { get; set; } = string.Empty;
    public int Count { get; set; }
    public decimal Amount { get; set; }
}

public class ManagerReportsViewModel
{
    public Restaurant Restaurant { get; set; } = null!;
    public DateTime From { get; set; }
    public DateTime To { get; set; }

    public decimal Revenue { get; set; }
    public int OrderCount { get; set; }
    public decimal AverageOrderValue { get; set; }
    public int ItemsSold { get; set; }
    public decimal DiscountTotal { get; set; }
    public decimal TaxTotal { get; set; }
    public int CancelledCount { get; set; }

    public List<ReportDayRow> ByDay { get; set; } = new();
    public List<ReportItemRow> TopItems { get; set; } = new();
    public List<ReportMixRow> ByCategory { get; set; } = new();
    public List<ReportMixRow> ByOrderType { get; set; } = new();
    public List<ReportMixRow> ByPaymentMethod { get; set; } = new();

    /// <summary>Inclusive number of days in the reporting window.</summary>
    public int DayCount => Math.Max(1, (To.Date - From.Date).Days + 1);
}
