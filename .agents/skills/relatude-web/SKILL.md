---
name: relatude-web
description: Build websites on Relatude.DB with Relatude.DB.Web, the web layer in the Relatude.DB.Server package - the page model (IItem, IPage, ISite, the page tree RTree, ITemplate and its kinds, IWebUser and IWebUserGroup), URLs from the page tree below the sites (SiteUrls.Manager, SiteRoots), domains and start pages (IDomain, ISite.StartPage, IInstallation, StartPages), RelatudeRequest and its stores (VisitorDB, AdminDB, FileDB), sign-in with RelatudePrincipal and read access by group, rendering pages by type or template (AddRelatudeWeb, AddMvcRendering, AddRazorPagesRendering, AddRendering, RenderRazorView, RenderMvcController, RenderRazorPage, RenderResult, Select, TemplateKind, MapRelatudeWeb, UseRelatudeWeb, AddWebModel), field marks (relatude-for, RelatudeField), how a site is found by search engines and AI (ISiteMeta, SiteMeta, SiteIndexing, robots.txt, the sitemap, llms.txt, Markdown pages, icons, head tags with <relatude-head />, ConfigureSiteMeta), objects in a text written out as the page is read (IDynamicObject, DynamicObject<TSettings>, AddDynamicObject, <relatude-object>), the HTML utilities (HtmlReader, HtmlRewriter) and the request timer. Use when writing or changing a site on Relatude.DB.Web, a site made by "relatude new --projecttype csharp_web_mvc", or moving such a site to Relatude.CMS. The relatude-db skill covers the database itself.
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

> **Using an AI coding agent?** The Claude Code skill `relatude-web` has the same guidance as below. The `relatude-db`
> skill covers the database itself: modelling, writing and querying.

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
        dm.AddWebModel();                // IItem, IPage, ISite, IDomain, the page tree, templates, users and groups
    };                                   // the site's own types in MySite.Relatude.Models need no call
    // URLs follow the page tree below the sites (/news/spring-trips), and "/" shows a site's start page
    o.CreateUrlManager = _ => SiteUrls.Manager();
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
like: every call configures the same options.

For an AI agent working on the site, `builder.AddRelatudeAgents();` adds tools for the running site at
`/relatude.db/mcp`, in Development and from the same computer only: the model in force, queries, nodes, logs and
recent errors. Projects made by `relatude new` have it, with an `.mcp.json` that connects Claude Code.

## Where content types go

A site's content types go in a folder named `Relatude.Models`, whose namespace is `MySite.Relatude.Models`. At every
start the server adds every class and interface of the site's assembly in a namespace with the parts `Relatude.Models`
(or `Models.Relatude`) next to each other, after a part of the site's own: `MySite.Relatude.Models`,
`MySite.Relatude.Models.Blocks`. No registration code is needed.

- Every class and interface there becomes a node type or a relation, so keep view models and form models elsewhere.
- Types elsewhere are added in `OnDatamodelInit`: `dm.AddNamespace<IProduct>()`, or
  `dm.AddModelsByConvention(typeof(IProduct).Assembly)` for a class library's `…Relatude.Models` namespaces. They can
  also be registered as *datamodel sources* in the admin UI or `Relatude.Settings/relatude.db.json`.
- `o.ModelsByConvention = false` turns the convention off.

The site's settings are in `Relatude.Settings/relatude.db.json` (committed), its database in `Relatude.Data/` (never
committed or deployed) and scratch files in `Relatude.Data.Temp/`. The server finds these folders whatever the case of
their names, so an installation with `relatude.settings` and `relatude.data` keeps them as they are.

