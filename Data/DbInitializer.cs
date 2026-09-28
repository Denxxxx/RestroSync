using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using RestroSync.Models;
using RestroSync.Services;

namespace RestroSync.Data;

/// <summary>
/// Seeds the SaaS platform administrator (the account lives in <c>users</c> and is marked as a
/// platform admin by a <c>platform_admins</c> row) plus a demo tenant (organisation + branches +
/// staff + business data). Roles are NOT stored as ASP.NET Identity roles — they are derived from
/// organization_members / restaurant_members memberships and the platform_admins marker by
/// <see cref="MembershipClaimsTransformer"/>, matching the tenant ERD.
/// </summary>
public static class DbInitializer
{
    // ---- Membership roles (organization_members.role / restaurant_members.role) ----
    public const string OwnerRole = AuthRoles.Owner;                // organisation member role
    public const string ManagerRole = AuthRoles.Manager;            // restaurant member role
    public const string CashierRole = AuthRoles.Cashier;
    public const string KitchenStaffRole = AuthRoles.KitchenStaff;
    public const string InventoryStaffRole = AuthRoles.InventoryStaff;

    // ---- Platform admin ----
    public const string PlatformAdminEmail = "dens@restrosync.com";
    public const string PlatformAdminPassword = "admin123";

    // ---- Default tenant ("Testing Account") credentials ----
    /// <summary>One shared password for every seeded tenant account (change after first login).</summary>
    public const string TenantPassword = "password123";

    public const string DefaultTenantOrgName = "Testing Account";
    public const string DefaultTenantSlug = "testing-account";
    public const string DefaultBranchName = "Test Resto";
    public const string SecondaryBranchName = "Test Resto2";

    // Accounts that are seeded on every fresh database (platform admin + the default tenant).
    public const string TenantOwnerEmail = "test.account@gmail.com";
    public const string TenantManagerEmail = "jake.test@gmail.com";
    public const string TenantCashierEmail = "tim.test@gmail.com";
    public const string TenantKitchenEmail = "leo.test@gmail.com";
    public const string TenantStockEmail = "aizen.test@gmail.com";
    public const string TenantCashierTwoEmail = "test.staff@example.com";

    /// <summary>
    /// Seeds the platform admin account and the billing plan catalogue, then (when
    /// <paramref name="seedDemoTenant"/> is true) the default tenant: the "Testing Account"
    /// organisation with its default user accounts (owner + one account per staff role) and the
    /// full branch-1 business seed. Set <c>Demo:SeedDemoTenant</c> to false for an admin-only
    /// database with no tenant data at all.
    /// </summary>
    public static async Task InitializeAsync(IServiceProvider services, bool seedDemoTenant = true)
    {
        var userManager = services.GetRequiredService<UserManager<ApplicationUser>>();
        var db = services.GetRequiredService<AppDbContext>();
        var logger = services.GetService<ILoggerFactory>()?.CreateLogger("RestroSync.Data.DbInitializer");

        // Seed the RestroSync platform admin: the account lives in `users` (like every other
        // user) and platform_admins simply marks that user as the platform admin.
        var adminCreated = await SeedPlatformAdminAsync(db, userManager);
        if (adminCreated)
        {
            logger?.LogInformation("Seeded platform admin account {Email}.", PlatformAdminEmail);
        }

        // The billing catalogue (subscription_plans + subscription_prices) is CORE SaaS data:
        // registration, checkout, the PaymentSuccess page and the Stripe webhook all look up a
        // price from these tables before recording a subscription/invoice/payment. Seed it
        // regardless of whether the demo tenant is enabled (demo only adds sample data on top).
        var plansSeeded = await EnsurePlanCatalogueAsync(db);
        if (plansSeeded)
        {
            logger?.LogInformation("Seeded plan catalogue ({Count} plans) from Services/Plans.cs.", Plans.All.Length);
        }

        // Seed the default tenant (accounts, branches, memberships, billing history, business data).
        if (seedDemoTenant)
        {
            await SeedDefaultTenantAsync(db, userManager);
        }

        logger?.LogInformation(
            "Startup seeding complete — platform admin created: {AdminCreated}, plan catalogue seeded: {PlansSeeded}, default tenant: {DefaultTenant}.",
            adminCreated, plansSeeded, seedDemoTenant);
    }

    /// <summary>
    /// Creates the platform admin account in the `users` table and links it from platform_admins
    /// (role separation: the PlatformAdmin role is granted to that user via the platform_admins
    /// marker, not stored as an Identity role).
    /// </summary>
    private static async Task<bool> SeedPlatformAdminAsync(AppDbContext db, UserManager<ApplicationUser> userManager)
    {
        var existedAlready = await FindByEmailAsync(userManager, PlatformAdminEmail) is not null;

        var admin = await EnsureUserAsync(userManager, PlatformAdminEmail, PlatformAdminPassword,
            "RestroSync", "Admin");

        if (!await db.PlatformAdmins.AnyAsync(p => p.UserId == admin.Id))
        {
            db.PlatformAdmins.Add(new PlatformAdmin { UserId = admin.Id, CreatedAt = DateTime.UtcNow });
            await db.SaveChangesAsync();
        }

        return !existedAlready;
    }

    /// <summary>Creates a tenant user when missing, or renames/updates an existing one. Roles are handled by memberships.</summary>
    private static async Task<ApplicationUser> EnsureUserAsync(
        UserManager<ApplicationUser> userManager,
        string email, string password, string firstName, string lastName)
    {
        var user = await FindByEmailAsync(userManager, email);
        if (user is null)
        {
            user = new ApplicationUser
            {
                UserName = email,
                Email = email,
                EmailConfirmed = true,
                FirstName = firstName,
                LastName = lastName,
                IsActive = true,
                CreatedAt = DateTime.UtcNow,
                UpdatedAt = DateTime.UtcNow
            };
            var result = await userManager.CreateAsync(user, password);
            if (!result.Succeeded)
            {
                throw new InvalidOperationException(
                    $"Could not seed user {email}: {string.Join("; ", result.Errors.Select(e => e.Description))}");
            }
        }
        else
        {
            user.FirstName = firstName;
            user.LastName = lastName;
            user.EmailConfirmed = true;
            user.IsActive = true;
            user.UpdatedAt = DateTime.UtcNow;
            await userManager.UpdateAsync(user);
        }

        return user;
    }

    /// <summary>
    /// Seeds the default organisation ("Testing Account") with its branches, the default user
    /// accounts (owner + one account per staff role, all on branch 1), the billing history and the
    /// branch-1 business data.
    /// </summary>
    private static async Task SeedDefaultTenantAsync(AppDbContext db, UserManager<ApplicationUser> userManager)
    {
        // Default organisation (idempotent on slug).
        var org = await db.Organizations.FirstOrDefaultAsync(o => o.Slug == DefaultTenantSlug);
        if (org is null)
        {
            org = new Organization
            {
                OrgName = DefaultTenantOrgName,
                Slug = DefaultTenantSlug,
                Status = "Active",
                Plan = "Scale",
                BillingCycle = "Annual",
                SubscriptionStatus = "active",
                StripeCustomerId = "cus_testing_account",
                StripeSubscriptionId = "sub_testing_account",
                BranchLimit = 25,
                SeatLimit = 100,
                ActivatedAt = DateTime.UtcNow.AddDays(-30),
                CurrentPeriodEnd = DateTime.UtcNow.AddDays(335),
                CreatedAt = DateTime.UtcNow.AddDays(-30)
            };
            db.Organizations.Add(org);
            await db.SaveChangesAsync();
        }

        // Default owner account + organisation membership.
        var owner = await EnsureUserAsync(userManager, TenantOwnerEmail, TenantPassword,
            "Testing", "Account");
        if (!await db.OrganizationMembers.AnyAsync(m => m.OrgId == org.OrgId && m.UserId == owner.Id))
        {
            db.OrganizationMembers.Add(new OrganizationMember { OrgId = org.OrgId, UserId = owner.Id, Role = OwnerRole });
        }
        await db.SaveChangesAsync();

        // Branch 1 — main branch with the full business seed.
        var branch1 = await EnsureRestaurantAsync(db, org.OrgId, DefaultBranchName,
            "123 Rizal Avenue, Makati City", "Active");
        var branch2 = await EnsureRestaurantAsync(db, org.OrgId, SecondaryBranchName,
            "Level 2, SM North EDSA, Quezon City", "Active");

        // Default staff — one account per role, member of branch 1.
        var manager = await EnsureUserAsync(userManager, TenantManagerEmail, TenantPassword,
            "Jake", "Test");
        var cashier = await EnsureUserAsync(userManager, TenantCashierEmail, TenantPassword,
            "Tim", "Test");
        var kitchen = await EnsureUserAsync(userManager, TenantKitchenEmail, TenantPassword,
            "Leo", "Test");
        var stock = await EnsureUserAsync(userManager, TenantStockEmail, TenantPassword,
            "Aizen", "Test");
        var cashierTwo = await EnsureUserAsync(userManager, TenantCashierTwoEmail, TenantPassword,
            "Test", "Staff");

        await EnsureRestaurantMemberAsync(db, branch1.RestaurantId, manager.Id, ManagerRole);
        await EnsureRestaurantMemberAsync(db, branch1.RestaurantId, cashier.Id, CashierRole);
        await EnsureRestaurantMemberAsync(db, branch1.RestaurantId, kitchen.Id, KitchenStaffRole);
        await EnsureRestaurantMemberAsync(db, branch1.RestaurantId, stock.Id, InventoryStaffRole);
        await EnsureRestaurantMemberAsync(db, branch1.RestaurantId, cashierTwo.Id, CashierRole);
        await db.SaveChangesAsync();

        // Billing history so the Owner/Admin billing pages are populated.
        await SeedSubscriptionAsync(db, org, branch1, branch2);

        // Business data for branch 1 (categories are global/shared).
        await SeedBusinessDataAsync(db, branch1.RestaurantId, cashier.Id, manager.Id);

        // The organisation's customer book (CRM). Runs on its own guard so it also fills in a
        // database whose business seed is already in place.
        await SeedCustomersAsync(db, org.OrgId, new[] { branch1, branch2 });

        // The loyalty ledger for those customers, awarded from the seeded bills the same way the till
        // awards them — so a fresh database does not show history with an empty points card.
        await SeedLoyaltyAsync(db, org.OrgId, new[] { branch1.RestaurantId, branch2.RestaurantId });
    }

