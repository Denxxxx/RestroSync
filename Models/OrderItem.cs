namespace RestroSync.Models;

/// <summary>
/// A line item on an order (table: order_items).
/// </summary>
public class OrderItem
{
    public int OrderItemId { get; set; }

    public int OrderId { get; set; }

    public int MenuItemId { get; set; }

    public int RestaurantId { get; set; }

    public int Qty { get; set; }

    public decimal UnitPrice { get; set; }

    public decimal Subtotal { get; set; }

    /// <summary>
    /// When the kitchen marked <em>this line</em> ready. Null = the kitchen still owes it.
    /// A guest can order more food after the kitchen finished the ticket (the cashier adds a line
    /// to the bill), and those new lines must not ride along as "already served" — see
    /// <see cref="Services.KitchenTickets"/>.
    /// </summary>
    public DateTime? KitchenReadyAt { get; set; }

    public Order Order { get; set; } = null!;

    public MenuItem MenuItem { get; set; } = null!;

    public Restaurant Restaurant { get; set; } = null!;
}
