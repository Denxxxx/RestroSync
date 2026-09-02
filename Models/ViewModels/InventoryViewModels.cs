using System.ComponentModel.DataAnnotations;

namespace RestroSync.Models.ViewModels;

/// <summary>Backing data for the Manage Inventory page.</summary>
public class InventoryIndexViewModel
{
    public List<InventoryRow> Items { get; set; } = new();

    public string StatusFilter { get; set; } = "Active";
    public string? Search { get; set; }

    /// <summary>True to auto-open the "Add item" modal after a failed POST.</summary>
    public bool ShowCreateModal { get; set; }

    /// <summary>Id of the item to pre-fill the edit modal with (0 = none).</summary>
    public int EditId { get; set; }

    /// <summary>Id of the item to pre-fill the "receive stock" modal with (0 = none).</summary>
    public int ReceiveId { get; set; }

    public InventoryForm Form { get; set; } = new();
}

public class InventoryRow
{
    public int InventoryId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Unit { get; set; } = string.Empty;

    /// <summary>Stock on hand = sum of qty_remaining across batches.</summary>
    public int Stock { get; set; }

    public int ReorderLvl { get; set; }

    /// <summary>Earliest expiration date across active batches (null if none).</summary>
    public DateTime? Expiration { get; set; }

    public List<string> UsedIn { get; set; } = new();
    public string Status { get; set; } = "Active";
}

/// <summary>Create/Edit payload for an inventory item (optionally with an initial batch).</summary>
public class InventoryForm
{
    public int? InventoryId { get; set; }

    [Required(ErrorMessage = "Item name is required.")]
    [MaxLength(150)]
    public string InventoryName { get; set; } = string.Empty;

    [Required(ErrorMessage = "Unit is required.")]
    [MaxLength(20)]
    public string UnitType { get; set; } = "pc";

    [Range(0, int.MaxValue, ErrorMessage = "Reorder level must be 0 or more.")]
    public int ReorderLvl { get; set; }

    // Optional initial batch (used on create / receive stock).
    [Range(0, int.MaxValue)]
    public int BatchQty { get; set; }

    public DateTime? BatchExp { get; set; }

    [MaxLength(50)]
    public string? BatchNumber { get; set; }
}
