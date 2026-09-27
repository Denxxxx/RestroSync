using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using RestroSync.Data;
using RestroSync.Models;
using RestroSync.Models.ViewModels;
using RestroSync.Services;

namespace RestroSync.Areas.Staff.Controllers;

/// <summary>
/// The cashier's reservations board: see who booked which table, take a new booking,
/// approve/seat arriving guests, complete them or mark a no-show.
/// </summary>
[Authorize(Roles = "Cashier,Owner")]
[Area("CashierStaff")]
public class ReservationsController : Controller
{
    private readonly AppDbContext _db;
    private readonly TenantService _tenant;
    private readonly CustomerDirectory _customers;

    public ReservationsController(AppDbContext db, TenantService tenant, CustomerDirectory customers)
    {
        _db = db;
        _tenant = tenant;
        _customers = customers;
    }

    public async Task<IActionResult> Index()
    {
        var userId = _tenant.CurrentUserId;
        if (userId is null) { return Challenge(); }

        var restaurant = await _tenant.ResolveRestaurantAsync(userId.Value);
        if (restaurant is null)
        {
            ViewData["NoBranchMessage"] = await _tenant.GetNoOperableBranchMessageAsync(userId.Value);
            ViewData["ActiveMenu"] = "Reservations";
            return View("NoBranch");
        }

        var rid = restaurant.RestaurantId;

        // Release tables whose "Occupied" flag is stale, otherwise the booking picker hides tables
        // that are actually free and the page claims every table is taken.
        await TableOccupancy.ReleaseStaleAsync(_db, rid, DateTime.UtcNow);

        var tables = await _db.Tables.AsNoTracking()
            .Where(t => t.RestaurantId == rid)
            .OrderBy(t => t.TableNumber)
            .ToListAsync();

        var reservations = await _db.Reservations.AsNoTracking()
            .Where(r => r.RestaurantId == rid)
            .Include(r => r.ReservationTables).ThenInclude(rt => rt.Table)
            .Include(r => r.User)
            .OrderByDescending(r => r.StartAt)
            .Take(60)
            .ToListAsync();

        var todayStart = DateTime.UtcNow.Date;
        var todayEnd = todayStart.AddDays(1);

        ViewData["Restaurant"] = restaurant;
        ViewData["HasRestaurant"] = true;
        ViewData["ActiveMenu"] = "Reservations";

        return View(new CashierReservationsViewModel
        {
            HasRestaurant = true,
            Restaurant = restaurant,
            Tables = tables,
            Reservations = reservations,
            TodayCount = reservations.Count(r => r.StartAt >= todayStart && r.StartAt < todayEnd),
            ConfirmedCount = reservations.Count(r => r.Status == "Confirmed"),
            SeatedCount = reservations.Count(r => r.Status == "Seated"),
            AvailableTableCount = tables.Count(t => t.Status == "Available")
        });
    }