    /// <summary>
    /// Demo CRM detail for the seeded guests — tags, notes, marketing consent, birthdays and a
    /// cancelled relationship. Days are offsets from "now" so the lapsed/new segments stay
    /// meaningful however long after seeding the app is started.
    /// </summary>
    private static readonly (string First, string Last, string? Email, string? Tags, string? Notes,
        bool OptIn, int BirthdayIn, int FirstSeenIn, int LastSeenIn, string Status)[] CustomerSeeds =
    {
        ("Alex", "Reyes", "alex.reyes@example.com", "regular",
            "Books the big table for family dinners — call a day ahead.", true, -14_600, -210, -3, "Active"),
        ("Maria", "Santos", "maria.santos@example.com", "vip, regular",
            "Party of 6 every payday. Give her the corner table.", true, -14_900, -400, -1, "Active"),
        ("Jose", "Rizal", "jose.rizal@example.com", "regular",
            "Quiet table please. Always orders the Bulalo.", true, -15_200, -180, -7, "Active"),
        ("Andres", "Bonifacio", null, null,
            "Asks for the senior discount.", false, -21_000, -300, -21, "Active"),
        ("Gabriela", "Silang", null, "no-show risk",
            "No-showed once — confirm the booking by text the day before.", false, -13_100, -120, -14, "Active"),
        ("Juan", "Cruz", null, null, null, false, -16_400, -90, -5, "Active"),
        ("Aling", "Nena", "nena@example.com", "regular",
            "Runs the sari-sari store next door — lunch set every day.", true, -18_300, -500, -2, "Active"),
        ("Ramon", "Cruz", "ramon.cruz@example.com", "vip",
            "Take-away every Friday. Likes extra rice.", true, -15_700, -260, -4, "Active"),
        ("Liza", "Mercado", "liza.mercado@example.com", "delivery",
            "Delivers to 12 Mabini St — call when the rider is outside.", true, -14_100, -150, -6, "Active"),
        ("Emilio", "Aguinaldo", null, null,
            "Blocked after a chargeback — lift the block before taking another order.",
            false, -20_500, -420, -45, "Blocked")
    };

    /// <summary>
    /// The organisation's customer book (CRM). Bookings are linked by phone number and named till
    /// orders by name; the seeded guests then receive realistic tags, notes and consent, and one
    /// blocked customer exists so the block flow is visible on a fresh database.
    ///
    /// Idempotent: a customer is only created when they are not on file, and existing rows are only
    /// completed where a value is still blank — the team's edits are never overwritten and links are
    /// only filled in where they are still empty.
    /// </summary>
    private static async Task SeedCustomersAsync(AppDbContext db, int orgId, IReadOnlyList<Restaurant> branches)
    {
        var now = DateTime.UtcNow;
        var branchIds = branches.Select(b => b.RestaurantId).ToList();
        var mainBranchId = branchIds.Count > 0 ? branchIds[0] : (int?)null;

        // 1. Guests who booked — the mobile number is the identity key.
        foreach (var booking in await db.Reservations.Where(r => branchIds.Contains(r.RestaurantId)).ToListAsync())
        {
            var phone = ContactPolicy.NormalizePhone(booking.GuestPhone);
            if (phone is null)
            {
                continue;
            }

            var customer = await EnsureCustomerAsync(db, orgId, booking.GuestName, phone, booking.RestaurantId);
            booking.CustomerId ??= customer.CustomerId;
        }

        // 2. Named till orders — linked by name, because a walk-in leaves no number behind.
        foreach (var order in await db.Orders
            .Where(o => o.CustomerName != null && o.CustomerName != "").ToListAsync())
        {
            var customer = await EnsureCustomerAsync(db, orgId, order.CustomerName!, null, order.RestaurantId);
            order.CustomerId ??= customer.CustomerId;
        }

        // 3. CRM detail for the seeded guests (plus the blocked one).
        foreach (var seed in CustomerSeeds)
        {
            var customer = await db.Customers.FirstOrDefaultAsync(c => c.OrgId == orgId
                && c.FirstName == seed.First && c.LastName == seed.Last);

            if (customer is null)
            {
                var email = seed.Email is not null
                    && !await db.Customers.AnyAsync(c => c.OrgId == orgId && c.Email == seed.Email)
                    ? seed.Email
                    : null;

                customer = new Customer
                {
                    OrgId = orgId,
                    FirstName = seed.First,
                    LastName = seed.Last,
                    Email = email,
                    Tags = seed.Tags,
                    Notes = seed.Notes,
                    MarketingOptIn = seed.OptIn,
                    Birthday = now.AddDays(seed.BirthdayIn).Date,
                    HomeRestaurantId = mainBranchId,
                    Status = seed.Status,
                    FirstSeenAt = now.AddDays(seed.FirstSeenIn),
                    LastSeenAt = now.AddDays(seed.LastSeenIn),
                    CreatedAt = now.AddDays(seed.FirstSeenIn)
                };
                db.Customers.Add(customer);
                continue;
            }

            // Existing record: complete the blanks, never overwrite.
            if (customer.Email is null && seed.Email is not null
                && !await db.Customers.AnyAsync(c => c.OrgId == orgId && c.Email == seed.Email))
            {
                customer.Email = seed.Email;
            }

            customer.Tags ??= seed.Tags;
            customer.Notes ??= seed.Notes;
            customer.Birthday ??= now.AddDays(seed.BirthdayIn).Date;
            customer.HomeRestaurantId ??= mainBranchId;
            customer.MarketingOptIn |= seed.OptIn;
        }

        await db.SaveChangesAsync();

        // 4. Truthful "first seen / last seen" taken from the rows that actually point at each customer.
        var spans = await CustomerSpansAsync(db);
        foreach (var customer in await db.Customers.Where(c => c.OrgId == orgId).ToListAsync())
        {
            if (!spans.TryGetValue(customer.CustomerId, out var span))
            {
                continue;
            }

            if (customer.FirstSeenAt is null || customer.FirstSeenAt > span.First)
            {
                customer.FirstSeenAt = span.First;
            }

            if (customer.LastSeenAt is null || customer.LastSeenAt < span.Last)
            {
                customer.LastSeenAt = span.Last;
            }
        }

        await db.SaveChangesAsync();
    }

