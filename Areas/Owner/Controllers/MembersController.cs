using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using RestroSync.Data;
using RestroSync.Models;
using RestroSync.Models.ViewModels;

namespace RestroSync.Areas.Owner.Controllers;

[Authorize(Roles = "Owner")]
[Area("Owner")]
public class MembersController : Controller
{
    private static readonly string[] StaffRoles =
    {
        DbInitializer.ManagerRole, DbInitializer.CashierRole,
        DbInitializer.KitchenStaffRole, DbInitializer.InventoryStaffRole
    };

    private readonly AppDbContext _db;
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly Services.TenantService _tenant;

    public MembersController(AppDbContext db, UserManager<ApplicationUser> userManager, Services.TenantService tenant)
    {
        _db = db;
        _userManager = userManager;
        _tenant = tenant;
    }

    public async Task<IActionResult> Index(string? role, string? search)
    {
        var userId = _tenant.CurrentUserId;
        if (userId is null)
        {
            return Challenge();
        }

        var org = await _tenant.GetOrgForUserAsync(userId.Value);
        if (org is null)
        {
            return View("NoOrg");
        }

        var members = await _db.RestaurantMembers
            .AsNoTracking()
            .Where(m => m.Restaurant.OrgId == org.OrgId)
            .Include(m => m.User)
            .Include(m => m.Restaurant)
            .ToListAsync();

        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim().ToLower();
            members = members.Where(m =>
                m.User.FirstName.ToLower().Contains(term) ||
                m.User.LastName.ToLower().Contains(term) ||
                (m.User.Email != null && m.User.Email.ToLower().Contains(term))).ToList();
        }

        if (!string.IsNullOrWhiteSpace(role) && role != "All")
        {
            members = members.Where(m => m.Role == role).ToList();
        }

        var rows = members
            .OrderBy(m => m.Restaurant.RestaurantName).ThenBy(m => m.User.FirstName)
            .Select(m => new OwnerMemberRow
            {
                ResMemberId = m.ResMemberId,
                UserId = m.UserId,
                FullName = m.User.FullName,
                FirstName = m.User.FirstName,
                LastName = m.User.LastName,
                Email = m.User.Email ?? string.Empty,
                Role = m.Role,
                RestaurantId = m.RestaurantId,
                RestaurantName = m.Restaurant.RestaurantName,
                IsActive = m.User.IsActive
            })
            .ToList();

        // Data for the "Add team member" modal (branch dropdown + seat-limit warning).
        var branches = await _db.Restaurants.AsNoTracking()
            .Where(r => r.OrgId == org.OrgId && r.Status == "Active")
            .OrderBy(r => r.RestaurantName)
            .Select(r => new OwnerBranchOption { RestaurantId = r.RestaurantId, RestaurantName = r.RestaurantName })
            .ToListAsync();

        // Count every seat in use (NOT the filtered/filtered-by-search rows above).
        var seatUsage = await _db.RestaurantMembers.CountAsync(m => m.Restaurant.OrgId == org.OrgId);

