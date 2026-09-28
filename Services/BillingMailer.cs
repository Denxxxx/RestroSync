using Microsoft.EntityFrameworkCore;
using RestroSync.Data;

namespace RestroSync.Services;

/// <summary>
/// Emails the organisation owner a receipt once a subscription payment has been recorded.
///
/// A payment can be recorded from TWO places (the Checkout success page and the Stripe webhook),
/// so the invoice row itself carries the "already sent" marker
/// (<see cref="Models.Invoice.ReceiptEmailedAt"/>): whichever caller gets there first sends, the
/// other skips. The marker is only written when the provider accepted the message, so a mail failure is
/// retried by the next caller instead of being swallowed as "sent".
/// </summary>
public class BillingMailer
{
    private readonly AppDbContext _db;
    private readonly IEmailService _email;
    private readonly ILogger<BillingMailer> _logger;

    public BillingMailer(AppDbContext db, IEmailService email, ILogger<BillingMailer> logger)
    {
        _db = db;
        _email = email;
        _logger = logger;
    }

    /// <summary>Sends the receipt for one invoice if it is paid and has not been emailed yet.</summary>
    public async Task<bool> SendReceiptIfNeededAsync(int invoiceId, string baseUrl)
    {
        var invoice = await _db.Invoices
            .Include(i => i.Subscription).ThenInclude(s => s.Price).ThenInclude(p => p.Plan)
            .Include(i => i.Subscription).ThenInclude(s => s.Organization)
            .FirstOrDefaultAsync(i => i.InvoiceId == invoiceId);

        if (invoice is null)
        {
            return false;
        }

        if (invoice.ReceiptEmailedAt is not null)
        {
            return false;
        }

        if (invoice.Status != "Paid" || invoice.Total <= 0)
        {
            return false;
        }

        var org = invoice.Subscription.Organization;

        // The bill is the OWNER's news: they are the one who pays for the subscription.
        var owner = await _db.OrganizationMembers.AsNoTracking()
            .Where(m => m.OrgId == org.OrgId && m.Role == "Owner")
            .Select(m => new { m.User.Email, m.User.FirstName })
            .FirstOrDefaultAsync();

        if (owner is null || string.IsNullOrWhiteSpace(owner.Email))
        {
            _logger.LogWarning(
                "Invoice {InvoiceNumber} is paid but {Org} has no owner address to send the receipt to.",
                invoice.InvoiceNumber, org.OrgName);
            return false;
        }

        var receipt = new ReceiptEmail(
            OrgName: org.OrgName,
            PlanName: invoice.Subscription.Price.Plan.PlanName,
            BillingPeriod: invoice.BillingPeriod ?? invoice.Subscription.Price.BillingInterval,
            InvoiceNumber: invoice.InvoiceNumber,
            Amount: invoice.Total,
            PaidAt: invoice.PaidAt ?? DateTime.UtcNow,
            ReceiptUrl: invoice.ReceiptUrl,
            NextRenewal: invoice.Subscription.CurrentPeriodEnd);

        var sent = await _email.SendAsync(
            EmailTemplates.PaymentReceipt(owner.Email!, owner.FirstName, receipt));

        if (!sent)
        {
            // Leave the marker unset so a later attempt can try again.
            return false;
        }

        invoice.ReceiptEmailedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync();
        return true;
    }
}
