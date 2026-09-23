namespace RestroSync.Models;

/// <summary>
/// Many-to-many link between a reservation and the tables assigned to it
/// (table: reservation_tables).
/// </summary>
public class ReservationTable
{
    public int ReservationId { get; set; }

    public int TableId { get; set; }

    public int RestaurantId { get; set; }

    public Reservation Reservation { get; set; } = null!;

    public RestaurantTable Table { get; set; } = null!;

    public Restaurant Restaurant { get; set; } = null!;
}
