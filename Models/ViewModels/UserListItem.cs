namespace RestroSync.Models.ViewModels;

/// <summary>One row in the Manage Users table.</summary>
public class UserListItem
{
    public string Id { get; set; } = string.Empty;

    public string FullName { get; set; } = string.Empty;

    public string Email { get; set; } = string.Empty;

    public bool IsActive { get; set; }

    /// <summary>The user's primary role (Admin, Cashier, Inventory Staff, ...).</summary>
    public string Role { get; set; } = string.Empty;

    /// <summary>Two-letter initials used for the avatar bubble.</summary>
    public string Initials { get; set; } = string.Empty;
}