        return View(new OwnerMembersIndexViewModel
        {
            Members = rows,
            Branches = branches,
            Roles = StaffRoles,
            SeatLimit = org.SeatLimit,
            SeatUsage = seatUsage,
            Plan = org.Plan,
            Search = search,
            RoleFilter = role
        });
    }

    [HttpGet]
    public async Task<IActionResult> Add(int? restaurantId = null)
    {
        var userId = _tenant.CurrentUserId;
        if (userId is null)
        {
            return Challenge();
        }

        var org = await _tenant.GetOrgForUserAsync(userId.Value);
        if (org is null)
        {
            return View("NoOrg");
        }

        var branches = await _db.Restaurants.AsNoTracking()
            .Where(r => r.OrgId == org.OrgId && r.Status == "Active")
            .OrderBy(r => r.RestaurantName)
            .ToListAsync();

        var seatUsage = await _db.RestaurantMembers.CountAsync(m => m.Restaurant.OrgId == org.OrgId);

        ViewData["Org"] = org;
        ViewData["Branches"] = branches;
        ViewData["Roles"] = StaffRoles;
        ViewData["SeatUsage"] = seatUsage;
        ViewData["SelectedRestaurantId"] = restaurantId;
        return View();
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Add(
        int restaurantId, string role, string firstName, string lastName, string email, string password,
        string? confirmPassword, string? returnUrl = null)
    {
        var userId = _tenant.CurrentUserId;
        if (userId is null)
        {
            return Challenge();
        }

        var org = await _tenant.GetOrgForUserAsync(userId.Value);
        if (org is null)
        {
            return View("NoOrg");
        }

        if (!org.SubscriptionIsActive())
        {
            TempData["ErrorMessage"] = org.SubscriptionProblemMessage();
            return RedirectBack(returnUrl);
        }

        var branch = await _db.Restaurants.FirstOrDefaultAsync(r => r.RestaurantId == restaurantId && r.OrgId == org.OrgId && r.Status == "Active");
        if (branch is null)
        {
            TempData["ErrorMessage"] = "Please choose a valid active branch.";
            return RedirectBack(returnUrl);
        }

        if (!StaffRoles.Contains(role))
        {
            TempData["ErrorMessage"] = "Invalid role selected.";
            return RedirectBack(returnUrl);
        }

        firstName = InputSanitizer.SanitizeText(firstName, 100);
        lastName = InputSanitizer.SanitizeText(lastName, 100);
        email = InputSanitizer.SanitizeEmail(email);

        if (string.IsNullOrWhiteSpace(firstName) || string.IsNullOrWhiteSpace(lastName) || string.IsNullOrWhiteSpace(email))
        {
            TempData["ErrorMessage"] = "Name and email are required.";
            return RedirectBackToForm(returnUrl, restaurantId, role);
        }

        // Both password boxes must agree — the client-side check is bypassable, so enforce it here too.
        if (!string.Equals(password, confirmPassword, StringComparison.Ordinal))
        {
            TempData["ErrorMessage"] = "Passwords do not match. Please enter the same password twice.";
            return RedirectBackToForm(returnUrl, restaurantId, role);
        }

        var seatUsage = await _db.RestaurantMembers.CountAsync(m => m.Restaurant.OrgId == org.OrgId);
        if (seatUsage >= org.SeatLimit)
        {
            TempData["ErrorMessage"] = $"Your {org.Plan} plan includes {org.SeatLimit} staff seats. Please upgrade to add more team members.";
            return RedirectBack(returnUrl);
        }

        var existing = await FindByEmailAsync(email);
        ApplicationUser user;
        if (existing is not null)
        {
            user = existing;
        }
        else
        {
            user = new ApplicationUser
            {
                UserName = email,
                Email = email,
                EmailConfirmed = true,
                FirstName = firstName,
                LastName = lastName,
                IsActive = true
            };
            var result = await _userManager.CreateAsync(user, password);
            if (!result.Succeeded)
            {
                TempData["ErrorMessage"] = string.Join(" ", result.Errors.Select(e => e.Description));
                return RedirectBackToForm(returnUrl, restaurantId, role);
            }
        }

        if (!await _db.RestaurantMembers.AnyAsync(m => m.RestaurantId == restaurantId && m.UserId == user.Id))
        {
            _db.RestaurantMembers.Add(new RestaurantMember
            {
                RestaurantId = restaurantId,
                UserId = user.Id,
                Role = role
            });
            await _db.SaveChangesAsync();
        }

        TempData["SuccessMessage"] =
            $"{user.FullName} was added to \"{branch.RestaurantName}\" as {role}. They can sign in with their email.";
        return RedirectBack(returnUrl);
    }

    /// <summary>
    /// Returns to the caller's local return URL when one is supplied (the branch-workspace
    /// "Add employee" modal passes the workspace URL so the owner stays on the branch),
    /// otherwise falls back to the team list.
    /// </summary>
    private IActionResult RedirectBack(string? returnUrl)
    {
        if (!string.IsNullOrWhiteSpace(returnUrl) && Url.IsLocalUrl(returnUrl))
        {
            return Redirect(returnUrl);
        }
        return RedirectToAction(nameof(Index));
    }

    /// <summary>On form-level errors, re-open the Add form unless a modal return URL was supplied.</summary>
    private IActionResult RedirectBackToForm(string? returnUrl, int restaurantId, string role)
    {
        if (!string.IsNullOrWhiteSpace(returnUrl) && Url.IsLocalUrl(returnUrl))
        {
            return Redirect(returnUrl);
        }
        return RedirectToAction(nameof(Add), new { restaurantId, role });
    }

    /// <summary>
    /// Updates an existing team member: their name, their role, and — when a target branch is
    /// supplied — the branch they belong to (reassigning a manager or staff member to another
    /// branch). The sign-in email is deliberately NOT editable here — it is the account's login
    /// identifier. Used by the Edit dialogs on the team list and in the branch workspace.
    /// </summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(
        int id, string role, string firstName, string lastName,
        int? restaurantId = null, string? returnUrl = null)
    {
        var userId = _tenant.CurrentUserId;
        if (userId is null)
        {
            return Challenge();
        }

        var org = await _tenant.GetOrgForUserAsync(userId.Value);
        if (org is null)
        {
            return View("NoOrg");
        }

        var membership = await _db.RestaurantMembers
            .Include(m => m.User)
            .Include(m => m.Restaurant)
            .FirstOrDefaultAsync(m => m.ResMemberId == id && m.Restaurant.OrgId == org.OrgId);

        if (membership is null)
        {
            TempData["ErrorMessage"] = "Team member not found.";
            return RedirectBack(returnUrl);
        }

        if (!StaffRoles.Contains(role))
        {
            TempData["ErrorMessage"] = "Invalid role selected.";
            return RedirectBack(returnUrl);
        }

        firstName = InputSanitizer.SanitizeText(firstName, 100);
        lastName = InputSanitizer.SanitizeText(lastName, 100);
        if (string.IsNullOrWhiteSpace(firstName) || string.IsNullOrWhiteSpace(lastName))
        {
            TempData["ErrorMessage"] = "First and last name are required.";
            return RedirectBack(returnUrl);
        }

        var changes = new List<string>();

        // Branch change = move the membership row (roles and access are derived from it).
        if (restaurantId is int targetId && targetId != membership.RestaurantId)
        {
            var target = await _db.Restaurants
                .FirstOrDefaultAsync(r => r.RestaurantId == targetId && r.OrgId == org.OrgId && r.Status == "Active");
            if (target is null)
            {
                TempData["ErrorMessage"] = "Please choose a valid active branch.";
                return RedirectBack(returnUrl);
            }

            // The service already has them at that branch — don't create a second membership.
            if (await _db.RestaurantMembers.AnyAsync(m => m.RestaurantId == targetId && m.UserId == membership.UserId))
            {
                TempData["ErrorMessage"] =
                    $"{membership.User.FullName} is already a member of \"{target.RestaurantName}\".";
                return RedirectBack(returnUrl);
            }

            changes.Add($"moved from \"{membership.Restaurant.RestaurantName}\" to \"{target.RestaurantName}\"");
            membership.RestaurantId = targetId;
        }

        if (!string.Equals(membership.Role, role, StringComparison.Ordinal))
        {
            changes.Add($"role {membership.Role} → {role}");
            membership.Role = role;
        }

        var nameChanged = !string.Equals(membership.User.FirstName, firstName, StringComparison.Ordinal)
                          || !string.Equals(membership.User.LastName, lastName, StringComparison.Ordinal);
        if (nameChanged)
        {
            changes.Add("name updated");
            membership.User.FirstName = firstName;
            membership.User.LastName = lastName;
            membership.User.UpdatedAt = DateTime.UtcNow;
        }

        if (changes.Count == 0)
        {
            TempData["SuccessMessage"] = $"{membership.User.FullName} already had these details — nothing to change.";
            return RedirectBack(returnUrl);
        }

        await _db.SaveChangesAsync();

        TempData["SuccessMessage"] = $"{membership.User.FullName} was updated — {string.Join("; ", changes)}.";
        return RedirectBack(returnUrl);
    }

    /// <summary>
    /// Deactivates / reactivates a team member's account instead of deleting the membership
    /// row — deleting data is forbidden. Deactivation revokes their access: they are blocked
    /// at sign-in and signed out of any live sessions (see Program.cs OnValidatePrincipal).
    /// </summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ToggleStatus(int id, string? returnUrl = null)
    {
        var userId = _tenant.CurrentUserId;
        if (userId is null)
        {
            return Challenge();
        }

        var org = await _tenant.GetOrgForUserAsync(userId.Value);
        if (org is null)
        {
            return View("NoOrg");
        }

        var membership = await _db.RestaurantMembers
            .Include(m => m.User)
            .FirstOrDefaultAsync(m => m.ResMemberId == id && m.Restaurant.OrgId == org.OrgId);

        if (membership is null)
        {
            TempData["ErrorMessage"] = "Team member not found.";
            return RedirectBack(returnUrl);
        }

        var name = membership.User.FullName;
        var willBeActive = !membership.User.IsActive;
        if (!willBeActive && membership.UserId == userId.Value)
        {
            TempData["ErrorMessage"] = "You can't deactivate your own account.";
            return RedirectBack(returnUrl);
        }

        membership.User.IsActive = willBeActive;
        await _db.SaveChangesAsync();

        TempData["SuccessMessage"] = membership.User.IsActive
            ? $"{name} was reactivated and can sign in again."
            : $"{name} was deactivated and can no longer sign in.";
        return RedirectBack(returnUrl);
    }

    private Task<ApplicationUser?> FindByEmailAsync(string email) =>
        _userManager.Users.FirstOrDefaultAsync(u => u.Email != null && u.Email.ToLower() == email.ToLower());
}
