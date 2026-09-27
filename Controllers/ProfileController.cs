using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using RestroSync.Data;
using RestroSync.Models;
using RestroSync.Models.ViewModels;
using RestroSync.Services;

namespace RestroSync.Controllers;

/// <summary>
/// The signed-in user's own profile: basic account information, an optional profile picture
/// (uploaded to Cloudinary with a server-side signature), a password change, and — for owners and
/// managers — the branch's sidebar brand (logo + name).
///
/// Reachable by EVERY role, and it renders inside the layout of the area the account works in so
/// the sidebar stays put. The password rule is role-based: staff accounts (Cashier / Kitchen /
/// Inventory) may change their password ONCE, while Manager, Owner and the platform admin may
/// change it as often as they like.
/// </summary>
[Authorize]
public class ProfileController : Controller
{
    /// <summary>Roles allowed to change their password without limit.</summary>
    private static readonly string[] UnlimitedPasswordRoles = { "Manager", "Owner", "PlatformAdmin" };

    /// <summary>Largest picture accepted from the browser (Cloudinary re-encodes it afterwards).</summary>
    private const long MaxPictureBytes = 5 * 1024 * 1024;

    private readonly UserManager<ApplicationUser> _userManager;
    private readonly SignInManager<ApplicationUser> _signInManager;
    private readonly AppDbContext _db;
    private readonly TenantService _tenant;
    private readonly CloudinaryService _cloudinary;
    private readonly ILogger<ProfileController> _logger;

    public ProfileController(
        UserManager<ApplicationUser> userManager,
        SignInManager<ApplicationUser> signInManager,
        AppDbContext db,
        TenantService tenant,
        CloudinaryService cloudinary,
        ILogger<ProfileController> logger)
    {
        _userManager = userManager;
        _signInManager = signInManager;
        _db = db;
        _tenant = tenant;
        _cloudinary = cloudinary;
        _logger = logger;
    }

    [HttpGet]
    public async Task<IActionResult> Index()
    {
        var user = await _userManager.GetUserAsync(User);
        if (user is null)
        {
            return Challenge();
        }

        var model = await BuildViewModelAsync(user);
        await ApplyBrandingAsync(model, user.Id);

        return View(model);
    }

    /// <summary>Replaces the profile picture with an uploaded image.</summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Picture(IFormFile? picture)
    {
        var user = await _userManager.GetUserAsync(User);
        if (user is null)
        {
            return Challenge();
        }

        if (picture is null || picture.Length == 0)
        {
            TempData["ErrorMessage"] = "Choose an image file to upload.";
            return RedirectToAction(nameof(Index));
        }

        if (picture.Length > MaxPictureBytes)
        {
            TempData["ErrorMessage"] = "That picture is larger than 5 MB. Please pick a smaller one.";
            return RedirectToAction(nameof(Index));
        }

        if (picture.ContentType is null || !picture.ContentType.StartsWith("image/", StringComparison.OrdinalIgnoreCase))
        {
            TempData["ErrorMessage"] = "Only image files (JPG, PNG or WebP) can be used as a profile picture.";
            return RedirectToAction(nameof(Index));
        }

        if (!_cloudinary.IsConfigured)
        {
            TempData["ErrorMessage"] = "Picture uploads are not configured yet — ask the platform admin to add the Cloudinary keys.";
            return RedirectToAction(nameof(Index));
        }

        try
        {
            await using var stream = picture.OpenReadStream();
            var upload = await _cloudinary.UploadProfilePictureAsync(
                stream, picture.FileName, picture.ContentType, user.Id, HttpContext.RequestAborted);

            // Replacing: drop the previous asset so the account's storage only ever holds the picture
            // that is actually in use, but never lose the new one over a failed delete.
            await DeleteCloudinaryAssetAsync(user.ProfilePicturePublicId);

            user.ProfilePictureUrl = upload.SecureUrl;
            user.ProfilePicturePublicId = upload.PublicId;
            user.UpdatedAt = DateTime.UtcNow;

            var result = await _userManager.UpdateAsync(user);
            if (!result.Succeeded)
            {
                TempData["ErrorMessage"] = string.Join(" ", result.Errors.Select(e => e.Description));
                return RedirectToAction(nameof(Index));
            }

            TempData["SuccessMessage"] = "Your profile picture was updated.";
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Uploading a profile picture for user {UserId} failed.", user.Id);
            TempData["ErrorMessage"] = ex is InvalidOperationException
                ? $"The picture could not be uploaded — {ex.Message}"
                : "The picture could not be uploaded. Please try again.";
        }

        return RedirectToAction(nameof(Index));
    }

