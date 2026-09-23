using System.Globalization;
using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using RestroSync.Data;
using RestroSync.Models;
using RestroSync.Models.ViewModels;
using RestroSync.Services;

namespace RestroSync.Areas.Manager.Controllers;

/// <summary>
/// Sales reporting for the manager's branch over a date window: revenue/order KPIs,
/// a day-by-day trend, the top selling items and revenue mixes by category, order
/// type and payment method. The report can be downloaded as a PDF (QuestPDF) or CSV.
/// </summary>
[Authorize(Roles = "Manager,Owner")]
[Area("Manager")]
public class ReportsController : Controller
{
    private readonly AppDbContext _db;
    private readonly TenantService _tenant;
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly ReportPdfService _pdf;

    public ReportsController(AppDbContext db, TenantService tenant, UserManager<ApplicationUser> userManager, ReportPdfService pdf)
    {
        _db = db;
        _tenant = tenant;
        _userManager = userManager;
        _pdf = pdf;
    }

    public async Task<IActionResult> Index(DateTime? from, DateTime? to)
    {
        var userId = _tenant.CurrentUserId;
        if (userId is null)
        {
            return Challenge();
        }

        var restaurant = await _tenant.ResolveRestaurantAsync(userId.Value);
        if (restaurant is null)
        {
            ViewData["NoBranchMessage"] = await _tenant.GetNoOperableBranchMessageAsync(userId.Value);
            return View("NoBranch");
        }

        var model = await BuildReportAsync(restaurant, from, to);
        return View(model);
    }

    /// <summary>Downloads the current report as a PDF.</summary>
    public async Task<IActionResult> ExportPdf(DateTime? from, DateTime? to)
    {
        var userId = _tenant.CurrentUserId;
        if (userId is null)
        {
            return Challenge();
        }

        var restaurant = await _tenant.ResolveRestaurantAsync(userId.Value);
        if (restaurant is null)
        {
            return RedirectToAction(nameof(Index));
        }

        var model = await BuildReportAsync(restaurant, from, to);
        var user = await _userManager.FindByIdAsync(userId.Value.ToString());
        var bytes = _pdf.BuildSalesReport(model, user?.FullName ?? User.Identity?.Name ?? "Manager");

        var fileName = $"restrosync-{Slug(restaurant.RestaurantName)}-{model.From:yyyyMMdd}-{model.To:yyyyMMdd}.pdf";
        return File(bytes, "application/pdf", fileName);
    }

    /// <summary>Downloads the report's raw numbers as CSV (opens in Excel/Sheets).</summary>
    public async Task<IActionResult> ExportCsv(DateTime? from, DateTime? to)
    {
        var userId = _tenant.CurrentUserId;
        if (userId is null)
        {
            return Challenge();
        }

        var restaurant = await _tenant.ResolveRestaurantAsync(userId.Value);
        if (restaurant is null)
        {
            return RedirectToAction(nameof(Index));
        }

        var model = await BuildReportAsync(restaurant, from, to);
        var csv = new StringBuilder();

        csv.AppendLine("RestroSync sales report");
        csv.AppendLine($"Branch,{Csv(restaurant.RestaurantName)}");
        csv.AppendLine($"Period,{model.From:yyyy-MM-dd},{model.To:yyyy-MM-dd}");
        csv.AppendLine();
        csv.AppendLine("Summary");
        csv.AppendLine($"Revenue,{model.Revenue:0.00}");
        csv.AppendLine($"Orders,{model.OrderCount}");
        csv.AppendLine($"Average order value,{model.AverageOrderValue:0.00}");
        csv.AppendLine($"Items sold,{model.ItemsSold}");
        csv.AppendLine($"Discounts,{model.DiscountTotal:0.00}");
        csv.AppendLine($"Tax collected,{model.TaxTotal:0.00}");
        csv.AppendLine($"Cancelled orders,{model.CancelledCount}");
        csv.AppendLine();
        csv.AppendLine("Sales by day");
        csv.AppendLine("Date,Orders,Revenue");
        foreach (var day in model.ByDay)
        {
            csv.AppendLine($"{day.Day:yyyy-MM-dd},{day.Orders},{day.Revenue:0.00}");
        }
        csv.AppendLine();
        csv.AppendLine("Top selling items");
        csv.AppendLine("Item,Category,Qty,Revenue");
        foreach (var item in model.TopItems)
        {
            csv.AppendLine($"{Csv(item.Name)},{Csv(item.CategoryName)},{item.QtySold},{item.Revenue:0.00}");
        }

        var fileName = $"restrosync-{Slug(restaurant.RestaurantName)}-{model.From:yyyyMMdd}-{model.To:yyyyMMdd}.csv";
        return File(Encoding.UTF8.GetBytes(csv.ToString()), "text/csv", fileName);
    }

