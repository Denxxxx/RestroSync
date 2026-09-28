using System.Net.Http.Headers;
using System.Text;
using Microsoft.Extensions.Options;

namespace RestroSync.Services;

/// <summary>
/// Mailgun transactional email settings, bound from the "Mailgun" section of appsettings.json.
///
/// Mailgun sends from a DOMAIN you have verified with DNS records (Mailgun → Send → Domains).
/// Unlike some providers there is no "verify a single sender address" option, so
/// <see cref="SenderEmail"/> MUST be an address on <see cref="Domain"/> — anything else is refused
/// by the API, which is why <see cref="MailgunEmailService"/> checks it before sending. Mailgun's
/// free sandbox domain works too, but it only delivers to the addresses you authorise on the
/// account, so it is useful for testing and not for real invites.
///
/// While the key or the domain is missing the app simply does not send (and logs why), so every
/// feature keeps working on a machine where email has not been set up yet — the same fail-open
/// arrangement as reCAPTCHA and Cloudinary.
/// </summary>
public class MailgunOptions
{
    /// <summary>
    /// Private API key (Mailgun → Send → API keys, or the account's API security page). Server only.
    /// </summary>
    public string ApiKey { get; set; } = string.Empty;

    /// <summary>The verified sending domain, e.g. <c>mg.restrosync.com</c> or a sandbox domain.</summary>
    public string Domain { get; set; } = string.Empty;

    /// <summary>Where the mail comes from — MUST be an address on <see cref="Domain"/>.</summary>
    public string SenderEmail { get; set; } = string.Empty;

    /// <summary>Friendly sender name shown in the recipient's inbox.</summary>
    public string SenderName { get; set; } = "RestroSync";

    /// <summary>Optional Reply-To address (falls back to the sender). Any mailbox is allowed here.</summary>
    public string? ReplyToEmail { get; set; }

    /// <summary>
    /// Mailgun's API base for the account's region: <c>https://api.mailgun.net/v3</c> (US) or
    /// <c>https://api.eu.mailgun.net/v3</c> (EU). Only point it elsewhere to run against a local
    /// stub while testing — production always uses a Mailgun host.
    /// </summary>
    public string ApiBaseUrl { get; set; } = "https://api.mailgun.net/v3";

    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(ApiKey)
        && !string.IsNullOrWhiteSpace(Domain)
        && !string.IsNullOrWhiteSpace(SenderEmail);
}

/// <summary>
/// The ONLY place in the app that talks to an email provider, so verification links, password
/// resets and payment receipts all share one code path — and one place to look when a message
/// did not arrive.
///
/// Sending never throws into a request: a mail outage must not lose an account, a password reset
/// or a recorded payment. A failure is logged and reported as <c>false</c> so the caller can say
/// so honestly instead of claiming the mail was sent.
/// </summary>
public class MailgunEmailService : IEmailService
{
    private readonly HttpClient _http;
    private readonly ILogger<MailgunEmailService> _logger;

    public MailgunEmailService(
        HttpClient http,
        IOptions<MailgunOptions> options,
        ILogger<MailgunEmailService> logger)
    {
        _http = http;
        Config = options.Value;
        _logger = logger;
    }

    public MailgunOptions Config { get; }

    public bool IsConfigured => Config.IsConfigured;

    public async Task<bool> SendAsync(EmailMessage message, CancellationToken ct = default)
    {
        if (!IsConfigured)
        {
            _logger.LogWarning(
                "Mailgun is not configured (Mailgun:ApiKey / Mailgun:Domain / Mailgun:SenderEmail), so the email \"{Subject}\" to {To} was not sent.",
                message.Subject, message.ToEmail);
            return false;
        }

        // Mailgun signs the message with the SENDING DOMAIN, so a sender on any other domain is
        // refused. Catching it here gives a far clearer reason than the API's 400.
        var senderDomain = DomainOf(Config.SenderEmail);
        if (!string.Equals(senderDomain, Config.Domain.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            _logger.LogError(
                "Mailgun was not called: SenderEmail \"{Sender}\" is not on the verified sending domain \"{Domain}\". "
                + "Use an address on that domain (Mailgun has no 'verified sender address' option).",
                Config.SenderEmail, Config.Domain);
            return false;
        }

        var replyTo = string.IsNullOrWhiteSpace(Config.ReplyToEmail) ? Config.SenderEmail : Config.ReplyToEmail;

        var form = new Dictionary<string, string>
        {
            ["from"] = FormatAddress(Config.SenderName, Config.SenderEmail),
            ["to"] = FormatAddress(message.ToName, message.ToEmail),
            ["subject"] = message.Subject,
            ["html"] = message.Html,
            ["h:Reply-To"] = replyTo
        };

        var url = $"{Config.ApiBaseUrl.TrimEnd('/')}/{Config.Domain.Trim()}/messages";

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, url)
            {
                Content = new FormUrlEncodedContent(form)
            };
            // Mailgun authenticates with HTTP Basic, where the username is literally "api".
            request.Headers.Authorization = new AuthenticationHeaderValue(
                "Basic",
                Convert.ToBase64String(Encoding.UTF8.GetBytes($"api:{Config.ApiKey}")));

            using var response = await _http.SendAsync(request, ct);

            if (response.IsSuccessStatusCode)
            {
                _logger.LogInformation("Sent \"{Subject}\" to {To} through Mailgun.", message.Subject, message.ToEmail);
                return true;
            }

            var body = await response.Content.ReadAsStringAsync(ct);
            _logger.LogError(
                "Mailgun refused the email \"{Subject}\" to {To} ({Status}): {Body}",
                message.Subject, message.ToEmail, (int)response.StatusCode, body);
            return false;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Could not reach Mailgun to send \"{Subject}\" to {To}.", message.Subject, message.ToEmail);
            return false;
        }
    }

    /// <summary>The part after the @ — used to check the sender really is on the sending domain.</summary>
    private static string DomainOf(string email)
    {
        var at = email.LastIndexOf('@');
        return at < 0 ? string.Empty : email[(at + 1)..].Trim();
    }

    /// <summary>Mailgun wants "Display Name &lt;address@domain&gt;" (the name is optional).</summary>
    private static string FormatAddress(string? name, string email) =>
        string.IsNullOrWhiteSpace(name) ? email : $"{name.Trim()} <{email}>";
}
