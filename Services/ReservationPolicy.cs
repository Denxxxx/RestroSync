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
///
/// A table is held from <c>StartAt</c> until <c>EndAt</c> — the length of stay the staff member chose.
/// Two bookings only clash when those two windows actually OVERLAP: a booking that starts exactly when
/// the previous one ends is allowed, which is what makes "4pm for 3 hours, so 7pm can still book" work.
/// </summary>
public static class ReservationPolicy
{
    /// <summary>
    /// A booking may start this far in the past. It only absorbs the seconds between the cashier
    /// reading the clock and the form being submitted, so "book me in right now" still works.
    /// </summary>
    public static readonly TimeSpan PastGrace = TimeSpan.FromMinutes(5);

    /// <summary>How long a table is held when the staff member does not say.</summary>
    public static readonly TimeSpan DefaultDuration = TimeSpan.FromHours(2);

    /// <summary>Shortest length of stay the booking forms accept.</summary>
    public static readonly TimeSpan MinDuration = TimeSpan.FromHours(1);

    /// <summary>Longest length of stay the booking forms accept (a table cannot be held all day by accident).</summary>
    public static readonly TimeSpan MaxDuration = TimeSpan.FromHours(8);

    /// <summary>Hours offered by the booking forms (the <c>duration</c> select).</summary>
    public static readonly int[] DurationChoices = { 1, 2, 3, 4, 5, 6 };

    /// <summary>
    /// Keeps a duration posted by the browser inside the accepted range. A missing or silly value
    /// (0, negative, 100 hours) falls back to <see cref="DefaultDuration"/> rather than being trusted.
    /// </summary>
    public static TimeSpan NormalizeDuration(TimeSpan? requested) =>
        requested is null || requested < MinDuration || requested > MaxDuration
            ? DefaultDuration
            : requested.Value;

    /// <summary>The moment a booking releases its table, tolerating legacy rows without an end time.</summary>
    public static DateTime EndOf(DateTime startUtc, DateTime? endUtc) => endUtc ?? startUtc + DefaultDuration;

    /// <summary>True when the two windows share any time at all. Booking end-to-end is NOT a clash.</summary>
    public static bool Overlaps(DateTime startA, DateTime endA, DateTime startB, DateTime endB) =>
        startA < endB && startB < endA;

    /// <summary>True when the requested slot has already begun (or falls on an earlier day).</summary>
    public static bool HasStarted(DateTime startUtc, DateTime utcNow) => startUtc < utcNow - PastGrace;

    /// <summary>The message shown to the staff member when <see cref="HasStarted"/> refuses a booking.</summary>
    public static string PastStartMessage(DateTime startUtc) =>
        $"That booking is in the past — {startUtc.ToLocalTime():MMM d, yyyy h:mm tt} has already passed. "
        + "Reservations can only be made for today or a future date.";

    /// <summary>"Sep 23, 7:00 PM – 10:00 PM" — the window a booking holds its table for.</summary>
    public static string Window(DateTime startUtc, DateTime endUtc) =>
        $"{startUtc.ToLocalTime():MMM d, h:mm tt} – {endUtc.ToLocalTime():h:mm tt}";

    /// <summary>
    /// Explains a clash with an existing booking and names that booking's window, so the staff member
    /// can see that the two windows genuinely overlap (and how far apart they would have to be moved).
    /// </summary>
    public static string ClashMessage(string tableNumber, string guestName, DateTime existingStart,
        DateTime existingEnd, DateTime startUtc, DateTime endUtc) =>
        $"{tableNumber} is already booked by {guestName} for {Window(existingStart, existingEnd)}, "
        + $"which overlaps this booking ({Window(startUtc, endUtc)}). "
        + "Pick another table, or move this booking to a time the two do not share.";
}