**Good to know.** Inside a site whose namespace has a part named `Relatude` (`MySite.Relatude.Models`), the word
`Relatude` written in the site's own namespaces means `MySite.Relatude`. `using Relatude.DB.Web;` lines at the top of a
`.cs` file, above its `namespace` line, and `@using` lines in MVC views work as always. In Razor Pages and Blazor
components write `@using global::Relatude.DB.Web`, and write a full name as `global::Relatude.DB.Nodes.NodeStore`. With
`ImplicitUsings` on, the `Relatude.DB.Server` package adds global usings for `Relatude.DB.Common`,
`Relatude.DB.Datamodels`, `Relatude.DB.Nodes`, `Relatude.DB.Web` and `Relatude.DB.Web.Models`, so most files need no
using for them (`<RelatudeGlobalUsings>false</RelatudeGlobalUsings>` leaves them out).

**Moving content types you have into `Relatude.Models`.** A type's id, and its properties' ids, are made from its full
name unless `[Node(Id = "…")]` pins it (a relation: `[Relation(Id = "…")]`), so a type moved to another namespace no
longer finds its nodes. The admin UI's datamodel page shows each id: pin every type and relation to the id it has, then
move it.

```csharp
[Node(Id = "6f1e2c9a-0b47-4d8e-9a3f-5c7d1e2b4a60")]   // the id it had in MySite.Models
public interface IArticle : IPage { /* … */ }
```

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
  A page type declares no `Parent` or `Children` of its own. `ChildrenReadAccess`, `ChildrenEditViewAccess`,
  `ChildrenEditAccess` and `ChildrenPublishAccess` each name a user group (a `Guid`, `Guid.Empty` for none) for the
  pages made below the page. Web only keeps them: whatever makes a page gives it those groups, as Relatude.CMS does.
