---
name: relatude-db
description: Model, query, and configure apps with Relatude.DB — an open-source C#-native object-oriented graph database with BM25 and vector search, faceting, geo queries, file storage and an admin UI. Use whenever the user mentions Relatude, Relatude.DB, NodeStore, IRelatudeDB, AddRelatudeDB, UseRelatudeDB; attributes [Node], [Relation], [StringProperty], [GeoCoordinateProperty], [ReferenceProperty]; types NodeMeta, FileValue, GeoCoordinate, EmbeddedMap, Reference, References; relation bases OneOne, OneToOne, OneToMany, ManyMany, ManyToMany; query methods WhereSearch, WhereRelates, Include, Preload, Facets, Traverse, ShortestPath; revert APIs BeginRevertWindow, RollbackRevertWindow, DeleteTransactionsAfter; or media APIs like FileAdjustmentImage, ImageCropMode, GetUrl, FileHandler and FileUploadAsync. Also for C# projects referencing Relatude.DB.* namespaces or NuGets, designing node/relation models, writing or debugging Relatude queries, wiring a server in Program.cs, or middleware serving Relatude media URLs — even when Relatude is never named but these patterns appear. Also whenever the user wants to create, scaffold or start a new (empty) Relatude.DB project, web app or API, the answer is the relatude CLI ("relatude new <Name> --projecttype <type>" from the Relatude.DB.Tool dotnet tool, installed with "dotnet tool install -g Relatude.DB.Tool"), after asking whether they want an interactive application (React SPA, csharp_web_react_ts) or a content website with traditional navigation and SEO (server-rendered MVC, csharp_web_mvc).
---

# Relatude.DB

Relatude.DB is an open-source, C#-native **object-oriented graph database** with integrated full-text (BM25) search, vector/semantic search, faceting, geo/spatial queries, file storage and a built-in web admin UI at `/relatude.db`. It runs in-process or server-hosted and targets **.NET 11+**.

Repository: https://github.com/Relatude/Relatude.DB

**The public API can change between versions.** Never promise API stability, and never invent an API that is not documented here or in the reference files. When something is unclear, say so and point the user at the source — the "Where to look in the source" table in `references/pitfalls.md` maps every topic to a path in the repo.

## Which reference file to read

This SKILL.md is the working knowledge for everyday modelling and querying. Read the relevant reference file before going deeper — they are the authority, this file is the summary.

| File | Read it when |
|---|---|
| `references/datamodels.md` | You need the full property-attribute catalogue, marker attributes, `NodeMeta` fields, embedded types, the five relation shapes in detail, or the model builder's validation rules. |
| `references/modelling-patterns.md` | You are designing a real model. Covers facet interfaces / multiple inheritance, the relation-vs-reference-vs-embedded decision, and a complete worked example domain in both flat and composed form. |
| `references/queries.md` | You are writing anything beyond a simple `Where` — search, geo, facets, traversal, shortest path, includes/preloads, paging, cultures. |
| `references/api-quickref.md` | You need the write surface: create/insert/update/delete/upsert variants, relating, transactions, locks, reverting (rollback to an earlier point), file upload and conversion. |
| `references/files-and-media.md` | Anything to do with files: uploading (including chunked uploads of large files), generating media URLs with `FileAdjustment`, image/video conversion, and the middleware that serves it all. |
| `references/setup.md` | You are adding Relatude to an existing project, wiring `Program.cs`, registering a datamodel source, or configuring storage in the admin UI. For a brand-new web app run `relatude new` first — see "Starting a new project" below. |
| `references/configuration.md` | You need the detail: every field of `relatude.db.json`, every `ServerOptions` option and lifecycle event in fire order, and the two ways of registering a datamodel. |
| `references/pitfalls.md` | Before finishing any non-trivial answer. It is the checklist of things that actually bite people, plus the source map. |

## Starting a new project

When the user wants a **new, empty Relatude.DB project** — a web app, a website, an API, "set up Relatude.DB", "scaffold", "hello world" — do not hand-write the csproj, `Program.cs`, `relatude.db.json`, views or a client from memory. The command line tool generates a verified starting point in one command, in one of several **project types**:

```bash
dotnet tool install -g Relatude.DB.Tool            # once; "dotnet tool update -g Relatude.DB.Tool" upgrades it
relatude new --list-types                          # the project types, with what each is suited for
relatude new MyApp                                 # default type csharp_web_react_ts: Backend/ + Client/
relatude new MySite --projecttype csharp_web_mvc   # one server-rendered MVC project
```

Follow these steps, in order:

1. **Check for the tool** with `relatude version`. If the command is not found, install it: `dotnet tool install -g Relatude.DB.Tool` (needs the .NET 11 SDK; the tool ships for .NET 11). If it is installed already, do not reinstall; `dotnet tool update -g Relatude.DB.Tool` brings it to the current version.
2. **Ask which project type the user wants**, unless the request already makes it clear. Run `relatude new --list-types` (`--json` for a machine-readable list) and present each type in a sentence or two. Today there are two:
   - `csharp_web_react_ts` (the default) — a C# ASP.NET Core API in `Backend/` plus a React + TypeScript + Vite client in `Client/`. Suited for **interactive web applications**: rich, app-like user interfaces where a browser client talks to an API. Needs the .NET 11 SDK and Node.js 20+.
   - `csharp_web_mvc` — one C# ASP.NET Core MVC project with controllers and Razor views, HTML rendered on the server. Suited for **content websites with traditional page navigation and SEO**: every page is a crawlable URL with its own title and description, and there is no JavaScript build step. Needs only the .NET 11 SDK.
   When the request says "app", "dashboard" or "interactive", propose the SPA type; when it says "website", "content", "blog", "pages" or "SEO", propose the MVC type — and confirm before generating. Types for other languages and stacks will join the list under the same `language_platform_flavour` naming, so read the list instead of assuming these two.
