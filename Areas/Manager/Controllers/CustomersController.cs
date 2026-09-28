using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using RestroSync.Data;
using RestroSync.Models;
using RestroSync.Models.ViewModels;
using RestroSync.Services;

namespace RestroSync.Areas.Manager.Controllers;

/// <summary>
/// The CRM. Customers belong to the ORGANISATION, so this page is org-scoped (not branch-scoped): a
/// guest who visits two branches is ONE row here, with every branch they have been served at shown.
///
/// Every figure in the list (visits, spend, last visit, branches) is aggregated live from the linked
/// orders and bookings, so it can never drift out of date — nothing is cached on the customer row.
/// </summary>
[Authorize(Roles = "Manager,Owner")]
[Area("Manager")]
public class CustomersController : Controller
{
    /// <summary>A guest with no visit for this long counts as lapsed (segment).</summary>
    private const int LapsedDays = 90;

    /// <summary>How far back the "new" segment reaches.</summary>
    private const int NewDays = 30;

    private readonly AppDbContext _db;
    private readonly TenantService _tenant;
    private readonly LoyaltyService _loyalty;

    public CustomersController(AppDbContext db, TenantService tenant, LoyaltyService loyalty)
    {
        _db = db;
        _tenant = tenant;
        _loyalty = loyalty;
    }

    // ------------------------------------------------------------------ list

