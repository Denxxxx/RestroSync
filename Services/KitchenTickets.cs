using RestroSync.Models;

namespace RestroSync.Services;

/// <summary>
/// Line-level kitchen readiness.
///
/// <see cref="Order.Status"/> says where a ticket sits overall, but a guest can order more food
/// after the kitchen has already finished the ticket (the cashier adds a line to the bill). Those
/// new lines must not ride along as "already served", so every line carries its own
/// <see cref="OrderItem.KitchenReadyAt"/> stamp and the board can show exactly what is still to be
/// cooked. Static and shared so the kitchen board, the manager's order flow and the till all agree
/// on what "ready" means.
/// </summary>
public static class KitchenTickets
{
    /// <summary>True while the kitchen still owes this line.</summary>
    public static bool IsPending(OrderItem item) => item.KitchenReadyAt is null;

    /// <summary>How many lines of the ticket the kitchen has not finished.</summary>
    public static int PendingCount(Order order) => order.Items.Count(IsPending);

    /// <summary>Stamps every unfinished line as ready — the kitchen just finished the ticket.</summary>
    public static void MarkReady(IEnumerable<OrderItem> items, DateTime now)
    {
        foreach (var item in items.Where(IsPending))
        {
            item.KitchenReadyAt = now;
        }
    }

    /// <summary>
    /// Pulls a finished ticket back onto the board when it gained new lines, so the kitchen is asked
    /// to prepare them instead of the ticket sitting at "Ready" with an uncooked dish on it.
    /// Returns true when the ticket was actually re-opened.
    /// </summary>
    public static bool ReopenForNewLines(Order order)
    {
        if (order.Status is not ("Ready" or "Served") || PendingCount(order) == 0)
        {
            return false;
        }

        order.Status = "Preparing";
        return true;
    }
}