    /// <summary>
    /// Seeds the loyalty ledger for the seeded tenant: every SETTLED bill that has a customer on it
    /// earns its points exactly as the till would have awarded them (same policy, same net-spend base).
    /// Runs on its own guard and never touches an existing ledger.
    /// </summary>
    private static async Task SeedLoyaltyAsync(AppDbContext db, int orgId, IReadOnlyList<int> branchIds)
    {
        if (await db.LoyaltyEntries.AnyAsync(e => e.OrgId == orgId))
        {
            return;
        }

        var settled = await db.Orders
            .Where(o => branchIds.Contains(o.RestaurantId)
                        && o.CustomerId != null
                        && (o.Status == "Paid" || o.Status == "Completed"))
            .ToListAsync();

        foreach (var order in settled)
        {
            var netSpend = Math.Max(0m, Math.Round(order.Subtotal - order.Discount, 2));
            var earned = LoyaltyPolicy.PointsFor(netSpend);
            if (earned <= 0)
            {
                continue;
            }

            db.LoyaltyEntries.Add(new LoyaltyEntry
            {
                OrgId = orgId,
                CustomerId = order.CustomerId!.Value,
                RestaurantId = order.RestaurantId,
                OrderId = order.OrderId,
                EntryType = "EARN",
                Points = earned,
                NetSpend = netSpend,
                Reason = order.OrderNumber,
                CreatedAt = order.PaidAt ?? order.CreatedAt
            });
        }

        await db.SaveChangesAsync();
    }

    /// <summary>
    /// Finds the customer that owns <paramref name="phone"/> (or, for a numberless walk-in, the
    /// matching name) and creates the record when neither exists yet.
    /// </summary>
    private static async Task<Customer> EnsureCustomerAsync(AppDbContext db, int orgId, string name,
        string? phone, int? branchId)
    {
        var (first, last) = ContactPolicy.SplitName(name);

        var customer = phone is null
            ? null
            : await db.Customers.FirstOrDefaultAsync(c => c.OrgId == orgId && c.Phone == phone);

        customer ??= await db.Customers.FirstOrDefaultAsync(c => c.OrgId == orgId
            && c.FirstName == first && c.LastName == last);

        if (customer is not null)
        {
            customer.HomeRestaurantId ??= branchId;
            return customer;
        }

        var now = DateTime.UtcNow;
        customer = new Customer
        {
            OrgId = orgId,
            FirstName = first,
            LastName = last,
            Phone = phone,
            HomeRestaurantId = branchId,
            Status = "Active",
            FirstSeenAt = now,
            LastSeenAt = now,
            CreatedAt = now
        };
        db.Customers.Add(customer);
        await db.SaveChangesAsync(); // id first — the caller links rows to it straight away

        return customer;
    }

    /// <summary>The first and last activity (order placed or booking held) per customer.</summary>
    private static async Task<Dictionary<int, (DateTime First, DateTime Last)>> CustomerSpansAsync(AppDbContext db)
    {
        var spans = new Dictionary<int, (DateTime First, DateTime Last)>();

        foreach (var row in await db.Orders.Where(o => o.CustomerId != null)
            .GroupBy(o => o.CustomerId!.Value)
            .Select(g => new { Id = g.Key, First = g.Min(o => o.CreatedAt), Last = g.Max(o => o.CreatedAt) })
            .ToListAsync())
        {
            spans[row.Id] = (row.First, row.Last);
        }

        foreach (var row in await db.Reservations.Where(r => r.CustomerId != null)
            .GroupBy(r => r.CustomerId!.Value)
            .Select(g => new { Id = g.Key, First = g.Min(r => r.StartAt), Last = g.Max(r => r.StartAt) })
            .ToListAsync())
        {
            spans[row.Id] = spans.TryGetValue(row.Id, out var span)
                ? (row.First < span.First ? row.First : span.First, row.Last > span.Last ? row.Last : span.Last)
                : (row.First, row.Last);
        }

        return spans;
    }

    /// <summary>
    /// Records the organisation's billing history — subscription → covered branches → one paid
    /// invoice → one payment (the ERD chain). The plan catalogue is seeded by
    /// <see cref="EnsurePlanCatalogueAsync"/>, so this is a no-op when no active price exists.
    /// </summary>
    private static async Task SeedSubscriptionAsync(AppDbContext db, Organization org, params Restaurant[] branches)
    {
        if (await db.Subscriptions.AnyAsync(s => s.OrgId == org.OrgId))
        {
            return;
        }

        var price = await db.SubscriptionPrices.Include(p => p.Plan)
            .Where(p => p.Plan.PlanName == org.Plan
                        && p.BillingInterval == (org.BillingCycle == "Annual" ? "year" : "month")
                        && p.Status == "Active")
            .OrderByDescending(p => p.PriceId)
            .FirstOrDefaultAsync();
        if (price is null)
        {
            return;
        }

        var startedAt = DateTime.UtcNow.AddDays(-30);
        var sub = new Subscription
        {
            OrgId = org.OrgId,
            PriceId = price.PriceId,
            Status = "active",
            StripeCustomerId = org.StripeCustomerId,
            StripeSubscriptionId = org.StripeSubscriptionId,
            StartedAt = startedAt,
            CurrentPeriodStart = startedAt,
            CurrentPeriodEnd = org.CurrentPeriodEnd,
            CreatedAt = startedAt,
            UpdatedAt = startedAt
        };
        db.Subscriptions.Add(sub);
        await db.SaveChangesAsync();

        foreach (var b in branches)
        {
            db.SubscriptionRestaurants.Add(new SubscriptionRestaurant
            {
                SubscriptionId = sub.SubscriptionId,
                RestaurantId = b.RestaurantId,
                Status = "Active",
                StartedAt = startedAt
            });
        }

        var invoice = new Invoice
        {
            SubscriptionId = sub.SubscriptionId,
            InvoiceNumber = "INV-1001",
            BillingPeriod = $"{startedAt:MMM yyyy} · {org.BillingCycle}",
            Subtotal = price.Price,
            Discount = 0m,
            Tax = 0m,
            Total = price.Price,
            Status = "Paid",
            StripeInvoiceId = "in_testing_account",
            StripeChargeId = "ch_testing_account",
            CreatedAt = startedAt,
            PaidAt = startedAt
        };
        db.Invoices.Add(invoice);
        await db.SaveChangesAsync();

        db.Payments.Add(new Payment
        {
            InvoiceId = invoice.InvoiceId,
            Amount = invoice.Total,
            PaymentMethod = "Stripe",
            TransactionReference = "ch_testing_account",
            Status = "paid",
            PaidAt = startedAt,
            CreatedAt = startedAt
        });
        await db.SaveChangesAsync();
    }

    private static async Task<Restaurant> EnsureRestaurantAsync(
        AppDbContext db, int orgId, string name, string address, string status)
    {
        var restaurant = await db.Restaurants.FirstOrDefaultAsync(
            r => r.OrgId == orgId && r.RestaurantName == name);
        if (restaurant is null)
        {
            restaurant = new Restaurant
            {
                OrgId = orgId,
                RestaurantName = name,
                Address = address,
                Status = status,
                CreatedAt = DateTime.UtcNow,
                UpdatedAt = DateTime.UtcNow
            };
            db.Restaurants.Add(restaurant);
            await db.SaveChangesAsync();
        }
        return restaurant;
    }

    private static async Task EnsureRestaurantMemberAsync(AppDbContext db, int restaurantId, int userId, string role)
    {
        if (!await db.RestaurantMembers.AnyAsync(m => m.RestaurantId == restaurantId && m.UserId == userId))
        {
            db.RestaurantMembers.Add(new RestaurantMember
            {
                RestaurantId = restaurantId,
                UserId = userId,
                Role = role,
                CreatedAt = DateTime.UtcNow
            });
        }
    }

