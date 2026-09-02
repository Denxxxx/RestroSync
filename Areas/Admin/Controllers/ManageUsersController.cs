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
    private static readonly int[] AllowedPageSizes = { 5, 10, 25, 50 };

    private readonly UserManager<ApplicationUser> _userManager;
    private readonly RoleManager<IdentityRole<int>> _roleManager;
    private readonly AppDbContext _db;

    public ManageUsersController(
        UserManager<ApplicationUser> userManager,
        RoleManager<IdentityRole<int>> roleManager,
        AppDbContext db)
    {
        _userManager = userManager;
        _roleManager = roleManager;
        _db = db;
    }

    public async Task<IActionResult> Index(string? status, string? search, int page = 1, int pageSize = 10)
    {
        return View(await BuildViewModelAsync(status, search, page, pageSize, create: null, edit: null));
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

        // Only the NewUser sub-model belongs to this form. Validate just it and
        // ignore the empty EditUser model (otherwise it fails validation).
        ModelState.Clear();
        TryValidateModel(model.NewUser, nameof(ManageUsersIndexViewModel.NewUser) + ".");
        ViewData["ShowCreateModal"] = true;

        if (!ModelState.IsValid)
        {
            return View("Index", await BuildViewModelAsync(model.StatusFilter, model.Search, model.Page, model.PageSize, create, null));
        }

        if (await FindByEmailAsync(create.Email) is not null)
        {
            // Key must match the asp-for expression (NewUser.Email) so it renders
            // under the email field in the modal.
            ModelState.AddModelError(
                $"{nameof(ManageUsersIndexViewModel.NewUser)}.{nameof(CreateUserViewModel.Email)}",
                "A user with this email address already exists.");
            return View("Index", await BuildViewModelAsync(model.StatusFilter, model.Search, model.Page, model.PageSize, create, null));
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

            return View("Index", await BuildViewModelAsync(model.StatusFilter, model.Search, model.Page, model.PageSize, create, null));
        }

        // Assign the selected role (Admin, Cashier, Inventory Staff, ...).
        if (!string.IsNullOrWhiteSpace(create.Role))
        {
            var roleResult = await _userManager.AddToRoleAsync(user, create.Role);
            if (!roleResult.Succeeded)
            {
                await _userManager.DeleteAsync(user);
                foreach (var error in roleResult.Errors)
                {
                    ModelState.AddModelError(string.Empty, error.Description);
                }

                return View("Index", await BuildViewModelAsync(model.StatusFilter, model.Search, model.Page, model.PageSize, create, null));
            }
        }

        TempData["SuccessMessage"] = $"User \"{user.FullName}\" was created successfully.";
        return RedirectToAction(nameof(Index), FilterRouteValues(model));
    }

    /// <summary>
    /// Updates an existing user (name, email, role, status). Passwords are unchanged.
    /// </summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(ManageUsersIndexViewModel model)
    {
        var edit = model.EditUser;

        if (string.IsNullOrWhiteSpace(edit.Id))
        {
            TempData["ErrorMessage"] = "Missing user data.";
            return RedirectToAction(nameof(Index), FilterRouteValues(model));
        }

        // Sanitize before validation & storage.
        edit.FullName = InputSanitizer.SanitizeText(edit.FullName, 100);
        edit.Email = InputSanitizer.SanitizeEmail(edit.Email);

        // Only the EditUser sub-model belongs to this form. Validate just it and
        // ignore the empty NewUser model (otherwise it fails validation).
        ModelState.Clear();
        TryValidateModel(model.EditUser, nameof(ManageUsersIndexViewModel.EditUser) + ".");
        ViewData["ShowEditModal"] = true;

        var user = await _userManager.FindByIdAsync(edit.Id);
        if (user is null)
        {
            TempData["ErrorMessage"] = "User not found.";
            return RedirectToAction(nameof(Index), FilterRouteValues(model));
        }

        if (!ModelState.IsValid)
        {
            return View("Index", await BuildViewModelAsync(model.StatusFilter, model.Search, model.Page, model.PageSize, null, edit));
        }

        // Email uniqueness check (ignore the user being edited).
        if (!string.Equals(user.Email, edit.Email, StringComparison.OrdinalIgnoreCase))
        {
            var existing = await FindByEmailAsync(edit.Email);
            if (existing is not null && existing.Id != user.Id)
            {
                ModelState.AddModelError(
                    $"{nameof(ManageUsersIndexViewModel.EditUser)}.{nameof(EditUserViewModel.Email)}",
                    "A user with this email address already exists.");
                return View("Index", await BuildViewModelAsync(model.StatusFilter, model.Search, model.Page, model.PageSize, null, edit));
            }
        }

        var currentUserId = _userManager.GetUserId(User);

        // Guard: never allow locking yourself out or demoting your own account.
        if (user.Id.ToString() == currentUserId)
        {
            if (!edit.IsActive)
            {
                TempData["ErrorMessage"] = "You cannot deactivate your own account.";
                return RedirectToAction(nameof(Index), FilterRouteValues(model));
            }

            if (!string.Equals(edit.Role, DbInitializer.AdminRole, StringComparison.OrdinalIgnoreCase))
            {
                TempData["ErrorMessage"] = "You cannot change your own role from Admin.";
                return RedirectToAction(nameof(Index), FilterRouteValues(model));
            }
        }

        user.FullName = edit.FullName;
        user.Email = edit.Email;
        user.EmailConfirmed = true;
        user.IsActive = edit.IsActive;

        var updateResult = await _userManager.UpdateAsync(user);
        if (!updateResult.Succeeded)
        {
            foreach (var error in updateResult.Errors)
            {
                ModelState.AddModelError(string.Empty, error.Description);
            }

            return View("Index", await BuildViewModelAsync(model.StatusFilter, model.Search, model.Page, model.PageSize, null, edit));
        }

        // Update the role: remove current roles, assign the newly selected one.
        var currentRoles = await _userManager.GetRolesAsync(user);
        if (!currentRoles.Contains(edit.Role, StringComparer.OrdinalIgnoreCase))
        {
            if (currentRoles.Count > 0)
            {
                await _userManager.RemoveFromRolesAsync(user, currentRoles);
            }

            var roleResult = await _userManager.AddToRoleAsync(user, edit.Role);
            if (!roleResult.Succeeded)
            {
                foreach (var error in roleResult.Errors)
                {
                    ModelState.AddModelError(string.Empty, error.Description);
                }

                return View("Index", await BuildViewModelAsync(model.StatusFilter, model.Search, model.Page, model.PageSize, null, edit));
            }
        }

        // If deactivated, revoke the user's existing sessions.
        if (!user.IsActive)
        {
            await _userManager.UpdateSecurityStampAsync(user);
        }

        TempData["SuccessMessage"] = $"User \"{user.FullName}\" was updated.";
        return RedirectToAction(nameof(Index), FilterRouteValues(model));
    }

    /// <summary>
    /// Toggles a user between active and inactive. Deactivating rotates the
    /// user's security stamp so any existing sessions are revoked immediately.
    /// </summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ToggleStatus(string id, string? status, string? search, int page = 1, int pageSize = 10)
    {
        var user = await _userManager.FindByIdAsync(id);
        if (user is null)
        {
            TempData["ErrorMessage"] = "User not found.";
            return RedirectToAction(nameof(Index), new { status, search, page, pageSize });
        }

        var currentUserId = _userManager.GetUserId(User);

        // Guard: an admin must not lock themselves out by deactivating their own account.
        if (user.Id.ToString() == currentUserId && user.IsActive)
        {
            TempData["ErrorMessage"] = "You cannot deactivate your own account.";
            return RedirectToAction(nameof(Index), new { status, search, page, pageSize });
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

        return RedirectToAction(nameof(Index), new { status, search, page, pageSize });
    }

    /// <summary>
    /// Builds the Index view model: filtered + paged user list, roles, and the
    /// current form state (so validation errors keep the modal open on the same page).
    /// </summary>
    private async Task<ManageUsersIndexViewModel> BuildViewModelAsync(
        string? status, string? search, int page, int pageSize,
        CreateUserViewModel? create, EditUserViewModel? edit)
    {
        // Normalize paging.
        if (!AllowedPageSizes.Contains(pageSize))
        {
            pageSize = 10;
        }

        if (page < 1)
        {
            page = 1;
        }

        var query = _userManager.Users.AsNoTracking();

        if (string.Equals(status, "active", StringComparison.OrdinalIgnoreCase))
        {
            query = query.Where(u => u.IsActive);
        }
        else if (string.Equals(status, "inactive", StringComparison.OrdinalIgnoreCase))
        {
            query = query.Where(u => !u.IsActive);
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim();
            query = query.Where(u => u.FullName.Contains(term) || (u.Email != null && u.Email.Contains(term)));
        }

        var totalUsers = await query.CountAsync();

        var users = await query
            .OrderBy(u => u.FullName)
            .ThenBy(u => u.Email)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync();

        // Load role assignments for the current page in a single query.
        var userIds = users.Select(u => u.Id).ToList();
        var roleLookup = await (
            from ur in _db.UserRoles
            join r in _db.Roles on ur.RoleId equals r.Id
            where userIds.Contains(ur.UserId)
            select new { ur.UserId, r.Name }
        ).ToListAsync();

        var items = users.Select(user =>
        {
            var userRoles = roleLookup.Where(x => x.UserId == user.Id).Select(x => x.Name).ToList();
            var role = userRoles.FirstOrDefault(r => r == DbInitializer.AdminRole)
                       ?? userRoles.FirstOrDefault()
                       ?? string.Empty;

            return new UserListItem
            {
                Id = user.Id.ToString(),
                FullName = string.IsNullOrWhiteSpace(user.FullName) ? user.UserName ?? "—" : user.FullName,
                Email = user.Email ?? string.Empty,
                IsActive = user.IsActive,
                Role = role,
                Initials = GetInitials(user.FullName)
            };
        }).ToList();

        var roles = await _roleManager.Roles
            .AsNoTracking()
            .OrderBy(r => r.Name)
            .Select(r => r.Name ?? string.Empty)
            .ToListAsync();

        return new ManageUsersIndexViewModel
        {
            Users = items,
            NewUser = create ?? new CreateUserViewModel(),
            EditUser = edit ?? new EditUserViewModel(),
            Roles = roles,
            StatusFilter = status,
            Search = search,
            Page = page,
            PageSize = pageSize,
            TotalUsers = totalUsers
        };
    }

    /// <summary>Route values used to keep the current filter/page after an action.</summary>
    private static object FilterRouteValues(ManageUsersIndexViewModel model) => new
    {
        status = model.StatusFilter,
        search = model.Search,
        page = model.Page,
        pageSize = model.PageSize
    };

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

    /// <summary>Finds a user by email (case-insensitive) without the removed NormalizedEmail column.</summary>
    private Task<ApplicationUser?> FindByEmailAsync(string email) =>
        _userManager.Users.FirstOrDefaultAsync(u => u.Email != null && u.Email.ToLower() == email.ToLower());
}
