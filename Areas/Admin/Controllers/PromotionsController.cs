using Microsoft.AspNetCore.Mvc;

namespace RestroSync.Areas.Admin.Controllers;

[Area("Admin")]
public class PromotionsController : Controller
{
    public IActionResult Index()
    {
        return View();
    }
}
