namespace RestroSync.Models;

/// <summary>
/// A guest reservation/booking for a restaurant (table: reservations).
/// </summary>
public class Reservation
{
    public int ReservationId { get; set; }

    /// <summary>User who created/manages the reservation (manager/cashier).</summary>
    public int UserId { get; set; }

    public int RestaurantId { get; set; }

    public string GuestName { get; set; } = string.Empty;

    public string? GuestPhone { get; set; }

    public int PartySize { get; set; } = 1;

    public DateTime StartAt { get; set; }

    public DateTime? EndAt { get; set; }

    /// <summary>Confirmed | Seated | Completed | Cancelled | No-show.</summary>
    public string Status { get; set; } = "Confirmed";

    public string? Notes { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    /// <summary>
    /// The CRM customer this booking belongs to (matched/created from <see cref="GuestPhone"/>).
    /// Null when the guest gave no phone — the booking still works, it just has no CRM record.
    /// </summary>
    public int? CustomerId { get; set; }

    public Customer? Customer { get; set; }

    public ApplicationUser User { get; set; } = null!;

    public Restaurant Restaurant { get; set; } = null!;

    public ICollection<ReservationTable> ReservationTables { get; set; } = new List<ReservationTable>();

    public ICollection<Order> Orders { get; set; } = new List<Order>();
}
