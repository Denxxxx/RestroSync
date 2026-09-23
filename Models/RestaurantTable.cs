namespace RestroSync.Models;

/// <summary>
/// A physical table in a restaurant (table: tables).
/// </summary>
public class RestaurantTable
{
    public int TableId { get; set; }

    public int RestaurantId { get; set; }

    /// <summary>Display number/label, e.g. "T1" or "Bar 3".</summary>
    public string TableNumber { get; set; } = string.Empty;

    public int Capacity { get; set; } = 2;

    /// <summary>Available | Occupied | Reserved | Unavailable.</summary>
    public string Status { get; set; } = "Available";

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public Restaurant Restaurant { get; set; } = null!;

    public ICollection<ReservationTable> ReservationTables { get; set; } = new List<ReservationTable>();

    public ICollection<Order> Orders { get; set; } = new List<Order>();
}
