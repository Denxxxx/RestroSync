using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using RestroSync.Data;
using RestroSync.Services;

namespace RestroSync.Areas.Manager.Controllers;

[Authorize(Roles = "Manager,Owner")]
[Area("Manager")]
public class TablesController : Controller
{
    private readonly AppDbContext _db;
    private readonly TenantService _tenant;
    private readonly CustomerDirectory _customers;

    public TablesController(AppDbContext db, TenantService tenant, CustomerDirectory customers)
    {
        _db = db;
        _tenant = tenant;
        _customers = customers;
    }

    public async Task<IActionResult> Index()
    {
        var userId = _tenant.CurrentUserId;
        if (userId is null)
        {
            return Challenge();
        }

        var restaurant = await _tenant.ResolveRestaurantAsync(userId.Value);
        if (restaurant is null)
        {
            ViewData["HasRestaurant"] = false;
            return View();
        }

        ViewData["Restaurant"] = restaurant;
        ViewData["HasRestaurant"] = true;

        var rid = restaurant.RestaurantId;

        // Same reconciliation the cashier POS runs, so the floor plan and its available/occupied
        // counters never disagree with what the till is willing to sell on.
        await TableOccupancy.ReleaseStaleAsync(_db, rid, DateTime.UtcNow);

        var tables = await _db.Tables.AsNoTracking()
            .Where(t => t.RestaurantId == rid)
            .OrderBy(t => t.TableNumber)
            .ToListAsync();

        var reservations = await _db.Reservations.AsNoTracking()
            .Where(r => r.RestaurantId == rid)
            .Include(r => r.ReservationTables).ThenInclude(rt => rt.Table)
            .OrderByDescending(r => r.StartAt)
            .Take(30)
            .ToListAsync();

        // A wider set for the floor plan only — last week plus everything ahead — so picking a date
        // on the floor plan still finds the bookings that hold tables that day.
        var floorFrom = DateTime.UtcNow.Date.AddDays(-7);
        ViewData["FloorBookings"] = await _db.Reservations.AsNoTracking()
            .Where(r => r.RestaurantId == rid && r.Status != "Cancelled" && r.StartAt >= floorFrom)
            .Include(r => r.ReservationTables).ThenInclude(rt => rt.Table)
            .OrderBy(r => r.StartAt)
            .Take(500)
            .ToListAsync();

        ViewData["Tables"] = tables;
        ViewData["Reservations"] = reservations;
        return View();
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> AddTable(string tableNumber, int capacity = 2)
    {
        var restaurant = await ResolveOrNullAsync();
        if (restaurant is null)
        {
            return RedirectToAction(nameof(Index));
        }

        tableNumber = RestroSync.Data.InputSanitizer.SanitizeText(tableNumber ?? "", 50);
        if (string.IsNullOrWhiteSpace(tableNumber))
        {
            TempData["ErrorMessage"] = "Table number is required.";
            return RedirectToAction(nameof(Index));
        }

        var exists = await _db.Tables.AnyAsync(t => t.RestaurantId == restaurant.RestaurantId && t.TableNumber == tableNumber);
        if (exists)
        {
            TempData["ErrorMessage"] = $"Table \"{tableNumber}\" already exists.";
            return RedirectToAction(nameof(Index));
        }

        _db.Tables.Add(new Models.RestaurantTable
        {
            RestaurantId = restaurant.RestaurantId,
            TableNumber = tableNumber,
            Capacity = Math.Max(1, capacity),
            Status = "Available"
        });
        await _db.SaveChangesAsync();

        TempData["SuccessMessage"] = $"Table {tableNumber} was added.";
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> AddReservation(string guestName, string? guestPhone, int partySize, int tableId, DateTime startAt, string? notes, int duration = 2)
    {
        var userId = _tenant.CurrentUserId;
        var restaurant = await ResolveOrNullAsync();
        if (restaurant is null || userId is null)
        {
            return RedirectToAction(nameof(Index));
        }

        guestName = RestroSync.Data.InputSanitizer.SanitizeText(guestName ?? "", 150);
        guestPhone = string.IsNullOrWhiteSpace(guestPhone) ? null : RestroSync.Data.InputSanitizer.SanitizeText(guestPhone, 50);

        if (string.IsNullOrWhiteSpace(guestName) || partySize < 1)
        {
            TempData["ErrorMessage"] = "Guest name and a valid party size are required.";
            return RedirectToAction(nameof(Index));
        }

        // Letters-only name, optional 11-digit phone — the same rules the cashier board and the
        // booking form's own live validation apply (see ContactPolicy).
        if (ContactPolicy.NameProblem(guestName, required: true) is string nameProblem)
        {
            TempData["ErrorMessage"] = nameProblem;
            return RedirectToAction(nameof(Index));
        }

        if (ContactPolicy.PhoneProblem(guestPhone) is string phoneProblem)
        {
            TempData["ErrorMessage"] = phoneProblem;
            return RedirectToAction(nameof(Index));
        }

        var table = await _db.Tables.FirstOrDefaultAsync(t => t.TableId == tableId && t.RestaurantId == restaurant.RestaurantId);
        if (table is null)
        {
            TempData["ErrorMessage"] = "Please choose a valid table.";
            return RedirectToAction(nameof(Index));
        }

        // The party must fit around the table.
        if (partySize > table.Capacity)
        {
            TempData["ErrorMessage"] = $"{table.TableNumber} only seats {table.Capacity} guest(s), so a party of {partySize} is too large. Please choose a larger table.";
            return RedirectToAction(nameof(Index));
        }

        // Browser sends local wall-clock time; store as UTC to stay consistent with the rest of the app.
        // The table is held for the length of stay the manager picked (two hours by default).
        var startUtc = DateTime.SpecifyKind(startAt, DateTimeKind.Local).ToUniversalTime();
        var endUtc = startUtc + ReservationPolicy.NormalizeDuration(TimeSpan.FromHours(duration));

        // No booking may be taken for a slot that has already started (yesterday's date included).
        if (ReservationPolicy.HasStarted(startUtc, DateTime.UtcNow))
        {
            TempData["ErrorMessage"] = ReservationPolicy.PastStartMessage(startUtc);
            return RedirectToAction(nameof(Index));
        }

        // The same guest cannot hold two active reservations at the same date and time.
        var guestNameKey = guestName.ToLower();
        var duplicateGuest = await _db.Reservations.AnyAsync(r =>
            r.RestaurantId == restaurant.RestaurantId
            && (r.Status == "Confirmed" || r.Status == "Seated")
            && r.StartAt == startUtc
            && ((guestPhone != null && r.GuestPhone == guestPhone) || r.GuestName.ToLower() == guestNameKey));
        if (duplicateGuest)
        {
            TempData["ErrorMessage"] = $"{guestName} already has a reservation at {startUtc.ToLocalTime():MMM d, h:mm tt}. Please pick a different date or time.";
            return RedirectToAction(nameof(Index));
        }

        // The table must be free for the requested window. Two bookings clash only when their real
        // windows overlap — a booking that starts exactly when the previous one ends is fine, which is
        // what lets a 4pm booking run for three hours and a 7pm booking still be taken.
        var clashing = (await _db.ReservationTables
                .Where(rt => rt.TableId == table.TableId
                             && rt.Reservation.RestaurantId == restaurant.RestaurantId
                             && (rt.Reservation.Status == "Confirmed" || rt.Reservation.Status == "Seated"))
                .Select(rt => new
                {
                    rt.Reservation.GuestName,
                    rt.Reservation.StartAt,
                    rt.Reservation.EndAt
                })
                .ToListAsync())
            .Select(b => new
            {
                b.GuestName,
                Start = b.StartAt,
                End = ReservationPolicy.EndOf(b.StartAt, b.EndAt)
            })
            .FirstOrDefault(b => ReservationPolicy.Overlaps(startUtc, endUtc, b.Start, b.End));

        if (clashing is not null)
        {
            TempData["ErrorMessage"] = ReservationPolicy.ClashMessage(
                table.TableNumber, clashing.GuestName, clashing.Start, clashing.End, startUtc, endUtc);
            return RedirectToAction(nameof(Index));
        }

        // CRM: the guest's phone number links this booking to their customer record (created on the
        // spot when the number is new), so their history builds up across every branch.
        var customer = await _customers.FindOrCreateAsync(restaurant.OrgId, guestName, guestPhone, restaurantId: restaurant.RestaurantId);
        if (customer is { Status: not "Active" })
        {
            TempData["ErrorMessage"] = $"{customer.FullName} is blocked in the customer book — lift the block before taking a booking for them.";
            return RedirectToAction(nameof(Index));
        }

        var reservation = new Models.Reservation
        {
            RestaurantId = restaurant.RestaurantId,
            CustomerId = customer?.CustomerId,
            UserId = userId.Value,
            GuestName = guestName,
            GuestPhone = guestPhone,
            PartySize = partySize,
            StartAt = startUtc,
            EndAt = endUtc,
            Status = "Confirmed",
            Notes = string.IsNullOrWhiteSpace(notes) ? null : RestroSync.Data.InputSanitizer.SanitizeText(notes, 500),
            CreatedAt = DateTime.UtcNow
        };
        _db.Reservations.Add(reservation);
        await _db.SaveChangesAsync();

        _db.ReservationTables.Add(new Models.ReservationTable
        {
            ReservationId = reservation.ReservationId,
            TableId = table.TableId,
            RestaurantId = restaurant.RestaurantId
        });
        table.Status = "Reserved";
        await _db.SaveChangesAsync();

        TempData["SuccessMessage"] = $"Reservation for {guestName} was booked on {table.TableNumber} "
            + $"{ReservationPolicy.Window(startUtc, endUtc)}.";
        return RedirectToAction(nameof(Index));
    }

    /// <summary>Seats a confirmed reservation: marks it Seated and the table Occupied.</summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Seat(int id)
    {
        var restaurant = await ResolveOrNullAsync();
        if (restaurant is null)
        {
            return RedirectToAction(nameof(Index));
        }

        var reservation = await _db.Reservations
            .Include(r => r.ReservationTables)
            .FirstOrDefaultAsync(r => r.ReservationId == id && r.RestaurantId == restaurant.RestaurantId);
        if (reservation is null)
        {
            TempData["ErrorMessage"] = "Reservation not found.";
            return RedirectToAction(nameof(Index));
        }

        reservation.Status = "Seated";
        foreach (var rt in reservation.ReservationTables)
        {
            var table = await _db.Tables.FindAsync(rt.TableId);
            if (table is not null)
            {
                table.Status = "Occupied";
            }
        }
        await _db.SaveChangesAsync();
        TempData["SuccessMessage"] = $"{reservation.GuestName}'s party was seated.";
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Complete(int id)
    {
        var restaurant = await ResolveOrNullAsync();
        if (restaurant is null)
        {
            return RedirectToAction(nameof(Index));
        }

        var reservation = await _db.Reservations
            .Include(r => r.ReservationTables)
            .FirstOrDefaultAsync(r => r.ReservationId == id && r.RestaurantId == restaurant.RestaurantId);
        if (reservation is null)
        {
            TempData["ErrorMessage"] = "Reservation not found.";
            return RedirectToAction(nameof(Index));
        }

        reservation.Status = "Completed";
        foreach (var rt in reservation.ReservationTables)
        {
            var table = await _db.Tables.FindAsync(rt.TableId);
            if (table is not null && table.Status == "Occupied")
            {
                table.Status = "Available";
            }
        }
        await _db.SaveChangesAsync();
        TempData["SuccessMessage"] = $"Reservation for {reservation.GuestName} was completed.";
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Cancel(int id)
    {
        var restaurant = await ResolveOrNullAsync();
        if (restaurant is null)
        {
            return RedirectToAction(nameof(Index));
        }

        var reservation = await _db.Reservations
            .Include(r => r.ReservationTables)
            .FirstOrDefaultAsync(r => r.ReservationId == id && r.RestaurantId == restaurant.RestaurantId);
        if (reservation is null)
        {
            TempData["ErrorMessage"] = "Reservation not found.";
            return RedirectToAction(nameof(Index));
        }

        reservation.Status = "Cancelled";
        foreach (var rt in reservation.ReservationTables)
        {
            var table = await _db.Tables.FindAsync(rt.TableId);
            if (table is not null && table.Status == "Reserved")
            {
                table.Status = "Available";
            }
        }
        await _db.SaveChangesAsync();
        TempData["SuccessMessage"] = $"Reservation for {reservation.GuestName} was cancelled.";
        return RedirectToAction(nameof(Index));
    }

    private async Task<Models.Restaurant?> ResolveOrNullAsync()
    {
        var userId = _tenant.CurrentUserId;
        return userId is null ? null : await _tenant.ResolveRestaurantAsync(userId.Value);
    }
}