    /// <summary>
    /// Removes the caller's own profile picture: the account stops pointing at the image AND the
    /// asset is destroyed on Cloudinary, so removing a photo also frees the storage instead of
    /// leaving an orphan behind. The initials avatar takes over on every page.
    /// </summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> RemovePicture()
    {
        var user = await _userManager.GetUserAsync(User);
        if (user is null)
        {
            return Challenge();
        }

        if (string.IsNullOrWhiteSpace(user.ProfilePictureUrl) && string.IsNullOrWhiteSpace(user.ProfilePicturePublicId))
        {
            TempData["ErrorMessage"] = "You don't have a profile picture to remove.";
            return RedirectToAction(nameof(Index));
        }

        var previousPublicId = user.ProfilePicturePublicId;

        try
        {
            user.ProfilePictureUrl = null;
            user.ProfilePicturePublicId = null;
            user.UpdatedAt = DateTime.UtcNow;

            var result = await _userManager.UpdateAsync(user);
            if (!result.Succeeded)
            {
                TempData["ErrorMessage"] = string.Join(" ", result.Errors.Select(e => e.Description));
                return RedirectToAction(nameof(Index));
            }

            // Only after the row has let go of the picture: an asset must never be destroyed while
            // the account still points at it.
            await DeleteCloudinaryAssetAsync(previousPublicId);

            TempData["SuccessMessage"] = "Your profile picture was removed.";
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Removing the profile picture of user {UserId} failed.", user.Id);
            TempData["ErrorMessage"] = "The profile picture could not be removed. Please try again.";
        }

        return RedirectToAction(nameof(Index));
    }

    /// <summary>
    /// Changes the caller's own password. Staff may only do this once; Manager/Owner/Platform admin
    /// have no limit.
    /// </summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Password(string? currentPassword, string? newPassword, string? confirmPassword)
    {
        var user = await _userManager.GetUserAsync(User);
        if (user is null)
        {
            return Challenge();
        }

        // Read ONCE, up front: RefreshSignInAsync (below) re-issues the sign-in cookie and swaps the
        // request's principal, after which User.IsInRole no longer sees the membership role claims
        // this guard just checked. Capturing the answer keeps the guard and the message consistent.
        var unlimitedChanges = HasUnlimitedPasswordChanges();

        if (!CanChangePassword(user, unlimitedChanges, out var refusal))
        {
            TempData["ErrorMessage"] = refusal;
            return RedirectToAction(nameof(Index));
        }

        if (string.IsNullOrWhiteSpace(currentPassword)
            || string.IsNullOrWhiteSpace(newPassword)
            || string.IsNullOrWhiteSpace(confirmPassword))
        {
            TempData["ErrorMessage"] = "Fill in your current password, the new password and the confirmation.";
            return RedirectToAction(nameof(Index));
        }

        if (!string.Equals(newPassword, confirmPassword, StringComparison.Ordinal))
        {
            TempData["ErrorMessage"] = "The new password and the confirmation do not match.";
            return RedirectToAction(nameof(Index));
        }

        var result = await _userManager.ChangePasswordAsync(user, currentPassword, newPassword);
        if (!result.Succeeded)
        {
            TempData["ErrorMessage"] = string.Join(" ", result.Errors.Select(e => e.Description));
            return RedirectToAction(nameof(Index));
        }

        // Record the change so a staff account can never do it a second time.
        user.PasswordChangedAt = DateTime.UtcNow;
        user.UpdatedAt = DateTime.UtcNow;
        await _userManager.UpdateAsync(user);

        // Changing a password rotates the security stamp, which would otherwise sign the user out.
        await _signInManager.RefreshSignInAsync(user);

        TempData["SuccessMessage"] = unlimitedChanges
            ? "Your password was changed."
            : "Your password was changed. Staff accounts can change it once — ask your manager or owner if you need it reset again.";

        return RedirectToAction(nameof(Index));
    }

