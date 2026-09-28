using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using RestroSync.Data;
using RestroSync.Models;
using RestroSync.Services;

namespace RestroSync.Controllers;

/// <summary>
/// The ONE shared login page for the whole product. Every account — platform administrator,
/// business owner and staff — is a row in the `users` table signed in with ASP.NET Core
/// Identity. The platform_admins table marks which users are platform administrators (role
/// separation); tenant roles come from organisation/restaurant memberships. All roles are
/// derived from these tables, never stored as Identity roles.
///
/// The actions carry EXPLICIT route templates ("Login" / "Logout") instead of relying on the
/// conventional {controller}/{action} pattern. Without them the controller's own name would
/// expose them a second time at /RestroSync/Login, because the class is called
/// "RestroSyncController" — the only canonical URLs are /Login and /Logout.
/// </summary>
public class RestroSyncController : Controller
{
    /// <summary>
    /// How long a "Remember me" sign-in lasts on the device. Without it the cookie is a
    /// session cookie (gone when the browser closes) and still capped by the global
    /// 8-hour ExpireTimeSpan configured in Program.cs.
    /// </summary>
    private const int RememberMeDays = 30;

    private readonly SignInManager<ApplicationUser> _signInManager;
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly TenantService _tenant;
    private readonly RecaptchaService _recaptcha;

    public RestroSyncController(
        SignInManager<ApplicationUser> signInManager,
        UserManager<ApplicationUser> userManager,
        TenantService tenant,
        RecaptchaService recaptcha)
    {
        _signInManager = signInManager;
        _userManager = userManager;
        _tenant = tenant;
        _recaptcha = recaptcha;
    }

    [HttpGet("Login")]
    [AllowAnonymous]
    public async Task<IActionResult> Login(string? returnUrl = null)
    {
        // Already signed in → go to that user's home (platform admin or tenant area).
        if (User.Identity?.IsAuthenticated == true)
        {
            return await RedirectHomeAsync();
        }

        // A deactivated user's session is revoked on their next request by the cookie
        // auth middleware (OnValidatePrincipal), which drops a short-lived flag cookie
        // so we can greet them with a clear message instead of a generic login page.
        if (Request.Cookies["RestroSync.AccountStatus"] == "deactivated")
        {
            Response.Cookies.Delete("RestroSync.AccountStatus");
            ViewData["AccountDeactivated"] = true;
        }

        return View(new LoginViewModel { ReturnUrl = returnUrl });
    }

    [HttpPost("Login")]
    [AllowAnonymous]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Login(LoginViewModel model)
    {
        // Keep the return URL local to prevent open-redirect attacks.
        var returnUrl = Url.IsLocalUrl(model.ReturnUrl) ? model.ReturnUrl : null;

        if (!ModelState.IsValid)
        {
            return View(model);
        }

        // reCAPTCHA (skipped entirely until the keys are set in appsettings.json "Recaptcha").
        var captchaOk = await _recaptcha.VerifyAsync(
            model.RecaptchaToken,
            HttpContext.Connection.RemoteIpAddress?.ToString());
        if (!captchaOk)
        {
            ModelState.AddModelError(string.Empty, "Please confirm you are not a robot.");
            return View(model);
        }

        var email = (model.Email ?? string.Empty).Trim().ToLowerInvariant();

        // Every account — platform admin, business owner and staff — is a row in the `users`
        // table. The platform admin is marked by a platform_admins row (role separation).
        var user = await FindByEmailAsync(email);
        if (user is not null && !user.IsActive)
        {
            ModelState.AddModelError(string.Empty,
                "This account has been deactivated. Please contact your administrator.");
            return View(model);
        }

        if (user is null)
        {
            ModelState.AddModelError(string.Empty, "Invalid email address or password.");
            return View(model);
        }

        // CheckPasswordSignInAsync runs the full credential + lockout + "allowed" checks but does
        // NOT write the auth cookie, so we issue it ourselves with the right lifetime.
        var result = await _signInManager.CheckPasswordSignInAsync(
            user,
            model.Password,
            lockoutOnFailure: true);

        if (result.Succeeded)
        {
            // An account created by an owner/manager is unusable until its address is confirmed.
            // Checked AFTER the password so this can never reveal whether an address has an account.
            if (!user.EmailConfirmed)
            {
                ViewData["UnverifiedEmail"] = user.Email;
                ModelState.AddModelError(string.Empty,
                    "This account has not confirmed its email address yet. Send a new confirmation link with the button below.");
                return View(model);
            }

            await _signInManager.SignInAsync(user, new AuthenticationProperties
            {
                // Ticked = persistent cookie that survives browser restarts for RememberMeDays.
                // ExpiresUtc OVERRIDES the global 8-hour ExpireTimeSpan (and switches sliding
                // expiration off for this login), so the window is a true 30 days.
                // Unticked = session cookie: gone when the browser closes.
                IsPersistent = model.RememberMe,
                ExpiresUtc = model.RememberMe ? DateTimeOffset.UtcNow.AddDays(RememberMeDays) : null
            });

            return Redirect(await AreaLandingAsync(user.Id, returnUrl));
        }

        if (result.IsLockedOut)
        {
            ModelState.AddModelError(string.Empty,
                "Account temporarily locked out due to too many failed attempts. Please try again in a few minutes.");
        }
        else if (result.IsNotAllowed)
        {
            ModelState.AddModelError(string.Empty, "Sign in is not allowed for this account.");
        }
        else
        {
            ModelState.AddModelError(string.Empty, "Invalid email address or password.");
        }

        return View(model);
    }

    [HttpPost("Logout")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Logout()
    {
        await _signInManager.SignOutAsync();
        Response.Cookies.Delete(TenantService.RestaurantCookie);
        return RedirectToAction(nameof(Login));
    }

    /// <summary>Sends an authenticated user to the landing page for their account type.</summary>
    private async Task<IActionResult> RedirectHomeAsync()
    {
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (int.TryParse(userId, out var id))
        {
            var landing = await ResolveAreaAsync(id);
            if (landing is not null)
            {
                return RedirectToAction("Index", "Dashboard", new { area = landing });
            }
        }

        await _signInManager.SignOutAsync();
        return RedirectToAction(nameof(Login));
    }

    /// <summary>Resolves the landing area for a user: platform admins (marked by platform_admins) →
    /// Admin; Owner → Owner area, else restaurant role → Manager/Staff area.
    /// The lookup itself lives in <see cref="TenantService.ResolveHomeAreaAsync"/> so the public
    /// landing-page guard uses exactly the same rule.</summary>
    private Task<string?> ResolveAreaAsync(int userId) => _tenant.ResolveHomeAreaAsync(userId);

    private async Task<string> AreaLandingAsync(int userId, string? returnUrl)
    {
        var area = await ResolveAreaAsync(userId) ?? string.Empty;

        // Allow a local returnUrl only when it leads back into the same area.
        if (!string.IsNullOrWhiteSpace(returnUrl) && area.Length > 0 && returnUrl.Contains($"/{area}/", StringComparison.OrdinalIgnoreCase))
        {
            return returnUrl;
        }

        return area.Length > 0
            ? Url.Action("Index", "Dashboard", new { area }) ?? "/"
            : "/";
    }

    /// <summary>Finds a tenant user by email (case-insensitive) without the removed NormalizedEmail column.</summary>
    private Task<ApplicationUser?> FindByEmailAsync(string email) =>
        _userManager.Users.FirstOrDefaultAsync(u => u.Email != null && u.Email.ToLower() == email.ToLower());
}

