using System.Collections.Concurrent;
using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Relatude.DB.Cli.Ui;

/// <summary>
/// "relatude ui": a page in the browser over a small server on this machine, on the loopback address alone. The page
/// gets a token in its address's fragment and sends it with every call; a call without it, or for another host name
/// (a site that resolves its name to 127.0.0.1), is refused. The personal key stays in this process and the tool's
/// own file: the page is told only its last four characters.
/// </summary>
public sealed class UiServer : IAsyncDisposable {
    public const string TokenHeader = "X-Relatude-Token";
    readonly string _token = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(24));
    readonly ConcurrentDictionary<Guid, PublishJob> _jobs = new();
    readonly string _folder;
    readonly string _defaultService;
    readonly Func<string, string, HostingClient> _clientOf;
    string? _project;
    WebApplication? _app;

    public UiServer(string folder, string defaultService, Func<string, string, HostingClient>? clientOf = null) {
        _folder = folder;
        _defaultService = defaultService.TrimEnd('/');
        _clientOf = clientOf ?? ((service, key) => new HostingClient(service, key));
        var candidates = LocalProject.Candidates(folder);
        _project = candidates.FirstOrDefault();
    }

    public string Address { get; private set; } = "";
    /// <summary>The address to open: the page with its token.</summary>
    public string PageAddress => Address + "/#token=" + _token;
    public string Token => _token;

    public async Task StartAsync(int port) {
        var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions { ContentRootPath = AppContext.BaseDirectory, EnvironmentName = "Production" });
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(k => k.Listen(IPAddress.Loopback, port));
        builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase);
        var app = builder.Build();
        app.Use(guard);
        map(app);
        await app.StartAsync();
        var bound = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
        Address = "http://127.0.0.1:" + new Uri(bound).Port;
        _app = app;
    }

    public Task WaitForShutdownAsync(CancellationToken ct) => _app!.WaitForShutdownAsync(ct);

    public async ValueTask DisposeAsync() {
        foreach (var job in _jobs.Values) job.Cancel();
        if (_app is not null) await _app.DisposeAsync();
    }

    async Task guard(HttpContext http, Func<Task> next) {
        var port = http.Connection.LocalPort;
        var host = http.Request.Host;
        if (host.Port != port || host.Host is not ("127.0.0.1" or "localhost")) {
            http.Response.StatusCode = 400;
            await http.Response.WriteAsync("This page is for 127.0.0.1 alone.");
            return;
        }
        http.Response.Headers["X-Content-Type-Options"] = "nosniff";
        http.Response.Headers["Referrer-Policy"] = "no-referrer";
        if (http.Request.Path.StartsWithSegments("/api")) {
            var given = http.Request.Headers[TokenHeader].ToString();
            var origin = http.Request.Headers.Origin.ToString();
            var sameOrigin = origin.Length == 0 || origin == "http://" + host.Value;
            if (!sameOrigin || !CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(given), Encoding.UTF8.GetBytes(_token))) {
                http.Response.StatusCode = 403;
                await http.Response.WriteAsJsonAsync(new { reason = "Open the page at the address relatude ui printed." });
                return;
            }
            http.Response.Headers.CacheControl = "no-store";
        }
        await next();
    }

    void map(WebApplication app) {
        app.MapGet("/", () => page("index.html", "text/html; charset=utf-8"));
        app.MapGet("/app.js", () => page("app.js", "text/javascript; charset=utf-8"));
        app.MapGet("/app.css", () => page("app.css", "text/css; charset=utf-8"));

        var api = app.MapGroup("/api");
        api.MapGet("/state", () => Results.Ok(state()));
        api.MapPost("/project", (ProjectBody body) => {
            var full = body.File is { Length: > 0 } f ? Path.GetFullPath(f) : null;
            if (full is null || !LocalProject.Candidates(_folder).Contains(full, StringComparer.OrdinalIgnoreCase)) return refuse(400, "That project is not one of this folder's.");
            _project = full;
            return Results.Ok(state());
        });
        api.MapPost("/connect", (ConnectBody body, CancellationToken ct) => guarded(async () => {
            var service = cleanService(body.Service);
            var key = (body.Key ?? "").Trim();
            if (!key.StartsWith("rdbk_", StringComparison.Ordinal)) return refuse(400, "A personal key starts with rdbk_. Make one in the portal under Hosting, Keys.");
            using (var client = _clientOf(service, key)) await client.OverviewAsync(ct);
            ToolConfig.Change(c => {
                c.Service = service;
                c.Keys[ToolConfig.ServiceKey(service)] = key;
            });
            return Results.Ok(state());
        }));
        api.MapPost("/disconnect", () => {
            var service = currentService();
            ToolConfig.Change(c => c.Keys.Remove(ToolConfig.ServiceKey(service)));
            return Results.Ok(state());
        });
        api.MapGet("/hosting", (CancellationToken ct) => guarded(async () => {
            using var client = clientOrNull() ?? throw new HostingCallException("Connect to Relatude hosting first.", 401);
            return Results.Ok(await client.OverviewAsync(ct));
        }));
        api.MapPost("/apps", (AppBody body, CancellationToken ct) => guarded(async () => {
            using var client = clientOrNull() ?? throw new HostingCallException("Connect to Relatude hosting first.", 401);
            var name = (body.Name ?? "").Trim();
            if (name.Length == 0) return refuse(400, "The app needs a name.");
            var slug = string.IsNullOrWhiteSpace(body.Slug) ? LocalProject.SlugOf(name) : body.Slug.Trim().ToLowerInvariant();
            var made = await client.CreateAppAsync(body.ServerId, name, slug, body.LicenseId, ct);
            var id = made.GetProperty("app").GetProperty("id").GetGuid();
            choose(id);
            return Results.Ok(made);
        }));
        api.MapPost("/choose", (ChooseBody body) => {
            choose(body.AppId);
            return Results.Ok(state());
        });
        api.MapPost("/publish", (PublishBody body, CancellationToken ct) => guarded(async () => {
            if (_project is null) return refuse(400, "There is no project to publish in " + _folder + ".");
            if (_jobs.Values.Any(j => !j.Finished)) return refuse(409, "A publish is under way.");
            var key = ToolConfig.Read().KeyFor(currentService()) ?? throw new HostingCallException("Connect to Relatude hosting first.", 401);
            var client = _clientOf(currentService(), key);
            var overview = await client.OverviewAsync(ct);
            var max = overview.TryGetProperty("maxUploadMegabytes", out var m) && m.TryGetInt64(out var mb) ? mb * 1024 * 1024 : 0;
            choose(body.AppId);
            var job = PublishJob.Start(_project, body.AppId, client, max);
            _jobs[job.Id] = job;
            return Results.Ok(job.Snapshot(0));
        }));
        api.MapGet("/publish/{id:guid}", (Guid id, int? after) =>
            _jobs.TryGetValue(id, out var job) ? Results.Ok(job.Snapshot(after ?? 0)) : refuse(404, "There is no such publish."));
        api.MapPost("/publish/{id:guid}/cancel", (Guid id) => {
            if (!_jobs.TryGetValue(id, out var job)) return refuse(404, "There is no such publish.");
            job.Cancel();
            return Results.Ok(job.Snapshot(0));
        });
    }

    object state() {
        var config = ToolConfig.Read();
        var service = currentService(config);
        var key = config.KeyFor(service);
        var choice = _project is null ? null : config.ChoiceFor(_project);
        var running = _jobs.Values.FirstOrDefault(j => !j.Finished);
        return new {
            Folder = _folder,
            Project = _project is null ? null : new { File = _project, Name = LocalProject.NameOf(_project) },
            Candidates = LocalProject.Candidates(_folder),
            Service = service,
            DefaultService = _defaultService,
            Connected = key is not null,
            KeyHint = key is { Length: > 4 } ? key[^4..] : null,
            AppId = choice?.Service is { } s && ToolConfig.ServiceKey(s) == ToolConfig.ServiceKey(service) ? choice.AppId : null,
            Running = running?.Id,
            Version = Commands.NewCommand.DefaultPackageVersion,
        };
    }

    string currentService(ToolConfig? config = null) => (config ?? ToolConfig.Read()).Service is { Length: > 0 } s ? s : _defaultService;

    HostingClient? clientOrNull() {
        var service = currentService();
        return ToolConfig.Read().KeyFor(service) is { } key ? _clientOf(service, key) : null;
    }

    void choose(Guid appId) {
        if (_project is null) return;
        var service = currentService();
        ToolConfig.Change(c => c.Projects[Path.GetFullPath(_project)] = new ToolConfig.ProjectChoice { Service = service, AppId = appId });
    }

    static string cleanService(string? service) {
        var text = (service ?? "").Trim().TrimEnd('/');
        if (!Uri.TryCreate(text, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https") || uri.AbsolutePath != "/")
            throw new HostingCallException("The service is an address such as https://services.relatude.com.", 400);
        return text;
    }

    static async Task<IResult> guarded(Func<Task<IResult>> work) {
        try {
            return await work();
        } catch (HostingCallException e) {
            return refuse(e.Status is >= 400 and < 600 ? e.Status : 502, e.Message);
        }
    }

    static IResult refuse(int status, string reason) => Results.Json(new { reason }, statusCode: status);

    static IResult page(string name, string type) {
        var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("ui/" + name);
        return stream is null ? Results.NotFound() : Results.Stream(stream, type);
    }

    public sealed record ProjectBody(string? File);
    public sealed record ConnectBody(string? Service, string? Key);
    public sealed record AppBody(Guid ServerId, string? Name, string? Slug, Guid? LicenseId);
    public sealed record ChooseBody(Guid AppId);
    public sealed record PublishBody(Guid AppId);
}
