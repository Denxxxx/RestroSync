namespace RestroSync.Models;

/// <summary>
/// Sample entity representing a menu item stored in the RestroSyncDB database.
/// </summary>
public class MenuItem
{
    public int Id { get; set; }

    public required string Name { get; set; }

    public string Category { get; set; } = "General";

    public decimal Price { get; set; }

    public bool IsEnabled { get; set; } = true;
}
