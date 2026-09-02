using System.ComponentModel.DataAnnotations;
using RestroSync.Models;

namespace RestroSync.Models.ViewModels;

/// <summary>Backing data for the Manage Menu page.</summary>
public class MenuIndexViewModel
{
    public List<MenuItemRow> Items { get; set; } = new();
    public List<Category> Categories { get; set; } = new();
    public List<InventoryOption> InventoryOptions { get; set; } = new();

    public string StatusFilter { get; set; } = "Active";
    public string? Search { get; set; }

    /// <summary>True to auto-open the "Add item" modal after a failed POST.</summary>
    public bool ShowCreateModal { get; set; }

    /// <summary>Id of the item to pre-fill the edit modal with (0 = none).</summary>
    public int EditId { get; set; }

    public MenuItemForm Form { get; set; } = new();
}

public class MenuItemRow
{
    public int MenuItemId { get; set; }
    public string MenuName { get; set; } = string.Empty;
    public int CategoryId { get; set; }
    public string CategoryName { get; set; } = string.Empty;
    public string? Description { get; set; }
    public decimal Price { get; set; }
    public bool IsAvailable { get; set; }
    public int PreparationTime { get; set; }
    public string Status { get; set; } = "Active";
    public List<IngredientRow> Ingredients { get; set; } = new();

    /// <summary>ok | low | out — based on ingredient stock vs required.</summary>
    public string StockState { get; set; } = "ok";
}

public class IngredientRow
{
    public int InventoryId { get; set; }
    public string InventoryName { get; set; } = string.Empty;
    public string Unit { get; set; } = string.Empty;
    public int Required { get; set; }
    public int Stock { get; set; }
}

/// <summary>Lightweight inventory item used in dropdowns (menu recipe, PO lines).</summary>
public class InventoryOption
{
    public int InventoryId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Unit { get; set; } = string.Empty;
}

public class MenuIngredientFormItem
{
    [Range(1, int.MaxValue, ErrorMessage = "Select an inventory item.")]
    public int InventoryId { get; set; }

    [Range(1, 100000, ErrorMessage = "Qty must be at least 1.")]
    public int QtyReq { get; set; } = 1;
}

/// <summary>Create/Edit payload for a menu item + its recipe.</summary>
public class MenuItemForm
{
    public int? MenuItemId { get; set; }

    [Required(ErrorMessage = "Menu name is required.")]
    [MaxLength(150)]
    public string MenuName { get; set; } = string.Empty;

    [Range(1, int.MaxValue, ErrorMessage = "Select a category.")]
    public int CategoryId { get; set; }

    [MaxLength(500)]
    public string? Description { get; set; }

    [Range(0, 1000000, ErrorMessage = "Enter a valid price.")]
    public decimal Price { get; set; }

    [Range(0, 1440, ErrorMessage = "Enter minutes (0-1440).")]
    public int PreparationTime { get; set; }

    public bool IsAvailable { get; set; } = true;

    public List<MenuIngredientFormItem> Ingredients { get; set; } = new();
}