- `ISite` is a page that is also a site, a collection of the database that can name its cultures. It has a
  `StartPage` (a `Reference<IPage>`), a `PrimaryDomain` and `SecondaryDomains` (`IDomain` nodes, each with a `Host`),
  which decide what "/" shows. A search does not look in a collection's text, so a home page to be found by its text
  says so itself: `[Node(TextIndex = BoolValue.True)]` on the type. `HtmlEditorStylesheet` names a design file (a path from the top of a CMS's design
  library) an HTML editor shows the site's content with, and `SubtitleLanguages` the language codes ("de", "fr") the
  video player offers subtitles in besides the site's own languages. `Administrators` and `Editors` each name a user
  group (a `Guid`): a system with roles by site, Relatude.CMS, keeps its two groups there. `DesignFolder` is a folder of
  a design library ("sites/north") holding the design files that are the site's own. These, the start page and the
  style sheet are written by an administrator alone (`WriteAccess`), while the page itself is edited as any page.
  `IDomain`, `IInstallation`, `IRedirect` and `ISiteMeta` are an administrator's to make and change
  (`[Node(DefaultEditAccess = …)]`): code that writes them does so through `AdminDB`, not as the visitor.
  `IInstallation`, one node in a database, names the `DefaultSite`; it is settings and no
  page (`[Node(NoPreview = true, NoCultures = true, NoRevisions = true)]`). It also holds the words of searches:
  `SearchStopWords`, a language a line (`en: the, and`), left out of the text index and of searches, and
  `SearchReplacements`, a rule a line (`bike, bicycle` has either find both, `colour => color` the first look for the
  second). The database is given them when the node is saved and when it opens (`InstallationSearchWords.Apply`); with
  no installation node it gets a short English and Norwegian list (`InstallationSearchWords.DefaultStopWords`). Its
  `Pronunciations`, a word a line (`SQL = sequel`, `en: tomato = /təˈmeɪtoʊ/`), are how a voice says words in everything
  the database has read aloud. `IReusableBlock` is a
  shared block ([Shared blocks](#shared-blocks-ireusableblock)).
- `ITemplate` and its kinds, `IRazorViewTemplate`, `IMvcControllerTemplate` and `IRazorPageTemplate`, are templates as
  data: a page may name one. A template's `Sites` (references to sites) say which sites it is for; none is every
  site. Of templates equally close to a page's type, one that names the page's site is taken before one that names
  none, and one for another site is left out (`TemplateRules.Choose(…, site)`). A page's site is looked up only while
  some template names a site.
- `IWebUser` and `IWebUserGroup` are the users and groups. A user signs in with `Username` (unique, lower-cased when
  written) or `Email` and `Password`, Relatude.DB's `PasswordValue`: hashed when set, checked with
  `user.Password.Verify(typed)`, never sent out of the server. Users are the administrators' to read and change
  (`ISystemUser`'s default groups, which user types inherit), so `VisitorDB` finds none, the visitor's own neither:
  `RelatudeRequest.User` is the signed-in one, and a person's own details are saved through `AdminDB`, field by field.
- `IItem` and `IPage` are abstract (`[Node(Abstract = true)]`): content is of a type inheriting them. Mark a site's own
  bases the same way, and a type whose nodes only live inside another node `[Node(InnerNode = true)]`. A type whose
  nodes are settings, never a page, says `NoPreview`, `NoCultures` and `NoRevisions`: an editing interface then shows
  no preview, no site or language and no versions for it.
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

## Shared blocks (`IReusableBlock`)

A part kept once and shown on many pages is a **block**: an `IReusableBlock` node, whose `Content` holds the part, an inner
node of any type. Each page that shows it holds a mirror of it in one of its own embedded lists (Relatude.DB's
`AddMirror`), so the block comes with the page's own items when the list is read. A site needs no type of its own.

```csharp
var hours = db.CreateAndInsert<IReusableBlock>(b => {
    b.Name = "Opening hours";
    b.Content.Set(new TextBlock { Heading = "Opening hours", Text = "Weekdays 10 to 18." });
});
page.Blocks.AddMirror(hours.Content);          // the block is stored first
db.Update(page);
```

- `Content` is an `EmbeddedOne<object>` that takes any inner node, so the lists a block can be shown in are told by
  its content's type: `AddMirror` refuses content the list does not take (`ArgumentException`), and a list never
  shows such content. A type inheriting `IReusableBlock` adds fields beside the content; it cannot narrow what the content is.
- A view needs nothing new: `foreach (var block in page.Blocks)` gives the shared block among the page's own, and
  `relatude-for` with `relatude-in` marks its fields as any item's.
- A visitor is shown the block as the request reads it: its published version, in the request's language. A block
  that is not published, is deleted or that the visitor may not read shows nothing on the page.
- Changing the block changes every page that shows it. `db.GetMirrorHosts(hours.Id)` lists those pages,
  `db.GetMirrors(hours.Id)` the place of each mirror in them, and `page.Blocks.MirrorOf(item.Id)` says whether an item
  is the page's own (null) or a block's.
- A block is content with no place in the page tree and no URL. Relatude.CMS lets editors make an item reusable,
  insert a block in a list (offering the blocks whose content the list takes) and see where each block is used.

## Pages and URLs

A page's URL is the addresses on the way down the tree from its site, a page whose type inherits `ISite` and whose
own address is in no URL: `trips` below `news` is `/news/trips`. Once there is a site, a page below none has no URL. A page
is made in code, its place in the tree before its address, as the store makes an address unique among its siblings
(`about`, then `about-2`):

```csharp
var page = db.CreateAndInsert<IArticle>(a => { a.Name = "Spring trips"; a.Date = DateTime.UtcNow; });
db.AddRelation<IPage>(newsId, p => p.Children, page.Id);
db.UpdateAddress(page.Id, UrlUtil.ToSlug(page.Name));   // "spring-trips"
```

`db.UpdateAutoAddress(page, true)` makes the address from the name and keeps it in step from then on. A page with no
address has no URL in the tree: `GetUrl` answers with an `/assets/…` one. A page made in the admin UI has one that follows
its name, until another is typed on its *Meta* tab. After moving a page in code, check its address where it came
(`TransactionData.CheckAddresses`), as the store does not. `db.GetUrl(node)` and `db.GetUrl(file)` make URLs; `db.TryParseUrl(url, out var keys)` reads one, both through the store's URL manager.

## The start page and domains

A request for "/" (whatever its query string) shows a site's start page, found in this order (`StartPages.Default`):

1. No site at all: a 500 saying so (in Development a page saying so, see below).
2. The request's host is an `IDomain` of a site: that site. A secondary domain answers a 302 to the site's primary
   domain, with the scheme, path base and query string kept. A primary domain stays where it is, and so does
   any host on this computer (`localhost`, `*.localhost`, a loopback address), which is never redirected.
3. Else the only site, or with several the installation's default site (`IInstallation.DefaultSite`), else a 500
   saying the default site must be chosen.
4. The site's `StartPage`, else the site page itself.

A domain's `Host` is compared without case; one with a port (`localhost:5053`) matches that port alone and wins over
one without, which matches any port. Every other path is read below the same site (any site, for a host that is no
domain when there are several and no default), so two sites may both have `/about`, and `GetUrl(page, absolute: true)`
puts the site's primary domain in front. `SiteUrls.Manager()` makes the URL manager that does this (`SiteRoots`, kept
up to date as sites and domains are written); its argument sets the rest of `DefaultUrlManagerOptions`.

```csharp
var site = db.Get<IHomePage>(homeId);                       // a type inheriting ISite
var www = db.CreateAndInsert<IDomain>(d => d.Host = "www.example.com");
var bare = db.CreateAndInsert<IDomain>(d => d.Host = "example.com");
db.SetRelation<ISite>(site.Id, s => s.PrimaryDomain, www.Id);
db.AddRelation<ISite>(site.Id, s => s.SecondaryDomains, bare.Id);   // example.com/?a=1 → https://www.example.com/?a=1
site.StartPage.Set(welcomeId);
db.Update(site);
```

Code decides in its place with `RelatudeRequestOptions.StartPage`, answering `StartPageAnswer.Show(page)`,
`Redirect(url)`, `Fail(why)`, or null to leave "/" to the URL manager. Fall back to the default for the rest:

```csharp
builder.AddRelatudeWeb(o => o.StartPage = current =>
    current.Http.Request.Cookies.ContainsKey("beta") ? StartPageAnswer.Show(betaHomeId) : StartPages.Default(current));
```

It runs while the request's culture is still being worked out: read with `StartPages.StoreOf(current)`, not
`VisitorDB`. `StartPages.DomainOf`, `DefaultSiteOf` and `Show` are the default's parts. `current.StartPage` is the answer.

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
| `StartPage` | for "/", the page, redirect or problem it answers |
| `GetUrl(node)`, `GetUrl(file)` | URLs, as the visitor's store makes them |
| `GetDynamicImageHtml(file, maxW, maxH)` | a picture that fills its box, cropped by CSS as the server would crop it |
| `GetVideoPlayerHtml(file, options)` | a video in the site's player (below) |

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
- **In Development** (`IHostEnvironment.IsDevelopment()`, a GET or HEAD), a page the store has at the URL that nothing
  renders answers a page saying so, with its type and the line to add (`.AddRendering(o => o.RenderRazorView<T>("…"))`),
  and "/" with no site to show answers a page with the reason (`DevelopmentPages`). The status codes are as elsewhere,
  404 and 500, where the first falls through to `MapFallback` and the second is the reason in plain text. A layer above
  names where the content is edited on them with an `IContentEditorLinks` service, as Relatude.CMS does.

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

## Redirects

An old address is sent on by a redirect: a node of the type `IRedirect`, which `AddWebModel()` adds. A request is
looked up among them only when its address is no page's and no file's, so a redirect costs a page nothing, and one whose
address a page has since taken is simply not used (unless it says `Forced`). The content endpoint answers it, so it
needs no call of its own, and only GET and HEAD are redirected.

```csharp
var r = db.Create<IRedirect>();
r.Name = "/old/page";                    // the address redirected from; "https://old.example.com/page" for one host alone
r.ToNode = page.Id;                      // a page: the redirect follows it wherever it is moved or renamed
// r.ToUrl = "/new/page";                // or an address: a path of the site, or another site's
r.Status = RedirectStatus.Permanent;     // 301; Found 302, Temporary 307, PermanentKeepMethod 308, Gone 410
r.IncludeBelow = true;                   // /old/page/x goes to the same place below the target
db.Insert(r);
```

- **Addresses are compared** lower case, unescaped, without a last slash, with the query sorted and tracking parameters
  (`utm_…`, `fbclid`, `gclid`) left out. A redirect whose address has a query matches that query alone; one without
  matches any, and `KeepQuery` (on by default) passes the request's query on.
- **Patterns.** `Match = RedirectMatch.Wildcard`: `*` is one part of a path, `**` anything, and `$1`, `$2`… in `ToUrl`
  are what they matched (`/blog/*/comments` to `/news/$1`). `RedirectMatch.Regex` is a regular expression over the path
  and query. Patterns are few and kept in memory; among those that match, the highest `Priority` wins.
- **Sites.** `Site` holds a redirect to one site; empty, it is every site's. A host's own redirects are tried first,
  then its site's, then those of every site.
- **Chains and loops.** Redirects that follow each other are followed on the server, and the request is sent straight
  to where they end (8 steps at most, `RedirectOptions.MaxHops`). A loop, or a redirect to a page that is not
  published, ends nowhere: the request is answered as not found, and the answer says why.
- **Pages that move leave one.** When a published page's address changes (renamed, moved in the tree, published at
  another address), a redirect from the old address to the page is made, with the addresses below it
  (`Origin = RedirectOrigin.Auto`). It is taken away again when a page takes that address, and with the page when the
  page is deleted for good. `ConfigureRedirects(o => o.Capture = false)` turns it off.
- **An address made from a name steps past a redirect.** While a page's address follows its name (its AutoAddress
  mark), the store never gives it an address a redirect is at: a page named "News" where `/news` redirects elsewhere
  gets `news-2`, so the old address goes on leading where it did. It is checked after each write of the page and
  before a version is published. An address given by hand, with the mark off, is kept as given, and the page then
  takes the redirect's place. Only a redirect at the address itself counts, not a pattern or one of an address
  above, nor one that is turned off or leads to the page itself. `Redirects.Of(db).HeldFor(nodeId, address)` says
  which redirect an address would take the place of. `ConfigureRedirects(o => o.AutoAddressesAvoid = false)` turns
  it off.
