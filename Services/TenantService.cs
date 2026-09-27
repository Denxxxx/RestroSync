using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using RestroSync.Data;
using RestroSync.Models;

namespace RestroSync.Services;

/// <summary>
/// Resolves which organisation / restaurant branch a signed-in user may operate on.
/// - Organisation owners can access every branch of their own organisation.
/// - Restaurant staff (Manager/Cashier/Kitchen/Inventory) can access the branches
///   they are a member of (via restaurant_members).
/// The "current" branch is remembered in a cookie so an owner can switch between
/// branches; it always falls back to the first accessible branch.
/// </summary>
public class TenantService
{
    public const string RestaurantCookie = "RestroSync.Restaurant";

    private readonly AppDbContext _db;
    private readonly IHttpContextAccessor _http;

    public TenantService(AppDbContext db, IHttpContextAccessor http)
    {
        _db = db;
        _http = http;
    }

    /// <summary>Id of the signed-in user, or null when anonymous.</summary>
    public int? CurrentUserId
    {
        get
        {
            var user = _http.HttpContext?.User;
            if (user?.Identity?.IsAuthenticated != true)
            {
                return null;
            }

            var value = user.FindFirstValue(ClaimTypes.NameIdentifier);
            return int.TryParse(value, out var id) ? id : null;
        }
    }

    public HttpContext? Context => _http.HttpContext;

    /// <summary>
    /// Resolves the area a signed-in user belongs to: platform admins (marked by a
    /// platform_admins row) → Admin, organisation owners → Owner, then the highest restaurant
    /// role → Manager / CashierStaff / KitchenStaff / InventoryStaff. Each staff role has its own
    /// area, and a person holding several staff roles lands on the first match in this order:
    /// Cashier, Kitchen, Inventory (the others stay reachable by URL — authorisation is by role).
    /// Returns null when the account has no membership at all. Single source of truth for
    /// "where does this user belong?" — used by the login redirect, the public-page guard that
    /// keeps signed-in users off the landing page, and the profile page's area chrome.
    /// </summary>
    public async Task<string?> ResolveHomeAreaAsync(int userId)
    {
        if (await _db.PlatformAdmins.AsNoTracking().AnyAsync(p => p.UserId == userId))
        {
            return AuthAreas.Admin;
        }

        var orgRole = await _db.OrganizationMembers
            .Where(m => m.UserId == userId)
            .Select(m => m.Role)
            .FirstOrDefaultAsync();

        if (orgRole == AuthRoles.Owner)
        {
            return AuthAreas.Owner;
        }

        var restaurantRoles = await _db.RestaurantMembers
            .Where(m => m.UserId == userId)
            .Select(m => m.Role)
            .ToListAsync();

        if (restaurantRoles.Contains(AuthRoles.Manager))
        {
            return AuthAreas.Manager;
        }

        if (restaurantRoles.Contains(AuthRoles.Cashier))
        {
            return AuthAreas.CashierStaff;
        }

        if (restaurantRoles.Contains(AuthRoles.KitchenStaff))
        {
            return AuthAreas.KitchenStaff;
        }

        if (restaurantRoles.Contains(AuthRoles.InventoryStaff))
        {
            return AuthAreas.InventoryStaff;
        }

        return null;
    }

    /// <summary>The organisation this user belongs to (owned, or via a restaurant membership).</summary>
    public async Task<Organization?> GetOrgForUserAsync(int userId)
    {
        var owned = await _db.OrganizationMembers
            .Where(m => m.UserId == userId)
            .Select(m => m.Organization)
            .FirstOrDefaultAsync();
        if (owned is not null)
        {
            return owned;
        }

        return await _db.RestaurantMembers
            .Where(m => m.UserId == userId)
            .Select(m => m.Restaurant.Organization)
            .FirstOrDefaultAsync();
    }

    /// <summary>
    /// Ids of every restaurant branch the user may OPERATE on. By default only ACTIVE
    /// branches are returned: deactivating a branch keeps its memberships intact (so its
    /// staff can still sign in) but removes the branch from every operational path, which
    /// is what blocks them from doing any work on it.
    /// Pass <paramref name="activeOnly"/> = false for pure membership checks.
    /// </summary>
    public async Task<List<int>> GetAccessibleRestaurantIdsAsync(int userId, bool activeOnly = true)
    {
        var memberIds = await _db.RestaurantMembers
            .Where(m => m.UserId == userId)
            .Select(m => m.RestaurantId)
            .ToListAsync();

        var orgIds = await _db.OrganizationMembers
            .Where(m => m.UserId == userId)
            .Select(m => m.OrgId)
            .ToListAsync();

        var orgRestaurantIds = new List<int>();
        if (orgIds.Count > 0)
        {
            orgRestaurantIds = await _db.Restaurants
                .Where(r => orgIds.Contains(r.OrgId))
                .Select(r => r.RestaurantId)
                .ToListAsync();
        }

        var ids = memberIds.Union(orgRestaurantIds).ToList();
        if (ids.Count == 0 || !activeOnly)
        {
            return ids;
        }

        // A deactivated branch is not an operable branch — even for its owner.
        return await _db.Restaurants
            .Where(r => ids.Contains(r.RestaurantId) && r.Status == "Active")
            .Select(r => r.RestaurantId)
            .ToListAsync();
    }

