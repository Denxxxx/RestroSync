using System.Security.Claims;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;
using RestroSync.Models;

namespace RestroSync.Services;

/// <summary>
/// Custom claims factory for tenant users. The default ASP.NET Identity factory reads
/// user claims AND roles from the database on every sign-in (GetClaimsAsync / GetRolesAsync),
/// which would require the aspnet* role/claim tables that RestroSync does not use.
/// This factory only emits the identity's own claims (user id, name/email, security stamp);
/// role claims are added later by <see cref="MembershipClaimsTransformer"/> from the
/// organization_members / restaurant_members tables (the ERD role source).
/// </summary>
public class TenantUserClaimsPrincipalFactory : IUserClaimsPrincipalFactory<ApplicationUser>
{
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly IdentityOptions _options;

    public TenantUserClaimsPrincipalFactory(
        UserManager<ApplicationUser> userManager,
        IOptions<IdentityOptions> optionsAccessor)
    {
        _userManager = userManager;
        _options = optionsAccessor.Value;
    }

    public async Task<ClaimsPrincipal> CreateAsync(ApplicationUser user)
    {
        if (user == null)
        {
            throw new ArgumentNullException(nameof(user));
        }

        var id = new ClaimsIdentity(
            IdentityConstants.ApplicationScheme,
            _options.ClaimsIdentity.UserNameClaimType,
            _options.ClaimsIdentity.RoleClaimType);

        id.AddClaim(new Claim(_options.ClaimsIdentity.UserIdClaimType, user.Id.ToString()));

        var userName = user.Email ?? user.Id.ToString();
        id.AddClaim(new Claim(_options.ClaimsIdentity.UserNameClaimType, userName));

        if (!string.IsNullOrEmpty(user.Email))
        {
            id.AddClaim(new Claim(ClaimTypes.Email, user.Email));
        }

        if (!string.IsNullOrEmpty(user.SecurityStamp))
        {
            id.AddClaim(new Claim(_options.ClaimsIdentity.SecurityStampClaimType, user.SecurityStamp));
        }

        return new ClaimsPrincipal(id);
    }
}
