using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using RestroSync.Models;

namespace RestroSync.Controllers;

public class RestroSyncController : Controller
{
    private readonly SignInManager<ApplicationUser> _signInManager;
    private readonly UserManager<ApplicationUser> _userManager;

    public RestroSyncController(SignInManager<ApplicationUser> signInManager, UserManager<ApplicationUser> userManager)
    {
        _signInManager = signInManager;
        _userManager = userManager;
    }

    [HttpGet]
    [AllowAnonymous]
    public IActionResult Login(string? returnUrl = null)
    {
        // Already signed in (only Admin exists for now) → go straight to the admin dashboard.
        if (User.Identity?.IsAuthenticated == true)
        {
            return RedirectToAction("Index", "Dashboard", new { area = "Admin" });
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

    [HttpPost]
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

        // Reject deactivated accounts (activate/deactivate management in the admin area).
        var user = await FindByEmailAsync(model.Email);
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

        var result = await _signInManager.PasswordSignInAsync(
            user,
            model.Password,
            isPersistent: model.RememberMe,
            lockoutOnFailure: true);

        if (result.Succeeded)
        {
            return RedirectToAction("Index", "Dashboard", new { area = "Admin" });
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

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Logout()
    {
        await _signInManager.SignOutAsync();
        return RedirectToAction(nameof(Login));
    }

    /// <summary>Finds a user by email (case-insensitive) without the removed NormalizedEmail column.</summary>
    private Task<ApplicationUser?> FindByEmailAsync(string email) =>
        _userManager.Users.FirstOrDefaultAsync(u => u.Email != null && u.Email.ToLower() == email.ToLower());
}
