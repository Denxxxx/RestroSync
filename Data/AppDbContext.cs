using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using RestroSync.Models;

namespace RestroSync.Data;

/// <summary>
/// EF Core database context for the RestroSync SaaS MySQL (Laragon) database.
/// Multi-tenant model: organizations → restaurants (branches); users join orgs and
/// branches through organization_members / restaurant_members. Business tables are
/// scoped by RestaurantId. Categories are a shared (global) catalog.
/// </summary>
public class AppDbContext : IdentityDbContext<ApplicationUser, IdentityRole<int>, int>
{
    public AppDbContext(DbContextOptions<AppDbContext> options)
        : base(options)
    {
    }

    // ---- SaaS tenant tables ----
    public DbSet<Organization> Organizations => Set<Organization>();
    public DbSet<OrganizationMember> OrganizationMembers => Set<OrganizationMember>();
    public DbSet<Restaurant> Restaurants => Set<Restaurant>();
    public DbSet<RestaurantMember> RestaurantMembers => Set<RestaurantMember>();
    public DbSet<PlatformAdmin> PlatformAdmins => Set<PlatformAdmin>();
    public DbSet<SubscriptionPlan> SubscriptionPlans => Set<SubscriptionPlan>();
    public DbSet<SubscriptionPrice> SubscriptionPrices => Set<SubscriptionPrice>();
    public DbSet<Subscription> Subscriptions => Set<Subscription>();
    public DbSet<SubscriptionRestaurant> SubscriptionRestaurants => Set<SubscriptionRestaurant>();
    public DbSet<Invoice> Invoices => Set<Invoice>();
    public DbSet<Payment> Payments => Set<Payment>();

    // ---- Restaurant operations ----
    public DbSet<Category> Categories => Set<Category>();
    public DbSet<MenuItem> MenuItems => Set<MenuItem>();
    public DbSet<Inventory> InventoryItems => Set<Inventory>();
    public DbSet<InventoryBatch> InventoryBatches => Set<InventoryBatch>();
    public DbSet<MenuIngredient> MenuIngredients => Set<MenuIngredient>();
    public DbSet<Supplier> Suppliers => Set<Supplier>();
    public DbSet<Purchase> Purchases => Set<Purchase>();
    public DbSet<PurchaseItem> PurchaseItems => Set<PurchaseItem>();
    public DbSet<Receiving> Receivings => Set<Receiving>();
    public DbSet<ReceivingItem> ReceivingItems => Set<ReceivingItem>();
    public DbSet<InventoryMovement> InventoryMovements => Set<InventoryMovement>();
    public DbSet<PurchaseReturn> PurchaseReturns => Set<PurchaseReturn>();
    public DbSet<PurchaseReturnItem> PurchaseReturnItems => Set<PurchaseReturnItem>();
    public DbSet<RestaurantTable> Tables => Set<RestaurantTable>();
    public DbSet<Reservation> Reservations => Set<Reservation>();
    public DbSet<ReservationTable> ReservationTables => Set<ReservationTable>();
    public DbSet<Order> Orders => Set<Order>();
    public DbSet<Promotion> Promotions => Set<Promotion>();
    public DbSet<OrderItem> OrderItems => Set<OrderItem>();

    // ---- CRM (organisation-scoped, shared by every branch) ----
    public DbSet<Customer> Customers => Set<Customer>();

    // ---- Loyalty: the guest's points ledger (organisation-scoped, like the customer book) ----
    public DbSet<LoyaltyEntry> LoyaltyEntries => Set<LoyaltyEntry>();

    // ---- Sign-up / password-reset codes (six digits, 15-minute life) ----
    public DbSet<EmailCode> EmailCodes => Set<EmailCode>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        // ASP.NET Identity's EF store would otherwise map its role/claim/login/token tables
        // (aspnetroles, aspnetroleclaims, aspnetuserroles, aspnetuserclaims, aspnetuserlogins,
        // aspnetusertokens). RestroSync doesn't use any of them — tenant roles come from
        // organization_members / restaurant_members, and there are no external logins, email
        // tokens, or stored user claims — so they are excluded from the model entirely.
        // The only account table that belongs to the ERD is `users`.
        b.Ignore<IdentityUserClaim<int>>();
        b.Ignore<IdentityUserLogin<int>>();
        b.Ignore<IdentityUserToken<int>>();
        b.Ignore<IdentityRole<int>>();
        b.Ignore<IdentityRoleClaim<int>>();
        b.Ignore<IdentityUserRole<int>>();

