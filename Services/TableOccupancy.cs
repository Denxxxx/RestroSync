using Microsoft.EntityFrameworkCore;
using RestroSync.Data;

namespace RestroSync.Services;

/// <summary>
/// Keeps the denormalised <c>tables.status</c> column honest.
///
/// The flag is WRITTEN when a bill is opened or a booking is seated, but only ever CLEARED by an
/// explicit Complete / Cancel / Pay. A booking that was seated but never closed out (or an old bill)
/// therefore left its table marked "Occupied" forever — with nothing behind it — and the cashier's
/// POS stopped offering tables that were physically free (they had to be freed by hand).
///
/// Occupancy is recomputed from live evidence instead: a table is genuinely busy only while it
/// carries an open bill, or while a seated booking is still inside its booking window.
/// </summary>
public static class TableOccupancy
{
    /// <summary>Bill statuses that no longer hold their table.</summary>
    private static readonly string[] ReleasedStatuses = { "Paid", "Completed", "Cancelled" };

    /// <summary>
    /// Table ids on the branch that are really in use at <paramref name="utcNow"/>: a table with an
    /// open bill, plus a table whose seated booking has not yet run past its end time.
    /// </summary>
    public static async Task<List<int>> BusyTableIdsAsync(AppDbContext db, int restaurantId, DateTime utcNow)
    {
        var withOpenBill = await db.Orders.AsNoTracking()
            .Where(o => o.RestaurantId == restaurantId
                        && o.TableId != null
                        && !ReleasedStatuses.Contains(o.Status))
            .Select(o => o.TableId!.Value)
            .ToListAsync();

        var seatedNow = await db.ReservationTables.AsNoTracking()
            .Where(rt => rt.RestaurantId == restaurantId
                         && rt.Reservation.Status == "Seated"
                         && (rt.Reservation.EndAt == null || rt.Reservation.EndAt > utcNow))
            .Select(rt => rt.TableId)
            .ToListAsync();

        return withOpenBill.Concat(seatedNow).Distinct().ToList();
    }

    /// <summary>
    /// Releases every table on the branch flagged "Occupied" that has nothing live behind it.
    /// Safe on a read path: it only corrects a stale flag, returns 0 (and writes nothing) when the
    /// floor plan is already accurate, and never touches "Reserved" / "Unavailable" tables.
    /// </summary>
    public static async Task<int> ReleaseStaleAsync(AppDbContext db, int restaurantId, DateTime utcNow)
    {
        var busy = await BusyTableIdsAsync(db, restaurantId, utcNow);

        var stale = await db.Tables
            .Where(t => t.RestaurantId == restaurantId
                        && t.Status == "Occupied"
                        && !busy.Contains(t.TableId))
            .ToListAsync();

        if (stale.Count == 0)
        {
            return 0;
        }

        foreach (var table in stale)
        {
            table.Status = "Available";
        }

        await db.SaveChangesAsync();
        return stale.Count;
    }
}
