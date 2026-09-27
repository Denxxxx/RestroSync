namespace RestroSync.Models;

/// <summary>
/// A restaurant branch owned by an organization (table: restaurants).
/// All day-to-day business data (menu, inventory, orders…) is scoped to a restaurant.
/// </summary>
public class Restaurant
{
    public int RestaurantId { get; set; }

    public int OrgId { get; set; }

    public string RestaurantName { get; set; } = string.Empty;

    public string? Address { get; set; }

    /// <summary>
    /// The branch's own logo, shown in the sidebar instead of the RestroSync default. Null (or blank)
    /// means the default is used — see <see cref="Services.Branding"/>.
    /// </summary>
    public string? LogoUrl { get; set; }

    /// <summary>
    /// Cloudinary public id of <see cref="LogoUrl"/>, kept so replacing or removing the logo can also
    /// dispose of the asset it replaced instead of leaving orphans in storage.
    /// </summary>
    public string? LogoPublicId { get; set; }

    /// <summary>Active | Inactive (soft delete).</summary>
    public string Status { get; set; } = "Active";

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

    public Organization Organization { get; set; } = null!;

    public ICollection<RestaurantMember> Members { get; set; } = new List<RestaurantMember>();

    public ICollection<MenuItem> MenuItems { get; set; } = new List<MenuItem>();

    public ICollection<Inventory> InventoryItems { get; set; } = new List<Inventory>();

    public ICollection<Supplier> Suppliers { get; set; } = new List<Supplier>();

    public ICollection<Purchase> Purchases { get; set; } = new List<Purchase>();

    public ICollection<RestaurantTable> Tables { get; set; } = new List<RestaurantTable>();

    public ICollection<Reservation> Reservations { get; set; } = new List<Reservation>();

    public ICollection<Order> Orders { get; set; } = new List<Order>();

    public ICollection<Promotion> Promotions { get; set; } = new List<Promotion>();

    public ICollection<Receiving> Receivings { get; set; } = new List<Receiving>();

    public ICollection<InventoryMovement> InventoryMovements { get; set; } = new List<InventoryMovement>();

    public ICollection<PurchaseReturn> PurchaseReturns { get; set; } = new List<PurchaseReturn>();

    public ICollection<SubscriptionRestaurant> SubscriptionRestaurants { get; set; } = new List<SubscriptionRestaurant>();
}
