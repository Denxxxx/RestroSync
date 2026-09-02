using System.ComponentModel.DataAnnotations;
using RestroSync.Models;

namespace RestroSync.Models.ViewModels;

/// <summary>Backing data for the Manage Purchasing page.</summary>
public class PurchasingIndexViewModel
{
    public List<PurchaseOrderRow> Orders { get; set; } = new();
    public List<Supplier> Suppliers { get; set; } = new();
    public List<InventoryOption> InventoryOptions { get; set; } = new();
    public List<RestockRow> Restocks { get; set; } = new();

    public string StatusFilter { get; set; } = string.Empty;
    public string? Search { get; set; }

    public bool ShowCreateModal { get; set; }
    public int EditId { get; set; }
    public PurchaseForm Form { get; set; } = new();
}

public class PurchaseOrderRow
{
    public int PurchaseId { get; set; }
    public string PurchaseNumber { get; set; } = string.Empty;
    public string SupplierName { get; set; } = string.Empty;
    public DateTime PurchaseDate { get; set; }
    public string Status { get; set; } = "Draft";
    public decimal TotalAmount { get; set; }
    public List<PurchaseItemRow> Items { get; set; } = new();
}

public class PurchaseItemRow
{
    public string InventoryName { get; set; } = string.Empty;
    public int Qty { get; set; }
    public decimal UnitCost { get; set; }
    public decimal Subtotal { get; set; }
}

/// <summary>An inventory item that is at/below its reorder level.</summary>
public class RestockRow
{
    public int InventoryId { get; set; }
    public string Item { get; set; } = string.Empty;
    public int Stock { get; set; }
    public int Reorder { get; set; }
    public string Unit { get; set; } = string.Empty;
}

public class PurchaseFormItem
{
    [Range(1, int.MaxValue, ErrorMessage = "Select an inventory item.")]
    public int InventoryId { get; set; }

    [Range(1, 100000, ErrorMessage = "Qty must be at least 1.")]
    public int Qty { get; set; } = 1;

    [Range(0, 1000000, ErrorMessage = "Enter a valid unit cost.")]
    public decimal UnitCost { get; set; }
}

/// <summary>Create/Edit payload for a purchase order.</summary>
public class PurchaseForm
{
    public int? PurchaseId { get; set; }

    [Range(1, int.MaxValue, ErrorMessage = "Select a supplier.")]
    public int SupplierId { get; set; }

    [Required(ErrorMessage = "Status is required.")]
    public string Status { get; set; } = "Draft";

    [MinLength(1, ErrorMessage = "Add at least one line item.")]
    public List<PurchaseFormItem> Items { get; set; } = new();
}