    public async Task<List<Restaurant>> GetAccessibleRestaurantsAsync(int userId)
    {
        var ids = await GetAccessibleRestaurantIdsAsync(userId);
        if (ids.Count == 0)
        {
            return new List<Restaurant>();
        }

        return await _db.Restaurants
            .AsNoTracking()
            .Where(r => ids.Contains(r.RestaurantId))
            .OrderBy(r => r.RestaurantName)
            .ToListAsync();
    }

    /// <summary>True when the user may operate on the given restaurant branch (active branches only).</summary>
    public async Task<bool> HasAccessToRestaurantAsync(int userId, int restaurantId, bool activeOnly = true)
    {
        var ids = await GetAccessibleRestaurantIdsAsync(userId, activeOnly);
        return ids.Contains(restaurantId);
    }

    /// <summary>
    /// The restaurant the user is currently working on: the cookie value if still an
    /// operable (active) branch, otherwise their first active branch (or null).
    /// </summary>
    public async Task<int?> ResolveRestaurantIdAsync(int userId)
    {
        var ids = await GetAccessibleRestaurantIdsAsync(userId);
        if (ids.Count == 0)
        {
            return null;
        }

        var raw = _http.HttpContext?.Request.Cookies[RestaurantCookie];
        if (int.TryParse(raw, out var cookieId) && ids.Contains(cookieId))
        {
            return cookieId;
        }

        return ids[0];
    }

    /// <summary>
    /// The active branch the user operates on, or null when they have none (including when
    /// their only branch was deactivated by the owner).</summary>
    public async Task<Restaurant?> ResolveRestaurantAsync(int userId)
    {
        var id = await ResolveRestaurantIdAsync(userId);
        if (id is null)
        {
            return null;
        }

        // Belt-and-braces: never hand back a deactivated branch, even if something raced
        // between resolving the id and reading the row.
        return await _db.Restaurants
            .AsNoTracking()
            .FirstOrDefaultAsync(r => r.RestaurantId == id.Value && r.Status == "Active");
    }

    /// <summary>
    /// The ORGANISATION (tenant) the user is working in — the tenant boundary for anything shared
    /// across branches (the CRM, org-wide reporting). Resolved from the active branch, so a manager
    /// or owner always sees the org of the branch they are standing in. When there is no operable
    /// branch it falls back to an organisation the user OWNS, so an owner is never locked out of
    /// org-level pages by a deactivated branch.
    /// </summary>
    public async Task<int?> ResolveOrgIdAsync(int userId)
    {
        var restaurant = await ResolveRestaurantAsync(userId);
        if (restaurant is not null)
        {
            return restaurant.OrgId;
        }

        return await _db.OrganizationMembers
            .AsNoTracking()
            .Where(m => m.UserId == userId && m.Role == AuthRoles.Owner)
            .Select(m => (int?)m.OrgId)
            .FirstOrDefaultAsync();
    }

    /// <summary>
    /// Explains why the user has no operable branch right now. Returns null when they DO
    /// have an active branch. Used by the Manager/Staff areas to show a friendly message
    /// instead of a blank page when the owner deactivates their branch.
    /// </summary>
    public async Task<string?> GetNoOperableBranchMessageAsync(int userId)
    {
        if ((await GetAccessibleRestaurantIdsAsync(userId)).Count > 0)
        {
            return null;
        }

        var allMemberships = await GetAccessibleRestaurantIdsAsync(userId, activeOnly: false);
        return allMemberships.Count > 0
            ? "The branch you are assigned to has been deactivated by the owner. You can still sign in to your account, but no operations are allowed on this branch until it is reactivated."
            : "No branch is assigned to your account yet. Ask the owner to add you to a branch.";
    }

    /// <summary>Remembers the branch the user is currently working on.</summary>
    public void SetCurrentRestaurant(int restaurantId)
    {
        if (_http.HttpContext is null)
        {
            return;
        }

        _http.HttpContext.Response.Cookies.Append(
            RestaurantCookie, restaurantId.ToString(),
            new CookieOptions
            {
                HttpOnly = true,
                SameSite = SameSiteMode.Lax,
                IsEssential = true,
                Secure = _http.HttpContext.Request.IsHttps,
                Expires = DateTimeOffset.UtcNow.AddYears(1)
            });
    }
}
