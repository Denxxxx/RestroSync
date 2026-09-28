using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using RestroSync.Data;
using RestroSync.Models;
using RestroSync.Models.ViewModels;
using RestroSync.Services;

namespace RestroSync.Areas.Staff.Controllers;

/// <summary>
/// The cashier till: create dine-in / take-away orders, manage a running bill,
/// and take payment in cash, GCash, Maya or card.
///
/// Taking payment also COMPLETES the order — that is the step that consumes the
/// recipe ingredients from inventory (FEFO), so a sale can never leave stock wrong.
/// </summary>
[Authorize(Roles = "Cashier,Owner")]
[Area("CashierStaff")]
public class OrdersController : Controller
{
    /// <summary>Sales tax applied to the discounted subtotal (matches the rest of the app).</summary>
    private const decimal TaxRate = 0.12m;

    private const string DineIn = "Dine-in";
    private const string Takeaway = "Takeaway";

    private readonly AppDbContext _db;
    private readonly TenantService _tenant;
    private readonly InventoryStockService _stock;
    private readonly CustomerDirectory _customers;
    private readonly LoyaltyService _loyalty;

    public OrdersController(AppDbContext db, TenantService tenant, InventoryStockService stock,
        CustomerDirectory customers, LoyaltyService loyalty)
    {
        _db = db;
        _tenant = tenant;
        _stock = stock;
        _customers = customers;
        _loyalty = loyalty;
    }

    // ---------------------------------------------------------------- list

    public async Task<IActionResult> Index(string? status = "All", string? type = "All")
    {
        var userId = _tenant.CurrentUserId;
        if (userId is null) { return Challenge(); }

        var restaurant = await _tenant.ResolveRestaurantAsync(userId.Value);
        if (restaurant is null)
        {
            ViewData["NoBranchMessage"] = await _tenant.GetNoOperableBranchMessageAsync(userId.Value);
            ViewData["ActiveMenu"] = "Orders";
            return View("NoBranch");
        }

        var rid = restaurant.RestaurantId;
        status = string.IsNullOrWhiteSpace(status) ? "All" : status;
        type = string.IsNullOrWhiteSpace(type) ? "All" : type;

        var query = _db.Orders
            .AsNoTracking()
            .Where(o => o.RestaurantId == rid)
            .Include(o => o.Items).ThenInclude(i => i.MenuItem)
            .Include(o => o.Table)
            .Include(o => o.User)
            .AsQueryable();

        if (status != "All") { query = query.Where(o => o.Status == status); }
        if (type != "All") { query = query.Where(o => o.OrderType == type); }

        var orders = await query.OrderByDescending(o => o.CreatedAt).ToListAsync();

        var todayStart = DateTime.UtcNow.Date;
        var todayEnd = todayStart.AddDays(1);
        var today = await _db.Orders
            .AsNoTracking()
            .Where(o => o.RestaurantId == rid && o.CreatedAt >= todayStart && o.CreatedAt < todayEnd)
            .Select(o => new { o.Status, o.Total })
            .ToListAsync();

        ViewData["Restaurant"] = restaurant;
        ViewData["HasRestaurant"] = true;
        ViewData["ActiveMenu"] = "Orders";

        return View(new CashierOrdersViewModel
        {
            HasRestaurant = true,
            Restaurant = restaurant,
            StatusFilter = status,
            TypeFilter = type,
            Orders = orders,
            TodayRevenue = today.Where(o => o.Status is "Paid" or "Completed").Sum(o => o.Total),
            TodayOrderCount = today.Count,
            AwaitingPaymentCount = today.Count(o => o.Status is not ("Paid" or "Completed" or "Cancelled")),
            OccupiedTableCount = await _db.Tables.CountAsync(t => t.RestaurantId == rid && t.Status == "Occupied")
        });
    }

    // -------------------------------------------------------------- create

    /// <summary>Opens the point-of-sale screen.</summary>
    public async Task<IActionResult> Create(int? reservationId = null, string? orderType = null)
    {
        var userId = _tenant.CurrentUserId;
        if (userId is null) { return Challenge(); }

        var restaurant = await _tenant.ResolveRestaurantAsync(userId.Value);
        if (restaurant is null)
        {
            ViewData["NoBranchMessage"] = await _tenant.GetNoOperableBranchMessageAsync(userId.Value);
            ViewData["ActiveMenu"] = "NewOrder";
            return View("NoBranch");
        }

        var vm = await BuildPosAsync(restaurant, reservationId);
        vm.OrderType = string.Equals(orderType, Takeaway, StringComparison.OrdinalIgnoreCase) ? Takeaway : DineIn;
        ViewData["Restaurant"] = restaurant;
        ViewData["ActiveMenu"] = "NewOrder";
        return View(vm);
    }

