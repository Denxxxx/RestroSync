using Microsoft.EntityFrameworkCore;
using RestroSync.Data;
using RestroSync.Models;

namespace RestroSync.Services;

/// <summary>
/// The ONE way a CRM customer is matched or created, shared by the till, both booking boards and the
/// Manager CRM pages — so they can never invent different rules for the same guest.
///
/// Rules that keep the CRM usable:
/// * A record is only created when the guest gives a PHONE or an EMAIL. A bare name ("Ana", typed on a
///   take-away bill) must never fill the CRM with one-off rows — those sales stay anonymous.
/// * The phone is the identity key, normalized to 11 digits, and uniqueness is per ORGANISATION:
///   the same person may be a customer of two different restaurant groups on this platform.
/// * An existing record is only ever FILLED IN, never overwritten — a typo typed at the till must not
///   rename a guest who already has a good name on file.
/// </summary>
public sealed class CustomerDirectory
{
    private readonly AppDbContext _db;

    public CustomerDirectory(AppDbContext db)
    {
        _db = db;
    }

    /// <summary>
    /// Finds the organisation's customer by phone (then email), or creates one. Returns null when
    /// neither was given — the caller then simply leaves the order/booking unlinked.
    /// </summary>
    public async Task<Customer?> FindOrCreateAsync(
        int orgId,
        string? name,
        string? phone,
        string? email = null,
        int? restaurantId = null)
    {
        var normalizedPhone = ContactPolicy.NormalizePhone(phone);
        var cleanEmail = string.IsNullOrWhiteSpace(email) ? null : InputSanitizer.SanitizeEmail(email);

        if (normalizedPhone is null && cleanEmail is null)
        {
            return null;
        }

        Customer? customer = null;

        if (normalizedPhone is not null)
        {
            customer = await _db.Customers
                .FirstOrDefaultAsync(c => c.OrgId == orgId && c.Phone == normalizedPhone);
        }

        if (customer is null && cleanEmail is not null)
        {
            customer = await _db.Customers
                .FirstOrDefaultAsync(c => c.OrgId == orgId && c.Email == cleanEmail);
        }

        var now = DateTime.UtcNow;
        var (firstName, lastName) = ContactPolicy.SplitName(name);

        if (customer is null)
        {
            customer = new Customer
            {
                OrgId = orgId,
                FirstName = firstName.Length > 0 ? firstName : "Guest",
                LastName = lastName,
                Phone = normalizedPhone,
                Email = cleanEmail,
                HomeRestaurantId = restaurantId,
                Status = "Active",
                FirstSeenAt = now,
                LastSeenAt = now,
                CreatedAt = now
            };

            _db.Customers.Add(customer);
            await _db.SaveChangesAsync();
            return customer;
        }

        // Fill blanks only — see the class comment.
        if (string.IsNullOrWhiteSpace(customer.FirstName) && firstName.Length > 0)
        {
            customer.FirstName = firstName;
        }

        if (string.IsNullOrWhiteSpace(customer.LastName) && !string.IsNullOrWhiteSpace(lastName))
        {
            customer.LastName = lastName;
        }

        if (customer.Phone is null && normalizedPhone is not null)
        {
            customer.Phone = normalizedPhone;
        }

        if (customer.Email is null && cleanEmail is not null)
        {
            customer.Email = cleanEmail;
        }

        // The branch they were last served at, kept as the "usual branch" until they visit another.
        if (restaurantId is not null && customer.HomeRestaurantId != restaurantId)
        {
            customer.HomeRestaurantId = restaurantId;
        }

        customer.LastSeenAt = now;
        customer.UpdatedAt = now;

        // LastSeenAt always moves, so there is always something to persist in this round trip.
        await _db.SaveChangesAsync();
        return customer;
    }

    /// <summary>
    /// The customer a booking belongs to, so opening an order on that booking inherits it even when
    /// the cashier types nothing. Null when the booking has no CRM record.
    /// </summary>
    public async Task<Customer?> ForReservationAsync(int orgId, int? reservationId)
    {
        if (reservationId is null)
        {
            return null;
        }

        return await _db.Reservations
            .AsNoTracking()
            .Where(r => r.ReservationId == reservationId && r.CustomerId != null)
            .Select(r => r.Customer)
            .FirstOrDefaultAsync(c => c != null && c.OrgId == orgId);
    }
}
