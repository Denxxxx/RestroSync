using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using RestroSync.Data;
using RestroSync.Models.ViewModels;
using RestroSync.Services;

namespace RestroSync.Areas.Admin.Controllers;

[Authorize(Roles = "PlatformAdmin")]
[Area("Admin")]
public class DashboardController : Controller
{
    private readonly AppDbContext _db;

    public DashboardController(AppDbContext db)
    {
        _db = db;
    }

    public async Task<IActionResult> Index()
    {
        var orgs = await _db.Organizations.AsNoTracking().ToListAsync();

        var active = orgs.Where(o => o.Status == "Active").ToList();
        var pending = orgs.Where(o => o.Status == "Pending").Count();
        var suspended = orgs.Where(o => o.Status == "Suspended").Count();

        var totalRestaurants = await _db.Restaurants.CountAsync();
        var totalStaffSeats = await _db.RestaurantMembers.CountAsync();

        // Simple MRR estimate from the plan catalogue (monthly price of active orgs).
        var mrr = active.Sum(o => Plans.Find(o.Plan)?.MonthlyPrice ?? 0);

        // Per-plan split.
        var planBreakdown = Plans.All
            .Select(p => new PlanCountRow { Key = p.Key, Name = p.Name, Active = active.Count(o => o.Plan == p.Key) })
            .ToList();

        // Owner email per org for the recent-signups panel.
        var ownerEmails = await _db.OrganizationMembers
            .Where(m => m.Role == "Owner")
            .GroupBy(m => m.OrgId)
            .Select(g => new { OrgId = g.Key, Email = g.OrderBy(x => x.CreatedAt).Select(x => x.User.Email).FirstOrDefault() })
            .ToDictionaryAsync(x => x.OrgId, x => x.Email);

        var recent = orgs
            .OrderByDescending(o => o.CreatedAt)
            .Take(6)
            .Select(o => new RecentOrganization
            {
                OrgId = o.OrgId,
                OrgName = o.OrgName,
                Plan = o.Plan,
                Status = o.Status,
                CreatedAt = o.CreatedAt,
                OwnerEmail = ownerEmails.TryGetValue(o.OrgId, out var e) ? e ?? "—" : "—"
            })
            .ToList();

        ViewData["TotalOrganizations"] = orgs.Count;
        ViewData["ActiveOrganizations"] = active.Count;
        ViewData["PendingOrganizations"] = pending;
        ViewData["SuspendedOrganizations"] = suspended;
        ViewData["TotalRestaurants"] = totalRestaurants;
        ViewData["TotalStaffSeats"] = totalStaffSeats;
        ViewData["Mrr"] = mrr;
        ViewData["PlanBreakdown"] = planBreakdown;
        ViewData["Recent"] = recent;
        return View();
    }
}