        // ---- Accounts: ALL users (platform admin, owners, staff) are mapped to the ERD `users` ----
        // table. ASP.NET Identity is the single login store. Roles are derived from memberships
        // (organization_members / restaurant_members) and from platform_admins (the platform-admin
        // marker), NOT stored as Identity roles.
        b.Entity<ApplicationUser>(entity =>
        {
            entity.ToTable("users");
            entity.Ignore(u => u.PhoneNumber);
            entity.Ignore(u => u.PhoneNumberConfirmed);
            entity.Ignore(u => u.TwoFactorEnabled);
            entity.Ignore(u => u.UserName);
            entity.Ignore(u => u.NormalizedUserName);
            entity.Ignore(u => u.NormalizedEmail);
            entity.Property(u => u.Id).HasColumnName("user_id");
            entity.Property(u => u.FirstName).HasMaxLength(100).IsRequired().HasColumnName("first_name");
            entity.Property(u => u.LastName).HasMaxLength(100).IsRequired().HasColumnName("last_name");
            entity.Property(u => u.Email).HasMaxLength(256).HasColumnName("email");
            entity.Property(u => u.EmailConfirmed).HasColumnName("emailconfirmed");
            entity.Property(u => u.PasswordHash).HasColumnName("password"); // stores the hash
            entity.Property(u => u.IsActive).HasColumnName("is_active");
            entity.Property(u => u.CreatedAt).HasColumnName("created_at");
            entity.Property(u => u.UpdatedAt).HasColumnName("updated_at");
            entity.Property(u => u.ProfilePictureUrl).HasMaxLength(500).HasColumnName("profile_picture_url");
            entity.Property(u => u.ProfilePicturePublicId).HasMaxLength(200).HasColumnName("profile_picture_public_id");
            entity.Property(u => u.PasswordChangedAt).HasColumnName("password_changed_at");
        });