- **Looking one up** is a read by an indexed key behind a filter in memory that says at once when an address has no
  redirect, so a site with a million of them answers an unknown address in a few microseconds.

```csharp
builder.AddRelatudeWeb().ConfigureRedirects(o => { o.Capture = true; o.MaxHops = 8; });

// what the site would do with an address, with the steps it takes
var answer = Redirects.Of(db)!.Resolve(RedirectRequest.Of("/old/page?x=1", "www.example.com"), trace: true);
// answer.Url, answer.Status, answer.Rule, answer.Loop, answer.Problem, answer.Steps

// redirects found by code, asked last: every IRedirectSource registered as a service
public sealed class LegacyIds : IRedirectSource {
    public string Name => "Legacy ids";
    public RedirectSourceAnswer? Find(NodeStore db, RedirectLookup lookup) =>
        lookup.Path == "/article.aspx" && lookup.Query is { } q && q.StartsWith("id=") ? new() { Url = "/articles/" + q[3..] } : null;
}
```

`RelatudeRequest.Redirect` is the redirect the request will be answered with, and `RedirectAsked` what was found for it
when it has been asked, for whoever records requests. Relatude.CMS lists, tests, checks and imports redirects in its
interface, and records the ones followed and the addresses not found.

## Search engines and AI (Meta)

