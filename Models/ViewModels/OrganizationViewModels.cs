namespace RestroSync.Models.ViewModels;

/// <summary>An organisation row for the platform admin list with derived counts/owner.</summary>
public class OrganizationListItem
{
    public required Organization Org { get; init; }
    public int BranchCount { get; init; }
    public int MemberCount { get; init; }
    public string? OwnerEmail { get; init; }
    public string? OwnerName { get; init; }
}

public class OrganizationsIndexViewModel
{
    public List<OrganizationListItem> Items { get; set; } = new();
    public string? Search { get; set; }
    public string? StatusFilter { get; set; }

    /// <summary>Total rows across all pages (before paging).</summary>
    public int TotalCount { get; set; }

    /// <summary>Current 1-based page.</summary>
    public int Page { get; set; } = 1;

    /// <summary>Rows per page.</summary>
    public int PageSize { get; set; } = 10;

    public int TotalPages => Math.Max(1, (int)Math.Ceiling(TotalCount / (double)Math.Max(1, PageSize)));

    public int StartItem => TotalCount == 0 ? 0 : (Page - 1) * PageSize + 1;

    public int EndItem => Math.Min(Page * PageSize, TotalCount);
}

/// <summary>A per-plan row on the platform dashboard / billing pages.</summary>
public class PlanCountRow
{
    public string Key { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public decimal MonthlyPrice { get; set; }
    public decimal AnnualPrice { get; set; }
    public int Total { get; set; }
    public int Active { get; set; }
    public decimal Mrr { get; set; }
}

/// <summary>A recent tenant row on the platform dashboard.</summary>
public class RecentOrganization
{
    public int OrgId { get; set; }
    public string OrgName { get; set; } = string.Empty;
    public string Plan { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; }
    public string OwnerEmail { get; set; } = "—";
}