    /// <summary>
    /// Saves the branch's sidebar brand: the name shown next to the logo, and the logo itself.
    ///
    /// Owner and Manager only. A new logo REPLACES the branch's current one (the asset it replaced is
    /// deleted from Cloudinary, so storage never accumulates orphans), removing it hands the sidebar
    /// back to the RestroSync default, and an empty name is refused — the brand block must never
    /// render blank.
    /// </summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Branding(string? restaurantName, IFormFile? logo, bool removeLogo = false)
    {
        if (!CanEditBranding())
        {
            TempData["ErrorMessage"] = "Only an owner or manager can change the sidebar logo and name.";
            return RedirectToAction(nameof(Index));
        }

        var userId = _tenant.CurrentUserId;
        if (userId is null)
        {
            return Challenge();
        }

        var current = await _tenant.ResolveRestaurantAsync(userId.Value);
        if (current is null)
        {
            TempData["ErrorMessage"] = "No branch is assigned to your account yet, so there is no brand to edit.";
            return RedirectToAction(nameof(Index));
        }

        var name = (restaurantName ?? string.Empty).Trim();
        if (name.Length == 0)
        {
            TempData["ErrorMessage"] = "Enter the restaurant name — the sidebar cannot show an empty name.";
            return RedirectToAction(nameof(Index));
        }

        var branch = await _db.Restaurants.FirstOrDefaultAsync(r => r.RestaurantId == current.RestaurantId);
        if (branch is null)
        {
            TempData["ErrorMessage"] = "That branch no longer exists.";
            return RedirectToAction(nameof(Index));
        }

        branch.RestaurantName = InputSanitizer.SanitizeText(name, 200);
        branch.UpdatedAt = DateTime.UtcNow;

        if (removeLogo && logo is not { Length: > 0 })
        {
            await DeleteCloudinaryAssetAsync(branch.LogoPublicId);
            branch.LogoUrl = null;
            branch.LogoPublicId = null;
            await _db.SaveChangesAsync();

            TempData["SuccessMessage"] = $"\"{branch.RestaurantName}\" is back to the default RestroSync logo.";
            return RedirectToAction(nameof(Index));
        }

        if (logo is { Length: > 0 })
        {
            if (logo.Length > MaxPictureBytes)
            {
                TempData["ErrorMessage"] = "That logo is larger than 5 MB. Please pick a smaller image.";
                return RedirectToAction(nameof(Index));
            }

            if (logo.ContentType is null || !logo.ContentType.StartsWith("image/", StringComparison.OrdinalIgnoreCase))
            {
                TempData["ErrorMessage"] = "Only image files (PNG, JPG or WebP) can be used as a logo.";
                return RedirectToAction(nameof(Index));
            }

            if (!_cloudinary.IsConfigured)
            {
                TempData["ErrorMessage"] = "Logo uploads are not configured yet — ask the platform admin to add the Cloudinary keys.";
                return RedirectToAction(nameof(Index));
            }

            CloudinaryUpload upload;
            try
            {
                await using var stream = logo.OpenReadStream();
                upload = await _cloudinary.UploadRestaurantLogoAsync(
                    stream, logo.FileName, logo.ContentType, branch.RestaurantId, HttpContext.RequestAborted);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Restaurant logo upload failed for branch {RestaurantId}", branch.RestaurantId);
                TempData["ErrorMessage"] = "The logo could not be uploaded. Please try again.";
                return RedirectToAction(nameof(Index));
            }

            // Replace: dispose of the asset the branch was using only after the new upload succeeded.
            await DeleteCloudinaryAssetAsync(branch.LogoPublicId);
            branch.LogoUrl = upload.SecureUrl;
            branch.LogoPublicId = upload.PublicId;
            await _db.SaveChangesAsync();

            TempData["SuccessMessage"] = $"New logo and name saved for \"{branch.RestaurantName}\".";
            return RedirectToAction(nameof(Index));
        }

        await _db.SaveChangesAsync();
        TempData["SuccessMessage"] = $"Name saved — \"{branch.RestaurantName}\" is what the sidebar shows now.";
        return RedirectToAction(nameof(Index));
    }

    // ------------------------------------------------------------------ helpers

    private async Task<ProfileViewModel> BuildViewModelAsync(ApplicationUser user)
    {
        var unlimited = HasUnlimitedPasswordChanges();
        var usedSingleChange = !unlimited && user.PasswordChangedAt.HasValue;

        await ApplyAreaChromeAsync(user.Id);

        return new ProfileViewModel
        {
            FullName = user.FullName,
            Email = user.Email ?? string.Empty,
            RoleLabel = RoleLabel(),
            MembershipSummary = await DescribeMembershipAsync(user.Id),
            ProfilePictureUrl = user.ProfilePictureUrl,
            CreatedAt = user.CreatedAt,
            IsActive = user.IsActive,
            PasswordChangedAt = user.PasswordChangedAt,
            UnlimitedPasswordChanges = unlimited,
            CanChangePassword = !usedSingleChange,
            CanUploadPicture = true,
            PictureUploadProblem = _cloudinary.IsConfigured
                ? null
                : "Picture uploads need the Cloudinary keys in appsettings.json before a photo can be saved."
        };
    }

    /// <summary>Owner or Manager — the roles that may change the branch's sidebar brand.</summary>
    private bool CanEditBranding() => User.IsInRole("Owner") || User.IsInRole("Manager");

