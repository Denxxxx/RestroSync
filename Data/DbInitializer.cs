using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using RestroSync.Models;

namespace RestroSync.Data;

/// <summary>
/// Seeds the default Admin role and the initial admin account.
/// </summary>
public static class DbInitializer
{
    public const string AdminRole = "Admin";
    public const string ManagerRole = "Manager";
    public const string CashierRole = "Cashier";
    public const string InventoryStaffRole = "Inventory Staff";

    /// <summary>Roles seeded on startup. Add more names here as needed.</summary>
    public static readonly string[] Roles = { AdminRole, ManagerRole, CashierRole, InventoryStaffRole };

    // Default admin credentials — change the password after first login!
    public const string DefaultAdminEmail = "dens@restrosync.com";
    public const string DefaultAdminPassword = "admin123";

    // Default manager credentials — change the password after first login!
    public const string DefaultManagerEmail = "manager@restrosync.com";
    public const string DefaultManagerPassword = "manager123";

    // Previous seed account removed so exactly one admin exists.
    private const string LegacyAdminEmail = "admin@restrosync.com";

    public static async Task InitializeAsync(IServiceProvider services)
    {
        var roleManager = services.GetRequiredService<RoleManager<IdentityRole<int>>>();
        var userManager = services.GetRequiredService<UserManager<ApplicationUser>>();

        // Ensure all roles exist (Admin, Cashier, Inventory Staff, ...).
        foreach (var roleName in Roles)
        {
            if (!await roleManager.RoleExistsAsync(roleName))
            {
                await roleManager.CreateAsync(new IdentityRole<int>(roleName));
            }
        }

        // Remove the legacy seed account so there is exactly one admin.
        var legacy = await FindByEmailAsync(userManager, LegacyAdminEmail);
        if (legacy is not null)
        {
            await userManager.DeleteAsync(legacy);
        }

        // Seed the default admin account (only if it doesn't already exist).
        var admin = await FindByEmailAsync(userManager, DefaultAdminEmail);
        if (admin is null)
        {
            admin = new ApplicationUser
            {
                UserName = DefaultAdminEmail,
                Email = DefaultAdminEmail,
                EmailConfirmed = true,
                FullName = "Restaurant Admin",
                IsActive = true
            };

            var result = await userManager.CreateAsync(admin, DefaultAdminPassword);
            if (result.Succeeded)
            {
                await userManager.AddToRoleAsync(admin, AdminRole);
            }
        }

        // Seed the default manager account (only if it doesn't already exist).
        var manager = await FindByEmailAsync(userManager, DefaultManagerEmail);
        if (manager is null)
        {
            manager = new ApplicationUser
            {
                UserName = DefaultManagerEmail,
                Email = DefaultManagerEmail,
                EmailConfirmed = true,
                FullName = "Restaurant Manager",
                IsActive = true
            };

            var result = await userManager.CreateAsync(manager, DefaultManagerPassword);
            if (result.Succeeded)
            {
                await userManager.AddToRoleAsync(manager, ManagerRole);
            }
        }

        // Seed the business tables (categories, inventory, suppliers, menu, POs).
        var db = services.GetRequiredService<AppDbContext>();
        await SeedBusinessDataAsync(db, admin.Id);
    }

