using Microsoft.EntityFrameworkCore;
using MySqlConnector;
using RestroSync.Data;
using RestroSync.Models;
using RestroSync.Services;

namespace RestroSync.Tests;

/// <summary>
/// Integration tests for the purchase → receiving → batch → FEFO consumption →
/// wastage → return workflow. They run against a dedicated MySQL database
/// (<c>restrosync_tests</c>) created by applying the real EF migrations, so the
/// schema under test is exactly the shipped one. Each test seeds its own
/// organisation/branch so tests never collide.
/// </summary>
public class InventoryWorkflowTests : IAsyncLifetime
{
    private const string ServerConnection = "server=localhost;port=3306;user=root;password=;";
    private const string DatabaseName = "restrosync_tests";
    private static readonly string ConnectionString =
        $"server=localhost;port=3306;database={DatabaseName};user=root;password=;";

    private static readonly SemaphoreSlim DatabaseGate = new(1, 1);
    private static bool _databaseReady;

    private AppDbContext _db = null!;
    private InventoryStockService _stock = null!;

    private int _restaurantId;
    private int _userId;
    private int _supplierId;
    private int _chickenId;
    private int _menuItemId;

    public async Task InitializeAsync()
    {
        await EnsureDatabaseAsync();

        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseMySql(ConnectionString, ServerVersion.AutoDetect(ConnectionString))
            .Options;

        _db = new AppDbContext(options);
        await _db.Database.MigrateAsync();
        _stock = new InventoryStockService(_db);

        await SeedAsync();
    }

    public async Task DisposeAsync()
    {
        await _db.DisposeAsync();
    }

    // ===================================================================== tests

    [Fact]
    public async Task Approval_DoesNotCreateBatchesOrStock()
    {
        var (purchase, _) = await CreateApprovedPurchaseAsync(orderedQty: 100, unitCost: 200);

        Assert.Equal("APPROVED", purchase.Status);
        Assert.False(await _db.InventoryMovements.AnyAsync(m => m.PurchaseId == purchase.PurchaseId));
        Assert.False(await _db.InventoryBatches.AnyAsync(b => b.PurchaseId == purchase.PurchaseId));
        Assert.Equal(0, await _stock.GetAvailableQtyAsync(_restaurantId, _chickenId));
    }

    [Fact]
    public async Task ConfirmReceiving_CreatesBatchMovementAndIncreasesStock()
    {
        var (purchase, item) = await CreateApprovedPurchaseAsync(100, 200);

        var (receivingId, batchId) = await ReceiveAsync(item.PurchaseItemId, 60, "LOT-60", DateTime.UtcNow.Date.AddDays(5));

        var batch = await _db.InventoryBatches.SingleAsync(b => b.InvBatchId == batchId);
        Assert.Equal(60, batch.QtyReceived);
        Assert.Equal(60, batch.QtyRemaining);
        Assert.Equal(200m, batch.UnitCost);
        Assert.Equal("LOT-60", batch.SupplierLotNumber);
        Assert.Equal("AVAILABLE", batch.Status);
        Assert.Equal(purchase.PurchaseId, batch.PurchaseId);
        Assert.Equal(receivingId, batch.ReceivingId);
        Assert.NotNull(batch.BatchNumber);
        Assert.StartsWith("BATCH-", batch.BatchNumber!);

        var movement = await _db.InventoryMovements.SingleAsync(m => m.InvBatchId == batchId);
        Assert.Equal("RECEIVING", movement.MovementType);
        Assert.Equal(60, movement.QuantityChange);
        Assert.Equal(12_000m, movement.TotalCost);

        // Inventory == sum of eligible batch quantities.
        Assert.Equal(60, await _stock.GetAvailableQtyAsync(_restaurantId, _chickenId));

        // The purchase line and header both reflect the receipt.
        Assert.Equal(60, (await _db.PurchaseItems.SingleAsync(i => i.PurchaseItemId == item.PurchaseItemId)).QtyReceived);
        Assert.Equal("PARTIALLY_RECEIVED", (await _db.Purchases.SingleAsync(p => p.PurchaseId == purchase.PurchaseId)).Status);
    }

