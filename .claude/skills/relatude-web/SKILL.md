---
name: relatude-web
description: Build websites on Relatude.DB with Relatude.DB.Web, the web layer in the Relatude.DB.Server package - the page model (IItem, IPage, ISite, the page tree RTree, ITemplate and its kinds, IWebUser and IWebUserGroup), URLs from the page tree (DefaultUrlManager with UrlParentRelation and FallbackRootId), RelatudeRequest and its stores (VisitorDB, AdminDB, FileDB), sign-in with RelatudePrincipal and read access by group, rendering pages by type or template (AddRelatudeWeb, AddMvcRendering, AddRazorPagesRendering, AddRendering, RenderRazorView, RenderMvcController, RenderRazorPage, RenderResult, Select, TemplateKind, MapRelatudeWeb, UseRelatudeWeb, AddWebModel), field marks (relatude-for, RelatudeField), the HTML utilities (HtmlReader, HtmlRewriter) and the request timer. Use when writing or changing a site on Relatude.DB.Web, a site made by "relatude new --projecttype csharp_web_mvc", or moving such a site to Relatude.CMS. The relatude-db skill covers the database itself.
---

# Relatude.DB.Web

Websites on **Relatude.DB**, the in-process object-oriented graph database for .NET. Pages are nodes in a tree, every URL
is a page or a stored file, and each page renders on the server by its type or its template: an MVC view, a controller,
a Razor Page or any `IResult`. It gives a site its page model, URLs from the page tree, the request as the visitor
reads it, rendering, field marks and fast HTML utilities. MIT licensed, it comes in the NuGet package
`Relatude.DB.Server`, beside the database, as `Relatude.DB.Web.dll`.

