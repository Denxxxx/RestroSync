using Microsoft.EntityFrameworkCore;
using RestroSync.Data;
using RestroSync.Models;

namespace RestroSync.Services;

/// <summary>
/// The ONE writer of the loyalty ledger, registered scoped in Program.cs — the same arrangement as
/// CustomerDirectory for customers and InventoryStockService for stock, so points can never be moved
/// from two places with different rules.
///
/// Nothing is cached: a balance is SUM(Points) for that customer. The ledger is only written when money
/// actually changes hands, and the unique (OrderId, EntryType) index makes a settled bill safe to retry.
/// </summary>
public sealed class LoyaltyService
{
    private readonly AppDbContext _db;

    public LoyaltyService(AppDbContext db)
    {
        _db = db;
    }

    /// <summary>The guest's current balance — spends reduce it, so it can be read as "points left".</summary>
    public async Task<int> BalanceAsync(int customerId) =>
        await _db.LoyaltyEntries
            .Where(e => e.CustomerId == customerId)
            .SumAsync(e => (int?)e.Points) ?? 0;

    /// <summary>
    /// Why this redemption may NOT be put on this bill, or null when it is fine. Read-only: nothing is
    /// spent here — the till only records the reservation on the order.
    /// </summary>
    public async Task<string?> RedemptionProblemAsync(Order order, int points)
    {
        if (order.CustomerId is not int customerId)
        {
            return "This bill has no customer on it — put the guest's phone number on the order first, "
                 + "then their points can be used.";
        }

        if (points < 0)
        {
            return "Points cannot be negative.";
        }

        // Zero is the "remove the redemption" case — always allowed, nothing to validate.
        if (points == 0)
        {
            return null;
        }

        if (points < LoyaltyPolicy.MinRedeemPoints)
        {
            return $"Redeem at least {LoyaltyPolicy.MinRedeemPoints} point.";
        }

        var customer = await _db.Customers.AsNoTracking()
            .FirstOrDefaultAsync(c => c.CustomerId == customerId);

        if (customer is null)
        {
            return "That customer is no longer in the customer book.";
        }

        if (!string.Equals(customer.Status, "Active", StringComparison.OrdinalIgnoreCase))
        {
            return $"{customer.FullName} is blocked in the customer book — lift the block before using their points.";
        }

        var balance = await BalanceAsync(customerId);
        if (balance < points)
        {
            return $"{customer.FullName} has {balance} point(s), so {points} cannot be redeemed.";
        }

        var value = LoyaltyPolicy.PesoFor(points);
        if (value > order.Subtotal)
        {
            return $"Those {points} point(s) are worth ₱{value:N2}, which is more than this bill's "
                 + $"₱{order.Subtotal:N2} subtotal — redeem fewer points.";
        }

        return null;
    }

    /// <summary>
    /// The ledger entries a settled bill produces: what it EARNED (on the net spend) and what it SPENT.
    /// Returned rather than saved, so the till writes them in the SAME SaveChanges as the payment — and
    /// so they can be validated before any stock is consumed.
    ///
    /// A problem is returned instead of entries when the guest's balance no longer covers the
    /// redemption (another bill may have spent them while this one was open).
    /// </summary>
    public async Task<PreparedSettlement> PrepareSettlementAsync(Order order)
    {
        var entries = new List<LoyaltyEntry>();

        if (order.CustomerId is not int customerId)
        {
            return new PreparedSettlement(entries, null);
        }

        var customer = await _db.Customers.AsNoTracking()
            .FirstOrDefaultAsync(c => c.CustomerId == customerId);

        if (customer is null)
        {
            return new PreparedSettlement(entries, null);
        }

        // Re-reading the ledger is what makes this safe: a balance shown when the bill was built may
        // have been spent by another bill since.
        var alreadySettled = await _db.LoyaltyEntries
            .AnyAsync(e => e.OrderId == order.OrderId && e.EntryType == "EARN");

        if (alreadySettled)
        {
            return new PreparedSettlement(entries, null);
        }

        if (order.PointsRedeemed > 0)
        {
            var balance = await BalanceAsync(customerId);
            if (balance < order.PointsRedeemed)
            {
                return new PreparedSettlement(entries,
                    $"{customer.FullName} now has only {balance} point(s), but {order.PointsRedeemed} were "
                    + $"put against {order.OrderNumber}. Remove the redemption, then take the payment again.");
            }

            entries.Add(new LoyaltyEntry
            {
                OrgId = customer.OrgId,
                CustomerId = customerId,
                RestaurantId = order.RestaurantId,
                OrderId = order.OrderId,
                EntryType = "REDEEM",
                Points = -order.PointsRedeemed,
                PesoValue = Math.Round(order.Discount, 2),
                Reason = order.OrderNumber,
                CreatedAt = DateTime.UtcNow
            });
        }

        // Points are earned on what the guest actually spent: subtotal − discount, tax excluded.
        // Spending points does not earn them back, so redeeming reduces this same earn.
        var netSpend = Math.Max(0m, Math.Round(order.Subtotal - order.Discount, 2));
        var earned = LoyaltyPolicy.PointsFor(netSpend);

        if (earned > 0)
        {
            entries.Add(new LoyaltyEntry
            {
                OrgId = customer.OrgId,
                CustomerId = customerId,
                RestaurantId = order.RestaurantId,
                OrderId = order.OrderId,
                EntryType = "EARN",
                Points = earned,
                NetSpend = netSpend,
                Reason = order.OrderNumber,
                CreatedAt = DateTime.UtcNow
            });
        }

        return new PreparedSettlement(entries, null);
    }

    /// <summary>
    /// A manager's goodwill or correction. Signed: positive adds, negative takes away — and an
    /// adjustment can never push the balance below zero, so the ledger stays believable.
    /// Returns null on success, else the message to show.
    /// </summary>
    public async Task<string?> AdjustAsync(int orgId, int customerId, int points, string? reason)
    {
        var customer = await _db.Customers
            .FirstOrDefaultAsync(c => c.CustomerId == customerId && c.OrgId == orgId);

        if (customer is null)
        {
            return "That customer was not found in your organisation.";
        }

        if (points == 0)
        {
            return "Enter how many points to add (or a negative number to take them away).";
        }

        var balance = await BalanceAsync(customerId);
        if (balance + points < 0)
        {
            return $"{customer.FullName} has only {balance} point(s) — that adjustment would leave a "
                 + "negative balance.";
        }

        _db.LoyaltyEntries.Add(new LoyaltyEntry
        {
            OrgId = orgId,
            CustomerId = customerId,
            EntryType = "ADJUST",
            Points = points,
            Reason = string.IsNullOrWhiteSpace(reason)
                ? "Manual adjustment"
                : InputSanitizer.SanitizeText(reason, 200),
            CreatedAt = DateTime.UtcNow
        });

        customer.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync();

        return null;
    }

    /// <summary>What a bill produced for the ledger, or why it must not be settled yet.</summary>
    public readonly record struct PreparedSettlement(List<LoyaltyEntry> Entries, string? Problem);
}