3. **Run `relatude new <Name> --projecttype <type>`** from the folder that should contain the project (the type may be omitted for the default). `--out <folder>` puts it elsewhere, `--user <name> --password <pw>` sets the admin UI login (optional: on localhost the admin UI needs none), `--force` writes into a non-empty folder, `--json` returns the file list and the next steps as JSON. The name becomes the folder, the C# root namespace (PascalCased, so `my-app` is `MyApp`) and the model namespace `<Name>.Relatude.Models`.
4. **Read the generated `README.md`.** It says how to run the project (SPA: `dotnet run --project Backend --launch-profile https` and `npm install --prefix Client && npm run dev --prefix Client`, then <http://localhost:5173>; MVC: `dotnet run --launch-profile https`, then <https://localhost:7238>), where models go (the `Relatude.Models` folder of the C# project, namespace `<Name>.Relatude.Models`, added to the datamodel by convention with no registration code — and only node types belong there, since every class and interface in that namespace becomes one), and where pages or endpoints go (`Controllers/` plus `Views/` for MVC; `Backend/Program.cs` with `IRelatudeDB` injected plus `Client/src/api.ts` for the SPA).
5. **Build before handing over** — `dotnet build` on the C# project, plus `npm install` and `npm run build` in `Client` for the SPA type — and use the tool on the result: `relatude validate` and `relatude schema` from the folder holding `relatude.db.json` read the model without opening the database; `relatude info` and `relatude query "<Type>.Count()"` open it, so stop the app first (single writer). While it runs, the tools of its own MCP server read it (`.mcp.json`; see *The running application over MCP*).

Both types generate a net11.0 project referencing `Relatude.DB.Server` at the tool's own version (`--package-version` overrides it; keep tool and packages on the same version, the settings file uses the vocabulary of the tool's version) and no plugins: the built-in converters convert JPEG, PNG, WebP, GIF and BMP pictures and take frames and sound from video with FFmpeg, downloaded the first time it is needed, and `Relatude.DB.Plugins.Skia` is added, with its converter registered in `AddRelatudeDB`, when an app needs more image formats such as AVIF; `AddRelatudeDB` / `UseRelatudeDB` and `AddRelatudeAgents` in `Program.cs`, an `.mcp.json` for the last, a middleware serving stored files by URL, `Relatude.Settings/relatude.db.json` with fresh ids, native index engines, a file store and the model namespace, `Relatude.Models/README.md` with a sample node class, and a `.gitignore` that keeps build output and the database folder `Relatude.Data/` out of git. The SPA type adds `/api/hello`, an SPA fallback and the Vite client with a dev proxy for `/api` and `/relatude.db`; the MVC type adds `HomeController`, a `_Layout.cshtml` that writes `<title>` and `<meta name="description">` from `ViewData`, an error page and `wwwroot/css/site.css`, and its README shows a products controller with list, details and search pages.

Two related commands: `relatude init --namespace <Ns>` writes only `Relatude.Settings/relatude.db.json` into an existing project, and `relatude help all` prints the whole CLI reference. When the user wants something no type fits — a console app, a library, an existing solution — skip `new` and follow `references/setup.md`; `relatude init` still writes the settings file.

## The mental model

Everything is a **node**. A node has:

| Ingredient | What it is |
|---|---|
| `Guid Id` | The public identity. The engine also keeps an internal `int __Id` for fast indexing. |
| `NodeMeta Meta` | System-managed metadata: timestamps, culture, revision, ACL, address. Never assign it; write it with `db.UpdateMeta(id, nameof(IInnerNodeMeta.ReadAccess), groupId)` (`references/datamodels.md`). |
| Scalar properties | `string`, `int`, `decimal`, `DateTime`, `bool`, `Guid`, `GeoCoordinate`, `FileValue`, arrays… |
| Embedded data | Owned sub-objects stored inline in the parent — `Embedded<T>`, `EmbeddedOne<T>`, `EmbeddedMap<TKey,TValue>`. A **mirror** shows one of them in many lists. |
| References | A stored `Guid` (or `Guid[]`) pointing at other nodes — one-directional, no reverse index. |
| Relations | Real graph edges declared as their own classes — bidirectional, indexed, traversable. |

There is no separate schema language. **Your C# types are the schema.** Point the engine at a namespace and it builds the datamodel from your interfaces and classes.

## Interfaces are the model

A node type can be an interface, class, record or struct — but **default to interfaces alone**. An interface on its own is a complete node type: `db.Create<IVenue>()` hands back a generated proxy that implements it, tracks changes and lazily loads relations. No concrete class is written, and none is needed.

The reason goes beyond saving a file. The engine records **every interface a node type implements as a parent node type**, and C# lets a type implement any number of interfaces. So interface modelling gives you real multiple inheritance in the datamodel — shared, queryable facets that cut across the hierarchy. Classes, limited to one base, cannot express this. See `references/modelling-patterns.md`; this is the single highest-leverage thing to get right in a Relatude model.

```csharp
using Relatude.DB.Common;         // FileValue, GeoCoordinate, IdKey
using Relatude.DB.Datamodels;     // NodeMeta, RevisionType
using Relatude.DB.Native.Models;  // IName
using Relatude.DB.Nodes;          // attributes, relation bases, Reference, References, EmbeddedMap

namespace VenueApp.Relatude.Models;

public interface IOrganizer : IName {   // IName gives it Name, the node's name
    Guid Id { get; set; }

    [StringProperty(StringType = StringValueType.Email, UniqueValues = true)]
    string ContactEmail { get; set; }

    [AddressProperty]
    [StringProperty(Indexed = true, UniqueValues = true, RegularExpression = @"^[a-z0-9-]+$")]
    string Slug { get; set; }

    [CreatedUtcProperty]
    DateTime CreatedUtc { get; set; }

    NodeMeta Meta { get; }          // read-only on the interface
}
```

That is a complete node type:

```csharp
var org = db.Create<IOrganizer>();          // generated proxy implementing IOrganizer
org.Name = "Nordic Live AS";
org.ContactEmail = "hello@nordiclive.no";
db.Insert(org);

var again = db.Get<IOrganizer>(org.Id);
var all = db.Query<IOrganizer>().Where(o => o.Name.StartsWith("Nordic")).Execute();
```

### Three rules for interface node types

1. **`Meta` is getter-only** — and so are relation, reference and embedded properties. The proxy owns their initialisation; you never assign them. Scalar properties are `{ get; set; }`.
2. **Leave `Id` as `Guid.Empty` on insert** and the store assigns one, or set it yourself first.
3. **Put attributes on the interface.** A property is defined once, on the type that first declares it, so an attribute on a class that merely implements an interface member is ignored. The interface is the single source of truth.

Add `[Exclude]` to any type or property the datamodel should skip.

### When a class is warranted

Classes are fully supported, and there are real reasons to reach for one: you want to `new` nodes up without a store (seed data, tests, import jobs), you want behaviour on the type (computed members, helpers, `ToString()`), or you are deserialising straight into the model type from an external feed. Pairing an interface with a class gives you the interface as the queryable contract and the class as a concrete instantiable form.

Writing a class adds four obligations:

```csharp
public class Organizer : IOrganizer {
    public Guid Id { get; set; }

    // Attributes live on IOrganizer and IName — repeating them here has no effect.
    public string Name { get; set; } = string.Empty;
    public string ContactEmail { get; set; } = string.Empty;
    public string Slug { get; set; } = string.Empty;
    public DateTime CreatedUtc { get; set; }

    public NodeMeta Meta { get; set; } = NodeMeta.Empty;   // read-write on the class
}
```

1. A **parameterless constructor is mandatory** — the model builder throws without one. An `abstract class` is the exception: it is an abstract node type (below), which no node is ever made of.
2. **Initialise every reference-typed member**: `string.Empty`, `FileValue.Empty`, `NodeMeta.Empty`, `[]` for embedded maps, `new()` for relation and reference properties. Interfaces need none of this.
3. `Meta` becomes get/set — still never build one, use `NodeMeta.Empty`.
4. Attributes belong on the interface when the class implements one.

Records work with the `record Foo() { … }` form (to satisfy the parameterless-constructor rule); structs are supported but rarely worth it.

### Pin stable ids early

Without an explicit id the engine hashes the type's full name, so renaming a type or moving its namespace creates a **brand-new type with no data**. Pin `[Node(Id = …)]` and `[Relation(Id = …)]` at the start of a project — it costs nothing then and is painful later. A property's id is derived from its type's id and member name; pin it with the attribute's `Id` to rename it, or read values stored under an id the type no longer has as another property with `[FormerProperty]` on the type (see "Node names" below).

```csharp
[Node(
    Id = "6a1d9f2e-0b41-4c8a-9d7b-3f2c5e8a1b40",
    TextIndex = BoolValue.True,       // include in the BM25 index
    SemanticIndex = BoolValue.False,  // skip the vector index
    TextIndexBoost = 1.5
)]
public interface IOrganizer { /* ... */ }
```