A site on Relatude.DB.Web takes [Relatude.CMS](https://cms.relatude.com), the editing interface, by adding a package and
changing a few calls (see [Adding Relatude.CMS](#adding-relatudecms)). The full manual is at
<https://db.relatude.com/manual.html#part-vii-websites>.

The `relatude-db` skill covers the database itself: modelling, writing and querying.

## Start a site

```bash
dotnet tool install -g Relatude.DB.Tool
relatude new MySite --projecttype csharp_web_mvc
```

makes an MVC site on this package: page types, a seeded home page, URLs from the page tree, a view per type and a cookie
sign-in. Its README walks through it.

## Host setup (Program.cs)

```csharp
using Relatude.DB.Web;
using Relatude.DB.Web.Models;

var builder = WebApplication.CreateBuilder(args);
builder.AddRelatudeDB(o => {
    o.OnDatamodelInit = (dm, _) => {
        dm.AddWebModel();                // IItem, IPage, ISite, the page tree, templates, users and groups
        dm.AddNamespace<IArticle>();     // the site's own types
    };
    // URLs follow the page tree (/news/spring-trips), and the home page answers "/"
    o.CreateUrlManager = _ => new DefaultUrlManager(new DefaultUrlManagerOptions {
        Parents = [new UrlParentRelation { ParentRelationName = nameof(RTree) }],
        FallbackRootId = homeId,
    });
});
builder.AddRelatudeWeb()                 // Relatude.DB, RelatudeRequest, content routing
    .AddMvcRendering()                   // MVC views and controllers; AddRazorPagesRendering() adds Razor Pages
    .AddRendering(o => o
        .RenderRazorView<IArticle>()     // the view "Article"
        .RenderRazorView<IPage>("Page"));

var app = builder.Build();
app.UseRelatudeWeb();                    // opens the database; the admin UI at /relatude.db
app.UseStaticFiles();
app.UseAuthentication();
app.MapRelatudeWeb();                    // every page by its URL, and the stored files
app.Run();
```

The calls are in the global namespace. `AddRelatudeDB` may be called before or after `AddRelatudeWeb()`, as often as you
like: every call configures the same options. Content types can also be registered as *datamodel sources* in the admin
UI or `relatude.settings/relatude.db.json`.

## The page model (`Relatude.DB.Web.Models`)

Content types are **C# interfaces**; Relatude.DB generates the classes.

```csharp
public interface IArticle : IPage {
    DateTime Date { get; set; }
    [StringProperty(StringType = StringValueType.MultiLineText)] string Intro { get; set; }
    FileValue Picture { get; set; }
    [StringProperty(StringType = StringValueType.HTML)] string Body { get; set; }
}
```

- `IItem` gives every node `Id` and `Name`. `IPage` adds `MetaTitle`, `MetaDescription`, `ShowInMenu`, `ShowInTree`,
  `Template` (a `Reference<ITemplate>`) and its place in the page tree: `Parent` and `Children`, the ends of `RTree`.
  A page type declares no `Parent` or `Children` of its own.
- `ISite` is a page that is also a site, a collection of the database that can name its cultures. `IBlocks` is the
  base of block types, the inner nodes a page lists in an embedded property.
- `ITemplate` and its kinds, `IRazorViewTemplate`, `IMvcControllerTemplate` and `IRazorPageTemplate`, are templates as
  data: a page may name one.
- `IWebUser` and `IWebUserGroup` are the users and groups. A user signs in with `Username` (unique, lower-cased when
  written) or `Email` and `Password`, Relatude.DB's `PasswordValue`: hashed when set, checked with
  `user.Password.Verify(typed)`, never sent out of the server.
- `IItem` and `IPage` are abstract (`[Node(Abstract = true)]`): content is of a type inheriting them. Mark a site's own
  bases the same way, and a type whose nodes only live inside another node `[Node(InnerNode = true)]`.
- `[Node(Title = "Article", Description = "A story with a picture.", Icon = "lucide:newspaper")]` names and describes a
  type for editors. Pin a site's types with `[Node(Id = "…")]`, as an unpinned id comes from the full name.

Relations are classes with marker classes naming each end. The page tree is one:

```csharp
public class RTree : OneToMany<IPage, IPage> {
    public class Parent : One { }     // IPage.Parent
    public class Children : Many { }  // IPage.Children
}
```

Relation ends are objects, not collections: `page.Parent.IsSet()`, `page.Parent.Get()`, `page.Parent.TryGet(out var p)`,
`page.Children.Get()`; change them with `db.SetRelation`, `AddRelation`, `RemoveRelation`, `ClearAndSetRelation`.

## Pages and URLs

A page's URL is the addresses on the way down the tree from the home page: `trips` below `news` is `/news/trips`. A page
is made in code, its place in the tree before its address, as the store makes an address unique among its siblings
(`about`, then `about-2`):

```csharp
var page = db.CreateAndInsert<IArticle>(a => { a.Name = "Spring trips"; a.Date = DateTime.UtcNow; });
db.AddRelation<IPage>(newsId, p => p.Children, page.Id);
db.UpdateAddress(page.Id, UrlUtil.ToSlug(page.Name));   // "spring-trips"
```

`db.UpdateAutoAddress(page, true)` keeps the address in step with the name from then on. `db.GetUrl(node)` and
`db.GetUrl(file)` make URLs; `db.TryParseUrl(url, out var keys)` reads one, both through the store's URL manager.

## The request (`RelatudeRequest`, namespace `Relatude.DB.Web`)

Inject `RelatudeRequest` (scoped) in views, controllers and endpoints. Each store is named for who it reads as:

| Member | What it is |
| --- | --- |
| `VisitorDB` | the store as the visitor reads: their read access, the request's culture, published content |
| `AdminDB` | the same request with access checks off, for trusted code such as a sign-in |
| `FileDB` | the store a file request reads with |
| `User`, `UserId`, `IsAuthenticated` | the signed-in `IWebUser`, if any |
| `CultureCode` | the request's culture: the URL's, else the page's own |
| `Url`, `Node`, `Content`, `Render` | what the URL addresses, the node, the match and what renders it |
| `GetUrl(node)`, `GetUrl(file)` | URLs, as the visitor's store makes them |
| `GetDynamicImageHtml(file, maxW, maxH)` | a picture that fills its box, cropped by CSS as the server would crop it |

Code with no request injects `IRelatudeDB` (`Relatude.DB.NodeServer`): `.AdminDB`, `.AsUser(id, culture)`,
`.AsAnonymous(culture)` and `.IsOpen`.

**Sign-in and read access.** Authentication is ASP.NET Core's. Sign a user in with
`RelatudePrincipal.For(user, scheme)`, which writes the user's id, name, email and groups as claims; every request is
then read as that user, so the read access set on content, by group, applies. A page or file the visitor may not read
redirects to the login path, or answers 403 once signed in (`AddRelatudeWeb(o => o.LoginRedirect = false)` makes it a
404). `o.UserId = (http, relatude) => …` and `o.CultureCode = current => …` replace how the visitor and the culture are
found.

## Rendering (`Relatude.DB.Web.Rendering`)

A URL renders in three steps:

1. **Resolve.** `ContentResolver` finds the node through the URL manager: a `ContentMatch` of the node, its template or
   its type's code default, and the culture. A file URL is answered by the same route, range requests included, read as
   the visitor.
2. **Select.** The first answer wins: selectors (`o.Select(...)`) in order; a page's template, by its kind; else the code
   default for its type; else, with `o.ViewPerType()`, the view named after the type.
3. **Dispatch.** The adapter of the target's rendering system serves it:

| Target | Added by | Rendered by |
| --- | --- | --- |
| `RazorViewTarget(view)` | `AddMvcRendering()` | a view, with the node as its model |
| `MvcControllerTarget(controller, action, area)` | `AddMvcRendering()` | a controller action |
| `RazorPageTarget(page, area)` | `AddRazorPagesRendering()` | a Razor Page |
| `ResultTarget((http, match) => IResult)` | always | any `IResult`: Blazor SSR, JSON, a template engine |

```csharp
builder.AddRelatudeWeb()
    .AddMvcRendering().AddRazorPagesRendering()
    .AddRendering(o => o
        .Select((http, m) => http.Request.Query["view"] == "print" ? new RazorViewTarget("Print") : null)
        .RenderRazorView<IHomePage>("Home")
        .RenderRazorView<IProduct>(p => p.InStock ? "Product" : "SoldOut")
        .RenderMvcController<ISection>("Section")
        .RenderRazorPage<ILandingPage>("Landing")
        .RenderResult<IProductFeed>((http, feed) => Results.Json(new { feed.Name }))
        .RenderRazorView<IPage>("Page"));
```

- **Code defaults** render content of a type and its subtypes that has no template. The closest type wins; two equally
  close are ambiguous, settled by a default for the type itself.
- **Templates** are nodes: `IPage.Template` names one, and a page without one gets the closest template by type. A
  template's `NodeTypes` lists the types it is for; none means every type, as the last choice. A template as close as a
  code default wins over it. `o.TemplateKind<T>(t => target)` adds a kind of the site's own.
- **Checks.** A page whose template does not fit its type, or with no single closest choice, throws when requested, and
  saving it is refused. When the store opens, a check logs views, controllers and Razor Pages named but missing.
- **Reading the content.** `[FromContent] IArticle article` as an action parameter, or `HttpContext.GetContent<T>()`.
  Resolution runs once per request, whoever asks first.
- **Explicit routes win.** The content routes are catch-alls; a URL with no content falls through to `MapFallback` or a
  404. Controllers that render content are conventionally routed (no `[Route]`, no `[ApiController]`).

## Field marks

`relatude-for` marks the element a field's value shows in (`@addTagHelper *, Relatude.DB.Web`):

```cshtml
<h1 relatude-for="() => Model.Name">@Model.Name</h1>
<p relatude-for="() => Model.Intro">@Model.Intro</p>
```

Code uses `RelatudeField.Attribute(http, () => node.Property)`. On this package alone nothing is written, so pages are as
they would be without; a layer above asks for the marks, as Relatude.CMS's preview does to open a field clicked on.

## HTML utilities (`Relatude.DB.Web.Html`)

`HtmlReader` reads HTML as tokens without allocating, `HtmlRewriter.Rewrite(html, handler)` changes elements and
attributes as it reads, `HtmlRewriter.ToText(html)` gives the text, and `HtmlEntities` encodes and decodes.

## Timing a request

Add `?rdebug=timer` to a page's address and it gets a panel with the time it took, the queries the database ran, the
nodes it read and how many were not cached. Links on the page to the same site carry the parameter, so pages followed are
timed too.

## Adding Relatude.CMS

1. Reference `Relatude.DB.CMS` in place of `Relatude.DB.Web`.
2. `dm.AddCmsContentModel()` in place of `dm.AddWebModel()`, `builder.AddRelatudeCMS()` in place of
   `builder.AddRelatudeWeb()`, `app.UseRelatudeCMS()` and `app.MapRelatudeCMS()` in place of `UseRelatudeWeb()` and
   `MapRelatudeWeb()`. The rendering calls stay as they are.
3. `.AddApi()` after `AddRelatudeCMS()`, and `app.MapRelatudeCmsApi()` and `app.MapRelatudeCmsUI()` before
   `app.MapRelatudeCMS()`.
4. Set `RelatudeDB:ApiKey` to a license key that includes the CMS, and open `/relatude.cms`.

The database, the types, the views and the URLs stay as they are.

## Notes

- `db.Create<T>()` does not persist: follow with `Insert`, or use `CreateAndInsert`. Call `Update` after changing a
  loaded node.
- Relation changes go through `SetRelation`, `AddRelation` and `RemoveRelation`, never assignment.
- Methods that touch data take a `NodeStore db` parameter rather than capturing one.
- Source and issues: <https://github.com/Relatude/Relatude.DB>