        b.Entity<PlatformAdmin>(e =>
        {
            e.ToTable("platform_admins");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("platform_admin_id");
            e.Property(x => x.UserId).HasColumnName("user_id").IsRequired();
            e.HasIndex(x => x.UserId).IsUnique();
            e.Property(x => x.CreatedAt).HasColumnName("created_at");
            e.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        // ---- Table names (match the ERD) ----
        b.Entity<Category>().ToTable("categories");
        b.Entity<MenuItem>().ToTable("menu_items");
        b.Entity<Inventory>().ToTable("inventory");
        b.Entity<InventoryBatch>().ToTable("inventory_batches");
        b.Entity<MenuIngredient>().ToTable("menu_ingredients");
        b.Entity<Supplier>().ToTable("suppliers");
        b.Entity<Purchase>().ToTable("purchases");
        b.Entity<PurchaseItem>().ToTable("purchase_items");
        b.Entity<Receiving>().ToTable("receivings");
        b.Entity<ReceivingItem>().ToTable("receiving_items");
        b.Entity<InventoryMovement>().ToTable("inventory_movements");
        b.Entity<PurchaseReturn>().ToTable("purchase_returns");
        b.Entity<PurchaseReturnItem>().ToTable("purchase_return_items");
        b.Entity<Organization>().ToTable("organizations");
        b.Entity<OrganizationMember>().ToTable("organization_members");
        b.Entity<Restaurant>().ToTable("restaurants");
        b.Entity<RestaurantMember>().ToTable("restaurant_members");
        b.Entity<RestaurantTable>().ToTable("tables");
        b.Entity<Reservation>().ToTable("reservations");
        b.Entity<ReservationTable>().ToTable("reservation_tables");
        b.Entity<Order>().ToTable("orders");
        b.Entity<Customer>().ToTable("customers");
        b.Entity<LoyaltyEntry>().ToTable("loyalty_entries");
        b.Entity<EmailCode>().ToTable("email_codes");
        b.Entity<OrderItem>().ToTable("order_items");
        b.Entity<Promotion>().ToTable("promotions");

        // ---- SaaS billing tables (following the provided billing ERD) ----
        b.Entity<SubscriptionPlan>(e =>
        {
            e.ToTable("subscription_plans");
            e.HasKey(x => x.PlanId);
            e.Property(x => x.PlanId).HasColumnName("plan_id");
            e.Property(x => x.PlanName).HasMaxLength(50).IsRequired().HasColumnName("plan_name");
            e.Property(x => x.MaxBranches).HasColumnName("max_branches");
            e.Property(x => x.MaxUsers).HasColumnName("max_users");
            e.Property(x => x.Status).HasMaxLength(20).IsRequired().HasColumnName("status");
        });

        b.Entity<SubscriptionPrice>(e =>
        {
            e.ToTable("subscription_prices");
            e.HasKey(x => x.PriceId);
            e.Property(x => x.PriceId).HasColumnName("price_id");
            e.Property(x => x.PlanId).HasColumnName("plan_id");
            e.Property(x => x.BillingInterval).HasMaxLength(10).IsRequired().HasColumnName("billing_interval");
            e.Property(x => x.Price).HasPrecision(18, 2).HasColumnName("price");
            e.Property(x => x.DiscountPercent).HasPrecision(5, 2).HasColumnName("discount_percent");
            e.Property(x => x.Status).HasMaxLength(20).IsRequired().HasColumnName("status");
        });

        b.Entity<Subscription>(e =>
        {
            e.ToTable("subscriptions");
            e.HasKey(x => x.SubscriptionId);
            e.Property(x => x.SubscriptionId).HasColumnName("subscription_id");
            e.Property(x => x.OrgId).HasColumnName("org_id");
            e.Property(x => x.PriceId).HasColumnName("price_id");
            e.Property(x => x.Status).HasMaxLength(30).IsRequired().HasColumnName("status");
            e.Property(x => x.StripeCustomerId).HasMaxLength(64);
            e.Property(x => x.StripeSubscriptionId).HasMaxLength(64);
            e.HasIndex(x => x.OrgId);
            e.HasIndex(x => x.StripeSubscriptionId);
        });

        b.Entity<SubscriptionRestaurant>(e =>
        {
            e.ToTable("subscription_restaurants");
            e.HasKey(x => x.SubResId);
            e.Property(x => x.SubResId).HasColumnName("sub_res_id");
            e.Property(x => x.SubscriptionId).HasColumnName("subscription_id");
            e.Property(x => x.RestaurantId).HasColumnName("restaurant_id");
            e.Property(x => x.Status).HasMaxLength(20).IsRequired().HasColumnName("status");
        });

        b.Entity<Invoice>(e =>
        {
            e.ToTable("invoices");
            e.HasKey(x => x.InvoiceId);
            e.Property(x => x.InvoiceId).HasColumnName("invoice_id");
            e.Property(x => x.SubscriptionId).HasColumnName("subscription_id");
            e.Property(x => x.InvoiceNumber).HasMaxLength(50).IsRequired().HasColumnName("invoice_number");
            e.Property(x => x.BillingPeriod).HasMaxLength(50).HasColumnName("billing_period");
            e.Property(x => x.Subtotal).HasPrecision(18, 2).HasColumnName("subtotal");
            e.Property(x => x.Discount).HasPrecision(18, 2).HasColumnName("discount");
            e.Property(x => x.Tax).HasPrecision(18, 2).HasColumnName("tax");
            e.Property(x => x.Total).HasPrecision(18, 2).HasColumnName("total");
            e.Property(x => x.Status).HasMaxLength(20).IsRequired().HasColumnName("status");
            e.Property(x => x.StripeInvoiceId).HasMaxLength(64);
            e.Property(x => x.StripeChargeId).HasMaxLength(64);
            e.Property(x => x.ReceiptUrl).HasMaxLength(500);
            e.HasIndex(x => x.InvoiceNumber);
        });

        b.Entity<Payment>(e =>
        {
            e.ToTable("payments");
            e.HasKey(x => x.PaymentId);
            e.Property(x => x.PaymentId).HasColumnName("payment_id");
            e.Property(x => x.InvoiceId).HasColumnName("invoice_id");
            e.Property(x => x.Amount).HasPrecision(18, 2).HasColumnName("amount");
            e.Property(x => x.PaymentMethod).HasMaxLength(30).IsRequired().HasColumnName("payment_method");
            e.Property(x => x.TransactionReference).HasMaxLength(100).HasColumnName("transaction_reference");
            e.Property(x => x.Status).HasMaxLength(20).IsRequired().HasColumnName("status");
            e.HasIndex(x => x.InvoiceId);
        });

        // subscription_plans 1→N subscription_prices
        b.Entity<SubscriptionPrice>()
            .HasOne(p => p.Plan).WithMany(pl => pl.Prices)
            .HasForeignKey(p => p.PlanId).OnDelete(DeleteBehavior.Cascade);

        // subscription_prices 1→N subscriptions · organisations 1→N subscriptions
        b.Entity<Subscription>()
            .HasOne(s => s.Price).WithMany(p => p.Subscriptions)
            .HasForeignKey(s => s.PriceId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<Subscription>()
            .HasOne(s => s.Organization).WithMany(o => o.Subscriptions)
            .HasForeignKey(s => s.OrgId).OnDelete(DeleteBehavior.Cascade);

        // subscriptions 1→N subscription_restaurants · restaurants 1→N subscription_restaurants
        b.Entity<SubscriptionRestaurant>()
            .HasOne(sr => sr.Subscription).WithMany(s => s.SubscriptionRestaurants)
            .HasForeignKey(sr => sr.SubscriptionId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<SubscriptionRestaurant>()
            .HasOne(sr => sr.Restaurant).WithMany(r => r.SubscriptionRestaurants)
            .HasForeignKey(sr => sr.RestaurantId).OnDelete(DeleteBehavior.Cascade);

        // subscriptions 1→N invoices
        b.Entity<Invoice>()
            .HasOne(i => i.Subscription).WithMany(s => s.Invoices)
            .HasForeignKey(i => i.SubscriptionId).OnDelete(DeleteBehavior.Cascade);

        // invoices 1→N payments
        b.Entity<Payment>()
            .HasOne(p => p.Invoice).WithMany(i => i.Payments)
            .HasForeignKey(p => p.InvoiceId).OnDelete(DeleteBehavior.Cascade);

        // ---- Explicit / composite primary keys (property names differ from EF conventions) ----
        b.Entity<Organization>().HasKey(x => x.OrgId);
        b.Entity<OrganizationMember>().HasKey(x => x.OrgMemberId);
        b.Entity<RestaurantMember>().HasKey(x => x.ResMemberId);
        b.Entity<RestaurantTable>().HasKey(x => x.TableId);
        b.Entity<InventoryBatch>().HasKey(x => x.InvBatchId);
        b.Entity<MenuIngredient>().HasKey(x => x.MenuIngId);
        b.Entity<ReservationTable>().HasKey(x => new { x.ReservationId, x.TableId });
        b.Entity<Receiving>().HasKey(x => x.ReceivingId);
        b.Entity<ReceivingItem>().HasKey(x => x.ReceivingItemId);
        b.Entity<InventoryMovement>().HasKey(x => x.MovementId);
        b.Entity<PurchaseReturn>().HasKey(x => x.ReturnId);
        b.Entity<PurchaseReturnItem>().HasKey(x => x.ReturnItemId);

        // ---- Column length / precision ----
        b.Entity<Organization>(e =>
        {
            e.Property(x => x.OrgName).HasMaxLength(150).IsRequired();
            e.Property(x => x.Slug).HasMaxLength(120).IsRequired();
            e.HasIndex(x => x.Slug).IsUnique();
            e.Property(x => x.Status).HasMaxLength(20).IsRequired();
            e.Property(x => x.Plan).HasMaxLength(20).IsRequired();
            e.Property(x => x.BillingCycle).HasMaxLength(20).IsRequired();
            e.Property(x => x.SubscriptionStatus).HasMaxLength(30).IsRequired();
        });

        b.Entity<OrganizationMember>(e =>
        {
            e.Property(x => x.Role).HasMaxLength(30).IsRequired();
        });

        b.Entity<Restaurant>(e =>
        {
            e.Property(x => x.RestaurantName).HasMaxLength(200).IsRequired();
            e.Property(x => x.Address).HasMaxLength(300);
            e.Property(x => x.LogoUrl).HasMaxLength(500);
            e.Property(x => x.LogoPublicId).HasMaxLength(200);
            e.Property(x => x.Status).HasMaxLength(20).IsRequired();
        });

        b.Entity<RestaurantMember>(e =>
        {
            e.Property(x => x.Role).HasMaxLength(30).IsRequired();
        });

        b.Entity<RestaurantTable>(e =>
        {
            e.Property(x => x.TableNumber).HasMaxLength(50).IsRequired();
            e.Property(x => x.Status).HasMaxLength(20).IsRequired();
        });

        b.Entity<Reservation>(e =>
        {
            e.Property(x => x.GuestName).HasMaxLength(150).IsRequired();
            e.Property(x => x.GuestPhone).HasMaxLength(50);
            e.Property(x => x.Status).HasMaxLength(30).IsRequired();
            e.Property(x => x.Notes).HasMaxLength(500);
        });

        b.Entity<Order>(e =>
        {
            e.Property(x => x.OrderNumber).HasMaxLength(50).IsRequired();
            e.Property(x => x.OrderType).HasMaxLength(30).IsRequired();
            e.Property(x => x.Status).HasMaxLength(30).IsRequired();
            e.Property(x => x.PaymentMethod).HasMaxLength(20);
            e.Property(x => x.PaymentReference).HasMaxLength(100);
            e.Property(x => x.CustomerName).HasMaxLength(100);
            e.Property(x => x.Notes).HasMaxLength(500);
            e.Property(x => x.Subtotal).HasPrecision(18, 2);
            e.Property(x => x.Discount).HasPrecision(18, 2);
            e.Property(x => x.Tax).HasPrecision(18, 2);
            e.Property(x => x.Total).HasPrecision(18, 2);
            e.HasIndex(x => x.OrderNumber);
        });

        b.Entity<OrderItem>(e =>
        {
            e.Property(x => x.UnitPrice).HasPrecision(18, 2);
            e.Property(x => x.Subtotal).HasPrecision(18, 2);
        });

        b.Entity<Customer>(e =>
        {
            e.Property(x => x.FirstName).HasMaxLength(100).IsRequired();
            e.Property(x => x.LastName).HasMaxLength(100);
            e.Property(x => x.Phone).HasMaxLength(20);
            e.Property(x => x.Email).HasMaxLength(256);
            e.Property(x => x.Birthday).HasColumnType("date");
            e.Property(x => x.Notes).HasMaxLength(500);
            e.Property(x => x.Tags).HasMaxLength(200);
            e.Property(x => x.Status).HasMaxLength(20).IsRequired();

            // Identity is per TENANT, never global — two organisations on this platform may
            // legitimately serve the same person. MySQL allows repeated NULLs in a unique index,
            // so any number of customers may have no phone / no email.
            e.HasIndex(x => new { x.OrgId, x.Phone }).IsUnique();
            e.HasIndex(x => new { x.OrgId, x.Email }).IsUnique();

            // The CRM list is always filtered by organisation and sorted by last visit.
            e.HasIndex(x => new { x.OrgId, x.LastSeenAt });
        });

        b.Entity<LoyaltyEntry>(e =>
        {
            e.Property(x => x.EntryType).HasMaxLength(20).IsRequired();
            e.Property(x => x.Reason).HasMaxLength(200);
            e.Property(x => x.NetSpend).HasPrecision(18, 2);
            e.Property(x => x.PesoValue).HasPrecision(18, 2);

            // The profile page reads one guest's ledger; the list page sums a whole organisation.
            e.HasIndex(x => new { x.CustomerId, x.CreatedAt });
            e.HasIndex(x => new { x.OrgId, x.CreatedAt });

            // A bill may EARN once and REDEEM once — never twice. This is the double-award guard that
            // makes settling a bill safe to retry. Manual ADJUST rows have a null OrderId, and MySQL
            // allows any number of NULLs in a unique index, so those are unaffected.
            e.HasIndex(x => new { x.OrderId, x.EntryType }).IsUnique();
        });

        // Sign-up / password-reset codes. Looked up by account + purpose; the expiry index keeps the
        // table cheap to prune, and the row disappears with the account.
        b.Entity<EmailCode>(e =>
        {
            e.Property(x => x.Purpose).HasMaxLength(30).IsRequired();
            e.Property(x => x.CodeHash).HasMaxLength(64).IsRequired();

            e.HasIndex(x => new { x.UserId, x.Purpose });
            e.HasIndex(x => x.ExpiresAt);

            e.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<Promotion>(e =>
        {
            e.Property(x => x.PromotionName).HasMaxLength(150).IsRequired();
            e.Property(x => x.Code).HasMaxLength(50);
            e.Property(x => x.Description).HasMaxLength(500);
            e.Property(x => x.DiscountType).HasMaxLength(20).IsRequired();
            e.Property(x => x.DiscountValue).HasPrecision(18, 2);
            e.Property(x => x.MinOrderAmount).HasPrecision(18, 2);
            e.Property(x => x.Status).HasMaxLength(20).IsRequired();
        });

        b.Entity<Category>(e =>
        {
            e.Property(c => c.CategoryName).HasMaxLength(100).IsRequired();
            e.Property(c => c.Description).HasMaxLength(500);
        });

        b.Entity<MenuItem>(e =>
        {
            e.Property(m => m.MenuName).HasMaxLength(150).IsRequired();
            e.Property(m => m.Description).HasMaxLength(500);
            e.Property(m => m.MenuImg).HasMaxLength(500);
            e.Property(m => m.MenuImgPublicId).HasMaxLength(200);
            e.Property(m => m.Status).HasMaxLength(20).IsRequired();
            e.Property(m => m.Price).HasPrecision(18, 2);
        });

        b.Entity<Inventory>(e =>
        {
            e.Property(i => i.InventoryName).HasMaxLength(150).IsRequired();
            e.Property(i => i.UnitType).HasMaxLength(20).IsRequired();
            e.Property(i => i.Status).HasMaxLength(20).IsRequired();
        });

        b.Entity<InventoryBatch>(e =>
        {
            e.Property(x => x.BatchNumber).HasMaxLength(50);
            e.Property(x => x.SupplierLotNumber).HasMaxLength(50);
            e.Property(x => x.Status).HasMaxLength(20).IsRequired();
            e.Property(x => x.UnitCost).HasPrecision(18, 2);
            // Index (not a column) that serves the FEFO query: an item's eligible batches ordered by expiry.
            e.HasIndex(x => new { x.RestaurantId, x.InventoryId, x.ExpDate });
            e.HasIndex(x => x.Status);
        });

        b.Entity<Receiving>(e =>
        {
            e.Property(x => x.ReceivingNumber).HasMaxLength(50).IsRequired();
            e.Property(x => x.Status).HasMaxLength(20).IsRequired();
            e.Property(x => x.Notes).HasMaxLength(500);
            // Goods-receipt paperwork: the supplier's invoice reference and whether it is settled.
            e.Property(x => x.SupplierInvoiceNumber).HasMaxLength(100);
            e.Property(x => x.PaymentStatus).HasMaxLength(20).IsRequired();
            e.Property(x => x.AmountPaid).HasPrecision(18, 2);
            e.HasIndex(x => x.ReceivingNumber);
            e.HasIndex(x => x.PurchaseId);
            e.HasIndex(x => x.SupplierId);
        });

        b.Entity<ReceivingItem>(e =>
        {
            e.Property(x => x.SupplierLotNumber).HasMaxLength(50);
            e.Property(x => x.UnitCost).HasPrecision(18, 2);
            e.HasIndex(x => x.PurchaseItemId);
        });

        b.Entity<InventoryMovement>(e =>
        {
            e.Property(x => x.MovementType).HasMaxLength(20).IsRequired();
            e.Property(x => x.Reason).HasMaxLength(300);
            e.Property(x => x.UnitCost).HasPrecision(18, 2);
            e.Property(x => x.TotalCost).HasPrecision(18, 2);
            e.HasIndex(x => x.OrderId);
            e.HasIndex(x => new { x.RestaurantId, x.InventoryId, x.CreatedAt });
            // A single order line can only draw a given batch once — DB-level guard against double consumption.
            e.HasIndex(x => new { x.OrderItemId, x.InvBatchId }).IsUnique();
        });

        b.Entity<PurchaseReturn>(e =>
        {
            e.Property(x => x.ReturnNumber).HasMaxLength(50).IsRequired();
            e.Property(x => x.Reason).HasMaxLength(300);
            e.Property(x => x.TotalAmount).HasPrecision(18, 2);
            e.Property(x => x.Status).HasMaxLength(20).IsRequired();
            e.HasIndex(x => x.ReturnNumber);
        });

        b.Entity<PurchaseReturnItem>(e =>
        {
            e.Property(x => x.UnitCost).HasPrecision(18, 2);
            e.Property(x => x.Subtotal).HasPrecision(18, 2);
            e.HasIndex(x => x.PurchaseItemId);
        });

        b.Entity<Supplier>(e =>
        {
            e.Property(s => s.SupplierName).HasMaxLength(150).IsRequired();
            e.Property(s => s.ContactPerson).HasMaxLength(150);
            e.Property(s => s.PhoneNumber).HasMaxLength(50);
            e.Property(s => s.Status).HasMaxLength(20).IsRequired();
        });

        b.Entity<Purchase>(e =>
        {
            e.Property(p => p.PurchaseNumber).HasMaxLength(50).IsRequired();
            e.Property(p => p.Status).HasMaxLength(20).IsRequired();
            e.Property(p => p.TotalAmount).HasPrecision(18, 2);
        });

        b.Entity<PurchaseItem>(e =>
        {
            e.Property(pi => pi.UnitCost).HasPrecision(18, 2);
            e.Property(pi => pi.Subtotal).HasPrecision(18, 2);
        });

        // ===================== Relationships =====================

        // organizations 1→N organization_members, users 1→N organization_members
        b.Entity<OrganizationMember>()
            .HasOne(x => x.Organization).WithMany(o => o.Members)
            .HasForeignKey(x => x.OrgId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<OrganizationMember>()
            .HasOne(x => x.User).WithMany(u => u.OrganizationMembers)
            .HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Restrict);

        // organizations 1→N restaurants
        b.Entity<Restaurant>()
            .HasOne(r => r.Organization).WithMany(o => o.Restaurants)
            .HasForeignKey(r => r.OrgId).OnDelete(DeleteBehavior.Cascade);

        // restaurants 1→N restaurant_members, users 1→N restaurant_members
        b.Entity<RestaurantMember>()
            .HasOne(x => x.Restaurant).WithMany(r => r.Members)
            .HasForeignKey(x => x.RestaurantId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<RestaurantMember>()
            .HasOne(x => x.User).WithMany(u => u.RestaurantMembers)
            .HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Restrict);

        // categories 1→N menu_items (global catalog); restaurants 1→N menu_items
        b.Entity<MenuItem>()
            .HasOne(m => m.Category).WithMany(c => c.MenuItems)
            .HasForeignKey(m => m.CategoryId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<MenuItem>()
            .HasOne(m => m.Restaurant).WithMany(r => r.MenuItems)
            .HasForeignKey(m => m.RestaurantId).OnDelete(DeleteBehavior.Cascade);

        // restaurants 1→N inventory
        b.Entity<Inventory>()
            .HasOne(i => i.Restaurant).WithMany(r => r.InventoryItems)
            .HasForeignKey(i => i.RestaurantId).OnDelete(DeleteBehavior.Cascade);

        // inventory 1→N inventory_batches; restaurants 1→N inventory_batches (via FK)
        b.Entity<InventoryBatch>()
            .HasOne(x => x.Inventory).WithMany(i => i.Batches)
            .HasForeignKey(x => x.InventoryId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<InventoryBatch>()
            .HasOne(x => x.Restaurant).WithMany()
            .HasForeignKey(x => x.RestaurantId).OnDelete(DeleteBehavior.Restrict);

        // menu_ingredients: link between menu item ↔ inventory, scoped to restaurant
        b.Entity<MenuIngredient>()
            .HasOne(mi => mi.MenuItem).WithMany(m => m.Ingredients)
            .HasForeignKey(mi => mi.MenuItemId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<MenuIngredient>()
            .HasOne(mi => mi.Inventory).WithMany(i => i.MenuIngredients)
            .HasForeignKey(mi => mi.InventoryId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<MenuIngredient>()
            .HasOne(mi => mi.Restaurant).WithMany()
            .HasForeignKey(mi => mi.RestaurantId).OnDelete(DeleteBehavior.Restrict);

        // restaurants 1→N suppliers
        b.Entity<Supplier>()
            .HasOne(s => s.Restaurant).WithMany(r => r.Suppliers)
            .HasForeignKey(s => s.RestaurantId).OnDelete(DeleteBehavior.Cascade);

        // purchases: user/supplier/restaurant 1→N
        b.Entity<Purchase>()
            .HasOne(p => p.User).WithMany()
            .HasForeignKey(p => p.UserId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<Purchase>()
            .HasOne(p => p.ApprovedBy).WithMany()
            .HasForeignKey(p => p.ApprovedByUserId).OnDelete(DeleteBehavior.SetNull);
        b.Entity<Purchase>()
            .HasOne(p => p.Supplier).WithMany(s => s.Purchases)
            .HasForeignKey(p => p.SupplierId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<Purchase>()
            .HasOne(p => p.Restaurant).WithMany(r => r.Purchases)
            .HasForeignKey(p => p.RestaurantId).OnDelete(DeleteBehavior.Restrict);

        // purchases 1→N purchase_items
        b.Entity<PurchaseItem>()
            .HasOne(pi => pi.Purchase).WithMany(p => p.Items)
            .HasForeignKey(pi => pi.PurchaseId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<PurchaseItem>()
            .HasOne(pi => pi.Inventory).WithMany(i => i.PurchaseItems)
            .HasForeignKey(pi => pi.InventoryId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<PurchaseItem>()
            .HasOne(pi => pi.Restaurant).WithMany()
            .HasForeignKey(pi => pi.RestaurantId).OnDelete(DeleteBehavior.Restrict);

        // restaurants 1→N tables
        b.Entity<RestaurantTable>()
            .HasOne(t => t.Restaurant).WithMany(r => r.Tables)
            .HasForeignKey(t => t.RestaurantId).OnDelete(DeleteBehavior.Cascade);

        // reservations: user/restaurant 1→N
        b.Entity<Reservation>()
            .HasOne(r => r.User).WithMany()
            .HasForeignKey(r => r.UserId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<Reservation>()
            .HasOne(r => r.Restaurant).WithMany(x => x.Reservations)
            .HasForeignKey(r => r.RestaurantId).OnDelete(DeleteBehavior.Cascade);

        // reservation_tables join (reservation ↔ table), scoped to restaurant
        b.Entity<ReservationTable>()
            .HasOne(rt => rt.Reservation).WithMany(r => r.ReservationTables)
            .HasForeignKey(rt => rt.ReservationId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<ReservationTable>()
            .HasOne(rt => rt.Table).WithMany(t => t.ReservationTables)
            .HasForeignKey(rt => rt.TableId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<ReservationTable>()
            .HasOne(rt => rt.Restaurant).WithMany()
            .HasForeignKey(rt => rt.RestaurantId).OnDelete(DeleteBehavior.Restrict);

        // orders: user/reservation/table/restaurant
        b.Entity<Order>()
            .HasOne(o => o.User).WithMany()
            .HasForeignKey(o => o.UserId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<Order>()
            .HasOne(o => o.Reservation).WithMany(r => r.Orders)
            .HasForeignKey(o => o.ReservationId).OnDelete(DeleteBehavior.SetNull);
        b.Entity<Order>()
            .HasOne(o => o.Table).WithMany(t => t.Orders)
            .HasForeignKey(o => o.TableId).OnDelete(DeleteBehavior.SetNull);
        b.Entity<Order>()
            .HasOne(o => o.Restaurant).WithMany(r => r.Orders)
            .HasForeignKey(o => o.RestaurantId).OnDelete(DeleteBehavior.Cascade);

        // orders: the promotion availed (optional). Kept SetNull so retiring a promotion never
        // deletes the sale — the discount amount already banked on the order stays put.
        b.Entity<Order>()
            .HasOne(o => o.Promotion).WithMany()
            .HasForeignKey(o => o.PromotionId).OnDelete(DeleteBehavior.SetNull);

        // ---- CRM: a customer belongs to the ORGANISATION (the tenant), not to a branch ----
        b.Entity<Customer>()
            .HasOne(c => c.Organization).WithMany()
            .HasForeignKey(c => c.OrgId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<Customer>()
            .HasOne(c => c.HomeRestaurant).WithMany()
            .HasForeignKey(c => c.HomeRestaurantId).OnDelete(DeleteBehavior.SetNull);

        // Orders and bookings point at a customer. SetNull on purpose: retiring a customer must never
        // delete the money — the sale keeps its free-text CustomerName and is simply unlinked.
        b.Entity<Order>()
            .HasOne(o => o.Customer).WithMany(c => c.Orders)
            .HasForeignKey(o => o.CustomerId).OnDelete(DeleteBehavior.SetNull);
        b.Entity<Reservation>()
            .HasOne(r => r.Customer).WithMany(c => c.Reservations)
            .HasForeignKey(r => r.CustomerId).OnDelete(DeleteBehavior.SetNull);

        // ---- Loyalty ledger: the same tenant scope as the customer book ----
        b.Entity<LoyaltyEntry>()
            .HasOne(x => x.Customer).WithMany(c => c.LoyaltyEntries)
            .HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.Cascade);
        // SetNull on the bill/branch: the ledger must outlive them. A loyalty entry is the record of
        // what a guest earned, so retiring an order or a branch never deletes it.
        b.Entity<LoyaltyEntry>()
            .HasOne(x => x.Order).WithMany()
            .HasForeignKey(x => x.OrderId).OnDelete(DeleteBehavior.SetNull);
        b.Entity<LoyaltyEntry>()
            .HasOne(x => x.Restaurant).WithMany()
            .HasForeignKey(x => x.RestaurantId).OnDelete(DeleteBehavior.SetNull);

        // restaurants 1→N promotions; menu_items 1→N promotions (optional target)
        b.Entity<Promotion>()
            .HasOne(p => p.Restaurant).WithMany(r => r.Promotions)
            .HasForeignKey(p => p.RestaurantId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<Promotion>()
            .HasOne(p => p.MenuItem).WithMany()
            .HasForeignKey(p => p.MenuItemId).OnDelete(DeleteBehavior.SetNull);

        // order_items
        b.Entity<OrderItem>()
            .HasOne(oi => oi.Order).WithMany(o => o.Items)
            .HasForeignKey(oi => oi.OrderId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<OrderItem>()
            .HasOne(oi => oi.MenuItem).WithMany(m => m.OrderItems)
            .HasForeignKey(oi => oi.MenuItemId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<OrderItem>()
            .HasOne(oi => oi.Restaurant).WithMany()
            .HasForeignKey(oi => oi.RestaurantId).OnDelete(DeleteBehavior.Restrict);

        // ---- Receiving: purchase 1→N receivings 1→N receiving_items ----
        b.Entity<Receiving>()
            .HasOne(r => r.Purchase).WithMany(p => p.Receivings)
            .HasForeignKey(r => r.PurchaseId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<Receiving>()
            .HasOne(r => r.Restaurant).WithMany(x => x.Receivings)
            .HasForeignKey(r => r.RestaurantId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<Receiving>()
            .HasOne(r => r.Supplier).WithMany()
            .HasForeignKey(r => r.SupplierId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<Receiving>()
            .HasOne(r => r.ReceivedBy).WithMany()
            .HasForeignKey(r => r.ReceivedByUserId).OnDelete(DeleteBehavior.Restrict);

        b.Entity<ReceivingItem>()
            .HasOne(i => i.Receiving).WithMany(r => r.Items)
            .HasForeignKey(i => i.ReceivingId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<ReceivingItem>()
            .HasOne(i => i.PurchaseItem).WithMany(pi => pi.ReceivingItems)
            .HasForeignKey(i => i.PurchaseItemId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<ReceivingItem>()
            .HasOne(i => i.Inventory).WithMany()
            .HasForeignKey(i => i.InventoryId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<ReceivingItem>()
            .HasOne(i => i.Restaurant).WithMany()
            .HasForeignKey(i => i.RestaurantId).OnDelete(DeleteBehavior.Restrict);

        // ---- Batches keep their purchase / receiving provenance (SetNull preserves history) ----
        b.Entity<InventoryBatch>()
            .HasOne(x => x.Purchase).WithMany()
            .HasForeignKey(x => x.PurchaseId).OnDelete(DeleteBehavior.SetNull);
        b.Entity<InventoryBatch>()
            .HasOne(x => x.PurchaseItem).WithMany()
            .HasForeignKey(x => x.PurchaseItemId).OnDelete(DeleteBehavior.SetNull);
        b.Entity<InventoryBatch>()
            .HasOne(x => x.Receiving).WithMany()
            .HasForeignKey(x => x.ReceivingId).OnDelete(DeleteBehavior.SetNull);
        b.Entity<InventoryBatch>()
            .HasOne(x => x.ReceivingItem).WithMany(i => i.Batches)
            .HasForeignKey(x => x.ReceivingItemId).OnDelete(DeleteBehavior.SetNull);

        // ---- Inventory movement ledger ----
        b.Entity<InventoryMovement>()
            .HasOne(m => m.Restaurant).WithMany(x => x.InventoryMovements)
            .HasForeignKey(m => m.RestaurantId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<InventoryMovement>()
            .HasOne(m => m.Inventory).WithMany(i => i.InventoryMovements)
            .HasForeignKey(m => m.InventoryId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<InventoryMovement>()
            .HasOne(m => m.Batch).WithMany(x => x.Movements)
            .HasForeignKey(m => m.InvBatchId).OnDelete(DeleteBehavior.SetNull);
        b.Entity<InventoryMovement>()
            .HasOne(m => m.User).WithMany()
            .HasForeignKey(m => m.UserId).OnDelete(DeleteBehavior.SetNull);

        // ---- Supplier returns: purchase 1→N purchase_returns 1→N purchase_return_items ----
        b.Entity<PurchaseReturn>()
            .HasOne(r => r.Purchase).WithMany(p => p.Returns)
            .HasForeignKey(r => r.PurchaseId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<PurchaseReturn>()
            .HasOne(r => r.Supplier).WithMany(s => s.PurchaseReturns)
            .HasForeignKey(r => r.SupplierId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<PurchaseReturn>()
            .HasOne(r => r.Restaurant).WithMany(x => x.PurchaseReturns)
            .HasForeignKey(r => r.RestaurantId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<PurchaseReturn>()
            .HasOne(r => r.User).WithMany()
            .HasForeignKey(r => r.UserId).OnDelete(DeleteBehavior.Restrict);

        b.Entity<PurchaseReturnItem>()
            .HasOne(i => i.Return).WithMany(r => r.Items)
            .HasForeignKey(i => i.ReturnId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<PurchaseReturnItem>()
            .HasOne(i => i.PurchaseItem).WithMany(pi => pi.ReturnItems)
            .HasForeignKey(i => i.PurchaseItemId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<PurchaseReturnItem>()
            .HasOne(i => i.Inventory).WithMany(x => x.ReturnItems)
            .HasForeignKey(i => i.InventoryId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<PurchaseReturnItem>()
            .HasOne(i => i.Batch).WithMany(b => b.ReturnItems)
            .HasForeignKey(i => i.InvBatchId).OnDelete(DeleteBehavior.SetNull);
        b.Entity<PurchaseReturnItem>()
            .HasOne(i => i.Restaurant).WithMany()
            .HasForeignKey(i => i.RestaurantId).OnDelete(DeleteBehavior.Restrict);
    }
}
