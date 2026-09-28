using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc;

namespace RestroSync.Models.ViewModels;

/// <summary>
/// The "Forgot password?" form reached from the login page. It carries nothing but the address
/// (plus the captcha token), because the answer must be the same whether or not it exists.
/// </summary>
public class ForgotPasswordViewModel
{
    [Required(ErrorMessage = "Email address is required.")]
    [EmailAddress(ErrorMessage = "Enter a valid email address.")]
    [Display(Name = "Email address")]
    public string Email { get; set; } = string.Empty;

    /// <summary>Posted automatically by the reCAPTCHA widget (only rendered when the keys are set).</summary>
    [FromForm(Name = "g-recaptcha-response")]
    public string? RecaptchaToken { get; set; }
}

/// <summary>
/// The "enter the code we emailed you" form. <see cref="Ticket"/> is a signed, tamper-proof ticket
/// naming the account and purpose (sign-up confirmation or password reset); the code itself is the
/// secret that gets checked against the database.
/// </summary>
public class VerifyCodeViewModel
{
    public string Ticket { get; set; } = string.Empty;

    /// <summary><see cref="RestroSync.Services.EmailCodePurposes"/> — decides the wording of the page.</summary>
    public string Purpose { get; set; } = string.Empty;

    /// <summary>The address the code went to, so the visitor knows which inbox to open.</summary>
    public string? Email { get; set; }

    [Required(ErrorMessage = "Enter the 6-digit code from the email.")]
    [RegularExpression(@"^\d{6}$", ErrorMessage = "The code is 6 digits — numbers only.")]
    [Display(Name = "6-digit code")]
    public string Code { get; set; } = string.Empty;

    /// <summary>Digits and lifetime come from the policy so the copy on the page cannot drift from it.</summary>
    public int Digits { get; set; } = 6;

    public int ExpiryMinutes { get; set; } = 15;
}

/// <summary>
/// The "choose a new password" form, opened once the reset code has been accepted. The ticket is
/// the short-lived proof of that; no Identity token is exposed to the browser.
/// </summary>
public class ResetPasswordViewModel
{
    public string Ticket { get; set; } = string.Empty;

    [Required(ErrorMessage = "Choose a new password.")]
    [DataType(DataType.Password)]
    [StringLength(100, MinimumLength = 8, ErrorMessage = "Use at least 8 characters, including a number.")]
    public string Password { get; set; } = string.Empty;

    [DataType(DataType.Password)]
    [Compare(nameof(Password), ErrorMessage = "Passwords do not match.")]
    public string ConfirmPassword { get; set; } = string.Empty;
}
