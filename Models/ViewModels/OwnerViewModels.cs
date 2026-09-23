namespace RestroSync.Models.ViewModels;

/// <summary>A member row on the owner's team page.</summary>
public class OwnerMemberRow
{
    public int ResMemberId { get; set; }
    public int UserId { get; set; }
    public string FullName { get; set; } = string.Empty;
    public string FirstName { get; set; } = string.Empty;
    public string LastName { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string Role { get; set; } = string.Empty;
    public int RestaurantId { get; set; }
    public string RestaurantName { get; set; } = string.Empty;
    public bool IsActive { get; set; } = true;
}

/// <summary>A selectable branch on the "add team member" modal (id + display name only).</summary>
public class OwnerBranchOption
{
    public int RestaurantId { get; set; }
    public string RestaurantName { get; set; } = string.Empty;
}

public class OwnerMembersIndexViewModel
{
    public List<OwnerMemberRow> Members { get; set; } = new();

    /// <summary>Active branches the modal can assign a new team member to.</summary>
    public List<OwnerBranchOption> Branches { get; set; } = new();

    /// <summary>Roles a team member may be given (Manager, Cashier, Kitchen Staff, Inventory Staff).</summary>
    public string[] Roles { get; set; } = Array.Empty<string>();

    public int SeatLimit { get; set; }
    public int SeatUsage { get; set; }
    public string Plan { get; set; } = string.Empty;
    public string? Search { get; set; }
    public string? RoleFilter { get; set; }
}

public class OwnerBranchRow
{
    public int RestaurantId { get; set; }
    public string RestaurantName { get; set; } = string.Empty;
    public string? Address { get; set; }
    public string Status { get; set; } = "Active";
    public int StaffCount { get; set; }
    public int TableCount { get; set; }
    public int MenuCount { get; set; }
    public int OrderCount { get; set; }
}
