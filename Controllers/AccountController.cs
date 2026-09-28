using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using RestroSync.Data;
using RestroSync.Models;
using RestroSync.Models.ViewModels;
using RestroSync.Services;

namespace RestroSync.Controllers;

/// <summary>
/// Self-service signup + Stripe billing for business owners renting RestroSync.
/// Shared login lives in RestroSyncController, served at /Login.
/// </summary>
public class AccountController : Controller
{
    /// <summary>How long a "continue to payment" ticket stays usable after the address is confirmed.</summary>
    private const int SetupTicketHours = 24;

    /// <summary>How long a "type the code" ticket stays usable — time to open the inbox, not the code's own 15 minutes.</summary>
    private const int CodeTicketMinutes = 60;

    /// <summary>How long the "choose a new password" ticket stays usable after a reset code is accepted.</summary>
    private const int PasswordTicketMinutes = 15;

    private readonly UserManager<ApplicationUser> _userManager;
    private readonly AppDbContext _db;
    private readonly StripeService _stripe;
    private readonly BillingTracker _tracker;
    private readonly RecaptchaService _recaptcha;
    private readonly AccountMailer _mailer;
    private readonly BillingMailer _billingMailer;
    private readonly EmailCodeService _codes;
    private readonly IDataProtector _setupProtector;
    private readonly IDataProtector _codeProtector;
    private readonly ILogger<AccountController> _logger;

    public AccountController(
        UserManager<ApplicationUser> userManager,
        AppDbContext db,
        StripeService stripe,
        BillingTracker tracker,
        RecaptchaService recaptcha,
        AccountMailer mailer,
        BillingMailer billingMailer,
        EmailCodeService codes,
        IDataProtectionProvider protection,
        ILogger<AccountController> logger)
    {
        _userManager = userManager;
        _db = db;
        _stripe = stripe;
        _tracker = tracker;
        _recaptcha = recaptcha;
        _mailer = mailer;
        _billingMailer = billingMailer;
        _codes = codes;
        _setupProtector = protection.CreateProtector("RestroSync.Account.Setup");
        _codeProtector = protection.CreateProtector("RestroSync.Account.Code");
        _logger = logger;
    }

    [HttpGet]
    [AllowAnonymous]
    public async Task<IActionResult> Register(string? plan = "Growth", string? cycle = "Monthly")
    {
        var p = Plans.Find(plan) ?? Plans.All.First(x => x.Key == "Growth");
        var normalizedCycle = string.Equals(cycle, "Annual", StringComparison.OrdinalIgnoreCase) ? "Annual" : "Monthly";
        ViewData["DisplayPlan"] = await _tracker.ApplyDbPriceAsync(p);
        return View(new RegisterViewModel
        {
            Plan = p.Key,
            BillingCycle = normalizedCycle
        });
    }