    [Fact]
    public async Task PartialReceiving_ThenFull_CreatesTwoBatchesAndCompletesPurchase()
    {
        var (purchase, item) = await CreateApprovedPurchaseAsync(100, 200);

        var (_, firstBatch) = await ReceiveAsync(item.PurchaseItemId, 60, "LOT-60", DateTime.UtcNow.Date.AddDays(5));
        Assert.Equal("PARTIALLY_RECEIVED", (await _db.Purchases.SingleAsync(p => p.PurchaseId == purchase.PurchaseId)).Status);

        var (_, secondBatch) = await ReceiveAsync(item.PurchaseItemId, 40, "LOT-40", DateTime.UtcNow.Date.AddDays(10));

        // Two distinct batches for the same inventory item — never merged.
        Assert.NotEqual(firstBatch, secondBatch);
        Assert.Equal(2, await _db.InventoryBatches.CountAsync(b => b.PurchaseId == purchase.PurchaseId));
        Assert.Equal(100, await _stock.GetAvailableQtyAsync(_restaurantId, _chickenId));

        var refreshed = await _db.Purchases.SingleAsync(p => p.PurchaseId == purchase.PurchaseId);
        Assert.Equal("FULLY_RECEIVED", refreshed.Status);
        Assert.NotNull(refreshed.ReceivedAt);
    }

    [Fact]
    public async Task ConfirmReceiving_RejectsOverReceiving()
    {
        var (_, item) = await CreateApprovedPurchaseAsync(100, 200);
        await ReceiveAsync(item.PurchaseItemId, 60, null, null);

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _stock.CreateReceivingAsync(_restaurantId, item.PurchaseId, _userId,
                new[] { new InventoryStockService.ReceivingLineInput(item.PurchaseItemId, 50, null, null, null) }, null));