    /// <summary>Takes a booking and holds the table for the length of stay the cashier picked.</summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> AddReservation(string guestName, string? guestPhone, int partySize,
        int tableId, DateTime startAt, string? notes, int duration = 2)
    {
        var userId = _tenant.CurrentUserId;
        if (userId is null) { return Challenge(); }

        var restaurant = await _tenant.ResolveRestaurantAsync(userId.Value);
        if (restaurant is null)
        {
            TempData["ErrorMessage"] = await _tenant.GetNoOperableBranchMessageAsync(userId.Value)
                ?? "No branch assigned to your account.";
            return RedirectToAction(nameof(Index));
        }

        var rid = restaurant.RestaurantId;
        guestName = InputSanitizer.SanitizeText(guestName ?? "", 150);
        guestPhone = string.IsNullOrWhiteSpace(guestPhone) ? null : InputSanitizer.SanitizeText(guestPhone, 50);

        if (string.IsNullOrWhiteSpace(guestName) || partySize < 1)
        {
            TempData["ErrorMessage"] = "Guest name and a valid party size are required.";
            return RedirectToAction(nameof(Index));
        }

        // The name is letters only, and the optional phone number is 11 digits — the same rules the
        // booking form checks in the browser (see ContactPolicy).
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

        var table = await _db.Tables.FirstOrDefaultAsync(t => t.TableId == tableId && t.RestaurantId == rid);
        if (table is null)
        {
            TempData["ErrorMessage"] = "Please choose a valid table.";
            return RedirectToAction(nameof(Index));
        }

        if (partySize > table.Capacity)
        {
            TempData["ErrorMessage"] = $"{table.TableNumber} only seats {table.Capacity} guest(s), so a party of {partySize} is too large. Please choose a larger table.";
            return RedirectToAction(nameof(Index));
        }

        // The browser posts a local wall-clock time; store it as UTC like the rest of the app.
        var startUtc = DateTime.SpecifyKind(startAt, DateTimeKind.Local).ToUniversalTime();
        var endUtc = startUtc + ReservationPolicy.NormalizeDuration(TimeSpan.FromHours(duration));

        // No booking may be taken for a slot that has already started (yesterday's date included) —
        // the same rule the Manager floor plan applies.
        if (ReservationPolicy.HasStarted(startUtc, DateTime.UtcNow))
        {
            TempData["ErrorMessage"] = ReservationPolicy.PastStartMessage(startUtc);
            return RedirectToAction(nameof(Index));
        }

        var guestNameKey = guestName.ToLower();
        var duplicateGuest = await _db.Reservations.AnyAsync(r =>
            r.RestaurantId == rid
            && (r.Status == "Confirmed" || r.Status == "Seated")
            && r.StartAt == startUtc
            && ((guestPhone != null && r.GuestPhone == guestPhone) || r.GuestName.ToLower() == guestNameKey));
        if (duplicateGuest)
        {
            TempData["ErrorMessage"] = $"{guestName} already has a reservation at {startUtc.ToLocalTime():MMM d, h:mm tt}. Please pick a different date or time.";
            return RedirectToAction(nameof(Index));
        }

        // The table is free for this window unless a booking's OWN window (its real end time, not a
        // fixed two hours) shares time with it. Loaded and compared in memory: legacy rows may have no
        // end time at all, and the policy treats those as the default two-hour stay.
        var clashing = (await _db.ReservationTables
                .Where(rt => rt.TableId == table.TableId
                             && rt.Reservation.RestaurantId == rid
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
        var customer = await _customers.FindOrCreateAsync(restaurant.OrgId, guestName, guestPhone, restaurantId: rid);
        if (customer is { Status: not "Active" })
        {
            TempData["ErrorMessage"] = $"{customer.FullName} is blocked in the customer book — lift the block before taking a booking for them.";
            return RedirectToAction(nameof(Index));
        }

        var reservation = new Reservation
        {
            RestaurantId = rid,
            CustomerId = customer?.CustomerId,
            UserId = userId.Value,
            GuestName = guestName,
            GuestPhone = guestPhone,
            PartySize = partySize,
            StartAt = startUtc,
            EndAt = endUtc,
            Status = "Confirmed",
            Notes = string.IsNullOrWhiteSpace(notes) ? null : InputSanitizer.SanitizeText(notes, 500),
            CreatedAt = DateTime.UtcNow
        };
        _db.Reservations.Add(reservation);
        await _db.SaveChangesAsync();

        _db.ReservationTables.Add(new ReservationTable
        {
            ReservationId = reservation.ReservationId,
            TableId = table.TableId,
            RestaurantId = rid
        });
        table.Status = "Reserved";
        await _db.SaveChangesAsync();

        TempData["SuccessMessage"] = $"{guestName}'s booking was approved for {table.TableNumber} "
            + $"{ReservationPolicy.Window(startUtc, endUtc)}.";
        return RedirectToAction(nameof(Index));
    }

    /// <summary>Approves the arrival: the guests are seated and the table becomes occupied.</summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Seat(int id)
    {
        var restaurant = await ResolveOrNullAsync();
        if (restaurant is null)
        {
            TempData["ErrorMessage"] = await _tenant.GetNoOperableBranchMessageAsync(_tenant.CurrentUserId ?? 0)
                ?? "No branch assigned to your account.";
            return RedirectToAction(nameof(Index));
        }

        var reservation = await _db.Reservations
            .Include(r => r.ReservationTables)
            .FirstOrDefaultAsync(r => r.ReservationId == id && r.RestaurantId == restaurant.RestaurantId);

        if (reservation is null)
        {
            TempData["ErrorMessage"] = "That reservation was not found on this branch.";
            return RedirectToAction(nameof(Index));
        }

        if (reservation.Status is not ("Confirmed" or "Seated"))
        {
            TempData["ErrorMessage"] = $"{reservation.GuestName}'s reservation is {reservation.Status} and can no longer be seated.";
            return RedirectToAction(nameof(Index));
        }

        reservation.Status = "Seated";
        foreach (var rt in reservation.ReservationTables)
        {
            var table = await _db.Tables.FindAsync(rt.TableId);
            if (table is not null) { table.Status = "Occupied"; }
        }

        await _db.SaveChangesAsync();
        TempData["SuccessMessage"] = $"{reservation.GuestName}'s party of {reservation.PartySize} was seated.";
        return RedirectToAction(nameof(Index));
    }

    /// <summary>Closes a seated booking and frees its tables.</summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Complete(int id)
    {
        var restaurant = await ResolveOrNullAsync();
        if (restaurant is null)
        {
            TempData["ErrorMessage"] = await _tenant.GetNoOperableBranchMessageAsync(_tenant.CurrentUserId ?? 0)
                ?? "No branch assigned to your account.";
            return RedirectToAction(nameof(Index));
        }

        var reservation = await _db.Reservations
            .Include(r => r.ReservationTables)
            .FirstOrDefaultAsync(r => r.ReservationId == id && r.RestaurantId == restaurant.RestaurantId);

        if (reservation is null)
        {
            TempData["ErrorMessage"] = "That reservation was not found on this branch.";
            return RedirectToAction(nameof(Index));
        }

        reservation.Status = "Completed";
        foreach (var rt in reservation.ReservationTables)
        {
            var table = await _db.Tables.FindAsync(rt.TableId);
            if (table is not null && table.Status == "Occupied") { table.Status = "Available"; }
        }

        await _db.SaveChangesAsync();
        TempData["SuccessMessage"] = $"{reservation.GuestName}'s reservation was completed.";
        return RedirectToAction(nameof(Index));
    }

    /// <summary>Marks a guest who never turned up and releases the held table.</summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> NoShow(int id)
    {
        var restaurant = await ResolveOrNullAsync();
        if (restaurant is null)
        {
            TempData["ErrorMessage"] = await _tenant.GetNoOperableBranchMessageAsync(_tenant.CurrentUserId ?? 0)
                ?? "No branch assigned to your account.";
            return RedirectToAction(nameof(Index));
        }

        var reservation = await _db.Reservations
            .Include(r => r.ReservationTables)
            .FirstOrDefaultAsync(r => r.ReservationId == id && r.RestaurantId == restaurant.RestaurantId);

        if (reservation is null)
        {
            TempData["ErrorMessage"] = "That reservation was not found on this branch.";
            return RedirectToAction(nameof(Index));
        }

        if (reservation.Status == "Completed" || reservation.Status == "Cancelled")
        {
            TempData["ErrorMessage"] = $"{reservation.GuestName}'s reservation is already {reservation.Status.ToLowerInvariant()}.";
            return RedirectToAction(nameof(Index));
        }

        reservation.Status = "No-show";
        foreach (var rt in reservation.ReservationTables)
        {
            var table = await _db.Tables.FindAsync(rt.TableId);
            if (table is not null && table.Status == "Reserved") { table.Status = "Available"; }
        }

        await _db.SaveChangesAsync();
        TempData["SuccessMessage"] = $"{reservation.GuestName} was marked as a no-show and the table was released.";
        return RedirectToAction(nameof(Index));
    }

    /// <summary>Cancels a booking and releases the held table.</summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Cancel(int id)
    {
        var restaurant = await ResolveOrNullAsync();
        if (restaurant is null)
        {
            TempData["ErrorMessage"] = await _tenant.GetNoOperableBranchMessageAsync(_tenant.CurrentUserId ?? 0)
                ?? "No branch assigned to your account.";
            return RedirectToAction(nameof(Index));
        }

        var reservation = await _db.Reservations
            .Include(r => r.ReservationTables)
            .FirstOrDefaultAsync(r => r.ReservationId == id && r.RestaurantId == restaurant.RestaurantId);

        if (reservation is null)
        {
            TempData["ErrorMessage"] = "That reservation was not found on this branch.";
            return RedirectToAction(nameof(Index));
        }

        if (reservation.Status == "Cancelled")
        {
            TempData["ErrorMessage"] = $"{reservation.GuestName}'s reservation was already cancelled.";
            return RedirectToAction(nameof(Index));
        }

        reservation.Status = "Cancelled";
        foreach (var rt in reservation.ReservationTables)
        {
            var table = await _db.Tables.FindAsync(rt.TableId);
            if (table is not null && table.Status == "Reserved") { table.Status = "Available"; }
        }

        await _db.SaveChangesAsync();
        TempData["SuccessMessage"] = $"{reservation.GuestName}'s reservation was cancelled.";
        return RedirectToAction(nameof(Index));
    }

    private async Task<Restaurant?> ResolveOrNullAsync()
    {
        var userId = _tenant.CurrentUserId;
        return userId is null ? null : await _tenant.ResolveRestaurantAsync(userId.Value);
    }
}
