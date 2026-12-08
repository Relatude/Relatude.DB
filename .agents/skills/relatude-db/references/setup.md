# Setup, registration and the admin UI

How a model gets from your C# into a running engine, and what has to be configured outside code.

## Contents

- [Targets](#targets)
- [Starting from nothing: `relatude new`](#starting-from-nothing-relatude-new)
- [Server-hosted wiring](#server-hosted-wiring)
- [Pointing the server at your model](#pointing-the-server-at-your-model)
- [The admin UI](#the-admin-ui)
- [Programmatic / embedded registration](#programmatic--embedded-registration)
- [Middleware order](#middleware-order)
- [File converters](#file-converters)
- [Upgrading](#upgrading)

## Targets

.NET 11+. The engine runs in-process or server-hosted. `Relatude.DB.Server` is the package that ships the server and the admin UI; plugin packages exist for Azure, Lucene and Sqlite (`Relatude.DB.Plugins.Azure` / `.Lucene` / `.Sqlite`).

Because the project is pre-1.0, check the current package list on the repo rather than trusting a hard-coded list here: https://github.com/Relatude/Relatude.DB

## Starting from nothing: `relatude new`

For a brand-new web application or website, generate it instead of writing the wiring below by hand:

```bash
dotnet tool install -g Relatude.DB.Tool            # once; skip when "relatude version" already works
relatude new --list-types                          # the project types and what each is suited for
relatude new MyApp                                 # csharp_web_react_ts (default): Backend/ + Client/
relatude new MySite --projecttype csharp_web_mvc   # one server-rendered MVC project
```

Ask the user which type fits before generating. `csharp_web_react_ts` writes `./MyApp/Backend` — an ASP.NET Core minimal API with `AddRelatudeDB` / `UseRelatudeDB`, the media-serving middleware, one `/api/hello` endpoint and models in `Backend/Relatude.Models` (namespace `MyApp.Relatude.Models`), and a `Relatude.Settings/relatude.db.json` that also names that namespace as a datamodel source — and `./MyApp/Client`, a React + TypeScript + Vite app whose dev server proxies `/api` and `/relatude.db` to the Backend and whose production build lands in `Backend/wwwroot`; it suits interactive, app-like user interfaces. `csharp_web_mvc` writes one ASP.NET Core MVC project — controllers, Razor views with a layout that emits `<title>` and `<meta name="description">`, static files, the same middleware and `relatude.db.json` — with the HTML rendered on the server; it suits content websites with traditional page navigation and SEO and needs no Node.js. Both come with a README that explains running, adding models, pages or endpoints, and inspecting the result with the tool. Options: `--out <folder>`, `--user`/`--password` (the admin login, optional on localhost), `--package-version`, `--force`, `--json`. `relatude init` writes only the `relatude.db.json` into an existing project; `relatude help all` lists every command. The tool is built for .NET 11 and needs the .NET 11 runtime, which matters because the tool loads your model assembly.

The rest of this file is what the generated code does, for when you wire an existing project by hand.

## Server-hosted wiring

The usual case:

```csharp
// Program.cs
var builder = WebApplication.CreateBuilder(args);

builder.AddRelatudeDB(options => {
    // options.FileConverters.Add(new SkiaImageConverter());   // optional: more image formats, such as AVIF
});

var app = builder.Build();

app.MapGet("/", (IRelatudeDB relatude) => $"{relatude.AdminDB.Count()} nodes.");

app.UseRelatudeDB();     // mounts the admin UI at /relatude.db
app.Run();
```

- `AddRelatudeDB` lives in the **default global namespace** — no `using` required.
- `IRelatudeDB` is injected by DI, and each store it hands out is named for who it reads as: **`relatude.AdminDB` is the `NodeStore` as the master admin** (no access checks, published content, no culture; trusted code only), `relatude.AsUser(userId, cultureCode)` and `relatude.AsAnonymous(cultureCode)` read as a visitor, and `relatude.IsOpen` is false while the database starts. A `NodeStore` is the API surface for everything in `api-quickref.md` and `queries.md`. Without DI, `RelatudeDBRuntime.AdminDB` is the same store; a test passes `new RelatudeDB(store)`. Never dispose a store you are handed: that closes the database.
- File converters are registered here, at startup. They are what make image and video conversion work when serving files.
- Runtime settings live in `Relatude.Settings/relatude.db.json` in the app's folder; a `RelatudeDB` section in standard configuration (appsettings.json, `appsettings.{Environment}.json`, environment variables, user secrets) overrides it key by key and is never written back to the file — the right place for credentials and per-environment differences. Details in `configuration.md`.

Move the admin UI by passing a path:

```csharp
app.UseRelatudeDB("/admin/db");
```

## Pointing the server at your model

Three ways, and they compose — JSON sources load first, then the models by convention, then `OnDatamodelInit` adds to the same datamodel. Full treatment in `configuration.md`.

**By convention**, the normal way for the app's own model: put it in a folder named `Relatude.Models` (namespace `MyApp.Relatude.Models`). Every class and interface of the application's assembly in a namespace with the parts `Relatude.Models` or `Models.Relatude` next to each other, after a part of its own, is added at every start with no code. Keep only models there. Inside such an app the word `Relatude` in the app's own namespaces means `MyApp.Relatude`: keep `using Relatude.DB…;` lines above the `namespace` line, write `global::Relatude.DB…` for a full name and `@using global::Relatude.DB.Web` in Razor Pages and Blazor components (the `Relatude.DB.Server` package's global usings cover the common namespaces when `ImplicitUsings` is on).

**From `relatude.db.json`** (or the same entry added through the admin UI), when the model should be changeable without a rebuild:

```jsonc
"DatamodelSources": [
  {
    "Id": "...",
    "Name": "VenueApp",
    "Type": "CompiledTypes",           // or RuntimeTypes (model files on disk, always JSON)
    "Namespace": "VenueApp.Relatude.Models",    // matched exactly, not by prefix
    "Reference": "VenueApp"            // assembly name; null means the entry assembly
  },
  {
    "Id": "...",
    "Name": "Native",                  // the engine's own model, IName among it
    "Type": "CompiledTypes",
    "Namespace": "Relatude.DB.Native.Models",
    "Reference": "Relatude.DB.NodeStore"
  }
]
```

`CompiledTypes` was called `AssemblyNameReference`, then `TypeReference`, before September 2026, and `RuntimeTypes` was `JsonFile`, then `TextFiles`; all the old names still read, and `TypeNameReference` was removed. On load, a settings file's `TypeReference` is rewritten to `CompiledTypes` and its file-based sources are dropped: compiling C# model files while the database opens is gone, so a model kept in files is added again as a `RuntimeTypes` source.

**From `Program.cs`**, for models outside the convention's namespaces — refactor-safe, and it fails at compile time rather than at boot:

```csharp
builder.AddRelatudeDB(options => {
    options.OnDatamodelInit = (dm, container) => {
        dm.AddNamespace<ISystemUser>(); // the engine's own model: users, groups, cultures, IName
        dm.AddNamespace<ITicket>();     // every node & relation type in that namespace
        dm.Add<IInvoice>();             // one type, plus everything it references
        dm.AddModelsByConvention(typeof(ITicket).Assembly);   // a class library's *.Relatude.Models
    };
});
```

Every type a node type inherits must be in the datamodel, the engine's `IName` (the node's name, `datamodels.md`) included; `relatude new` and `relatude init` write the `Native` source above.

Either way the server builds the datamodel, generates the proxy assembly and reloads. From then on the model is **rebuilt automatically whenever the assembly loads** — you do not re-register after each code change.

## The admin UI

The admin UI is not an optional extra — it is where the parts of Relatude.DB that are not code get configured. **Your model lives in C#; the runtime lives in the admin UI.** Worth learning your way around it early, and worth telling users about when they ask why something is not working.

It has its own authentication, and **nothing creates an admin user for you**. `MasterUserName` and `MasterPassword` in `relatude.db.json` are null until you set them, and until then logging in throws "No master user configured on the server." Set them in the file, or inject them from configuration in `OnServerSettingsInit`. The stored user name must be **lowercase** — the check lowercases the input before comparing — and `TokenEncryptionSecret` should be set too, or every restart invalidates every session. Details in `configuration.md`.

| Area | What it is for |
|---|---|
| Datamodels | Register and reload datamodel sources; browse the built model — every node type, its parents, its properties and its relations, exactly as the engine sees them. |
| Data browser | Inspect, search and edit actual nodes. Invaluable while modelling: create a node by hand and confirm the shape is what you intended. |
| Indexing | Text, semantic and value index configuration; reindexing. |
| File storage | Add and configure storage providers (local disk, Azure Blob) and pick a default. The id you paste into `[FileProperty(FileStorageProviderId = "…")]` comes from here. |
| IO | Where the append-only transaction log and backups are written. |
| Backups | One-click backup and restore. **Take one before upgrading** — the project is pre-1.0. |
| Status | Store state, running file conversions, activity and timings. |

Two habits worth forming, and worth recommending to users:

1. **Check the datamodel browser after any modelling change.** It shows the parent chain of each type, so it is the fastest way to confirm that facet interfaces actually landed as parent node types and that a property you expected to be indexed really is.
2. **Take a backup before upgrading.**

## Programmatic / embedded registration

Nothing is added by convention to a datamodel built by hand; call `datamodel.AddModelsByConvention(assembly)` for that.

```csharp
var datamodel = new Datamodel();
datamodel.AddNamespace<ISystemUser>(); // the engine's own model, IName among it
datamodel.AddNamespace<IVenue>();     // every node & relation type in that namespace
// or, one at a time:
datamodel.Add<IEvent>();
datamodel.Add(typeof(IAttendee));
```

`AddNamespace<T>` scans the assembly containing `T` and adds every type whose namespace matches `T`'s, skipping enums, static classes and anything marked `[Exclude]`.

For what the model builder validates at this point — and the errors you will see on startup if a model is ambiguous — see the validation section of `datamodels.md`.

## Middleware order

`UseRelatudeDB` installs the engine's own startup-progress and auth middleware, so **call it after** your own `UseCors` / `UseHttpsRedirection` / `UseAuthentication`. Getting this wrong produces confusing auth behaviour on the admin UI rather than an obvious error.

If you also serve media from the store, that is a middleware **you** write — nothing maps a file endpoint for you. It goes before the static-file middleware, so content addressed by a database URL wins over a file of the same name in `wwwroot`, and the default URL root for nodes and files is `/`, so it sees every request:

```csharp
app.UseMiddleware<RelatudeDBMiddleware>();   // your own — see files-and-media.md

app.UseDefaultFiles();
app.UseStaticFiles();

app.StartRelatudeDB();                       // or app.UseRelatudeDB()
app.MapRelatudeDBAdmin();
```

`StartRelatudeDB()` + `MapRelatudeDBAdmin()` is what `UseRelatudeDB()` does in one call; splitting them lets you place your own middleware in between.

**Call `UseRouting()` yourself, after `UseStaticFiles()`, whenever the app also maps a catch-all route** such as `MapFallbackToFile` for a single page client. `MapRelatudeDBAdmin` registers endpoints, so `WebApplication` inserts `UseRouting` at the very start of the pipeline unless the application calls it. The catch-all then matches every request before the static files are reached, and `UseStaticFiles` skips itself whenever an endpoint is already selected. The symptom is the client's own js and css coming back as `index.html` with `Content-Type: text/html`, and a blank page in the browser.

## File converters

Image and video conversion works without registering anything: every store converts JPEG, PNG, WebP, GIF and BMP pictures itself, and takes frames and sound from video with FFmpeg, which it downloads beside the application the first time it is needed (a server that cannot download it needs FFmpeg on its PATH). Register a converter only for more formats; yours are tried before the built-in ones:

```csharp
builder.AddRelatudeDB(options => {
    options.FileConverters.Add(new SkiaImageConverter(1));    // adds AVIF, for example
});
```

File **storage** providers are configured in the admin UI under File storage, not here.

## Upgrading

The API is pre-1.0 and minor breaking changes are expected. Before upgrading: take a backup from the admin UI, and expect to re-check the datamodel browser afterwards. When something in these reference files disagrees with the installed build, **the source wins** — see the source map in `pitfalls.md`.
