namespace RestroSync.Models.ViewModels;

/// <summary>Data for the Manage Users page: user table, forms, filters and paging.</summary>
public class ManageUsersIndexViewModel
{
    public List<UserListItem> Users { get; set; } = new();

    public CreateUserViewModel NewUser { get; set; } = new();

    public EditUserViewModel EditUser { get; set; } = new();

    /// <summary>Available roles for the Add/Edit dropdowns.</summary>
    public List<string> Roles { get; set; } = new();

    /// <summary>Status filter: null/empty = all, "active", "inactive".</summary>
    public string? StatusFilter { get; set; }

    public string? Search { get; set; }

    public int Page { get; set; } = 1;

    public int PageSize { get; set; } = 10;

    public int TotalUsers { get; set; }

    public int TotalPages => Math.Max(1, (int)Math.Ceiling(TotalUsers / (double)PageSize));
}