Each site has one settings node, `ISiteMeta` (made the first time it is asked for; no page, language or versions),
and Relatude.DB.Web serves from it what search engines and AI read. Nothing to configure for a site to get it.

| Address | What it is |
| --- | --- |
| `/robots.txt` | The admin UI's and Web's own paths disallowed, the AI crawlers the settings block, an optional `Content-Signal` line, lines of the site's own, and the sitemap. `Disallow: /` for a site that is not indexed. |
| `/sitemap.xml`, `/sitemap-{n}.xml` | A sitemap index and its files, each page with its language versions as `hreflang`. |
| `/llms.txt` | The site's name, its summary for AI and its menu's pages with their children, 500 links at most. |
| `{page}.md`, `/index.md` | A page as Markdown, made of its fields; also for a request to the page's own address that asks for `text/markdown`. |
| `/favicon.ico`, `/icon.svg`, `/apple-touch-icon.png`, `/icon-192.png`, `/icon-512.png`, `/manifest.webmanifest` | The site's icon in the sizes asked for (a PNG at `/favicon.ico` too), and the manifest. |
| `/.well-known/security.txt` | The site's security.txt, when it has one. |

They are answered only once an address has turned out to be no page, file or redirect, so a file in `wwwroot` or a
route of the host's always wins.

