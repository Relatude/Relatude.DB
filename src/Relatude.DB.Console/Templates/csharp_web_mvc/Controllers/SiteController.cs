using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Mvc;
using Relatude.DB.Web;
using Relatude.DB.Web.Models;

namespace __NAMESPACE__.Controllers;

/// <summary>
/// The site's own routes, beside its pages. Users are IWebUser nodes with a password, made in the admin UI; a user
/// signs in with a username or e-mail address, and every page is then read as that user.
/// </summary>
public sealed class SiteController(RelatudeRequest current) : Controller {
    [HttpGet("/login")]
    public IActionResult Login(string? returnUrl = null) => View(model: returnUrl);

    [HttpPost("/login"), ValidateAntiForgeryToken]
    public async Task<IActionResult> Login(string? login, string? password, string? returnUrl = null) {
        var name = login?.Trim() ?? "";
        // usernames are stored lower-cased; e-mail addresses as they were typed
        var db = current.AdminDB;
        var user = db.Query<IWebUser>().Where(u => u.Username == name.ToLowerInvariant()).Execute().FirstOrDefault()
            ?? db.Query<IWebUser>().Where(u => u.Email == name.ToLowerInvariant()).Execute().FirstOrDefault()
            ?? db.Query<IWebUser>().Where(u => u.Email == name).Execute().FirstOrDefault();
        if (user == null || !user.Password.IsSet || !user.Password.Verify(password ?? "")) {
            ModelState.AddModelError("", "Wrong username, e-mail or password.");
            return View(model: returnUrl);
        }
        await HttpContext.SignInAsync(RelatudePrincipal.For(user, CookieAuthenticationDefaults.AuthenticationScheme));
        return LocalRedirect(string.IsNullOrEmpty(returnUrl) ? "/" : returnUrl);
    }

    [HttpPost("/logout"), ValidateAntiForgeryToken]
    public async Task<IActionResult> Logout() {
        await HttpContext.SignOutAsync();
        return Redirect("/");
    }

    [HttpGet("/error"), ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
    public IActionResult Error() => View();
}