    public async Task<IActionResult> Index(string? segment = "all")
    {
        var (restaurant, orgId) = await ResolveAsync();
        if (restaurant is null || orgId is null)
        {
            ViewData["NoBranchMessage"] = await _tenant.GetNoOperableBranchMessageAsync(_tenant.CurrentUserId ?? 0);
            return View("NoBranch");
        }

        segment = string.IsNullOrWhiteSpace(segment) ? "all" : segment.ToLowerInvariant();

        var branches = await _db.Restaurants.AsNoTracking()
            .Where(r => r.OrgId == orgId.Value)
            .OrderBy(r => r.RestaurantName)
            .Select(r => new CustomerBranchOption { RestaurantId = r.RestaurantId, Name = r.RestaurantName })
            .ToListAsync();

        var branchIds = branches.Select(b => b.RestaurantId).ToList();
        var branchNames = branches.ToDictionary(b => b.RestaurantId, b => b.Name);

        var customers = await _db.Customers.AsNoTracking()
            .Where(c => c.OrgId == orgId.Value)
            .OrderByDescending(c => c.LastSeenAt)
            .ThenBy(c => c.FirstName)
            .ToListAsync();

        // Settled bills per customer — the money side of the relationship.
        var settled = await _db.Orders.AsNoTracking()
            .Where(o => branchIds.Contains(o.RestaurantId)
                        && o.CustomerId != null
                        && (o.Status == "Paid" || o.Status == "Completed"))
            .GroupBy(o => o.CustomerId!.Value)
            .Select(g => new
            {
                CustomerId = g.Key,
                Visits = g.Count(),
                Spend = g.Sum(o => o.Total),
                Last = (DateTime?)g.Max(o => o.CreatedAt)
            })
            .ToListAsync();

        // Bookings per customer — a guest who only ever books still has a history here.
        var bookings = await _db.Reservations.AsNoTracking()
            .Where(r => branchIds.Contains(r.RestaurantId) && r.CustomerId != null)
            .GroupBy(r => r.CustomerId!.Value)
            .Select(g => new
            {
                CustomerId = g.Key,
                Count = g.Count(),
                Last = (DateTime?)g.Max(r => r.StartAt)
            })
            .ToListAsync();

        // Which branches have they actually been served at (bills AND bookings)?
        var orderBranches = await _db.Orders.AsNoTracking()
            .Where(o => branchIds.Contains(o.RestaurantId) && o.CustomerId != null)
            .Select(o => new CustomerBranchPair { CustomerId = o.CustomerId!.Value, RestaurantId = o.RestaurantId })
            .Distinct()
            .ToListAsync();

        var bookingBranches = await _db.Reservations.AsNoTracking()
            .Where(r => branchIds.Contains(r.RestaurantId) && r.CustomerId != null)
            .Select(r => new CustomerBranchPair { CustomerId = r.CustomerId!.Value, RestaurantId = r.RestaurantId })
            .Distinct()
            .ToListAsync();

        // Loyalty balances, summed from the ledger exactly like the other figures — never a stored
        // number, so a points column can never disagree with the bills that produced it.
        var pointsByCustomer = (await _db.LoyaltyEntries.AsNoTracking()
                .Where(e => e.OrgId == orgId.Value)
                .GroupBy(e => e.CustomerId)
                .Select(g => new { CustomerId = g.Key, Points = g.Sum(e => e.Points) })
                .ToListAsync())
            .ToDictionary(p => p.CustomerId, p => p.Points);

        var settledByCustomer = settled.ToDictionary(s => s.CustomerId);
        var bookingsByCustomer = bookings.ToDictionary(b => b.CustomerId);
        var visited = BuildBranchMap(orderBranches.Concat(bookingBranches));

        var rows = customers.Select(c =>
        {
            settledByCustomer.TryGetValue(c.CustomerId, out var money);
            bookingsByCustomer.TryGetValue(c.CustomerId, out var booked);
            pointsByCustomer.TryGetValue(c.CustomerId, out var loyaltyPoints);

            return new CustomerRow
            {
                CustomerId = c.CustomerId,
                FullName = c.FullName,
                Phone = c.Phone,
                Email = c.Email,
                Tags = c.Tags,
                Birthday = c.Birthday,
                HomeRestaurantId = c.HomeRestaurantId,
                Notes = c.Notes,
                MarketingOptIn = c.MarketingOptIn,
                Status = c.Status,
                UsualBranch = c.HomeRestaurantId is int home && branchNames.TryGetValue(home, out var homeName)
                    ? homeName
                    : null,
                Branches = visited.TryGetValue(c.CustomerId, out var ids)
                    ? ids.Where(branchNames.ContainsKey).Select(id => branchNames[id]).OrderBy(n => n).ToList()
                    : new List<string>(),
                Visits = money?.Visits ?? 0,
                Bookings = booked?.Count ?? 0,
                Spend = money?.Spend ?? 0m,
                Points = loyaltyPoints,
                LastVisitAt = Later(money?.Last, booked?.Last),
                FirstSeenAt = c.FirstSeenAt
            };
        }).ToList();

        var utcNow = DateTime.UtcNow;
        var monthStart = new DateTime(utcNow.Year, utcNow.Month, 1, 0, 0, 0, DateTimeKind.Utc);

        var filtered = segment switch
        {
            "new" => rows.Where(r => r.FirstSeenAt is DateTime first && first >= utcNow.AddDays(-NewDays)).ToList(),
            "repeat" => rows.Where(r => r.Visits >= 2).ToList(),
            "lapsed" => rows.Where(r => r.IsLapsed(LapsedDays, utcNow)).ToList(),
            "top" => rows.Where(r => r.Spend > 0).OrderByDescending(r => r.Spend).ToList(),
            "opted-in" => rows.Where(r => r.MarketingOptIn).ToList(),
            "blocked" => rows.Where(r => !string.Equals(r.Status, "Active", StringComparison.OrdinalIgnoreCase)).ToList(),
            _ => rows
        };

        ViewData["Restaurant"] = restaurant;
        ViewData["HasRestaurant"] = true;
        ViewData["ActiveMenu"] = "Customers";

        return View(new CustomerListViewModel
        {
            HasRestaurant = true,
            Restaurant = restaurant,
            Segment = segment,
            Customers = filtered,
            Branches = branches,
            TotalCount = rows.Count,
            NewThisMonth = rows.Count(r => r.FirstSeenAt is DateTime first && first >= monthStart),
            RepeatCount = rows.Count(r => r.Visits >= 2),
            OptedInCount = rows.Count(r => r.MarketingOptIn),
            BlockedCount = rows.Count(r => !string.Equals(r.Status, "Active", StringComparison.OrdinalIgnoreCase)),
            TotalSpend = rows.Sum(r => r.Spend)
        });
    }

