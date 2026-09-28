using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using RestroSync.Data;
using RestroSync.Models;
using RestroSync.Models.ViewModels;
using RestroSync.Services;

namespace RestroSync.Areas.Manager.Controllers;

/// <summary>
/// Branch-scoped employee management for managers. Every employee listed here is a
/// row in restaurant_members for the manager's CURRENT branch (resolved from the
/// tenant cookie / memberships), so a manager can never see or edit staff of a
/// branch they don't belong to.
/// </summary>
[Authorize(Roles = "Manager,Owner")]
[Area("Manager")]
public class EmployeesController : Controller
{
    private static readonly string[] AssignableRoles =
    {
        DbInitializer.ManagerRole, DbInitializer.CashierRole,
        DbInitializer.KitchenStaffRole, DbInitializer.InventoryStaffRole
    };

    private readonly AppDbContext _db;
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly TenantService _tenant;
    private readonly AccountMailer _mailer;

    public EmployeesController(AppDbContext db, UserManager<ApplicationUser> userManager, TenantService tenant,
        AccountMailer mailer)
    {
        _db = db;
        _userManager = userManager;
        _tenant = tenant;
        _mailer = mailer;
    }

    public async Task<IActionResult> Index()
    {
        var userId = _tenant.CurrentUserId;
        if (userId is null)
        {
            return Challenge();
        }

        var restaurant = await _tenant.ResolveRestaurantAsync(userId.Value);
        if (restaurant is null)
        {
            ViewData["NoBranchMessage"] = await _tenant.GetNoOperableBranchMessageAsync(userId.Value);
            return View("NoBranch");
        }

        var members = await _db.RestaurantMembers
            .AsNoTracking()
            .Where(m => m.RestaurantId == restaurant.RestaurantId)
            .Include(m => m.User)
            .ToListAsync();

        var rows = members
            .Select(m => new ManagerEmployeeRow
            {
                ResMemberId = m.ResMemberId,
                UserId = m.UserId,
                FirstName = m.User.FirstName,
                LastName = m.User.LastName,
                FullName = m.User.FullName,
                Email = m.User.Email ?? string.Empty,
                Role = m.Role,
                IsActive = m.User.IsActive,
                AddedAt = m.CreatedAt,
                ProfilePictureUrl = m.User.ProfilePictureUrl
            })
            .OrderByDescending(r => r.IsActive)
            .ThenBy(r => r.FullName)
            .ToList();

        return View(new ManagerEmployeesViewModel
        {
            Restaurant = restaurant,
            Employees = rows,
            Roles = AssignableRoles
        });
    }

