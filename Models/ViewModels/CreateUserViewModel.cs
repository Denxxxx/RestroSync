using System.ComponentModel.DataAnnotations;

namespace RestroSync.Models.ViewModels;

/// <summary>
/// Payload for creating a new staff user from the Manage Users page.
/// Server-side DataAnnotations validation (enforced by the controller) plus
/// client-side unobtrusive validation in the view.
/// </summary>
public class CreateUserViewModel
{
    [Required(ErrorMessage = "Full name is required.")]
    [StringLength(100, MinimumLength = 2, ErrorMessage = "Full name must be between 2 and 100 characters.")]
    // ASCII letters + Latin-1/Latin Extended-A range so the rule also works with
    // jQuery validate in the browser (which compiles patterns without the 'u' flag).
    [RegularExpression(@"^[a-zA-Z\u00C0-\u024F'\-\. ]+$", ErrorMessage = "Full name may only contain letters, spaces, and ' - .")]
    [Display(Name = "Full name")]
    public string FullName { get; set; } = string.Empty;

    [Required(ErrorMessage = "Email address is required.")]
    [EmailAddress(ErrorMessage = "Enter a valid email address.")]
    [StringLength(256, ErrorMessage = "Email address cannot exceed 256 characters.")]
    [Display(Name = "Email address")]
    public string Email { get; set; } = string.Empty;

    [Required(ErrorMessage = "Password is required.")]
    [DataType(DataType.Password)]
    [StringLength(100, MinimumLength = 8, ErrorMessage = "Password must be at least 8 characters.")]
    [RegularExpression(@"^(?=.*[a-z])(?=.*\d).+$", ErrorMessage = "Password must contain at least one lowercase letter and one digit.")]
    [Display(Name = "Password")]
    public string Password { get; set; } = string.Empty;

    [DataType(DataType.Password)]
    [Display(Name = "Confirm password")]
    [Compare(nameof(Password), ErrorMessage = "Passwords do not match.")]
    public string ConfirmPassword { get; set; } = string.Empty;

    [Display(Name = "Status")]
    public bool IsActive { get; set; } = true;

    [Required(ErrorMessage = "Please select a role.")]
    [Display(Name = "Role")]
    public string Role { get; set; } = string.Empty;
}