    // ---------------------------------------------------------------- create

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(string firstName, string? lastName, string? phone, string? email,
        string? birthday, string? tags, bool marketingOptIn, string? notes, int? homeRestaurantId)
    {
        var (restaurant, orgId) = await ResolveAsync();
        if (restaurant is null || orgId is null) { return RedirectToAction(nameof(Index)); }

        var problem = await ValidateAsync(orgId.Value, null, firstName, lastName, phone, email);
        if (problem is not null)
        {
            TempData["ErrorMessage"] = problem;
            return RedirectToAction(nameof(Index));
        }

        var (cleanFirst, cleanLast) = ContactPolicy.SplitName($"{firstName} {lastName}".Trim());

        var customer = new Customer
        {
            OrgId = orgId.Value,
            FirstName = cleanFirst,
            LastName = cleanLast,
            Phone = ContactPolicy.NormalizePhone(phone),
            Email = string.IsNullOrWhiteSpace(email) ? null : InputSanitizer.SanitizeEmail(email),
            Birthday = ParseDate(birthday),
            Tags = Clean(tags, 200),
            MarketingOptIn = marketingOptIn,
            Notes = Clean(notes, 500),
            HomeRestaurantId = await ValidBranchAsync(orgId.Value, homeRestaurantId),
            Status = "Active",
            FirstSeenAt = DateTime.UtcNow,
            CreatedAt = DateTime.UtcNow
        };

        _db.Customers.Add(customer);
        await _db.SaveChangesAsync();

        TempData["SuccessMessage"] = $"{customer.FullName} was added to the customer book.";
        return RedirectToAction(nameof(Details), new { id = customer.CustomerId });
    }

    // ------------------------------------------------------------------ edit

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(int id, string firstName, string? lastName, string? phone, string? email,
        string? birthday, string? tags, bool marketingOptIn, string? notes, int? homeRestaurantId)
    {
        var (restaurant, orgId) = await ResolveAsync();
        if (restaurant is null || orgId is null) { return RedirectToAction(nameof(Index)); }

        var customer = await _db.Customers.FirstOrDefaultAsync(c => c.CustomerId == id && c.OrgId == orgId.Value);
        if (customer is null)
        {
            TempData["ErrorMessage"] = "That customer was not found in your organisation.";
            return RedirectToAction(nameof(Index));
        }

        var problem = await ValidateAsync(orgId.Value, customer.CustomerId, firstName, lastName, phone, email);
        if (problem is not null)
        {
            TempData["ErrorMessage"] = problem;
            return RedirectToAction(nameof(Details), new { id });
        }

        var (cleanFirst, cleanLast) = ContactPolicy.SplitName($"{firstName} {lastName}".Trim());

        customer.FirstName = cleanFirst;
        customer.LastName = cleanLast;
        customer.Phone = ContactPolicy.NormalizePhone(phone);
        customer.Email = string.IsNullOrWhiteSpace(email) ? null : InputSanitizer.SanitizeEmail(email);
        customer.Birthday = ParseDate(birthday);
        customer.Tags = Clean(tags, 200);
        customer.MarketingOptIn = marketingOptIn;
        customer.Notes = Clean(notes, 500);
        customer.HomeRestaurantId = await ValidBranchAsync(orgId.Value, homeRestaurantId);
        customer.UpdatedAt = DateTime.UtcNow;

        await _db.SaveChangesAsync();

        TempData["SuccessMessage"] = $"{customer.FullName}'s details were updated.";
        return RedirectToAction(nameof(Details), new { id });
    }