    /// <summary>
    /// Adds an employee to the manager's current branch. Reuses an existing account
    /// (matched by email) when there is one, otherwise creates it.
    /// </summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Add(
        string role, string firstName, string lastName, string email, string password, string? confirmPassword)
    {
        var userId = _tenant.CurrentUserId;
        if (userId is null)
        {
            return Challenge();
        }

        var restaurant = await _tenant.ResolveRestaurantAsync(userId.Value);
        var org = await _tenant.GetOrgForUserAsync(userId.Value);
        if (restaurant is null || org is null)
        {
            TempData["ErrorMessage"] = await _tenant.GetNoOperableBranchMessageAsync(userId.Value)
                ?? "No branch assigned to your account.";
            return RedirectToAction(nameof(Index));
        }

        if (!org.SubscriptionIsActive())
        {
            TempData["ErrorMessage"] = org.SubscriptionProblemMessage();
            return RedirectToAction(nameof(Index));
        }

        if (!AssignableRoles.Contains(role))
        {
            TempData["ErrorMessage"] = "Invalid role selected.";
            return RedirectToAction(nameof(Index));
        }

        firstName = InputSanitizer.SanitizeText(firstName, 100);
        lastName = InputSanitizer.SanitizeText(lastName, 100);
        email = InputSanitizer.SanitizeEmail(email);

        if (string.IsNullOrWhiteSpace(firstName) || string.IsNullOrWhiteSpace(lastName) || string.IsNullOrWhiteSpace(email))
        {
            TempData["ErrorMessage"] = "First name, last name and email are required.";
            return RedirectToAction(nameof(Index));
        }

        if (!string.Equals(password, confirmPassword, StringComparison.Ordinal))
        {
            TempData["ErrorMessage"] = "Passwords do not match. Please enter the same password twice.";
            return RedirectToAction(nameof(Index));
        }

        // Seat limits are plan-wide (organisation), exactly like the Owner console.
        var seatUsage = await _db.RestaurantMembers.CountAsync(m => m.Restaurant.OrgId == org.OrgId);
        if (seatUsage >= org.SeatLimit)
        {
            TempData["ErrorMessage"] =
                $"Your {org.Plan} plan includes {org.SeatLimit} staff seats. Ask the owner to upgrade to add more employees.";
            return RedirectToAction(nameof(Index));
        }

        var user = await FindByEmailAsync(email);
        var newAccount = user is null;
        if (user is null)
        {
            // Verification switches ON with the email provider: while it has no key, requiring a
            // link nobody can send would lock the new employee out (see MembersController.Add).
            user = new ApplicationUser
            {
                UserName = email,
                Email = email,
                EmailConfirmed = !_mailer.IsConfigured,
                FirstName = firstName,
                LastName = lastName,
                IsActive = true
            };

            var result = await _userManager.CreateAsync(user, password);
            if (!result.Succeeded)
            {
                TempData["ErrorMessage"] = string.Join(" ", result.Errors.Select(e => e.Description));
                return RedirectToAction(nameof(Index));
            }
        }

        if (await _db.RestaurantMembers.AnyAsync(m => m.RestaurantId == restaurant.RestaurantId && m.UserId == user.Id))
        {
            TempData["ErrorMessage"] = $"{user.FullName} is already an employee of \"{restaurant.RestaurantName}\".";
            return RedirectToAction(nameof(Index));
        }

        _db.RestaurantMembers.Add(new RestaurantMember
        {
            RestaurantId = restaurant.RestaurantId,
            UserId = user.Id,
            Role = role,
            CreatedAt = DateTime.UtcNow
        });
        await _db.SaveChangesAsync();

        // A brand-new account must confirm its address before it can sign in; an EXISTING account
        // reused here keeps whatever verification state it already had.
        var mailed = newAccount
                     && !user.EmailConfirmed
                     && await _mailer.SendVerificationAsync(user, PublicUrl.BaseUrl(Request));

        TempData[newAccount && !mailed && !user.EmailConfirmed ? "ErrorMessage" : "SuccessMessage"] =
            newAccount && !user.EmailConfirmed
                ? mailed
                    ? $"{user.FullName} was added to \"{restaurant.RestaurantName}\" as {role}. We emailed {email} a link to confirm the address — they must click it before they can sign in."
                    : $"{user.FullName} was added to \"{restaurant.RestaurantName}\" as {role}, but the confirmation email to {email} could not be sent (see the log) — they cannot sign in until it is."
                : $"{user.FullName} was added to \"{restaurant.RestaurantName}\" as {role}.";
        return RedirectToAction(nameof(Index));
    }

    /// <summary>Updates the employee's name and branch role (the sign-in email is fixed).</summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(int id, string role, string firstName, string lastName)
    {
        var userId = _tenant.CurrentUserId;
        if (userId is null)
        {
            return Challenge();
        }

        var restaurant = await _tenant.ResolveRestaurantAsync(userId.Value);
        if (restaurant is null)
        {
            return RedirectToAction(nameof(Index));
        }

        var membership = await _db.RestaurantMembers
            .Include(m => m.User)
            .FirstOrDefaultAsync(m => m.ResMemberId == id && m.RestaurantId == restaurant.RestaurantId);

        if (membership is null)
        {
            TempData["ErrorMessage"] = "Employee not found on this branch.";
            return RedirectToAction(nameof(Index));
        }

        if (!AssignableRoles.Contains(role))
        {
            TempData["ErrorMessage"] = "Invalid role selected.";
            return RedirectToAction(nameof(Index));
        }

        firstName = InputSanitizer.SanitizeText(firstName, 100);
        lastName = InputSanitizer.SanitizeText(lastName, 100);
        if (string.IsNullOrWhiteSpace(firstName) || string.IsNullOrWhiteSpace(lastName))
        {
            TempData["ErrorMessage"] = "First and last name are required.";
            return RedirectToAction(nameof(Index));
        }

        var changes = new List<string>();
        if (!string.Equals(membership.Role, role, StringComparison.Ordinal))
        {
            changes.Add($"role {membership.Role} → {role}");
            membership.Role = role;
        }

        if (!string.Equals(membership.User.FirstName, firstName, StringComparison.Ordinal)
            || !string.Equals(membership.User.LastName, lastName, StringComparison.Ordinal))
        {
            changes.Add("name updated");
            membership.User.FirstName = firstName;
            membership.User.LastName = lastName;
            membership.User.UpdatedAt = DateTime.UtcNow;
        }

        if (changes.Count == 0)
        {
            TempData["SuccessMessage"] = $"{membership.User.FullName} already had these details — nothing to change.";
            return RedirectToAction(nameof(Index));
        }

        await _db.SaveChangesAsync();
        TempData["SuccessMessage"] = $"{membership.User.FullName} was updated — {string.Join("; ", changes)}.";
        return RedirectToAction(nameof(Index));
    }

    /// <summary>Deactivates/reactivates the account (a membership row is never deleted).</summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ToggleStatus(int id)
    {
        var userId = _tenant.CurrentUserId;
        if (userId is null)
        {
            return Challenge();
        }

        var restaurant = await _tenant.ResolveRestaurantAsync(userId.Value);
        if (restaurant is null)
        {
            return RedirectToAction(nameof(Index));
        }

        var membership = await _db.RestaurantMembers
            .Include(m => m.User)
            .FirstOrDefaultAsync(m => m.ResMemberId == id && m.RestaurantId == restaurant.RestaurantId);

        if (membership is null)
        {
            TempData["ErrorMessage"] = "Employee not found on this branch.";
            return RedirectToAction(nameof(Index));
        }

        var name = membership.User.FullName;
        var willBeActive = !membership.User.IsActive;

        if (!willBeActive && membership.UserId == userId.Value)
        {
            TempData["ErrorMessage"] = "You can't deactivate your own account.";
            return RedirectToAction(nameof(Index));
        }

        membership.User.IsActive = willBeActive;
        membership.User.UpdatedAt = DateTime.UtcNow;

        // No stamp rotation needed: Program.cs OnValidatePrincipal rejects + signs out
        // deactivated accounts on their very next request.
        await _db.SaveChangesAsync();

        TempData["SuccessMessage"] = willBeActive
            ? $"{name} was reactivated and can sign in again."
            : $"{name} was deactivated. They can't sign in until reactivated.";
        return RedirectToAction(nameof(Index));
    }

    /// <summary>
    /// Email lookup that avoids Identity's FindByEmailAsync (it queries the removed
    /// NormalizedEmail column on this schema).
    /// </summary>
    private async Task<ApplicationUser?> FindByEmailAsync(string email)
    {
        var lowered = email.ToLowerInvariant();
        return await _db.Users.FirstOrDefaultAsync(u => u.Email != null && u.Email.ToLower() == lowered);
    }
}
