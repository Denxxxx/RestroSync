using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc;

namespace RestroSync.Models;

public class LoginViewModel
{
    [Required(ErrorMessage = "Email address is required.")]
    [EmailAddress(ErrorMessage = "Enter a valid email address.")]
    [Display(Name = "Email address")]
    public string Email { get; set; } = string.Empty;

    [Required(ErrorMessage = "Password is required.")]
    [DataType(DataType.Password)]
    [Display(Name = "Password")]
    public string Password { get; set; } = string.Empty;

    [Display(Name = "Remember me")]
    public bool RememberMe { get; set; }

    /// <summary>
    /// The token Google's reCAPTCHA widget posts automatically as "g-recaptcha-response".
    /// Checked server-side by RecaptchaService; the widget is only shown when the keys
    /// are configured in appsettings.json ("Recaptcha" section).
    /// </summary>
    [FromForm(Name = "g-recaptcha-response")]
    public string? RecaptchaToken { get; set; }

    [HiddenInput]
    public string? ReturnUrl { get; set; }
}