    /// <summary>
    /// Fills the branding section of the page: which branch's brand it shows (the account's current
    /// branch) and anything that would stop a save from working.
    /// </summary>
    private async Task ApplyBrandingAsync(ProfileViewModel model, int userId)
    {
        model.CanEditBranding = CanEditBranding();
        if (!model.CanEditBranding)
        {
            return;
        }

        var branch = await _tenant.ResolveRestaurantAsync(userId);
        if (branch is null)
        {
            model.BrandingProblem = "Your account is not assigned to a branch yet, so there is no brand to edit. Ask the account owner to add you to one.";
            return;
        }

        model.BrandRestaurantId = branch.RestaurantId;
        model.BrandRestaurantName = branch.RestaurantName;
        model.BrandLogoUrl = branch.LogoUrl;

        if (!_cloudinary.IsConfigured)
        {
            model.BrandingProblem = "Logo uploads need the Cloudinary keys in appsettings.json — the name can still be saved.";
        }
    }

    /// <summary>
    /// Renders the page inside the layout (and toast partial) of the area the account belongs to,
    /// so the sidebar, its links and the success/error toast all behave like the rest of the app.
    ///
    /// The layout asks for "_Sidebar"/"_Navbar" by name, which MVC resolves relative to THIS page
    /// (Views/Profile/…) and then Views/Shared — never inside the area folder, because the request
    /// carries no area. Views/Profile/_Sidebar.cshtml and _Navbar.cshtml forward to the area copies,
    /// which is why the area name is passed along as well.
    /// </summary>
    private async Task ApplyAreaChromeAsync(int userId)
    {
        // Staff roles each have their own area (CashierStaff / KitchenStaff / InventoryStaff), so
        // this resolves to that area's layout, sidebar and toast.
        var area = await _tenant.ResolveHomeAreaAsync(userId);
        if (string.IsNullOrEmpty(area))
        {
            // No membership anywhere: there is no area chrome to borrow, so the view falls back to
            // the public layout instead of pointing at an area folder that doesn't exist.
            return;
        }

        ViewData["ProfileArea"] = area;
        ViewData["ProfileLayout"] = $"/Areas/{area}/Views/Shared/_Layout.cshtml";
        ViewData["ProfileToast"] = $"/Areas/{area}/Views/Shared/_Toast.cshtml";
    }

    private bool HasUnlimitedPasswordChanges() => UnlimitedPasswordRoles.Any(User.IsInRole);

    /// <summary>
    /// Best-effort removal of a Cloudinary asset, used when a picture is REPLACED and when it is
    /// REMOVED. A failure is logged and swallowed on purpose: a storage hiccup must never undo the
    /// change the user just made (an orphaned asset can be cleaned up later, a broken profile page
    /// cannot).
    /// </summary>
    private async Task DeleteCloudinaryAssetAsync(string? publicId)
    {
        if (string.IsNullOrWhiteSpace(publicId))
        {
            return;
        }

        try
        {
            await _cloudinary.DeleteAsync(publicId, HttpContext.RequestAborted);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not delete the Cloudinary asset {PublicId}.", publicId);
        }
    }

    private bool CanChangePassword(ApplicationUser user, bool unlimitedChanges, out string refusal)
    {
        refusal = string.Empty;

        if (unlimitedChanges || !user.PasswordChangedAt.HasValue)
        {
            return true;
        }

        refusal = "Staff accounts can change their own password once, and yours has already been changed. "
                  + "Ask your manager or the owner to reset it for you.";
        return false;
    }

    private string RoleLabel()
    {
        if (User.IsInRole("PlatformAdmin")) return "Platform admin";
        if (User.IsInRole("Owner")) return "Owner";
        if (User.IsInRole("Manager")) return "Manager";
        if (User.IsInRole("Cashier")) return "Cashier";
        if (User.IsInRole("Kitchen Staff")) return "Kitchen staff";
        if (User.IsInRole("Inventory Staff")) return "Inventory staff";
        return "Staff";
    }

    /// <summary>Reads the membership rows into something a human can read on the profile page.</summary>
    private async Task<string?> DescribeMembershipAsync(int userId)
    {
        if (await _db.PlatformAdmins.AnyAsync(p => p.UserId == userId))
        {
            return "Platform administrator";
        }

        var organizations = await _db.OrganizationMembers
            .Where(m => m.UserId == userId)
            .Select(m => m.Organization.OrgName)
            .ToListAsync();

        if (organizations.Count > 0)
        {
            return "Owner of " + string.Join(", ", organizations);
        }

        var restaurants = await _db.RestaurantMembers
            .Where(m => m.UserId == userId)
            .Select(m => new { m.Role, m.Restaurant.RestaurantName })
            .ToListAsync();

        return restaurants.Count == 0
            ? null
            : string.Join(" · ", restaurants.Select(r => $"{r.Role} at {r.RestaurantName}"));
    }
}