**Whether a site is indexed** is one rule (`SiteIndexing.Of(http)`): only in the Production environment, with the
site's `AllowIndexing` on, for a request that previews nothing, at the site's primary domain (a site with no domain:
at any host). Staging, localhost, Azure's own host name and secondary domains are never indexed, and say so in an
`X-Robots-Tag: noindex, nofollow` header, a robots meta tag and robots.txt. A site's code can have the last word:

```csharp
builder.AddRelatudeWeb().ConfigureSiteMeta(o => o.Indexable = (http, verdict) => verdict.Indexed && !http.Request.Host.Host.EndsWith(".test"));
```

**Head tags.** For a page the content resolver rendered, the tags its head lacks are added before `</head>` as the
page is written: title (the page's `MetaTitle`, else its name, through the site's title template), description (the
page's `MetaDescription`, else its first text, else the site's), canonical address, robots, `hreflang` for its
languages, Open Graph, `twitter:card`, structured data (WebSite and Organization on the start page; WebPage and
BreadcrumbList elsewhere), the icons, the theme colours and a link to its Markdown. A tag the page has already wins.
A layout can place them itself, and then nothing is added:

```cshtml
<head>
    <meta charset="utf-8">
    <relatude-head />
</head>
```

(`@addTagHelper *, Relatude.DB.Web` in `_ViewImports.cshtml`; `RelatudeHead.For(Context)` from code.) A page has two
fields of its own for this: `SharingImage` (a picture to share it with; else its first picture, else the site's) and
`HideFromSearch` (noindex, and out of the sitemap, llms.txt and the Markdown pages).

**The sitemap on a large site** is kept as files in the database's storage, a file for each 10,000 internal ids, so a
page never changes file. A write of a page marks its file stale, a page whose address changed marks the files of the
pages below it, and a loop writes one stale file again every few seconds; a sweep of page ids every few minutes catches
pages a release or an expiry shows or hides. Nothing is kept or runs until the sitemap is first asked for. On a
database of 390,000 pages a file of 10,000 is made in under a second, and served from storage in a few milliseconds.

**Turning it off.** Each part has a switch on the site's settings (robots.txt, sitemap, the noindex header, head tags,
icons, llms.txt, Markdown pages), `Enabled` turns all of it off for a site, and code turns parts off for every site:

```csharp
builder.AddRelatudeWeb().ConfigureSiteMeta(o => {
    o.LlmsTxt = false;   // this part, for every site
    // o.Enabled = false; // all of it: no address answered, no page touched, nothing in the background
});
```