    // ---------------------------------------------------------------- helpers

    private async Task<ManagerReportsViewModel> BuildReportAsync(Restaurant restaurant, DateTime? from, DateTime? to)
    {
        var today = DateTime.UtcNow.Date;
        var fromDate = (from?.Date ?? today.AddDays(-29));
        var toDate = (to?.Date ?? today);
        if (toDate < fromDate)
        {
            (fromDate, toDate) = (toDate, fromDate);
        }

        var start = DateTime.SpecifyKind(fromDate, DateTimeKind.Utc);
        var endExclusive = DateTime.SpecifyKind(toDate.AddDays(1), DateTimeKind.Utc);
        var rid = restaurant.RestaurantId;

        var orders = await _db.Orders
            .AsNoTracking()
            .Where(o => o.RestaurantId == rid && o.CreatedAt >= start && o.CreatedAt < endExclusive)
            .Include(o => o.Items).ThenInclude(i => i.MenuItem).ThenInclude(m => m.Category)
            .ToListAsync();

        var paid = orders.Where(o => o.Status is "Paid" or "Completed").ToList();
        var cancelled = orders.Count(o => o.Status == "Cancelled");
        var selling = orders.Where(o => o.Status != "Cancelled").ToList();

        var model = new ManagerReportsViewModel
        {
            Restaurant = restaurant,
            From = fromDate,
            To = toDate,
            Revenue = paid.Sum(o => o.Total),
            OrderCount = selling.Count,
            DiscountTotal = selling.Sum(o => o.Discount),
            TaxTotal = paid.Sum(o => o.Tax),
            CancelledCount = cancelled
        };

        model.ItemsSold = selling.SelectMany(o => o.Items).Sum(i => i.Qty);
        model.AverageOrderValue = selling.Count == 0 ? 0 : selling.Sum(o => o.Total) / selling.Count;

        var itemGroups = selling
            .SelectMany(o => o.Items)
            .GroupBy(i => new { i.MenuItemId, Name = i.MenuItem.MenuName, Category = i.MenuItem.Category.CategoryName })
            .Select(g => new ReportItemRow
            {
                Name = g.Key.Name,
                CategoryName = g.Key.Category,
                QtySold = g.Sum(i => i.Qty),
                Revenue = g.Sum(i => i.Subtotal)
            })
            .OrderByDescending(r => r.Revenue)
            .ToList();
        model.TopItems = itemGroups.Take(15).ToList();

        model.ByCategory = selling
            .SelectMany(o => o.Items)
            .GroupBy(i => i.MenuItem.Category.CategoryName)
            .Select(g => new ReportMixRow { Label = g.Key, Count = g.Sum(i => i.Qty), Amount = g.Sum(i => i.Subtotal) })
            .OrderByDescending(r => r.Amount)
            .ToList();

        model.ByOrderType = selling
            .GroupBy(o => string.IsNullOrWhiteSpace(o.OrderType) ? "Dine-in" : o.OrderType)
            .Select(g => new ReportMixRow { Label = g.Key, Count = g.Count(), Amount = g.Sum(o => o.Total) })
            .OrderByDescending(r => r.Count)
            .ToList();

        model.ByPaymentMethod = paid
            .GroupBy(o => string.IsNullOrWhiteSpace(o.PaymentMethod) ? "Unspecified" : o.PaymentMethod!)
            .Select(g => new ReportMixRow { Label = g.Key, Count = g.Count(), Amount = g.Sum(o => o.Total) })
            .OrderByDescending(r => r.Count)
            .ToList();

        // Day-by-day trend across the whole window (zero-filled so gaps are visible).
        model.ByDay = Enumerable.Range(0, model.DayCount)
            .Select(offset => fromDate.AddDays(offset))
            .Select(day =>
            {
                var dayOrders = selling.Where(o => o.CreatedAt.ToLocalTime().Date == day).ToList();
                return new ReportDayRow
                {
                    Day = day,
                    Orders = dayOrders.Count,
                    Revenue = dayOrders.Where(o => o.Status is "Paid" or "Completed").Sum(o => o.Total)
                };
            })
            .ToList();

        return model;
    }

    private static string Slug(string value)
    {
        var chars = value.ToLowerInvariant()
            .Select(c => char.IsLetterOrDigit(c) ? c : '-')
            .ToArray();
        var slug = new string(chars);
        while (slug.Contains("--"))
        {
            slug = slug.Replace("--", "-");
        }
        return slug.Trim('-');
    }

    private static string Csv(string value) =>
        value.Contains(',') || value.Contains('"')
            ? $"\"{value.Replace("\"", "\"\"")}\""
            : value;
}
