using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace RestroSync.Areas.Manager.Controllers;

[Authorize(Roles = "Manager,Owner")]
[Area("Manager")]
public class CustomersController : Controller
{
    public IActionResult Index()
    {
        return View();
    }
}