    /// <summary>Creates the order from the POS cart.</summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(string? orderType, int? tableId, int? reservationId,
        string? customerName, string? customerPhone, string? notes, decimal discount, string? itemsJson)
    {
        var userId = _tenant.CurrentUserId;
        if (userId is null) { return Challenge(); }

        var restaurant = await _tenant.ResolveRestaurantAsync(userId.Value);
        if (restaurant is null)
        {
            TempData["ErrorMessage"] = await _tenant.GetNoOperableBranchMessageAsync(userId.Value)
                ?? "No branch assigned to your account.";
            return RedirectToAction(nameof(Index));
        }

        var rid = restaurant.RestaurantId;
        var isTakeaway = string.Equals(orderType, Takeaway, StringComparison.OrdinalIgnoreCase);

        // The customer name is optional at the till, but when it is filled in it must be a name —
        // letters, spaces, hyphens and apostrophes, never digits or symbols (see ContactPolicy).
        if (ContactPolicy.NameProblem(customerName, required: false) is string nameProblem)
        {
            TempData["ErrorMessage"] = nameProblem;
            return RedirectToAction(nameof(Create), new { orderType = isTakeaway ? Takeaway : DineIn, reservationId });
        }

        // The optional phone number is what links the sale to a CRM customer.
        if (ContactPolicy.PhoneProblem(customerPhone) is string phoneProblem)
        {
            TempData["ErrorMessage"] = phoneProblem;
            return RedirectToAction(nameof(Create), new { orderType = isTakeaway ? Takeaway : DineIn, reservationId });
        }

        var cart = ParseCart(itemsJson);
        if (cart.Count == 0)
        {
            TempData["ErrorMessage"] = "Add at least one item to the order before saving it.";
            return RedirectToAction(nameof(Create), new { orderType = isTakeaway ? Takeaway : DineIn, reservationId });
        }

        // Only items that are still on the branch's active menu may be sold.
        var ids = cart.Select(c => c.Id).ToList();
        var menu = await _db.MenuItems
            .Where(m => m.RestaurantId == rid && ids.Contains(m.MenuItemId) && m.Status == "Active" && m.IsAvailable)
            .ToListAsync();

        var unknown = cart.Where(c => menu.All(m => m.MenuItemId != c.Id)).ToList();
        if (unknown.Count > 0)
        {
            TempData["ErrorMessage"] = unknown.Count == 1
                ? "One of the items is no longer available on this branch's menu. Please rebuild the order."
                : $"{unknown.Count} items are no longer available on this branch's menu. Please rebuild the order.";
            return RedirectToAction(nameof(Create), new { orderType = isTakeaway ? Takeaway : DineIn, reservationId });
        }

        // The grid hides anything that cannot be made, but the ingredients might have moved since the
        // page was drawn (another till, a delivery still being booked in). Catch it HERE so the cashier
        // fixes the bill on the spot instead of being refused at payment. Read-only — stock still only
        // moves when the bill is settled.
        var shortfall = await FindStockShortfallAsync(rid, cart);
        if (shortfall is not null)
        {
            TempData["ErrorMessage"] = shortfall;
            return RedirectToAction(nameof(Create), new { orderType = isTakeaway ? Takeaway : DineIn, reservationId });
        }

        // Optional link to a booking; starting an order for a confirmed booking seats the party.
        Reservation? reservation = null;
        if (reservationId is int resId)
        {
            reservation = await _db.Reservations
                .Include(r => r.ReservationTables)
                .FirstOrDefaultAsync(r => r.ReservationId == resId && r.RestaurantId == rid);

            if (reservation is null)
            {
                TempData["ErrorMessage"] = "That reservation was not found on this branch.";
                return RedirectToAction(nameof(Create));
            }

            if (reservation.Status is not ("Confirmed" or "Seated"))
            {
                TempData["ErrorMessage"] = $"{reservation.GuestName}'s reservation is {reservation.Status}, so an order cannot be opened on it.";
                return RedirectToAction(nameof(Create));
            }
        }

        // CRM: recognise the guest so this sale lands on their history. The phone number is the key
        // (uniqueness is per organisation); when the cashier typed none we inherit the customer the
        // booking already belongs to, so seating a known guest still links the bill to them.
        var customer = await _customers.FindOrCreateAsync(restaurant.OrgId, customerName, customerPhone, restaurantId: rid)
                       ?? await _customers.ForReservationAsync(restaurant.OrgId, reservation?.ReservationId);

        if (customer is { Status: not "Active" })
        {
            TempData["ErrorMessage"] = $"{customer.FullName} is blocked in the customer book — lift the block before billing them.";
            return RedirectToAction(nameof(Create), new { orderType = isTakeaway ? Takeaway : DineIn, reservationId });
        }

        // Dine-in orders need a real, free table; take-away orders never hold one.
        RestaurantTable? table = null;
        if (!isTakeaway)
        {
            var resolvedTableId = tableId ?? reservation?.ReservationTables.Select(rt => (int?)rt.TableId).FirstOrDefault();
            if (resolvedTableId is null)
            {
                TempData["ErrorMessage"] = "Choose a table for a dine-in order, or switch the order to take-away.";
                return RedirectToAction(nameof(Create), new { reservationId });
            }

            table = await _db.Tables.FirstOrDefaultAsync(t => t.TableId == resolvedTableId.Value && t.RestaurantId == rid);
            if (table is null)
            {
                TempData["ErrorMessage"] = "Please choose a valid table for this branch.";
                return RedirectToAction(nameof(Create), new { reservationId });
            }

            // Judge occupancy from live evidence (an open bill, or a seated booking still inside its
            // window) instead of the denormalised flag, so a stale "Occupied" row can never block a
            // sale on a table that is actually free.
            var busyTableIds = await TableOccupancy.BusyTableIdsAsync(_db, rid, DateTime.UtcNow);
            if (busyTableIds.Contains(table.TableId) && reservation is null)
            {
                TempData["ErrorMessage"] = $"{table.TableNumber} is already occupied. Free it or choose another table.";
                return RedirectToAction(nameof(Create), new { reservationId });
            }
        }

        var subtotal = Math.Round(cart.Sum(c => menu.First(m => m.MenuItemId == c.Id).Price * c.Qty), 2);
        if (discount < 0)
        {
            discount = 0m;
        }
        if (discount > subtotal)
        {
            TempData["ErrorMessage"] = $"The discount (₱{discount:N2}) cannot be more than the subtotal (₱{subtotal:N2}).";
            return RedirectToAction(nameof(Create), new { orderType = isTakeaway ? Takeaway : DineIn, reservationId });
        }

        var tax = Math.Round((subtotal - discount) * TaxRate, 2);
        var order = new Order
        {
            RestaurantId = rid,
            UserId = userId.Value,
            ReservationId = reservation?.ReservationId,
            TableId = table?.TableId,
            OrderNumber = await NextOrderNumberAsync(rid),
            OrderType = isTakeaway ? Takeaway : DineIn,
            Status = "Open",
            Subtotal = subtotal,
            Discount = Math.Round(discount, 2),
            Tax = tax,
            Total = Math.Round(subtotal - discount + tax, 2),
            CustomerId = customer?.CustomerId,
            // The typed name wins on the receipt; a blank one falls back to the CRM name so a known
            // guest never prints as anonymous.
            CustomerName = Clean(customerName, 100) ?? customer?.FullName,
            Notes = Clean(notes, 500),
            CreatedAt = DateTime.UtcNow
        };

        foreach (var line in cart)
        {
            var item = menu.First(m => m.MenuItemId == line.Id);
            order.Items.Add(new OrderItem
            {
                MenuItemId = item.MenuItemId,
                RestaurantId = rid,
                Qty = line.Qty,
                UnitPrice = item.Price,
                Subtotal = Math.Round(item.Price * line.Qty, 2)
            });
        }

        _db.Orders.Add(order);

        if (table is not null)
        {
            table.Status = "Occupied";
        }

        // Opening an order on a confirmed booking seats the party and holds its table.
        if (reservation is { Status: "Confirmed" })
        {
            reservation.Status = "Seated";
            foreach (var rt in reservation.ReservationTables)
            {
                var seatedTable = await _db.Tables.FindAsync(rt.TableId);
                if (seatedTable is not null) { seatedTable.Status = "Occupied"; }
            }
        }

        await _db.SaveChangesAsync();

        TempData["SuccessMessage"] = isTakeaway
            ? $"{order.OrderNumber} was created for take-away{(string.IsNullOrWhiteSpace(order.CustomerName) ? "." : $" ({order.CustomerName}).")}"
            : $"{order.OrderNumber} was created on {table!.TableNumber}.";
        return RedirectToAction(nameof(Details), new { id = order.OrderId });
    }

    // ---------------------------------------------------------------- bill

    /// <summary>The running bill / receipt for one order.</summary>
    public async Task<IActionResult> Details(int id)
    {
        var userId = _tenant.CurrentUserId;
        if (userId is null) { return Challenge(); }

        var restaurant = await _tenant.ResolveRestaurantAsync(userId.Value);
        if (restaurant is null)
        {
            ViewData["NoBranchMessage"] = await _tenant.GetNoOperableBranchMessageAsync(userId.Value);
            ViewData["ActiveMenu"] = "Orders";
            return View("NoBranch");
        }

        var rid = restaurant.RestaurantId;
        var bill = await BuildBillAsync(restaurant, id);
        if (bill is null)
        {
            TempData["ErrorMessage"] = "That order was not found on this branch.";
            return RedirectToAction(nameof(Index));
        }

        var order = bill.Order;

        ViewData["Restaurant"] = restaurant;
        ViewData["ActiveMenu"] = "Orders";

        bill.Menu = await LoadMenuAsync(rid);
        // Only a bill that can still change has anything to avail.
        bill.EligiblePromotions = order.Status is "Paid" or "Completed" or "Cancelled"
            ? new List<PromotionOption>()
            : await BuildPromotionOptionsAsync(rid, order.Items);

        // The guest's live loyalty position (null when the bill has no CRM customer on it).
        bill.Loyalty = await BuildLoyaltyPanelAsync(order);

        return View(bill);
    }

    /// <summary>
    /// The receipt as a picture of the server's own render.
    ///
    /// Deliberately an image and not a page: the bill screen is HTML, so a figure changed with
    /// "Inspect element" could be printed. This endpoint answers with an SVG built from the saved
    /// order, and the print sheet shows nothing but that image — the same approach as the goods
    /// receipt. No-store so a stale copy can never be handed back.
    /// </summary>
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> ReceiptImage(int id)
    {
        var userId = _tenant.CurrentUserId;
        if (userId is null) { return Challenge(); }

        var restaurant = await _tenant.ResolveRestaurantAsync(userId.Value);
        if (restaurant is null) { return NotFound(); }

        var bill = await BuildBillAsync(restaurant, id);
        if (bill is null) { return NotFound(); }

        var svg = ReceiptSheet.BuildSvg(bill);
        // charset=utf-8 is explicit on purpose: the slip carries ₱ and guests' names, and an image
        // response with no charset leaves the decoder guessing.
        return File(Encoding.UTF8.GetBytes(svg), "image/svg+xml; charset=utf-8");
    }

    /// <summary>
    /// The printing surface: the server-rendered picture of the receipt, scaled to fill one whole
    /// sheet of paper, sent straight to the printer. It carries no editable copy of the bill.
    /// </summary>
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> Print(int id)
    {
        var userId = _tenant.CurrentUserId;
        if (userId is null) { return Challenge(); }

        var restaurant = await _tenant.ResolveRestaurantAsync(userId.Value);
        if (restaurant is null)
        {
            TempData["ErrorMessage"] = await _tenant.GetNoOperableBranchMessageAsync(userId.Value)
                ?? "No branch assigned to your account.";
            return RedirectToAction(nameof(Index));
        }

        var bill = await BuildBillAsync(restaurant, id);
        if (bill is null)
        {
            TempData["ErrorMessage"] = "That order was not found on this branch.";
            return RedirectToAction(nameof(Index));
        }

        return View(bill);
    }

    /// <summary>
    /// Loads one bill of this branch with everything the receipt prints (items, table, cashier,
    /// booking, promotion). Shared by the bill page, the print sheet and the receipt image so all
    /// three can never show different figures.
    /// </summary>
    private async Task<CashierBillViewModel?> BuildBillAsync(Restaurant restaurant, int orderId)
    {
        var order = await _db.Orders
            .AsNoTracking()
            .Include(o => o.Items).ThenInclude(i => i.MenuItem)
            .Include(o => o.Table)
            .Include(o => o.User)
            .Include(o => o.Reservation)
            .Include(o => o.Promotion)
            .FirstOrDefaultAsync(o => o.OrderId == orderId && o.RestaurantId == restaurant.RestaurantId);

        if (order is null)
        {
            return null;
        }

        return new CashierBillViewModel
        {
            Restaurant = restaurant,
            Order = order,
            ReservationLabel = order.Reservation is null
                ? null
                : $"{order.Reservation.GuestName} · {order.Reservation.PartySize} guest(s)"
        };
    }

    /// <summary>
    /// Adds a line to an open bill (adds to the quantity when the dish is already on it and the
    /// kitchen has not finished that line yet).
    /// </summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> AddItem(int id, int menuItemId, int qty = 1)
    {
        var userId = _tenant.CurrentUserId;
        if (userId is null) { return Challenge(); }

        var restaurant = await _tenant.ResolveRestaurantAsync(userId.Value);
        if (restaurant is null)
        {
            TempData["ErrorMessage"] = await _tenant.GetNoOperableBranchMessageAsync(userId.Value)
                ?? "No branch assigned to your account.";
            return RedirectToAction(nameof(Index));
        }

        var rid = restaurant.RestaurantId;
        var order = await _db.Orders
            .Include(o => o.Items)
            .FirstOrDefaultAsync(o => o.OrderId == id && o.RestaurantId == rid);

        if (order is null)
        {
            TempData["ErrorMessage"] = "That order was not found on this branch.";
            return RedirectToAction(nameof(Index));
        }

        if (order.Status is "Paid" or "Completed" or "Cancelled")
        {
            TempData["ErrorMessage"] = $"{order.OrderNumber} is {order.Status.ToLowerInvariant()} — its bill can no longer be changed.";
            return RedirectToAction(nameof(Details), new { id });
        }

        var item = await _db.MenuItems
            .FirstOrDefaultAsync(m => m.MenuItemId == menuItemId && m.RestaurantId == rid && m.Status == "Active");
        if (item is null)
        {
            TempData["ErrorMessage"] = "That item is not on this branch's menu.";
            return RedirectToAction(nameof(Details), new { id });
        }

        qty = Math.Clamp(qty, 1, 999);

        // Refuse a line that would push the bill past what the ingredients can cover. Same guard as the
        // POS, so a bill can never be built here that would then be refused at payment with "not enough
        // ingredients". Read-only: nothing is deducted until the bill is settled.
        var proposed = order.Items
            .GroupBy(i => i.MenuItemId)
            .ToDictionary(g => g.Key, g => g.Sum(i => i.Qty));
        proposed[item.MenuItemId] = (proposed.TryGetValue(item.MenuItemId, out var alreadyOnBill) ? alreadyOnBill : 0) + qty;

        var shortfall = await FindStockShortfallAsync(
            rid, proposed.Select(pair => new CartLine(pair.Key, pair.Value)).ToList());
        if (shortfall is not null)
        {
            TempData["ErrorMessage"] = shortfall;
            return RedirectToAction(nameof(Details), new { id });
        }

        var line = order.Items.FirstOrDefault(i => i.MenuItemId == item.MenuItemId && KitchenTickets.IsPending(i));
        if (line is null)
        {
            // Either the dish is not on the bill yet, or the kitchen already finished the line it is
            // on. In that second case the extra portions are NEW work, so they get their own line —
            // merging them into the finished one would hide them from the kitchen board.
            line = new OrderItem
            {
                OrderId = order.OrderId,
                MenuItemId = item.MenuItemId,
                RestaurantId = rid,
                Qty = qty,
                UnitPrice = item.Price,
                Subtotal = Math.Round(item.Price * qty, 2)
            };
            order.Items.Add(line);
        }
        else
        {
            line.Qty += qty;
            line.Subtotal = Math.Round(line.UnitPrice * line.Qty, 2);
        }

        // The ticket is no longer finished: whatever the kitchen already cooked stays stamped as
        // ready, and the lines it still owes put the ticket back in front of it.
        var sentBackToKitchen = KitchenTickets.ReopenForNewLines(order);

        await _db.SaveChangesAsync();
        await RecalculateAsync(order);
        await _db.SaveChangesAsync();

        TempData["SuccessMessage"] = sentBackToKitchen
            ? $"{qty} × {item.MenuName} was added to {order.OrderNumber} — sent back to the kitchen."
            : $"{qty} × {item.MenuName} was added to {order.OrderNumber}.";
        return RedirectToAction(nameof(Details), new { id });
    }

    /// <summary>Removes one line from an open bill.</summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> RemoveItem(int id, int orderItemId)
    {
        var userId = _tenant.CurrentUserId;
        if (userId is null) { return Challenge(); }

        var restaurant = await _tenant.ResolveRestaurantAsync(userId.Value);
        if (restaurant is null)
        {
            TempData["ErrorMessage"] = await _tenant.GetNoOperableBranchMessageAsync(userId.Value)
                ?? "No branch assigned to your account.";
            return RedirectToAction(nameof(Index));
        }

        var order = await _db.Orders
            .Include(o => o.Items).ThenInclude(i => i.MenuItem)
            .FirstOrDefaultAsync(o => o.OrderId == id && o.RestaurantId == restaurant.RestaurantId);

        if (order is null)
        {
            TempData["ErrorMessage"] = "That order was not found on this branch.";
            return RedirectToAction(nameof(Index));
        }

        if (order.Status is "Paid" or "Completed" or "Cancelled")
        {
            TempData["ErrorMessage"] = $"{order.OrderNumber} is {order.Status.ToLowerInvariant()} — its bill can no longer be changed.";
            return RedirectToAction(nameof(Details), new { id });
        }

        var line = order.Items.FirstOrDefault(i => i.OrderItemId == orderItemId);
        if (line is null)
        {
            TempData["ErrorMessage"] = "That line is no longer on the bill.";
            return RedirectToAction(nameof(Details), new { id });
        }

        if (order.Items.Count == 1)
        {
            TempData["ErrorMessage"] = "A bill must keep at least one item — cancel the order instead.";
            return RedirectToAction(nameof(Details), new { id });
        }

        _db.OrderItems.Remove(line);
        await _db.SaveChangesAsync();
        await RecalculateAsync(order);
        await _db.SaveChangesAsync();

        TempData["SuccessMessage"] = $"{line.MenuItem.MenuName} was removed from {order.OrderNumber}.";
        return RedirectToAction(nameof(Details), new { id });
    }

    /// <summary>Sets the bill discount (tax is recomputed on the discounted subtotal).</summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SetDiscount(int id, decimal discount)
    {
        var userId = _tenant.CurrentUserId;
        if (userId is null) { return Challenge(); }

        var restaurant = await _tenant.ResolveRestaurantAsync(userId.Value);
        if (restaurant is null)
        {
            TempData["ErrorMessage"] = await _tenant.GetNoOperableBranchMessageAsync(userId.Value)
                ?? "No branch assigned to your account.";
            return RedirectToAction(nameof(Index));
        }

        var order = await _db.Orders
            .FirstOrDefaultAsync(o => o.OrderId == id && o.RestaurantId == restaurant.RestaurantId);

        if (order is null)
        {
            TempData["ErrorMessage"] = "That order was not found on this branch.";
            return RedirectToAction(nameof(Index));
        }

        if (order.Status is "Paid" or "Completed" or "Cancelled")
        {
            TempData["ErrorMessage"] = $"{order.OrderNumber} is {order.Status.ToLowerInvariant()} — its bill can no longer be changed.";
            return RedirectToAction(nameof(Details), new { id });
        }

        if (discount < 0)
        {
            TempData["ErrorMessage"] = "A discount cannot be negative.";
            return RedirectToAction(nameof(Details), new { id });
        }

        if (discount > order.Subtotal)
        {
            TempData["ErrorMessage"] = $"The discount (₱{discount:N2}) cannot be more than the subtotal (₱{order.Subtotal:N2}).";
            return RedirectToAction(nameof(Details), new { id });
        }

        order.Discount = Math.Round(discount, 2);

        // A hand-typed discount replaces any promotion or loyalty redemption: the bill carries one
        // discount, not a stack.
        order.PromotionId = null;
        order.PointsRedeemed = 0;

        order.Tax = Math.Round((order.Subtotal - order.Discount) * TaxRate, 2);
        order.Total = Math.Round(order.Subtotal - order.Discount + order.Tax, 2);
        await _db.SaveChangesAsync();

        TempData["SuccessMessage"] = order.Discount == 0
            ? $"The discount on {order.OrderNumber} was cleared."
            : $"A ₱{order.Discount:N2} discount was applied to {order.OrderNumber} — new total ₱{order.Total:N2}.";
        return RedirectToAction(nameof(Details), new { id });
    }

    /// <summary>
    /// Lets a guest avail one of the branch's running promotions. The promotion is priced against this
    /// bill, replaces whatever discount it already carries, and tax is recomputed on the discounted
    /// subtotal — so the amount the guest is asked to pay reflects the offer.
    /// </summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ApplyPromotion(int id, int promotionId)
    {
        var userId = _tenant.CurrentUserId;
        if (userId is null) { return Challenge(); }

        var restaurant = await _tenant.ResolveRestaurantAsync(userId.Value);
        if (restaurant is null)
        {
            TempData["ErrorMessage"] = await _tenant.GetNoOperableBranchMessageAsync(userId.Value)
                ?? "No branch assigned to your account.";
            return RedirectToAction(nameof(Index));
        }

        var rid = restaurant.RestaurantId;
        var order = await _db.Orders
            .Include(o => o.Items)
            .FirstOrDefaultAsync(o => o.OrderId == id && o.RestaurantId == rid);

        if (order is null)
        {
            TempData["ErrorMessage"] = "That order was not found on this branch.";
            return RedirectToAction(nameof(Index));
        }

        if (order.Status is "Paid" or "Completed" or "Cancelled")
        {
            TempData["ErrorMessage"] = $"{order.OrderNumber} is {order.Status.ToLowerInvariant()} — its bill can no longer be changed.";
            return RedirectToAction(nameof(Details), new { id });
        }

        var promotion = await _db.Promotions
            .Include(p => p.MenuItem)
            .FirstOrDefaultAsync(p => p.PromotionId == promotionId && p.RestaurantId == rid);

        if (promotion is null)
        {
            TempData["ErrorMessage"] = "That promotion does not belong to this branch.";
            return RedirectToAction(nameof(Details), new { id });
        }

        // A promotion that was switched off, or that is outside its schedule, is not on offer — refuse it
        // even if a stale page still lists it.
        var running = await PromotionService.RunningAsync(_db, rid, DateTime.UtcNow);
        if (running.All(p => p.PromotionId != promotion.PromotionId))
        {
            TempData["ErrorMessage"] = $"\"{promotion.PromotionName}\" is not running right now, so it cannot be applied.";
            return RedirectToAction(nameof(Details), new { id });
        }

        // Price it against the bill as it stands now (items may have changed since it was drawn).
        var lines = order.Items.Select(i => (i.MenuItemId, i.Subtotal)).ToList();
        var subtotal = Math.Round(lines.Sum(l => l.Subtotal), 2);
        var amount = PromotionService.AmountFor(promotion, lines);

        if (amount <= 0)
        {
            TempData["ErrorMessage"] = PromotionService.ExplainWhy(promotion, subtotal);
            return RedirectToAction(nameof(Details), new { id });
        }

        order.Subtotal = subtotal;
        order.PromotionId = promotion.PromotionId;
        order.PointsRedeemed = 0;
        order.Discount = amount;
        order.Tax = Math.Round((order.Subtotal - order.Discount) * TaxRate, 2);
        order.Total = Math.Round(order.Subtotal - order.Discount + order.Tax, 2);
        await _db.SaveChangesAsync();

        var label = string.IsNullOrWhiteSpace(promotion.Code)
            ? promotion.PromotionName
            : $"{promotion.PromotionName} ({promotion.Code})";
        TempData["SuccessMessage"] =
            $"{label} applied to {order.OrderNumber} — ₱{amount:N2} off, new total ₱{order.Total:N2}.";
        return RedirectToAction(nameof(Details), new { id });
    }

    /// <summary>
    /// Puts the guest's loyalty points against this bill. Only a RESERVATION: the points are not spent
    /// until the bill is paid (see <see cref="Pay(int, string, string, decimal?)"/>), so voiding an
    /// unpaid bill costs the guest nothing. Like a promotion it replaces whatever discount the bill
    /// already carried — one discount per bill. Posting 0 removes the redemption.
    /// </summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> RedeemPoints(int id, int points)
    {
        var userId = _tenant.CurrentUserId;
        if (userId is null) { return Challenge(); }

        var restaurant = await _tenant.ResolveRestaurantAsync(userId.Value);
        if (restaurant is null)
        {
            TempData["ErrorMessage"] = await _tenant.GetNoOperableBranchMessageAsync(userId.Value)
                ?? "No branch assigned to your account.";
            return RedirectToAction(nameof(Index));
        }

        var order = await _db.Orders
            .FirstOrDefaultAsync(o => o.OrderId == id && o.RestaurantId == restaurant.RestaurantId);

        if (order is null)
        {
            TempData["ErrorMessage"] = "That order was not found on this branch.";
            return RedirectToAction(nameof(Index));
        }

        if (order.Status is "Paid" or "Completed" or "Cancelled")
        {
            TempData["ErrorMessage"] = $"{order.OrderNumber} is {order.Status.ToLowerInvariant()} — its bill can no longer be changed.";
            return RedirectToAction(nameof(Details), new { id });
        }

        if (points < 0)
        {
            TempData["ErrorMessage"] = "Points cannot be negative.";
            return RedirectToAction(nameof(Details), new { id });
        }

        if (points == 0)
        {
            order.PointsRedeemed = 0;
            order.Discount = 0;
            order.Tax = Math.Round(order.Subtotal * TaxRate, 2);
            order.Total = Math.Round(order.Subtotal + order.Tax, 2);
            await _db.SaveChangesAsync();

            TempData["SuccessMessage"] = $"The loyalty redemption was removed from {order.OrderNumber} — new total ₱{order.Total:N2}.";
            return RedirectToAction(nameof(Details), new { id });
        }

        var problem = await _loyalty.RedemptionProblemAsync(order, points);
        if (problem is not null)
        {
            TempData["ErrorMessage"] = problem;
            return RedirectToAction(nameof(Details), new { id });
        }

        order.PointsRedeemed = points;
        order.PromotionId = null;
        order.Discount = Math.Min(LoyaltyPolicy.PesoFor(points), order.Subtotal);
        order.Tax = Math.Round((order.Subtotal - order.Discount) * TaxRate, 2);
        order.Total = Math.Round(order.Subtotal - order.Discount + order.Tax, 2);
        await _db.SaveChangesAsync();

        TempData["SuccessMessage"] =
            $"{points} loyalty point(s) = ₱{order.Discount:N2} off {order.OrderNumber} — new total ₱{order.Total:N2}.";
        return RedirectToAction(nameof(Details), new { id });
    }

    /// <summary>Cancels an unpaid order and releases its table.</summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Cancel(int id, string? reason = null)
    {
        var userId = _tenant.CurrentUserId;
        if (userId is null) { return Challenge(); }

        var restaurant = await _tenant.ResolveRestaurantAsync(userId.Value);
        if (restaurant is null)
        {
            TempData["ErrorMessage"] = await _tenant.GetNoOperableBranchMessageAsync(userId.Value)
                ?? "No branch assigned to your account.";
            return RedirectToAction(nameof(Index));
        }

        var order = await _db.Orders
            .FirstOrDefaultAsync(o => o.OrderId == id && o.RestaurantId == restaurant.RestaurantId);

        if (order is null)
        {
            TempData["ErrorMessage"] = "That order was not found on this branch.";
            return RedirectToAction(nameof(Index));
        }

        if (order.Status is "Paid" or "Completed")
        {
            TempData["ErrorMessage"] = $"{order.OrderNumber} is already settled — a paid bill cannot be cancelled.";
            return RedirectToAction(nameof(Details), new { id });
        }

        order.Status = "Cancelled";
        if (!string.IsNullOrWhiteSpace(reason))
        {
            order.Notes = Clean(reason, 500);
        }

        // Release the table, but never a table that a seated reservation is still holding.
        if (order.TableId.HasValue && order.ReservationId is null)
        {
            var table = await _db.Tables.FindAsync(order.TableId.Value);
            if (table is not null && table.Status == "Occupied")
            {
                table.Status = "Available";
            }
        }

        await _db.SaveChangesAsync();
        TempData["SuccessMessage"] = $"{order.OrderNumber} was cancelled.";
        return RedirectToAction(nameof(Index));
    }

    // ------------------------------------------------------------- payment

    /// <summary>Take-payment screen for a bill.</summary>
    public async Task<IActionResult> Pay(int id)
    {
        var userId = _tenant.CurrentUserId;
        if (userId is null) { return Challenge(); }

        var restaurant = await _tenant.ResolveRestaurantAsync(userId.Value);
        if (restaurant is null)
        {
            ViewData["NoBranchMessage"] = await _tenant.GetNoOperableBranchMessageAsync(userId.Value);
            ViewData["ActiveMenu"] = "Orders";
            return View("NoBranch");
        }

        var order = await _db.Orders
            .AsNoTracking()
            .Include(o => o.Items).ThenInclude(i => i.MenuItem)
            .Include(o => o.Table)
            .Include(o => o.Promotion)
            .FirstOrDefaultAsync(o => o.OrderId == id && o.RestaurantId == restaurant.RestaurantId);

        if (order is null)
        {
            TempData["ErrorMessage"] = "That order was not found on this branch.";
            return RedirectToAction(nameof(Index));
        }

        if (order.Status is "Paid" or "Completed")
        {
            TempData["ErrorMessage"] = $"{order.OrderNumber} has already been paid.";
            return RedirectToAction(nameof(Details), new { id });
        }

        if (order.Status == "Cancelled")
        {
            TempData["ErrorMessage"] = $"{order.OrderNumber} was cancelled — there is nothing to collect.";
            return RedirectToAction(nameof(Details), new { id });
        }

        ViewData["Restaurant"] = restaurant;
        ViewData["ActiveMenu"] = "Orders";

        var payment = new CashierPaymentViewModel
        {
            Restaurant = restaurant,
            Order = order,
            EligiblePromotions = await BuildPromotionOptionsAsync(restaurant.RestaurantId, order.Items),
            Loyalty = await BuildLoyaltyPanelAsync(order)
        };

        return View(payment);
    }

    /// <summary>
    /// Records the payment and completes the order. Ingredients are consumed first, so a
    /// shortage refuses the sale instead of taking money for food that cannot be made.
    /// </summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Pay(int id, string method, string? reference, decimal? tendered)
    {
        var userId = _tenant.CurrentUserId;
        if (userId is null) { return Challenge(); }

        var restaurant = await _tenant.ResolveRestaurantAsync(userId.Value);
        if (restaurant is null)
        {
            TempData["ErrorMessage"] = await _tenant.GetNoOperableBranchMessageAsync(userId.Value)
                ?? "No branch assigned to your account.";
            return RedirectToAction(nameof(Index));
        }

        var rid = restaurant.RestaurantId;
        var order = await _db.Orders
            .Include(o => o.Items)
            .FirstOrDefaultAsync(o => o.OrderId == id && o.RestaurantId == rid);

        if (order is null)
        {
            TempData["ErrorMessage"] = "That order was not found on this branch.";
            return RedirectToAction(nameof(Index));
        }

        if (order.Status is "Paid" or "Completed")
        {
            TempData["ErrorMessage"] = $"{order.OrderNumber} has already been paid.";
            return RedirectToAction(nameof(Details), new { id });
        }

        if (order.Status == "Cancelled")
        {
            TempData["ErrorMessage"] = $"{order.OrderNumber} was cancelled — there is nothing to collect.";
            return RedirectToAction(nameof(Details), new { id });
        }

        if (!CashierPaymentMethods.IsValid(method))
        {
            TempData["ErrorMessage"] = "Choose a payment method: cash, GCash, Maya or card.";
            return RedirectToAction(nameof(Pay), new { id });
        }

        method = CashierPaymentMethods.All.First(m => string.Equals(m, method, StringComparison.OrdinalIgnoreCase));
        reference = Clean(reference, 100);

        if (CashierPaymentMethods.NeedsReference(method) && string.IsNullOrWhiteSpace(reference))
        {
            TempData["ErrorMessage"] = $"Enter the {method} reference or approval number so the payment can be reconciled.";
            return RedirectToAction(nameof(Pay), new { id });
        }

        var change = 0m;
        if (CashierPaymentMethods.IsCash(method))
        {
            var received = tendered ?? order.Total;
            if (received < order.Total)
            {
                TempData["ErrorMessage"] = $"Cash received (₱{received:N2}) is less than the amount due (₱{order.Total:N2}).";
                return RedirectToAction(nameof(Pay), new { id });
            }
            change = Math.Round(received - order.Total, 2);
        }

        // Loyalty is settled WITH the payment: the ledger only moves when money actually changes hands.
        // Validated BEFORE the ingredients are consumed, so a guest whose balance no longer covers the
        // redemption is refused without deducting stock (or taking money) for a sale that cannot finish.
        var loyaltyEntries = new List<LoyaltyEntry>();
        if (order.CustomerId is not null)
        {
            var prepared = await _loyalty.PrepareSettlementAsync(order);
            if (prepared.Problem is not null)
            {
                TempData["ErrorMessage"] = prepared.Problem;
                return RedirectToAction(nameof(Pay), new { id });
            }

            loyaltyEntries = prepared.Entries;
        }

        // Completing the order consumes its recipe ingredients FEFO. Do this BEFORE recording
        // the payment so a shortage aborts the sale cleanly.
        InventoryStockService.ConsumptionResult? consumption = null;
        try
        {
            consumption = await _stock.ConsumeOrderAsync(rid, order.OrderId, userId.Value);
        }
        catch (InventoryStockService.InsufficientInventoryException ex)
        {
            TempData["ErrorMessage"] = $"{ex.Message} Nothing was charged for {order.OrderNumber}.";
            return RedirectToAction(nameof(Pay), new { id });
        }
        catch (InvalidOperationException ex)
        {
            TempData["ErrorMessage"] = $"{ex.Message} Nothing was charged for {order.OrderNumber}.";
            return RedirectToAction(nameof(Pay), new { id });
        }

        order.Status = "Completed";
        order.PaidAt = DateTime.UtcNow;
        order.PaymentMethod = method;
        order.PaymentReference = CashierPaymentMethods.IsCash(method) ? null : reference;

        // The points move in the SAME SaveChanges as the payment, so a settled bill and its loyalty
        // entries are written together — or not at all.
        if (loyaltyEntries.Count > 0)
        {
            _db.LoyaltyEntries.AddRange(loyaltyEntries);
        }

        // Free the table unless a reservation is still holding it.
        if (order.TableId.HasValue && order.ReservationId is null)
        {
            var table = await _db.Tables.FindAsync(order.TableId.Value);
            if (table is not null && table.Status == "Occupied")
            {
                table.Status = "Available";
            }
        }

        await _db.SaveChangesAsync();

        var suffix = consumption is { TotalQuantity: > 0 }
            ? $" Ingredients consumed: {consumption.TotalQuantity} unit(s), cost ₱{consumption.TotalCost:N2}."
            : string.Empty;

        // Tell the cashier what the guest's card did, so "points were taken" is never a surprise.
        var loyaltyNote = loyaltyEntries.Count == 0
            ? string.Empty
            : " " + string.Join(" ", loyaltyEntries.Select(e => e.Points > 0
                ? $"{e.Points} loyalty point(s) earned."
                : $"{Math.Abs(e.Points)} loyalty point(s) redeemed (−₱{e.PesoValue:N2})."));

        TempData["SuccessMessage"] = change > 0
            ? $"{order.OrderNumber} settled — ₱{order.Total:N2} by {method}, change ₱{change:N2}.{suffix}{loyaltyNote}"
            : $"{order.OrderNumber} settled — ₱{order.Total:N2} by {method}.{suffix}{loyaltyNote}";
        return RedirectToAction(nameof(Details), new { id });
    }

    // ------------------------------------------------------------ helpers

    private async Task<CashierPosViewModel> BuildPosAsync(Restaurant restaurant, int? reservationId)
    {
        var rid = restaurant.RestaurantId;

        // tables.Status is only cleared by an explicit Complete/Cancel/Pay, so a booking that was
        // seated but never closed out (or an old bill) left the table "Occupied" forever and the POS
        // stopped offering tables that are physically free. Recompute the flag from live evidence
        // before rendering the floor so the table picker tells the truth.
        await TableOccupancy.ReleaseStaleAsync(_db, rid, DateTime.UtcNow);

        var catalog = await LoadPosCatalogAsync(rid);

        var vm = new CashierPosViewModel
        {
            Restaurant = restaurant,
            ReservationId = reservationId,
            Menu = catalog.Sellable,
            UnavailableItems = catalog.Unavailable,
            AvailabilityJson = BuildAvailabilityJson(catalog),
            Tables = await _db.Tables.AsNoTracking()
                .Where(t => t.RestaurantId == rid)
                .OrderBy(t => t.TableNumber)
                .Select(t => new PosTableRow
                {
                    TableId = t.TableId,
                    TableNumber = t.TableNumber,
                    Capacity = t.Capacity,
                    Status = t.Status
                })
                .ToListAsync()
        };

        // Bookings that can still take an order: from yesterday onwards AND not already over. A booking
        // whose own window (its real end time, not a fixed two hours) has passed is no longer offered —
        // seating a party on it would ignore the length of stay it was taken for.
        var from = DateTime.UtcNow.Date.AddDays(-1);
        var utcNow = DateTime.UtcNow;
        var reservations = (await _db.Reservations.AsNoTracking()
                .Where(r => r.RestaurantId == rid
                            && (r.Status == "Confirmed" || r.Status == "Seated")
                            && r.StartAt >= from)
                .Include(r => r.ReservationTables).ThenInclude(rt => rt.Table)
                .OrderBy(r => r.StartAt)
                .Take(100)
                .ToListAsync())
            .Where(r => ReservationPolicy.EndOf(r.StartAt, r.EndAt) >= utcNow)
            .Take(50)
            .ToList();

        vm.Reservations = reservations.Select(r => new PosReservationRow
        {
            ReservationId = r.ReservationId,
            GuestName = r.GuestName,
            GuestPhone = r.GuestPhone,
            PartySize = r.PartySize,
            StartAt = r.StartAt,
            EndAt = ReservationPolicy.EndOf(r.StartAt, r.EndAt),
            Status = r.Status,
            TableLabel = string.Join(", ", r.ReservationTables.Select(rt => rt.Table?.TableNumber ?? "")),
            TableId = r.ReservationTables.Select(rt => (int?)rt.TableId).FirstOrDefault()
        }).ToList();

        return vm;
    }

    /// <summary>What the till can sell right now, what it cannot, and the stock behind both.</summary>
    private sealed record PosCatalog(
        List<PosMenuItemRow> Sellable,
        List<PosMenuItemRow> Unavailable,
        Dictionary<int, int> Stock);

    /// <summary>
    /// Builds the sellable menu plus the live ingredient maths behind it.
    ///
    /// NOTHING IS DEDUCTED HERE. The till only works out how many servings today's on-hand ingredients
    /// still allow, so the cashier can watch that estimate fall as the cart grows; the real deduction
    /// (FEFO) happens once, when the bill is settled — see <see cref="Pay"/>. Dishes the kitchen cannot
    /// make a single serving of are withheld from the grid (returned as
    /// <see cref="PosCatalog.Unavailable"/> with the reason) instead of being sold and then refused at
    /// billing with "cannot complete the order — not enough ingredients".
    /// </summary>
    private async Task<PosCatalog> LoadPosCatalogAsync(int restaurantId)
    {
        var items = await _db.MenuItems.AsNoTracking()
            .Where(m => m.RestaurantId == restaurantId && m.Status == "Active" && m.IsAvailable)
            .Include(m => m.Category)
            .OrderBy(m => m.MenuName)
            .ToListAsync();

        var stock = await LoadOnHandAsync(restaurantId);
        var recipes = await LoadRecipesAsync(restaurantId, items.Select(i => i.MenuItemId).ToList());
        var names = await LoadInventoryNamesAsync(restaurantId, recipes.Values.SelectMany(r => r.Keys));

        var sellable = new List<PosMenuItemRow>();
        var unavailable = new List<PosMenuItemRow>();

        foreach (var item in items)
        {
            var row = new PosMenuItemRow
            {
                MenuItemId = item.MenuItemId,
                Name = item.MenuName,
                Category = item.Category?.CategoryName ?? "Uncategorised",
                Price = item.Price,
                PreparationTime = item.PreparationTime,
                ImageUrl = MenuImages.For(item.MenuImg)
            };

            // A dish with no recipe consumes nothing, so the kitchen can always make it.
            if (recipes.TryGetValue(item.MenuItemId, out var recipe))
            {
                row.Recipe = recipe;

                // A serving is only makeable while EVERY ingredient still has enough; the scarcest wins.
                var portions = int.MaxValue;
                var limiting = (Name: "an ingredient", OnHand: 0, PerServing: 1);
                foreach (var (inventoryId, perServing) in recipe)
                {
                    var onHand = stock.TryGetValue(inventoryId, out var qty) ? qty : 0;
                    if (onHand / perServing < portions)
                    {
                        portions = onHand / perServing;
                        limiting = (names.TryGetValue(inventoryId, out var name) ? name : "an ingredient", onHand, perServing);
                    }
                }

                row.MaxPortions = Math.Max(0, portions);

                if (row.MaxPortions == 0)
                {
                    row.UnavailableReason = limiting.OnHand <= 0
                        ? $"{limiting.Name} is out of stock"
                        : $"only {limiting.OnHand} {limiting.Name} left and one serving needs {limiting.PerServing}";
                    unavailable.Add(row);
                    continue;
                }
            }

            sellable.Add(row);
        }

        return new PosCatalog(
            sellable.OrderBy(m => m.Category).ThenBy(m => m.Name).ToList(),
            unavailable.OrderBy(m => m.Category).ThenBy(m => m.Name).ToList(),
            stock);
    }

    /// <summary>
    /// The bill page's plain item picker: id, name and price only. Stock-aware selling lives on the POS
    /// (<see cref="LoadPosCatalogAsync"/>); adding a line to an existing bill is guarded separately in
    /// <see cref="AddItem"/>.
    /// </summary>
    private async Task<List<PosMenuItemRow>> LoadMenuAsync(int restaurantId)
    {
        var items = await _db.MenuItems.AsNoTracking()
            .Where(m => m.RestaurantId == restaurantId && m.Status == "Active" && m.IsAvailable)
            .Include(m => m.Category)
            .OrderBy(m => m.MenuName)
            .ToListAsync();

        return items
            .Select(m => new PosMenuItemRow
            {
                MenuItemId = m.MenuItemId,
                Name = m.MenuName,
                Category = m.Category?.CategoryName ?? "Uncategorised",
                Price = m.Price,
                PreparationTime = m.PreparationTime,
                ImageUrl = MenuImages.For(m.MenuImg)
            })
            .OrderBy(m => m.Category).ThenBy(m => m.Name)
            .ToList();
    }

    /// <summary>
    /// Serialises the ingredient maths for the browser so the till can subtract the cart from the
    /// estimate live. Presentation only — nothing here writes to the database.
    /// </summary>
    private static string BuildAvailabilityJson(PosCatalog catalog)
    {
        var all = catalog.Sellable.Concat(catalog.Unavailable).ToList();

        return JsonSerializer.Serialize(new
        {
            stock = catalog.Stock,
            recipes = all.ToDictionary(m => m.MenuItemId, m => m.Recipe),
            items = all.ToDictionary(m => m.MenuItemId, m => new { name = m.Name, reason = m.UnavailableReason })
        });
    }

    /// <summary>
    /// On-hand stock per inventory item = SUM(qty_remaining) of eligible batches (still holding stock,
    /// not expired). Deliberately the SAME rule the inventory service consumes by, so the till's estimate
    /// can never disagree with what billing will actually allow.
    /// </summary>
    private async Task<Dictionary<int, int>> LoadOnHandAsync(int restaurantId, IEnumerable<int>? inventoryIds = null)
    {
        var today = DateTime.UtcNow.Date;
        var query = _db.InventoryBatches.AsNoTracking()
            .Where(b => b.RestaurantId == restaurantId
                        && b.QtyRemaining > 0
                        && (b.ExpDate == null || b.ExpDate >= today));

        if (inventoryIds is not null)
        {
            var ids = inventoryIds.Distinct().ToList();
            query = query.Where(b => ids.Contains(b.InventoryId));
        }

        return await query
            .GroupBy(b => b.InventoryId)
            .Select(g => new { InventoryId = g.Key, Qty = g.Sum(b => b.QtyRemaining) })
            .ToDictionaryAsync(x => x.InventoryId, x => x.Qty);
    }

    /// <summary>Recipe per dish: inventory id → quantity consumed by one serving (zero lines ignored).</summary>
    private async Task<Dictionary<int, Dictionary<int, int>>> LoadRecipesAsync(int restaurantId, List<int> menuItemIds)
    {
        if (menuItemIds.Count == 0) { return new(); }

        var lines = await _db.MenuIngredients.AsNoTracking()
            .Where(mi => mi.RestaurantId == restaurantId && menuItemIds.Contains(mi.MenuItemId) && mi.QtyReq > 0)
            .Select(mi => new { mi.MenuItemId, mi.InventoryId, mi.QtyReq })
            .ToListAsync();

        return lines
            .GroupBy(l => l.MenuItemId)
            .ToDictionary(
                g => g.Key,
                g => g.GroupBy(l => l.InventoryId).ToDictionary(x => x.Key, x => x.Sum(y => y.QtyReq)));
    }

    private async Task<Dictionary<int, string>> LoadInventoryNamesAsync(int restaurantId, IEnumerable<int> inventoryIds)
    {
        var ids = inventoryIds.Distinct().ToList();
        if (ids.Count == 0) { return new(); }

        return await _db.InventoryItems.AsNoTracking()
            .Where(i => i.RestaurantId == restaurantId && ids.Contains(i.InventoryId))
            .ToDictionaryAsync(i => i.InventoryId, i => i.InventoryName);
    }

    /// <summary>
    /// Read-only check that the branch holds enough unexpired ingredients for everything in the cart.
    /// Returns the message to show the cashier, or null when the bill can be cooked. This mirrors exactly
    /// what consumption will demand when the bill is settled, so a stale page (or a second till) can never
    /// create an order that would be refused at payment. Nothing is deducted.
    /// </summary>
    private async Task<string?> FindStockShortfallAsync(int restaurantId, List<CartLine> cart)
    {
        var recipes = await LoadRecipesAsync(restaurantId, cart.Select(c => c.Id).Distinct().ToList());
        if (recipes.Count == 0) { return null; }

        var required = new Dictionary<int, int>();
        foreach (var line in cart)
        {
            if (!recipes.TryGetValue(line.Id, out var recipe)) { continue; }

            foreach (var (inventoryId, perServing) in recipe)
            {
                var needed = perServing * line.Qty;
                required[inventoryId] = required.TryGetValue(inventoryId, out var already) ? already + needed : needed;
            }
        }

        if (required.Count == 0) { return null; }

        var stock = await LoadOnHandAsync(restaurantId, required.Keys);
        var names = await LoadInventoryNamesAsync(restaurantId, required.Keys);

        foreach (var (inventoryId, needed) in required)
        {
            var onHand = stock.TryGetValue(inventoryId, out var qty) ? qty : 0;
            if (needed > onHand)
            {
                var name = names.TryGetValue(inventoryId, out var label) ? label : "an ingredient";
                return $"Not enough {name} for this bill — it needs {needed} but only {onHand} can be used. "
                    + "Remove the item or receive more stock first.";
            }
        }

        return null;
    }

    /// <summary>
    /// Recomputes Subtotal / Discount / Tax / Total from the lines stored in the database.
    /// Called after the line change has been saved so removed lines are already gone.
    /// </summary>
    private async Task RecalculateAsync(Order order)
    {
        var subtotals = await _db.OrderItems.AsNoTracking()
            .Where(i => i.OrderId == order.OrderId)
            .Select(i => i.Subtotal)
            .ToListAsync();

        order.Subtotal = Math.Round(subtotals.Sum(), 2);

        // A loyalty redemption is a fixed peso value, so it survives an item change — it is only ever
        // capped by the (possibly smaller) subtotal.
        if (order.PointsRedeemed > 0)
        {
            order.Discount = Math.Min(LoyaltyPolicy.PesoFor(order.PointsRedeemed), order.Subtotal);
        }

        if (order.Discount > order.Subtotal) { order.Discount = order.Subtotal; }
        order.Tax = Math.Round((order.Subtotal - order.Discount) * TaxRate, 2);
        order.Total = Math.Round(order.Subtotal - order.Discount + order.Tax, 2);
    }

    /// <summary>Next ORD-#### number for a branch (per-branch sequence, like the seeded orders).</summary>
    private async Task<string> NextOrderNumberAsync(int restaurantId)
    {
        var existing = await _db.Orders
            .Where(o => o.RestaurantId == restaurantId)
            .Select(o => o.OrderNumber)
            .ToListAsync();

        var highest = 0;
        foreach (var number in existing)
        {
            var match = Regex.Match(number ?? string.Empty, @"(\d+)\s*$");
            if (match.Success && int.TryParse(match.Groups[1].Value, out var value) && value > highest)
            {
                highest = value;
            }
        }

        highest++;
        var candidate = $"ORD-{highest:D4}";
        while (existing.Contains(candidate))
        {
            highest++;
            candidate = $"ORD-{highest:D4}";
        }

        return candidate;
    }

    private static string? Clean(string? value, int maxLength) =>
        string.IsNullOrWhiteSpace(value) ? null : InputSanitizer.SanitizeText(value, maxLength);

    /// <summary>
    /// The branch's running promotions priced against one bill, best offer first. Purely a calculation:
    /// nothing is applied to the order until the cashier picks one.
    /// </summary>
    private async Task<List<PromotionOption>> BuildPromotionOptionsAsync(int restaurantId, IEnumerable<OrderItem> items)
    {
        var lines = items.Select(i => (i.MenuItemId, i.Subtotal)).ToList();
        if (lines.Count == 0) { return new List<PromotionOption>(); }

        var options = new List<PromotionOption>();
        foreach (var promotion in await PromotionService.RunningAsync(_db, restaurantId, DateTime.UtcNow))
        {
            var amount = PromotionService.AmountFor(promotion, lines);
            if (amount <= 0) { continue; }

            options.Add(new PromotionOption
            {
                PromotionId = promotion.PromotionId,
                Name = promotion.PromotionName,
                Code = promotion.Code,
                DiscountType = promotion.DiscountType,
                DiscountValue = promotion.DiscountValue,
                Amount = amount
            });
        }

        return options.OrderByDescending(o => o.Amount).ThenBy(o => o.Name).ToList();
    }

    /// <summary>
    /// The guest's loyalty position for the bill screens — balance, what this bill is spending and what
    /// it will earn. Null when the bill has no CRM customer (an anonymous walk-in has no account).
    /// </summary>
    private async Task<LoyaltyPanel?> BuildLoyaltyPanelAsync(Order order)
    {
        if (order.CustomerId is not int customerId)
        {
            return null;
        }

        var customer = await _db.Customers.AsNoTracking()
            .Where(c => c.CustomerId == customerId)
            .Select(c => new { c.CustomerId, c.FirstName, c.LastName, c.Status })
            .FirstOrDefaultAsync();

        if (customer is null)
        {
            return null;
        }

        var netSpend = Math.Max(0m, Math.Round(order.Subtotal - order.Discount, 2));

        return new LoyaltyPanel
        {
            CustomerId = customer.CustomerId,
            CustomerName = string.IsNullOrWhiteSpace(customer.LastName)
                ? customer.FirstName
                : $"{customer.FirstName} {customer.LastName}",
            Blocked = !string.Equals(customer.Status, "Active", StringComparison.OrdinalIgnoreCase),
            Balance = await _loyalty.BalanceAsync(customerId),
            PointsRedeemed = order.PointsRedeemed,
            RedeemedValue = order.PointsRedeemed > 0 ? order.Discount : 0m,
            PointsToEarn = LoyaltyPolicy.PointsFor(netSpend)
        };
    }

    private sealed record CartLine(int Id, int Qty);

    /// <summary>Reads the POS cart JSON (<c>[{"id":1,"qty":2}]</c>) sent by the page.</summary>
    private static List<CartLine> ParseCart(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) { return new List<CartLine>(); }

        try
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Array) { return new List<CartLine>(); }

            var lines = new List<CartLine>();
            foreach (var element in document.RootElement.EnumerateArray())
            {
                if (element.ValueKind != JsonValueKind.Object) { continue; }

                var id = element.TryGetProperty("id", out var idElement) && idElement.TryGetInt32(out var parsedId)
                    ? parsedId : 0;
                var qty = element.TryGetProperty("qty", out var qtyElement) && qtyElement.TryGetInt32(out var parsedQty)
                    ? parsedQty : 0;

                if (id > 0 && qty > 0)
                {
                    lines.Add(new CartLine(id, Math.Clamp(qty, 1, 999)));
                }
            }

            return lines
                .GroupBy(l => l.Id)
                .Select(g => new CartLine(g.Key, Math.Clamp(g.Sum(x => x.Qty), 1, 999)))
                .ToList();
        }
        catch (JsonException)
        {
            return new List<CartLine>();
        }
    }
}