`BoolValue` is tri-state: `Default` (engine decides), `True`, `False`. `[Node]` also takes `MinNoInstances` / `MaxNoInstances`, and what may be made of the type: `Abstract = true` (no node is of the type itself, only of the types inheriting from it; an `abstract class` is abstract without saying so) and `InnerNode = true` (a node of it only lives inside another node's embedded property). The store refuses an insert that breaks either; nodes stored before stay. Each is the type's own, not inherited, and changing it rebuilds nothing. Three more say a type's nodes are settings rather than content, for an editing interface to go by: `NoPreview = true` (no page, so no preview or address), `NoCultures = true` (the same in every language: no site or language) and `NoRevisions = true` (one version: no drafts or publishing). `ReplaceType = nameof(IWebUser)` (an id or a name) on a type that inherits the one named has every new node of that type made as this one, whoever makes it (`Create<T>()`, an insert, a change of type, the admin UI, a CMS): a type is replaced by one type at most, stored nodes keep their type, and `Datamodel.ReplacementOf(typeId)` answers what a new node is made as; a database's override of it that breaks a rule is skipped with a notice. A fourth, `HiddenInCms = true`, has an editing interface list the type only among all types, not where it offers content to create; it is inherited the same way, and is not the model's `Hidden`, which takes a type's nodes out of queries: nothing changes in the database or the admin UI. A type has one when it or a type it inherits from says so (`NodeTypeModel.HasNoPreview`, `HasNoCultures`, `HasNoRevisions`); the database refuses nothing by them, Relatude.CMS keeps to them, and changing one rebuilds nothing.

## Properties: `Indexed` is the flag that matters

A plain property with no attribute works — the engine infers a property model from the CLR type. Add an attribute when you want indexing, validation, faceting or search behaviour.

**A property must be `Indexed = true` to be filtered, sorted or faceted efficiently.** Without it the engine falls back to scanning. This is the most common cause of "why is my query slow", so set it deliberately on every property a query touches.

The string attribute is the richest, and its flags decide what search can see:

```csharp
[StringProperty(
    Indexed = true,             // value index: equality, range, sort, StartsWith, Contains
    IndexedByWords = true,      // BM25 keyword index; also what MatchesSearch needs
    IndexedBySemantic = true,   // vector / semantic index
    PrefixSearch = true,        // allow a "term*" wildcard in a search
    InfixSearch = false,        // allow a "*term" wildcard in a search — expensive, opt in deliberately
    MaxLength = 4000,
    UniqueValues = true,
    RegularExpression = @"^[a-z0-9-]+$"
)]
string Slug { get; set; }
```

Use `[HtmlProperty]` for rich text — it is a `[StringProperty]` pre-set to `StringType = HTML`, so markup is stripped before word indexing. Links in it (and in Markdown) to the site's own pages and files are stored by id, as `rdb:` tokens with their query and fragment kept, and read back as current URLs, so they survive renames; see `references/datamodels.md`.

Two details that trip people up, both in `references/datamodels.md`:

- **`decimal`, `DateTime`, `DateTimeOffset`, `TimeSpan` and `Guid` bounds are passed as strings**, because those are not legal C# attribute parameter types. `MinValue = "0"` (invariant culture), `MinValue = "2000-01-01T00:00:00.0000000Z"` (round-trip "O"), `MaxValue = "1.00:00:00"` (constant "c").
- **Enums use `[IntegerProperty]`** (and `[EnumArrayProperty]` for arrays). The engine stores an int and auto-populates the enum metadata so the admin UI and facets show names, not numbers.

`LegalValues`, `RegularExpression`, min/max, length bounds, `UniqueValues` and `MinNoInstances`/`MaxNoInstances` are all **enforced at write time** — a violating transaction fails rather than silently storing bad data. A `RegularExpression` also has to match the empty string, so the `Slug` above is required; write `^([a-z0-9-]+)?$` for an optional value. String `LegalValues` always let the empty string through, and enums are not held to their `LegalValues`. On strings, `Trim` and `CaseTransform` rewrite the value before these checks (and before it is stored), `LegalCharacters` restricts the characters, `RegularExpressionMessage` is the error text for a pattern, and `UniqueValues` ignores case unless `CaseSensitive = true`. Refused values throw `ValueConstraintException` with a message fit for end users.

Five marker attributes tag structural roles, at most one property per type per role: `[AddressProperty]`, `[PublicIdProperty]`, `[InternalIdProperty]`, `[CreatedUtcProperty]`, `[ChangedUtcProperty]`.

### Node names: `IName`

**A node's name is the one property `IName.Name`** (`Relatude.DB.Native.Models`, `[StringProperty(Indexed = true)]`, id `NodeConstants.NamePropertyId`). A type has a name if and only if it inherits `IName` (`NodeTypeModel.HasName`): an interface inherits it and declares no `Name` of its own (redeclaring it fails the build), a class implements it with a plain `public string Name { get; set; } = "";` and no attribute. Nothing is guessed from other properties: a type without `IName`, or an empty `Name`, has no name. The admin UI shows a node by its name, else its address, else its id; GraphQL has it as the system field `name`; relation and reference facets label buckets with it (else the related node's id); `[RelationProperty(TextIndexRelatedName = true)]` puts related nodes' names into a node's text. `NodeName.Of(nodeData)` (`Relatude.DB.Datamodels`) gives it from an `INodeData`, or null. It has a value index only, so `MatchesSearch` does not apply to it (`WhereSearch` finds names through the node's text index). That one value index holds every named type's names, so one query sorts or filters across types:

```csharp
db.Query<IName>().OrderBy(n => n.Name).Page(0, 50).Execute();   // every named type, A to Z
db.Query<IName>().Where(n => n.Name == "Oslo").Execute();
```

The datamodel must contain `IName`, like every type a node type inherits: `dm.Add<IName>()`, or `dm.AddNamespace<ISystemUser>()` for the engine's whole model (`relatude new` / `relatude init` write a source for `Relatude.DB.Native.Models`). The engine's `ISystemUser`, `ISystemUserGroup`, `ISystemCollection` and `ISystemCulture` inherit it (a culture's `Name` is its English name, beside `NativeName` and `CultureCode`).

To move a type that stored its own `Name` or `Title` onto `IName` without losing the values, name the old property's id with `[FormerProperty]` (`AllowMultiple`): values its nodes stored under a property the type no longer has are read as the property named, one of its own or inherited; a node that also has a value under the new property keeps that one; nodes are stored under the new property when next written; types inheriting it read the same way. The id is the one pinned with `Id =`, or the one derived from the type's id and member name, as the datamodel JSON in the database's `datamodels` folder shows. The indexes of the property named are filled again from the log once, at the next open, so `Where` and `OrderBy` on it find the values read through the attribute; every other index is kept. The datamodel editor warns (`own-name`) about a property of a type's own called `Name` and suggests exactly this.

```csharp
[Node]
[FormerProperty("42c0ded9-2148-eff3-b91f-d686f8b2b3da", nameof(IName.Name))] // its own Name, stored before
public class Brand : IName {
    public Guid Id { get; set; }
    public string Name { get; set; } = "";
}
```

## Relations, references, embedded — the decision you make most often

|  | Embedded | Reference | Relation |
|---|---|---|---|
| Identity | none — owned by parent | target is an independent node | both sides independent |
| Direction | n/a | one-way | bidirectional, automatic |
| Reverse lookup | n/a | by the link index (`db.Links.To`, `WhereLinksTo`), published versions | **yes, indexed** |
| Traversable (`Traverse`, `ShortestPath`) | no | no | **yes** |
| Filter by target | no | yes, with `Indexed = true` | yes, `WhereRelates` |
| Order preserved | yes | `References<T>`: yes | **yes, per side** — reorder with the `MoveRelation…` family |
| Duplicates | yes | `References<T>`: yes | no — relating an existing pair throws |
| Cost to change | rewrites parent node | rewrites parent node | index update, no node rewrite |
| Lifecycle | dies with parent | independent | independent |

Decision guide:

- Child has no meaning outside the parent and is never queried independently → **embedded**.
- You need the **same target more than once** and never need the reverse lookup → **`References<T>`**. Ordering alone is no longer a reason to choose this — relations are ordered too.
- You point at one thing cheaply and never ask "what points at me?" → **`Reference<T>`**.
- You need reverse navigation, traversal, relation filters, relation facets, reorderable ordering, or referential bookkeeping → **relation**. When in doubt, this is the right default.
- Several parents show the **same embedded object** → keep it once, in an `EmbeddedOne<T>` of a node of its own, and give each parent's list a **mirror**: `page.Blocks.AddMirror(shared.Block)`. It reads as embedded data and is changed in one place (`references/datamodels.md`, *Mirrors*).

### Relations are graph edges, not foreign keys

You never store `VenueId` on an event. Declare a relation class and expose one nested property class per side. Relating A to B automatically relates B back to A.

```csharp
public class EventsAtVenue : OneToMany<IVenue, IEvent> {
    public class Venue : One { }     // goes on IEvent  — the "one" side
    public class Events : Many { }   // goes on IVenue  — the "many" side
}

public interface IVenue {
    EventsAtVenue.Events Events { get; }     // many events at this venue
}

public interface IEvent {
    EventsAtVenue.Venue Venue { get; }       // the one venue of this event
}
```

Five shapes exist and no others: `OneOne<T>` (symmetric 1↔1, nested `One`), `OneToOne<TFrom,TTo>` (`OneFrom`, `OneTo`), `OneToMany<TOne,TMany>` (`One`, `Many` — the workhorse), `ManyMany<T>` (symmetric, `Many`), `ManyToMany<TFrom,TTo>` (`ManyFrom`, `ManyTo`). There is no zero-or-one and no asymmetric many-to-one — model the asymmetric case as `OneToMany` in the appropriate direction. **If the edge itself carries data** (a ticket price, a role), promote the edge to a node type with two relations hanging off it.

You may omit a side you do not need; declare both only when you want navigation in both directions. On concrete classes, initialise with `new()`.

The "one" side is an `OneProperty<T>`: `IsSet()`, `Count()`, `Get()` (throws when unset), `TryGet(out …)`, `Contains(id)`. The "many" side is a `ManyProperty<T>`: `Count()` (from the index, does not load nodes), `Contains(id)`, `Get()`, `foreach` (lazy), and `Query()` — which returns a full node query rooted at that relation, so everything in `references/queries.md` composes onto it.

### Relation lists are ordered

Each node keeps its related items in a **fixed order per side**, so a "many" side is a list rather than a set. `Relate` appends to the bottom, and enumerating the side yields the stored order. That order is a real modelling feature — use it for hand-curated sequences (a programme running order, a menu, a gallery) instead of adding a `SortIndex` property.

Reorder with the `MoveRelation…` family on `NodeStore` or `Transaction`:

```csharp
db.MoveRelationToTop<IVenue>(venue, v => v.Events, headliner);
db.MoveRelation<IVenue>(venue, v => v.Events, ev, offset: -1);      // negative = toward the top
db.MoveRelationAfter<IVenue>(venue, v => v.Events, ev, anchor: other);
db.SetRelationOrder<IVenue>(venue, v => v.Events, orderedEvents);   // replace the whole order
```

Every method takes a single item or a collection, and multi-item moves behave like a list UI: the selection keeps its internal order and compacts against the ends. Positions are clamped, so moving past the top or bottom never throws. Full overload list in `references/api-quickref.md`.

For a many-to-many relation **each side is ordered independently** — reordering a venue's events says nothing about the order of venues on an event.

### The reference enumeration trap

`Reference<T>` and `References<T>` both implement `IEnumerable<T>`, but **`foreach` only yields preloaded data**. Without `.Preload(...)` in the query, the loop silently yields nothing. Use `.Get()` / `.TryGet(out …)` for lazy access, and `foreach` only after a preload. This is deliberate: it makes accidental N+1 loads impossible. (A relation's `Many` side *does* load lazily in `foreach` — the trap is references only.)

### What links to a node: the link index

A reference has no reverse end, and a link in a text has none either. The database keeps a **link index** for
both: for every published version, the nodes it points at by `Reference`/`References` properties and by the links,
pictures and players of its HTML and Markdown (inner nodes' too) and the mirrors in its embedded lists (kind `Mirror`),
and the addresses it links to.

```csharp
db.Query<IArticle>().WhereLinksTo(pageId).Execute();                 // who links to a node
db.Query<IArticle>().WhereLinksToUrl("https://example.com/a").Execute(); // who links to an address
Guid[] sources = db.Links.To(pageId);       // ids alone, of any type
NodeLink[] links = db.Links.From(articleId); // what a node links to: Kind, Node or Url, PropertyId, Path
```

Published versions only, like the search index (`db.Links.From(id, revisionId)` reads a draft itself); made by the
text indexing task, so a moment behind a write (`db.Links.Status.Queued`); read access holds; relations are not in
it. In the query language: `WhereLinksTo("<id>")`, `WhereLinksToUrl("<address>")`. The setting `EnableLinkIndex`
(on by default) turns it off.

## Writing data

`db` below is `relatude.AdminDB`, a `NodeStore`.

```csharp
var venue = db.Create<IVenue>();
venue.Name = "Sentrum Scene";
venue.Slug = "sentrum-scene";
venue.Location = new GeoCoordinate(59.9200, 10.7480);
venue.Capacity = 1750;
db.Insert(venue);                     // returns TransactionResult

// …or in one call
var ev = db.CreateAndInsert<IEvent>((e, t) => {
    e.Title = "Winter Session";
    e.StartsUtc = new DateTime(2026, 11, 14, 19, 0, 0, DateTimeKind.Utc);
    e.Price = 450m;
    e.Status = EventStatus.Published;
    e.Tags = ["live", "electronic"];
});

db.Relate<IVenue>(venue, v => v.Events, ev);     // bidirectional — either side works
```

The suffix convention is consistent across the whole API: bare name / `OrFail` → throw when the precondition fails; `IfExists` / `IfNotExists` → no-op; `Force…` → skip change detection and write anyway. Every mutating call returns a `TransactionResult` and accepts `flushToDisk: bool = false` — the queued default is what you want in hot paths.

Batch related writes in a transaction, which mirrors every mutating `NodeStore` call:

```csharp
var t = db.CreateTransaction();
t.Insert(venue);
t.Insert(ev);
t.Relate<IVenue>(venue, v => v.Events, ev);
TransactionResult result = t.Execute();
```

### Reverting: experiment on real data, then roll back

The store can be put back to an earlier point by **permanently deleting every transaction after
it** — built precisely so an agent can experiment or seed against a real database without copying
it. Prefer the revert window when you control the session:

```csharp
long ts = db.BeginRevertWindow();   // mark the rollback target
// ... insert, update, delete, query freely ...
db.RollbackRevertWindow();          // discard everything since Begin — the exact prior state
// or db.CommitRevertWindow();      // keep everything
```

Rollback inside a window is cheap (log truncation + reload, no index rebuild). Without a window, `db.DeleteTransactionsAfter(ts)` reverts to any
remembered `db.Timestamp`, even across restarts, at the cost of rebuilding whatever persisted state
advanced past the point; pass `dryRun: true` to preview. From the outside, the CLI does the same:
`ts=$(relatude timestamp)` … `relatude revert --after $ts --yes`. It is destructive and global
(other writers' transactions in the range are deleted too), files uploaded by deleted transactions
stay behind as orphans, and closing the store ends an open window as a commit.

Full write surface, locks, reverting, file upload and conversion: `references/api-quickref.md`.

## Querying

Every query is built with `IQueryOfNodes<TNode, TInclude>` and finished with `Execute()`. **Chain order does not matter** — the builder composes a plan rather than executing step by step.

```csharp
var result = db.Query<IEvent>()                              // entry point
    .Where(e => e.Status == EventStatus.Published)           // filters
    .WhereSearch("jazz quartet", semanticRatio: 0.5)         // hybrid keyword+vector search
    .Include(e => e.Venue)                                   // eager loading
    .OrderBy(e => e.StartsUtc)                               // sorting
    .Page(0, 20)                                             // paging
    .Execute();
```

`Query<T>()` matches `T` **and every type descending from it** — that is the feature that makes facet-interface queries work, and the thing to narrow with `WhereTypes` when you want one concrete type only.

Prefer builder methods over LINQ on the result set: the result set is already materialised, so `.Where()` on it runs in your process, while `.Where()` on the builder runs in the engine against the indexes.

The moves worth knowing, all detailed in `references/queries.md`:

```csharp
.WhereSearch(text, semanticRatio)   // search as a filter, keeps composing
.Search(text, semanticRatio)        // search as ranking, returns scored hits
.Where(e => e.Title.StartsWith("Winter"))       // ordinal prefix, one index range scan
.Where(e => e.Title.Contains("jazz"))           // ordinal substring; element on an array property
.Where(e => e.Description.MatchesSearch("jazz"))// search one property, composes with || and !
.Where(v => v.Location.IsWithin(oslo, 5_000))   // geo, accelerated by the spatial index
.WhereRelates(e => e.Venue, venueId)            // filter by graph edge, loads neither side
.Include(e => e.Attendees, top: 50)             // eager-load relations
.Preload(e => e.Cover)                          // eager-load Reference / References
.Traverse(a => a.Friends, maxLevel: 2)          // breadth-first walk, cycle-safe
.Facets().AddValueFacet(e => e.Status)          // filter sidebar buckets
.GroupBy(e => e.Venue).Select(g => new { g.Key, N = g.Count() })  // SQL GROUP BY, LINQ shape, no nodes
.Pivot().AddRow(e => e.Venue).AddSum(e => e.Price)  // pivot table: groups x measures, no nodes
.SelectId()                                     // ids only, no node materialisation
.Page(2, 25)                                    // paged — gives you TotalCount for free
```

Use `Count()` on the builder (answered from the index) rather than `Execute().Count()`. Use `Page(p, n)` rather than `Skip().Take()` so `TotalCount` comes back with the page.

## Configuration and startup

Three surfaces, and they compose. `references/configuration.md` has the full field list.

**`relatude.db.json`** sits in `Relatude.Settings/` in the app's folder (below `DefaultDataFolderPath`, resolved against the content root; relative paths in it still resolve against that folder, and a file an older version left in the folder itself is moved into `Relatude.Settings/` at start) and owns everything that is not code: storage backends, index engines, file stores, AI providers, admin credentials, and the datamodel sources. **It is created from a default template if missing — and that template points at the bundled demo model**, so a store full of `Relatude.DB.Demo.Models` types means the file was never configured. The admin UI edits the same file and rewrites it wholesale. The database lives in `Relatude.Data/` and scratch files in `Relatude.Data.Temp/`; commit `Relatude.Settings/`, never the other two. The server finds the three folders whatever the case of their names and renames none, so an installation with `relatude.settings` and `relatude.data` keeps them, on Linux too.

**The `RelatudeDB` configuration section** overrides the file from standard ASP.NET configuration — appsettings.json, `appsettings.{Environment}.json`, environment variables, user secrets. Same shape as `relatude.db.json`, merged key by key (array elements match on `Id`, else position), values coerced from strings, unknown keys warned about at startup. Overridden values are stripped again before saves, so **credentials belong here, not in the file** — and an admin-UI edit to an overridden key does not stick.

```jsonc
// appsettings.Development.json
{ "RelatudeDB": { "MasterUserName": "admin", "ContainerSettings": [{ "LocalSettings": { "AutoBackUp": false } }] } }
```

**`ServerOptions`** in `Program.cs` owns what only code can express — file converters and the lifecycle callbacks:

```csharp
builder.AddRelatudeDB(options => {
    options.FileConverters.Add(new SkiaImageConverter(1));      // optional: more image formats, tried before the built-in converters
    options.OnDatamodelInit = (dm, container) => dm.AddNamespace<ITicket>();   // types outside *.Relatude.Models
    options.OnStoreInit = db => db.RegisterTransactionPlugin(new AuditPlugin());
    options.OnStoreOpenBackground = db => Seeder.SeedIfEmpty(db);   // never in OnStoreOpen — it blocks
});
```

Fire order: *file read, `RelatudeDB` section merged* → `OnServerSettingsInit` → `OnContainerSettingsInit` → `OnStoreSettingsInit` → *JSON datamodel sources load* → *models by convention added* → `OnDatamodelInit` → `OnStoreInit` → `OnStoreOpen` / `OnStoreOpenBackground` → `OnStoreClose`. **Every callback's exceptions are caught and logged, never rethrown** — a callback that silently did nothing is a startup-log question, not a crash. Values a callback sets are written back to the file on admin-UI saves; only configuration-section values are stripped. `AddRelatudeDB` may be called any number of times and in any order: every call configures the same `ServerOptions`. A library hooks into the start with services (`Relatude.DB.NodeServer`), never by chaining a callback, which a host's later assignment would replace: an `IDatamodelInitializer` adds its model types to every datamodel right after `OnDatamodelInit` (also run when the admin UI checks a draft model, so it only adds types), an `IStoreInitializer` registers plugins and runners on every store right after `OnStoreInit`, and an `IStoreOpenHandler` seeds or starts work once a store is open, on a background thread, the handlers one after another in registration order.

### The running application over MCP

`builder.AddRelatudeAgents();` beside `AddRelatudeDB` (package `Relatude.DB.Server`; projects made by `relatude new` have it, with an `.mcp.json`) gives an agent tools inside the running application, at `/relatude.db/mcp`: in Development only, for requests from the same computer, with no key. **When these tools are there, use them in place of guessing**: `app_overview` first; `model_describe` after a change to a type and a restart, to see what the database made of it; `errors_recent` when a request fails or the database does not open; `query`, `node_get` and `node_write` for the data (`query` takes `"as": "anonymous"` to see what a visitor reads); `logs`; and `guide` for these skills' text. The model is changed in C#, never by a tool. `relatude query` and `relatude info` need the application stopped; these do not. To add it to a project: the line, then `{ "mcpServers": { "relatude-app": { "type": "http", "url": "http://localhost:<port>/relatude.db/mcp" } } }` in `.mcp.json`, with the `http://` address of `launchSettings.json`.

### Encryption at rest

`LocalSettings.Encryption` in `relatude.db.json` encrypts what the database stores: `EncryptLog` (the log file, which holds every node and relation, and the secondary log), `EncryptBackups` (every backup written) and `EncryptFiles` (uploads into MultiFile FileValue providers). All three are off by default, and a switch that is on without `Key` stops the database from opening. `Key` is 32 random bytes in base64 and a secret: keep it in user secrets or configuration, never in the settings file, and keep a copy, as nothing encrypted reads without it. To change it, move the old key to `OldKeys`. The indexes, state files, caches and converted files are not encrypted: use volume encryption for those. After turning a switch on or off, the job `encrypt-log` converts the log in place with the database running, and `encrypt-files` writes the stored files again. A copy of the log is kept as asked whatever the log is: `CopyStore(key, io, LogCopyEncryption.Encrypted("a key"))`, `LogCopyEncryption.Plain`, `LogCopyEncryption.AsBackups`.

### Three ways to register a datamodel

They are additive: JSON sources load first, then the models by convention are added, then `OnDatamodelInit` adds to the same `Datamodel` (a type added twice is added once).

**Models by convention, the normal way.** At start the server adds to every datamodel each class and interface of the application's own assembly in a namespace with the parts `Relatude.Models` or `Models.Relatude` next to each other, after at least one part of the application's own: `MyApp.Relatude.Models`, `MyApp.Relatude.Models.Blocks`, `MyApp.Models.Relatude` (`DatamodelExtensions.IsModelNamespace(ns)`). So the model goes in a folder named `Relatude.Models` and needs no registration code. Every class and interface there becomes a node type or relation, so keep only models there. `options.ModelsByConvention = false` turns it off; a class library's models are added with `dm.AddModelsByConvention(typeof(X).Assembly)` in `OnDatamodelInit`. A store built by hand (`new Datamodel()`) gets nothing by convention.

**Good to know.** Inside an app whose namespace has a part named `Relatude` (`MyApp.Relatude.Models`), the word `Relatude` written in the app's own namespaces means `MyApp.Relatude`. `using Relatude.DB.Nodes;` lines at the top of a `.cs` file (above its `namespace` line) and `@using` lines in MVC views work as always; in Razor Pages and Blazor components write `@using global::Relatude.DB.Web`, and write a full name as `global::Relatude.DB.Nodes.NodeStore`. With `ImplicitUsings` on, the `Relatude.DB.Server` package adds global usings for `Relatude.DB.Common`, `Relatude.DB.Datamodels`, `Relatude.DB.Nodes`, `Relatude.DB.Web` and `Relatude.DB.Web.Models` (`<RelatudeGlobalUsings>false</RelatudeGlobalUsings>` leaves them out).

**Moving existing models into `Relatude.Models`.** A type's id, and its properties' ids, are derived from its full name unless `[Node(Id = "…")]` pins it (relations: `[Relation(Id = "…")]`), so a type moved to another namespace no longer finds its nodes. Read each type's and relation's id on the admin UI's datamodel page, pin it, then move it.

```jsonc
// relatude.db.json — no rebuild needed to change the model
"DatamodelSources": [{
  "Type": "CompiledTypes",           // or RuntimeTypes (model files on disk, always JSON)
  "Namespace": "VenueApp.Relatude.Models",    // matched exactly, not by prefix
  "Reference": "VenueApp"            // assembly name; null = the entry assembly
}, {
  "Type": "CompiledTypes",           // the engine's own model, IName among it
  "Namespace": "Relatude.DB.Native.Models",
  "Reference": "Relatude.DB.NodeStore"
}]
```

```csharp
// Program.cs — refactor-safe, fails at compile time instead of at boot
options.OnDatamodelInit = (dm, container) => {
    dm.AddNamespace<ISystemUser>(); // the engine's own model: users, groups, cultures, IName
    dm.AddNamespace<ITicket>();     // every node & relation type in that namespace, outside *.Relatude.Models
    dm.Add<IInvoice>();             // one type plus everything it references (not the types it inherits)
};
```

Every type a node type inherits must be in the datamodel, `IName` included, or the build fails.

Prefer the convention for the app's own model, and code for models elsewhere; prefer JSON when the model must change without a rebuild or differs per deployment. The kinds are `CompiledTypes` (compiled classes, by assembly + namespace) and `RuntimeTypes` (model files on disk read at open, always JSON). The older names `TypeReference`/`AssemblyNameReference` and `TextFiles`/`JsonFile`/`CSharpCodeFile` still read, but on load a settings file's `TypeReference` is rewritten to `CompiledTypes` and its file-based sources are dropped — compiling C# model files at open is gone. A `CompiledTypes` source with `SourceCodePath` can be written by the admin UI model editor; with `GenerateModelFile` too, the editor owns that folder and regenerates every file in it at activation.

**Admin credentials are not created for you.** `MasterUserName` / `MasterPassword` are null until set, login throws "No master user configured on the server" until then, the stored user name must be **lowercase**, and without `TokenEncryptionSecret` every restart logs everyone out.

## Files, media and URLs

A `FileValue` property is a slot in the file store; the bytes never live in the node. Four steps get a file from disk to a browser, and `references/files-and-media.md` covers all of them properly.

**1. Upload — after the node is stored.** `FileValue.PropertyPath` is `null` on an unsaved node, so insert first.

```csharp
await db.FileUploadAsync<IArticle>(article, a => a.Photo, stream, "cover.jpg");
```

Large files go in chunks instead — `InitiateMultipartUploadAsync` → `AppendMultipartUploadAsync` (**in order**) → `FinalizeMultipartUploadAsync`, guarded by `FileStoreSupportsMultipartUploads`. The session is in-memory, per store instance, and expires after 10 minutes idle.

To give another node the same file, `FileCopyAsync(fromId, propertyId, toId, propertyId)` (or a list of `(PropertyPath From, PropertyPath To)` pairs, written in one transaction) beats download-and-upload: with `SameHashSameFile` the copy shares the stored file and no bytes move. In a transaction of your own, `td.CopyFile(from, to)` does the same, so a node and its file can be inserted together; its `Result` is the target's value once the transaction has run.

**2. Build a URL, describing the variant you want.** The adjustment is encoded *into* the URL — there is no server-side list of allowed sizes.

```csharp
var adj = new FileAdjustmentImage {
    Width = 440, Height = 400,
    CropMode = ImageCropMode.Fill,
    RequestedFormat = FileFormat.Webp,
    Quality = 85,
};
var url = db.GetUrl(article.Photo, adj);       // throws if the file slot is empty
```

For a picture whose shape changes with the layout (a card 4:3 on desktop, square on a phone), a URL with a size is the right crop for one shape only. `file.GetDynamicImageHtml(db, maxWidthPx, maxHeightPx, options)` (namespace `Relatude.DB.Common`, returns `HtmlString`) writes a `<span class="relatude-image">` box that fills the element it is put in, holding the whole picture fitted inside the maximum (a limit on the file, not the display); pure CSS (a size container, the store's Fill/Fit/Stretch/Auto arithmetic in `cqw`/`cqh`) crops it to the box by the picture's `ImageFileMeta.CropMode`, `FocusPoint` and `BackgroundColor`. `DynamicImageOptions.Adjustment` carries format, quality and tone to the server, and its crop mode, focus and background override the picture's; `DefaultCropMode` is for pictures naming none (else `Fit`). Give the parent element its size (`aspect-ratio`, a height, a grid cell); with none, the box takes the picture's proportions.

`FileAdjustmentVideo` transcodes video (an MP4 comes out 8-bit H.264 with its index first, so every browser plays it); `FileAdjustmentMeta` returns conversion status and metadata as JSON. An *image* adjustment on a *video* file extracts a still frame — that is what `TimeOffsetMs` is for.

**3. Conversion runs in the background.** The URL is not servable the moment you build it. Check `db.IsFileReady(path, adj, requestIfNot: true)`, and expect a generated status placeholder — not an error — while it runs. Converters must be registered at startup (`options.FileConverters.Add(new SkiaImageConverter(1))`), or every conversion fails.

**4. Serve it from your own middleware.** Relatude.DB maps no file endpoint. The whole thing is `TryParseUrlForContent` plus `FileHandler.HandleFileAsync`, which gives you cache headers, `Content-Disposition` and HTTP range support (so video seeking works; a range needs a seekable stream, which files on local disk are, while blob-stored files are served whole). A layer that parses URLs before deciding what serves them calls `TryParseUrl` once and `GetUrlContentAsync(keys)` for the files:

```csharp
public async Task Invoke(HttpContext http, IRelatudeDB relatude) {
    if (RelatudeDBRuntime.IsReady) {
        var url = http.Request.Path.Value + http.Request.QueryString;   // query string included!
        if (relatude.AdminDB.TryParseUrlForContent(url, out var c) && c.Stream != null) {
            var result = await FileHandler.HandleFileAsync(
                http, c.Stream, c.FileName, c.Attachment, c.ContentType, c.Cacheable);
            await result.ExecuteAsync(http);
            return;
        }
    }
    await _next.Invoke(http);        // everything that is not ours falls through
}
```

Register it **before** `UseStaticFiles()`, so content addressed by a database URL wins over a file of the same name in `wwwroot` — and note the default URL root is `/`, so it sees every request.

## Top pitfalls to watch for

The full checklist is `references/pitfalls.md` — read it before finishing any non-trivial answer. The ones worth carrying in your head:

- **`Reference`/`References` `foreach` yields nothing unless preloaded.** Use `.Get()` / `.TryGet(out …)` or `.Preload(...)`.
- **Never construct a `NodeMeta`.** Default to `NodeMeta.Empty` and never assign it; write meta through `db.UpdateMeta`.
- **Put attributes on the interface, not the implementing class.**
- **A node's name is `IName.Name` alone.** A `Name` or `Title` a type declares itself is an ordinary property; inherit `IName` (and keep stored values with `[FormerProperty]`), and keep `IName` in the datamodel.
- **Two parent interfaces may not declare the same property name**, and **property overriding is not supported.** Both are caught at model-build time.
- **Nullable value types are not supported** — no `int?`, `DateTime?`, `GeoCoordinate?`. Use the type's empty value; that is what `GeoCoordinate.Empty` and `FileValue.Empty` are for.
- **Never `OrderBy` a `GeoCoordinate`.** Storage order follows a Z-order curve — spatially coherent, meaningless to a human. Filter by radius in the engine, then sort by `DistanceTo` on the materialised page.
- **`GeoCoordinate.Empty` never matches `IsWithin`** and every distance to it is infinite. That is by design.
- **You cannot read an embedded map by key until the parent is persisted.** Before insert, only `Add` is safe.
- **Filter, sort and facet only on `Indexed = true` properties.**
- **A `Where` takes to the indexes the conditions they can answer.** Of conditions joined by `&&`, the indexed ones filter first and the rest are evaluated row by row on what is left. An `||` with an unindexed side is evaluated row by row whole, and so is a `Where` mixing the two kinds when the context reads unpublished content or selected revisions: the indexes hold what is published.
- **`MatchesSearch` needs `IndexedByWords = true` and has no unindexed fallback**, unlike every other filter. It matches indexed *words*, so it will not find "waterproof" from `"proof"` — `Contains` will. And `PrefixSearch`/`InfixSearch` are about `term*`/`*term` wildcards in a search, not about the `StartsWith`/`Contains` methods.
- **`Traverse` and `ShortestPath` work over relations only** — not references, not embedded data. Needing traversal is the signal to model the link as a relation.
- **`Relate` appends to the bottom of the relation list, and relating an existing pair throws.** Order is preserved per side; change it with `MoveRelation…` / `SetRelationOrder`, not by re-relating.
- **`relatude.db.json` is created with the demo model if missing**, and the admin UI rewrites the whole file when anything is saved from it.
- **The `RelatudeDB` configuration section wins over `relatude.db.json` and is stripped from saves** — an admin-UI edit to an overridden key does not stick, and overlays cannot remove elements or set null.
- **Datamodel source namespaces are matched exactly, not by prefix**, and three of the six source types are not implemented.
- **A file can only be uploaded to a node that is already stored** — `FileValue.PropertyPath` is `null` before that — and `GetUrl` throws on an empty file slot.
- **File conversion is asynchronous, and a not-ready variant serves a status placeholder rather than failing.** Never cache a response whose `UrlContent.Cacheable` is `false`.
- **The `FileAdjustment` is the conversion cache key.** Identical parameters hit the cache; varying them per request means unbounded conversions. Use a few presets, and turn on `HashPropertyUrls` in production so only URLs you signed are honoured.
- **`GetUrl(…, absolute: true)` throws `NotImplementedException`** in the current `DefaultUrlProvider`. Prefix the relative URL yourself.

## How to behave with this skill

1. **Default to interface-only node types.** Offer a paired class only when the user has a stated reason (instantiation without a store, behaviour on the type, external deserialisation), and explain the four extra obligations when you do.
2. **Reach for facet interfaces when the model has more than two or three node types.** Cross-cutting properties like a slug, timestamps or a location belong in a small shared interface; the name is `IName`, which such an interface inherits. Read `references/modelling-patterns.md` and show the user the query-time payoff — one indexed query across heterogeneous types instead of one query per type merged in memory.
3. **Set `Indexed = true` deliberately** on everything you filter, sort or facet, and say why when you do.
4. **Prefer builder methods to LINQ on result sets**, `Page` to `Skip`/`Take`, builder `Count()` to `Execute().Count()`, and `SelectId()` when only ids are needed.
5. **Use the expression overloads** of `Relate`, `WhereRelates`, `Include`, `Preload` and `FileUploadAsync` — they are readable and type-checked.
6. **Push back when a relationship does not fit the five shapes.** If the edge carries data, say so and promote it to a node type.
7. **Treat media as a pipeline, not a call.** Whenever a user asks for thumbnails, resizing or video, cover all four steps: converters registered at startup, the adjustment preset, the readiness check, and the middleware that serves the URL. Skipping any one of them produces something that looks right and serves nothing. The adjustment fields are a fixed catalogue in `references/files-and-media.md` — do not invent options.
8. **Recommend the admin UI datamodel browser** after any modelling change — it shows each type's parent chain, which is the fastest way to confirm facet interfaces really landed as parent node types and that a property really is indexed.
9. **Do not fabricate.** The docs are thin and the API can change between versions. If something is not covered here or in the references, say so plainly and point at the mapped source path.
10. **Start new projects with `relatude new <Name> --projecttype <type>`**, installing `Relatude.DB.Tool` first when `relatude version` fails, and ask the user which project type fits before generating — an interactive application (React SPA, `csharp_web_react_ts`) or a content website with traditional navigation and SEO (server-rendered MVC, `csharp_web_mvc`); `relatude new --list-types` has the current list (see "Starting a new project"). Never scaffold a Relatude.DB web app by hand when the tool can generate a verified one; build it and run `relatude validate` before handing it over.
