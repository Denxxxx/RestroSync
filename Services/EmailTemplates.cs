namespace RestroSync.Services;

/// <summary>One outbound email — the contract between the templates and whichever provider sends it.</summary>
public record EmailMessage(string ToEmail, string? ToName, string Subject, string Html);

/// <summary>
/// What a payment receipt email needs to print. Filled by <see cref="BillingMailer"/> from the
/// invoice/subscription rows, so the template itself knows nothing about the database.
/// </summary>
public record ReceiptEmail(
    string OrgName,
    string PlanName,
    string BillingPeriod,
    string InvoiceNumber,
    decimal Amount,
    DateTime PaidAt,
    string? ReceiptUrl,
    DateTime? NextRenewal);

/// <summary>
/// The HTML for every message RestroSync sends.
///
/// Inline styles and a table-based layout on purpose: email clients strip &lt;style&gt; blocks and
/// ignore most modern CSS, so each message has to carry its own styling. The palette is the app's
/// own (emerald accent, slate text) so the mail looks like the product.
/// </summary>
public static class EmailTemplates
{
    private const string Accent = "#059669";
    private const string Ink = "#0f172a";
    private const string Muted = "#64748b";
    private const string Hairline = "#e2e8f0";

    /// <summary>Shared chrome: card, heading, body, footer. Every message is wrapped in this.</summary>
    private static string Shell(string heading, string intro, string body)
    {
        return $@"<!DOCTYPE html>
<html lang=""en"">
<head><meta charset=""utf-8"" /><meta name=""viewport"" content=""width=device-width,initial-scale=1"" /></head>
<body style=""margin:0;padding:24px;background:#f1f5f9;font-family:-apple-system,BlinkMacSystemFont,'Segoe UI',Roboto,Helvetica,Arial,sans-serif;color:{Ink};"">
  <table role=""presentation"" width=""100%"" cellpadding=""0"" cellspacing=""0"" style=""border-collapse:collapse;"">
    <tr><td align=""center"">
      <table role=""presentation"" width=""100%"" cellpadding=""0"" cellspacing=""0"" style=""max-width:560px;border-collapse:collapse;background:#ffffff;border:1px solid {Hairline};border-radius:12px;"">
        <tr><td style=""padding:28px 32px 8px 32px;"">
          <p style=""margin:0;font-size:13px;font-weight:700;letter-spacing:.08em;text-transform:uppercase;color:{Accent};"">RestroSync</p>
          <h1 style=""margin:12px 0 0 0;font-size:22px;line-height:1.3;font-weight:700;color:{Ink};"">{heading}</h1>
        </td></tr>
        <tr><td style=""padding:8px 32px 0 32px;font-size:15px;line-height:1.6;color:{Ink};"">{intro}</td></tr>
        <tr><td style=""padding:8px 32px 28px 32px;font-size:15px;line-height:1.6;color:{Ink};"">{body}</td></tr>
        <tr><td style=""padding:16px 32px 24px 32px;border-top:1px solid {Hairline};font-size:12px;line-height:1.6;color:{Muted};"">
          This is a system message from RestroSync. If you were not expecting it you can ignore it safely.
        </td></tr>
      </table>
    </td></tr>
  </table>
</body>
</html>";
    }

    /// <summary>A call-to-action button plus the raw link, for clients that refuse to follow it.</summary>
    private static string Button(string url, string label)
    {
        return $@"<table role=""presentation"" cellpadding=""0"" cellspacing=""0"" style=""margin:8px 0 16px 0;border-collapse:collapse;"">
            <tr><td style=""border-radius:10px;background:{Accent};"">
              <a href=""{url}"" style=""display:inline-block;padding:12px 22px;font-size:15px;font-weight:600;color:#ffffff;text-decoration:none;border-radius:10px;"">{label}</a>
            </td></tr>
          </table>
          <p style=""margin:0;font-size:12px;line-height:1.6;color:{Muted};"">Button not working? Copy this link into your browser:<br />
          <span style=""word-break:break-all;color:{Ink};"">{url}</span></p>";
    }

    private static string Row(string label, string value)
    {
        return $@"<tr>
              <td style=""padding:8px 0;font-size:14px;color:{Muted};"">{label}</td>
              <td style=""padding:8px 0;font-size:14px;font-weight:600;text-align:right;color:{Ink};"">{value}</td>
            </tr>";
    }

    private static string Esc(string? value) =>
        System.Net.WebUtility.HtmlEncode(value ?? string.Empty);

    private static string Greeting(string? name) =>
        string.IsNullOrWhiteSpace(name) ? "Hi," : $"Hi {Esc(name.Trim())},";

