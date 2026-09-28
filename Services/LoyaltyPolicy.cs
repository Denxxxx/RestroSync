namespace RestroSync.Services;

/// <summary>
/// The loyalty arithmetic, in ONE place so the till, the receipt and the CRM can never disagree.
///
/// Earning: every <see cref="PesoPerPoint"/> of net spend (subtotal − discount, tax excluded) earns one
/// point. Redemption: one point is worth <see cref="PesoPerPointValue"/>, so the programme returns
/// ~2.5% of what the guest actually spends. Change the two constants and every screen follows.
///
/// Deliberately NOT per branch: a guest's balance belongs to the ORGANISATION (they earn at one branch
/// and spend at another), so the rate cannot differ between its branches — the same reason the customer
/// book itself is organisation-scoped.
/// </summary>
public static class LoyaltyPolicy
{
    /// <summary>Pesos of net spend that earn one point.</summary>
    public const decimal PesoPerPoint = 10m;

    /// <summary>What one point is worth when spent: ₱0.25 ⇒ 2.5% back at the ₱10 earn rate.</summary>
    public const decimal PesoPerPointValue = 0.25m;

    /// <summary>Smallest redemption. One point — any usable amount is allowed.</summary>
    public const int MinRedeemPoints = 1;

    /// <summary>Points a bill of this net spend earns. Rounds DOWN: never promise a point not earned.</summary>
    public static int PointsFor(decimal netSpend) =>
        netSpend <= 0 ? 0 : (int)Math.Floor(netSpend / PesoPerPoint);

    /// <summary>The peso credit a number of points buys.</summary>
    public static decimal PesoFor(int points) =>
        points <= 0 ? 0m : Math.Round(points * PesoPerPointValue, 2);

    /// <summary>The points needed to take this many pesos off a bill (rounded UP).</summary>
    public static int PointsForAmount(decimal pesos) =>
        pesos <= 0 ? 0 : (int)Math.Ceiling(pesos / PesoPerPointValue);

    /// <summary>How the programme reads on a screen: "₱10 spent = 1 point · 1 point = ₱0.25 off".</summary>
    public static string Explain =>
        $"₱{PesoPerPoint:N0} spent = 1 point · 1 point = ₱{PesoPerPointValue:N2} off";
}
