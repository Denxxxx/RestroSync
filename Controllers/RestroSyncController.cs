using Microsoft.AspNetCore.Mvc;

namespace RestroSync.Controllers;

public class RestroSyncController : Controller
{
    [HttpGet]
    public IActionResult Login()
    {
        return View();
    }

    [HttpGet]
    public IActionResult Dashboard()
    {
        return View();
    }

    [HttpGet]
    public IActionResult ManageUsers()
    {
        return View();
    }
}