    /// <summary>
    /// Seeds a complete branch: global categories, inventory + suppliers, the whole purchasing
    /// workflow (every status from DRAFT to FULLY_RECEIVED — confirming a receiving is what creates
    /// the batches, the RECEIVING movements and the on-hand stock), the menu with its recipes,
    /// promotions, tables, reservations and an order history. Completed orders consume their
    /// ingredients FEFO so batch quantities and the movement ledger stay consistent.
    /// Idempotent — skips when the branch already has menu items.
    /// </summary>
    private static async Task SeedBusinessDataAsync(AppDbContext db, int restaurantId, int cashierUserId, int managerUserId)
    {
        if (await db.MenuItems.AnyAsync(m => m.RestaurantId == restaurantId))
        {
            return;
        }

        var nowUtc = DateTime.UtcNow;
        var today = nowUtc.Date;

        // ---- Categories (global/shared catalogue) ----
        var categoryNames = new[] { "Rice Meals", "Noodles & Soup", "Grilled & Fried", "Appetizers", "Desserts", "Drinks" };
        var categories = new Dictionary<string, Category>();
        foreach (var name in categoryNames)
        {
            var cat = await db.Categories.FirstOrDefaultAsync(c => c.CategoryName == name)
                      ?? new Category { CategoryName = name, CreatedAt = DateTime.UtcNow };
            if (cat.CategoryId == 0)
            {
                db.Categories.Add(cat);
            }
            categories[name] = cat;
        }
        await db.SaveChangesAsync();

        // ---- Inventory master (stock itself arrives through the purchase orders below) ----
        var inventorySeed = new (string Name, string Unit, int Reorder)[]
        {
            ("Chicken thigh", "g", 3000),
            ("Pork belly", "g", 2000),
            ("Beef shank", "g", 2000),
            ("Bangus (milkfish)", "g", 1500),
            ("Squid", "g", 1000),
            ("Pata (pork leg)", "g", 2000),   // never delivered — demonstrates an out-of-stock ingredient
            ("Rice", "g", 20000),
            ("Cooking oil", "ml", 4000),
            ("Garlic", "g", 500),
            ("Onion", "g", 1000),
            ("Tomato", "g", 1000),
            ("Kalamansi", "pc", 20),
            ("Pandesal", "pc", 20),
            ("Eggs", "pc", 30),
            ("Soy sauce", "ml", 2000),
            ("Vinegar", "ml", 2000),
            ("Coconut milk", "ml", 2000),
        };

        var inventoryByName = new Dictionary<string, Inventory>();
        foreach (var (name, unit, reorder) in inventorySeed)
        {
            var inv = new Inventory
            {
                RestaurantId = restaurantId,
                InventoryName = name,
                UnitType = unit,
                ReorderLvl = reorder,
                Status = "Active",
                CreatedAt = DateTime.UtcNow,
                UpdatedAt = DateTime.UtcNow
            };
            db.InventoryItems.Add(inv);
            inventoryByName[name] = inv;
        }
        await db.SaveChangesAsync();

        // ---- Suppliers (scoped to branch) ----
        var supplierSeed = new (string Name, string Contact, string Phone, string Status)[]
        {
            ("Metro Manila Meat Supply", "Ramon Bautista", "+639171200101", "Active"),
            ("Panay Rice Mill", "Nena Villanueva", "+639181200102", "Active"),
            ("Baguio Fresh Produce", "Maria Santos", "+639191200103", "Active"),
            ("Batangas Seafood Trading", "Juan Dela Cruz", "+639201200104", "Active"),
            ("San Miguel Foodservice", "Tom Becker", "+639211200105", "On hold"),
            ("Cebu Spice & Condiments", "Sara Lim", "+639221200106", "Inactive"),
        };

        var suppliersByName = new Dictionary<string, Supplier>();
        foreach (var (name, contact, phone, status) in supplierSeed)
        {
            var sup = new Supplier
            {
                RestaurantId = restaurantId,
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
        await db.SaveChangesAsync();

        // ---- Menu + recipes (the recipe drives POS availability and FEFO consumption) ----
        var menuSeed = new (string Name, string Category, decimal Price, int Prep, (string Ing, int Qty)[] Recipe)[]
        {
            ("Chicken Adobo", "Rice Meals", 199m, 25, new[] { ("Chicken thigh", 300), ("Soy sauce", 40), ("Vinegar", 30), ("Garlic", 15), ("Cooking oil", 20) }),
            ("Garlic Fried Rice", "Rice Meals", 45m, 8, new[] { ("Rice", 200), ("Garlic", 10), ("Cooking oil", 15) }),
            ("Pork Sinigang", "Noodles & Soup", 249m, 35, new[] { ("Pork belly", 250), ("Tomato", 80), ("Onion", 40), ("Kalamansi", 3) }),
            ("Sinigang na Bangus", "Noodles & Soup", 229m, 30, new[] { ("Bangus (milkfish)", 300), ("Tomato", 80), ("Onion", 40), ("Kalamansi", 3) }),
            ("Beef Bulalo", "Noodles & Soup", 329m, 45, new[] { ("Beef shank", 400), ("Onion", 40), ("Garlic", 10), ("Tomato", 60) }),
            ("Lechon Kawali", "Grilled & Fried", 289m, 30, new[] { ("Pork belly", 350), ("Garlic", 10), ("Cooking oil", 60) }),
            ("Adobong Pusit", "Grilled & Fried", 259m, 25, new[] { ("Squid", 250), ("Vinegar", 40), ("Soy sauce", 30), ("Garlic", 15), ("Cooking oil", 20) }),
            ("Crispy Pata", "Grilled & Fried", 399m, 40, new[] { ("Pata (pork leg)", 1200), ("Garlic", 20), ("Cooking oil", 80) }),
            ("Lumpiang Shanghai", "Appetizers", 129m, 20, new[] { ("Pork belly", 150), ("Onion", 20), ("Garlic", 10), ("Cooking oil", 50) }),
            ("Pandesal Basket", "Appetizers", 89m, 5, new[] { ("Pandesal", 4) }),
            ("Leche Flan", "Desserts", 99m, 15, new[] { ("Eggs", 3), ("Coconut milk", 100) }),
            ("Kalamansi Juice", "Drinks", 59m, 5, new[] { ("Kalamansi", 5) }),
        };

        var menuItems = new List<(MenuItem Item, (string Ing, int Qty)[] Recipe)>();
        var menuByName = new Dictionary<string, MenuItem>();
        foreach (var (name, catName, price, prep, recipe) in menuSeed)
        {
            var item = new MenuItem
            {
                RestaurantId = restaurantId,
                Category = categories[catName],
                MenuName = name,
                Price = price,
                PreparationTime = prep,
                IsAvailable = true,
                Status = "Active",
                Description = null,
                CreatedAt = DateTime.UtcNow,
                UpdatedAt = DateTime.UtcNow
            };
            db.MenuItems.Add(item);
            menuItems.Add((item, recipe));
            menuByName[name] = item;

            foreach (var (ing, qty) in recipe)
            {
                db.MenuIngredients.Add(new MenuIngredient
                {
                    RestaurantId = restaurantId,
                    MenuItem = item,
                    Inventory = inventoryByName[ing],
                    QtyReq = qty
                });
            }
        }
        await db.SaveChangesAsync(); // assign ids before referencing them in promotions/orders

        var recipes = new Dictionary<int, List<(int InventoryId, int QtyReq)>>();
        foreach (var (item, recipe) in menuItems)
        {
            recipes[item.MenuItemId] = recipe
                .Select(r => (InventoryId: inventoryByName[r.Ing].InventoryId, QtyReq: r.Qty))
                .ToList();
        }

        // ---- Promotions: one whole-menu offer, one targeted at a single dish, one retired ----
        var weekendSaver = new Promotion
        {
            RestaurantId = restaurantId,
            PromotionName = "Weekend Saver",
            Code = "WEEKEND10",
            Description = "10% off any bill of ₱500 or more.",
            DiscountType = "Percent",
            DiscountValue = 10m,
            MinOrderAmount = 500m,
            Status = "Active",
            CreatedAt = DateTime.UtcNow.AddDays(-25),
            UpdatedAt = DateTime.UtcNow.AddDays(-25)
        };

        var adoboWednesdays = new Promotion
        {
            RestaurantId = restaurantId,
            PromotionName = "Adobo Wednesdays",
            Code = "ADOBO15",
            Description = "15% off Chicken Adobo every Wednesday.",
            DiscountType = "Percent",
            DiscountValue = 15m,
            MinOrderAmount = 300m,
            MenuItemId = menuByName["Chicken Adobo"].MenuItemId,
            StartDate = today.AddDays(-30),
            EndDate = today.AddDays(120),
            Status = "Active",
            CreatedAt = DateTime.UtcNow.AddDays(-30),
            UpdatedAt = DateTime.UtcNow.AddDays(-30)
        };

        var christmasSpecial = new Promotion
        {
            RestaurantId = restaurantId,
            PromotionName = "Christmas Special",
            Code = "XMAS20",
            Description = "₱100 off a bill of ₱800 or more — retired.",
            DiscountType = "Fixed",
            DiscountValue = 100m,
            MinOrderAmount = 800m,
            StartDate = today.AddDays(-60),
            EndDate = today.AddDays(-10),
            Status = "Inactive",
            CreatedAt = DateTime.UtcNow.AddDays(-60),
            UpdatedAt = DateTime.UtcNow.AddDays(-10)
        };

        db.Promotions.AddRange(weekendSaver, adoboWednesdays, christmasSpecial);
        await db.SaveChangesAsync();

        // ---- Purchase orders: one for every status, with confirmed receivings creating the stock ----
        await SeedPurchaseAsync(db, restaurantId, managerUserId, "PO-0001", suppliersByName["Metro Manila Meat Supply"],
            "FULLY_RECEIVED", 22, new[]
            {
                new SeedPurchaseLine("Chicken thigh", 12000, 12000, 0.19m, "MTM-CHK-0918", 6),
                new SeedPurchaseLine("Pork belly", 10000, 10000, 0.28m, "MTM-PBL-0918", 10),
                new SeedPurchaseLine("Beef shank", 8000, 8000, 0.42m, "MTM-BFS-0918", 25),
            }, inventoryByName, approvedDaysAgo: 22, receivedDaysAgo: 21, receivingNumber: "RCV-0001");

        await SeedPurchaseAsync(db, restaurantId, managerUserId, "PO-0002", suppliersByName["Panay Rice Mill"],
            "FULLY_RECEIVED", 20, new[]
            {
                new SeedPurchaseLine("Rice", 60000, 60000, 0.055m, "PRM-RICE-A", null),
                new SeedPurchaseLine("Cooking oil", 12000, 12000, 0.11m, "PRM-OIL-55", 180),
            }, inventoryByName, approvedDaysAgo: 20, receivedDaysAgo: 19, receivingNumber: "RCV-0002");

        await SeedPurchaseAsync(db, restaurantId, managerUserId, "PO-0003", suppliersByName["Baguio Fresh Produce"],
            "FULLY_RECEIVED", 17, new[]
            {
                new SeedPurchaseLine("Garlic", 3000, 3000, 0.09m, "BFP-GAR-77", 14),
                new SeedPurchaseLine("Onion", 5000, 5000, 0.075m, "BFP-ONY-31", 10),
                new SeedPurchaseLine("Tomato", 5000, 5000, 0.06m, "BFP-TOM-19", 2),
                new SeedPurchaseLine("Kalamansi", 150, 150, 0.08m, "BFP-KLM-08", 4),
                new SeedPurchaseLine("Pandesal", 80, 80, 0.10m, "BFP-PDL-02", 1),
            }, inventoryByName, approvedDaysAgo: 17, receivedDaysAgo: 16, receivingNumber: "RCV-0003");

        await SeedPurchaseAsync(db, restaurantId, managerUserId, "PO-0004", suppliersByName["San Miguel Foodservice"],
            "FULLY_RECEIVED", 15, new[]
            {
                new SeedPurchaseLine("Soy sauce", 5000, 5000, 0.07m, "SMF-SOY-40", 300),
                new SeedPurchaseLine("Vinegar", 5000, 5000, 0.05m, "SMF-VIN-41", 300),
                new SeedPurchaseLine("Coconut milk", 4000, 4000, 0.12m, "SMF-CML-12", 45),
                new SeedPurchaseLine("Eggs", 120, 120, 0.09m, "SMF-EGG-07", -2),   // arrived already expired
            }, inventoryByName, approvedDaysAgo: 15, receivedDaysAgo: 14, receivingNumber: "RCV-0004");

        // Partially delivered: the squid came in, the bangus was short and the tomato has not arrived.
        await SeedPurchaseAsync(db, restaurantId, managerUserId, "PO-0005", suppliersByName["Batangas Seafood Trading"],
            "PARTIALLY_RECEIVED", 13, new[]
            {
                new SeedPurchaseLine("Bangus (milkfish)", 6000, 5000, 0.16m, "BST-BNG-11", 2),
                new SeedPurchaseLine("Squid", 4000, 4000, 0.24m, "BST-SQD-08", 4),
                new SeedPurchaseLine("Tomato", 2000, 0, 0.06m, null, null),
            }, inventoryByName, approvedDaysAgo: 13, receivedDaysAgo: 12, receivingNumber: "RCV-0005");

        // Approved but not yet delivered — approval never changes stock.
        await SeedPurchaseAsync(db, restaurantId, managerUserId, "PO-0006", suppliersByName["Baguio Fresh Produce"],
            "APPROVED", 2, new[]
            {
                new SeedPurchaseLine("Garlic", 2000, 0, 0.09m, null, null),
                new SeedPurchaseLine("Onion", 3000, 0, 0.075m, null, null),
                new SeedPurchaseLine("Pandesal", 40, 0, 0.10m, null, null),
            }, inventoryByName, approvedDaysAgo: 1);

        await SeedPurchaseAsync(db, restaurantId, managerUserId, "PO-0007", suppliersByName["San Miguel Foodservice"],
            "PENDING_APPROVAL", 1, new[]
            {
                new SeedPurchaseLine("Coconut milk", 2000, 0, 0.12m, null, null),
                new SeedPurchaseLine("Soy sauce", 2000, 0, 0.07m, null, null),
                new SeedPurchaseLine("Eggs", 60, 0, 0.09m, null, null),
            }, inventoryByName);

        await SeedPurchaseAsync(db, restaurantId, managerUserId, "PO-0008", suppliersByName["Metro Manila Meat Supply"],
            "DRAFT", 0, new[]
            {
                new SeedPurchaseLine("Chicken thigh", 8000, 0, 0.19m, null, null),
                new SeedPurchaseLine("Pork belly", 6000, 0, 0.28m, null, null),
            }, inventoryByName);

        await SeedPurchaseAsync(db, restaurantId, managerUserId, "PO-0009", suppliersByName["Cebu Spice & Condiments"],
            "CANCELLED", 6, new[]
            {
                new SeedPurchaseLine("Coconut milk", 2000, 0, 0.125m, null, null),
            }, inventoryByName);

        // ---- Wastage, stock-count adjustment and a supplier return (movement-ledger variety) ----
        var spoiledTomato = await TakeFromBatchesAsync(db, restaurantId, inventoryByName["Tomato"].InventoryId, 800, includeExpired: true);
        AddMovements(db, restaurantId, inventoryByName["Tomato"], spoiledTomato, "WASTAGE",
            "SPOILED — soft produce discarded", nowUtc.AddDays(-1), managerUserId);

        var riceCountGap = await TakeFromBatchesAsync(db, restaurantId, inventoryByName["Rice"].InventoryId, 1500, includeExpired: true);
        AddMovements(db, restaurantId, inventoryByName["Rice"], riceCountGap, "ADJUSTMENT",
            "STOCK_COUNT — variance found on the physical count", nowUtc.AddDays(-3), managerUserId);
        await db.SaveChangesAsync();

        // Supplier return against PO-0005 (squid rejected on inspection), mirroring CreatePurchaseReturnAsync.
        var po5 = await db.Purchases.Include(p => p.Items)
            .FirstAsync(p => p.RestaurantId == restaurantId && p.PurchaseNumber == "PO-0005");
        var squidLine = po5.Items.First(i => i.InventoryId == inventoryByName["Squid"].InventoryId);
        var returnedAt = nowUtc.AddDays(-5);

        var purchaseReturn = new PurchaseReturn
        {
            RestaurantId = restaurantId,
            PurchaseId = po5.PurchaseId,
            SupplierId = po5.SupplierId,
            UserId = managerUserId,
            ReturnNumber = "RET-0001",
            Reason = "Frozen squid rejected on inspection",
            Status = "POSTED",
            CreatedAt = returnedAt
        };
        db.PurchaseReturns.Add(purchaseReturn);
        await db.SaveChangesAsync();

        var squidReturned = await TakeFromBatchesAsync(db, restaurantId, squidLine.InventoryId, 500, includeExpired: true);
        var returnTotal = 0m;
        foreach (var (batch, take) in squidReturned)
        {
            var cost = take * batch.UnitCost;
            returnTotal += cost;

            db.PurchaseReturnItems.Add(new PurchaseReturnItem
            {
                ReturnId = purchaseReturn.ReturnId,
                PurchaseItemId = squidLine.PurchaseItemId,
                InventoryId = squidLine.InventoryId,
                RestaurantId = restaurantId,
                InvBatchId = batch.InvBatchId,
                Qty = take,
                UnitCost = batch.UnitCost,
                Subtotal = cost,
                CreatedAt = returnedAt
            });

            db.InventoryMovements.Add(new InventoryMovement
            {
                RestaurantId = restaurantId,
                InventoryId = squidLine.InventoryId,
                InvBatchId = batch.InvBatchId,
                PurchaseId = po5.PurchaseId,
                MovementType = "RETURN",
                QuantityChange = -take,
                UnitCost = batch.UnitCost,
                TotalCost = -cost,
                Reason = purchaseReturn.Reason,
                UserId = managerUserId,
                CreatedAt = returnedAt
            });
        }
        purchaseReturn.TotalAmount = returnTotal;
        squidLine.QtyReturned += squidReturned.Sum(x => x.Take);
        await db.SaveChangesAsync();

        // ---- Tables ----
        var tableSeed = new (string Number, int Capacity)[]
        {
            ("1", 2), ("2", 4), ("3", 4), ("4", 4), ("5", 6), ("6", 8),
        };
        var tables = new List<RestaurantTable>();
        foreach (var (number, capacity) in tableSeed)
        {
            var t = new RestaurantTable
            {
                RestaurantId = restaurantId,
                TableNumber = number,
                Capacity = capacity,
                Status = "Available",
                CreatedAt = DateTime.UtcNow
            };
            db.Tables.Add(t);
            tables.Add(t);
        }
        await db.SaveChangesAsync();

        RestaurantTable Table(string number) => tables.First(t => t.TableNumber == number);

        // ---- Reservations (three ahead today, one completed, one no-show) ----
        var resAlex = new Reservation
        {
            RestaurantId = restaurantId,
            UserId = managerUserId,
            GuestName = "Alex Reyes",
            GuestPhone = "09171234567",
            PartySize = 4,
            StartAt = nowUtc.AddHours(3),
            EndAt = nowUtc.AddHours(4).AddMinutes(30),
            Status = "Confirmed",
            Notes = "Window seat preferred",
            CreatedAt = nowUtc.AddDays(-1)
        };
        db.Reservations.Add(resAlex);

        var resMaria = new Reservation
        {
            RestaurantId = restaurantId,
            UserId = managerUserId,
            GuestName = "Maria Santos",
            GuestPhone = "09182345678",
            PartySize = 6,
            StartAt = nowUtc.AddHours(1),
            EndAt = nowUtc.AddHours(2).AddMinutes(30),
            Status = "Seated",
            Notes = "Birthday celebration — cake at the end",
            CreatedAt = nowUtc.AddHours(-2)
        };
        db.Reservations.Add(resMaria);

        var resJose = new Reservation
        {
            RestaurantId = restaurantId,
            UserId = managerUserId,
            GuestName = "Jose Rizal",
            GuestPhone = "09193456789",
            PartySize = 2,
            StartAt = nowUtc.AddHours(5),
            EndAt = nowUtc.AddHours(6).AddMinutes(30),
            Status = "Confirmed",
            CreatedAt = nowUtc.AddDays(-2)
        };
        db.Reservations.Add(resJose);

        var resAndres = new Reservation
        {
            RestaurantId = restaurantId,
            UserId = managerUserId,
            GuestName = "Andres Bonifacio",
            GuestPhone = "09204567890",
            PartySize = 4,
            StartAt = today.AddDays(-1).AddHours(19),
            EndAt = today.AddDays(-1).AddHours(20).AddMinutes(30),
            Status = "Completed",
            CreatedAt = today.AddDays(-3)
        };
        db.Reservations.Add(resAndres);

        var resGabriela = new Reservation
        {
            RestaurantId = restaurantId,
            UserId = managerUserId,
            GuestName = "Gabriela Silang",
            GuestPhone = "09215678901",
            PartySize = 3,
            StartAt = today.AddDays(-3).AddHours(18).AddMinutes(30),
            EndAt = today.AddDays(-3).AddHours(20),
            Status = "No-show",
            CreatedAt = today.AddDays(-5)
        };
        db.Reservations.Add(resGabriela);
        await db.SaveChangesAsync();

        db.ReservationTables.Add(new ReservationTable { ReservationId = resAlex.ReservationId, TableId = Table("3").TableId, RestaurantId = restaurantId });
        db.ReservationTables.Add(new ReservationTable { ReservationId = resMaria.ReservationId, TableId = Table("5").TableId, RestaurantId = restaurantId });
        db.ReservationTables.Add(new ReservationTable { ReservationId = resJose.ReservationId, TableId = Table("1").TableId, RestaurantId = restaurantId });
        db.ReservationTables.Add(new ReservationTable { ReservationId = resAndres.ReservationId, TableId = Table("2").TableId, RestaurantId = restaurantId });
        await db.SaveChangesAsync();

        // ---- Orders: today's live tickets, then a 10-day history of completed sales ----
        var orders = new List<Order>();

        var o1 = NewOrder(restaurantId, cashierUserId, "ORD-0001", "Dine-in", "Open", Table("4").TableId, null, nowUtc.AddMinutes(-95));
        o1.Notes = "Extra rice on the side";
        AddOrderItem(o1, menuByName["Chicken Adobo"], 2);
        AddOrderItem(o1, menuByName["Garlic Fried Rice"], 2);
        Recalculate(o1);
        orders.Add(o1);

        var o2 = NewOrder(restaurantId, cashierUserId, "ORD-0002", "Dine-in", "Preparing", Table("5").TableId, resMaria.ReservationId, nowUtc.AddMinutes(-55));
        AddOrderItem(o2, menuByName["Pork Sinigang"], 1);
        AddOrderItem(o2, menuByName["Garlic Fried Rice"], 3);
        AddOrderItem(o2, menuByName["Kalamansi Juice"], 2);
        Recalculate(o2);
        orders.Add(o2);

        var o3 = NewOrder(restaurantId, cashierUserId, "ORD-0003", "Takeaway", "Ready", null, null, nowUtc.AddMinutes(-30));
        o3.CustomerName = "Juan Cruz";
        AddOrderItem(o3, menuByName["Lumpiang Shanghai"], 4);
        Recalculate(o3);
        orders.Add(o3);

        var o4 = NewOrder(restaurantId, cashierUserId, "ORD-0004", "Dine-in", "Served", Table("6").TableId, null, nowUtc.AddMinutes(-20));
        AddOrderItem(o4, menuByName["Adobong Pusit"], 2);
        AddOrderItem(o4, menuByName["Garlic Fried Rice"], 2);
        Recalculate(o4);
        orders.Add(o4);

        // Paid but not yet completed — the manager can still complete it.
        var o5 = NewOrder(restaurantId, cashierUserId, "ORD-0005", "Dine-in", "Paid", Table("2").TableId, null, nowUtc.AddMinutes(-130));
        o5.PaymentMethod = "Card";
        o5.PaymentReference = "CARD-4471";
        o5.PaidAt = nowUtc.AddMinutes(-110);
        AddOrderItem(o5, menuByName["Lechon Kawali"], 1);
        AddOrderItem(o5, menuByName["Garlic Fried Rice"], 1);
        Recalculate(o5);
        orders.Add(o5);

        // Today, with the Weekend Saver promotion availed (discount maths is the till's own).
        var o6 = NewOrder(restaurantId, cashierUserId, "ORD-0006", "Takeaway", "Completed", null, null, nowUtc.AddHours(-1).AddMinutes(-20));
        o6.CustomerName = "Aling Nena";
        o6.PaymentMethod = "GCash";
        o6.PaymentReference = "GC-2026-0913-001";
        AddOrderItem(o6, menuByName["Chicken Adobo"], 3);
        AddOrderItem(o6, menuByName["Lechon Kawali"], 1);
        o6.PromotionId = weekendSaver.PromotionId;
        o6.Discount = PromotionService.AmountFor(weekendSaver, o6.Items.Select(i => (i.MenuItemId, i.Subtotal)).ToList());
        Recalculate(o6);
        o6.PaidAt = o6.CreatedAt.AddMinutes(35);
        orders.Add(o6);

        var o7 = NewOrder(restaurantId, cashierUserId, "ORD-0007", "Dine-in", "Completed", Table("3").TableId, null, today.AddDays(-1).AddHours(19).AddMinutes(40));
        o7.PaymentMethod = "Cash";
        AddOrderItem(o7, menuByName["Pork Sinigang"], 2);
        AddOrderItem(o7, menuByName["Leche Flan"], 2);
        Recalculate(o7);
        o7.PaidAt = o7.CreatedAt.AddMinutes(50);
        orders.Add(o7);

        var o8 = NewOrder(restaurantId, cashierUserId, "ORD-0008", "Delivery", "Completed", null, null, today.AddDays(-2).AddHours(20).AddMinutes(10));
        o8.PaymentMethod = "Card";
        o8.PaymentReference = "CARD-8842";
        AddOrderItem(o8, menuByName["Beef Bulalo"], 2);
        AddOrderItem(o8, menuByName["Garlic Fried Rice"], 4);
        Recalculate(o8);
        o8.PaidAt = o8.CreatedAt.AddMinutes(40);
        orders.Add(o8);

        var o9 = NewOrder(restaurantId, cashierUserId, "ORD-0009", "Takeaway", "Completed", null, null, today.AddDays(-3).AddHours(12).AddMinutes(30));
        o9.CustomerName = "Ramon Cruz";
        o9.PaymentMethod = "Cash";
        AddOrderItem(o9, menuByName["Lumpiang Shanghai"], 5);
        AddOrderItem(o9, menuByName["Kalamansi Juice"], 5);
        Recalculate(o9);
        o9.PaidAt = o9.CreatedAt.AddMinutes(25);
        orders.Add(o9);

        var o10 = NewOrder(restaurantId, cashierUserId, "ORD-0010", "Dine-in", "Completed", Table("1").TableId, null, today.AddDays(-5).AddHours(18));
        o10.PaymentMethod = "GCash";
        o10.PaymentReference = "GC-2026-0908-114";
        AddOrderItem(o10, menuByName["Lechon Kawali"], 2);
        AddOrderItem(o10, menuByName["Chicken Adobo"], 2);
        Recalculate(o10);
        o10.PaidAt = o10.CreatedAt.AddMinutes(55);
        orders.Add(o10);

        var o11 = NewOrder(restaurantId, cashierUserId, "ORD-0011", "Dine-in", "Completed", Table("6").TableId, null, today.AddDays(-7).AddHours(19).AddMinutes(15));
        o11.PaymentMethod = "Cash";
        AddOrderItem(o11, menuByName["Chicken Adobo"], 4);
        AddOrderItem(o11, menuByName["Garlic Fried Rice"], 2);
        Recalculate(o11);
        o11.PaidAt = o11.CreatedAt.AddMinutes(60);
        orders.Add(o11);

        var o12 = NewOrder(restaurantId, cashierUserId, "ORD-0012", "Takeaway", "Completed", null, null, today.AddDays(-9).AddHours(18).AddMinutes(45));
        o12.CustomerName = "Liza Mercado";
        o12.PaymentMethod = "Cash";
        AddOrderItem(o12, menuByName["Pork Sinigang"], 3);
        Recalculate(o12);
        o12.PaidAt = o12.CreatedAt.AddMinutes(30);
        orders.Add(o12);

        var o13 = NewOrder(restaurantId, cashierUserId, "ORD-0013", "Dine-in", "Completed", Table("4").TableId, null, today.AddDays(-10).AddHours(20).AddMinutes(30));
        o13.PaymentMethod = "Card";
        o13.PaymentReference = "CARD-7719";
        AddOrderItem(o13, menuByName["Beef Bulalo"], 2);
        Recalculate(o13);
        o13.PaidAt = o13.CreatedAt.AddMinutes(45);
        orders.Add(o13);

        // The kitchen already finished every line of the tickets that left the board, so only the
        // live ones (Open/Preparing) still owe the kitchen anything.
        foreach (var order in orders.Where(o => o.Status is "Ready" or "Served" or "Paid" or "Completed"))
        {
            var finishedAt = order.PaidAt ?? order.CreatedAt.AddMinutes(20);
            foreach (var item in order.Items)
            {
                item.KitchenReadyAt = finishedAt;
            }
        }

        db.Orders.AddRange(orders);
        await db.SaveChangesAsync();

        // Completed sales consumed their ingredients — run the same FEFO pass the till runs on payment.
        var inventoryById = inventoryByName.Values.ToDictionary(i => i.InventoryId);
        foreach (var order in orders.Where(o => o.Status == "Completed"))
        {
            await ConsumeSeededOrderAsync(db, order, restaurantId, recipes, inventoryById, cashierUserId, order.PaidAt ?? order.CreatedAt);
        }

        // ---- Table statuses: a live bill or a seated booking holds the table ----
        Table("4").Status = "Occupied";  // ORD-0001 still open
        Table("5").Status = "Occupied";  // Maria Santos seated + ORD-0002 in the kitchen
        Table("6").Status = "Occupied";  // ORD-0004 served, not settled yet
        Table("3").Status = "Reserved";  // Alex Reyes, later today
        Table("1").Status = "Reserved";  // Jose Rizal, later today
        await db.SaveChangesAsync();
    }

    /// <summary>One purchase-order line: what was ordered, what was delivered, unit cost, supplier lot and shelf life.</summary>
    private sealed record SeedPurchaseLine(
        string Inventory, int OrderedQty, int QtyReceived, decimal UnitCost, string? Lot, int? ExpInDays);

    /// <summary>
    /// Creates one purchase order and — when <paramref name="receivedDaysAgo"/> is supplied — the
    /// confirmed receiving that goes with it. Confirming is what creates the inventory batches, the
    /// RECEIVING movements and the on-hand stock, and rolls the purchase status up to
    /// PARTIALLY_RECEIVED / FULLY_RECEIVED, exactly like <c>InventoryStockService.ConfirmReceivingAsync</c>.
    /// </summary>
    private static async Task SeedPurchaseAsync(
        AppDbContext db,
        int restaurantId,
        int userId,
        string purchaseNumber,
        Supplier supplier,
        string status,
        int orderedDaysAgo,
        IReadOnlyList<SeedPurchaseLine> lines,
        IReadOnlyDictionary<string, Inventory> inventory,
        int? approvedDaysAgo = null,
        int? receivedDaysAgo = null,
        string? receivingNumber = null)
    {
        var orderedAt = DateTime.UtcNow.AddDays(-orderedDaysAgo);
        var purchase = new Purchase
        {
            RestaurantId = restaurantId,
            UserId = userId,
            SupplierId = supplier.SupplierId,
            PurchaseNumber = purchaseNumber,
            Status = status,
            PurchaseDate = orderedAt,
            UpdatedAt = orderedAt
        };

        if (approvedDaysAgo.HasValue)
        {
            purchase.ApprovedByUserId = userId;
            purchase.ApprovedAt = DateTime.UtcNow.AddDays(-approvedDaysAgo.Value);
        }

        foreach (var line in lines)
        {
            purchase.Items.Add(new PurchaseItem
            {
                RestaurantId = restaurantId,
                InventoryId = inventory[line.Inventory].InventoryId,
                Qty = line.OrderedQty,
                UnitCost = line.UnitCost,
                Subtotal = line.OrderedQty * line.UnitCost
            });
        }
        purchase.TotalAmount = purchase.Items.Sum(i => i.Subtotal);
        db.Purchases.Add(purchase);
        await db.SaveChangesAsync();

        if (!receivedDaysAgo.HasValue)
        {
            return;
        }

        var receivedAt = DateTime.UtcNow.AddDays(-receivedDaysAgo.Value);
        var receiving = new Receiving
        {
            RestaurantId = restaurantId,
            PurchaseId = purchase.PurchaseId,
            SupplierId = supplier.SupplierId,
            ReceivedByUserId = userId,
            ReceivingNumber = receivingNumber ?? purchaseNumber,
            Status = "CONFIRMED",
            ConfirmedAt = receivedAt,
            CreatedAt = receivedAt
        };

        foreach (var (item, line) in purchase.Items.Zip(lines))
        {
            item.QtyReceived = Math.Min(line.QtyReceived, line.OrderedQty);
            if (line.QtyReceived <= 0)
            {
                continue;
            }

            receiving.Items.Add(new ReceivingItem
            {
                PurchaseItemId = item.PurchaseItemId,
                InventoryId = item.InventoryId,
                RestaurantId = restaurantId,
                OrderedQty = line.OrderedQty,
                QtyReceived = line.QtyReceived,
                UnitCost = line.UnitCost,
                SupplierLotNumber = line.Lot,
                ExpDate = line.ExpInDays.HasValue ? DateTime.UtcNow.Date.AddDays(line.ExpInDays.Value) : null,
                CreatedAt = receivedAt
            });
        }

        db.Receivings.Add(receiving);
        await db.SaveChangesAsync();

        var today = DateTime.UtcNow.Date;
        var dayStamp = receivedAt.Date;
        var prefix = $"BATCH-{dayStamp:yyyyMMdd}-";
        var seq = await db.InventoryBatches.CountAsync(b => b.RestaurantId == restaurantId
                                                           && b.BatchNumber != null
                                                           && b.BatchNumber.StartsWith(prefix)) + 1;

        foreach (var receivingItem in receiving.Items)
        {
            var batch = new InventoryBatch
            {
                RestaurantId = restaurantId,
                InventoryId = receivingItem.InventoryId,
                PurchaseId = purchase.PurchaseId,
                PurchaseItemId = receivingItem.PurchaseItemId,
                ReceivingId = receiving.ReceivingId,
                ReceivingItemId = receivingItem.ReceivingItemId,
                BatchNumber = $"BATCH-{dayStamp:yyyyMMdd}-{seq++:D4}",
                SupplierLotNumber = receivingItem.SupplierLotNumber,
                QtyReceived = receivingItem.QtyReceived,
                QtyRemaining = receivingItem.QtyReceived,
                UnitCost = receivingItem.UnitCost,
                ExpDate = receivingItem.ExpDate,
                ReceivedAt = receivedAt,
                Status = receivingItem.ExpDate.HasValue && receivingItem.ExpDate.Value.Date < today ? "EXPIRED" : "AVAILABLE",
                CreatedAt = receivedAt
            };
            db.InventoryBatches.Add(batch);
            await db.SaveChangesAsync();

            db.InventoryMovements.Add(new InventoryMovement
            {
                RestaurantId = restaurantId,
                InventoryId = receivingItem.InventoryId,
                InvBatchId = batch.InvBatchId,
                PurchaseId = purchase.PurchaseId,
                ReceivingId = receiving.ReceivingId,
                MovementType = "RECEIVING",
                QuantityChange = receivingItem.QtyReceived,
                UnitCost = receivingItem.UnitCost,
                TotalCost = receivingItem.QtyReceived * receivingItem.UnitCost,
                Reason = receivingItem.SupplierLotNumber is null
                    ? "Goods received"
                    : $"Goods received · supplier lot {receivingItem.SupplierLotNumber}",
                UserId = userId,
                CreatedAt = receivedAt
            });
        }

        var fullyReceived = purchase.Items.All(i => i.QtyReceived >= i.Qty);
        purchase.Status = fullyReceived ? "FULLY_RECEIVED" : "PARTIALLY_RECEIVED";
        purchase.ReceivedAt = fullyReceived ? receivedAt : null;
        purchase.UpdatedAt = receivedAt;
        await db.SaveChangesAsync();
    }

    /// <summary>
    /// Takes <paramref name="quantity"/> from an item's batches in FEFO order (earliest expiry
    /// first, undated last) and applies the same AVAILABLE/EXPIRED/DEPLETED status rules the stock
    /// service uses. Expired batches are only touched when <paramref name="includeExpired"/> is set
    /// (wastage/returns may legitimately dispose of them); consumption never draws from them.
    /// </summary>
    private static async Task<List<(InventoryBatch Batch, int Take)>> TakeFromBatchesAsync(
        AppDbContext db, int restaurantId, int inventoryId, int quantity, bool includeExpired)
    {
        var today = DateTime.UtcNow.Date;

        var candidates = await db.InventoryBatches
            .Where(b => b.RestaurantId == restaurantId && b.InventoryId == inventoryId && b.QtyRemaining > 0)
            .ToListAsync();

        var ordered = candidates
            .Where(b => includeExpired || b.ExpDate is null || b.ExpDate.Value.Date >= today)
            .OrderBy(b => b.ExpDate is null)
            .ThenBy(b => b.ExpDate)
            .ThenBy(b => b.CreatedAt)
            .ThenBy(b => b.InvBatchId)
            .ToList();

        var taken = new List<(InventoryBatch Batch, int Take)>();
        var remaining = quantity;

        foreach (var batch in ordered)
        {
            if (remaining <= 0)
            {
                break;
            }

            var take = Math.Min(batch.QtyRemaining, remaining);
            if (take <= 0)
            {
                continue;
            }

            batch.QtyRemaining -= take;
            batch.Status = batch.QtyRemaining <= 0
                ? "DEPLETED"
                : batch.ExpDate.HasValue && batch.ExpDate.Value.Date < today ? "EXPIRED" : "AVAILABLE";
            remaining -= take;
            taken.Add((batch, take));
        }

        return taken;
    }

    /// <summary>Records one signed movement per batch a quantity was taken from.</summary>
    private static void AddMovements(
        AppDbContext db, int restaurantId, Inventory inventory, IEnumerable<(InventoryBatch Batch, int Take)> taken,
        string movementType, string reason, DateTime when, int userId,
        int? orderId = null, int? orderItemId = null, int? menuItemId = null,
        int? purchaseId = null, int? receivingId = null)
    {
        foreach (var (batch, take) in taken)
        {
            db.InventoryMovements.Add(new InventoryMovement
            {
                RestaurantId = restaurantId,
                InventoryId = inventory.InventoryId,
                InvBatchId = batch.InvBatchId,
                PurchaseId = purchaseId,
                ReceivingId = receivingId,
                OrderId = orderId,
                OrderItemId = orderItemId,
                MenuItemId = menuItemId,
                MovementType = movementType,
                QuantityChange = -take,
                UnitCost = batch.UnitCost,
                TotalCost = -take * batch.UnitCost,
                Reason = reason,
                UserId = userId,
                CreatedAt = when
            });
        }
    }

    /// <summary>
    /// Consumes a seeded order's ingredients FEFO (the same rule the till applies when a bill is
    /// paid) and writes the CONSUMPTION movements, so a fresh database has consistent stock and a
    /// populated movement ledger.
    /// </summary>
    private static async Task ConsumeSeededOrderAsync(
        AppDbContext db, Order order, int restaurantId,
        IReadOnlyDictionary<int, List<(int InventoryId, int QtyReq)>> recipes,
        IReadOnlyDictionary<int, Inventory> inventoryById, int userId, DateTime when)
    {
        var touched = new HashSet<int>();

        foreach (var item in order.Items)
        {
            if (!recipes.TryGetValue(item.MenuItemId, out var recipe))
            {
                continue;
            }

            foreach (var (inventoryId, qtyReq) in recipe)
            {
                var required = qtyReq * item.Qty;
                if (required <= 0)
                {
                    continue;
                }

                // Flush earlier deductions first so the FEFO query reads the up-to-date quantities.
                await db.SaveChangesAsync();

                var taken = await TakeFromBatchesAsync(db, restaurantId, inventoryId, required, includeExpired: false);
                if (taken.Count == 0)
                {
                    continue;   // nothing eligible left (e.g. the only batch has since expired)
                }

                AddMovements(db, restaurantId, inventoryById[inventoryId], taken, "CONSUMPTION",
                    $"Order {order.OrderNumber}", when, userId,
                    orderId: order.OrderId, orderItemId: item.OrderItemId, menuItemId: item.MenuItemId);

                inventoryById[inventoryId].UpdatedAt = when;
                touched.Add(inventoryId);
            }
        }

        if (touched.Count > 0)
        {
            await db.SaveChangesAsync();
        }
    }

    private static Order NewOrder(int restaurantId, int userId, string number, string type, string status,
        int? tableId, int? reservationId, DateTime createdAt)
        => new()
        {
            RestaurantId = restaurantId,
            UserId = userId,
            OrderNumber = number,
            OrderType = type,
            Status = status,
            TableId = tableId,
            ReservationId = reservationId,
            CreatedAt = createdAt,
        };

    private static void AddOrderItem(Order order, MenuItem menuItem, int qty)
    {
        order.Items.Add(new OrderItem
        {
            RestaurantId = order.RestaurantId,
            MenuItemId = menuItem.MenuItemId,
            Qty = qty,
            UnitPrice = menuItem.Price,
            Subtotal = menuItem.Price * qty
        });
    }

    /// <summary>Totals an order exactly like the till does: tax on the discounted subtotal.</summary>
    private static void Recalculate(Order order)
    {
        order.Subtotal = order.Items.Sum(i => i.Subtotal);
        order.Tax = Math.Round((order.Subtotal - order.Discount) * 0.12m, 2);
        order.Total = order.Subtotal - order.Discount + order.Tax;
    }

    private static async Task<bool> EnsurePlanCatalogueAsync(AppDbContext db)
    {
        if (await db.SubscriptionPlans.AnyAsync())
        {
            return false;
        }

        // Single source of truth: seed the billing catalogue from Plans.All
        // (Services/Plans.cs). That static list is what the public pricing page shows
        // AND what Stripe Checkout charges, so the recorded subscription_plans /
        // subscription_prices rows must mirror it exactly. Edit plan prices in Plans.cs.
        foreach (var definition in Plans.All)
        {
            var plan = new SubscriptionPlan
            {
                PlanName = definition.Key,
                MaxBranches = definition.BranchLimit,
                MaxUsers = definition.SeatLimit,
                Status = "Active"
            };
            db.SubscriptionPlans.Add(plan);
            db.SubscriptionPrices.Add(new SubscriptionPrice
            {
                Plan = plan,
                BillingInterval = "month",
                Price = definition.MonthlyPrice,
                DiscountPercent = 0m,
                Status = "Active"
            });
            db.SubscriptionPrices.Add(new SubscriptionPrice
            {
                Plan = plan,
                BillingInterval = "year",
                Price = definition.AnnualPrice,
                DiscountPercent = 0m,
                Status = "Active"
            });
        }

        await db.SaveChangesAsync();
        return true;
    }

    /// <summary>Finds a user by email (case-insensitive) without the removed NormalizedEmail column.</summary>
    private static Task<ApplicationUser?> FindByEmailAsync(UserManager<ApplicationUser> userManager, string email) =>
        userManager.Users.FirstOrDefaultAsync(u => u.Email != null && u.Email.ToLower() == email.ToLower());
}

