using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc;

namespace RestroSync.Models.ViewModels;

/// <summary>
/// Self-service signup for a business owner who rents RestroSync for their
/// organisation. On submit the owner account + organisation are created and they
/// are sent to Stripe Checkout to pay for the chosen plan.
/// </summary>
public class RegisterViewModel
{
    [Required(ErrorMessage = "First name is required.")]
    [StringLength(100, MinimumLength = 1)]
    [Display(Name = "First name")]
    public string FirstName { get; set; } = string.Empty;

    [Required(ErrorMessage = "Last name is required.")]
    [StringLength(100, MinimumLength = 1)]
    [Display(Name = "Last name")]
    public string LastName { get; set; } = string.Empty;

    [Required(ErrorMessage = "Business / organisation name is required.")]
    [StringLength(150, MinimumLength = 2)]
    [Display(Name = "Business / organisation name")]
    public string OrganizationName { get; set; } = string.Empty;

    [Required(ErrorMessage = "Email address is required.")]
    [EmailAddress(ErrorMessage = "Enter a valid email address.")]
    [Display(Name = "Email address")]
    public string Email { get; set; } = string.Empty;

    [Required(ErrorMessage = "Password is required.")]
    [DataType(DataType.Password)]
    [StringLength(100, MinimumLength = 8, ErrorMessage = "Password must be at least 8 characters.")]
    [Display(Name = "Password")]
    public string Password { get; set; } = string.Empty;

    [Required(ErrorMessage = "Please confirm your password.")]
    [DataType(DataType.Password)]
    [Compare(nameof(Password), ErrorMessage = "Passwords do not match.")]
    [Display(Name = "Confirm password")]
    public string ConfirmPassword { get; set; } = string.Empty;

    /// <summary>Selected plan key (Starter | Growth | Scale).</summary>
    [Required]
    public string Plan { get; set; } = "Starter";

    /// <summary>Monthly | Annual.</summary>
    [Required]
    public string BillingCycle { get; set; } = "Monthly";

    /// <summary>
    /// The token Google's reCAPTCHA widget posts automatically as "g-recaptcha-response".
    /// Checked server-side by RecaptchaService; the widget only appears when the keys are
    /// configured in appsettings.json ("Recaptcha" section).
    /// </summary>
    [FromForm(Name = "g-recaptcha-response")]
    public string? RecaptchaToken { get; set; }
}