    /// <summary>Blocks or re-activates a guest. They are never deleted — sales history points at them.</summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ToggleStatus(int id)
    {
        var (restaurant, orgId) = await ResolveAsync();
        if (restaurant is null || orgId is null) { return RedirectToAction(nameof(Index)); }

        var customer = await _db.Customers.FirstOrDefaultAsync(c => c.CustomerId == id && c.OrgId == orgId.Value);
        if (customer is null)
        {
            TempData["ErrorMessage"] = "That customer was not found in your organisation.";
            return RedirectToAction(nameof(Index));
        }

        var blocking = string.Equals(customer.Status, "Active", StringComparison.OrdinalIgnoreCase);
        customer.Status = blocking ? "Blocked" : "Active";
        customer.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync();

        TempData["SuccessMessage"] = blocking
            ? $"{customer.FullName} was blocked — they are now flagged on the till and booking screens."
            : $"{customer.FullName} is active again.";
        return RedirectToAction(nameof(Details), new { id });
    }

    // --------------------------------------------------------------- profile

    public async Task<IActionResult> Details(int id)
    {
        var (restaurant, orgId) = await ResolveAsync();
        if (restaurant is null || orgId is null)
        {
            ViewData["NoBranchMessage"] = await _tenant.GetNoOperableBranchMessageAsync(_tenant.CurrentUserId ?? 0);
            return View("NoBranch");
        }

        var customer = await _db.Customers.AsNoTracking()
            .FirstOrDefaultAsync(c => c.CustomerId == id && c.OrgId == orgId.Value);
        if (customer is null)
        {
            TempData["ErrorMessage"] = "That customer was not found in your organisation.";
            return RedirectToAction(nameof(Index));
        }

        var branches = await _db.Restaurants.AsNoTracking()
            .Where(r => r.OrgId == orgId.Value)
            .OrderBy(r => r.RestaurantName)
            .Select(r => new CustomerBranchOption { RestaurantId = r.RestaurantId, Name = r.RestaurantName })
            .ToListAsync();

        var branchNames = branches.ToDictionary(b => b.RestaurantId, b => b.Name);

        var orders = await _db.Orders.AsNoTracking()
            .Where(o => o.CustomerId == id)
            .Include(o => o.Items).ThenInclude(i => i.MenuItem)
            .OrderByDescending(o => o.CreatedAt)
            .ToListAsync();

        var bookings = await _db.Reservations.AsNoTracking()
            .Where(r => r.CustomerId == id)
            .OrderByDescending(r => r.StartAt)
            .ToListAsync();

        var settled = orders.Where(o => o.Status is "Paid" or "Completed").ToList();
        var spend = settled.Sum(o => o.Total);

        var favourites = settled
            .SelectMany(o => o.Items)
            .GroupBy(i => i.MenuItem?.MenuName ?? "—")
            .Select(g => new CustomerFavouriteRow
            {
                Name = g.Key,
                Quantity = g.Sum(i => i.Qty),
                Spend = g.Sum(i => i.Subtotal)
            })
            .OrderByDescending(f => f.Quantity)
            .Take(5)
            .ToList();

        var visitedNames = orders.Select(o => o.RestaurantId)
            .Concat(bookings.Select(b => b.RestaurantId))
            .Distinct()
            .Where(branchNames.ContainsKey)
            .Select(id2 => branchNames[id2])
            .OrderBy(n => n)
            .ToList();

        var lastOrder = settled.Count > 0 ? settled.Max(o => o.CreatedAt) : (DateTime?)null;
        var lastBooking = bookings.Count > 0 ? bookings.Max(b => b.StartAt) : (DateTime?)null;
        var lastVisit = Later(lastOrder, lastBooking);
        var firstVisit = Earlier(customer.FirstSeenAt, Earlier(lastOrder, lastBooking));

        // The guest's whole ledger — small by nature (one row per settled bill, plus adjustments).
        var loyaltyEntries = await _db.LoyaltyEntries.AsNoTracking()
            .Where(e => e.CustomerId == id)
            .OrderByDescending(e => e.CreatedAt)
            .ToListAsync();

        ViewData["Restaurant"] = restaurant;
        ViewData["HasRestaurant"] = true;
        ViewData["ActiveMenu"] = "Customers";

        return View(new CustomerProfileViewModel
        {
            HasRestaurant = true,
            Restaurant = restaurant,
            Customer = customer,
            UsualBranch = customer.HomeRestaurantId is int home && branchNames.TryGetValue(home, out var homeName)
                ? homeName
                : null,
            Branches = visitedNames,
            Visits = settled.Count,
            Spend = spend,
            AverageTicket = settled.Count > 0 ? Math.Round(spend / settled.Count, 2) : 0m,
            FirstVisitAt = firstVisit,
            LastVisitAt = lastVisit,
            Orders = orders.Select(o => new CustomerOrderRow
            {
                OrderId = o.OrderId,
                OrderNumber = o.OrderNumber,
                CreatedAt = o.CreatedAt,
                Branch = branchNames.TryGetValue(o.RestaurantId, out var bn) ? bn : "—",
                OrderType = o.OrderType,
                Status = o.Status,
                PaymentMethod = o.PaymentMethod,
                Total = o.Total
            }).ToList(),
            Bookings = bookings.Select(b => new CustomerBookingRow
            {
                ReservationId = b.ReservationId,
                StartAt = b.StartAt,
                EndAt = ReservationPolicy.EndOf(b.StartAt, b.EndAt),
                Branch = branchNames.TryGetValue(b.RestaurantId, out var bn) ? bn : "—",
                PartySize = b.PartySize,
                Status = b.Status
            }).ToList(),
            Favourites = favourites,
            Points = loyaltyEntries.Sum(e => e.Points),
            LifetimeEarned = loyaltyEntries.Where(e => e.Points > 0).Sum(e => e.Points),
            LifetimeRedeemed = -loyaltyEntries.Where(e => e.Points < 0).Sum(e => e.Points),
            LifetimeRedeemedValue = loyaltyEntries.Sum(e => e.PesoValue ?? 0m),
            LoyaltyEntries = loyaltyEntries.Take(15).Select(e => new CustomerLoyaltyRow
            {
                CreatedAt = e.CreatedAt,
                EntryType = e.EntryType,
                Points = e.Points,
                PesoValue = e.PesoValue,
                NetSpend = e.NetSpend,
                Reason = e.Reason
            }).ToList(),
            BranchesOptions = branches
        });
    }

