using System.ComponentModel.DataAnnotations;

namespace RestroSync.Models.ViewModels;

/// <summary>Backing data for the Manage Suppliers page.</summary>
public class SuppliersIndexViewModel
{
    public List<SupplierRow> Suppliers { get; set; } = new();

    public string StatusFilter { get; set; } = "Active";
    public string? Search { get; set; }

    public bool ShowCreateModal { get; set; }
    public int EditId { get; set; }
    public SupplierForm Form { get; set; } = new();
}

public class SupplierRow
{
    public int SupplierId { get; set; }
    public string SupplierName { get; set; } = string.Empty;
    public string? ContactPerson { get; set; }
    public string? PhoneNumber { get; set; }
    public string Status { get; set; } = "Active";
}

/// <summary>Create/Edit payload for a supplier.</summary>
public class SupplierForm
{
    public int? SupplierId { get; set; }

    [Required(ErrorMessage = "Supplier name is required.")]
    [MaxLength(150)]
    public string SupplierName { get; set; } = string.Empty;

    [MaxLength(150)]
    public string? ContactPerson { get; set; }

    [MaxLength(50)]
    public string? PhoneNumber { get; set; }

    [Required(ErrorMessage = "Status is required.")]
    public string Status { get; set; } = "Active";
}