    [HttpPost]
    [AllowAnonymous]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Register(RegisterViewModel model)
    {
        // Normalise/validate plan + cycle before doing anything.
        var plan = Plans.Find(model.Plan) ?? Plans.All.First(p => p.Key == "Growth");
        var cycle = string.Equals(model.BillingCycle, "Annual", StringComparison.OrdinalIgnoreCase) ? "Annual" : "Monthly";
        model.Plan = plan.Key;
        model.BillingCycle = cycle;

        // Overlay the DB catalogue price so the order summary AND the Stripe Checkout amount
        // match what is stored in subscription_prices (single source for money).
        var pricedPlan = await _tracker.ApplyDbPriceAsync(plan);
        ViewData["DisplayPlan"] = pricedPlan;

        model.FirstName = InputSanitizer.SanitizeText(model.FirstName, 100);
        model.LastName = InputSanitizer.SanitizeText(model.LastName, 100);
        model.OrganizationName = InputSanitizer.SanitizeText(model.OrganizationName, 150);
        model.Email = InputSanitizer.SanitizeEmail(model.Email);

        if (!ModelState.IsValid)
        {
            return View(model);
        }

        // reCAPTCHA (skipped entirely until the keys are set in appsettings.json "Recaptcha").
        var captchaOk = await _recaptcha.VerifyAsync(
            model.RecaptchaToken,
            HttpContext.Connection.RemoteIpAddress?.ToString());
        if (!captchaOk)
        {
            ModelState.AddModelError(string.Empty, "Please confirm you are not a robot.");
            return View(model);
        }

        if (await FindByEmailAsync(model.Email) is not null)
        {
            ModelState.AddModelError(nameof(model.Email),
                "An account with this email address already exists. Please sign in instead.");
            return View(model);
        }

        // 1) Create the owner account (global role = Owner). When a mail provider is configured the
        //    address starts UNCONFIRMED: the signup flow is signup → verify email → billing, so the
        //    owner has to prove they own the address before they can sign in or reach checkout.
        //    Without mail (local/self-hosted) we keep them confirmed, otherwise signup is a dead end.
        var user = new ApplicationUser
        {
            UserName = model.Email,
            Email = model.Email,
            EmailConfirmed = !_mailer.IsConfigured,
            FirstName = model.FirstName,
            LastName = model.LastName,
            IsActive = true
        };
        var result = await _userManager.CreateAsync(user, model.Password);
        if (!result.Succeeded)
        {
            foreach (var error in result.Errors)
            {
                ModelState.AddModelError(string.Empty, error.Description);
            }
            return View(model);
        }

        // 2) Create the organisation (tenant) + default branch + owner membership.
        var slug = await MakeUniqueSlugAsync(model.OrganizationName);
        var org = new Organization
        {
            OrgName = model.OrganizationName,
            Slug = slug,
            Status = "Pending",
            Plan = plan.Key,
            BillingCycle = cycle,
            SubscriptionStatus = "incomplete",
            BranchLimit = plan.BranchLimit,
            SeatLimit = plan.SeatLimit,
            CreatedAt = DateTime.UtcNow
        };
        _db.Organizations.Add(org);
        await _db.SaveChangesAsync();

        _db.OrganizationMembers.Add(new OrganizationMember
        {
            OrgId = org.OrgId,
            UserId = user.Id,
            Role = "Owner"
        });
        await _db.SaveChangesAsync();

        // NOTE: no branch is created here on purpose — the owner adds their own branches
        // from Owner → Branches after signing in.

        // Record the pending subscription (chosen plan price) per the billing ERD.
        var subPrice = await _tracker.FindPriceAsync(plan.Key, cycle);
        if (subPrice is not null)
        {
            var pendingSub = await _tracker.EnsureSubscriptionAsync(
                org.OrgId, subPrice.PriceId, "incomplete", null, null, null, null);
            await _tracker.LinkRestaurantsAsync(pendingSub);
        }

        // 3) Confirm the address with a six-digit code before any payment. The account stays unusable
        //    until the code is typed, and the code page is the only way to reach billing.
        if (_mailer.IsConfigured)
        {
            var code = await _codes.IssueAsync(user.Id, EmailCodePurposes.VerifyEmail);
            var sent = await _mailer.SendCodeAsync(user, code, EmailCodePurposes.VerifyEmail);
            if (!sent)
            {
                _logger.LogError("Could not send the confirmation code to {Email}.", model.Email);
                TempData["CodeMessage"] =
                    "We could not send the confirmation email just now. Use \"Send a new code\" on the next page, "
                    + "or ask the platform admin to check the mail settings on the server.";
                TempData["CodeSent"] = false;
            }

            return RedirectToAction(nameof(VerifyCode), new
            {
                ticket = CodeTicket(user.Id, EmailCodePurposes.VerifyEmail, model.Email)
            });
        }

        // No mail provider on this server: keep the straight-to-billing path so signup still works.
        _logger.LogWarning("Email is not configured — {Email} was created already confirmed.", model.Email);
        var url = await CheckoutUrlAsync(org, plan, cycle, model.Email);
        if (url is null)
        {
            ModelState.AddModelError(string.Empty,
                "We could not start payment right now. Please try again in a moment.");
            return View(model);
        }

        return Redirect(url);
    }

