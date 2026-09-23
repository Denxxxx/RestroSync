using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using RestroSync.Data;
using RestroSync.Models;
using RestroSync.Models.ViewModels;

namespace RestroSync.Areas.Admin.Controllers;

[Authorize(Roles = "PlatformAdmin")]
[Area("Admin")]
public class OrganizationsController : Controller
{
    private readonly AppDbContext _db;

    public OrganizationsController(AppDbContext db)
    {
        _db = db;
    }

    public async Task<IActionResult> Index(string? status, string? search, int page = 1, int pageSize = 10)
    {
        var query = _db.Organizations.AsNoTracking();

        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim().ToLower();
            query = query.Where(o => o.OrgName.ToLower().Contains(term) || o.Slug.ToLower().Contains(term));
        }

        if (!string.IsNullOrWhiteSpace(status) && status != "All")
        {
            query = query.Where(o => o.Status == status);
        }

        var total = await query.CountAsync();

        var safePageSize = pageSize <= 0 ? 10 : Math.Min(pageSize, 100);
        var totalPages = Math.Max(1, (int)Math.Ceiling(total / (double)safePageSize));
        var safePage = Math.Clamp(page, 1, totalPages);

        var orgs = await query
            .OrderByDescending(o => o.CreatedAt)
            .Skip((safePage - 1) * safePageSize)
            .Take(safePageSize)
            .ToListAsync();

        var memberGroups = await _db.OrganizationMembers
            .Where(m => m.Role == "Owner")
            .Select(m => new { m.OrgId, m.UserId })
            .ToListAsync();
        var users = await _db.Users.AsNoTracking().ToDictionaryAsync(u => u.Id);

        var branchCounts = await _db.Restaurants
            .GroupBy(r => r.OrgId)
            .Select(g => new { OrgId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.OrgId, x => x.Count);

        var items = orgs.Select(o =>
        {
            var owner = memberGroups.FirstOrDefault(m => m.OrgId == o.OrgId);
            users.TryGetValue(owner?.UserId ?? 0, out var u);
            return new OrganizationListItem
            {
                Org = o,
                BranchCount = branchCounts.TryGetValue(o.OrgId, out var c) ? c : 0,
                MemberCount = memberGroups.Count(m => m.OrgId == o.OrgId),
                OwnerEmail = u?.Email,
                OwnerName = u is null ? null : $"{u.FirstName} {u.LastName}".Trim()
            };
        }).ToList();

        return View(new OrganizationsIndexViewModel
        {
            Items = items,
            Search = search,
            StatusFilter = status,
            TotalCount = total,
            Page = safePage,
            PageSize = safePageSize
        });
    }

    public async Task<IActionResult> Details(int id)
    {
        var org = await _db.Organizations
            .AsNoTracking()
            .Include(o => o.Restaurants)
            .Include(o => o.Members)
                .ThenInclude(m => m.User)
            .FirstOrDefaultAsync(o => o.OrgId == id);

        if (org is null)
        {
            TempData["ErrorMessage"] = "Organization not found.";
            return RedirectToAction(nameof(Index));
        }

        return View(org);
    }

    /// <summary>Activates or suspends a tenant organisation (billing state is untouched).</summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ToggleStatus(int id)
    {
        var org = await _db.Organizations.FindAsync(id);
        if (org is null)
        {
            TempData["ErrorMessage"] = "Organization not found.";
            return RedirectToAction(nameof(Index));
        }

        org.Status = org.Status == "Suspended" ? "Active" : "Suspended";
        await _db.SaveChangesAsync();

        TempData["SuccessMessage"] =
            org.Status == "Active"
                ? $"\"{org.OrgName}\" has been reactivated."
                : $"\"{org.OrgName}\" has been suspended. Its branches are now blocked for staff sign-in.";
        return RedirectToAction(nameof(Index));
    }
}