    /// <summary>
    /// The six-digit code: sign-up confirmation or password reset. The code is the whole point of the
    /// message, so it is printed large and on its own line (and repeated in the subject, because that
    /// is what phone notifications show).
    /// </summary>
    public static EmailMessage SecurityCode(string toEmail, string? name, string code, string purpose)
    {
        var resetting = purpose == EmailCodePurposes.ResetPassword;

        var intro = resetting
            ? "Someone asked to reset the password for your RestroSync account. Enter this code to choose a new one."
            : "Enter this code to confirm your email address and continue setting up your RestroSync account.";

        var body = $@"<p style=""margin:0 0 16px 0;"">Type it on the page that is already open — you do not need to write it down.</p>
          <p style=""margin:0;padding:18px 0;text-align:center;border:1px solid {Hairline};border-radius:12px;background:#f8fafc;font-family:Consolas,Menlo,monospace;font-size:34px;font-weight:700;letter-spacing:.28em;color:{Ink};"">{Esc(code)}</p>
          <p style=""margin:16px 0 0 0;font-size:13px;color:{Muted};"">The code expires in 15 minutes and can only be used once. If you did not ask for it, you can ignore this message.</p>";

        var subject = resetting
            ? $"{code} is your RestroSync password reset code"
            : $"{code} is your RestroSync confirmation code";

        return new EmailMessage(toEmail, name, subject,
            Shell(resetting ? "Reset your password" : "Confirm your email address",
                  Greeting(name) + " " + intro, body));
    }

    /// <summary>Sent when an owner or manager creates a staff account (the account stays unusable until clicked).</summary>
    public static EmailMessage VerifyEmail(string toEmail, string? name, string link)
    {
        var body = $@"<p style=""margin:0 0 12px 0;"">Confirm this address to finish setting up your RestroSync account. "
                 + @"Until then your account cannot sign in.</p>"
                 + Button(link, "Confirm my email address")
                 + $@"<p style=""margin:12px 0 0 0;font-size:13px;color:{Muted};"">For your security this link expires in 1 day. "
                 + @"Your sign-in email and temporary password stay the same.</p>";

        return new EmailMessage(toEmail, name, "Confirm your RestroSync email address",
            Shell("Confirm your email address", Greeting(name), body));
    }

    /// <summary>Sent by the "Forgot password?" form. Deliberately says nothing about whether the address exists.</summary>
    public static EmailMessage ResetPassword(string toEmail, string? name, string link)
    {
        var body = $@"<p style=""margin:0 0 12px 0;"">Someone asked to reset the password for your RestroSync account. "
                 + @"Choose a new one with the button below.</p>"
                 + Button(link, "Choose a new password")
                 + $@"<p style=""margin:12px 0 0 0;font-size:13px;color:{Muted};"">This link expires in 1 day and can only be used once. "
                 + @"If it was not you, no action is needed — your current password keeps working.</p>";

        return new EmailMessage(toEmail, name, "Reset your RestroSync password",
            Shell("Reset your password", Greeting(name), body));
    }

    /// <summary>Sent to the organisation owner once a subscription payment is recorded.</summary>
    public static EmailMessage PaymentReceipt(string toEmail, string? name, ReceiptEmail receipt)
    {
        var cycle = receipt.BillingPeriod.Contains("year", StringComparison.OrdinalIgnoreCase)
            ? "Annual"
            : "Monthly";

        var rows = Row("Invoice", Esc(receipt.InvoiceNumber))
                 + Row("Plan", $"{Esc(receipt.PlanName)} ({cycle})")
                 + Row("Billing period", Esc(receipt.BillingPeriod))
                 + Row("Paid on", receipt.PaidAt.ToLocalTime().ToString("MMM d, yyyy h:mm tt"));

        if (receipt.NextRenewal is DateTime renewal)
        {
            rows += Row("Renews on", renewal.ToLocalTime().ToString("MMM d, yyyy"));
        }

        var body = $@"<p style=""margin:0 0 16px 0;"">Thank you — we received your payment for <strong>{Esc(receipt.OrgName)}</strong>. "
                 + @"Your subscription is active.</p>"
                 + $@"<table role=""presentation"" width=""100%"" cellpadding=""0"" cellspacing=""0"" style=""border-collapse:collapse;border-top:1px solid {Hairline};border-bottom:1px solid {Hairline};"">{rows}
              <tr>
                <td style=""padding:8px 0;font-size:15px;font-weight:700;color:{Ink};border-top:1px solid {Hairline};"">Amount paid</td>
                <td style=""padding:8px 0;font-size:15px;font-weight:700;text-align:right;color:{Accent};border-top:1px solid {Hairline};"">₱{receipt.Amount:N2}</td>
              </tr>
            </table>";

        if (!string.IsNullOrWhiteSpace(receipt.ReceiptUrl))
        {
            body += Button(receipt.ReceiptUrl!, "View the receipt");
        }

        return new EmailMessage(toEmail, name, $"Receipt {receipt.InvoiceNumber} — RestroSync {receipt.PlanName}",
            Shell("Payment received", Greeting(name), body));
    }
}
