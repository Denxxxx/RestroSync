using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace RestroSync.Areas.Manager.Controllers;

[Authorize(Roles = "Manager")]
[Area("Manager")]
public class InventoryController : Controller
{
    public IActionResult Index()
    {
        return View();
    }
}