The settings also hold HTML of the site's own for the head and the start and end of the body, security.txt, and
IndexNow (pages published, changed or taken down are told to IndexNow, off until switched on). The code fields can only
be written by an administrator. A site of its own making answers a page's Markdown with an `IPageMarkdown` service.

## Objects in a text

A text can hold an object that is written out as the page is read, such as a list of links or the week's opening hours. In the
stored HTML it is an element with its kind and its settings:

```html
<relatude-object kind="openingHours" settings="{&quot;days&quot;:5}"></relatude-object>
```

An object is a class with a class for its settings:

```csharp
public sealed class OpeningHoursSettings {
    [Display(Name = "Heading")] public string Heading { get; set; } = "Opening hours";
    [Display(Name = "Days ahead"), Range(1, 30)] public int Days { get; set; } = 7;
}

public sealed class OpeningHours : DynamicObject<OpeningHoursSettings> {
    public override string Key => "openingHours";
    public override string Title => "Opening hours";
    protected override async ValueTask<IHtmlContent?> RenderAsync(OpeningHoursSettings settings, DynamicObjectContext context) {
        var days = context.Db.Query<IOpeningDay>().OrderBy(d => d.Date).Take(settings.Days).Execute();
        if (!days.Any()) return null;
        return await context.ViewAsync("OpeningHours", days) ?? context.Text(settings.Heading);
    }
}
```

```csharp
builder.AddRelatudeWeb().AddDynamicObject<OpeningHours>();
```

- **Finding them**: a page that is written with `Html.Raw(article.Body)` needs nothing more. The site looks for the element in the HTML it
  answers and puts what the object makes in its place, once per object and in the order they come. Pages without one are
  sent as they are. HTML that goes elsewhere, such as an e-mail, goes through `DynamicObjects.RenderAsync(html)`, a
  service of the request.
- **`context.Db`** is the store as whoever reads the page reads it, so nobody is shown what they may not read. `Page` is the page the text
  is on, and `IsPreview` says that an editor is looking.
- **`context.ViewAsync(name, model)`** renders the site's own view, `Views/Shared/Objects/{name}.cshtml` or
  `Pages/Shared/Objects/{name}.cshtml`, and is null when there is none.
- **One that fails** leaves the rest of the page as it is: visitors see nothing in its place, the error is logged, and an editor's
  preview and Development say what went wrong. Each has two seconds. `ConfigureDynamicObjects(o => o.Timeout = …)` changes
  that, and `o.InPages = false` leaves pages alone.
- **Settings** are read by name in any case, each left at the class's default when it is not said. `[Display]`, `[Description]`,
  `[Range]`, `[Required]` and enums are what an editing interface makes its form of, as Relatude.CMS does.

## Videos

`current.GetVideoPlayerHtml(article.Video, new VideoPlayerOptions { Width = 800, Captions = true })` (or
`file.GetVideoPlayerHtml(db, options)`) writes a video as an element holding a plain video, which plays as it is
anywhere:

```html
<relatude-video src="/files/…/clip.mp4" width="800" captions><video src="/files/…/clip.mp4" controls preload="none"></video></relatude-video>
```