    /// <summary>
    /// A manager's correction or goodwill. Signed — a negative number takes points away — and it can
    /// never leave a negative balance. Goes through LoyaltyService so the same rules apply as at the
    /// till, and writes an ADJUST row rather than editing history.
    /// </summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> AdjustLoyalty(int id, int points, string? reason)
    {
        var (restaurant, orgId) = await ResolveAsync();
        if (restaurant is null || orgId is null) { return RedirectToAction(nameof(Index)); }

        var problem = await _loyalty.AdjustAsync(orgId.Value, id, points, reason);
        if (problem is not null)
        {
            TempData["ErrorMessage"] = problem;
            return RedirectToAction(nameof(Details), new { id });
        }

        TempData["SuccessMessage"] = points > 0
            ? $"{points} point(s) were added to the guest's loyalty balance."
            : $"{Math.Abs(points)} point(s) were taken off the guest's loyalty balance.";
        return RedirectToAction(nameof(Details), new { id });
    }

    // --------------------------------------------------------------- helpers

    /// <summary>The branch the operator is standing in — and the organisation that owns the CRM data.</summary>
    private async Task<(Restaurant? Restaurant, int? OrgId)> ResolveAsync()
    {
        var userId = _tenant.CurrentUserId;
        if (userId is null) { return (null, null); }

        var restaurant = await _tenant.ResolveRestaurantAsync(userId.Value);
        return restaurant is null ? (null, null) : (restaurant, restaurant.OrgId);
    }

