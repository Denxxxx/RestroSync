namespace RestroSync.Services;

/// <summary>
/// One outbound mail transport. Two implementations exist — <see cref="SmtpEmailService"/> (any
/// mailbox you already own, no domain required) and <see cref="MailgunEmailService"/> (HTTP API,
/// needs a DNS-verified sending domain) — and Program.cs hands out whichever one is configured, so
/// callers (<see cref="AccountMailer"/>, <see cref="BillingMailer"/>) never know the difference.
///
/// Both implementations must stay honest: never throw into a request, and report whether the
/// message actually left so the UI can say so instead of claiming a link was sent.
/// </summary>
public interface IEmailService
{
    /// <summary>
    /// False when the transport has no credentials. Sending is then skipped and logged, which is
    /// what keeps every feature usable on a machine where email has not been set up yet.
    /// </summary>
    bool IsConfigured { get; }

    /// <summary>Sends one message. Returns false (and logs the reason) instead of throwing.</summary>
    Task<bool> SendAsync(EmailMessage message, CancellationToken ct = default);
}
