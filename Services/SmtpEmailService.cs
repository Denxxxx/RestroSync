using System.Net;
using System.Net.Mail;
using System.Text;
using Microsoft.Extensions.Options;

namespace RestroSync.Services;

/// <summary>
/// SMTP settings, bound from the "Smtp" section of appsettings.json.
///
/// This is the transport for the (very common) case where the app has no sending domain of its own.
/// A Gmail account with an APP PASSWORD works and can send to anyone:
///   Host smtp.gmail.com, Port 587, EnableSsl true,
///   UserName = the full Gmail address,
///   Password = the 16-character app password
///              (Google Account → Security → 2-Step Verification → App passwords).
/// A normal Gmail password is rejected by Google — an app password is required, and turning on
/// 2-Step Verification is a prerequisite for creating one.
///
/// The same settings work for any provider's SMTP relay (Brevo's smtp-relay.brevo.com:587, a
/// cPanel mailbox on your own host, Mailtrap for testing, …) — only Host/Port/credentials change.
/// While Host, UserName, Password or SenderEmail is missing nothing is sent, and Program.cs falls
/// back to Mailgun.
/// </summary>
public class SmtpOptions
{
    /// <summary>SMTP server, e.g. <c>smtp.gmail.com</c>.</summary>
    public string Host { get; set; } = string.Empty;

    /// <summary>Submission port: 587 (STARTTLS) for almost every provider, 465 (implicit TLS) or 25.</summary>
    public int Port { get; set; } = 587;

    /// <summary>The mailbox that signs in — for Gmail this is the full address.</summary>
    public string UserName { get; set; } = string.Empty;

    /// <summary>App password / SMTP key. Server only, never sent to a browser.</summary>
    public string Password { get; set; } = string.Empty;

    /// <summary>From address. With Gmail this is normally the same address as <see cref="UserName"/>.</summary>
    public string SenderEmail { get; set; } = string.Empty;

    /// <summary>Friendly sender name shown in the recipient's inbox.</summary>
    public string SenderName { get; set; } = "RestroSync";

    /// <summary>Optional Reply-To (falls back to the sender). Any mailbox is allowed here.</summary>
    public string? ReplyToEmail { get; set; }

    /// <summary>
    /// True upgrades the connection with STARTTLS — leave it on for 587. Turn it off ONLY to talk to
    /// a local test server, which has no certificate.
    /// </summary>
    public bool EnableSsl { get; set; } = true;

    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(Host)
        && Port > 0
        && !string.IsNullOrWhiteSpace(UserName)
        && !string.IsNullOrWhiteSpace(Password)
        && !string.IsNullOrWhiteSpace(SenderEmail);
}

/// <summary>
/// Sends mail through an SMTP mailbox. Same contract as the Mailgun transport: it never throws into
/// the request, logs the provider's own error, and returns false so the caller can tell the user the
/// truth. The short timeout keeps a dead mail server from hanging a sign-up or a password reset.
/// </summary>
public class SmtpEmailService : IEmailService
{
    private const int TimeoutMs = 20_000;

    private readonly SmtpOptions _config;
    private readonly ILogger<SmtpEmailService> _logger;

    public SmtpEmailService(IOptions<SmtpOptions> options, ILogger<SmtpEmailService> logger)
    {
        _config = options.Value;
        _logger = logger;
    }

    public bool IsConfigured => _config.IsConfigured;

    public async Task<bool> SendAsync(EmailMessage message, CancellationToken ct = default)
    {
        if (!IsConfigured)
        {
            _logger.LogWarning(
                "SMTP is not configured — '{Subject}' to {To} was not sent.", message.Subject, message.ToEmail);
            return false;
        }

        try
        {
            using var client = new SmtpClient(_config.Host, _config.Port)
            {
                EnableSsl = _config.EnableSsl,
                Credentials = new NetworkCredential(_config.UserName, _config.Password),
                DeliveryMethod = SmtpDeliveryMethod.Network,
                Timeout = TimeoutMs
            };

            using var mail = new MailMessage
            {
                From = new MailAddress(_config.SenderEmail, _config.SenderName),
                Subject = message.Subject,
                Body = message.Html,
                IsBodyHtml = true,
                BodyEncoding = Encoding.UTF8,
                SubjectEncoding = Encoding.UTF8
            };
            mail.To.Add(new MailAddress(message.ToEmail, message.ToName ?? string.Empty));
            mail.ReplyToList.Add(new MailAddress(
                string.IsNullOrWhiteSpace(_config.ReplyToEmail) ? _config.SenderEmail : _config.ReplyToEmail!));

            await client.SendMailAsync(mail, ct);

            _logger.LogInformation(
                "Sent '{Subject}' to {To} through SMTP {Host}.", message.Subject, message.ToEmail, _config.Host);
            return true;
        }
        catch (Exception ex)
        {
            // A mail failure must never lose an account, a password reset or a recorded payment.
            _logger.LogError(ex,
                "SMTP could not send '{Subject}' to {To} via {Host}:{Port}.",
                message.Subject, message.ToEmail, _config.Host, _config.Port);
            return false;
        }
    }
}
