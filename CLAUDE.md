# CLAUDE.md

Guidance for Claude Code (claude.ai/code) in this repository.

## What this is

Relatude.DB, an in-process object-oriented graph database for .NET 11, and the packages around it. The engine is in
`src/` (`Relatude.DB.NodeStore`, `DataStore*`, `Model`, `TextIndex`, `VectorIndex`, …); `Relatude.DB.NodeServer` hosts it
in ASP.NET Core with the admin UI (`src/Relatude.DB.UI`, built into `NodeServer/ClientUI`); `Relatude.DB.Console` is the
`relatude` command line tool and its project templates; `Relatude.DB.Web` is the layer sites are built on.

```bash
dotnet build Relatude.DB.slnx
```

The skills in `.claude/skills/` (mirrored in `.agents/skills/`) are the API guides: `relatude-db` for the database,
`relatude-web` for sites. The manual is `docs/manual.md`; `python docs/generate-manual-html.py` renders it into
`docs/manual.html` after an edit.

## Relatude.DB.Web (`src/Relatude.DB.Web/`)

Websites on Relatude.DB: the page model, URLs from the page tree, the request as the visitor reads it, rendering pages
by type or template, field marks, HTML utilities and the request timer. MIT, shipped inside the `Relatude.DB.Server`
package. Relatude.CMS (commercial, its own repository) is built on it, so a site made on Web takes the CMS by adding a
package and changing a few calls. Facts that shape the code:

- **Layout.** The sources are in the project's `Web/` folder: `Models/` (`IItem`, `IPage`, `IBlocks`, `ISite`, `RTree`,
  `ITemplate` and its kinds, `IWebUser`, `IWebUserGroup`; namespace `Relatude.DB.Web.Models`), `Rendering/`
  (`ContentResolver`, `TemplateRules`, the checks, the route adapters), `Html/`, `RelatudeRequest.cs` (with
  `RelatudeRequestOptions` and `RelatudePrincipal`), `RelatudeField.cs` (the `relatude-for` tag helper),
  `HtmlInjection.cs`, `RequestTimer.cs`, `WebSeams.cs`, `FileHandler.cs` (a file answered with ranges and cache
  headers) and `DynamicImage.cs` (`GetDynamicImageHtml`, namespace `Relatude.DB.Common`, beside `FileValue`). The host
  calls (`AddRelatudeWeb`, `UseRelatudeWeb`, `MapRelatudeWeb`, `AddWebModel`, `AddMvcRendering`, …) are in the global
  namespace; the rendering calls are generic over the builder, so a builder deriving from `RelatudeWebBuilder` gets its
  own type back.
- **Web knows nothing of the CMS.** What the CMS adds to a request goes through optional services in `WebSeams.cs`:
  `IRequestPreviews` (versions, time and older versions a request reads), `IRequestFileReader` (who else may read a
  file a request asks for), `IFieldMarks` (whether a page marks its fields; without one, none is marked) and
  `ITemplateCheck`. Add a seam rather than a reference to anything above.
- **A page's access for its children.** `IPage.ChildrenReadAccess`, `ChildrenEditViewAccess`, `ChildrenEditAccess`
  and `ChildrenPublishAccess` are `Guid`s marked `GuidValueType.UserGroup` (an editing interface offers the groups).
  Web only keeps them: whoever makes a page below one writes them to the new page's meta, as the CMS's `tree.create`
  and `nodes.insert` do.
- **Ids are pinned.** Every model type carries `[Node(Id = …)]` and `[FormerName(…)]` naming the full name it had in
  Relatude.CMS (`IWebUser` was `ICMSUser`, `IWebUserGroup` `ICMSUserGroup`), so databases made by the CMS open with
  their data. Never change them.
- **Resolution is lazy and routed.** `ContentResolver` is a singleton whose per-request answer lives in an
  `HttpContext` feature; two dynamic routes share `{**url}`, each transformer returning null for targets it does not
  own. Do not move resolution into a middleware, and do not add a file middleware: files go through the same routes.
- **Sites are the URLs' roots** (`SiteRoots.cs`, `StartPages.cs`; `SiteRootsTests`, `StartPageTests`). The engine's
  `DefaultUrlManager` asks `IUrlRoots` (its `Roots`, set in code, never a setting; `FixedUrlRoots` for a store with
  no sites): a root's address is in no URL, a host's paths are read below its root (Guid.Empty: below any), absolute
  URLs get the root's host, and with roots a node below none has no URL. `SiteUrls.Manager()` is the site's manager
  over `RTree` with `SiteRoots`: every `ISite` a root, a host's site the one it is an `IDomain` of, else the only site,
  else `IInstallation.DefaultSite`, absolute URLs on the primary domain. It answers from a snapshot (the manager runs
  inside the store and never reads it), made again by `SiteRootsPlugin` after a write of a site, domain, the
  installation or the domain relations (its `OnAfter` runs after commit, outside the lock), and when the store opens
  (`SiteRootsInitializer`, which `AddRendering()` registers, so `AddRelatudeWeb()` too; `SiteRoots.Track(db)` for a store opened by hand).
  "/" (whatever its query) is `RelatudeRequestOptions.StartPage`, by default `StartPages.Default` over the same
  snapshot: a secondary domain 302s to the primary one (never on a local host, `StartPages.IsLocal`), then the site's
  `StartPage` or the site itself; no site, or no way to choose one, is a 500 with the reason, which the content
  endpoint answers. `IDomain`, `IInstallation`, `RSitePrimaryDomain` (one to one) and `RSiteSecondaryDomains` (one to
  many) were made in Web: their ids are their own names' (`ModelIdTests`).
- **Development pages** (`Rendering/DevelopmentPages.cs`; `DevelopmentPageTests` in the CMS repository): in
  Development, for GET and HEAD, the content endpoint claims a page the store has that nothing renders (404, its type
  and the `RenderRazorView` line to add; elsewhere no endpoint claims it and it falls through) and answers "/" with no
  site as a page (500; elsewhere the reason as text). Each links to `IContentEditorLinks` (a seam, the CMS's interface).
- **Packing.** No package of its own (`IsPackable` false): `Nuget\Relatude.DB.Server.nuspec` in the CMS repository
  takes its dll and XML docs from `bin\Release` with the engine's. It references `Relatude.DB.NodeServer` by project.
- **Tests** are in the CMS repository (`Relatude.DB.Web.Tests`), beside the CMS's own and the upgrade test, which sets a
  site up as the `csharp_web_mvc` scaffold does and then runs the CMS on the same database.
- **Scaffolds.** `relatude new --projecttype csharp_web_mvc` (`src/Relatude.DB.Console/Templates/csharp_web_mvc`) is a
  site of pages on Web; `csharp_web_react_ts` serves files and its API through Web. `examples/WebApp.Mvc` and
  `examples/WebApp.Empty` are the templates generated, referencing `src/Relatude.DB.Web` by project: keep them in step.
- **Docs.** `src/Relatude.DB.Web/README.md` and its skill (`.claude/skills/relatude-web/SKILL.md`, the README under
  front matter) say the same; edit one, edit the other. The manual's Part VII, Websites (chapters 37–47), is the full
  guide. Manuals describe the current state only.
