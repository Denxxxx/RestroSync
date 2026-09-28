using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using RestroSync.Data;
using RestroSync.Models;
using RestroSync.Models.ViewModels;
using RestroSync.Services;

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
    private readonly AccountMailer _mailer;

    public MembersController(AppDbContext db, UserManager<ApplicationUser> userManager, Services.TenantService tenant,
        AccountMailer mailer)
    {
        _db = db;
        _userManager = userManager;
        _tenant = tenant;
        _mailer = mailer;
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

        // One account per email address, anywhere in the system. Reusing the account that already
        // owns the address used to quietly attach that person to the branch and still report a
        // success — a duplicate is refused instead. The dialog asks the same question before it
        // posts, so the owner sees this under the field rather than after a reload.
        var existing = await FindByEmailAsync(email);
        if (existing is not null)
        {
            var alreadyHere = await _db.RestaurantMembers
                .AnyAsync(m => m.RestaurantId == restaurantId && m.UserId == existing.Id);

            TempData["ErrorMessage"] = alreadyHere
                ? $"{existing.FullName} is already on \"{branch.RestaurantName}\" — {email} is their sign-in email."
                : $"{email} already has an account, and duplicate emails are not allowed. Use a different email address.";
            return RedirectBackToForm(returnUrl, restaurantId, role);
        }

        // Email verification switches ON together with the email provider. While it has no key,
        // demanding a link that cannot be sent would lock every new staff member out — so the
        // account is created confirmed, exactly as before. Once email is configured, the address
        // must be proven before the account can sign in.
        var verificationRequired = _mailer.IsConfigured;

        var user = new ApplicationUser
        {
            UserName = email,
            Email = email,
            EmailConfirmed = !verificationRequired,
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

        // Email the confirmation link. The account already exists, so a mail failure is reported to
        // the owner instead of losing the account — but it is reported clearly, because until the
        // address is confirmed that person cannot sign in.
        var mailed = verificationRequired
                     && await _mailer.SendVerificationAsync(user, PublicUrl.BaseUrl(Request));

        var addedMessage = $"{user.FullName} was added to \"{branch.RestaurantName}\" as {role}.";
        if (!verificationRequired)
        {
            TempData["SuccessMessage"] = $"{addedMessage} They can sign in with their email.";
            return RedirectBack(returnUrl);
        }

        TempData[mailed ? "SuccessMessage" : "ErrorMessage"] = mailed
            ? $"{addedMessage} We emailed {email} a link to confirm the address — they must click it before they can sign in."
            : $"{addedMessage} The confirmation email to {email} could not be sent (see the log), so they cannot sign in until it is.";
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
    /// branch). The sign-in email may also be corrected here, but it stays unique: an address that
    /// already signs in to another account is refused (the dialog checks that before posting, and a
    /// caller that sends no email at all — the branch workspace dialog — leaves it untouched).
    /// Used by the Edit dialogs on the team list and in the branch workspace.
    /// </summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(
        int id, string role, string firstName, string lastName, string? email = null,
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
        var addressChanged = false;

        // The sign-in email can be corrected, but never to an address that is already in use.
        var newEmail = InputSanitizer.SanitizeEmail(email);
        if (!string.IsNullOrWhiteSpace(newEmail)
            && !string.Equals(newEmail, membership.User.Email, StringComparison.OrdinalIgnoreCase))
        {
            if (await FindByEmailAsync(newEmail, membership.UserId) is not null)
            {
                TempData["ErrorMessage"] = $"{newEmail} already has an account, and duplicate emails are not allowed.";
                return RedirectBack(returnUrl);
            }

            changes.Add($"email {membership.User.Email} → {newEmail}");
            // A CONFIRMED flag belongs to an address, not to a person: a new address has to be
            // proven again. Without this, correcting a typo would inherit the old address's
            // verification and hand the account to whoever owns the new one.
            if (_mailer.IsConfigured)
            {
                membership.User.EmailConfirmed = false;
                addressChanged = true;
            }

            // Sign-in is by email only and the app ignores Identity's normalised columns, so the
            // address is mirrored onto UserName rather than pushed through the Identity stores.
            membership.User.Email = newEmail;
            membership.User.UserName = newEmail;
            membership.User.UpdatedAt = DateTime.UtcNow;
        }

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

        var updatedMessage = $"{membership.User.FullName} was updated — {string.Join("; ", changes)}.";

        // A corrected address must be confirmed again before it can sign in — say so out loud, so a
        // typo does not look like a silent lockout.
        if (addressChanged)
        {
            var mailed = await _mailer.SendVerificationAsync(membership.User, PublicUrl.BaseUrl(Request));
            TempData[mailed ? "SuccessMessage" : "ErrorMessage"] = mailed
                ? $"{updatedMessage} We emailed {membership.User.Email} a link to confirm the new address — they must click it before they can sign in again."
                : $"{updatedMessage} The confirmation email to {membership.User.Email} could not be sent, so they cannot sign in until it is.";
            return RedirectBack(returnUrl);
        }

        TempData["SuccessMessage"] = updatedMessage;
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

    /// <summary>
    /// Answers "is this email free?" for the Add and Edit dialogs, so a duplicate is reported under
    /// the field before the form is posted instead of as a toast after a reload. The rule lives
    /// here: one account per email address, across every organisation.
    /// </summary>
    [HttpGet]
    public async Task<IActionResult> CheckEmail(string? email, int? excludeUserId = null)
    {
        var userId = _tenant.CurrentUserId;
        if (userId is null)
        {
            return Challenge();
        }

        var org = await _tenant.GetOrgForUserAsync(userId.Value);
        if (org is null)
        {
            return Json(new { available = false, message = "Your account is not linked to an organisation." });
        }

        var candidate = InputSanitizer.SanitizeEmail(email);
        if (string.IsNullOrWhiteSpace(candidate))
        {
            // Nothing to judge yet — the field's own "required" rule covers an empty box.
            return Json(new { available = true, message = (string?)null });
        }

        var taken = await FindByEmailAsync(candidate, excludeUserId) is not null;
        return Json(new
        {
            available = !taken,
            message = taken ? $"{candidate} already has an account." : null
        });
    }

    private Task<ApplicationUser?> FindByEmailAsync(string email, int? exceptUserId = null) =>
        _userManager.Users.FirstOrDefaultAsync(u =>
            u.Email != null
            && u.Email.ToLower() == email.ToLower()
            && (exceptUserId == null || u.Id != exceptUserId));
}
