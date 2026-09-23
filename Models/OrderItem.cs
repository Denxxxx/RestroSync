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

    public Order Order { get; set; } = null!;

    public MenuItem MenuItem { get; set; } = null!;

    public Restaurant Restaurant { get; set; } = null!;
}
