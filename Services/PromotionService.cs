using Microsoft.EntityFrameworkCore;
using RestroSync.Data;
using RestroSync.Models;

namespace RestroSync.Services;

/// <summary>
/// Decides which of a branch's promotions a bill can actually avail, and what each one is worth.
///
/// A promotion is "running" when it is Active AND today falls inside its optional schedule. It then
/// takes a percentage or a fixed amount off either the whole bill or just one targeted menu item,
/// and only once the bill reaches its minimum order amount. Nothing here writes to the database — the
/// discount is applied to the order by the till (see <c>OrdersController.ApplyPromotion</c>).
/// </summary>
public static class PromotionService
{
    /// <summary>Promotions currently on offer for a branch (Active + inside their schedule).</summary>
    public static async Task<List<Promotion>> RunningAsync(AppDbContext db, int restaurantId, DateTime utcNow)
    {
        var today = utcNow.Date;

        return await db.Promotions.AsNoTracking()
            .Where(p => p.RestaurantId == restaurantId
                        && p.Status == "Active"
                        && (p.StartDate == null || p.StartDate <= today)
                        && (p.EndDate == null || p.EndDate >= today))
            .OrderBy(p => p.PromotionName)
            .ToListAsync();
    }

    /// <summary>
    /// What a promotion takes off a bill, given the bill's lines. Returns 0 when it does not apply at
    /// all (bill under the minimum order, or the targeted item is not on the bill).
    /// A discount can never exceed what it is applied to, so a bill can never go negative.
    /// </summary>
    public static decimal AmountFor(Promotion promotion, IReadOnlyList<(int MenuItemId, decimal Subtotal)> lines)
    {
        if (lines.Count == 0)
        {
            return 0m;
        }

        var subtotal = Math.Round(lines.Sum(l => l.Subtotal), 2);

        // The offer only runs once the bill is big enough.
        if (promotion.MinOrderAmount > 0 && subtotal < promotion.MinOrderAmount)
        {
            return 0m;
        }

        // A targeted promotion only bites on its own item's lines; otherwise it covers the whole bill.
        var discounted = promotion.MenuItemId is int menuItemId
            ? Math.Round(lines.Where(l => l.MenuItemId == menuItemId).Sum(l => l.Subtotal), 2)
            : subtotal;

        if (discounted <= 0)
        {
            return 0m;
        }

        var amount = promotion.DiscountType == "Fixed"
            ? promotion.DiscountValue
            : discounted * promotion.DiscountValue / 100m;

        // Cap at what the promotion applies to, and at the bill itself.
        return Math.Clamp(Math.Round(amount, 2), 0m, Math.Min(discounted, subtotal));
    }

    /// <summary>Why a promotion cannot be used on a bill — for the message shown to the cashier.</summary>
    public static string ExplainWhy(Promotion promotion, decimal subtotal)
    {
        if (promotion.MinOrderAmount > 0 && subtotal < promotion.MinOrderAmount)
        {
            return $"\"{promotion.PromotionName}\" needs a subtotal of at least ₱{promotion.MinOrderAmount:N2}, "
                + $"and this bill is ₱{subtotal:N2}.";
        }

        return promotion.MenuItemId.HasValue
            ? $"\"{promotion.PromotionName}\" only applies to {promotion.MenuItem?.MenuName ?? "one menu item"}, "
              + "which is not on this bill."
            : $"\"{promotion.PromotionName}\" does not apply to this bill.";
    }
}