    /// <summary>
    /// Shared create/edit validation. Names are letters-only, the phone is optional but must be 11
    /// digits, and BOTH phone and email are unique per ORGANISATION — never globally, because another
    /// tenant on the platform may legitimately serve the same person.
    /// </summary>
    private async Task<string?> ValidateAsync(int orgId, int? customerId, string firstName, string? lastName,
        string? phone, string? email)
    {
        var full = $"{firstName} {lastName}".Trim();

        if (string.IsNullOrWhiteSpace(firstName))
        {
            return "A first name is required.";
        }

        if (ContactPolicy.NameProblem(full, required: true) is string nameProblem)
        {
            return nameProblem;
        }

        if (ContactPolicy.PhoneProblem(phone) is string phoneProblem)
        {
            return phoneProblem;
        }

        var normalized = ContactPolicy.NormalizePhone(phone);
        if (normalized is not null)
        {
            var clash = await _db.Customers.AsNoTracking()
                .FirstOrDefaultAsync(c => c.OrgId == orgId
                                          && c.Phone == normalized
                                          && (customerId == null || c.CustomerId != customerId));

            if (clash is not null)
            {
                return $"{clash.FullName} already uses {normalized} — open that customer instead of adding a duplicate.";
            }
        }

        if (!string.IsNullOrWhiteSpace(email))
        {
            var cleanEmail = InputSanitizer.SanitizeEmail(email);
            if (!cleanEmail.Contains('@') || cleanEmail.StartsWith('@') || cleanEmail.EndsWith('@'))
            {
                return "Enter a valid email address, or leave the field blank.";
            }

            var clash = await _db.Customers.AsNoTracking()
                .FirstOrDefaultAsync(c => c.OrgId == orgId
                                          && c.Email == cleanEmail
                                          && (customerId == null || c.CustomerId != customerId));

            if (clash is not null)
            {
                return $"{clash.FullName} already uses {cleanEmail} — open that customer instead of adding a duplicate.";
            }
        }

        return null;
    }

    /// <summary>A branch of THIS organisation, or null — never another tenant's branch.</summary>
    private async Task<int?> ValidBranchAsync(int orgId, int? restaurantId) =>
        restaurantId is int id && await _db.Restaurants.AnyAsync(r => r.RestaurantId == id && r.OrgId == orgId)
            ? id
            : null;

    private static Dictionary<int, HashSet<int>> BuildBranchMap(IEnumerable<CustomerBranchPair> pairs)
    {
        var map = new Dictionary<int, HashSet<int>>();

        foreach (var pair in pairs)
        {
            if (!map.TryGetValue(pair.CustomerId, out var set))
            {
                set = new HashSet<int>();
                map[pair.CustomerId] = set;
            }

            set.Add(pair.RestaurantId);
        }

        return map;
    }

    private static DateTime? Later(DateTime? a, DateTime? b) =>
        a is null ? b : b is null ? a : (a > b ? a : b);

    private static DateTime? Earlier(DateTime? a, DateTime? b) =>
        a is null ? b : b is null ? a : (a < b ? a : b);

    private static DateTime? ParseDate(string? value) =>
        DateTime.TryParse(value, out var parsed) ? DateTime.SpecifyKind(parsed.Date, DateTimeKind.Utc) : null;

    private static string? Clean(string? value, int maxLength) =>
        string.IsNullOrWhiteSpace(value) ? null : InputSanitizer.SanitizeText(value, maxLength);

    /// <summary>(customer, branch) pair used to work out which branches a guest has visited.</summary>
    private sealed class CustomerBranchPair
    {
        public int CustomerId { get; set; }

        public int RestaurantId { get; set; }
    }
}
