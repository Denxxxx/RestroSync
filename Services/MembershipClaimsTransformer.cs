using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using RestroSync.Data;

namespace RestroSync.Services;

/// <summary>
/// Adds role claims to the signed-in principal on every authenticated request by reading
/// from the database — the ERD model where memberships are the single source of truth:
///   - platform_admins.user_id  → role "PlatformAdmin" (the admin account is a normal row in
///     `users`; platform_admins just marks who is a platform admin).
///   - organization_members.role → "Owner"
///   - restaurant_members.role   → Manager / Cashier / Kitchen Staff / Inventory Staff
/// This keeps access rights live and avoids storing duplicated ASP.NET Identity roles.
/// </summary>
public class MembershipClaimsTransformer : IClaimsTransformation
{
    private readonly AppDbContext _db;

    public MembershipClaimsTransformer(AppDbContext db)
    {
        _db = db;
    }

    public async Task<ClaimsPrincipal> TransformAsync(ClaimsPrincipal principal)
    {
        if (principal.Identity?.IsAuthenticated != true
            || principal.Identity?.AuthenticationType != AuthSchemes.Tenant)
        {
            return principal;
        }

        var userIdRaw = principal.FindFirstValue(ClaimTypes.NameIdentifier);
        if (!int.TryParse(userIdRaw, out var userId))
        {
            return principal;
        }

        var copy = CloneAndClearRoles(principal);

        // Platform admin — account lives in `users`, marked by a platform_admins row.
        if (await _db.PlatformAdmins.AsNoTracking().AnyAsync(p => p.UserId == userId))
        {
            AddRole(copy, AuthRoles.PlatformAdmin);
        }

        var orgRoles = await _db.OrganizationMembers
            .AsNoTracking()
            .Where(m => m.UserId == userId)
            .Select(m => m.Role)
            .ToListAsync();

        var restaurantRoles = await _db.RestaurantMembers
            .AsNoTracking()
            .Where(m => m.UserId == userId)
            .Select(m => m.Role)
            .ToListAsync();

        foreach (var role in orgRoles)
        {
            AddRole(copy, role);
        }

        foreach (var role in restaurantRoles)
        {
            AddRole(copy, role);
        }

        return copy;
    }

    private static ClaimsPrincipal CloneAndClearRoles(ClaimsPrincipal principal)
    {
        var copy = new ClaimsPrincipal(principal.Identities.Select(i => new ClaimsIdentity(
            i.Claims.Where(c => c.Type != ClaimTypes.Role),
            i.AuthenticationType,
            i.NameClaimType,
            i.RoleClaimType)));
        return copy;
    }

    private static void AddRole(ClaimsPrincipal principal, string role)
    {
        principal.AddIdentity(new ClaimsIdentity(new[]
        {
            new Claim(ClaimTypes.Role, role)
        }));
    }
}
