using Microsoft.AspNetCore.Mvc;

namespace RestroSync.Areas.Admin.Controllers;

[Area("Admin")]
public class ReportsController : Controller
{
    public IActionResult Index()
    {
        return View();
    }
}
