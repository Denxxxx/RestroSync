using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using RestroSync.Data;
using RestroSync.Models;
using RestroSync.Models.ViewModels;

namespace RestroSync.Areas.Admin.Controllers;

[Authorize(Roles = "Admin")]
[Area("Admin")]
public class ManageUsersController : Controller
{
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly AppDbContext _db;

    public ManageUsersController(UserManager<ApplicationUser> userManager, AppDbContext db)
    {
        _userManager = userManager;
        _db = db;
    }

    public async Task<IActionResult> Index()
    {
        return View(new ManageUsersIndexViewModel
        {
            Users = await GetUserListAsync()
        });
    }

    /// <summary>
    /// Creates a new staff account. Input is sanitized and validated server-side;
    /// the password is hashed by ASP.NET Core Identity (never stored in plain text).
    /// </summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(ManageUsersIndexViewModel model)
    {
        var create = model.NewUser;

        // Sanitize before validation & storage (defense-in-depth against stored XSS).
        create.FullName = InputSanitizer.SanitizeText(create.FullName, 100);
        create.Email = InputSanitizer.SanitizeEmail(create.Email);

        if (!ModelState.IsValid)
        {
            return await ReRenderIndexWithModal(create);
        }

        if (await _userManager.FindByEmailAsync(create.Email) is not null)
        {
            // Key must match the asp-for expression (NewUser.Email) so it renders
            // under the email field in the modal.
            ModelState.AddModelError(
                $"{nameof(ManageUsersIndexViewModel.NewUser)}.{nameof(CreateUserViewModel.Email)}",
                "A user with this email address already exists.");
            return await ReRenderIndexWithModal(create);
        }

        var user = new ApplicationUser
        {
            UserName = create.Email,
            Email = create.Email,
            FullName = create.FullName,
            EmailConfirmed = true,
            IsActive = create.IsActive
        };

        var result = await _userManager.CreateAsync(user, create.Password);
        if (!result.Succeeded)
        {
            foreach (var error in result.Errors)
            {
                ModelState.AddModelError(string.Empty, error.Description);
            }

            return await ReRenderIndexWithModal(create);
        }

        TempData["SuccessMessage"] = $"User \"{user.FullName}\" was created successfully.";
        return RedirectToAction(nameof(Index));
    }

    /// <summary>
    /// Toggles a user between active and inactive. Deactivating rotates the
    /// user's security stamp so any existing sessions are revoked immediately.
    /// </summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ToggleStatus(string id)
    {
        var user = await _userManager.FindByIdAsync(id);
        if (user is null)
        {
            TempData["ErrorMessage"] = "User not found.";
            return RedirectToAction(nameof(Index));
        }

        var currentUserId = _userManager.GetUserId(User);

        // Guard: an admin must not lock themselves out by deactivating their own account.
        if (user.Id == currentUserId && user.IsActive)
        {
            TempData["ErrorMessage"] = "You cannot deactivate your own account.";
            return RedirectToAction(nameof(Index));
        }

        user.IsActive = !user.IsActive;
        var result = await _userManager.UpdateAsync(user);

        if (result.Succeeded)
        {
            if (!user.IsActive)
            {
                // Rotate the security stamp to invalidate the deactivated user's sessions.
                await _userManager.UpdateSecurityStampAsync(user);
                TempData["SuccessMessage"] = $"User \"{user.FullName}\" was deactivated.";
            }
            else
            {
                TempData["SuccessMessage"] = $"User \"{user.FullName}\" was activated.";
            }
        }
        else
        {
            TempData["ErrorMessage"] = "Could not update the user. Please try again.";
        }

        return RedirectToAction(nameof(Index));
    }

    /// <summary>
    /// Re-renders the Index view with the create modal open so the user can fix
    /// validation errors without losing their input.
    /// </summary>
    private async Task<IActionResult> ReRenderIndexWithModal(CreateUserViewModel create)
    {
        ViewData["ShowCreateModal"] = true;
        return View("Index", new ManageUsersIndexViewModel
        {
            Users = await GetUserListAsync(),
            NewUser = create
        });
    }

    private async Task<List<UserListItem>> GetUserListAsync()
    {
        var users = await _userManager.Users
            .AsNoTracking()
            .OrderBy(u => u.FullName)
            .ThenBy(u => u.Email)
            .ToListAsync();

        var items = new List<UserListItem>(users.Count);
        foreach (var user in users)
        {
            items.Add(new UserListItem
            {
                Id = user.Id,
                FullName = string.IsNullOrWhiteSpace(user.FullName) ? user.UserName ?? "—" : user.FullName,
                Email = user.Email ?? string.Empty,
                IsActive = user.IsActive,
                IsAdmin = await _userManager.IsInRoleAsync(user, DbInitializer.AdminRole),
                Initials = GetInitials(user.FullName)
            });
        }

        return items;
    }

    private static string GetInitials(string? fullName)
    {
        if (string.IsNullOrWhiteSpace(fullName))
        {
            return "?";
        }

        var parts = fullName.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var initials = parts.Length == 1
            ? parts[0][..1]
            : string.Concat(parts[0][..1], parts[^1][..1]);

        return initials.ToUpperInvariant();
    }
}
