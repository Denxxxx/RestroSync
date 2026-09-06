using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace RestroSync.Areas.Manager.Controllers;

[Authorize(Roles = "Manager")]
[Area("Manager")]
public class PurchasingController : Controller
{
    public IActionResult Index()
    {
        return View();
    }
}
