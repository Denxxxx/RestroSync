using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace RestroSync.Areas.Admin.Controllers;

[Authorize(Roles = "Admin")]
[Area("Admin")]
public class PromotionsController : Controller
{
    public IActionResult Index()
    {
        return View();
    }
}