        Assert.Contains("outstanding", ex.Message);
    }

    [Fact]
    public async Task Consumption_UsesFefo_SpillsAcrossBatches_AndCostsPerBatch()
    {
        var (_, item) = await CreateApprovedPurchaseAsync(30, 200);

        // Batch A: 3 units expiring soon. Batch B: 10 units expiring later.
        var (_, batchA) = await ReceiveAsync(item.PurchaseItemId, 3, "A", DateTime.UtcNow.Date.AddDays(2));
        var (_, batchB) = await ReceiveAsync(item.PurchaseItemId, 10, "B", DateTime.UtcNow.Date.AddDays(7));

        // Recipe needs 7 units (QtyReq 7 × qty 1).
        await SetRecipeQuantityAsync(qtyReq: 7);
        var orderId = await CreateOrderAsync(qty: 1);

        var result = await _stock.ConsumeOrderAsync(_restaurantId, orderId);

        Assert.Equal(7, result.TotalQuantity);
        Assert.Equal(2, result.BatchCount);
        Assert.False(result.ShortageOverride);

        // FEFO: the earliest-expiring batch is drained first, then the next.
        Assert.Equal(0, (await _db.InventoryBatches.SingleAsync(b => b.InvBatchId == batchA)).QtyRemaining);
        Assert.Equal(6, (await _db.InventoryBatches.SingleAsync(b => b.InvBatchId == batchB)).QtyRemaining);

        // Cost is derived from the batches actually consumed (3×200 + 4×200).
        Assert.Equal(1_400m, result.TotalCost);
        var consumptions = await _db.InventoryMovements
            .Where(m => m.MovementType == "CONSUMPTION" && m.OrderId == orderId)
            .ToListAsync();
        Assert.All(consumptions, m => Assert.Equal(-m.QuantityChange * m.UnitCost, m.TotalCost));
    }

    [Fact]
    public async Task Consumption_IsIdempotent()
    {
        var (_, item) = await CreateApprovedPurchaseAsync(20, 100);
        await ReceiveAsync(item.PurchaseItemId, 20, null, DateTime.UtcNow.Date.AddDays(5));
        await SetRecipeQuantityAsync(5);
        var orderId = await CreateOrderAsync(1);

        await _stock.ConsumeOrderAsync(_restaurantId, orderId);
        var afterFirst = await _db.InventoryBatches.Where(b => b.InventoryId == _chickenId).SumAsync(b => b.QtyRemaining);

        // Second call must not deduct again.
        await _stock.ConsumeOrderAsync(_restaurantId, orderId);
        var afterSecond = await _db.InventoryBatches.Where(b => b.InventoryId == _chickenId).SumAsync(b => b.QtyRemaining);

        Assert.Equal(afterFirst, afterSecond);
        Assert.Equal(1, await _db.InventoryMovements.CountAsync(m => m.MovementType == "CONSUMPTION" && m.OrderId == orderId));
    }

    [Fact]
    public async Task Consumption_ExcludesExpiredBatches_AndThrowsWhenInsufficient()
    {
        var (_, item) = await CreateApprovedPurchaseAsync(10, 100);

        // Only stock is already expired.
        await ReceiveAsync(item.PurchaseItemId, 10, "OLD", DateTime.UtcNow.Date.AddDays(-1));
        await SetRecipeQuantityAsync(4);
        var orderId = await CreateOrderAsync(1);

        var ex = await Assert.ThrowsAsync<InventoryStockService.InsufficientInventoryException>(
            () => _stock.ConsumeOrderAsync(_restaurantId, orderId));

        Assert.Equal(4, ex.Required);
        Assert.Equal(0, ex.Available);

        // Nothing consumed and no negative stock.
        Assert.Equal(0, await _db.InventoryMovements.CountAsync(m => m.MovementType == "CONSUMPTION" && m.OrderId == orderId));
        Assert.True(await _db.InventoryBatches.Where(b => b.InventoryId == _chickenId).AllAsync(b => b.QtyRemaining >= 0));
    }

    [Fact]
    public async Task Consumption_Override_RecordsShortageWithoutNegativeStock()
    {
        var (_, item) = await CreateApprovedPurchaseAsync(10, 100);
        await ReceiveAsync(item.PurchaseItemId, 3, null, DateTime.UtcNow.Date.AddDays(5));
        await SetRecipeQuantityAsync(10);
        var orderId = await CreateOrderAsync(1);

        var result = await _stock.ConsumeOrderAsync(_restaurantId, orderId, _userId, allowShortageOverride: true);

        Assert.True(result.ShortageOverride);
        Assert.Equal(3, result.TotalQuantity);

        // The batch is drained but never negative, and the shortfall is on record.
        Assert.All(await _db.InventoryBatches.Where(b => b.InventoryId == _chickenId).ToListAsync(), b => Assert.True(b.QtyRemaining >= 0));
        Assert.True(await _db.InventoryMovements.AnyAsync(m => m.OrderId == orderId && m.MovementType == "SHORTAGE"));
    }

    [Fact]
    public async Task Wastage_ReducesBatchAndRecordsMovement()
    {
        var (_, item) = await CreateApprovedPurchaseAsync(10, 150);
        var (_, batchId) = await ReceiveAsync(item.PurchaseItemId, 10, null, DateTime.UtcNow.Date.AddDays(5));

        await _stock.AdjustBatchAsync(_restaurantId, _chickenId, batchId, -5, "WASTAGE", "SPOILED", _userId);

        var batch = await _db.InventoryBatches.SingleAsync(b => b.InvBatchId == batchId);
        Assert.Equal(5, batch.QtyRemaining);

        var movement = await _db.InventoryMovements.SingleAsync(m => m.InvBatchId == batchId && m.MovementType == "WASTAGE");
        Assert.Equal(-5, movement.QuantityChange);
        Assert.Equal("SPOILED", movement.Reason);
        Assert.Equal(5, await _stock.GetAvailableQtyAsync(_restaurantId, _chickenId));
    }

    [Fact]
    public async Task Wastage_CannotDriveABatchNegative()
    {
        var (_, item) = await CreateApprovedPurchaseAsync(10, 150);
        var (_, batchId) = await ReceiveAsync(item.PurchaseItemId, 4, null, null);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _stock.AdjustBatchAsync(_restaurantId, _chickenId, batchId, -5, "WASTAGE", "SPOILED", _userId));
    }

    [Fact]
    public async Task PurchaseReturn_ReducesBatchAndRejectsOverReturn()
    {
        var (purchase, item) = await CreateApprovedPurchaseAsync(10, 150);
        var (_, batchId) = await ReceiveAsync(item.PurchaseItemId, 10, null, DateTime.UtcNow.Date.AddDays(5));

        var result = await _stock.CreatePurchaseReturnAsync(_restaurantId, purchase.PurchaseId, _userId,
            new[] { new InventoryStockService.ReturnLineInput(item.PurchaseItemId, 4, null) }, "damaged");

        Assert.Equal(4, result.TotalQty);
        Assert.Equal(600m, result.TotalAmount);
        Assert.Equal(6, (await _db.InventoryBatches.SingleAsync(b => b.InvBatchId == batchId)).QtyRemaining);
        Assert.Equal(6, await _stock.GetAvailableQtyAsync(_restaurantId, _chickenId));
        Assert.Equal(4, (await _db.PurchaseItems.SingleAsync(i => i.PurchaseItemId == item.PurchaseItemId)).QtyReturned);
        Assert.True(await _db.InventoryMovements.AnyAsync(m => m.MovementType == "RETURN" && m.InvBatchId == batchId));

        // Returning more than remains returnable is rejected.
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _stock.CreatePurchaseReturnAsync(_restaurantId, purchase.PurchaseId, _userId,
                new[] { new InventoryStockService.ReturnLineInput(item.PurchaseItemId, 7, null) }, null));
    }

    [Fact]
    public async Task Inventory_AlwaysEqualsSumOfEligibleBatches()
    {
        // Order 55 so all three deliveries (20 + 30 + 5 expired) are receivable.
        var (_, item) = await CreateApprovedPurchaseAsync(55, 100);
        await ReceiveAsync(item.PurchaseItemId, 20, null, DateTime.UtcNow.Date.AddDays(3));
        await ReceiveAsync(item.PurchaseItemId, 30, null, DateTime.UtcNow.Date.AddDays(9));
        await ReceiveAsync(item.PurchaseItemId, 5, null, DateTime.UtcNow.Date.AddDays(-1)); // expired

        var today = DateTime.UtcNow.Date;
        var expected = await _db.InventoryBatches
            .Where(b => b.RestaurantId == _restaurantId && b.InventoryId == _chickenId
                        && b.QtyRemaining > 0 && (b.ExpDate == null || b.ExpDate >= today))
            .SumAsync(b => b.QtyRemaining);

        Assert.Equal(50, expected); // 20 + 30 (the expired 5 is excluded)
        Assert.Equal(expected, await _stock.GetAvailableQtyAsync(_restaurantId, _chickenId));
    }

    // =================================================================== seeding

    private async Task EnsureDatabaseAsync()
    {
        if (_databaseReady)
        {
            return;
        }

        await DatabaseGate.WaitAsync();
        try
        {
            if (_databaseReady)
            {
                return;
            }

            await using var connection = new MySqlConnection(ServerConnection);
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = $"CREATE DATABASE IF NOT EXISTS `{DatabaseName}`";
            await command.ExecuteNonQueryAsync();
            _databaseReady = true;
        }
        finally
        {
            DatabaseGate.Release();
        }
    }

    private async Task SeedAsync()
    {
        var suffix = Guid.NewGuid().ToString("N")[..8];

        var org = new Organization
        {
            OrgName = $"Test Org {suffix}",
            Slug = $"test-{suffix}",
            Status = "Active",
            Plan = "Starter",
            BillingCycle = "Monthly",
            SubscriptionStatus = "incomplete",
            CreatedAt = DateTime.UtcNow
        };
        _db.Organizations.Add(org);
        await _db.SaveChangesAsync();

        var restaurant = new Restaurant { OrgId = org.OrgId, RestaurantName = $"Branch {suffix}", Status = "Active" };
        _db.Restaurants.Add(restaurant);

        var user = new ApplicationUser
        {
            Email = $"seed-{suffix}@test.local",
            FirstName = "Seed",
            LastName = "User",
            IsActive = true,
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };
        _db.Users.Add(user);

        var category = new Category { CategoryName = $"Mains {suffix}", CreatedAt = DateTime.UtcNow };
        _db.Categories.Add(category);
        await _db.SaveChangesAsync();

        var supplier = new Supplier { RestaurantId = restaurant.RestaurantId, SupplierName = $"Supplier {suffix}", Status = "Active" };
        _db.Suppliers.Add(supplier);

        var inventory = new Inventory
        {
            RestaurantId = restaurant.RestaurantId,
            InventoryName = $"Chicken {suffix}",
            UnitType = "kg",
            ReorderLvl = 0,
            Status = "Active"
        };
        _db.InventoryItems.Add(inventory);

        var menuItem = new MenuItem
        {
            RestaurantId = restaurant.RestaurantId,
            CategoryId = category.CategoryId,
            MenuName = $"Adobo {suffix}",
            Price = 199m,
            IsAvailable = true,
            Status = "Active"
        };
        _db.MenuItems.Add(menuItem);
        await _db.SaveChangesAsync();

        _db.MenuIngredients.Add(new MenuIngredient
        {
            RestaurantId = restaurant.RestaurantId,
            InventoryId = inventory.InventoryId,
            MenuItemId = menuItem.MenuItemId,
            QtyReq = 1
        });
        await _db.SaveChangesAsync();

        _restaurantId = restaurant.RestaurantId;
        _userId = user.Id;
        _supplierId = supplier.SupplierId;
        _chickenId = inventory.InventoryId;
        _menuItemId = menuItem.MenuItemId;
    }

    private async Task<(Purchase Purchase, PurchaseItem Item)> CreateApprovedPurchaseAsync(int orderedQty, decimal unitCost)
    {
        var purchase = new Purchase
        {
            UserId = _userId,
            RestaurantId = _restaurantId,
            SupplierId = _supplierId,
            PurchaseNumber = $"PO-{Guid.NewGuid().ToString("N")[..6]}",
            Status = "APPROVED",
            TotalAmount = orderedQty * unitCost,
            PurchaseDate = DateTime.UtcNow,
            ApprovedByUserId = _userId,
            ApprovedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };
        _db.Purchases.Add(purchase);
        await _db.SaveChangesAsync();

        var item = new PurchaseItem
        {
            PurchaseId = purchase.PurchaseId,
            RestaurantId = _restaurantId,
            InventoryId = _chickenId,
            Qty = orderedQty,
            UnitCost = unitCost,
            Subtotal = orderedQty * unitCost
        };
        _db.PurchaseItems.Add(item);
        await _db.SaveChangesAsync();

        return (purchase, item);
    }

    private async Task<(int ReceivingId, int BatchId)> ReceiveAsync(int purchaseItemId, int qty, string? lot, DateTime? expDate)
    {
        var item = await _db.PurchaseItems.AsNoTracking().SingleAsync(i => i.PurchaseItemId == purchaseItemId);

        var receiving = await _stock.CreateReceivingAsync(_restaurantId, item.PurchaseId, _userId,
            new[] { new InventoryStockService.ReceivingLineInput(purchaseItemId, qty, null, lot, expDate) }, null);

        await _stock.ConfirmReceivingAsync(_restaurantId, receiving.ReceivingId, _userId);

        var batchId = await _db.InventoryBatches
            .Where(b => b.ReceivingId == receiving.ReceivingId)
            .OrderByDescending(b => b.InvBatchId)
            .Select(b => b.InvBatchId)
            .FirstAsync();

        return (receiving.ReceivingId, batchId);
    }

    private async Task SetRecipeQuantityAsync(int qtyReq)
    {
        var ingredient = await _db.MenuIngredients.SingleAsync(mi => mi.MenuItemId == _menuItemId && mi.InventoryId == _chickenId);
        ingredient.QtyReq = qtyReq;
        await _db.SaveChangesAsync();
    }

    private async Task<int> CreateOrderAsync(int qty)
    {
        var order = new Order
        {
            UserId = _userId,
            RestaurantId = _restaurantId,
            OrderNumber = $"ORD-{Guid.NewGuid().ToString("N")[..6]}",
            OrderType = "Dine-in",
            Status = "Paid",
            CreatedAt = DateTime.UtcNow
        };
        _db.Orders.Add(order);
        await _db.SaveChangesAsync();

        _db.OrderItems.Add(new OrderItem
        {
            OrderId = order.OrderId,
            MenuItemId = _menuItemId,
            RestaurantId = _restaurantId,
            Qty = qty,
            UnitPrice = 199m,
            Subtotal = 199m * qty
        });
        await _db.SaveChangesAsync();

        return order.OrderId;
    }
}