    /// <summary>
    /// Landing page after payment. When a valid Checkout session is present it
    /// verifies the payment and activates the tenant (the webhook also does this
    /// in production); the owner then signs in via the shared login page.
    /// </summary>
    [HttpGet]
    [AllowAnonymous]
    public async Task<IActionResult> PaymentSuccess(string? session_id = null, bool demo = false)
    {
        ViewData["Demo"] = demo;
        ViewData["SetupMessage"] = TempData["SetupMessage"];

        if (!demo && !string.IsNullOrWhiteSpace(session_id))
        {
            try
            {
                var session = await _stripe.GetSessionAsync(session_id);
                if (session is not null && session.PaymentStatus == "paid")
                {
                    var slug = session.ClientReferenceId
                               ?? (session.Metadata != null && session.Metadata.TryGetValue("orgSlug", out var s) ? s : null);
                    if (!string.IsNullOrWhiteSpace(slug))
                    {
                        // Pull the real invoice / charge / receipt / period data from Stripe so
                        // the billing records are complete even if the webhook isn't running.
                        var billing = await _stripe.GetCheckoutBillingInfoAsync(session);

                        await ActivateOrgAsync(slug, session.CustomerId, session.SubscriptionId, billing.PeriodEnd);

                        // Record the subscription + this payment so the admin has billing history.
                        var org = await _db.Organizations.FirstOrDefaultAsync(o => o.Slug == slug);
                        if (org is not null)
                        {
                            var plan = session.Metadata != null && session.Metadata.TryGetValue("plan", out var pl) && !string.IsNullOrWhiteSpace(pl)
                                ? pl
                                : org.Plan;
                            var cycle = session.Metadata != null && session.Metadata.TryGetValue("cycle", out var cy) && !string.IsNullOrWhiteSpace(cy)
                                ? cy
                                : org.BillingCycle;

                        // Record subscription → subscription_restaurants → invoice → payment (billing ERD).
                        var price = await _tracker.FindPriceAsync(plan, cycle);
                        if (price is not null)
                        {
                            var sub = await _tracker.EnsureSubscriptionAsync(
                                org.OrgId, price.PriceId, "active",
                                session.CustomerId, session.SubscriptionId, billing.PeriodStart, billing.PeriodEnd);
                            await _tracker.LinkRestaurantsAsync(sub);

                            // Idempotent: the Stripe webhook may also record this same
                            // purchase, so only create one invoice/payment per month.
                            if (!await _tracker.HasInvoiceForMonthAsync(sub.SubscriptionId, DateTime.UtcNow))
                            {
                                var invoice = await _tracker.IssueInvoiceAsync(
                                    sub, billing.InvoiceId, 0m, $"{DateTime.UtcNow:MMM yyyy} · {cycle}");
                                await _tracker.RecordPaymentAsync(
                                    invoice, billing.AmountPaid ?? invoice.Total, "Stripe",
                                    billing.PaymentReference ?? session.PaymentIntentId, DateTime.UtcNow,
                                    billing.ReceiptUrl, billing.ChargeId);

                                // Send the owner their receipt. The invoice carries the "already
                                // emailed" marker, so the webhook recording the same payment will
                                // not send a second copy.
                                await _billingMailer.SendReceiptIfNeededAsync(
                                    invoice.InvoiceId, PublicUrl.BaseUrl(Request));
                            }
                        }
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Could not confirm Stripe session {SessionId}.", session_id);
            }
        }

        return View();
    }

    [HttpGet]
    [AllowAnonymous]
    public IActionResult PaymentCancelled(string? plan = "Growth", string? cycle = "Monthly")
    {
        ViewData["Plan"] = plan;
        ViewData["Cycle"] = cycle;
        return View();
    }

    // ------------------------------------------------- account recovery by email

    /// <summary>The "Forgot password?" form, linked from the login page.</summary>
    [HttpGet]
    [AllowAnonymous]
    public IActionResult ForgotPassword()
    {
        return View(new ForgotPasswordViewModel());
    }

    /// <summary>
    /// Emails a single-use reset link. When the address has no account the answer is deliberately
    /// neutral (this page must not become a way to discover who has one) — but a REFUSED send is a
    /// server problem, not account information, so it is reported: waiting for a message that the
    /// provider already rejected is far worse than being told.
    /// </summary>
    [HttpPost]
    [AllowAnonymous]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ForgotPassword(ForgotPasswordViewModel model)
    {
        if (!ModelState.IsValid)
        {
            return View(model);
        }

        var captchaOk = await _recaptcha.VerifyAsync(
            model.RecaptchaToken,
            HttpContext.Connection.RemoteIpAddress?.ToString());

        if (!captchaOk)
        {
            ModelState.AddModelError(string.Empty, "Please confirm you are not a robot.");
            return View(model);
        }

        // Say so plainly when the SERVER has no email set up: that is configuration, not account
        // information, and it saves the user waiting for a message that cannot arrive.
        if (!_mailer.IsConfigured)
        {
            ModelState.AddModelError(string.Empty,
                "Email is not set up on this server yet, so a reset link cannot be sent. Please ask the platform admin.");
            return View(model);
        }

        model.Email = InputSanitizer.SanitizeEmail(model.Email);

        var user = await FindByEmailAsync(model.Email);

        // An address with no account follows the SAME path as one that has: the code page renders and
        // no code is issued. Redirecting only real accounts would turn this page into an account
        // enumerator, and the visitor cannot tell the difference until no mail arrives.
        if (user is null || !user.IsActive)
        {
            _logger.LogInformation("Password reset requested for an unknown or inactive address.");
            return RedirectToAction(nameof(VerifyCode), new
            {
                ticket = CodeTicket(0, EmailCodePurposes.ResetPassword, model.Email)
            });
        }

        var code = await _codes.IssueAsync(user.Id, EmailCodePurposes.ResetPassword);
        var sent = await _mailer.SendCodeAsync(user, code, EmailCodePurposes.ResetPassword);
        if (!sent)
        {
            // Logged with the provider's own reason; the visitor is told rather than left waiting.
            _logger.LogWarning("Password reset code for {Email} could not be sent.", model.Email);
            TempData["ErrorMessage"] =
                "We could not send the reset email — the mail provider refused it. "
                + "Please ask the platform admin to check the email settings, then try again.";
            return RedirectToAction(nameof(ForgotPassword));
        }

        return RedirectToAction(nameof(VerifyCode), new
        {
            ticket = CodeTicket(user.Id, EmailCodePurposes.ResetPassword, model.Email!)
        });
    }

    /// <summary>The page the accepted reset code opens: choose the new password.</summary>
    [HttpGet]
    [AllowAnonymous]
    public async Task<IActionResult> ResetPassword(string? ticket)
    {
        var userId = ReadPasswordTicket(ticket);
        var user = userId is null ? null : await _userManager.FindByIdAsync(userId.Value.ToString());

        if (user is null)
        {
            ViewData["LinkInvalid"] = true;
            return View(new ResetPasswordViewModel());
        }

        return View(new ResetPasswordViewModel { Ticket = ticket! });
    }

    /// <summary>Sets the new password.</summary>
    [HttpPost]
    [AllowAnonymous]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ResetPassword(ResetPasswordViewModel model)
    {
        if (!ModelState.IsValid)
        {
            return View(model);
        }

        // The typed CODE was what authorised this, checked a moment ago; the ticket only proves the
        // session. Identity's own token is generated here and spent immediately, so the password policy
        // and the security-stamp rotation still come from Identity.
        var userId = ReadPasswordTicket(model.Ticket);
        var user = userId is null ? null : await _userManager.FindByIdAsync(userId.Value.ToString());

        if (user is null)
        {
            ViewData["LinkInvalid"] = true;
            return View(new ResetPasswordViewModel());
        }

        var token = await _userManager.GeneratePasswordResetTokenAsync(user);
        var result = await _userManager.ResetPasswordAsync(user, token, model.Password);

        if (!result.Succeeded)
        {
            if (result.Errors.Any(e => e.Code == "InvalidToken"))
            {
                TempData["ErrorMessage"] = "That reset session is no longer valid. Request a new code below.";
                return RedirectToAction(nameof(ForgotPassword));
            }

            foreach (var error in result.Errors)
            {
                ModelState.AddModelError(string.Empty, error.Description);
            }

            return View(model);
        }

        // Proving you can read the inbox is exactly what "confirmed" means, so a reset also confirms
        // an address that was never verified — otherwise an invited staff member stays locked out.
        if (!user.EmailConfirmed)
        {
            user.EmailConfirmed = true;
        }

        // Keep the "staff may change their own password once" rule honest: a reset counts as the change.
        user.PasswordChangedAt = DateTime.UtcNow;
        await _userManager.UpdateAsync(user);

        TempData["SuccessMessage"] = "Your password has been changed. You can sign in with it now.";
        return RedirectToAction("Login", "RestroSync");
    }

    /// <summary>
    /// The link in the "confirm your email" message. Used by staff accounts created by an owner or
    /// manager AND by self-service owner signups (who then continue to payment from this page).
    /// </summary>
    [HttpGet]
    [AllowAnonymous]
    public async Task<IActionResult> VerifyEmail(int userId, string? token)
    {
        var user = await _userManager.FindByIdAsync(userId.ToString());
        if (user is null || string.IsNullOrWhiteSpace(token))
        {
            ViewData["VerifyOk"] = false;
            ViewData["VerifyMessage"] = "That confirmation link is not valid. Ask an owner or manager to send a new one.";
            return View("VerifyEmail");
        }

        if (user.EmailConfirmed)
        {
            var pendingAgain = await PendingSetupAsync(user.Id);
            ViewData["VerifyOk"] = true;
            ViewData["VerifyMessage"] = pendingAgain is not null
                ? "Your address is already confirmed. One step left — set up your subscription."
                : "This address was already confirmed — you can sign in.";
            BindBillingStep(pendingAgain);
            return View("VerifyEmail");
        }

        // A signup that has not paid yet gets the payment button on this page (signup → verify → billing).
        var pending = await PendingSetupAsync(user.Id);

        var result = await _userManager.ConfirmEmailAsync(user, token);
        ViewData["VerifyOk"] = result.Succeeded;
        ViewData["VerifyMessage"] = !result.Succeeded
            ? "That confirmation link is no longer valid. Ask an owner or manager to send a new one."
            : pending is not null
                ? "Your email address is confirmed. One step left — set up your subscription."
                : "Your email address is confirmed. You can now sign in with the password you were given.";

        BindBillingStep(result.Succeeded ? pending : null);
        return View("VerifyEmail");
    }

    /// <summary>
    /// Publishes the "Continue to payment" step: a DataProtection-signed ticket naming the unpaid
    /// tenant, plus a readable summary for the page. The emailed confirmation token cannot be reused
    /// here (Identity burns it on first use) and a bare id would let anyone start a stranger's
    /// checkout — the signed ticket is what proves this page was reached from the email.
    /// </summary>
    private void BindBillingStep((Organization Org, PlanDefinition Plan, string Cycle)? pending)
    {
        if (pending is null)
        {
            return;
        }

        ViewData["BillingTicket"] = _setupProtector.Protect(
            $"{pending.Value.Org.OrgId}|{DateTime.UtcNow.Ticks}");
        ViewData["BillingSummary"] = $"{pending.Value.Plan.Name} · {pending.Value.Cycle}";
    }

    /// <summary>
    /// Validates a "continue to payment" ticket and returns the tenant it names, or null when it is
    /// forged, malformed, older than <see cref="SetupTicketHours"/>, or names a tenant that is gone.
    /// </summary>
    private async Task<Organization?> ResolveTicketAsync(string? ticket)
    {
        if (string.IsNullOrWhiteSpace(ticket))
        {
            return null;
        }

        string payload;
        try
        {
            payload = _setupProtector.Unprotect(ticket);
        }
        catch
        {
            return null; // forged, or the key ring was rotated/cleared since it was issued
        }

        var parts = payload.Split('|');
        if (parts.Length != 2
            || !int.TryParse(parts[0], out var orgId)
            || !long.TryParse(parts[1], out var issuedTicks))
        {
            return null;
        }

        if (DateTime.UtcNow - new DateTime(issuedTicks, DateTimeKind.Utc) > TimeSpan.FromHours(SetupTicketHours))
        {
            return null;
        }

        return await _db.Organizations.FirstOrDefaultAsync(o => o.OrgId == orgId);
    }

    /// <summary>
    /// The "enter the code we emailed you" page — the step between sign-up and payment, and between
    /// "forgot password" and choosing a new password. Reached only with a signed ticket, so the
    /// account it belongs to cannot be swapped by editing the URL or a hidden field.
    /// </summary>
    [HttpGet]
    [AllowAnonymous]
    public async Task<IActionResult> VerifyCode(string? ticket)
    {
        var parsed = ReadCodeTicket(ticket);
        if (parsed is null)
        {
            ViewData["CodeInvalid"] = true;
            return View(new VerifyCodeViewModel());
        }

        // A sign-up whose address is already confirmed belongs on the payment step, not on a code
        // page that can no longer do anything (back button, second tab, re-opened link).
        if (parsed.Value.UserId > 0 && parsed.Value.Purpose == EmailCodePurposes.VerifyEmail)
        {
            var existing = await _userManager.FindByIdAsync(parsed.Value.UserId.ToString());
            if (existing?.EmailConfirmed == true)
            {
                return await ConfirmedAsync(existing);
            }
        }

        ViewData["CodeMessage"] = TempData["CodeMessage"];
        ViewData["CodeSent"] = TempData["CodeSent"];
        return View(BuildCodeModel(parsed.Value, ticket!));
    }

    /// <summary>Checks the typed code and applies whatever it proves.</summary>
    [HttpPost]
    [AllowAnonymous]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> VerifyCode(VerifyCodeViewModel model)
    {
        var parsed = ReadCodeTicket(model.Ticket);
        if (parsed is null)
        {
            ViewData["CodeInvalid"] = true;
            return View(new VerifyCodeViewModel());
        }

        if (!ModelState.IsValid)
        {
            return View(model);
        }

        var (userId, purpose, _) = parsed.Value;

        // An address with no account never had a code issued, so nothing can ever match. Reported the
        // same way as a wrong code on purpose — this page must not confirm whether an account exists.
        if (userId <= 0)
        {
            ModelState.AddModelError(nameof(model.Code), "That code is not correct. Check the email and try again.");
            return View(model);
        }

        var result = await _codes.VerifyAsync(userId, purpose, model.Code);
        if (result.Check != EmailCodeCheck.Ok)
        {
            ModelState.AddModelError(nameof(model.Code), result.Check switch
            {
                EmailCodeCheck.Wrong => result.AttemptsLeft == 1
                    ? "That code is not correct. One attempt left, then send a new code."
                    : $"That code is not correct. {result.AttemptsLeft} attempts left.",
                EmailCodeCheck.Expired => "That code has expired. Send a new one and it will arrive in a minute.",
                EmailCodeCheck.TooManyAttempts => "That code has been guessed too many times. Send a new one.",
                _ => "That code is no longer valid. Send a new one and it will arrive in a minute."
            });
            return View(model);
        }

        var user = await _userManager.FindByIdAsync(userId.ToString());
        if (user is null)
        {
            ViewData["CodeInvalid"] = true;
            return View(new VerifyCodeViewModel());
        }

        if (purpose == EmailCodePurposes.VerifyEmail)
        {
            if (!user.EmailConfirmed)
            {
                user.EmailConfirmed = true;
                await _userManager.UpdateAsync(user);
            }

            return await ConfirmedAsync(user);
        }

        // The reset code was accepted: hand over a short-lived ticket that authorises the password change.
        return RedirectToAction(nameof(ResetPassword), new { ticket = PasswordTicket(user.Id) });
    }

    /// <summary>Sends a fresh code to the same address, subject to the resend cooldown.</summary>
    [HttpPost]
    [AllowAnonymous]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ResendCode(string? ticket)
    {
        var parsed = ReadCodeTicket(ticket);
        if (parsed is null)
        {
            ViewData["CodeInvalid"] = true;
            return View(new VerifyCodeViewModel());
        }

        var (userId, purpose, email) = parsed.Value;
        var user = userId > 0 ? await _userManager.FindByIdAsync(userId.ToString()) : null;

        if (user is null || !user.IsActive)
        {
            TempData["CodeSent"] = false;
            TempData["CodeMessage"] = $"If {email} has an account, a new code is on its way.";
            return RedirectToAction(nameof(VerifyCode), new { ticket });
        }

        if (!await _codes.CanResendAsync(user.Id, purpose))
        {
            TempData["CodeSent"] = false;
            TempData["CodeMessage"] =
                "A code was sent a moment ago. Give it a minute to arrive before asking for another.";
            return RedirectToAction(nameof(VerifyCode), new { ticket });
        }

        var code = await _codes.IssueAsync(user.Id, purpose);
        var sent = await _mailer.SendCodeAsync(user, code, purpose);

        TempData["CodeSent"] = sent;
        TempData["CodeMessage"] = sent
            ? $"A new code is on its way to {email}."
            : "We could not send the email — the mail provider refused it. Please ask the platform admin to check the mail settings.";
        return RedirectToAction(nameof(VerifyCode), new { ticket });
    }

    /// <summary>Where a confirmed address goes next: payment for an owner, the sign-in page for staff.</summary>
    private async Task<IActionResult> ConfirmedAsync(ApplicationUser user)
    {
        var pending = await PendingSetupAsync(user.Id);
        BindBillingStep(pending);

        ViewData["VerifyOk"] = true;
        ViewData["VerifyMessage"] = pending is not null
            ? "Your email address is confirmed. One step left — set up your subscription."
            : "Your email address is confirmed. You can sign in now.";
        return View("VerifyEmail");
    }

    private VerifyCodeViewModel BuildCodeModel((int UserId, string Purpose, string? Email) ticket, string raw) => new()
    {
        Ticket = raw,
        Purpose = ticket.Purpose,
        Email = ticket.Email,
        Digits = EmailCodes.Digits,
        ExpiryMinutes = (int)EmailCodes.Validity.TotalMinutes
    };

    /// <summary>
    /// A signed ticket naming the account and purpose a code page belongs to. It rides in the URL and
    /// a hidden field, so it must be tamper-proof — and it is only ever unprotect-ed, never trusted as
    /// typed input. The six digits are a separate secret and are checked against the database.
    /// </summary>
    private string CodeTicket(int userId, string purpose, string? email) =>
        _codeProtector.Protect($"code|{userId}|{purpose}|{DateTime.UtcNow.Ticks}|{email}");

    private (int UserId, string Purpose, string? Email)? ReadCodeTicket(string? ticket)
    {
        if (string.IsNullOrWhiteSpace(ticket))
        {
            return null;
        }

        string payload;
        try
        {
            payload = _codeProtector.Unprotect(ticket);
        }
        catch
        {
            return null; // forged, or the key ring was rotated since it was issued
        }

        var parts = payload.Split('|', 5);
        var purpose = parts.Length > 2 ? parts[2] : string.Empty;

        if (parts.Length < 4
            || parts[0] != "code"
            || !int.TryParse(parts[1], out var userId)
            || !long.TryParse(parts[3], out var issuedTicks)
            || (purpose != EmailCodePurposes.VerifyEmail && purpose != EmailCodePurposes.ResetPassword))
        {
            return null;
        }

        if (DateTime.UtcNow - new DateTime(issuedTicks, DateTimeKind.Utc) > TimeSpan.FromMinutes(CodeTicketMinutes))
        {
            return null;
        }

        var email = parts.Length == 5 && !string.IsNullOrWhiteSpace(parts[4]) ? parts[4] : null;
        return (userId, purpose, email);
    }

    /// <summary>Short-lived proof that a reset code was accepted, so only that person may set a password.</summary>
    private string PasswordTicket(int userId) =>
        _codeProtector.Protect($"pwd|{userId}|{DateTime.UtcNow.Ticks}");

    private int? ReadPasswordTicket(string? ticket)
    {
        if (string.IsNullOrWhiteSpace(ticket))
        {
            return null;
        }

        string payload;
        try
        {
            payload = _codeProtector.Unprotect(ticket);
        }
        catch
        {
            return null;
        }

        var parts = payload.Split('|');
        if (parts.Length != 3
            || parts[0] != "pwd"
            || !int.TryParse(parts[1], out var userId)
            || !long.TryParse(parts[2], out var issuedTicks))
        {
            return null;
        }

        return DateTime.UtcNow - new DateTime(issuedTicks, DateTimeKind.Utc) > TimeSpan.FromMinutes(PasswordTicketMinutes)
            ? null
            : userId;
    }

    /// <summary>
    /// Second half of signup: starts Stripe Checkout for the tenant of a just-confirmed owner. The
    /// signed ticket handed out by the confirmation page is the authorisation, so nobody has to sign
    /// in before paying; a missing/expired ticket falls back to signing in (the owner dashboard can
    /// resume checkout any time).
    /// </summary>
    [HttpPost]
    [AllowAnonymous]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ContinueBilling(string? ticket)
    {
        var org = await ResolveTicketAsync(ticket);
        if (org is null)
        {
            return SetupNeedsSignIn(
                "That payment link has expired. Please sign in to finish setting up your subscription.");
        }

        if (org.SubscriptionIsActive())
        {
            TempData["SuccessMessage"] = "Your subscription is already set up — sign in to get started.";
            return RedirectToAction("Login", "RestroSync");
        }

        var ownerEmail = await _db.OrganizationMembers
            .Where(m => m.OrgId == org.OrgId && m.Role == "Owner")
            .Join(_db.Users, m => m.UserId, u => u.Id, (m, u) => u.Email)
            .FirstOrDefaultAsync();
        if (string.IsNullOrWhiteSpace(ownerEmail))
        {
            return SetupNeedsSignIn(
                "We could not find the owner of that organisation. Please sign in to finish setting up your subscription.");
        }

        var plan = Plans.Find(org.Plan) ?? Plans.All.First(p => p.Key == "Growth");
        var cycle = string.Equals(org.BillingCycle, "Annual", StringComparison.OrdinalIgnoreCase)
            ? "Annual" : "Monthly";

        var url = await CheckoutUrlAsync(org, plan, cycle, ownerEmail!);
        if (url is null)
        {
            TempData["ErrorMessage"] =
                "We could not start payment right now. Please sign in and try again from your dashboard.";
            return RedirectToAction("Login", "RestroSync");
        }

        return Redirect(url);
    }

    private IActionResult SetupNeedsSignIn(string message)
    {
        TempData["ErrorMessage"] = message;
        return RedirectToAction("Login", "RestroSync");
    }

    /// <summary>
    /// The tenant of an owner who still owes money (organisation not active). Null for staff
    /// accounts and for tenants that are already up and running.
    /// </summary>
    private async Task<(Organization Org, PlanDefinition Plan, string Cycle)?> PendingSetupAsync(int userId)
    {
        var orgId = await _db.OrganizationMembers
            .Where(m => m.UserId == userId && m.Role == "Owner")
            .Select(m => (int?)m.OrgId)
            .FirstOrDefaultAsync();
        if (orgId is null)
        {
            return null;
        }

        var org = await _db.Organizations.FirstOrDefaultAsync(o => o.OrgId == orgId.Value);
        if (org is null || org.SubscriptionIsActive())
        {
            return null;
        }

        return (org, Plans.Find(org.Plan) ?? Plans.All.First(p => p.Key == "Growth"),
            string.Equals(org.BillingCycle, "Annual", StringComparison.OrdinalIgnoreCase) ? "Annual" : "Monthly");
    }

    /// <summary>
    /// Creates the hosted Checkout session for a tenant that is waiting to pay and returns the URL
    /// to send the buyer to, or null when checkout could not be started (the caller decides what to
    /// say). When Stripe is not configured the tenant is activated locally for testing instead.
    /// </summary>
    private async Task<string?> CheckoutUrlAsync(Organization org, PlanDefinition plan, string cycle, string email)
    {
        if (!_stripe.IsConfigured)
        {
            // Development convenience: without keys we still let the demo flow continue
            // by activating the tenant locally (the app tells the user how to add keys).
            _logger.LogWarning("Stripe keys are not configured — activating tenant {Org} locally for testing.", org.Slug);
            org.Status = "Active";
            org.SubscriptionStatus = "trialing";
            org.ActivatedAt = DateTime.UtcNow;
            await _db.SaveChangesAsync();
            TempData["SetupMessage"] = "Stripe billing is not configured yet, so this account was activated for testing.";
            return Url.Action(nameof(PaymentSuccess), new { demo = true });
        }

        try
        {
            // Overlay the DB catalogue price so the amount charged matches subscription_prices.
            var pricedPlan = await _tracker.ApplyDbPriceAsync(plan);
            var baseUrl = PublicUrl.BaseUrl(Request);
            var successUrl = $"{baseUrl}/Account/PaymentSuccess?session_id={{CHECKOUT_SESSION_ID}}";
            var cancelUrl = $"{baseUrl}/Account/PaymentCancelled?plan={plan.Key}&cycle={cycle}";

            var session = await _stripe.CreateSubscriptionCheckoutAsync(
                email, null, org.Slug, pricedPlan, cycle, successUrl, cancelUrl);

            return session.Url;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to start Stripe Checkout for new tenant {Slug}.", org.Slug);
            return null;
        }
    }

    /// <summary>
    /// Sends a fresh confirmation link, reached from the login page after an unconfirmed sign-in
    /// attempt. Answers the same way whether or not the address exists.
    /// </summary>
    [HttpPost]
    [AllowAnonymous]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ResendVerification(string? email)
    {
        email = InputSanitizer.SanitizeEmail(email ?? string.Empty);

        if (!_mailer.IsConfigured)
        {
            TempData["ErrorMessage"] =
                "Email is not set up on this server yet, so the confirmation link cannot be sent. Please ask the platform admin.";
            return RedirectToAction("Login", "RestroSync");
        }

        var user = await FindByEmailAsync(email);
        if (user is not null && !user.EmailConfirmed && user.IsActive)
        {
            var sent = await _mailer.SendVerificationAsync(user, PublicUrl.BaseUrl(Request));
            if (!sent)
            {
                _logger.LogWarning("Confirmation email for {Email} could not be sent.", email);
                TempData["ErrorMessage"] =
                    "We could not send the confirmation email — the mail provider refused it. "
                    + "Please ask the platform admin to check the email settings, then try again.";
                return RedirectToAction("Login", "RestroSync");
            }
        }

        TempData["SuccessMessage"] =
            $"If {email} belongs to an unconfirmed account, a new confirmation link is on its way.";
        return RedirectToAction("Login", "RestroSync");
    }

    private async Task ActivateOrgAsync(string slug, string? customerId, string? subscriptionId, DateTime? periodEnd = null)
    {
        var org = await _db.Organizations.FirstOrDefaultAsync(o => o.Slug == slug);
        if (org is null)
        {
            return;
        }

        // Keep the renewal date fresh even when the org is already active (e.g. the success
        // page re-runs), so the owner dashboard shows the real period end.
        if (periodEnd.HasValue)
        {
            org.CurrentPeriodEnd = periodEnd;
        }

        if (org.Status != "Active")
        {
            org.Status = "Active";
            org.SubscriptionStatus = "active";
            org.ActivatedAt = DateTime.UtcNow;
            org.StripeCustomerId = customerId;
            org.StripeSubscriptionId = subscriptionId;
        }

        await _db.SaveChangesAsync();
    }

    private async Task<string> MakeUniqueSlugAsync(string name)
    {
        var baseSlug = Slugify(name);
        if (string.IsNullOrWhiteSpace(baseSlug))
        {
            baseSlug = "organization";
        }

        var slug = baseSlug;
        var i = 2;
        while (await _db.Organizations.AnyAsync(o => o.Slug == slug))
        {
            slug = $"{baseSlug}-{i++}";
        }
        return slug;
    }

    private static string Slugify(string value)
    {
        var sb = new System.Text.StringBuilder();
        foreach (var ch in value.ToLowerInvariant().Trim())
        {
            if (char.IsLetterOrDigit(ch))
            {
                sb.Append(ch);
            }
            else if (sb.Length > 0 && sb[^1] != '-')
            {
                sb.Append('-');
            }
        }
        return sb.ToString().Trim('-');
    }

    private Task<ApplicationUser?> FindByEmailAsync(string email) =>
        _userManager.Users.FirstOrDefaultAsync(u => u.Email != null && u.Email.ToLower() == email.ToLower());
}
