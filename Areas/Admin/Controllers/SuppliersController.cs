using Microsoft.AspNetCore.Mvc;

namespace RestroSync.Areas.Admin.Controllers;

[Area("Admin")]
public class SuppliersController : Controller
{
    public IActionResult Index()
    {
        return View();
    }
}
