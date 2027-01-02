using Relatude.DB.Web;

var builder = WebApplication.CreateBuilder(args);

// Relatude.DB is configured by Relatude.Settings/relatude.db.json. Model classes live in the
// WebAppEmpty.Relatude.Models namespace (see Relatude.Models/README.md) and become node types when the app starts.
// AddRelatudeWeb adds it with the request as Relatude reads it (RelatudeRequest) and the URLs of stored files.
builder.AddRelatudeWeb();

// Tools for an AI agent working on this project (.mcp.json), at /relatude.db/mcp: in Development, from this computer only.
builder.AddRelatudeAgents();

var app = builder.Build();

app.UseRelatudeWeb();                      // opens the database; admin UI and its API on /relatude.db
app.UseHttpsRedirection();
app.UseDefaultFiles();
app.UseStaticFiles();                      // the built client in wwwroot (see Client/vite.config.ts)

// Routing goes here, by hand, after the static files above. UseRelatudeDB registers the admin
// endpoints, and unless the application calls UseRouting itself WebApplication inserts it at the very
// start of the pipeline instead. The catch-all MapFallbackToFile below would then match every
// non-/api request before UseStaticFiles is reached, and the static file middleware skips itself
// whenever an endpoint is already selected - serving index.html for the client's own js and css.
app.UseRouting();

// API endpoints. The client calls them same-origin under /api. Inject RelatudeRequest to reach the
// database: current.VisitorDB reads as the visitor (the signed-in user, else anonymous), so read access applies;
// current.AdminDB reads with no access checks. Both have Query<T>(), Get<T>(id), Insert(node), Update(node), Delete(id).
app.MapGet("/api/hello", (RelatudeRequest current) => new {
    Message = "Hello from WebApp.Empty!",
    Utc = DateTime.UtcNow,
    NodesInDatabase = current.VisitorDB.Count(),
});

// Files stored in FileValue properties, by the URLs the database gives them (current.GetUrl(file))
app.MapRelatudeWeb();

// Client side routes resolve to the SPA in production; /api paths still return 404 when unknown.
app.MapFallbackToFile("{*path:regex(^(?!api/).*$)}", "index.html");

app.Run();
