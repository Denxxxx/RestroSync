using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using RestroSync.Models;

namespace RestroSync.Data;

/// <summary>
/// EF Core database context for the RestroSync MySQL (Laragon) database.
/// </summary>
public class AppDbContext : IdentityDbContext<ApplicationUser, IdentityRole<int>, int>
{
    public AppDbContext(DbContextOptions<AppDbContext> options)
        : base(options)
    {
    }

    public DbSet<Category> Categories => Set<Category>();
    public DbSet<MenuItem> MenuItems => Set<MenuItem>();
    public DbSet<Inventory> InventoryItems => Set<Inventory>();
    public DbSet<InventoryBatch> InventoryBatches => Set<InventoryBatch>();
    public DbSet<MenuIngredient> MenuIngredients => Set<MenuIngredient>();
    public DbSet<Supplier> Suppliers => Set<Supplier>();
    public DbSet<Purchase> Purchases => Set<Purchase>();
    public DbSet<PurchaseItem> PurchaseItems => Set<PurchaseItem>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        // Drop the unused ASP.NET Core Identity columns (no phone/2FA, no username —
        // email is the login identifier and lookups are done on Email directly).
        modelBuilder.Entity<ApplicationUser>(entity =>
        {
            entity.Ignore(u => u.PhoneNumber);
            entity.Ignore(u => u.PhoneNumberConfirmed);
            entity.Ignore(u => u.TwoFactorEnabled);
            entity.Ignore(u => u.UserName);
            entity.Ignore(u => u.NormalizedUserName);
            entity.Ignore(u => u.NormalizedEmail);
        });

        // ---- Table names (match the ERD) ----
        modelBuilder.Entity<Category>().ToTable("categories");
        modelBuilder.Entity<MenuItem>().ToTable("menu_items");
        modelBuilder.Entity<Inventory>().ToTable("inventory");
        modelBuilder.Entity<InventoryBatch>().ToTable("inventory_batches");
        modelBuilder.Entity<MenuIngredient>().ToTable("menu_ingredients");
        modelBuilder.Entity<Supplier>().ToTable("suppliers");
        modelBuilder.Entity<Purchase>().ToTable("purchases");
        modelBuilder.Entity<PurchaseItem>().ToTable("purchase_items");

        // ---- Explicit primary keys (property names differ from EF conventions) ----
        modelBuilder.Entity<InventoryBatch>().HasKey(b => b.InvBatchId);
        modelBuilder.Entity<MenuIngredient>().HasKey(mi => mi.MenuIngId);

        // ---- Column length limits ----
        modelBuilder.Entity<Category>(entity =>
        {
            entity.Property(c => c.CategoryName).HasMaxLength(100).IsRequired();
            entity.Property(c => c.Description).HasMaxLength(500);
        });

        modelBuilder.Entity<MenuItem>(entity =>
        {
            entity.Property(m => m.MenuName).HasMaxLength(150).IsRequired();
            entity.Property(m => m.Description).HasMaxLength(500);
            entity.Property(m => m.MenuImg).HasMaxLength(500);
            entity.Property(m => m.Status).HasMaxLength(20).IsRequired();
            // Money column — avoid default decimal(18,0) truncation.
            entity.Property(m => m.Price).HasPrecision(18, 2);
        });

        modelBuilder.Entity<Inventory>(entity =>
        {
            entity.Property(i => i.InventoryName).HasMaxLength(150).IsRequired();
            entity.Property(i => i.UnitType).HasMaxLength(20).IsRequired();
            entity.Property(i => i.Status).HasMaxLength(20).IsRequired();
        });

        modelBuilder.Entity<InventoryBatch>(entity =>
        {
            entity.Property(b => b.BatchNumber).HasMaxLength(50);
        });

        modelBuilder.Entity<Supplier>(entity =>
        {
            entity.Property(s => s.SupplierName).HasMaxLength(150).IsRequired();
            entity.Property(s => s.ContactPerson).HasMaxLength(150);
            entity.Property(s => s.PhoneNumber).HasMaxLength(50);
            entity.Property(s => s.Status).HasMaxLength(20).IsRequired();
        });

        modelBuilder.Entity<Purchase>(entity =>
        {
            entity.Property(p => p.PurchaseNumber).HasMaxLength(50).IsRequired();
            entity.Property(p => p.Status).HasMaxLength(20).IsRequired();
            entity.Property(p => p.TotalAmount).HasPrecision(18, 2);
        });

        modelBuilder.Entity<PurchaseItem>(entity =>
        {
            entity.Property(pi => pi.UnitCost).HasPrecision(18, 2);
            entity.Property(pi => pi.Subtotal).HasPrecision(18, 2);
        });

        // ---- Relationships (per the ERD) ----
        // categories 1→N menu_items
        modelBuilder.Entity<MenuItem>()
            .HasOne(m => m.Category)
            .WithMany(c => c.MenuItems)
            .HasForeignKey(m => m.CategoryId)
            .OnDelete(DeleteBehavior.Restrict);

        // inventory 1→N inventory_batches
        modelBuilder.Entity<InventoryBatch>()
            .HasOne(b => b.Inventory)
            .WithMany(i => i.Batches)
            .HasForeignKey(b => b.InventoryId)
            .OnDelete(DeleteBehavior.Cascade);

        // inventory 1→N menu_ingredients
        modelBuilder.Entity<MenuIngredient>()
            .HasOne(mi => mi.Inventory)
            .WithMany(i => i.MenuIngredients)
            .HasForeignKey(mi => mi.InventoryId)
            .OnDelete(DeleteBehavior.Cascade);

        // menu_items 1→N menu_ingredients
        modelBuilder.Entity<MenuIngredient>()
            .HasOne(mi => mi.MenuItem)
            .WithMany(m => m.Ingredients)
            .HasForeignKey(mi => mi.MenuItemId)
            .OnDelete(DeleteBehavior.Cascade);

        // suppliers 1→N purchases
        modelBuilder.Entity<Purchase>()
            .HasOne(p => p.Supplier)
            .WithMany(s => s.Purchases)
            .HasForeignKey(p => p.SupplierId)
            .OnDelete(DeleteBehavior.Restrict);

        // AspNetUsers 1→N purchases (created by the signed-in admin)
        modelBuilder.Entity<Purchase>()
            .HasOne(p => p.User)
            .WithMany()
            .HasForeignKey(p => p.UserId)
            .OnDelete(DeleteBehavior.Restrict);

        // purchases 1→N purchase_items
        modelBuilder.Entity<PurchaseItem>()
            .HasOne(pi => pi.Purchase)
            .WithMany(p => p.Items)
            .HasForeignKey(pi => pi.PurchaseId)
            .OnDelete(DeleteBehavior.Cascade);

        // inventory 1→N purchase_items
        modelBuilder.Entity<PurchaseItem>()
            .HasOne(pi => pi.Inventory)
            .WithMany(i => i.PurchaseItems)
            .HasForeignKey(pi => pi.InventoryId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
