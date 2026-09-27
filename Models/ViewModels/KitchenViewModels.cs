namespace RestroSync.Models.ViewModels;

/// <summary>One past ticket on the kitchen's order history page.</summary>
public class KitchenHistoryRow
{
    public int OrderId { get; set; }

    public string OrderNumber { get; set; } = string.Empty;

    public string OrderType { get; set; } = string.Empty;

    public string? TableNumber { get; set; }

    public string? CustomerName { get; set; }

    public string Status { get; set; } = string.Empty;

    public DateTime CreatedAt { get; set; }

    /// <summary>When the kitchen finished the last line of the ticket (null = it never reached ready).</summary>
    public DateTime? ReadyAt { get; set; }

    public DateTime? PaidAt { get; set; }

    public int ItemsSold { get; set; }

    public decimal Total { get; set; }

    /// <summary>"2× Chicken Adobo, 1× Garlic Fried Rice" — what the kitchen actually cooked.</summary>
    public string Lines { get; set; } = string.Empty;

    /// <summary>Everything the client-side search box matches against.</summary>
    public string SearchText { get; set; } = string.Empty;
}

public class KitchenHistoryViewModel
{
    public List<KitchenHistoryRow> Rows { get; set; } = new();

    public DateTime From { get; set; }

    public DateTime To { get; set; }

    /// <summary>Status filter the page is showing, or null for all.</summary>
    public string? Status { get; set; }

    /// <summary>True when the requested window was too long and got shortened.</summary>
    public bool RangeClamped { get; set; }

    public int TotalOrders { get; set; }

    public int ItemsSold { get; set; }

    public decimal Revenue { get; set; }

    public int CancelledCount { get; set; }
}
