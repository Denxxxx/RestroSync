namespace RestroSync.Services;

/// <summary>Authentication scheme names used by RestroSync.</summary>
public static class AuthSchemes
{
    /// <summary>ASP.NET Core Identity scheme — every account (platform admin, owner, staff)
    /// signs in through the same `users` table.</summary>
    public const string Tenant = "Identity.Application";
}

/// <summary>
/// Area names. Each staff role has its own area so its screens, sidebar and dashboard are its
/// own files — the roles themselves are unchanged (they still come from membership rows).
/// </summary>
public static class AuthAreas
{
    public const string Admin = "Admin";
    public const string Owner = "Owner";
    public const string Manager = "Manager";
    public const string CashierStaff = "CashierStaff";
    public const string KitchenStaff = "KitchenStaff";
    public const string InventoryStaff = "InventoryStaff";
}

/// <summary>
/// Role values are derived from memberships (organization_members / restaurant_members)
/// exactly like the tenant ERD — they are not stored as ASP.NET Identity roles.
/// </summary>
public static class AuthRoles
{
    public const string PlatformAdmin = "PlatformAdmin";
    public const string Owner = "Owner";
    public const string Manager = "Manager";
    public const string Cashier = "Cashier";
    public const string KitchenStaff = "Kitchen Staff";
    public const string InventoryStaff = "Inventory Staff";

    public static readonly string[] RestaurantStaff = { Manager, Cashier, KitchenStaff, InventoryStaff };
}