    /// <summary>
    /// Seeds initial business data so the Menu / Inventory / Suppliers / Purchasing
    /// pages are populated. Idempotent — only runs when the categories table is empty.
    /// The users table is NOT touched here.
    /// </summary>
    private static async Task SeedBusinessDataAsync(AppDbContext db, int adminUserId)
    {
        if (await db.Categories.AnyAsync())
        {
            return;
        }

        var today = DateTime.Today;

        // ---- Categories ----
        var categories = new Dictionary<string, Category>();
        foreach (var name in new[] { "Pizza", "Salad", "Pasta", "Burger", "Beverage", "Dessert" })
        {
            var cat = new Category { CategoryName = name };
            db.Categories.Add(cat);
            categories[name] = cat;
        }

        // ---- Inventory + initial batches ----
        // (name, unit, reorder, initial stock, expiration offset days or null)
        var inventorySeed = new (string Name, string Unit, int Reorder, int Stock, int? ExpInDays)[]
        {
            ("Pizza Dough", "pc", 10, 24, 2),
            ("Mozzarella", "g", 1000, 3200, 7),
            ("Tomato Sauce", "ml", 500, 1200, 80),
            ("Pepperoni", "g", 300, 500, 3),
            ("Romaine Lettuce", "g", 400, 800, 1),
            ("Caesar Dressing", "ml", 150, 300, 18),
            ("Parmesan", "g", 200, 150, 14),
            ("Grilled Chicken", "g", 500, 0, -2),
            ("Spaghetti", "g", 2000, 5000, 170),
            ("Egg Yolk", "pc", 30, 60, 4),
            ("Pancetta", "g", 100, 250, 5),
            ("Beef Patty", "pc", 20, 40, 6),
            ("Burger Bun", "pc", 25, 35, 1),
            ("Cheddar", "g", 150, 400, 10),
            ("Tomato", "pc", 30, 0, -1),
            ("Espresso", "ml", 800, 1500, 28),
            ("Milk", "ml", 4000, 8000, 2),
            ("Ice", "g", 2000, 5000, null),
            ("Chocolate Sponge", "pc", 8, 12, 1),
            ("Chocolate Glaze", "ml", 60, 120, 44),
        };

        var inventoryByName = new Dictionary<string, Inventory>();
        var batchSeq = 1;
        foreach (var (name, unit, reorder, stock, expInDays) in inventorySeed)
        {
            var inv = new Inventory
            {
                InventoryName = name,
                UnitType = unit,
                ReorderLvl = reorder,
                Status = "Active",
                CreatedAt = DateTime.UtcNow,
                UpdatedAt = DateTime.UtcNow
            };
            db.InventoryItems.Add(inv);
            inventoryByName[name] = inv;

            if (stock > 0 || expInDays.HasValue)
            {
                db.InventoryBatches.Add(new InventoryBatch
                {
                    Inventory = inv,
                    BatchNumber = $"B-{batchSeq++:D3}",
                    QtyReceived = stock,
                    QtyRemaining = stock,
                    ExpDate = expInDays.HasValue ? today.AddDays(expInDays.Value) : null,
                    CreatedAt = DateTime.UtcNow
                });
            }
        }

        // ---- Suppliers ----
        // (name, contact, phone, status)
        var supplierSeed = new (string Name, string Contact, string Phone, string Status)[]
        {
            ("Green Valley Farms", "Maria Santos", "+639171234501", "Active"),
            ("Fresh Daily Dairy", "Tom Becker", "+639181234502", "Active"),
            ("Metro Meat Co.", "Juan Dela Cruz", "+639191234503", "On hold"),
            ("Golden Grain Distributors", "Anna Reyes", "+639201234504", "Active"),
            ("Mountain Bakery", "Chris Miller", "+639211234505", "Active"),
            ("Brew & Bean Supply", "Sara Lim", "+639221234506", "Active"),
            ("Coastal Condiments", "Alex Wong", "+639231234507", "On hold"),
        };

        var suppliersByName = new Dictionary<string, Supplier>();
        foreach (var (name, contact, phone, status) in supplierSeed)
        {
            var sup = new Supplier
            {
                SupplierName = name,
                ContactPerson = contact,
                PhoneNumber = phone,
                Status = status,
                CreatedAt = DateTime.UtcNow,
                UpdatedAt = DateTime.UtcNow
            };
            db.Suppliers.Add(sup);
            suppliersByName[name] = sup;
        }

        // ---- Menu items + ingredients ----
        // (name, category, price, prep minutes, available, (ingredient, qty)[])
        var menuSeed = new (string Name, string Category, decimal Price, int Prep, bool Available, (string Ing, int Qty)[] Ingredients)[]
        {
            ("Margherita Pizza", "Pizza", 12.50m, 20, true, new[] { ("Pizza Dough", 1), ("Mozzarella", 150), ("Tomato Sauce", 100) }),
            ("Pepperoni Pizza", "Pizza", 14.00m, 22, true, new[] { ("Pizza Dough", 1), ("Mozzarella", 150), ("Pepperoni", 80) }),
            ("Caesar Salad", "Salad", 9.50m, 12, true, new[] { ("Romaine Lettuce", 200), ("Caesar Dressing", 40), ("Parmesan", 20), ("Grilled Chicken", 120) }),
            ("Spaghetti Carbonara", "Pasta", 13.00m, 18, true, new[] { ("Spaghetti", 200), ("Egg Yolk", 2), ("Pancetta", 80), ("Parmesan", 30) }),
            ("Beef Burger", "Burger", 11.00m, 15, true, new[] { ("Beef Patty", 1), ("Burger Bun", 1), ("Cheddar", 30), ("Tomato", 2) }),
            ("Iced Latte", "Beverage", 4.50m, 5, true, new[] { ("Espresso", 60), ("Milk", 200), ("Ice", 100) }),
            ("Chocolate Cake", "Dessert", 6.00m, 10, false, new[] { ("Chocolate Sponge", 1), ("Chocolate Glaze", 30) }),
            ("Margherita Calzone", "Pizza", 11.50m, 24, true, new[] { ("Pizza Dough", 1), ("Mozzarella", 120), ("Tomato Sauce", 80) }),
        };

        foreach (var (name, catName, price, prep, available, ingredients) in menuSeed)
        {
            var item = new MenuItem
            {
                Category = categories[catName],
                MenuName = name,
                Price = price,
                PreparationTime = prep,
                IsAvailable = available,
                Status = "Active",
                Description = null,
                CreatedAt = DateTime.UtcNow,
                UpdatedAt = DateTime.UtcNow
            };
            db.MenuItems.Add(item);

            foreach (var (ing, qty) in ingredients)
            {
                db.MenuIngredients.Add(new MenuIngredient
                {
                    MenuItem = item,
                    Inventory = inventoryByName[ing],
                    QtyReq = qty
                });
            }
        }

        // ---- Sample purchase orders ----
        // (number, supplier, date offset, status, (inventory item, qty, unit cost)[])
        var poSeed = new (string Number, string Supplier, int DaysAgo, string Status, (string Item, int Qty, decimal Cost)[] Items)[]
        {
            ("PO-1041", "Coastal Condiments", 6, "Cancelled", new[] { ("Caesar Dressing", 100, 0.05m) }),
            ("PO-1042", "Green Valley Farms", 4, "Pending", new[] { ("Romaine Lettuce", 400, 0.02m), ("Tomato", 30, 0.45m) }),
            ("PO-1043", "Metro Meat Co.", 3, "Pending", new[] { ("Beef Patty", 20, 1.80m), ("Grilled Chicken", 500, 0.05m) }),
            ("PO-1044", "Fresh Daily Dairy", 2, "Draft", new[] { ("Mozzarella", 2000, 0.011m), ("Milk", 4000, 0.0018m) }),
        };

        foreach (var (number, supplier, daysAgo, status, items) in poSeed)
        {
            var po = new Purchase
            {
                UserId = adminUserId,
                Supplier = suppliersByName[supplier],
                PurchaseNumber = number,
                Status = status,
                PurchaseDate = DateTime.UtcNow.AddDays(-daysAgo),
                TotalAmount = items.Sum(i => i.Qty * i.Cost)
            };
            db.Purchases.Add(po);

            foreach (var (item, qty, cost) in items)
            {
                db.PurchaseItems.Add(new PurchaseItem
                {
                    Purchase = po,
                    Inventory = inventoryByName[item],
                    Qty = qty,
                    UnitCost = cost,
                    Subtotal = qty * cost
                });
            }
        }

        await db.SaveChangesAsync();
    }

    /// <summary>Finds a user by email (case-insensitive) without the removed NormalizedEmail column.</summary>
    private static Task<ApplicationUser?> FindByEmailAsync(UserManager<ApplicationUser> userManager, string email) =>
        userManager.Users.FirstOrDefaultAsync(u => u.Email != null && u.Email.ToLower() == email.ToLower());
}