HTML stored with such an element (as Relatude.CMS's text editor writes it) works the same, written with `Html.Raw`:
nothing runs on the server as the page is made. A script Web serves makes a player of each element in the browser:
play, a scrubber, volume, full screen, a quality to choose (`Auto`, the versions made, the original) and subtitles on
or off, in the language spoken or, translated, in another. Its attributes: `src`, `poster` (else the video's poster
frame), `width` (the widest it is, in CSS pixels; none fills its box), `autoplay` (muted too), `loop`, `muted`, `captions`
(subtitles on to begin with) and `title`. Keys: Space or K, the arrows, M, C, F. Its colours are
`--relatude-video-accent` and `--relatude-video-bar`.

- **The script** is added to every HTML page that holds `<relatude-video`, before its last `</body>`, as the page is
  written: pages without one are left as they are. A site that adds it itself turns that off with
  `builder.AddRelatudeWeb().ConfigureVideoPlayer(o => o.AddScript = false)` and writes `@VideoPlayer.ScriptTag()`.
- **Its data** comes from `{Path}/video?src=` (`Path` is `/relatude.web`, `ConfigureVideoPlayer(o => o.Path = …)`), read as
  the visitor: a video the visitor may not read is not found, and the plain video is all there is.
- **Qualities** are MP4 versions of the video below its own height, 360, 720 and 1080 pixels on the shorter side by
  default (`o.Qualities`), converted by the database once the player first asks for them, and offered once made.
- **Scrubbing** shows the frame and time where the scrubber is pointed at, and while it is dragged the frame there in
  the video's place at once, the video following. The frames are 120 across the video (`o.ScrubFrames`, 0 for none),
  one animated WebP the database makes when a player first asks, a quick one of its keyframes meanwhile; fetched once
  someone is at the player.
- **Subtitles** are the video's transcript (`FileAdjustmentTranscript`), made by the database's text analysis or by code,
  never by a visitor. Translations of it are offered in the request's site's languages and its `SubtitleLanguages`, when
  the database has a translation service; the first visitor who chooses a language has it translated, once for the
  video and language, and everyone after gets the translation kept.
- **Heard in another language**: with a voice service on the license, the player offers the same languages as its
  sound, where there is a voice for them (`FileAdjustmentVoiceOver`: the translated transcript read aloud over the
  original, which is turned down while somebody speaks). Made, and paid for, once for the video and language, when the
  first visitor chooses it. `o.Voices = false` leaves it out.

## Timing a request

Add `?rdebug=timer` to a page's address and it gets a panel with the time it took, the queries the database ran, the
nodes it read and how many were not cached. Links on the page to the same site carry the parameter, so pages followed are
timed too.

## Adding Relatude.CMS

1. `dotnet remove package Relatude.DB.Server`, then `dotnet add package Relatude.DB.CMS`. The CMS depends on the exact
   Server version it was built with and brings it along, Relatude.DB.Web included.
2. `builder.AddRelatudeCMS(o => …)` in place of `builder.AddRelatudeWeb(o => …)`, `app.UseRelatudeCMS()` and
   `app.MapRelatudeCMS()` in place of `UseRelatudeWeb()` and `MapRelatudeWeb()`. The CMS adds its content model beside
   `AddWebModel()`'s, and `MapRelatudeCMS()` maps the CMS API and interface. The rendering calls, the model, the URL
   manager, seeds, authentication and the site's own routes stay as they are.
3. Set `RelatudeDB:ApiKey` to a license key that includes the CMS, and open `/relatude.cms`, signing in as the
   database's administrator, which its login screen offers on localhost and the admin UI's **Open CMS** anywhere.
4. Only users with `AccessToCMS` on (off by default) and administrators sign in to the CMS, so the site's members stay
   out; give editors it, and turn on signing in with a password in the CMS settings (Sign-in, off by default). The
   database's default write access is *Everyone*: set it to *Administrators* (admin UI:
   Settings › Content › Content defaults) and give editors a group.

The database, the types, the views and the URLs stay as they are; `relatude-for` marks let the CMS's preview open the
field clicked on. The CMS manual's
[Upgrading a site on Relatude.DB.Web](https://cms.relatude.com/manual.html#upgrading-a-site-on-relatudedbweb) has the
whole of it.

## Notes

- `db.Create<T>()` does not persist: follow with `Insert`, or use `CreateAndInsert`. Call `Update` after changing a
  loaded node.
- Relation changes go through `SetRelation`, `AddRelation` and `RemoveRelation`, never assignment.
- Methods that touch data take a `NodeStore db` parameter rather than capturing one.
- Source and issues: <https://github.com/Relatude/Relatude.DB>
