using Microsoft.AspNetCore.Authentication.Cookies;
using Relatude.DB.Web;
using Relatude.DB.Web.Models;
using __NAMESPACE__.Data;
using __NAMESPACE__.Relatude.Models;

var builder = WebApplication.CreateBuilder(args);

// Relatude.DB is configured by Relatude.Settings/relatude.db.json, which names __NAMESPACE__.Relatude.Models as a
// datamodel source: the page types there become node types when the app starts.
builder.AddRelatudeDB(o => {
    o.OnDatamodelInit = (dm, _) => dm.AddWebModel(); // pages, the page tree, templates, users and groups
    // URLs follow the page tree (/about, /news/hello), below the sites, and "/" shows a site's start page
    o.CreateUrlManager = _ => SiteUrls.Manager();
    o.OnStoreOpen = Seed.IfEmpty; // a home page and a page below it, the first time
});

// Every page renders by its type: the closest type with a view wins.
builder.AddRelatudeWeb()
    .AddMvcRendering()
    .AddRendering(o => o
        .RenderRazorView<IHomePage>("Home")
        .RenderRazorView<IPage>("Page"));

// Tools for an AI agent working on this project (.mcp.json), at /relatude.db/mcp: in Development, from this computer only.
builder.AddRelatudeAgents();

// Sign-in with a cookie (Controllers/SiteController.cs). Each request reads the database as the signed-in user,
// so a page whose read access names a group the user is not in is not there for anyone else.
builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(o => {
        o.LoginPath = "/login";
        o.AccessDeniedPath = "/login";   // a signed-in user turned away may sign in as someone else
    });

var app = builder.Build();

app.UseRelatudeWeb();                    // opens the database; the admin UI and its API on /relatude.db
if (!app.Environment.IsDevelopment()) app.UseExceptionHandler("/error");
app.UseHttpsRedirection();
app.UseStaticFiles();                    // wwwroot: css, images, scripts
app.UseAuthentication();
app.MapControllers();                    // the site's own routes: /login, /logout, /error
app.MapRelatudeWeb();                    // every page in the tree by its URL, and the files stored in the database

app.Run();
