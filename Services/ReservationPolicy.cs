namespace RestroSync.Services;

/// <summary>
/// Shared rules for taking a booking, enforced by BOTH the Manager floor plan
/// (<c>Areas/Manager/Controllers/TablesController.AddReservation</c>) and the cashier reservations
/// board (<c>Areas/CashierStaff/Controllers/ReservationsController.AddReservation</c>) so the two can
/// never drift apart.
///
/// The browser posts a local wall-clock <c>datetime-local</c> value that the controllers convert to
/// UTC before storing, so the past-slot check compares instants rather than dates — that refuses
/// "yesterday", "this morning" and "10 minutes ago" alike, whatever the timezone offset is.
/// </summary>
public static class ReservationPolicy
{
    /// <summary>
    /// A booking may start this far in the past. It only absorbs the seconds between the cashier
    /// reading the clock and the form being submitted, so "book me in right now" still works.
    /// </summary>
    public static readonly TimeSpan PastGrace = TimeSpan.FromMinutes(5);

    /// <summary>True when the requested slot has already begun (or falls on an earlier day).</summary>
    public static bool HasStarted(DateTime startUtc, DateTime utcNow) => startUtc < utcNow - PastGrace;

    /// <summary>The message shown to the staff member when <see cref="HasStarted"/> refuses a booking.</summary>
    public static string PastStartMessage(DateTime startUtc) =>
        $"That booking is in the past — {startUtc.ToLocalTime():MMM d, yyyy h:mm tt} has already passed. "
        + "Reservations can only be made for today or a future date.";
}
