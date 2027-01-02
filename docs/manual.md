# Data Modelling & Querying with Relatude.DB

**A practical manual**

Relatude.DB is an open-source, C#-native object-oriented graph database with integrated full-text
(BM25) search, vector/semantic search, file storage, faceting and a built-in admin UI. It runs
in-process or server-hosted, and targets .NET 11+.

This manual shows how to shape your data, write it and get it back out, and covers the tools and
services around the engine. It uses **one running example domain**, a venue-and-events platform, so
each concept builds on the last.

> This manual describes version 1 of Relatude.DB. The source is at
> [github.com/Relatude/Relatude.DB](https://github.com/Relatude/Relatude.DB).

---

## Table of contents

**Part I — Data modelling**

1. [The mental model](#1-the-mental-model)
2. [Your first node type — and why interfaces win](#2-your-first-node-type) · [the `[Node]` attribute](#the-node-attribute)
3. [Scalar properties and their attributes](#3-scalar-properties-and-their-attributes) · [3.1 overriding attributes](#31-overriding-attributes)
4. [Marker properties](#4-marker-properties) · [node names](#node-names-iname)
5. [Geo coordinates](#5-geo-coordinates)
6. [Files](#6-files) · [6.1 file analysis](#61-file-analysis)
7. [Embedded data](#7-embedded-data)
8. [References — lightweight pointers](#8-references--lightweight-pointers)
9. [Relations — the graph edges](#9-relations--the-graph-edges) · [9.1 ordered relation lists](#91-relation-lists-are-ordered) · [9.2 rules for what goes where](#92-rules-for-what-goes-where)
10. [Choosing between relation, reference and embedded](#10-choosing-between-relation-reference-and-embedded)
11. [The complete example model](#11-the-complete-example-model) · [11.1 with facet interfaces](#111-the-same-model-with-facet-interfaces)
12. [Registering the model & the admin UI](#12-registering-the-model--the-admin-ui) · [12.1 every relatude.db.json setting](#121-every-setting-in-relatudedbjson) · [12.2 source control, deployment and appsettings](#122-what-goes-where-source-control-deployment-and-appsettings) · [12.3 encryption at rest](#123-encryption-at-rest) · [the operation registry](#the-operation-registry)

**Part II — Writing data**

13. [Create, insert, update, delete](#13-create-insert-update-delete)
14. [Relating nodes](#14-relating-nodes)
15. [Transactions](#15-transactions)
16. [Older versions of a node](#16-older-versions-of-a-node) · [16.1 reverting the database](#161-reverting-the-database-to-an-earlier-point) · [16.2 the change history](#162-the-databases-change-history)
17. [Uploading files](#17-uploading-files)
18. [URLs and the URL manager](#18-urls-and-the-url-manager) · [18.1 asset URLs](#181-asset-urls-files-variants-and-deeplinks) · [18.2 links inside HTML](#182-links-inside-html-and-markdown)

**Part III — Querying**

19. [Query anatomy](#19-query-anatomy)
20. [Filtering with Where](#20-filtering-with-where) · [what a lambda can say](#what-a-lambda-can-say) · [the query as text](#the-query-as-text)
21. [Text and semantic search](#21-text-and-semantic-search)
22. [Geo queries](#22-geo-queries)
23. [Relation filters](#23-relation-filters)
24. [Eager loading: Include and Preload](#24-eager-loading-include-and-preload)
25. [Graph traversal and shortest path](#25-graph-traversal-and-shortest-path)
26. [Sorting, paging and result sets](#26-sorting-paging-and-result-sets)
27. [Aggregates](#27-aggregates)
28. [Faceted search](#28-faceted-search) · [28.1 pivot tables](#281-pivot-tables) · [28.2 GroupBy](#282-groupby)
29. [Cultures, visibility and scoped stores](#29-cultures-visibility-and-scoped-stores) · [read access](#read-access) · [who may write](#who-may-write) · [revisions and cultures](#revisions-in-several-cultures)
30. [Pitfalls and gotchas](#30-pitfalls-and-gotchas)

**Part IV — Tooling**

31. [The command line tool](#31-the-command-line-tool)
32. [Logs — recording what the application does](#32-logs--recording-what-the-application-does) · [32.4 HyperLogLog](#324-estimated-unique-counts-hyperloglog) · [32.8 Positions](#328-positions)

**Part V — APIs**

33. [GraphQL endpoints](#33-graphql-endpoints) · [33.2 the definition file](#332-the-definition-file) · [33.4 querying](#334-querying) · [33.6 mutations](#336-mutations) · [33.9 code-first](#339-code-first-mapping-an-endpoint-in-programcs)
34. [AI services](#34-ai-services) · [34.1 text](#341-text-embeddings-and-completions) · [34.2 images](#342-images) · [34.3 files to text](#343-files-to-text) · [34.4 translation](#344-translation) · [34.5 voice](#345-voice) · [34.6 prices and errors](#346-prices-answers-kept-and-errors)
35. [Relatude Services](#35-relatude-services) · [35.1 a license is not needed](#351-a-license-is-not-needed) · [35.2 a provider of your own](#352-a-provider-of-your-own) · [35.3 the account](#353-the-account-at-servicesrelatudecom) · [35.4 connecting an installation](#354-connecting-an-installation) · [35.5 IP lookup](#355-who-is-behind-a-request-ip-lookup)

**Part VI — Background work**

36. [Background tasks and the scheduler](#36-background-tasks-and-the-scheduler) · [36.1 jobs](#361-jobs) · [36.2 schedules](#362-schedules) · [36.3 the Scheduler page](#363-the-scheduler-page) · [36.4 tasks of your own](#364-tasks-of-your-own)

**Part VII — Websites**

37. [What Relatude.DB.Web is](#37-what-relatudedbweb-is)
38. [Setting up a site](#38-setting-up-a-site) · [who the visitor is](#who-the-visitor-is) · [the request's stores](#the-requests-stores)
39. [The page model](#39-the-page-model) · [users and groups](#users-and-groups) · [templates](#templates)
40. [Pages, addresses and URLs](#40-pages-addresses-and-urls) · [the home page](#the-home-page)
41. [Answering a request](#41-answering-a-request) · [stored files](#stored-files) · [finding content another way](#finding-content-another-way)
42. [What renders a page](#42-what-renders-a-page) · [code defaults](#code-decides-code-defaults) · [templates](#the-page-decides-templates) · [selectors](#deciding-per-request-selectors)
43. [MVC views, controllers and Razor Pages](#43-mvc-views-controllers-and-razor-pages)
44. [Any IResult: Blazor, JSON and the rest](#44-any-iresult-blazor-json-and-the-rest)
45. [Reading the content](#45-reading-the-content)
46. [Field marks](#46-field-marks)
47. [HTML utilities](#47-html-utilities)
48. [Search engines and AI](#48-search-engines-and-ai) · [whether a site is indexed](#whether-a-site-is-indexed) · [head tags](#head-tags) · [the sitemap on a large site](#the-sitemap-on-a-large-site) · [turning it off](#turning-it-off)
49. [Objects in a text](#49-objects-in-a-text)

---
---

# Part I — Data modelling

## 1. The mental model

Everything in Relatude.DB is a **node**. A node has:

| Ingredient | What it is |
|---|---|
| `Guid Id` | The public identity. The engine also keeps an internal `int` id (`__Id`) for its indexes. |
| `NodeMeta Meta` | Metadata the system manages: timestamps, culture, revision, access, address. |
| **Scalar properties** | `string`, `int`, `decimal`, `DateTime`, `bool`, `Guid`, `GeoCoordinate`, `FileValue`, `PasswordValue`, arrays… |
| **Embedded data** | Sub-objects stored inside the node: `Embedded<T>`, `EmbeddedOne<T>`, `EmbeddedMap<TKey,TValue>`. |
| **References** | A stored `Guid` (or `Guid[]`) pointing at other nodes. One-directional, with no reverse index. |
| **Relations** | Graph edges, declared as classes of their own. Bidirectional, indexed and traversable. |

There is no separate schema language: your C# types *are* the schema. Point the engine at a
namespace and it builds the datamodel from your interfaces and classes.

### Interfaces are the model

A node type can be an interface, a class, a record or a struct. No attribute is needed: every type
in a namespace you register becomes a node type unless it is marked `[Exclude]`. `[Node]` only tunes
a type (see [The `[Node]` attribute](#the-node-attribute)), so most types in this manual do without
it.

Interfaces are the recommended default, and this manual uses them almost everywhere. An interface on
its own is a complete node type. `db.Create<IVenue>()` returns a generated proxy that implements it,
tracks your changes and loads relations lazily. You never write a class.

Interfaces also give you multiple inheritance: every interface a node type implements becomes a
*parent node type*, and a C# type can implement many interfaces but inherit only one class.
[§2](#2-your-first-node-type) shows how to use this.

---

## 2. Your first node type

The namespaces a model file usually imports:

```csharp
using Relatude.DB.Common;         // FileValue, GeoCoordinate, NodeKey
using Relatude.DB.Datamodels;     // NodeMeta, RevisionType
using Relatude.DB.Native.Models;  // IName
using Relatude.DB.Nodes;          // attributes, relation bases, Reference, References, EmbeddedMap
```

Here is `IOrganizer`, a company that runs events. **The interface is the whole node type.** There is
no class, and none is needed:

```csharp
namespace VenueApp.Relatude.Models;

public interface IOrganizer : IName {   // IName gives it its Name
    Guid Id { get; set; }

    [StringProperty(UniqueValues = true, MaxLength = 254)]
    string ContactEmail { get; set; }

    [StringProperty(Indexed = true, UniqueValues = true, RegularExpression = @"^[a-z0-9-]+$")]
    string Slug { get; set; }

    [CreatedUtcProperty]
    DateTime CreatedUtc { get; }    // filled in by the store

    NodeMeta Meta { get; }          // read-only on the interface
}
```

Create, store and query it:

```csharp
var org = db.Create<IOrganizer>();      // a generated proxy that implements IOrganizer
org.Name = "Nordic Live AS";
org.Slug = "nordic-live";               // required: the pattern does not match an empty value
org.ContactEmail = "hello@nordiclive.no";
db.Insert(org);

var again = db.Get<IOrganizer>(org.Id);
var all   = db.Query<IOrganizer>().Where(o => o.Name.StartsWith("Nordic")).Execute();
```

Three rules for interface node types:

1. **`Meta` is get-only**, and so are relation, reference and embedded properties and the marker
   members (`[CreatedUtcProperty]`, `[AddressProperty]` and the like, [§4](#4-marker-properties)).
   The store provides them, and you never assign them. Scalar properties are `{ get; set; }`.
2. **Leave `Id` as `Guid.Empty`** and the store assigns one on insert, or set it yourself first.
3. **Put attributes on the interface.** A property is defined by the type that first declares it, so
   attributes on a class member that implements it are ignored. The one exception is
   `[PropertyOverride]` ([§3.1](#31-overriding-attributes)).

`Name` comes from `IName`, the engine's interface for a node's name. The admin UI, GraphQL and facets
show a node by it, and the datamodel must hold `IName` ([Node names](#node-names-iname)).

`[Exclude]` leaves a type or a property out of the datamodel.

### Why interfaces are the better default

| | Interface | Class |
|---|---|---|
| Multiple inheritance | **yes**, many interfaces per type | no, one base class |
| Instantiation | `db.Create<T>()` returns a proxy | `new T()` or `db.Create<T>()` |
| Change tracking | the proxy tracks property writes | you manage state yourself |
| Default values | handled by the proxy | you initialise every reference type |
| Parameterless constructor | not needed | **required**, or the model builder throws |
| Querying | the same | the same |

An interface model is shorter, has no initialisation to forget and, most important, composes.

### Multiple inheritance with interfaces

The engine records every interface a type implements as a parent node type. So you can define small,
focused facet interfaces:

```csharp
// A thing that sits somewhere on the map.
public interface ILocatable {
    [GeoCoordinateProperty(Indexed = true)]
    GeoCoordinate Location { get; set; }

    [StringProperty(Indexed = true, MaxLength = 2)]
    string CountryCode { get; set; }
}

// A thing with an identity, a name and a slug.
public interface INamedNode : IName {
    Guid Id { get; set; }
    NodeMeta Meta { get; }

    [AddressProperty]
    string Slug { get; }          // the node's address, set with db.UpdateAddress
}

// A thing with a searchable rich-text body.
public interface IDescribed {
    [HtmlProperty(IndexedByWords = true, IndexedBySemantic = true)]
    string Description { get; set; }
}

// A thing that can be tagged.
public interface ITagged {
    [StringArrayProperty(Indexed = true)]
    string[] Tags { get; set; }
}
```

Then compose them per type:

```csharp
public interface IVenue    : INamedNode, IDescribed, ILocatable, ITagged { /* venue-only    */ }
public interface IEvent    : INamedNode, IDescribed,              ITagged { /* event-only    */ }
public interface IAttendee : INamedNode,              ILocatable          { /* attendee-only */ }
```

Each facet's properties are declared once, with their indexing and validation, and every type that
implements the facet gets them. A new type that belongs on the map needs one more interface and
nothing else. With classes, `Venue` could inherit only one base class, so you would copy properties
between types and keep their attributes in sync by hand.

### Querying across the hierarchy

**`Query<T>()` matches `T` and every type that inherits from it.** So you can query a facet interface
directly and get mixed results:

```csharp
var oslo = new GeoCoordinate(59.9139, 10.7522);

// Every locatable node within 5 km: venues and attendees together
var nearby = db.Query<ILocatable>()
               .Where(x => x.Location.IsWithin(oslo, 5_000))
               .Execute();

foreach (var x in nearby) {
    Console.WriteLine(x switch {
        IVenue v    => $"Venue: {v.Name}",
        IAttendee a => $"Attendee: {a.Name}",
        _           => "Something else"
    });
}

// One search box over everything that has a name
var hits = db.Query<INamedNode>()
             .WhereSearch("outdoor jazz", semanticRatio: 0.5)
             .Execute();

// One tag cloud over everything taggable
var tagCloud = db.Query<ITagged>().Facets().AddValueFacet(x => x.Tags).Execute();

// Narrowed back to specific types when you want that
var venuesOnly = db.Query<ILocatable>()
                   .WhereTypes(new[] { typeof(IVenue) }, includeDescendants: true)
                   .Where(x => x.CountryCode == "NO")
                   .Execute();
```

A site-wide search, a "recently changed" feed or a map of everything with coordinates is then one
indexed query, not one query per type merged in memory.

> The example model in [§11](#11-the-complete-example-model) declares every property directly on each
> type, so that each type reads on its own. [§11.1](#111-the-same-model-with-facet-interfaces) shows
> the same model built from facet interfaces. That is the shape to use in a real project.

### Two constraints to design around

The model builder refuses anything ambiguous. It checks these two rules when it builds the model, so
you find out at startup:

1. **Two parent interfaces may not declare the same property name.** If `ILocatable` and `ITagged`
   both declared `CountryCode`, any type implementing both would fail to build. Keep facets disjoint,
   or move the shared member into a base interface that both extend.
2. **A property cannot be declared again further down.** It is defined once, on the type that first
   declares it. To change some of its attributes for a derived type, use `[PropertyOverride]`
   ([§3.1](#31-overriding-attributes)).

### When you do want a class

Classes are fully supported. Reach for one when you want to create nodes with `new` without a store
(seed data, tests, an import job), want behaviour on the type, or deserialise straight into it from
an external feed. A class can also implement an interface: the interface is the queryable contract,
and the class a form you can create. A class has four extra obligations:

```csharp
public class Organizer : IOrganizer {
    public Guid Id { get; set; }

    // The attributes are on IOrganizer and IName: repeating them here has no effect.
    public string Name { get; set; } = string.Empty;
    public string ContactEmail { get; set; } = string.Empty;
    public string Slug { get; set; } = string.Empty;
    public DateTime CreatedUtc { get; set; }

    public NodeMeta Meta { get; set; } = NodeMeta.Empty;   // get and set on a class
}
```

1. **A parameterless constructor is required.** The model builder throws without one.
2. **Initialise every reference-typed member**: `string.Empty`, `FileValue.Empty`, `NodeMeta.Empty`,
   `[]` for embedded maps, `new()` for relation and reference properties. Interfaces need none of
   this.
3. **`Meta` has a setter.** Still never build one: start with `NodeMeta.Empty`.
4. **Attributes go on the interface** when the class implements one.

Records and structs work too. A record needs the `record Foo() { … }` form to have a parameterless
constructor. Structs are supported but rarely worth it.

### Optional: stable type ids

Without an id, the engine derives one from the type's **full name**. Renaming the type or moving it
to another namespace then gives it a new identity, and the engine sees a new type with no data. Pin
`[Node(Id = …)]` once, at the start of the project, and the type can be renamed and moved safely. The
same goes for `[Relation(Id = …)]`.

```csharp
[Node(
    Id = "6a1d9f2e-0b41-4c8a-9d7b-3f2c5e8a1b40",
    TextIndex = BoolValue.True,        // include in the BM25 index
    SemanticIndex = BoolValue.False    // skip the vector index
)]
public interface IOrganizer { /* ... */ }
```

A property's id is derived from its declaring type's id and its own name, so a pinned type id keeps
the property ids too. To rename a property, pin its id with the `Id` of its attribute. When the
values are to be read as another property, one the type declares or inherits, name the old id with
`[FormerProperty]` on the type ([Node names](#node-names-iname) shows it).

`BoolValue` (namespace `Relatude.DB.Nodes`) has three values: `Default` (take it from the base
types, else the database default), `True` and `False`. Every member of `[Node]` is listed in
[The `[Node]` attribute](#the-node-attribute) below.

### Optional: an icon for the type

`[Node(Icon = …)]` sets the icon a type is shown with, in the admin UI and in applications built on
the model, such as a CMS. Use a name from the icon library the server carries, written `set:name`, or
the source of an SVG image:

```csharp
[Node(Icon = "lucide:calendar")]            // monochrome: drawn in the colour of the text around it
public interface IEvent { /* ... */ }

[Node(Icon = "fluent-color:building-24")]   // in colour
public interface IVenue { /* ... */ }
```

A type without an icon shows the icon of the closest type it inherits from that has one. The library
holds about 22,000 icons from seven open sets, named as Iconify names them: `lucide`, `tabler` and
`mdi` in monochrome, and `fluent-color`, `flat-color-icons`, `icon-park` and `fluent-emoji-flat` in
colour. The datamodel editor's **Icon** field has a picker over them and also takes pasted SVG. For a
type from compiled code, the editor saves the icon as a model change ([§3.1](#31-overriding-attributes)).

An application that shows types gets the SVG of either kind from `IconLibrary.ToSvg(icon)` (namespace
`Relatude.DB.NodeServer.Icons`). It refuses SVG that could run script, so what it returns is safe to
show. An icon only changes how a type is shown: changing it rebuilds no state and no index.

### Optional: a title and a description

`[Node(Title = …, Description = …)]` says what people call the type and what it is for. Applications
built on the model show them: the Relatude CMS, for example, when an editor chooses what kind of
content to create.

```csharp
[Node(Title = "Article", Description = "A story with a picture, an intro and a body.")]
public interface IArticle : INamedNode, IDescribed { /* ... */ }
```

Both belong to the type alone and are not inherited. Without a title, an application makes one from
the type name (`IArticlePage` reads "Article page"). Like an icon, these only change how a type is
shown, and the datamodel editor saves them as model changes on a type from compiled code.

### Optional: abstract types and inner node types

Two switches say what nodes may be made of a type. `Abstract = true` says no node is ever of the type
itself, only of the types inheriting from it: a base that gathers what they share, as an abstract
class does in C#. `InnerNode = true` says a node of the type only lives inside another node, in one of
its embedded properties (`Embedded<T>`): a block of a page, a line of a specification.

```csharp
[Node(Abstract = true)]
public interface IPage : INamedNode { string MetaTitle { get; set; } }   // pages are articles or sections

[Node]
public interface IArticle : IPage { Embedded<Block> Blocks { get; } }

public abstract class Block { public Guid Id { get; set; } }             // abstract without saying so

[Node(InnerNode = true)]
public class TextBlock : Block { public string Text { get; set; } = ""; }
```

The store refuses what they rule out where a node is made: inserting a node of an abstract type, on
its own or as a new inner node of an embedded property; inserting a node of an inner node type on its
own; and changing a node to either kind of type. An insert fails with a `NodeTypeConstraintException`,
a new inner node of an abstract type with a `ValueConstraintException`. Nodes stored before a type was
marked stay as they are and can still be updated, inner nodes included. An abstract class is abstract
without the attribute, and needs no public constructor, as no node is ever made of it.

Both belong to the type alone and are not inherited: a type inheriting from an abstract one is concrete
unless it says otherwise, and each inner node type says so itself. The admin UI's query page and
GraphQL leave inner node types out, as they cannot be queried on their own; GraphQL has no create
mutation for an abstract type. Applications built on the model never offer to create a node of an
abstract type, and offer an inner node type only inside an embedded property. Neither changes how
nodes are stored, so changing either rebuilds no state and no index, and the datamodel editor can set
them as model changes on a type from compiled code (`IsAbstract`, `IsInnerNode`).

The exceptions are in `Relatude.DB.DataStores`. `NodeTypeConstraintException.NodeTypeId` names the
type; `ValueConstraintException.PropertyId` names the embedded property.

### Optional: types that are settings, not content

Some nodes are never shown as a page of their own: an installation's settings, a list of codes, a
counter. Three switches say so, for an editing interface to go by:

```csharp
[Node(NoPreview = true, NoCultures = true, NoRevisions = true)]
public interface IShopSettings : INamedNode { string OrderEmail { get; set; } }
```

| Switch | Says | An editing interface then |
|---|---|---|
| `NoPreview` | A node of the type has no page | shows no preview and no address for it |
| `NoCultures` | A node is the same in every language | offers no site or language for it, and makes it in no culture |
| `NoRevisions` | A node has one version | offers no drafts, versions or publishing: a save is what readers read |

A type has a switch when it or any type it inherits from says so (`NodeTypeModel.HasNoPreview`,
`HasNoCultures`, `HasNoRevisions`), so a base type can say it for all its kinds. The database itself
refuses nothing by them: code may still give such a node a culture or a revision. Relatude.CMS keeps
to them in its interface and its API. They do not change how nodes are stored, so changing one
rebuilds nothing, and the datamodel editor sets them under *Editing*, as model changes on a
type from compiled code.

A fourth switch, `HiddenInCms`, says a type is not one to offer: `[Node(HiddenInCms = true)]`. An
editing interface leaves the type out where it lists the types of content or offers what to create,
until its user asks for every type; a field of links to the type still offers to make one. It is
inherited and overridable as the three are (`NodeTypeModel.HasHiddenInCms`). It is not the model's
`Hidden`, which takes a type's nodes out of queries: `HiddenInCms` changes nothing in the database,
its queries or the admin UI.

### A type that takes another's place

`ReplaceType` has every new node of one type made as another. The type that says it names the type
it replaces, by its id or its name, and must inherit from or implement it:

```csharp
[Node(ReplaceType = nameof(IWebUser))]
public interface IMember : IWebUser {
    string MembershipNumber { get; set; }
}
```

From then on a new `IWebUser` is an `IMember`, whoever makes it: `db.Create<IWebUser>()` answers an
object that is an `IMember`, a node inserted or upserted as an `IWebUser` is stored as one, a node
changed to `IWebUser` becomes one, and the admin UI and an application built on the model, such as a
CMS, make one. So a library's own code, which knows only its own type, makes the site's. Queries for
`IWebUser` find them as ever, as an `IMember` is one.

- The name is the full name, or the short name where only one type has it; an id is a Guid as text.
- The replacing type must inherit from or implement the type it replaces, a type is replaced by one
  type at most, and both are inner node types or neither is. A model that breaks one of these does not
  open, and the datamodel editor says so before it is activated.
- A replacement that is itself replaced gives way to the last: with `IVip` replacing `IMember`, a new
  `IWebUser` is an `IVip`. `Datamodel.ReplacementOf(typeId)` answers the type a new node is made as.
- An abstract type that is replaced can be asked for: the node is of the replacement.
- Nodes stored before keep their type, and stay so when saved. `ChangeType` moves one.
- An object made with `new` is of the class it was made of; inserted, its node is the replacement's,
  and stays so when the object is written again. Read it again to have the replacement's members.
- Inner nodes are made by the code that adds them to an embedded property, so the store leaves a new
  inner node as it is given; an editing interface offers the replacement.
- It is the type's own, not inherited, overridable per database (empty text takes away what the code
  says), and no part of the state: setting it rebuilds nothing. A model change that breaks a rule, such
  as one naming a type no longer in the model, is skipped with a notice in the log and the datamodel
  editor, and what the code says holds; the database opens.

### The `[Node]` attribute

Every member is optional. "Inherited" means a derived type that does not set the member takes it from
its closest base type that does ([§3.1](#31-overriding-attributes)).

| Member | Type, default | What it does |
|---|---|---|
| `Id` | `string`, derived from the full name | The type's stable id ([above](#optional-stable-type-ids)) |
| `Title`, `Description` | `string` | What people call the type and what it is for; the type's own |
| `Icon` | `string` | `set:name` or SVG source; inherited |
| `Abstract` | `bool`, `false` | No node of the type itself; the type's own |
| `InnerNode` | `bool`, `false` | Nodes of the type live only inside an embedded property; the type's own |
| `NoPreview`, `NoCultures`, `NoRevisions` | `bool`, `false` | The type's nodes have no page, no languages, one version ([above](#optional-types-that-are-settings-not-content)); a type has each when it or a type it inherits from says so |
| `HiddenInCms` | `bool`, `false` | An editing interface lists the type only among all types, not where it offers content to create; nothing changes in the database or the admin UI. A type has it when it or a type it inherits from says so |
| `ReplaceType` | `string`, none | The type this one takes the place of where nodes are made, by id or name; this type must inherit it. See *A type that takes another's place* |
| `TextIndex` | `BoolValue` | Whether the type's nodes are in the text (BM25) index; inherited |
| `SemanticIndex` | `BoolValue` | Whether they are in the vector index; inherited. Implies the text index |
| `InstantTextIndexing` | `BoolValue` | Index text inside the transaction rather than in the background; inherited |
| `History` | `BoolValue` | Whether changes to the type's nodes are in the database's change history, when the history is turned on (`LocalSettings.History.Enabled`, off by default); inherited, else `History.TypesByDefault` (on) |
| `MinNoInstances`, `MaxNoInstances` | `int`, `0` and `int.MaxValue` | How few and how many nodes of the type, descendants included, may exist ([Validation](#validation-happens-on-write)) |
| `TextIndexBoost` | `double`, `0` | Kept in the model; the engine does not use it yet |

`Title`, `Description`, `Icon`, `Abstract`, `InnerNode`, `NoPreview`, `NoCultures`, `NoRevisions`, `HiddenInCms` and
`History` do not change how nodes are stored or indexed, so changing them rebuilds nothing. Changing `TextIndex` or `SemanticIndex`
changes the model, and the type's nodes are queued for indexing
([Before you change a value](#31-overriding-attributes)). A type's default access groups and its
`Hidden` switch have no attribute: set them as model changes of the database
([§3.1](#31-overriding-attributes)).

---

## 3. Scalar properties and their attributes

A property needs no attribute: the engine infers a property model from its CLR type. Add an
attribute when you want **indexing**, **validation**, **faceting** or **search**. Two exceptions:
a `float[]` needs `[FloatArrayProperty]`, and nullable value types (`int?`, `DateTime?`) are not
supported at all. The model build fails on either, and on an attribute that does not match the
member's type. Mark a member you do not want stored with `[Exclude]`.

The most important flag is `Indexed`. **A property must be indexed to be filtered and sorted
efficiently, and to be a facet.** Without an index, the engine scans.

### The attribute catalogue

Each attribute is in `Relatude.DB.Nodes`. The last column lists the options an attribute has beyond
the ones every attribute shares (below).

| CLR type | Attribute | Its own options |
|---|---|---|
| `string` | `[StringProperty]` | Many: see [Strings](#strings) |
| `string` (rich text) | `[HtmlProperty]` | Those of `[StringProperty]`, with `StringType = HTML` set |
| `int`, an enum | `[IntegerProperty]` | `DefaultValue`, `MinValue`, `MaxValue`, `LegalValues`, `LegalValueNames`, `Indexed`, `NotFacet`, `UniqueValues`, `FacetRangePowerBase`, `FacetRangeCount` |
| `long` | `[LongProperty]` | `DefaultValue`, `MinValue`, `MaxValue`, `Indexed`, `NotFacet`, `UniqueValues`, `FacetRangePowerBase`, `FacetRangeCount` |
| `decimal` | `[DecimalProperty]` | As `[LongProperty]`; values as strings ([Numbers](#numbers)) |
| `double`, `float` | `[DoubleProperty]`, `[FloatProperty]` | `DefaultValue`, `MinValue`, `MaxValue`, `Indexed`, `NotFacet`, `FacetRangePowerBase`, `FacetRangeCount` |
| `DateTime`, `DateTimeOffset`, `TimeSpan` | `[DateTimeProperty]`, `[DateTimeOffsetProperty]`, `[TimeSpanProperty]` | As `[LongProperty]`; values as strings |
| `bool` | `[BooleanProperty]` | `DefaultValue`, `Indexed`, `NotFacet` |
| `Guid` | `[GuidProperty]` | `DefaultValue` (a string), `Indexed`, `UniqueValues`, `GuidType` ([Ids](#ids-of-node-types-properties-and-relations)) |
| `GeoCoordinate` | `[GeoCoordinateProperty]` | `Indexed` ([§5](#5-geo-coordinates)) |
| `string[]` | `[StringArrayProperty]` | `Indexed`, `NotFacet`, `UniqueValues`, `ControlType` ([Lists of text](#lists-of-text)) |
| `Guid[]` | `[GuidArrayProperty]` | `Indexed`, `NotFacet`, `UniqueValues`, `GuidType` |
| `TEnum[]` | `[EnumArrayProperty]` | `Indexed`, `NotFacet`, `UniqueValues` ([Enums](#enums)) |
| `byte[]`, `float[]` | `[ByteArrayProperty]`, `[FloatArrayProperty]` | None |
| `FileValue` | `[FileProperty]` | `FileStorageProviderId`, and the `BoolValue` switches `ImageMetaAnalysis`, `ImageCropModeAnalysis`, `FileTextIndexing`, `VideoAndAudioFileTextIndexing` ([§6](#6-files)) |
| `PasswordValue` | `[PasswordProperty]` | See [Passwords](#passwords) |

`Indexed` asks for a value index. `NotFacet` keeps an indexed property out of facets; without it, an
indexed property is a facet. `UniqueValues` refuses a value another node holds. Embedded data,
references and relations have attributes of their own, described in their chapters
([§7](#7-embedded-data), [§8](#8-references--lightweight-pointers), [§9](#9-relations--the-graph-edges)).

All of them inherit these options from `PropertyAttribute`:

| Option | Type | What it does |
|---|---|---|
| `Id` | `string` | A pinned property id, so the member can be renamed ([stable ids](#optional-stable-type-ids)) |
| `WriteAccess` | `string` | The id of a user group. A write that gives the property a value the node did not hold, by a user outside the group, fails with a `WriteAccessException`. Unset, anyone who may edit the node. Not for a relation property: links take the group of [the relation](#relation-options) |
| `ReadAccess` | `string` | The id of a user group. Kept in the model, but reads do not check it yet |
| `ExcludeFromTextIndex` | `bool` | Keeps the value out of the node's text index |
| `TextIndexBoost` | `int` | Extra times the value goes into the text index, so it weighs more in search |
| `Title`, `Width`, `TitleLayout`, `Unit`, `Height` | | How an editing interface shows the field (below) |

#### Options that only say how an editor shows a field

Some options only tell an editing interface, such as the Relatude CMS, how to show a property. The
store ignores them: they are not part of the model's state, so changing one, in code or as an
override, rebuilds no state and no index. They are:

| Option | On | What an editor does with it |
|---|---|---|
| `Title` | every attribute | The field's label. Unset, the editor makes one from the member's name |
| `Width` | every attribute | A percentage is a share of the form's row, which fields share while they fit, so two fields of `50%` sit side by side; a CSS length such as `300px` is a field of that width, at most the row's. Unset, the whole row |
| `TitleLayout` | every attribute | `Left` of the control on one line, `Above` it, or `None`. `Default` (also when unset) lets the editor choose: the CMS puts the title above code, HTML, embedded nodes and lists of nodes, and left of anything else, a text area too |
| `Unit` | every attribute | Text shown to the right of the control: `"kg"` |
| `Height` | every attribute | A CSS length for a control that has a height to give, such as a text area or an HTML field. The CMS reads a number alone as pixels, and a percentage as a share of the form's height in view |
| `TextLines` | `[StringProperty]` | How many lines a text area or code editor shows; 0, the editor's own |
| `EditorStylesheet` | `[StringProperty]` | For HTML: the style sheet an editor shows the text with, as a path such as `"editor/article.css"`. The CMS reads it from its design library, before the site's `HtmlEditorStylesheet` and the library's own `htmleditor.css` |
| `StringType` (the plain-text kinds) | `[StringProperty]` | `SingleLineText`, `MultiLineText` and `Code` choose the editor ([Strings](#strings)) |
| `GuidType` | `[GuidProperty]`, `[GuidArrayProperty]` | Offer ids of node types, properties, relations or user groups by name ([Ids](#ids-of-node-types-properties-and-relations)) |
| `ControlType` | `[StringArrayProperty]` | Show the values as tags, a list or lines of text ([Lists of text](#lists-of-text)) |
| `Display`, `AllowInlineEditing`, `HideUpload` | embedded, reference and relation attributes | How lists of nodes are shown ([§10](#how-an-editor-shows-them-display)) |

The model has them as `PropertyModel.Title`, `Width`, `TitleLayout` (null for `Default`), `Unit` and
`Height`, and `StringPropertyModel.TextLines` and `EditorStylesheet`. `TitleLayout` is in
`Relatude.DB.Datamodels.Properties`.

```csharp
using Relatude.DB.Datamodels.Properties;   // TitleLayout

[DecimalProperty(TitleLayout = TitleLayout.Left, Unit = "kg")]
decimal Weight { get; set; }

[HtmlProperty(Height = "400px")]
string Body { get; set; }

[StringProperty(Title = "First name", Width = "50%")]
string FirstName { get; set; }

[StringProperty(Title = "Last name", Width = "50%")]
string LastName { get; set; }
```

### Strings

`[StringProperty]` has the most options. Here they all are on one property:

```csharp
[StringProperty(
    Indexed = true,                       // value index: equality, ranges, sorting, facets
    IndexedByWords = true,                // full-text (BM25) index
    IndexedBySemantic = true,             // vector index for semantic search
    PrefixSearch = true,                  // "starts with" search in the word index
    InfixSearch = false,                  // "contains" search in the word index; costs space
    MinWordLength = 3, MaxWordLength = 30,  // words outside these lengths are not indexed
    MinLength = 0, MaxLength = 4000,
    Trim = true,                          // strip white space at both ends, before the rules
    CaseTransform = CaseTransform.ToLowerCase, // or NoTransform, ToUpperCase; after Trim
    LegalCharacters = "abcdefghijklmnopqrstuvwxyz0123456789-",
    RegularExpression = @"^[a-z0-9-]+$",
    RegularExpressionMessage = "Use lower case letters, digits and dashes",
    UniqueValues = true,
    CaseSensitive = false,                // the default: "Ole" and "ole" clash under UniqueValues
    IgnoreDuplicateEmptyValues = true,    // many nodes may be empty under UniqueValues
    NotFacet = false,                     // true keeps an indexed property out of facets
    DefaultValue = ""
)]
public string Slug { get; set; } = string.Empty;
```

`LegalValues = new[] { "draft", "published" }` limits the value to a list.

`StringType` says what kind of text the property holds. `StringValueType` and `CaseTransform` are in
`Relatude.DB.Datamodels.Properties`. Only `HTML` and `Markdown` change what the store does; the other
kinds choose an editor:

| `StringValueType` | What the store does | What an editor shows |
|---|---|---|
| `AnyString` (the default) | Stores the text as given | Chooses itself; the CMS goes by the property's name |
| `SingleLineText`, `MultiLineText` | As `AnyString` | A text box, or a text area `TextLines` high |
| `Code` | As `AnyString` | A code editor, for any language |
| `JSON`, `JavaScript`, `TypeScript`, `CSharp`, `CSS` | Stores the text as given | A code editor for that language |
| `Markdown` | Keeps links to nodes and files working when their targets move | A text area |
| `HTML` | As `Markdown`, and the word index reads the text without its tags | A rich-text editor |

The model state treats `AnyString`, `SingleLineText`, `MultiLineText` and `Code` as one, so moving
between them rebuilds nothing. Changing to or from any other kind changes the model. The datamodel
editor shows `StringType` as **Content**, right under the property's name. `TextLines` says how many
lines a text area or a code editor shows:

```csharp
[StringProperty(StringType = StringValueType.SingleLineText)]
public string Headline { get; set; } = string.Empty;

[StringProperty(StringType = StringValueType.MultiLineText, TextLines = 6)]
public string Summary { get; set; } = string.Empty;

[StringProperty(StringType = StringValueType.Code, TextLines = 8)]
public string Sample { get; set; } = string.Empty;

public string Language { get; set; } = "csharp";   // the CMS highlights Sample in this language
```

Use `[HtmlProperty]` for rich text. It sets `StringType = HTML`, so links to nodes and files inside
the value keep working when their targets move ([§18.2](#182-links-inside-html-and-markdown)):

```csharp
[HtmlProperty(IndexedByWords = true, IndexedBySemantic = true)]
public string Description { get; set; } = string.Empty;
```

### Numbers

Numeric attributes share `MinValue`, `MaxValue`, `DefaultValue`, `Indexed` and `NotFacet`.
`FacetRangePowerBase` and `FacetRangeCount` control how the engine splits the values into buckets
when you ask for a range facet:

```csharp
[IntegerProperty(MinValue = 0, MaxValue = 100000, Indexed = true)]
public int Capacity { get; set; }

[DoubleProperty(Indexed = true, FacetRangePowerBase = 2.0, FacetRangeCount = 8)]
public double AverageRating { get; set; }
```

**`decimal`, `DateTime`, `DateTimeOffset`, `TimeSpan` and `Guid` cannot be C# attribute arguments**,
so their bounds and defaults are strings in a fixed format:

```csharp
// decimal: invariant culture
[DecimalProperty(MinValue = "0", MaxValue = "100000", DefaultValue = "0", Indexed = true)]
public decimal Price { get; set; }

// DateTime / DateTimeOffset: round-trip ("O") format
[DateTimeProperty(MinValue = "2000-01-01T00:00:00.0000000Z", Indexed = true)]
public DateTime StartsUtc { get; set; }

// TimeSpan: constant ("c") format
[TimeSpanProperty(MaxValue = "1.00:00:00", Indexed = true)]
public TimeSpan Duration { get; set; }

// Guid: a default, if any, in the plain string form "6a1d9f2e-0b41-4c8a-9d7b-3f2c5e8a1b40"
[GuidProperty(Indexed = true, UniqueValues = true)]
public Guid ExternalRef { get; set; }
```

### Ids of node types, properties and relations

A `Guid` or `Guid[]` property can hold ids from the datamodel itself. `GuidType` says what kind of id
it holds, so an editing interface such as the CMS can offer them by name in a drop-down instead of as
Guids:

```csharp
[GuidArrayProperty(GuidType = GuidValueType.NodeType)]
public Guid[] NodeTypes { get; set; } = [];

[GuidProperty(GuidType = GuidValueType.Property)]
public Guid SortBy { get; set; }

[GuidProperty(GuidType = GuidValueType.Relation)]
public Guid Tree { get; set; }

[GuidProperty(GuidType = GuidValueType.UserGroup)]
public Guid Reviewers { get; set; }
```

`GuidValueType` is in `Relatude.DB.Datamodels.Properties`. The default, `AnyGuid`, means any id.
`UserGroup` is the id of a user group: one of the database's own (Everyone, Members, Administrators)
or a group node. The store does not check the ids or follow them, so an id can still name a type
after that type has been removed. The datamodel editor shows `GuidType` as **Id of**, under the property's name.

### Lists of text

A `string[]` property is shown as tags by default. `ControlType` picks another control for an editing
interface such as the CMS:

```csharp
[StringArrayProperty(ControlType = StringArrayControlType.ListBox)]
public string[] Steps { get; set; } = [];

[StringArrayProperty(ControlType = StringArrayControlType.TextField)]
public string[] Keywords { get; set; } = [];
```

`TagList`, the default, shows the values as tags in one line. `ListBox` shows them one under the
other, and each opens in a dialog where it may have several lines. `TextField` is a text area with one
value a line. `StringArrayControlType` is in `Relatude.DB.Datamodels.Properties`. The values are
stored the same whatever the control, so changing it rebuilds nothing. A database can override it,
and the datamodel editor shows it as **Control**.

### Enums

Declare the property as your enum type. The engine stores it as an integer and fills in the enum's
names (`FullEnumTypeName`, `LegalValues`, `LegalValueNames`), so the admin UI and facets show names
rather than numbers:

```csharp
public enum EventStatus { Draft = 0, Published = 1, SoldOut = 2, Cancelled = 3 }

[IntegerProperty(Indexed = true)]
public EventStatus Status { get; set; }
```

Arrays of enums use `[EnumArrayProperty]`, which gets the same names:

```csharp
public enum AccessibilityFeature { StepFree, HearingLoop, AccessibleToilet }

[EnumArrayProperty(Indexed = true)]
public AccessibilityFeature[] Accessibility { get; set; } = [];
```

### Validation happens on write

The engine checks `LegalValues`, `LegalCharacters`, `RegularExpression`, `MinValue`/`MaxValue`,
`MinLength`/`MaxLength`, `UniqueValues` and `MinNoInstances`/`MaxNoInstances` every time a node is
written. A write that breaks a rule fails, and its whole transaction is rolled back. Stored values are
not checked again. If you tighten a rule, the database still opens, but a node that breaks the new
rule cannot be saved until its value is fixed.

A refused value throws a `ValueConstraintException`. Its `PropertyId` names the property, and its
message is written for the person who typed the value, for example
`PostCode "12" is not valid: Enter four digits.`

- **`Trim` and `CaseTransform`** change the value first: white space is removed from both ends, then
  the case is changed (invariant culture). The rules check the changed value, and the changed value
  is stored. So with `CaseTransform = ToLowerCase`, a unique email is unique however it is typed.
  Queries are not transformed: a query for `"Ole@Example.com"` on a lower-cased property finds
  nothing.
- **`RegularExpression`** must match every value written, the empty value too. A pattern like
  `^[a-z0-9-]+$` therefore makes the value required. For an optional value, allow empty in the
  pattern: `^([a-z0-9-]+)?$`. Without `^` and `$`, the pattern may match anywhere in the value. Set
  **`RegularExpressionMessage`** to say what a valid value looks like; without it, the message shows
  the pattern.
- **`LegalCharacters`** lists the characters a value may contain. The empty value is always allowed.
- **`UniqueValues`** on a string ignores case unless you set **`CaseSensitive = true`**. By default,
  no node can have `"OLE"` when another has `"Ole"`. Only the check ignores case: the value is stored,
  sorted and queried as written.
- **`LegalValues`** on a string is compared ordinally. The empty value is always allowed, so add
  `MinLength = 1` to require a value.
- **`LegalValues`** on an integer limits a plain `int` to the listed values. An enum property is not
  limited to its members: a `[Flags]` combination, or a member a newer version of your code adds, is
  accepted.
- **`MinNoInstances` / `MaxNoInstances`** on `[Node]` count the nodes of the type and of every type
  that inherits from it, including nodes that are unpublished, hidden or marked as deleted. The check
  is on what the whole transaction leaves, so deleting a node and inserting its replacement passes at
  the limit. A transaction that adds nodes is refused above the maximum, and one that removes nodes
  below the minimum, with a `NodeTypeConstraintException`. So with `MinNoInstances = 1` you can
  always insert the first node, but never delete the last.
- **`MaxCount`** on `[EmbeddedProperty]`, `[ReferencesProperty]` and `[RelationProperty]` is the most
  nodes the property may hold: inner nodes, references (duplicates count, `Guid.Empty` does not), or
  the nodes a many end of a relation relates the node to. 0, the default, is no limit; on a relation
  end that holds one node it does nothing. A relation is counted on what the whole transaction leaves,
  whichever end the relation is added from, so a child naming its parent counts towards the parent's
  `Children`. Unlike the other rules, a node already holding more than a limit set later can still be
  saved, and lose nodes: only a write that leaves it holding more than before is refused. The
  property's other end, and every other node, is not limited. An editing interface such as the CMS
  stops offering to add nodes at the limit. Changing `MaxCount` rebuilds nothing.

  ```csharp
  [EmbeddedProperty(MaxCount = 3)]
  public Embedded<Slide> Slides { get; } = [];

  [RelationProperty(MaxCount = 5)]
  public FeaturedOn.Products Products { get; set; } = new();
  ```

### 3.1 Overriding attributes

An attribute can be changed without editing its declaration. Do it when the type comes from an
assembly you do not build, when the property is declared on a base type that other types share, or
when one installation needs another value without a rebuild. Three layers decide what a type ends up
with, and a later layer wins:

1. **Declared**: the attributes on the type or the property, as described above.
2. **Overridden in code**: a derived type sets its own value for a switch or a property attribute it
   inherits.
3. **Model changes of the database**: values set in the admin UI's datamodel editor, or by hand in
   JSON. They are applied when the database opens, as if the source said so.

**Some type switches are inherited.** `TextIndex`, `SemanticIndex`, `InstantTextIndexing`,
`History` and `Icon` on `[Node]` apply to the type they are set on and to the types that inherit
from it. A type that does not set one takes it from its closest base type that does, and then from
the database default (`EnableTextIndexByDefault` and friends,
[§12.1](#121-every-setting-in-relatudedbjson)). The other members of `[Node]` are the type's own.

```csharp
[Node(TextIndex = BoolValue.True)]
public interface IContent { /* ... */ }            // every IContent type is text indexed...

[Node(TextIndex = BoolValue.False)]
public class InternalNote : IContent { /* ... */ } // ...except this one
```

If two unrelated base types disagree, the type gets the database default, and the database logs a
warning naming both. Set the switch on the type itself to choose. Semantic indexing needs the text
index, so a type that is semantically indexed stays text indexed whatever its `TextIndex` says.

**Inherited properties: `[PropertyOverride]`.** A derived type can set six things for a property it
inherits:

| On `[PropertyOverride]` | What it does for the type |
|---|---|
| `DefaultValue` | The value a new node starts with, and what a stored node reads while it has no value |
| `ExcludeFromTextIndex` | `BoolValue.True` leaves the property out of the type's text index; `False` puts it back |
| `TextIndexBoost` | Extra times the value goes into the type's text index; `0` cancels an inherited boost |
| `Indexed` | `BoolValue.True` asks for the property's value index, to filter, sort and facet on it |
| `NotFacet` | `BoolValue.False` asks for a facet where the declaration says `NotFacet` |
| `Rules` | Which nodes one of the type belongs with, on a relation's end ([§9.2](#92-rules-for-what-goes-where)) |

Anything you leave out comes from the base types. In this example, news articles get their own
defaults and an index on `Status`, and support tickets keep their body out of search:

```csharp
public enum ContentStatus { Draft = 0, Published = 1, Archived = 2 }

[Node(TextIndex = BoolValue.True)]
public interface IContent {
    Guid Id { get; set; }
    [StringProperty(DefaultValue = "Untitled")] string Title { get; set; }
    [HtmlProperty] string Body { get; set; }
    [IntegerProperty] ContentStatus Status { get; set; }
}

[PropertyOverride(nameof(IContent.Title), DefaultValue = "Untitled news", TextIndexBoost = 2)]
[PropertyOverride(nameof(IContent.Status), DefaultValue = ContentStatus.Published, Indexed = BoolValue.True)]
public class NewsArticle : IContent { /* ... */ }

// The body holds customer details, so it stays out of search.
[PropertyOverride(nameof(IContent.Body), ExcludeFromTextIndex = BoolValue.True)]
public class SupportTicket : IContent { /* ... */ }
```

`db.Create<NewsArticle>()` starts with the title "Untitled news" and the status `Published`. Other
`IContent` types keep "Untitled" and `Draft`. A news title goes into the text index two extra times,
so it weighs more in search. `new NewsArticle()` is plain C#, so it starts with the property
initialisers instead.

A few more rules:

- **On a member.** A class member that implements an interface property can carry the attribute
  without the name: `[PropertyOverride(TextIndexBoost = 2)] public string Title { get; set; }`. It is
  the only property attribute such a member can carry.
- **Down a class chain.** An override reaches every type that inherits from the type it is set on,
  and a more specific type can override it again. Interfaces can carry overrides too.
- **Decimals, dates, durations and guids** are strings, in the formats of the property attributes
  ([Numbers](#numbers)), for example `DefaultValue = "25"`. An enum default is the enum value.
- **Unrelated base types that disagree** cancel out: the type gets what the declaration says, and the
  database logs a warning.

**The index and the facet are shared.** A property has one value index and one set of facet counts,
whichever types have it. `Indexed = BoolValue.True` on `NewsArticle` gives the property its index,
and that index holds the status of every `IContent` node, not only of news articles. A property is
indexed when its declaration says so or any type asks. `BoolValue.False` only takes back a type's own
request: to drop an index that the declaration has, override `Indexed` on the declaring type. Facets
work the same way. A facet counts the values in the value index, so it needs an index: ask for both
when the base type has neither. Everything else about a property, such as its other index settings
and which values it accepts, is one setting wherever the property is used.

**Mistakes stop the build.** A `[PropertyOverride]` that cannot apply fails the model build at
startup, with a message naming the type and the property. It fails when the attribute:

- names a property the type declares itself (set that property's own attribute instead);
- names no member of the type (use `nameof` to avoid typos), or a member marked `[Exclude]`;
- names a system member: the id, `NodeMeta`, the created or changed date, or the address marker;
- gives a `DefaultValue` that does not convert to the property's type, or gives a default to a
  property that has none (arrays, files, references and the like);
- sits on a type without naming a property, or sits on a member and names another property;
- names a property that another `[PropertyOverride]` on the same type also names. Combine them.

**What can be changed.** In code, `[PropertyOverride]` takes the six attributes above. In the
database you can change these:

| What | Attributes |
|---|---|
| Node type, inherited by derived types | `TextIndex`, `SemanticIndex`, `InstantTextIndexing`, `History`, `Icon`, `NoPreview`, `NoCultures`, `NoRevisions`, `HiddenInCms`, `DefaultReadAccess`, `DefaultEditViewAccess`, `DefaultEditAccess`, `DefaultPublishAccess` |
| Node type, that type only | `Hidden`, `IsAbstract`, `IsInnerNode`, `Title`, `Description`, `MinNoInstances`, `MaxNoInstances`, `TextIndexBoost` |
| Property, per type | `DefaultValue`, `ExcludeFromTextIndex`, `IndexBoost` (`TextIndexBoost` on the attributes), `Rules` |
| Property, asked for by any type | `Indexed`, `NotFacet` |
| Property, on the declaring type only | `IndexType`, `IndexedByWords`, `TextIndexType`, `CultureSensitive`, `MinLength`, `MaxLength`, `RegularExpression`, `RegularExpressionMessage`, `LegalCharacters`, `Trim`, `CaseTransform`, `MinValue`, `MaxValue`, `FacetRangePowerBase`, `FacetRangeCount`, `Facet`, `TextIndexRelatedContent`, `TextIndexRelatedName`, `TextIndexRecursiveLevelLimit`, `Display`, `AllowInlineEditing` and `HideUpload` ([§10](#how-an-editor-shows-them-display)), `TitleLayout`, `Unit`, `Height`, `Width`, `Title`, `TextLines`, `GuidType`, `StringType`, `UniqueValues`, `CaseSensitive`, `IgnoreDuplicateEmptyValues`, `PrefixSearch`, `InfixSearch`, `IndexedBySemantic`, `PropertyIdForEmbeddings`, `MinWordLength`, `MaxWordLength`, `LegalValues`, `LegalValueNames`, `ReadAccess`, `WriteAccess`, `IncludeTypes`, `PrependOnAdd`, `MaxCount`, `FileStorageProviderId`, `ImageMetaAnalysis`, `ImageCropModeAnalysis`, `FileTextIndexing`, `VideoAndAudioFileTextIndexing`, and a password's `AllowHashed`, `AllowEncrypted`, `AllowPlainText`, `RequireUppercase`, `RequireLowercase`, `RequireDigit`, `RequireSymbol` |
| Relation | `WriteAccess`, `MaxCountTo`, `MaxCountFrom`, `DisallowCircularReferences` ([Relation options](#relation-options)) |

What the compiled code depends on cannot be changed this way: ids and names, the property type, what a type
inherits, the shape of a member (`ReferenceValueType`, `RelationValueType`, `EmbeddedValueType`), the
relation a property is an end of, the types a reference or an embedded property points at, an
embedded map's key, and enum metadata. `CultureSpecific` cannot either. A rule such as
`UniqueValues` is checked as values are written; values already stored are left as they are.

**In the database: the datamodel editor.** The admin UI's **Models** page writes a change into the
source that defines the type when it can. Where it cannot, as for compiled classes or types added in
`OnDatamodelInit`, it saves what you set as a **model change**. Each such field has a tag that says
where its value comes from. Click it to see what each place says, to undo the change or to save it to
the project. Activating saves the model changes and reopens the database. The page's **Sources** list
has all of them under **Model changes**.

A database keeps its model changes in two files, the same way it keeps its settings in
`relatude.db.json` and `relatude.db.overrides.json` ([§12](#12-registering-the-model--the-admin-ui)):

| | File | What it is |
|---|---|---|
| The project | `Relatude.Settings/datamodel.json`, or `Relatude.Settings/<ShortName>/datamodel.json` | Part of the application: commit it and deploy it with the code |
| Changed here | `overrides/datamodel.overrides.json` in the database's storage (`Relatude.Data/overrides/` by default) | What the editor changed on this installation: survives a redeploy, not in source control |

When the database opens, what was changed here is merged over the project's file. A value changed here
replaces the project's, and `null` removes it, so the attribute follows the code again on this
installation. Activating writes only the file of this installation, and only what differs from the
project's. Both files are keyed by ids, with names beside them for people to read:

```jsonc
// Relatude.Data/overrides/datamodel.overrides.json: changed here
{
  "NodeTypes": {
    "3ad77060-788d-21b2-31c1-4305dcae3437": {
      "Name": "Shop.Relatude.Models.Product",
      "TextIndex": null,                  // the project says false; here the code decides
      "Properties": {
        "8b1aa6c4-205e-740c-73ca-26d1e39111dc": { "Name": "Price", "Indexed": true, "DefaultValue": 0 }
      }
    }
  },
  "Relations": {
    "5c0f1c86-5d0e-4b3c-9a57-2f0f7f0d6c11": {
      "Name": "Shop.Relatude.Models.ProductApprovals",
      "WriteAccess": "ffffffff-ffff-ffff-ffff-ffffffffffff",  // administrators; the empty id for no group
      "MaxCountTo": 20
    }
  }
}
```

The project's file has the same shape, without the `null`s. In development, **Save to project** takes a
model change there, from its tag or from **Changed here** at the top right of the editor, as on the
settings pages. Commit the file. On a deployed server the next deployment would replace it, so use
**Download for the project** there ([On a server](#on-a-server)). The project's file is found by the
database's short name, so set the short name in `relatude.db.json`.

A model change that cannot apply is skipped with a warning in the log and the editor: its type,
property or relation is gone, its value does not parse, or the attribute cannot be changed this way. It
never stops the database from opening. From code, set `Datamodel.Overrides` before the store is
created.

Before you change a value on a running installation:

- **A default is late bound.** A node with no stored value reads the current default, so a new default
  reaches nodes that never had a value. Stored values are never touched. If the property is indexed,
  queries may not see the new default for those nodes until the indexes are rebuilt.
- **Rules apply to new writes.** A tighter `MaxLength` or `MinValue` does not check stored values.
- **Index changes rebuild.** Turning on `Indexed` or `IndexedByWords`, or asking for an index from a
  derived type, changes the model. The database then rebuilds its state and indexes from the log at
  the next open. When text indexing changes for a type, its nodes are queued for text indexing.
- **Some changes rebuild nothing**: a type's `Icon`, `Title`, `Description`, `History`,
  `IsAbstract`, `IsInnerNode`, `NoPreview`, `NoCultures`, `NoRevisions` and `HiddenInCms`; a property's `MaxCount`, a `StringType` among the plain-text kinds,
  everything of a relation, and the [editor options](#options-that-only-say-how-an-editor-shows-a-field).

### Passwords

A `PasswordValue` property holds a password. By default the store keeps it as an Argon2id hash,
which can be verified but never read back. A property can also allow a password encrypted with the
database's key (AES-256-GCM), which can be read back, or kept as plain text. The code chooses how to
keep a password when it sets one:

```csharp
public class Member {
    public Guid Id { get; set; }
    public string Email { get; set; } = "";

    [PasswordProperty(MinLength = 10, RequireDigit = true)]
    public PasswordValue Password { get; set; } = PasswordValue.Empty;

    [PasswordProperty(AllowEncrypted = true, AllowHashed = false)]
    public PasswordValue SmtpPassword { get; set; } = PasswordValue.Empty;
}

member.Password.SetPassword("correct horse battery 7");           // hashed, the default
member.SmtpPassword.SetPassword(secret, PasswordStorage.Encrypted);
db.Update(member);                                                  // hashed and encrypted here

var m = db.Get<Member>(id);
m.Password.IsSet;                   // true
m.Password.Storage;                 // PasswordStorage.Hashed
m.Password.Verify(typed);           // true or false
m.Password.IsPasswordRetrievable;   // false: a hash cannot be read back
m.SmtpPassword.GetPassword();       // the password, decrypted with the database's key
m.Password.Clear();                 // removed when the node is next written
```

`PasswordValue` and `PasswordStorage` are in `Relatude.DB.Common`. What to know:

- **The store does the work on write.** `SetPassword` and `Clear` only record the change.
  `PasswordValue.Create(password, storage)` makes a new value holding such a change. When the node is
  written, the store checks the property's rules and makes the hash or the encryption. A refused
  password fails the write with a `ValueConstraintException` that never quotes the password. An
  empty password is refused at once by `SetPassword`: use `Clear` to remove one.
- **`Verify` and `GetPassword` need the store's keys**, so they work on a value read from the store.
  `GetPassword` throws for a hashed password; check `IsPasswordRetrievable` first.
- **The password never leaves the store.** Only the stored form reaches the log. JSON gives
  `{"isSet": true, "storage": "Hashed"}`; send `{"set": "...", "storage": "Hashed"}` or
  `{"clear": true}` to change it. A value that holds no change, like a stale object saved again,
  leaves the stored password as it is.
- **A query can only ask `IsSet`**: `Where(m => m.Password.IsSet)`. Comparing, sorting, grouping or
  selecting a password throws. A password is never in an index, the text index, GraphQL or a facet.
- **`NeedsRehash`** is true when a password was kept with other hash settings, pepper or key than the
  store's current ones. Set the password again after a successful `Verify` at sign-in.

The keys are database settings, under `LocalSettings.Passwords` in `relatude.db.json` (the
**Passwords** group on the admin UI's Content settings page):

```json
"Passwords": {
  "EncryptionKey": "<32 random bytes in base64>",
  "OldEncryptionKeys": [ "<a previous key, still used to decrypt>" ],
  "Pepper": null,
  "HashMemoryKiB": 19456, "HashIterations": 2, "HashParallelism": 1
}
```

Keep the keys in configuration or user secrets, which the server never writes to its settings files.
Without `EncryptionKey`, no password can be kept encrypted. Losing it loses every encrypted password,
so keep a copy, and when you change it, move the old key into `OldEncryptionKeys`. The `Pepper` is an
optional secret mixed into every hash. Set it once, before the first password: a hash made with
another pepper cannot be verified. The hash settings default to OWASP's minimum for Argon2id, and
each hash keeps the settings it was made with.

The property's options, in the attribute and the datamodel editor: `AllowHashed` (on),
`AllowEncrypted` and `AllowPlainText` (off), `MinLength` (8), `MaxLength` (128), `RequireUppercase`,
`RequireLowercase`, `RequireDigit`, `RequireSymbol`, and `RegularExpression` with
`RegularExpressionMessage`. A password property cannot be indexed, unique or per culture, or sit on
a type kept inside another node's embedded property. A remote store cannot set a password: only the
store that keeps the node has the keys.

---

## 4. Marker properties

A marker attribute maps a member to a value the store keeps for every node. The member is not a
property of its own: the store fills it in when it reads the node, and other attributes on it are
ignored. Use each marker at most once per type.

| Attribute | Member type | Maps to |
|---|---|---|
| `[PublicIdProperty]` | `Guid` or `string` | The node's id. A `Guid` member named `Id` needs no attribute. |
| `[InternalIdProperty]` | `int`, `long` or `string` | The node's internal id. An `int` or `long` member named `Id` needs no attribute. |
| `[CreatedUtcProperty]` | `DateTime` | When the node was created. |
| `[ChangedUtcProperty]` | `DateTime` | When the node's values last changed. |
| `[AddressProperty]` | `string` | The node's address: one URL segment, not the whole path ([§18](#18-urls-and-the-url-manager)). |

```csharp
public interface IArticle : IName {                  // Name: the node's name (below)
    Guid Id { get; set; }

    [AddressProperty]    string Address { get; }
    [CreatedUtcProperty] DateTime CreatedUtc { get; }
    [ChangedUtcProperty] DateTime ChangedUtc { get; }
}
```

- **On an interface, declare marker members getter-only.** The store writes these values, not your
  code, and a `{ get; set; }` marker member stops the store from starting.
- **Set the address with `UpdateAddress`**, in the same transaction as the insert if you like. On a
  class, you can also set an `[AddressProperty]` member before you save.
- **The name is not a marker.** It is the ordinary property `IName.Name`, which you set, index and
  query like any other ([Node names](#node-names-iname)).

Inserting a node together with its address:

```csharp
var article = db.Create<IArticle>();
article.Name = "Winter Session";

db.CreateTransaction()
  .Insert(article)
  .UpdateAddress(article, "winter-session")
  .Execute();
```

### Node names: `IName`

A node's name is one property, `IName.Name`, in the engine's own model (namespace
`Relatude.DB.Native.Models`). A type has a name when it inherits `IName`. An interface inherits the
property and declares nothing more; a class implements it with a plain `Name`, with no attribute of
its own:

```csharp
using Relatude.DB.Native.Models;   // IName

public interface IVenue : IName {
    Guid Id { get; set; }
    // ...
}

public class Brand : IName {
    public Guid Id { get; set; }
    public string Name { get; set; } = "";
}
```

`IName.Name` is a string with a value index (`[StringProperty(Indexed = true)]`), and its id is
`NodeConstants.NamePropertyId`. It has no word index of its own, so `MatchesSearch` does not apply
to it; `WhereSearch` finds names through the node's text index ([§21](#21-text-and-semantic-search)).
Every named type shares that one property, so one index holds the names of all of them. A query over
`IName` sorts and filters nodes of every named type by name:

```csharp
var all  = db.Query<IName>().OrderBy(n => n.Name).Page(0, 50).Execute();   // every named type, A to Z
var oslo = db.Query<IName>().Where(n => n.Name == "Oslo").Execute();
```

The datamodel must hold `IName`, as it holds every type a node type inherits. Add it with
`dm.Add<IName>()`, or the engine's whole model with `dm.AddNamespace<ISystemUser>()`
([§12](#three-ways-to-register-a-datamodel)).

Nothing else is a name, and nothing is guessed from other properties. A node of a type without
`IName`, or with an empty `Name`, has no name. What uses the name:

- **The admin UI** shows a node by its name, else its address, else its id. A type's table puts
  `Name` first.
- **GraphQL** has it as the system field `name` on every node type ([§33.3](#333-the-schema)).
- **Facets** on a relation or a reference label each bucket with the related node's name
  ([§28](#28-faceted-search)).
- **The text index** of a node takes in its related nodes' names with
  `[RelationProperty(TextIndexRelatedName = true)]` ([Relation options](#relation-options)).

Code that works with a node's raw data (`INodeData`) gets the name with `NodeName.Of(node)`
(namespace `Relatude.DB.Datamodels`): the name, or `null` when the type has none or it is empty.
`NodeTypeModel.HasName` says whether a type has a name.

**Names stored under another property.** A type that moves from a `Name` or `Title` of its own to
`IName` keeps its stored names with `[FormerProperty(id, property)]`. On a node type, it reads the
values its nodes stored under a property the type no longer has, the one with that id, as the
property named: one of the type's own or one it inherits.

```csharp
[Node]
[FormerProperty("42c0ded9-2148-eff3-b91f-d686f8b2b3da", nameof(IName.Name))] // its own Name, stored before
public class Brand : IName {
    public Guid Id { get; set; }
    public string Name { get; set; } = "";
}
```

- The id is the old property's: the one pinned with `Id =`, or the one derived from its type's id
  and member name. The datamodel JSON in the database's `datamodels` folder shows it.
- A node that also holds a value under the new property keeps that one.
- A node read holds the value under the new property, and stores it there when it is next written.
  The indexes of the property named are filled again from the log once, at the next open: an
  index's key names the old ids read as its property, so adding or removing a `[FormerProperty]`
  gives it new, empty indexes. Every other index is kept.
- Types inheriting the type read their nodes the same way. A type may carry several
  `[FormerProperty]` attributes, one per old id (`NodeTypeModel.FormerPropertyIds`).

The datamodel editor warns (`own-name`) about a type that has a property of its own called `Name`,
which is not the node's name, and suggests `IName` with `[FormerProperty]`.

### What lives in `NodeMeta`

Every node carries system data, which a `NodeMeta Meta { get; }` member reads. Never create or
assign a `NodeMeta` yourself. Change the writable fields with `UpdateMeta`
([Writing meta](#writing-meta-updatemeta)), and the address with `UpdateAddress`.

| Field | Meaning |
|---|---|
| `Id`, `InternalId` | The public `Guid` id and the internal `int` id. |
| `NodeTypeId` | The id of the node's type. |
| `CreatedUtc`, `ChangedUtc` | When the node was created, and when its values last changed. |
| `Address` | The node's address, set with `UpdateAddress`. |
| `CultureId` | The culture of this revision. |
| `RevisionId`, `RevisionType` | The revision read (`Guid.Empty` on a node without revisions), and its type: `Published`, `Preliminary` (a draft), `Archived`, … |
| `CollectionId` | The collection the node is in. |
| `ReadAccess`, `EditAccess`, `EditViewAccess`, `PublishAccess` | The user group given each kind of access. |
| `CreatedBy`, `ChangedBy` | Who made the node (or the revision) and who last wrote it: the user of the context that wrote. |
| `ReleaseUtc`, `ExpireUtc` | Scheduled publishing. |
| `Deleted` | The soft-delete flag. |

`ChangedUtc` moves with every write that changes the node's values. A meta write, or a write that
changes nothing, leaves it alone. An insert keeps a change time it is given, as an import needs.

`ChangedBy` is stamped with it: the user of the context the write runs in (`db.Context.User(id)`),
`Guid.Empty` for a context with no user, and `NodeConstants.MasterAdminUserId` for `Admin()`. An
insert sets `CreatedBy` too, and so does a new revision. Publishing a revision or moving it to another
culture also names its writer. An insert keeps writers it is given. The log keeps every version with
its meta, so `FindOlderVersions` tells who wrote each one.

### Writing meta: `UpdateMeta`

`UpdateMeta` writes meta fields by name: one name and value, or several pairs in one write. The
names are the property names of `IInnerNodeMeta`, so write them with `nameof`. Each value must have
the field's own type (`Guid`, `bool`, `DateTime?`): it is cast, not converted.

```csharp
using Relatude.DB.Datamodels;   // IInnerNodeMeta, NodeConstants

// one value: only the members' group can read the article
db.UpdateMeta(article.Id, nameof(IInnerNodeMeta.ReadAccess), membersGroup.Id);

// several at once
db.UpdateMeta(article.Id, [
    new(nameof(IInnerNodeMeta.EditAccess), NodeConstants.UserGroupAdmins),
    new(nameof(IInnerNodeMeta.ReleaseUtc), (DateTime?)new DateTime(2027, 3, 1, 9, 0, 0, DateTimeKind.Utc)),
    new(nameof(IInnerNodeMeta.ExpireUtc), null!),   // no expiry
]);

// together with other writes, in one transaction
db.CreateTransaction()
  .Update(article)
  .UpdateMeta(article.Id, nameof(IInnerNodeMeta.ReadAccess), NodeConstants.UserGroupEveryone)
  .Execute();
```

| Name | Value | Notes |
|---|---|---|
| `ReadAccess`, `EditViewAccess`, `EditAccess`, `PublishAccess` | `Guid`: a user group's id, or `NodeConstants.UserGroupEveryone`, `UserGroupMember`, `UserGroupAdmins` | `Guid.Empty` means unset: the type's default applies, else the database's `DefaultReadAccess` (read and edit view) or `DefaultWriteAccess` (edit and publish). Changing them takes the node's publish group ([Who may write](#who-may-write)). |
| `CollectionId` | `Guid` | `Guid.Empty` for none. A query whose context names collections reads only nodes in them. |
| `ReleaseUtc`, `ExpireUtc` | `DateTime?`, in UTC | `null` for none. Queries skip the node outside this window, unless their context reads unpublished nodes ([§29](#29-cultures-visibility-and-scoped-stores)). |
| `Deleted` | `bool` | Soft delete: queries skip the node unless their context includes deleted nodes. |
| `CreatedBy`, `ChangedBy` | `Guid`, a user's id | The store stamps them as it writes values; written here, they say otherwise until the next write. |

`CultureId` and the revision type cannot be written this way, and neither can an unknown name: the
call throws. The revision methods change culture and type ([§29](#revisions-in-several-cultures)).

On a node with revisions, a `revisionId` argument writes that revision's meta. The access groups,
the collection and the deleted flag are copied to the other revisions. Without a `revisionId`, every
revision is written. All overloads also take the internal `int` id, and `Transaction` has the same
methods.

### Querying by the node's own dates

`CreatedUtc` and `ChangedUtc` are indexed for every node of every type. Query them through `NodeMeta`,
whether or not the type maps them to members:

```csharp
// recently changed articles
db.Query<IArticle>().OrderByMetaDescending(m => m.ChangedUtc).Page(0, 50).Execute();
db.Query<IArticle>().WhereMeta(m => m.CreatedUtc >= since).Count();
```

A `[CreatedUtcProperty]` or `[ChangedUtcProperty]` member answers the same queries from the same
index: `OrderByDescending(x => x.ChangedUtc)`, and so does `x.Meta.ChangedUtc` on a type with a
`NodeMeta` member. In a query string the two are `n._createdUtc` and `n._changedUtc`. No other
`NodeMeta` field can be queried: using one in a query throws `NotSupportedException`.

---

## 5. Geo coordinates

`GeoCoordinate` (in `Relatude.DB.Common`) is a WGS84 latitude and longitude. It is a small
`readonly struct`, and an indexed `GeoCoordinate` property answers radius queries from a spatial index.

```csharp
using Relatude.DB.Common;

public interface IVenue {
    // ...
    [GeoCoordinateProperty(Indexed = true)]     // index it for radius queries
    GeoCoordinate Location { get; set; }
}
```

### Constructing and reading

```csharp
var oslo   = new GeoCoordinate(59.9139, 10.7522);
var bergen = new GeoCoordinate(60.3913, 5.3221);

double lat = oslo.Latitude;      // 59.913899987…: snapped to the grid (NaN when empty)
double lon = oslo.Longitude;     // 10.752200028…  (NaN when empty)

Console.WriteLine(oslo);         // "59.913899987, 10.752200028": nine decimals, of the snapped value
GeoCoordinate.TryParse("59.9139, 10.7522", out var parsed);
```

The constructor clamps a latitude to ±90 and wraps a longitude into -180 to 180. `NaN` or an infinite
number throws `ArgumentException`. `ToString()` and `TryParse` use the invariant culture (a point for
decimals), and an empty string round-trips `Empty`.

### The empty value

`GeoCoordinate.Empty`, the default value, means "no location":

```csharp
var unknown = GeoCoordinate.Empty;
unknown.IsEmpty;                      // true
unknown.Latitude;                     // double.NaN
unknown.DistanceTo(oslo);             // double.PositiveInfinity
unknown.IsWithin(oslo, 100_000);      // false: never matches
```

Empty coordinates are left out of the spatial index. A venue without a location never shows up in a
"within 5 km" search.

### Distance and radius tests

```csharp
double meters = oslo.DistanceTo(bergen);        // great-circle distance, in metres
bool   near   = oslo.IsWithin(bergen, 500_000); // true: within 500 km
```

Inside a query, `IsWithin(center, meters)` uses the spatial index ([§22](#22-geo-queries)).

### Precision and sort order

A coordinate snaps to a grid of about 1 cm when you construct it, so a stored value reads back equal
to what you wrote. Values sort along a Z-order curve. That keeps index scans fast but means nothing
to a reader, so never `OrderBy(v => v.Location)`. To sort by distance, see [§22](#22-geo-queries).

### JSON shape

`GeoCoordinate` serialises as `{"latitude": 59.91, "longitude": 10.75}`, and `Empty` as `null`. When
reading, it also accepts `lat`, `lon` and `lng`, and a `"latitude, longitude"` string.

### Seeing them

The admin UI's query page has a **Map** view. It draws a `GeoCoordinate` property of the current
result on a map or a globe, as pins, a heat map, clusters or shaded countries. Nodes without a
location are left out. An indexed property is read from the index, so even large results draw fast.

---

## 6. Files

`FileValue` (in `Relatude.DB.Common`) refers to a file in the store's file storage: local disk, Azure
blob storage and others, configured separately. The node holds the reference, and the bytes live in
the storage.

```csharp
[FileProperty]
FileValue Photo { get; set; }

// keep this property's files in one particular file store:
[FileProperty(FileStorageProviderId = "b1c2d3e4-...")]
FileValue Brochure { get; set; }
```

`FileStorageProviderId` is the id of a file store from the settings
([§12.1](#121-every-setting-in-relatudedbjson)). Uploading and serving files is covered in
[§17](#17-uploading-files), and the URLs they are served on in [§18](#18-urls-and-the-url-manager).

What a `FileValue` holds:

| Member | Meaning |
|---|---|
| `IsEmpty` | No file. `FileValue.Empty` is the empty value. |
| `Name` | The file name. Its extension decides `FileType`, `Format` and `ContentType`. |
| `Size`, `Hash` | The size in bytes and a hash of the content. |
| `Width`, `Height` | A picture's or a video's size in pixels, measured after the upload; 0 when unknown. |
| `TextExtract` | The file's text, from file analysis ([§6.1](#61-file-analysis)). |
| `MetaJSON` | The file's meta as JSON; read it with `GetMeta()` ([Reading the meta](#61-file-analysis)). |
| `FileId`, `StorageId`, `PropertyPath` | Which stored file it is, in which file store, and the node property it belongs to. |

A file gets into a property only by an upload or a copy ([§17](#17-uploading-files)). A `FileValue`
written with `Update` can take the file out (`FileValue.Empty`) or change `Name`, `TextExtract`,
`MetaJSON`, `Width` and `Height`, nothing else. So `b.Photo = a.Photo` copies nothing; use
`FileCopyAsync`.

### 6.1 File analysis

The database can learn what is in the files you upload, in the background after each upload, using
the Image AI and File to text services ([§34](#34-ai-services)). There are three kinds of analysis,
`FileAnalysisKinds.ImageMeta`, `ImageCropMode` and `Text`. Four database settings turn them on for
every file property, all off by default:

| Setting | Kind | What is sent | What you get |
|---|---|---|---|
| `EnableImageMetaAnalysisByDefault` | `ImageMeta` | Pictures, to Image AI | A title, a description, keywords, the focus point and the things in the picture |
| `EnableImageCropModeAnalysisByDefault` | `ImageCropMode` | Pictures, to Image AI | The picture's crop mode: `Fit` for a graphic, `Fill` for a photograph; and for a picture left fitted, its edges' colour as its background |
| `EnableFileTextIndexingByDefault` | `Text` | Documents, and pictures for OCR, to File to text | The text of the file, its title, author, language and pages |
| `EnableVideoAndAudioFileTextIndexingByDefault` | `Text` | Recordings and videos, to File to text | A transcript, timed line by line, and the duration ([§34.3](#343-files-to-text)) |

They are under **Settings › Search & AI › File analysis** in the admin UI, or in `LocalSettings`
([§12.1](#121-every-setting-in-relatudedbjson)). A file property can decide for itself. `BoolValue.Default`
follows the database setting:

```csharp
[FileProperty(ImageMetaAnalysis = BoolValue.True)]        // always analysed, whatever the default
FileValue Photo { get; set; }

[FileProperty(FileTextIndexing = BoolValue.False)]        // never read, even with the default on
FileValue SignedContract { get; set; }

[FileProperty(VideoAndAudioFileTextIndexing = BoolValue.True)]
FileValue Recording { get; set; }
```

**The crop mode analysis** asks Image AI whether the picture is a graphic (a logo, an icon, an
illustration, a diagram, a chart, a map, a screenshot, a page of text, or a product alone on a plain
ground) or a photograph. When it is at least 70 sure in 100, the picture's `CropMode` becomes `Fit`
for a graphic, shown whole, or `Fill` for a photograph, cropped about its focus point. A picture left
at `Fit`, `Auto` or no crop mode also gets a `BackgroundColor`: the commonest colour along its sides,
else their average, so the room around it looks like more of it. Edges that are mostly see-through
leave the background as it was. An SVG has no crop mode analysis.

**What happens.** An upload or a file copy queues a background task (Settings › Tasks shows it), in
the version of the node the file went into: a file uploaded into a draft is analysed in the draft,
and still found once the draft is published. The task sends the file to the service, then writes the
result into the file value: the text goes into
`TextExtract`, and everything else goes into `MetaJSON` as typed meta. That write queues the node for
text indexing again, so the words, the title, the description and the keywords make the node findable
with `WhereSearch` ([§21](#21-text-and-semantic-search)). For recordings, the search text has the
timestamps removed.

Each file analysed is charged to the license. A file is analysed once. Two kinds of failure are
treated differently:

- **The service refuses the file** (a kind it does not read, or a file that is too large). This is
  recorded in the meta, and the file is not sent again.
- **The call fails** (no credits, no answer). Nothing is recorded, and the file is tried again at
  the next text reindex.

The background task fills in only what is not set: a title, a description, keywords, a focus point,
a crop mode or a background set by a person stays.

**Analysing at once.** `db.Datastore.AnalyseFileAsync(propertyPath, kinds, force, ctx)` runs the
analyses now, in the version the context reads, and keeps each result as it is done. It answers the
file and a report per kind (done, done before, skipped, not possible here, failed). Without `force`,
analyses done before are not done again. With `force` they are, and the results replace what was
set by hand. The same analysis of a file is never run twice at once: a second request, such as the
background task's, waits for the first. `GetFileAnalyses(propertyPath, value)` tells which analyses
the property wants, which are done, which the database can do here, and which are waiting in the
task queue or under way there (`Queued`), so an editor can show that the file is being analysed and
read it again once they are done.

```csharp
var photoId = db.Mapper.GetProperty<Product>(p => p.Photo).Id;
var path = new PropertyPath(productId, photoId);
var report = await db.Datastore.AnalyseFileAsync(path, FileAnalysisKinds.ImageMeta | FileAnalysisKinds.ImageCropMode, force: true);
foreach (var step in report.Steps) Console.WriteLine(step.Kind + ": " + step.State + ", " + step.Summary);
FileValue? analysed = report.File;   // null when the file was replaced or removed meanwhile
```

The context left out is the store's own. An overload takes an `IProgress<FileAnalysisProgress>`,
which a transcript of a long recording reports to as it goes.

**Files uploaded before a switch was on** are analysed when the text index is rebuilt: **Storage ›
Maintenance › Rebuild text index** in the admin UI, `db.Datastore.ReIndexAllText()`, or the `reindex-text` job
([§36](#36-background-tasks-and-the-scheduler)). The rebuild queues every stored file that is still
missing an analysis.

**Reading the meta.** `FileValue.GetMeta()` returns the meta as a class that matches the kind of file:

| Class | For | Adds |
|---|---|---|
| `FileValueMeta` | Every file (the base class) | `Title`, `Description`, `Keywords`, `Author`, `Language`, `TextExtraction`, `Technical` |
| `ImageFileMeta` | Pictures | `FocusPoint` (pixels from the top left; where crops are placed), `Objects` (type, name, confidence, box), `AiAnalysis` (the meta analysis), `CropModeAnalysis` (`Graphic` and `Certainty`), and the picture's own `CropMode` and `BackgroundColor` ([A picture's own defaults](#a-pictures-own-defaults)) |
| `DocumentFileMeta` | Documents | `Pages` |
| `AudioFileMeta`, `VideoFileMeta` | Recordings and videos (both derive from `MediaFileMeta`) | `Duration`; a video's `PosterTime` too ([A video's poster frame](#a-videos-poster-frame)) |

```csharp
var photo = db.Get<Product>(id).Photo;

if (photo.TryGetMeta<ImageFileMeta>(out var image)) {
    var focus = image.FocusPoint;        // null if the service found none
    var tags = image.Keywords ?? [];
    var faces = image.Objects?.Count(o => o.Type == ImageObjectType.Face) ?? 0;
}

var meta = photo.GetMeta();              // always a FileValueMeta, of the file's own kind
bool read = meta.TextExtraction?.Succeeded == true;
string text = photo.TextExtract;         // the file's text, or a timed transcript
```

`TextExtraction`, `AiAnalysis` and `CropModeAnalysis` record when the step ran, which provider ran it, and the `Error` if
the service refused the file. `Technical` holds what the decoder reported when the file was stored:
the image details, or the probe of a video. You can also write the meta yourself with
`SetMeta(meta)` and then save the node.

---

## 7. Embedded data

Embedded objects are owned values. They are stored inside the parent node, have no identity in the
graph, and are deleted with it. Use them for data that only makes sense with its parent: opening
hours on a venue, line items on an order, price tiers on an event.

The engine calls an embedded object an *inner node*, and its type an inner node type. An inner node
has properties like a node, files included ([Files in embedded objects](#files-in-embedded-objects)).
A type that only ever lives inside another node says so with `[Node(InnerNode = true)]`; a new inner
node of an `Abstract` type is refused with a `ValueConstraintException`
([§2](#optional-abstract-types-and-inner-node-types)).

An embedded class is part of the model, so register it with your node types
([§12](#three-ways-to-register-a-datamodel)): put it in the `Relatude.Models` namespace, or add it
with `AddNamespace`. `Add<T>` on the parent does not pick it up. On an interface, declare embedded
properties getter-only; the store creates the collection. On a class, initialise them: declare an `Embedded<T>` getter-only, `{ get; } = [];`, and an
`EmbeddedOne<T>` getter-only, `{ get; } = new();`, which the store fills, and an `EmbeddedMap` with a
setter, `{ get; set; } = [];`. There are three kinds.

### `Embedded<T>` — a collection keyed by the embedded object's own `Guid Id`

```csharp
public class PriceTier {
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;   // "early bird", "standard", …
    public decimal Amount { get; set; }
}

public interface IEvent {
    // ...
    [EmbeddedProperty]
    Embedded<PriceTier> PriceTiers { get; }
}
```

`IncludeTypes` says which types the collection takes. The default, `ThisTypeAndDescending`, takes
`PriceTier` and its subclasses; `ThisTypeOnly` and `DescendingTypesOnly` narrow that. `MaxCount`
limits how many items it holds.

`Embedded<T>` is an `EmbeddedMap<Guid, T>` keyed by each item's `Id`, so everything in
[Working with an embedded map](#working-with-an-embedded-map) applies, keys needing a stored parent
included. An item read is a copy: change it, put it back by its key, then save the parent.

```csharp
var ev = db.Get<IEvent>(eventId);
ev.PriceTiers.Add(new PriceTier { Name = "late", Amount = 450 });

var tier = ev.PriceTiers.First(t => t.Name == "standard");
tier.Amount = 400;
ev.PriceTiers[tier.Id] = tier;            // write the changed copy back
ev.PriceTiers.Remove(earlyBirdId);

db.Update(ev);                            // the items are the event's values
```

### `EmbeddedOne<T>` — one embedded object, or none

```csharp
public class Address {
    public Guid Id { get; set; }
    public string Street { get; set; } = string.Empty;
    public string City { get; set; } = string.Empty;
}

public class Company {
    // ...
    public EmbeddedOne<Address> Address { get; } = new();
}
```

```csharp
company.Address.Set(new Address { Street = "Storgata 1", City = "Oslo" });
db.Update(company);

var loaded = db.Get<Company>(company.Id);
if (loaded.Address.TryGet(out var address)) Console.WriteLine(address.City);
var street = loaded.Address.Value?.Street;   // Value is null when nothing is set
loaded.Address.Clear();                     // removes it on the next update
```

`HasValue`, `Get()`, `TryGet()` and `Value` read it; `Set()`, `Clear()` and the `Value` setter
change it. The object read is a copy, as an item of `Embedded<T>` is: change it, then `Set()` it again
before the update. `EmbeddedOne<T>` is also `IEnumerable<T>` of zero or one item.

It is stored exactly as `Embedded<T>` is (the model calls the shape `InnerNode`, next to
`InnerNodeList` and `InnerNodeMap`), and the store refuses a write that would leave more than one
inner node in it. A property can move between the two shapes without a rebuild; a node holding
more than one keeps them until it is saved with fewer, and `EmbeddedOne<T>` reads the first.

### `EmbeddedMap<TKey, TValue>` — a collection keyed by a property of the value

```csharp
public class OpeningHours {
    public Guid Id { get; set; }
    public string DayCode { get; set; } = string.Empty;   // "mon", "tue", …
    public TimeSpan Opens { get; set; }
    public TimeSpan Closes { get; set; }
}

public interface IVenue {
    // ...
    [EmbeddedMapProperty(KeyProperty = nameof(OpeningHours.DayCode))]
    EmbeddedMap<string, OpeningHours> Hours { get; }
}
```

`KeyProperty` names the property that holds the key. It must be declared on the closest common base
of the allowed value types, and its type must be `TKey`; the model builder checks both. To key by the
value's id instead, set `KeyType` to `KeyPropertyType.NodeGuidId` or `NodeIntegerId`. Without an
attribute, a `Guid` or `int` key means the value's id, and any other key type is an error.

### Working with an embedded map

```csharp
var venue = db.Create<IVenue>();
venue.Hours.Add(new OpeningHours { DayCode = "mon", Opens = new(9, 0, 0), Closes = new(23, 0, 0) });
db.Insert(venue);

// keys work once the parent is stored
var stored = db.Get<IVenue>(venue.Id);
var mon    = stored.Hours["mon"];
int days   = stored.Hours.Count;                  // a property, not a method
bool open  = stored.Hours.Contains("mon");        // by key, not by value

foreach (var h in stored.Hours)                   // enumerates the values
    Console.WriteLine($"{h.DayCode}: {h.Opens}–{h.Closes}");

foreach (var (day, h) in stored.Hours.KeysAndValues()) { … }   // with the keys
```

> **Keys need a stored parent.** Before the parent is inserted, only `Add`, `Clear`, `Count` and
> enumeration work. Everything that uses a key (the indexer, `Contains`, `TryGetValue`, `Remove`,
> `KeysAndValues()`) throws `InvalidOperationException`, because the store evaluates the keys.

### Files in embedded objects

An inner node can have a `FileValue` property. As on a node, a file goes in only by an upload or a
copy, and the parent must be stored first. Name the file property with a `PropertyPath` that goes
through the embedded property and the inner node's id. With a `FileValue Badge` property on
`PriceTier`:

```csharp
var dm = db.Mapper;
var path = new PropertyPath(eventId, dm.GetProperty<IEvent>(e => e.PriceTiers).Id)
    .CreatePathToInnerNode(tier.Id)                              // the inner node
    .CreatePropertyPath(dm.GetProperty<PriceTier>(t => t.Badge).Id);   // its file property

await db.Datastore.FileUploadAsync(path, stream, "badge.png");
```

A `FileValue` read from an inner node of a stored parent carries that path already, so
`db.FileUploadAsync(tier.Badge, localPath)` works too. Deeper inner nodes add one
`CreatePathToInnerNode` step per level.

### Mirrors: one embedded object shown in many lists

An embedded object belongs to one node. A **mirror** lets many lists show the same object. The object
is kept once, in an `EmbeddedOne<T>` property of a node of its own, and each list that shows it holds
a mirror: an item with no content of its own, which names that node and property. Read, the item is
the content. Change the content where it is kept, and every list that shows it changes.

Use it for a part that is written once and appears in many places: a notice on a set of events,
opening hours on every page of a venue.

```csharp
public class Notice {
    public Guid Id { get; set; }
    public string Heading { get; set; } = string.Empty;
    public string Text { get; set; } = string.Empty;
}

// the node that keeps a notice
public interface ISharedNotice {
    Guid Id { get; set; }
    string Name { get; set; }
    EmbeddedOne<Notice> Notice { get; }
}

public interface IEvent {
    // ...
    Embedded<Notice> Notices { get; }
}
```

```csharp
var doors = db.CreateAndInsert<ISharedNotice>(n => {
    n.Name = "Doors";
    n.Notice.Set(new Notice { Heading = "Doors open at 18", Text = "Bring your ticket." });
});

var ev = db.Get<IEvent>(eventId);
ev.Notices.AddMirror(doors.Notice);        // the node that keeps the content is stored first
db.Update(ev);

foreach (var notice in db.Get<IEvent>(eventId).Notices)
    Console.WriteLine(notice.Heading);     // "Doors open at 18", among the event's own notices
```

`AddMirror` takes the `EmbeddedOne<T>` property that keeps the content. The list must take the
content's type, as for any item, and be keyed by the item's id, as `Embedded<T>` is. An
`EmbeddedMap` keyed by a property of its values cannot hold a mirror.

A mirror has an id of its own in the list, so a list is reordered and items are removed as ever, and
two lists never share an item's id. Two calls answer what is what:

```csharp
var ev = db.Get<IEvent>(eventId);
foreach (var notice in ev.Notices) {
    PropertyPath? shows = ev.Notices.MirrorOf(notice.Id);   // null for the event's own notice
    if (shows != null) Console.WriteLine($"{notice.Heading} is kept in {shows.NodePath.NodeKey.Guid}");
}

Guid[] events = db.GetMirrorHosts(doors.Id);   // the nodes whose lists show it, as the context reads them
NodePath[] places = db.GetMirrors(doors.Id);   // where each mirror is, in the version of each node the context reads
```

`GetMirrorHosts` answers each node once, from an index kept in memory, and counts a node while any of
its versions holds a mirror. `GetMirrors` reads those nodes and walks their lists, so it answers each
place, one item of a list inside another too, and a node that shows the content twice is there twice;
a mirror that only another version of a node holds is not among them. A store that keeps no such
index throws `NotSupportedException` for both.

**What a reader is shown.** The content in the version the reader's context reads: the published
version to a visitor, a draft to someone who reads drafts, the language version of the reader's
culture. Where there is nothing to show the reader, the list has no item in the mirror's place: the
node is deleted or not published, the reader may not read it, its property is empty, or its content
is of a type the list does not take. A mirror shows content, never another mirror.

**What writes do.** A mirror stays a mirror until it is taken out.

| To | Do |
|---|---|
| Change the content | Change the node that keeps it: `doors.Notice.Set(…)`, then `db.Update(doors)`. |
| Stop showing it in one list | Remove the item: `ev.Notices.Remove(notice.Id)`. The content stays where it is kept. |
| Make it the list's own again | Remove the item and add a copy of the content, which gets an id of its own. |
| Stop showing it everywhere | Delete the node that keeps it. Each list then shows nothing in its place. |

Saving a node whose list was read with a mirror in it stores the mirror again, whatever the item
holds by then: a change made to the item is not kept, as the content is not the list's. A write by
path into a mirror, such as a file upload naming the list and the item, is refused with a
`ValueConstraintException` that names the node to write to. And a mirror the writer was not shown,
as its node shows that writer nothing, is kept when the writer saves the list without it.

What to know about it:

- **Nothing changes for nodes without mirrors.** Which nodes hold mirrors is kept in memory, so a
  read of any other node looks nothing up. A node with mirrors costs one read by id for each node it
  mirrors, read together for a whole result.
- **Search finds the node that keeps the content**, not the nodes that show it: its texts are
  indexed once, as its own.
- **The link index knows it** ([§23](#what-links-to-a-node-the-link-index)): a mirror is a link of
  kind `Mirror` from the node holding it to the node it shows, so `db.Links.To(doors.Id)` and
  `WhereLinksTo` answer for published versions what `GetMirrorHosts` answers for every version.
- **Files, links and inner lists inside the content** are the content's: an inner node's file is
  uploaded into the node that keeps it.

---

## 8. References — lightweight pointers

A reference stores the id of another node on this node. It points one way: it is cheap to store and
to set, and the target does not know about it.

| Type | Stores | Use for |
|---|---|---|
| `Reference<T>` | one `Guid` | "the cover image of this event" |
| `References<T>` | an ordered `Guid[]`, duplicates kept | "the sponsors of this event, in billing order" |

```csharp
public interface IEvent {
    // ...
    [ReferenceProperty(Indexed = true)]     // Indexed = true is needed to filter or facet on it
    Reference<IMediaAsset> Cover { get; }

    [ReferencesProperty(Indexed = true)]
    References<IOrganizer> Sponsors { get; }
}
```

On a class, initialise them: `public Reference<IMediaAsset> Cover { get; set; } = new();`.

Both attributes take `IncludeTypes` (as embedded properties do), and `[ReferencesProperty]` takes
`MaxCount` to limit how many ids a node holds.

`Display`, `AllowInlineEditing` and `HideUpload` say how an editing interface shows the nodes referred to
([§10](#how-an-editor-shows-them-display)).

### Reading and writing a `Reference<T>`

```csharp
var ev = db.Get<IEvent>(eventId);

ev.Cover.IsSet();                       // is a target set?
ev.Cover.Id;                            // the Guid, Guid.Empty when unset

if (ev.Cover.TryGet(out var asset))     // loads the target; false when unset or not an IMediaAsset
    Console.WriteLine(asset.FileName);

var img = ev.Cover.Get();               // throws where TryGet answers false

ev.Cover.Set(someAssetId);              // by id; ev.Cover.Id = someAssetId does the same
ev.Cover.Set(someAsset, db);            // by node
ev.Cover.Clear();
db.Update(ev);                          // a reference is node data: save it with Update
```

A write checks every target: it must be a stored node of a type the property takes (`T` and its
descendants, narrowed by `IncludeTypes`), or the write fails, with an `ArgumentException` inside the
exception thrown. Deleting a target later does not clear the references to it, and the node can
still be saved with them: a reference the stored node already holds passes the check when its
target is gone. A deleted node cannot be referenced anew. Such a stale `Reference<T>` makes `TryGet`
and `Get` throw, while `References<T>.Get()` skips it (below). Loading a target is a read by id, which
applies the store's culture but not its read access ([§13](#read)). `Set`, `Clear`, `Add` and
`Remove` answer whether anything changed.

### Reading and writing a `References<T>`

```csharp
ev.Sponsors.Ids;                        // Guid[] in stored order
ev.Sponsors.Count();
ev.Sponsors.Contains(organizerId);

ev.Sponsors.Add(organizerId);
ev.Sponsors.Add(organizer, db);
ev.Sponsors.Remove(organizerId);        // removes every occurrence
ev.Sponsors.Clear();
ev.Sponsors.Ids = [a, b, c];            // replace them all, in this order
db.Update(ev);

foreach (var sponsor in ev.Sponsors.Get())   // loads every target, in order
    Console.WriteLine(sponsor.Name);
```

`Get()` skips stale targets, such as deleted nodes or nodes of the wrong type, instead of throwing.

> **`foreach` yields only preloaded targets.** `Reference<T>` and `References<T>` are
> `IEnumerable<T>`, but a `foreach` over one yields nothing unless the query loaded the targets with
> `.Preload(...)` ([§24](#24-eager-loading-include-and-preload)). Otherwise use `Get()` or
> `TryGet(out …)`. This is on purpose: it makes an accidental N+1 load impossible.

---

## 9. Relations — the graph edges

A relation is an indexed edge between two nodes, readable from both ends: relating A to B also
relates B to A. Relations can be traversed, filtered and counted without loading the nodes.

Relations are not foreign keys: you never store a `VenueId` on an event. You declare a relation
class with a nested class for each end, and use the nested classes as property types.

### The five shapes

```csharp
// 1. Symmetric one-to-one: twin venues. Both ends are the same property.
public class PairedWith : OneOne<IVenue> {
    public class Pair : One { }
}

// 2. Directional one-to-one: an organizer's primary contact.
public class PrimaryContact : OneToOne<IOrganizer, IAttendee> {
    public class Organizer : OneFrom { }   // on IAttendee
    public class Contact   : OneTo { }     // on IOrganizer
}

// 3. Directional one-to-many: the workhorse.
public class EventsAtVenue : OneToMany<IVenue, IEvent> {
    public class Venue  : One { }     // on IEvent: its one venue
    public class Events : Many { }    // on IVenue: its many events
}

// 4. Symmetric many-to-many: friends.
public class Friends : ManyMany<IAttendee> {
    public class Peers : Many { }
}

// 5. Directional many-to-many: events and their attendees.
public class Attendance : ManyToMany<IEvent, IAttendee> {
    public class Events    : ManyFrom { }   // on IAttendee
    public class Attendees : ManyTo { }     // on IEvent
}
```

| Base class | Symmetry | Cardinality | Nested classes |
|---|---|---|---|
| `OneOne<T>` | symmetric | 1↔1, same type | `One` |
| `OneToOne<TFrom, TTo>` | directional | 1↔1 | `OneFrom`, `OneTo` |
| `OneToMany<TOne, TMany>` | directional | 1↔N | `One`, `Many` |
| `ManyMany<T>` | symmetric | N↔N, same type | `Many` |
| `ManyToMany<TFrom, TTo>` | directional | N↔N | `ManyFrom`, `ManyTo` |

There is no zero-or-one and no separate many-to-one: use `OneToMany` from the other end. When the
edge itself carries data, such as a ticket price or a role, make the edge a node type with a
relation to each side.

### Using them on node types

Each nested class is a property type. Name the property whatever reads best:

```csharp
public interface IVenue {
    // ...
    EventsAtVenue.Events Events { get; }          // the venue's events
}

public interface IEvent {
    // ...
    EventsAtVenue.Venue  Venue     { get; }       // the event's venue
    Attendance.Attendees Attendees { get; }
}

public interface IAttendee {
    // ...
    Attendance.Events Attending { get; }
    Friends.Peers     Friends   { get; }
}
```

Declare only the ends you navigate. You never assign an end: relate nodes with `AddRelation`,
`SetRelation` and the other verbs in [§14](#14-relating-nodes). On a class, initialise each end with
`new()`.

### The "one" side API

A `One`, `OneFrom` or `OneTo` end is a `OneProperty<T>`:

```csharp
var ev = db.Get<IEvent>(id);

ev.Venue.IsSet();                        // is a node related?
ev.Venue.Count();                        // 0 or 1
var venue = ev.Venue.Get();              // throws when unset
if (ev.Venue.TryGet(out var v)) { … }
ev.Venue.Contains(someVenueId);
```

A `foreach` over a one end yields only what the query included
([§24](#24-eager-loading-include-and-preload)). Use `Get` or `TryGet` to load it. The first of
`IsSet`, `Count`, `Get`, `TryGet` and `Contains` reads the related node, unless the query included
it, and the end keeps it for the others.

### The "many" side API

A `Many`, `ManyFrom` or `ManyTo` end is a `ManyProperty<T>`:

```csharp
var venue = db.Get<IVenue>(id);

int n    = venue.Events.Count();         // from the relation index: loads no nodes
bool has = venue.Events.Contains(eventId);

foreach (var e in venue.Events) { … }    // loads lazily when nothing was included
var all = venue.Events.Get();            // IEnumerable<IEvent>

// a full query rooted at the relation, for anything more
var upcoming = venue.Events
                    .Query()
                    .Where(e => e.StartsUtc > DateTime.UtcNow)
                    .OrderBy(e => e.StartsUtc)
                    .Page(0, 20)
                    .Execute();
```

`Query()` returns an `IQueryOfNodes`, so everything in Part III applies to it; `Query(id)` and
`Query(ids)` start it narrowed to those nodes. `Contains` runs such a query, unless the nodes are
loaded. When you loop over the ends of many parents, `Include` them in the query instead
([§24](#24-eager-loading-include-and-preload)).

What an end holds is read once and kept with the node object: a `Count()` or `Get()` asked again
answers the same, even if relations changed since. Read the node again to see a change.

Relation ends, one and many alike, read through the store's context. On a store scoped to a user
([§29](#29-cultures-visibility-and-scoped-stores)), `Count()`, `Get()`, `foreach` and `Query()` see
only the related nodes that user may read. A read by id does not apply read access, so this is
where relations and references differ ([§8](#8-references--lightweight-pointers)).

### 9.1 Relation lists are ordered

A many end is a list, not a set: its order is stored, and you can change it. Use it for
hand-curated sequences, such as a running order, a menu or a gallery, instead of a `SortIndex`
property.

- **`AddRelation` appends at the bottom.**
- **Reads follow the stored order:** `foreach`, `Get()` and included ends all return it.
- **No duplicates.** Relating a pair that is already related throws, and so does removing a pair that
  is not related. Relating nodes of types the relation does not take throws too.
- **Each end has its own order.** In a many-to-many relation, the order of attendees on an event and
  the order of events on an attendee are separate.

A one end holds at most one node, so ordering applies to many ends only.

#### The `MoveRelation…` family

These methods change the order without adding or removing anything:

| Method | Moves |
|---|---|
| `MoveRelation(from, end, item, offset)` | `item` by `offset` places: negative toward the top, positive toward the bottom |
| `MoveRelationToTop(from, end, item)` | `item` to the top |
| `MoveRelationToBottom(from, end, item)` | `item` to the bottom |
| `MoveRelationBefore(from, end, item, anchor)` | `item` just before `anchor`, another node in the list |
| `MoveRelationAfter(from, end, item, anchor)` | `item` just after `anchor` |
| `SetRelationOrder(from, end, itemsInOrder)` | the whole list into the given order |

```csharp
db.MoveRelationToTop<IVenue>(venue, v => v.Events, headliner);
db.MoveRelation<IVenue>(venue, v => v.Events, ev, offset: -1);
db.MoveRelationBefore<IVenue>(venue, v => v.Events, ev, anchor: other);
db.SetRelationOrder<IVenue>(venue, v => v.Events, orderedEvents);

// relate and position in one transaction
db.CreateTransaction()
  .AddRelation<IVenue>(venue, v => v.Events, ev)
  .MoveRelationToTop<IVenue>(venue, v => v.Events, ev)
  .Execute();
```

- **Pass several items** and they move as a block that keeps its own order.
- **Positions are clamped.** Moving past the top or the bottom never throws. Moving a node that is
  not in the list does.
- **`SetRelationOrder` must list exactly the nodes related now.** It only reorders.
- **Never reorder by removing and adding again.** That is two writes, and the add lands at the bottom.

All of them are on `NodeStore` and on `Transaction`, where calls chain. Besides nodes and an
expression, they take `Guid` ids or a raw property id; `Transaction` also takes internal `int` ids.

### Relation options

```csharp
[Relation(
    Id = "9f4e2c11-77a3-4d5e-8b21-0c6f9a3e7d54",  // a stable id that survives renames
    DisallowCircularReferences = true,             // no cycles in a relation of a type to itself
    WriteAccess = NodeConstants.UserGroupAdminsString // who may link: here administrators alone
)]
public class VenueTree : OneToMany<IVenue, IVenue> {
    public class Parent   : One { }
    public class Children : Many { }
}
```

**`WriteAccess`** is the id of the user group it takes to link, unlink and reorder through the
relation. It comes besides the usual rule, edit access to one of the two nodes
([Who may write](#who-may-write)). Use it where a link gives something away, such as membership of a
group. Unset, the usual rule is all there is. It is set on the relation and not on its two ends, as a
link can be made from either. A database can name another group, or none, in the datamodel editor
([§3.1](#31-overriding-attributes)).

**`DisallowCircularReferences`** refuses a link that would make a node reach itself through the relation, such as a
page put below one of its own children.

**How many** links a node may have is set for a database, in the datamodel editor or in its files of model changes.
`MaxCountTo` is the most targets one source may be linked to, here the children of a venue, and `MaxCountFrom` the
most sources of one target. An end that holds one node holds one whatever is said. In a `ManyMany` relation, where the
two ends are alike, the lower of the two counts.

These three hold for links made from then on. Links that are there stay, also those a new limit would not take, so
nothing is lost when a limit is set. The datamodel editor does not activate a limit that existing links break: it says
how many nodes have too many, or how many links close a circle, and names some of them. A limit that comes with a
deployed file is not checked that way. It is then in force for new links alone.

`[Relation]` also takes `SourceTypes` and `TargetTypes`, but the generic parameters already say that.

`[RelationProperty]` on an end can put the related nodes into this node's text index, so a venue is
found by the names of its events, and makes the relation a facet:

```csharp
[RelationProperty(
    TextIndexRelatedName = true,          // index the related nodes' names (IName.Name)
    TextIndexRelatedContent = false,      // true indexes their text as well
    TextIndexRecursiveLevelLimit = 1,     // how far related content is followed
    Facet = true)]                        // facets are opt-in for relations
EventsAtVenue.Events Events { get; }
```

`Display`, `AllowInlineEditing` and `HideUpload` on `[RelationProperty]` say how an editing interface shows the
related nodes ([§10](#how-an-editor-shows-them-display)). `MaxCount` limits how many nodes a many end
holds ([§3](#validation-happens-on-write)).

### 9.2 Rules for what goes where

A relation says which types it links. A type can say more: which nodes one of its own belongs with, and which it is
linked to by itself. An application uses this to offer the right places for a new page, or to put it there without
asking.

`Rules` goes on the end of a relation, seen from the type. On an end the type inherits, use `[PropertyOverride]`:

```csharp
// an article goes in a news section, and has no pages below it
[PropertyOverride(nameof(IPage.Parent), Rules = "INewsSection")]
[PropertyOverride(nameof(IPage.Children), Rules = "none")]
public interface IArticle : IPage { }

// a news section holds articles alone: the same relation from its other end
[PropertyOverride(nameof(IPage.Children), Rules = "IArticle")]
public interface INewsSection : IPage { }
```

On a property of the type's own it is `[RelationProperty(Rules = "ICategory")]`.

| Text | The other node is |
|---|---|
| `INewsSection` | of the type, or of one inheriting it |
| `45443033-…-1125` | that node, by its id |
| `45443033-…-1125/*` | directly below that node |
| `45443033-…-1125/**` | anywhere below it, but not the node itself |
| `INewsSection/**` | anywhere below a node of the type |
| `INewsSection, IHomePage` | either |
| `INewsSection & 45443033-…-1125/**` | both |
| `none` | no node |
| `*` | any node, which frees a type from the rules it inherits |

A semicolon parts the statements. Two words begin one:

- **`default 45443033-…-1125`** links a new node there by itself. It limits nothing. `default none` takes an inherited
  or general default away.
- **`for 9f12…-3a01: INewsSection`** is for one site, a collection, by its id. Several are parted by commas, and a type of
  collection can be named. Where a site has rules of its own, the general ones do not count there. Limits and
  defaults are looked at each by themselves.

```
INewsSection; default 45443033-…-1125; for 9f12…-3a01: 7bf3…-4315/**
```

A few things to know:

- **A name is a type and a Guid is a node.** Give the full name where two types share a short one. A former name
  (`[FormerName]`) works.
- **"Below" follows the rule's own relation**, which then has to be one to many. For another relation, name the tree:
  `45443033-…-1125/** via FolderTree`.
- **The closest type wins.** A type has its own rules, else those of the closest type it inherits from. If two unrelated
  base types disagree, it gets what the declaring type says, and the database logs a warning.
- **The database links freely.** No write is refused because of a rule. Code, imports and seeding can put a node anywhere
  the relation allows, so code that depends on a rule has to check it.
- **A mistake in code stops the database from opening**, with every wrong rule named: a type that is not in the model, one the
  relation does not take, or two that no node can be both of. A mistake in a model change
  ([§3.1](#31-overriding-attributes)) is logged as a warning, and the rules in code are used.
- **Rules by type hold in every database. A rule that names a node** holds only where that node has the same id. Keep such a
  rule as a model change in the database it belongs to.

The relation answers with every rule of every type:

```csharp
Datamodel model = db.Datastore.Datamodel;
RelationModel tree = model.Relations[model.RelationIdByType[typeof(RTree)]];
RelationRules rules = tree.GetDefaultRelationsRules();

foreach (RelationRule rule in rules.Rules)
    Console.WriteLine(model.NodeTypes[rule.NodeTypeId].CodeName + ": " + rule);

// what counts for a new article in one site. An article is the target of the tree: its parent is the source
RelationRule[] inForce = rules.InForce(articleTypeId, thisIsTarget: true, siteId, siteTypeId);
```

A `RelationRule` has the text taken apart: `Others` is what the other node has to be, where one entry has to hold and
all of what is in it, and `IsDefault`, `Nothing` and `For` say the rest.

#### Setting rules in the admin UI

In the datamodel editor, open a type and one of its relation properties, its own or one it inherits. **Rules** says the
rules in words, and **Edit the rules…** opens them as a form:

- **What it may be linked to**: anything, nothing, or only what is chosen. **+ Type** adds a type, **+ Node** finds a node by
  name. Where there is a tree, each can also mean what is right below it, or anywhere below it.
- **What a new one is linked to by itself.**
- **Other rules for a site**, or for a type of site.
- **As text** has the same rules as text, to copy into code or paste from it. `&` is set there.

The rules are said in words as they are changed, and with the database open the editor shows what they come to: which nodes
fit now, and which are linked to something else today. Those stay as they are. It also says when a default is not one of the
places, or when a node is not in this database.

The rules are saved with the draft, like the rest of the model: in the type's source where that can be written, else as a
model change in the database. Rules that name a node can be kept with the database either way. A model change replaces everything
the code says for that type and end, also with *Anywhere*, and **Undo the change** goes back to it.

The relation's own form lists every rule that types have for it, marks those that are model changes, and edits them there.
**Set rules for … of** gives a type rules it does not have yet.

#### Where a node may go

What the rules come to among the nodes that are there is two questions to the store:

```csharp
// where may a new article go in this site?
RelationPlaces places = db.GetRelationPlaces<IArticle>(a => a.Parent, siteId, max: 20);
if (places.Free) { }              // no rule limits it
Guid[] byItself = places.Defaults; // where it goes without asking: a default that is there and takes it
Guid[] first = places.Places;     // at most 20
if (places.Next is { } next) places = db.GetRelationPlaces<IArticle>(a => a.Parent, siteId, max: 20, from: next);

// may this article be moved to one of these?
RelationFit[] fits = db.FitsRelationRules<IArticle>(a => a.Parent, pageIds, nodeId: article.Id);
bool mayGoInTheFirst = fits[0].Match == RelationMatch.Fits;
```

- **Both ends have a say.** A section that takes articles alone is no place for another page, whatever the rules of that page.
- **The answer is for the store's user**: nodes they read, and links they may make. `Refused` and `Full` count nodes the rules allow, but
  that the user may not use or that hold as many as they may.
- **`Match` says why not**: the rules of the node's own type (`OwnRules`) or of the other's (`OthersRules`), another site, a type the relation
  does not take or a node below itself (`NotTaken`), `Refused` or `Full`.
- **The site in a tree** is the closest one above the place. Leave `siteId` out to have every place judged by the rules of the site it is in.
- **A page can be short, or empty, with a next one.** Each call looks at a limited number of nodes, so it takes milliseconds in a tree of a
  million. Only `Next == null` says there are no more.
- **For a tree that opens a branch at a time**, ask about the rows of the branch with `leads: true`. `Leads` is false for a row with no place
  anywhere below it, so it can be left out. Where there are too many places to follow, it is true.

A rule moves nothing. The links that were made before it, or by code, are found a page at a time:

```csharp
for (int? from = 0; from != null;) {
    RelationsOutside page = db.GetRelationsOutsideRules<IArticle>(a => a.Parent, max: 100, from.Value);
    foreach (RelationLink link in page.Links)
        Console.WriteLine($"{link.Node} is in {link.Other}");
    from = page.Next;
}
```

It goes by the type's own rules, at its own end, for the type and those inheriting its rules.

To try rules before they are used, read them with `Datamodel.TryReadRules` and give them to any of the three:

```csharp
Datamodel model = db.Datastore.Datamodel;
if (model.TryReadRules(articleTypeId, parentPropertyId, "INewsSection", out var rules, out var problem))
    places = db.Datastore.GetRelationPlaces(articleTypeId, parentPropertyId, siteId, max: 20, rules: rules);
```

---

## 10. Choosing between relation, reference and embedded

This is the modelling choice you make most often.

| | **Embedded** | **Reference** | **Relation** |
|---|---|---|---|
| Identity | none: owned by the parent | the target is a node | both ends are nodes |
| Direction | n/a | one way | both ways, automatic |
| Reverse lookup | n/a | no | yes, indexed |
| Traversable (`Traverse`, `ShortestPath`) | no | no | yes |
| Filter by target | no | yes, with `Indexed = true` | yes, `WhereRelates` |
| Facets | no | yes, with `Indexed = true` | yes, with `Facet = true` |
| Order kept | yes | `References<T>`: yes | yes, per end, and reorderable ([§9.1](#91-relation-lists-are-ordered)) |
| Duplicates | yes | `References<T>`: yes | no: relating an existing pair throws |
| Reading it | comes with the parent | a read by id per target | from the relation index |
| Read access | the parent's | not applied: a read by id | applied: a user sees only what they may read |
| When the target is deleted | n/a | the id stays, stale | the edge goes with it |
| Cost of a change | rewrites the parent | rewrites the parent | an index update, no node rewrite |
| Lifetime | dies with the parent | independent | independent |

**Decision guide**

- The data means nothing outside its parent, and you never query it on its own: **embedded**.
- You need the same target more than once, and never the reverse lookup: **`References<T>`**. Order
  alone is no reason to choose it: relation lists are ordered too, and can be reordered.
- You point at one thing, cheaply, and never ask "what points at me?": **`Reference<T>`**.
- You need reverse navigation, traversal, relation filters or facets, or a hand-curated order:
  **relation**. When in doubt, choose a relation.
- Users with different read access see the related nodes: prefer a **relation**, whose ends apply
  read access. A reference loads its target whatever the user may read, so check access with a
  query before you show it.

Embedded data is the cheapest to read, as it comes with the parent, and the most expensive to keep
large: every change rewrites the whole parent, and the log keeps each version. Keep embedded lists
short. A relation costs an index entry per edge and changes without rewriting either node.

One more answer, for an embedded object that several parents show: keep it once, in a node of its
own, and let each parent's list hold a **mirror** of it
([§7](#mirrors-one-embedded-object-shown-in-many-lists)). It reads as embedded data, comes with the
parent, and is changed in one place.

In the running example:

- `IVenue.Hours` is embedded: opening hours mean nothing without their venue.
- `IEvent.Cover` is a `Reference<IMediaAsset>`: nobody asks an image which events use it.
- `IEvent.Sponsors` is a `References<IOrganizer>`: one organizer can appear twice, at different
  billing tiers. The duplicates rule out a relation.
- Event ↔ venue and event ↔ attendee are relations: both directions are read all the time, and a
  venue's events are ordered by hand.

### How an editor shows them: `Display`

`Display` says how an editing interface, such as the Relatude CMS, shows the nodes a property holds.
It goes on `[RelationProperty]`, `[ReferenceProperty]`, `[ReferencesProperty]`, `[EmbeddedProperty]`
and `[EmbeddedMapProperty]`:

```csharp
using Relatude.DB.Datamodels.Properties;   // DisplayMode

[RelationProperty(Display = DisplayMode.Table)]
EventsAtVenue.Events Events { get; }

[ReferencesProperty(Indexed = true, Display = DisplayMode.Cards)]
References<IOrganizer> Sponsors { get; }

[EmbeddedMapProperty(KeyProperty = nameof(OpeningHours.DayCode), Display = DisplayMode.Table)]
EmbeddedMap<string, OpeningHours> Hours { get; }
```

| Value | Shown as |
|---|---|
| `List` | a list of the nodes; the default for a relation, a reference and references |
| `Table` | rows with columns, paged |
| `Inline` | each node as its own form, opened in place; the default for an embedded property |
| `Cards` | a card for each node |
| `Thumbnail` | the type's icon and the node's first picture |
| `Pills` | a pill with each node's name |
| `Dropdown` | a drop-down to choose nodes from; not for embedded nodes |

Nodes of their own, those of a relation, reference or references property, are shown `Inline` only
when the property says `AllowInlineEditing = true`; without it they are edited in editors of their own,
and an editor does not offer `Inline`. Embedded nodes are the node's own values, so they can always be
shown inline, and they are when the property says nothing: `[EmbeddedProperty]` and
`[EmbeddedMapProperty]` have `Display = DisplayMode.Inline` unless given another, where the other
attributes have `List`. Say `Display = DisplayMode.List` for embedded nodes shown as a list.

```csharp
[ReferencesProperty(Display = DisplayMode.Inline, AllowInlineEditing = true)]
References<IArticle> Featured { get; }
```

`HideUpload = true`, on any of the four attributes, has an editing interface leave out its ways of putting
files into the field, where it would make a node of each file: a CMS's *Upload* and *From library*
buttons, and files dropped on the field. A field whose nodes are chosen, never made of files, says it:

```csharp
[RelationProperty(HideUpload = true)]
RTree.Parent Parent { get; }
```

The store ignores `Display`, `AllowInlineEditing` and `HideUpload`, so changing them rebuilds nothing. An application
reads them from the property's model (`RelationPropertyModel.Display`, `.AllowInlineEditing`, `.HideUpload` and the
like). The admin UI's datamodel editor can change them (*Display*, *Allow inline editing* and *Hide upload*); for a
type from compiled code, it is saved as a model change in the database
([§3.1](#31-overriding-attributes)).

---

## 11. The complete example model

Here is the whole running domain in one place. Parts II and III query this model.

Two details follow from [§4](#4-marker-properties). Organizers and venues inherit `IName`, so their
`Name` is the node's name ([Node names](#node-names-iname)). An event's `Title`, an attendee's
`FullName` and an asset's `FileName` are properties of their own, which
[§11.1](#111-the-same-model-with-facet-interfaces) makes one name. `Slug` is the node's address, so
it is read-only here: give a node its slug with `UpdateAddress`.

```csharp
using Relatude.DB.Common;
using Relatude.DB.Datamodels;
using Relatude.DB.Native.Models;
using Relatude.DB.Nodes;

namespace VenueApp.Relatude.Models;

public enum EventStatus { Draft = 0, Published = 1, SoldOut = 2, Cancelled = 3 }
public enum VenueKind   { Indoor = 0, Outdoor = 1, Hybrid = 2 }

// ── Node types ───────────────────────────────────

public interface IOrganizer : IName {
    Guid Id { get; set; }
    NodeMeta Meta { get; }

    [StringProperty(UniqueValues = true, IgnoreDuplicateEmptyValues = true)]   // unique, but may be empty
    string ContactEmail { get; set; }

    [AddressProperty]    string Slug { get; }
    [CreatedUtcProperty] DateTime CreatedUtc { get; }

    OrganizerEvents.Events Events { get; }
}

public interface IVenue : IName {
    Guid Id { get; set; }
    NodeMeta Meta { get; }

    [AddressProperty] string Slug { get; }

    [HtmlProperty(IndexedByWords = true, IndexedBySemantic = true)]
    string Description { get; set; }

    [GeoCoordinateProperty(Indexed = true)]
    GeoCoordinate Location { get; set; }

    [StringProperty(Indexed = true, MaxLength = 2)]
    string CountryCode { get; set; }

    [IntegerProperty(Indexed = true, MinValue = 0)]
    int Capacity { get; set; }

    [IntegerProperty(Indexed = true)]
    VenueKind Kind { get; set; }

    [BooleanProperty(Indexed = true)]
    bool IsAccessible { get; set; }

    [FileProperty]
    FileValue Photo { get; set; }

    [EmbeddedMapProperty(KeyProperty = nameof(OpeningHours.DayCode))]
    EmbeddedMap<string, OpeningHours> Hours { get; }

    VenueTree.Parent     Parent { get; }   // e.g. the complex a hall is in
    VenueTree.Children   Halls  { get; }
    EventsAtVenue.Events Events { get; }
}

public interface IEvent {
    Guid Id { get; set; }
    NodeMeta Meta { get; }

    [StringProperty(Indexed = true, IndexedByWords = true, IndexedBySemantic = true, PrefixSearch = true)]
    string Title { get; set; }

    [HtmlProperty(IndexedByWords = true, IndexedBySemantic = true)]
    string Description { get; set; }

    [DateTimeProperty(Indexed = true)]
    DateTime StartsUtc { get; set; }

    [TimeSpanProperty(Indexed = true, MaxValue = "1.00:00:00")]
    TimeSpan Duration { get; set; }

    [DecimalProperty(Indexed = true, MinValue = "0", DefaultValue = "0",
                     FacetRangePowerBase = 2.0, FacetRangeCount = 6)]
    decimal Price { get; set; }

    [IntegerProperty(Indexed = true)]
    EventStatus Status { get; set; }

    [StringArrayProperty(Indexed = true)]
    string[] Tags { get; set; }

    [ReferenceProperty(Indexed = true)]
    Reference<IMediaAsset> Cover { get; }

    [ReferencesProperty(Indexed = true)]
    References<IOrganizer> Sponsors { get; }

    EventsAtVenue.Venue  Venue     { get; }
    OrganizerEvents.Host Host      { get; }
    Attendance.Attendees Attendees { get; }
}

public interface IAttendee {
    Guid Id { get; set; }
    NodeMeta Meta { get; }

    [StringProperty(Indexed = true, IndexedByWords = true)]
    string FullName { get; set; }

    [StringProperty(Indexed = true, UniqueValues = true)]
    string Email { get; set; }

    [GeoCoordinateProperty(Indexed = true)]
    GeoCoordinate HomeLocation { get; set; }

    Attendance.Events Attending { get; }
    Friends.Peers     Friends   { get; }
}

public interface IMediaAsset {
    Guid Id { get; set; }
    NodeMeta Meta { get; }

    [StringProperty(Indexed = true)]
    string FileName { get; set; }

    [FileProperty]
    FileValue File { get; set; }
}

// ── Embedded types ───────────────────────────────

public class OpeningHours {
    public Guid Id { get; set; }
    public string DayCode { get; set; } = string.Empty;   // "mon" … "sun"
    public TimeSpan Opens { get; set; }
    public TimeSpan Closes { get; set; }
}

// ── Relations ────────────────────────────────────

public class EventsAtVenue : OneToMany<IVenue, IEvent> {
    public class Venue  : One { }
    public class Events : Many { }
}

public class OrganizerEvents : OneToMany<IOrganizer, IEvent> {
    public class Host   : One { }
    public class Events : Many { }
}

public class Attendance : ManyToMany<IEvent, IAttendee> {
    public class Attendees : ManyTo { }
    public class Events    : ManyFrom { }
}

public class Friends : ManyMany<IAttendee> {
    public class Peers : Many { }
}

[Relation(DisallowCircularReferences = true)]
public class VenueTree : OneToMany<IVenue, IVenue> {
    public class Parent   : One { }
    public class Children : Many { }
}
```

### 11.1 The same model with facet interfaces

The model above declares everything on each type, so each type reads on its own. In a real project
you would move the shared properties into facet interfaces, as in [§2](#2-your-first-node-type). Most
of the repetition goes, and queries across types get simple.

One change comes with it: the names (`Title`, `FullName`, `FileName`) become one name, `IName.Name`,
which `INamedNode` inherits. A shared name is worth it: it is what makes one search box, one list
sorted by name and one "recently changed" feed possible. The enums, `OpeningHours` and the relation
classes stay as above.

```csharp
// ── Facets ───────────────────────────────────────

public interface INamedNode : IName {
    Guid Id { get; set; }
    NodeMeta Meta { get; }

    [AddressProperty]    string Slug { get; }
    [CreatedUtcProperty] DateTime CreatedUtc { get; }
    [ChangedUtcProperty] DateTime ChangedUtc { get; }
}

public interface IDescribed {
    [HtmlProperty(IndexedByWords = true, IndexedBySemantic = true)]
    string Description { get; set; }
}

public interface ILocatable {
    [GeoCoordinateProperty(Indexed = true)]
    GeoCoordinate Location { get; set; }

    [StringProperty(Indexed = true, MaxLength = 2)]
    string CountryCode { get; set; }
}

public interface ITagged {
    [StringArrayProperty(Indexed = true)]
    string[] Tags { get; set; }
}

// ── Composed node types ──────────────────────────

public interface IVenue : INamedNode, IDescribed, ILocatable, ITagged {
    [IntegerProperty(Indexed = true, MinValue = 0)] int Capacity { get; set; }
    [IntegerProperty(Indexed = true)]               VenueKind Kind { get; set; }
    [BooleanProperty(Indexed = true)]               bool IsAccessible { get; set; }
    [FileProperty]                                  FileValue Photo { get; set; }

    [EmbeddedMapProperty(KeyProperty = nameof(OpeningHours.DayCode))]
    EmbeddedMap<string, OpeningHours> Hours { get; }

    VenueTree.Parent     Parent { get; }
    VenueTree.Children   Halls  { get; }
    EventsAtVenue.Events Events { get; }
}

public interface IEvent : INamedNode, IDescribed, ITagged {
    [DateTimeProperty(Indexed = true)]                          DateTime StartsUtc { get; set; }
    [TimeSpanProperty(Indexed = true, MaxValue = "1.00:00:00")] TimeSpan Duration { get; set; }
    [IntegerProperty(Indexed = true)]                           EventStatus Status { get; set; }

    [DecimalProperty(Indexed = true, MinValue = "0", DefaultValue = "0",
                     FacetRangePowerBase = 2.0, FacetRangeCount = 6)]
    decimal Price { get; set; }

    [ReferenceProperty(Indexed = true)]  Reference<IMediaAsset> Cover    { get; }
    [ReferencesProperty(Indexed = true)] References<IOrganizer> Sponsors { get; }

    EventsAtVenue.Venue  Venue     { get; }
    OrganizerEvents.Host Host      { get; }
    Attendance.Attendees Attendees { get; }
}

public interface IAttendee : INamedNode, ILocatable {
    [StringProperty(Indexed = true, UniqueValues = true)]
    string Email { get; set; }

    Attendance.Events Attending { get; }
    Friends.Peers     Friends   { get; }
}

public interface IOrganizer : INamedNode, IDescribed {
    [StringProperty(UniqueValues = true, IgnoreDuplicateEmptyValues = true)]
    string ContactEmail { get; set; }

    OrganizerEvents.Events Events { get; }
}

public interface IMediaAsset : INamedNode {
    [FileProperty] FileValue File { get; set; }
}
```

`Id`, `Meta`, `Slug` and the timestamps are now written once, in `INamedNode`, which brings `Name`
from `IName`, and every type inherits them. `Location` is written once and shared by venues and
attendees.

The payoff comes at query time:

```csharp
// one search box across venues, events, organizers and assets
db.Query<INamedNode>().WhereSearch("nordic jazz", semanticRatio: 0.5).Execute();

// one A to Z list across them
db.Query<INamedNode>().OrderBy(x => x.Name).Page(0, 50).Execute();

// one map query across venues and attendees
db.Query<ILocatable>().Where(x => x.Location.IsWithin(oslo, 5_000)).Execute();

// one tag cloud across venues and events
db.Query<ITagged>().Facets().AddValueFacet(x => x.Tags).Execute();

// one "recently changed" feed across everything
db.Query<INamedNode>().OrderByDescending(x => x.ChangedUtc).Page(0, 50).Execute();
```

Each of these is a single indexed query. Without the facet interfaces, each would be one query per
type, merged and sorted again in memory, and changed every time you add a type.

Mind the [two constraints](#two-constraints-to-design-around): because `IName` declares `Name`, no
other facet may declare a `Name`, and no composed type may declare it again.

---

## 12. Registering the model & the admin UI

### Server-hosted (the usual case)

```csharp
// Program.cs
using Relatude.DB.NodeServer;   // IRelatudeDB

var builder = WebApplication.CreateBuilder(args);
builder.AddRelatudeDB(options => {
    // file converters, folders and callbacks go here
});

var app = builder.Build();
app.MapGet("/", (IRelatudeDB relatude) => $"{relatude.AdminDB.Count()} nodes.");
app.UseRelatudeDB();   // starts the server and mounts the admin UI at /relatude.db
app.Run();
```

`AddRelatudeDB` and `UseRelatudeDB` are in the global namespace. `AddRelatudeDB` registers
`IRelatudeDB` and one `ServerOptions` instance; every call configures that same instance, so a library
that builds on Relatude.DB can call it too, before or after the host. `UseRelatudeDB` starts the
server and adds its middleware and endpoints. It blocks while the server starts; in async code call
`await app.UseRelatudeDBAsync()`. A second call on the same app does nothing. There is one server per
process, so a second app in the same process throws.

That is all a first run needs. With no settings file, the first start:

- writes `Relatude.Settings/relatude.db.json` below the content root, with one database called
  `MyDatabase` that opens at start, keeps its data in `Relatude.Data/` and has the bundled demo model
  as its datamodel ([relatude.db.json](#relatudedbjson) describes the file and how to point it at
  your own types);
- creates `Relatude.Data/` when that database first writes, and creates or empties
  `Relatude.Data.Temp/`;
- serves the admin UI at `/relatude.db`. A browser on the same machine gets in without logging in
  (`NoLoginRequiredForLocalhost`); from anywhere else nobody can, until you set up the admin login
  ([below](#121-every-setting-in-relatudedbjson)).

Inject `IRelatudeDB` wherever you need the database. Each store it hands out is named for who it reads
as:

| Member | Reads as |
|---|---|
| `relatude.AdminDB` | the master admin: no access checks, published content, no culture. For trusted code. |
| `relatude.AsUser(userId, cultureCode)` | that user: their read access applies |
| `relatude.AsAnonymous(cultureCode)` | a visitor who is not signed in |
| `relatude.IsOpen` | false while the database is still starting; the stores throw until it is open |

Each is a `NodeStore`, the type the rest of this manual works with, and `relatude.AdminDB` is the one
its examples call `db`. Code with no dependency injection reads the same store as
`RelatudeDBRuntime.AdminDB`. Never dispose a store you are handed: that closes the database.

```csharp
public class Sitemap(IRelatudeDB relatude) {
    public List<string> Urls() {
        var db = relatude.AsAnonymous();   // only what a visitor may read
        return db.Query<Page>().Execute().Select(p => db.GetUrl(p)).ToList();
    }
}
```

A test hands the same interface a store of its own: `new RelatudeDB(store)`.

The options are described in [Options and events in Program.cs](#options-and-events-in-programcs).

### relatude.db.json

Everything that is not code goes in `Relatude.Settings/relatude.db.json`: the databases, where they
keep their data, the index engines, file stores, AI providers, the admin login and where the
datamodel comes from. `relatude new` and `relatude init` write the file for you
([§31](#31-the-command-line-tool)). If it is missing or empty, the server writes one at start that
loads the bundled demo model. A store full of `Relatude.DB.Demo.Models` types means the file was never
set up: change the `DatamodelSources` entry to your own namespace, as in the example below. The
application's own models in a `…Relatude.Models` namespace are added whatever the file says
([Models by convention](#models-by-convention)).

`Relatude.Settings/` sits in the *root data folder*. That is the app's content root, unless
`ServerOptions.DefaultDataFolderPath` names another folder (a relative one is taken from the content
root). Relative paths in the file resolve against the root data folder, not against
`Relatude.Settings/`. The scratch folder `Relatude.Data.Temp/` does not move with it: it stays below
the content root unless `ServerOptions.DefaultTempFolderPath` names another.

```text
MyApp/                    the content root and the root data folder
├── Relatude.Settings/    the settings: part of the application, committed and deployed
│   └── relatude.db.json
├── Relatude.Data/        the database: log, indexes, files; never committed or deployed
└── Relatude.Data.Temp/   scratch space, emptied at every start
```

The server finds these folders whatever the case of their names, and renames none. An installation
whose folders are named `relatude.settings`, `relatude.data` and `relatude.data.temp` keeps them, on
Linux too, and needs no change. A relative path in the settings whose first folder is one of the three,
such as `"Path": "Relatude.Data"`, is found the same way.

`Relatude.Settings/` also holds the custom log definitions ([§32.1](#321-defining-a-log)) and the
project's model changes ([§3.1](#31-overriding-attributes)).
[§12.2](#122-what-goes-where-source-control-deployment-and-appsettings) shows the whole layout and
what to commit.

At every start, three more layers are merged over the file, in this order:

1. `relatude.db.overrides.json`, where the settings pages of the admin UI save their changes. They
   never write `relatude.db.json` itself
   ([Changes made in the admin UI](#changes-made-in-the-admin-ui-relatudedboverridesjson)).
2. The `RelatudeDB` configuration section: appsettings, environment variables and user secrets. This
   is where secrets such as `MasterPassword`, `TokenEncryptionSecret` and API keys belong
   ([Overriding settings from configuration](#overriding-settings-from-configuration)).
3. The settings callbacks in `Program.cs`, such as `OnServerSettingsInit`.

A typical file, with one database on local disk:

```jsonc
{
  "MasterUserName": "admin",                  // the password comes from configuration
  "DefaultStoreId": "8f6b…",                  // the database relatude.AdminDB returns
  "ContainerSettings": [
    {
      "Id": "8f6b…",
      "Name": "MyDatabase",
      "AutoOpen": true,
      "IOSettings": [                         // storage backends, referred to by Id
        { "Id": "1a2b…", "Name": "Local disk", "IOType": "LocalDisk", "Path": "Relatude.Data" }
      ],
      "IoDatabase": "1a2b…",                  // the transaction log: the source of truth
      "IoBackup": "1a2b…",
      "IoLog": "1a2b…",
      "FileStoreSettings": [                  // where uploaded files go
        { "Id": "c4d5…", "IoProviderId": "1a2b…", "StoreType": "MultiFile", "MultiFileFolderDepth": 2,
          "SameHashSameFile": true, "HashAlgorithm": "SHA256" }
      ],
      "DatamodelSources": [                   // where the node types come from
        { "Id": "7e1c…", "Name": "App", "Type": "CompiledTypes", "Namespace": "MyApp.Relatude.Models" }
      ],
      "LocalSettings": {                      // the engine: index engines, caches, backups…
        "EnableTextIndexByDefault": true,
        "DefaultFileStore": "c4d5…"
      }
    }
  ]
}
```

Objects refer to each other by `Id`. A database names its storage backends and file stores by Guid,
so the log, the index files and the file bytes can live in different places without repeating
connection details. Most other keys have a working default, so leave out what you do not change.

### 12.1 Every setting in relatude.db.json

The file is one JSON object, read into `RelatudeDBServerSettings`. Keys are case-insensitive, enums
are written as names (`"LocalDisk"`, `"Native"`), and `//` comments are allowed, though trailing
commas are not. The tables list every key by the object it sits on. The default is the value used
when the key is left out.

**When a change takes effect.** The server reads the file when the process starts, and again when the
server is restarted from the admin UI. It does not watch the file, so an edit while the app runs
waits for one of those. A change saved on the admin UI's settings pages takes effect in one of three
ways, and each page says which:

- *live*: read every time it is used, so the save is enough;
- *reopen*: read when the database opens, so close and open the database;
- *restart*: read when the process starts.

Server-level keys are live, except `DBAdminUIUrlPath`, `DBSettingsFilePath` and
`TokenEncryptionSecret`, which need a restart. On a database, `AutoOpen` and `WaitUntilOpen` need a
restart, `Name` and `Description` are live, and everything else takes a reopen, apart from the
`LocalSettings` keys each group below names as live.

#### Server level

| Key | Default | What it does |
|---|---|---|
| `DefaultStoreId` | – | The `Id` of the database `relatude.AdminDB` returns. Required. |
| `ContainerSettings` | – | The databases, one entry each. Each has its own datamodel, storage, indexes and files. |
| `Id` | new Guid | Identifies the server. Only matters when several servers share settings. |
| `Name`, `Description` | null | Labels shown in the admin UI. |
| `DBAdminUIUrlPath` | `/relatude.db` | The admin UI's path. Overrides the argument to `UseRelatudeDB()`. A change needs a restart of the process. |
| `InfoUrlPath` | `/-info/` | Where the server serves the bot check its pages carry, and takes their reports ([§35.5](#355-who-is-behind-a-request-ip-lookup)). |
| `DBSettingsFilePath` | null | The file name the settings pages show as the source of the settings. It does not change which file is read. |
| `ShowErrorsInBrowser` | `false` | Shows ASP.NET's error page, with the exception and where it was thrown, for any request in the application that fails, in every environment. Every visitor sees it, so turn it on only while finding a fault. Errors while the app starts need `ASPNETCORE_DETAILEDERRORS=true`. |
| `AutoRecovery` | `true` | When a database fails to open at start, or fails while open, restart that database a minute later, and the whole server a minute after that if it did not help. At most three such incidents a day in one process. Each attempt is written to the database's critical error log. Off leaves the database as it is until someone restarts it. |
| `AutoRecoveryRestartsProcess` | `false` | When restarting the server did not help either, stop the process a minute later so the host starts a new one. Turn it on only where the host does that (App Service, IIS, container platforms), never under a plain `dotnet run`. |
| `HandOverToNewerProcess` | `true` | A process that finds a database held by another process asks for it, and the process holding it flushes and closes it within a few seconds ([§12.2](#122-what-goes-where-source-control-deployment-and-appsettings), *On a server*). Off neither asks nor answers: the new process waits for the old one to stop. Live. |

Three `ServerOptions` properties tune recovery from code: `AutoRecoveryDelay` (one minute) between
steps, `AutoRecoveryIncidentsPerDay` (3), and `AutoRecoveryLockWait` (24 hours), how long the server
keeps trying to open a database again when all that is wrong is a file another process holds.

**The admin login.** These keys protect the admin UI. They have nothing to do with your application's
own users.

| Key | Default | What it does |
|---|---|---|
| `MasterUserName` | null | The one admin user. Write it in lowercase: the login lowercases what is typed before comparing. Null means no one can log in. |
| `MasterPassword` | null | The admin password, compared exactly. Keep it in the `RelatudeDB` configuration section, not in this file. |
| `TokenEncryptionSecret` | null | The key that encrypts the session cookie. Without it each process makes a random key, so every restart signs everyone out. Use a long random string, unique per installation. |
| `NoLoginRequiredForLocalhost` | `true` | A browser on the same machine gets into the admin UI without logging in. This is why it just works in development. |
| `AllowMasterLoginOutsideLocalhost` | `false` | Allow the master login, and its sessions, from other machines. Turn it on only over HTTPS, with credentials set. |
| `TokenCookieName` | `"RelatudeDBToken"` | The session cookie's name. Change it when two apps share a host name. |
| `TokenCookieMaxAgeInSec` | `864000` (10 days) | How long a "remember me" cookie lasts. Older tokens are rejected. |
| `TokenCookieSecure` | `true` | The cookie's `Secure` flag. |
| `TokenCookieSameSite` | `true` | `true` gives `SameSite=Strict`, `false` gives `None`. |
| `TokenLockedToIP` | `false` | Tie a session to the IP address that started it. Safer, but users are logged out when their address changes. |

A request counts as local only when it comes from a loopback address with no sign of a proxy: no
forwarding headers, and not hosted behind IIS, Azure App Service or Kubernetes. Behind a reverse proxy
nobody is local, so you need `MasterUserName`, `MasterPassword` and
`AllowMasterLoginOutsideLocalhost`, or *Sign in with Relatude Services* (below).

**Relatude Services.** The account an installation uses for hosted AI, imaging, files to text and
text messages, and for signing in to the admin UI ([§35](#35-relatude-services)). All of it is
optional: without `ApiKey`, nothing is charged and nothing is reported.

| Key | Default | What it does |
|---|---|---|
| `ApiKey` | null | An API key from the license's page at services.relatude.com. It is all an installation needs to use the hosted services, which charge each call to that license. A secret: keep it in configuration. |
| `LicenseKey` | null | The license's id. Not needed: it is looked up from `ApiKey`, whose license wins if the two disagree. |
| `AllowLicenseeAdminLogin` | `false` | Adds *Sign in with Relatude Services* to the login page, for anyone with access to the license. It works on localhost, and on the sign-in addresses listed on the license's Installations page. Turning it off ends those sessions at once. |
| `DisableHeartbeat` | `false` | Stop the installation reporting in ([Reporting in](#reporting-in)). Applies without a restart. Not on the settings pages. |
| `DoNotShareUsageCounts` | `false` | Keep the anonymous usage counts out of the report, which otherwise carries them every minute ([Sharing usage data](#sharing-usage-data)). Applies without a restart. |
| `ServicesServerUrl` | `https://services.relatude.com` | The license server. Change it only for a self-hosted or test server. |

#### Container level

| Key | Default | What it does |
|---|---|---|
| `Id` | – | The database's identity. `DefaultStoreId` points at it, and it stays when the name changes. |
| `Name`, `Description` | null | Labels. `Name` is what the admin UI shows and what the CLI's `--store` matches. |
| `ShortName` | null | Names the database's folder in the project's settings, `Relatude.Settings/<ShortName>/`. Letters, digits, `-` and `_`. See below. |
| `AutoOpen` | `false` | Open the database when the app starts. Turn it on for the database your code uses, or it stays closed until someone opens it in the admin UI. |
| `WaitUntilOpen` | `false` | Hold the app's start until the database is open. When off, the app starts at once and requests during the open get a 503 progress page. Turn it on when a failed open should fail the start. |
| `IOSettings` | – | The storage backends this database can use. See [below](#iosettings--a-storage-backend). |
| `IoDatabase` | – | The backend that holds the transaction log, the source of truth. Required. |
| `IoIndexes` | `IoDatabase` | Where the index engines write. Point it at a fast local disk when the log is on blob storage. |
| `IoBackup` | `IoDatabase` | Where backups are written. |
| `IoLog` | `IoDatabase` | Where the activity logs and the logs you define ([§32](#32-logs--recording-what-the-application-does)) are written. |
| `IoDatabaseSecondary` | null | A second log on other storage. With `LocalSettings.SecondaryBackupLog` it keeps the history that a log rewrite removes, which `FindOlderVersions` reads ([§16](#16-older-versions-of-a-node)). |
| `FileStoreSettings` | none | The file stores that hold `FileValue` bytes. See [below](#filestoresettings--where-file-bytes-live). |
| `DatamodelSources` | none | Where the node types come from. See [Three ways to register a datamodel](#three-ways-to-register-a-datamodel). |
| `AISettings` | null | The AI provider for embeddings and completions. Required for semantic search. See [below](#aisettings--embeddings-completions-and-the-vector-index). |
| `ImagingSettings`, `FileToTextSettings`, `TranslationSettings`, `VoiceSettings`, `IPLookupSettings` | null | The providers behind `db.Services.Imaging`, `FileToText`, `Translation`, `Voice` and `IPLookup`. Null means the hosted Relatude service, used with the installation's license ([§34](#34-ai-services)). |
| `SMSSettings` | null | The provider behind `db.Services.SMS` ([§35](#35-relatude-services)). Null means no SMS, and `db.Services.SMS` throws. |
| `EmailSettings` | null | The provider behind `db.Services.Email` ([§35](#35-relatude-services)). Null means no e-mail, and `db.Services.Email` throws. |
| `LocalSettings` | defaults | The engine settings. See [below](#localsettings--the-engine). |

**`ShortName`.** The project keeps each database's log definitions, GraphQL endpoints
([§33.2](#332-the-definition-file)) and model changes. With a short name they live in
`Relatude.Settings/<ShortName>/`; without one, directly in `Relatude.Settings/`. That is all you need
with one database. Short names must be unique, and only one database can go without one. Set it in
`relatude.db.json`, so that every installation reads the same folder.

#### `IOSettings` — a storage backend

```jsonc
{ "Id": "1a2b…", "Name": "Local disk", "IOType": "LocalDisk", "Path": "Relatude.Data" }
{ "Id": "9d8c…", "Name": "Azure",      "IOType": "AzureBlobStorage",
  "BlobConnectionString": "…", "BlobContainerName": "mydb", "LockBlob": true }
{ "Id": "5e6f…", "Name": "In memory",  "IOType": "Memory" }
```

| Key | Default | What it does |
|---|---|---|
| `Id` | – | What the `Io…` keys and `FileStoreSettings.IoProviderId` refer to. |
| `Name` | null | Label. |
| `IOType` | `Memory` | `LocalDisk`, `AzureBlobStorage`, or `Memory`, where nothing survives a restart (tests and demos). |
| `Path` | `"~"` | `LocalDisk` only. Relative to the root data folder, which `~` stands for. `Relatude.Data` is the usual value. |
| `BlobConnectionString` | null | `AzureBlobStorage` only. Required. |
| `BlobContainerName` | null | `AzureBlobStorage` only. Required. |
| `LockBlob` | `false` | Lock the container against other processes while this one writes it, with one lease on a blob named `_lock`. Reads take no lock. Use it wherever two instances can overlap, such as an overlapped recycle. |

A `LocalDisk` path must stay inside the root data folder, even an absolute one, or the server refuses
it. To keep the data somewhere else, move the root data folder with
`ServerOptions.DefaultDataFolderPath`, which moves `Relatude.Settings/` along with it. Several roles
can share one backend: inside it, the log, state, backups, logs and indexes each get their own
folder.

**The container lock.** With `LockBlob`, the first write a process makes to a container takes a lease
on a blob named `_lock` in it. The lease lasts 15 seconds and is renewed every 5 seconds until the
database closes, so no second instance can write the container meanwhile. A write that finds the renewals
running late, on a busy server, renews the lease itself before it goes ahead. Reading takes no lock: bytes
once written to a blob never change. Within one process, a file open for writing cannot be opened
again, and a file that is open cannot be deleted. A process that dies without letting go holds the
lock for at most 15 seconds. A write in another process waits up to 20 seconds for it, then fails
with a `FileLockedException`. A blob that holds a lease that never ends cannot be written. To release
it, open **Files** in the admin UI on that storage and press **Leases**. It lists the leased blobs and
breaks the leases this server does not hold itself. Break them only when no other instance uses the
storage.

#### `FileStoreSettings` — where file bytes live

A new database gets one `MultiFile` store that keeps one copy per content and hashes with SHA256, as
in the example above, and `LocalSettings.DefaultFileStore` names it.
`FileStoreSettings.CreateMultiFile(ioProviderId)` makes the same store in code.

| Key | Default | What it does |
|---|---|---|
| `Id` | – | What `[FileProperty(FileStorageProviderId = "…")]` and `LocalSettings.DefaultFileStore` refer to. |
| `IoProviderId` | – | The `IOSettings` entry that holds the bytes. It must exist, or the open fails. |
| `StoreType` | `SingleFile` | `MultiFile` writes one file per upload: use it when anything outside the engine reads the files. `SingleFile` packs all files into one append-only file, which means fewer file handles and is cheap on blob storage. |
| `MultiFileFolderDepth` | 2 | `MultiFile` only: levels of hashed subfolders, so that no folder grows too large. |
| `SameHashSameFile` | `false` in JSON | `MultiFile` only: keep one copy of each content. An upload with the same hash and length as a stored file points at that file instead of being stored again. Applies to new uploads. |
| `HashAlgorithm` | `MD5` in JSON | `MultiFile` only: `SHA256` or `MD5`. The hash stored in `FileValue.Hash`, which also decides whether two uploads are the same file. Use `SHA256` when untrusted users upload, as two different files with the same MD5 can be made on purpose. Applies to new uploads. |

A store written in JSON without `SameHashSameFile` and `HashAlgorithm` gets `false` and `MD5`. A
store made in code, by the CLI or by the admin UI gets `true` and `SHA256`, and writes both keys
out. So when you add a store by hand, write both keys. A `SingleFile` store ignores them.

When `DefaultFileStore` is not set, uploads go to an implicit store: `MultiFile` on `IoDatabase`, one
file per upload, MD5. Each file records the store it went into, and the implicit store's id is the
empty Guid. If you name a configured store as `DefaultFileStore` later, new uploads go there and the
earlier files are still read from the implicit store.

##### Moving files to another store

Changing `DefaultFileStore`, `SameHashSameFile` or `HashAlgorithm` affects new uploads only. To bring
the stored files along, use **Storage › File storage › Rewrite files…** in the admin UI. Choose the
store to write into and how it writes: the hash, and **Same hash, same file**. Those two are saved as
the store's own settings and apply to new uploads at once. They cannot be chosen for the implicit
store, for a `SingleFile` store, or where configuration or code sets them. The job runs in the
background while the database stays in use.

- It writes every file that belongs in the store, wherever the file is now: the files of the
  properties that upload into it, as the default store or by name. Revisions and embedded objects are
  included. Files of properties that upload elsewhere stay where they are, so a store nothing uploads
  into has nothing to rewrite: make it the default first.
- The target store writes each copy with its own hash, layout and sharing. A file that several values
  share is copied once. Name, image size, meta data and extracted text are kept, and nothing is
  indexed again.
- A file already in the store is rewritten only where the store would now write it differently: with
  another hash, or not yet kept by its hash. So after you change a store's hash or turn on **Same
  hash, same file**, a rewrite into the same store brings its existing files in line.
- A value that changes during the copy, a new upload for example, is left alone. A file that cannot
  be read is reported and its value is left as it was. Running the job again picks up whatever is
  left, including the rest of a cancelled run.
- The old copies stay where they are, because older versions in a node's history still point at
  them. **Storage › Missing and redundant files** removes them; after that, those older versions have
  no file. Tick *Include files in node history* there to have the files only older versions use
  counted apart from the files nothing uses at all, and to choose which of the two to delete. That
  check reads every log file, so it takes much longer.

From code:

```csharp
var local = (DataStoreLocal)db.Datastore;
var result = await local.RewriteFilesAsync(toStoreId,
    (step, percent) => Console.WriteLine($"{percent}% {step}"));
Console.WriteLine($"{result.ValuesRewritten} rewritten, {result.FailedCount} failed");
```

`RewriteFilesAsync(fromStoreId, toStoreId, …)` moves every file of one store into another, whatever
store its property uploads to. `Guid.Empty` names the implicit store. Both return a
`RewriteFilesResult` with the counts and the values that could not be rewritten.
`SetFileStoreWriteOptions(storeId, sameHashSameFile, hashAlgorithm)` changes how an open `MultiFile`
store writes new files; at the next open, the settings decide again.

#### `AISettings` — embeddings, completions and the vector index

`AISettings` gives a database an AI provider for embeddings, which semantic search uses, and for
completions. `TypeName` picks the provider. All of these are built into `Relatude.DB.Server`, so
there is nothing extra to install:

| `TypeName` | Provider |
|---|---|
| `AzureAI` (or empty) | Azure OpenAI. `ServiceUrl` is the resource endpoint, and the model keys hold deployment names. |
| `OpenAI` | OpenAI, or any OpenAI-compatible endpoint (Mistral, Groq, Ollama and the like) through `ServiceUrl`. |
| `Anthropic` | Claude, for completions. Anthropic has no embeddings API, so point `EmbeddingServiceUrl`, `EmbeddingApiKey` and `EmbeddingModel` at an OpenAI-compatible endpoint. |
| `RelatudeServices` | The hosted Relatude AI service. No vendor account: every call is charged to your Relatude license ([§35](#35-relatude-services)). |
| `Dummy` | Placeholder vectors: for tests, or to open a database whose real provider is unavailable. |
| anything else | The assembly-qualified name of your own `IAIProvider` ([§35.2](#352-a-provider-of-your-own)). |

```jsonc
"AISettings": {
  "TypeName": "AzureAI",
  "ServiceUrl": "https://my-resource.openai.azure.com",
  "ApiKey": "…",                                // better in configuration
  "EmbeddingModel": "text-embedding-3-small",
  "CompletionModel": "gpt-4o-mini"
}
```

With `RelatudeServices` on a server, leave `ApiKey` empty: calls are paid with the installation's own
API key. Its models are names the service publishes, and left empty the service picks its default.
The license needs a credit account with a balance for each kind of call: `ai_embeddings` for
embeddings and `ai_completion` for completions.

| Key | Default | What it does |
|---|---|---|
| `TypeName` | `AzureAI` | The provider, as above. |
| `Name` | null | Label. |
| `ServiceUrl` | per provider | The endpoint. Required for Azure. OpenAI defaults to `https://api.openai.com/v1`. |
| `ApiKey` | null | The vendor's key. Keep it in the `RelatudeDB` configuration section, not in this file. |
| `ApiVersion` | per provider | Overrides the `api-version` query parameter, for Azure OpenAI. |
| `EmbeddingModel` | – | The embedding model (on Azure, the deployment name). The database records which model made its vectors. Opened with another, it empties them and embeds every node again in the background, which costs what the first embedding did; meanwhile vector search finds the nodes embedded so far. |
| `EmbeddingServiceUrl`, `EmbeddingApiKey` | `ServiceUrl`, `ApiKey` | A separate endpoint for embeddings. Required for Anthropic. |
| `CompletionModel` | – | The completion model (on Azure, the deployment name). Anthropic and `RelatudeServices` have a default. |
| `CompletionModelsByKey` | null | Named alternatives for `GetCompletionAsync(prompt, modelKey)`, such as a cheap model and a strong one. |
| `MaxOutputTokens` | not sent (Anthropic: 4096) | The upper bound on a completion's length, a reasoning model's thinking included. An `AIChatRequest` can set its own ([§34.1](#341-text-embeddings-and-completions)). |
| `ModelDimensions` | the first vector's | The embedding length. Leave it empty: the model decides it, and an empty index takes the length of the first vector it gets. Set, a stored index of another length fails to open. While an index holds vectors, one of another length is replaced by a placeholder, with a warning in the log, so search quality drops without an error. Changing it counts as a change of model. |
| `DefaultSemanticRatio` | 0.5 | The `semanticRatio` of a query that names none. `0` is pure BM25, `1` pure vector search. |
| `DefaultMinimumSimilarity` | 0.34 | Vector hits below this similarity are dropped. |
| `MaxCharsInBatch` | 50 000 | Characters per embeddings request. |
| `MaxCountInBatch` | 500 | Texts per embeddings request. |
| `MaxCharsOfEach` | 20 000 | Longer texts are cut to this length before embedding. |
| `CacheType` | `Native` | Where embeddings are cached, so a reindex does not pay for them twice: `Native` (a local file), `Memory` or `None`. The cache is keyed by the text and the model, so a new model never gets the old one's vectors. |
| `FilePath` | the `IoIndexes` folder | The folder for the embedding cache. Relative to the root data folder. |

The vector index engine is not an AI setting. Choose it in `LocalSettings` with `VectorIndexes` and
`DefaultVectorIndex`, below. Semantic indexes exist only on a database with `AISettings`.

#### `LocalSettings` — the engine

Every key has a working default. The groups start with the ones you change most often.

**Indexing.** What is indexed, and by which engine. Without engines, every index is kept in memory and
loaded again at each open, which suits small databases only. A new `relatude.db.json` has a `Native`
value engine and a `Native` text engine, with the defaults pointing at them, and every type's text
indexed. This example also keeps the vectors on disk:

```jsonc
"LocalSettings": {
  "EnableTextIndexByDefault": true,
  "ValueIndexes":  [ { "Id": "4d1f…", "TypeName": "Native" } ],
  "TextIndexes":   [ { "Id": "9b2c…", "TypeName": "Native" } ],
  "VectorIndexes": [ { "Id": "e7a0…", "TypeName": "HNSW", "MaxMemoryUsageInMb": 512 } ],
  "DefaultValueIndex":  "4d1f…",
  "DefaultTextIndex":   "9b2c…",
  "DefaultVectorIndex": "e7a0…"
}
```

| Key | Default | What it does |
|---|---|---|
| `EnableTextIndexByDefault` | `false`, and `true` in a new `relatude.db.json` | Put every node type in the BM25 text index unless it opts out. When off, only types with `[Node(TextIndex = BoolValue.True)]` and properties with `IndexedByWords = true` are searchable. A change makes the indexes again from the log at the next open, and the nodes stored before their type was text indexed are then indexed in the background. |
| `EnableSemanticIndexByDefault` | `false` | The same for the vector index. Every node costs an embedding call, so prefer opting in per property. |
| `EnableInstantTextIndexingByDefault` | `false` | Index text inside the transaction instead of in the background, so a node is searchable as soon as the write returns. Writes get slower. |
| `CultureSensitiveTextIndex` | `false` | Keep a text index per culture, so a search in a culture finds the words of the version its readers see ([§29](#29-cultures-visibility-and-scoped-stores)). A change rebuilds the text indexes at the next open. |
| `EnableImageMetaAnalysisByDefault` | `false` | Send every uploaded picture to Image AI for a title, a description, keywords, a focus point and the things in it ([§6.1](#61-file-analysis)). One Image AI call per picture. |
| `EnableImageCropModeAnalysisByDefault` | `false` | Ask Image AI whether every uploaded picture is a graphic (`Fit`) or a photograph (`Fill`), and give a fitted one its edges' colour as its background ([§6.1](#61-file-analysis)). One Image AI call per picture. |
| `EnableFileTextIndexingByDefault` | `false` | Read the text of every uploaded document, and of pictures by OCR, with File to text, and put it in the node's search text ([§6.1](#61-file-analysis)). One File to text call per file. |
| `EnableVideoAndAudioFileTextIndexingByDefault` | `false` | Transcribe every uploaded recording and video the same way. A long recording is charged per part. |
| `ValueIndexes` | null | The engines that value indexes (`Indexed = true`) can run on: `{ "Id", "TypeName", "MaxMemoryUsageInMb" }`. `TypeName` is `Native` or the full type name of your own `IValueIndexEngine`. An engine is used only when a default names it. |
| `TextIndexes` | null | The same for the BM25 indexes: `Native` or the full type name of your own `ITextIndexEngine`. |
| `VectorIndexes` | null | The same for semantic indexes: `IVS` (clustered, cheap to build) or `HNSW` (a graph kept in memory, higher recall). Compared in the [vector index benchmarks](vector-matrix.html). |
| `DefaultValueIndex`, `DefaultTextIndex`, `DefaultVectorIndex` | empty Guid | The `Id` of the engine behind every index of that kind. The empty Guid is the memory index. A change rebuilds those indexes at the next open. |
| `MaxMemoryUsageInMb` (per engine) | 256 | What the engine may use for caches and buffers. A limit, not an allocation: `0` uses as little as possible. The `Native` value index engine spends up to a third of it on keeping the values it sorts, sums and counts ranges by in memory: from two bytes a node for each such property. |
| `PersistedValueIndexFolderPath` | the `IoIndexes` folder | Where the engines write, each in a subfolder named by its `Id`. |
| `StateStore` | `Memory` | Where the per-node state lives: ids, positions in the log, addresses and relations. `Memory` holds it in memory and saves it with the state snapshot. `Native` keeps it on disk, so memory use stays within the budget below however many nodes there are. A change rebuilds the state at the next open. |
| `StateStoreMaxMemoryUsageInMb` | 256 | The cache budget of the `Native` state store. |
| `MemoryMapIndexFiles` | `Auto` | Whether the `Native` value index engine and state store write large batches through a memory-mapped view of their file, which is faster. `Auto` maps on a local disk and not on a network share, such as the home folder of an Azure App Service: a file server can keep a mapped file held after its process is gone. `On` and `Off` decide it whatever the disk. |

The four file analysis switches are live and apply to files uploaded after the change. The rest of
this group takes a reopen. An engine list is checked when the database opens: an engine without an
`Id` or `TypeName`, an `Id` used twice across the three lists, or a default naming an engine its list
does not have fails the open with the setting named.

**Culture, access and files.**

| Key | Default | What it does |
|---|---|---|
| `DefaultCultureCode` | null | The culture used when a node or a query names none. Null means cultures are not in play. |
| `DefaultReadAccess` | `Everyone` | Who may read a node when neither the node nor its type sets read access: `Everyone`, `Member` or `Admins`. |
| `DefaultWriteAccess` | `Everyone` | Who may make, change, publish or delete a node when neither the node nor its type names an edit or publish group ([Who may write](#who-may-write)). Same values. |
| `DefaultFileStore` | null | The `FileStoreSettings` entry that file properties upload to when they name none. It must exist, or the open fails. Null means the implicit store. |
| `ImageDefaultFormat` | `Jpeg` | The format adaptive image variants resolve to: `Jpeg`, `WebP` or `Png`. Switching a site to WebP is this one key ([§18.1](#181-asset-urls-files-variants-and-deeplinks)). |
| `ImageDefaultQuality` | 85 | The quality used when a request names none. A change to this or `ImageDefaultFormat` makes new variants, under new URLs, as they are requested. |
| `UrlOptions` | flat URLs | The URL manager's settings ([§18](#18-urls-and-the-url-manager)). |
| `Passwords` | null | The keys and hash settings of password properties: `EncryptionKey`, `OldEncryptionKeys`, `Pepper`, `HashMemoryKiB` (19456), `HashIterations` (2), `HashParallelism` (1) ([Passwords](#passwords)). Without an `EncryptionKey`, no password can be kept encrypted. The keys are secrets: keep them in configuration. |

`ImageDefaultFormat` and `ImageDefaultQuality` are live; the rest of this group takes a reopen.

**Durability.** How soon writes reach the disk. The defaults can lose the last second of writes in a
crash, but never corrupt the database.

| Key | Default | What it does |
|---|---|---|
| `FlushDiskOnEveryTransactionByDefault` | `false` | Treat every write as if `flushToDisk: true` were passed: full durability per transaction, at about two fsyncs per commit. |
| `AutoFlushDiskInBackground` | `true` | Flush on a timer instead. |
| `AutoFlushDiskIntervalInSeconds` | 1 | The timer, and so the most a crash can lose. |
| `DelayAutoDiskFlushIfBusy` | `true` | Put off a timed flush while the store is busy, so a burst of writes is not interrupted. |
| `MaxDelayAutoDiskFlushIfBusyInSeconds` | 15 | The longest a flush is put off. |
| `ForceDiskFlushAfterActionCountLimit` | 10 000 | Flush anyway once this many actions are waiting. |
| `DeepFlushDisk` | `false` | Also flush the operating system's write cache. Slower, and only matters where that cache has no battery backup. |
| `BusyThresholdActivitiesLast10Sec` | 100 | How many writes in the last 10 seconds count as busy. |
| `BusyThresholdQueriesLast10Sec` | 1 000 | How many queries in the last 10 seconds count as busy. |
| `ThrowOnBadLogFile` | `false` | Fail the open when the log ends mid-record, as it does after a crash, instead of replaying up to the last good record. For tests, never for production. |
| `ThrowOnBadStateFile` | `false` | Fail the open on a corrupt state snapshot, instead of rebuilding the state from the log. |

`AutoFlushDiskInBackground`, `AutoFlushDiskIntervalInSeconds` and the two `ThrowOn…` keys take a
reopen; the rest of this group is live.

**State snapshots.** A snapshot lets the next open skip replaying the log from the start. All live.

| Key | Default | What it does |
|---|---|---|
| `AutoSaveIndexStates` | `true` | Write snapshots in the background. |
| `AutoSaveIndexStatesIntervalInMinutes` | 120 | At most this often. |
| `AutoSaveIndexStatesActionCountLowerLimit` | 50 000 | Skip the snapshot when fewer actions than this came since the last one: replaying them is cheaper. |
| `AutoSaveIndexStatesActionCountUpperLimit` | 200 000 | Write one when more actions than this came, whatever the interval. |

**Backups.** Off by default. The admin UI takes a backup with one click either way.

| Key | Default | What it does |
|---|---|---|
| `AutoBackUp` | `false` | Take backups on a schedule. |
| `NoHourlyBackUps`, `NoDailyBackUps`, `NoWeeklyBackUps`, `NoMonthlyBackUps`, `NoYearlyBackUps` | 10, 10, 4, 12, 10 | How many backups to keep: the first of each of the last N hours, days, weeks, months and years. So the backups thin out with age. |
| `TruncateBackups` | `false` | Write backups that hold the current state only. Much smaller, but without version history ([§16](#16-older-versions-of-a-node)). |
| `SecondaryBackupLog` | `false` | Also append every transaction to `IoDatabaseSecondary`. That log survives rewrites, so it keeps the full history for `FindOlderVersions`. |

With `AutoBackUp` on, a backup is taken every hour. The finest generation above 0 sets the pace: with
`NoHourlyBackUps` at 0 a backup is taken once a day, with `NoDailyBackUps` at 0 too, once a week, and
so on. With all five at 0 there are no automatic backups, and the existing ones are deleted unless
they are marked keep. All of this group is live except `SecondaryBackupLog`, which takes a reopen.

**Change history.** `History` is an object of its own. With it on, a background reader follows the
transaction log a few seconds behind and keeps a time index of it: which node changed, how, when and
by whom, never the values themselves. The index is kept in `indexes/history` on the `IoIndexes`
storage, and the admin UI's *Logs › History* page reads it. All live: turning it on starts building
the index from the log files there are, off stops the reader and leaves the index on disk.

```jsonc
"LocalSettings": {
  "History": { "Enabled": true, "TypesByDefault": true, "BuildSpeed": "Low" }
}
```

| Key | Default | What it does |
|---|---|---|
| `History.Enabled` | `false` | Record the change history. |
| `History.TypesByDefault` | `true` | Whether a type is in the history when neither its code (`[Node(History = …)]`), the types it inherits from nor a datamodel override says. |
| `History.BuildSpeed` | `Low` | How fast the index is built from the log files already there: `Low` (a quarter of one core), `Medium` (half a core) or `High` (one core). |

The history covers only the log files the database keeps, and with `SecondaryBackupLog` the secondary
log. A log file that is deleted, such as the old log after a rewrite with
`AutoTruncateDeleteOldFileOnSuccess` (below), takes its changes out of the history.

**Log truncation.** The transaction log grows until something rewrites it. All live.

| Key | Default | What it does |
|---|---|---|
| `AutoTruncate` | `false` | Rewrite the log to the current state on a schedule. Frees space, but discards version history. |
| `AutoTruncateIntervalInMinutes` | 240 | At most this often. |
| `AutoTruncateActionCountLowerLimit` | 100 000 | Due once this many actions can go: deletes and replacements of nodes and relations. |
| `AutoTruncateRedundantPercentageLimit` | 50 | Also due once this share of the log can go, whichever comes first. 0 turns this check off. |
| `AutoTruncateDeleteOldFileOnSuccess` | `false` | Delete the old log after a successful rewrite. When off, it stays until you delete it. |

**Caches.** Sizes in gigabytes. Both are upper limits, not reservations.

| Key | Default | What it does |
|---|---|---|
| `NodeCacheSizeGb` | 1 | Cached node data. The biggest lever on read speed for a database larger than memory. |
| `SetCacheSizeGb` | 1 | Cached result sets: the id sets behind `Where`, facet counts and relation lookups. They make a repeated faceted query fast. |
| `AutoPurgeCache` | `true` | Trim the caches in the background, not only under memory pressure. |
| `AutoPurgeCacheIntervalInMinutes` | 5 | How often. |
| `AutoPurgeCacheLowerSizeLimitInMb` | 1 | Leave caches smaller than this alone. |

The cache sizes take a reopen; the three `AutoPurgeCache…` keys are live.

**Background tasks and diagnostics.**

| Key | Default | What it does |
|---|---|---|
| `AutoDequeTasks` | `true` | Run the task queue: text indexing, embeddings, file conversion. When off, tasks are queued but nothing runs them. |
| `TaskQueueSpeed` | 90 | How eagerly background work starts, 0–100: the *Speed* slider on the Tasks page. Higher runs longer rounds with shorter pauses, and keeps going on a busier database. 0 does not stop the queues; `AutoDequeTasks` does. |
| `PersistedQueueStoreEngine` | `Native` | Where queued tasks are kept: `Native` or `Memory`. `Memory` loses them at a restart. |
| `TaskConcurrency` | null | How many batches of a task type may run at once: a list of `{ "Id", "TaskType", "MaxConcurrency" }`. Edited as *Batches at once* in the admin UI. |
| `Schedules` | null | Which job runs when. Edited on *Tasks › Scheduler* ([§36](#36-background-tasks-and-the-scheduler)). |
| `WriteSystemLogConsole` | `true` | Echo the system log to the console. |
| `LogRecording` | null | Which activity logs record after a restart. Written by *Save and remember changes* on the Activity page; a log that is not listed starts off. The logs you define keep their own switches ([§32](#32-logs--recording-what-the-application-does)). |
| `MinQueryDurationMsBeforeLogging` | 0 | Leave queries faster than this out of the query log. 0 logs every query. |
| `MaxQueryDurationInSeconds` | 0 | Stop a query still running after this long, with a `TimeoutException`. 0 means no limit. See [Heavy queries, and stopping one](#heavy-queries-and-stopping-one). |
| `WarnWhenQueryReadsNodesFromDisk` | 100 000 | Warn in the system log, at most once a minute, about a query that reads more nodes than this from the log file. 0 turns it off. |
| `DoNotCacheMapperFile` | `false` | Has no effect. |

Live in this group: `TaskQueueSpeed`, `TaskConcurrency` (read before each batch), `Schedules` (read
about once a second), `WriteSystemLogConsole`, `MaxQueryDurationInSeconds` and
`WarnWhenQueryReadsNodesFromDisk`. `LogRecording` and `MinQueryDurationMsBeforeLogging` are read when
the database opens; the Activity page changes both on the running database and saves them. The rest
takes a reopen.

### Overriding settings from configuration

Any setting in `relatude.db.json` can be overridden from ASP.NET configuration. At startup the server
reads the `RelatudeDB` section and merges it over the settings files (`relatude.db.json`, and the
admin UI's overrides file described [below](#changes-made-in-the-admin-ui-relatudedboverridesjson)).
The section can come from
`appsettings.json`, `appsettings.{Environment}.json`, environment variables, user secrets or any other
configuration source, and it has the same shape as `relatude.db.json`:

```jsonc
// appsettings.Development.json
{
  "RelatudeDB": {
    "MasterUserName": "admin",
    "ContainerSettings": [
      { "LocalSettings": { "AutoBackUp": false } }
    ]
  }
}
```

The same keys work as environment variables (`RelatudeDB__MasterPassword=…`) and as user
secrets (`dotnet user-secrets set RelatudeDB:TokenEncryptionSecret …`). That is where credentials
belong: user secrets in development, environment variables or a vault in production, never
`relatude.db.json`.

How the section is merged:

- Objects merge key by key, and scalars replace. Keys are case-insensitive, and values are converted
  to the setting's type (`"true"`, `"2.5"`, enum names).
- List elements are matched on `Id` when the section gives one, and on position otherwise. Elements
  that match nothing are added.
- The section can change and add, but it cannot remove an element or set a value to null.
- A key that matches no setting, a read-only setting, or a value that does not parse is skipped with
  a warning in the startup log. A typo never stops the start.
- The startup log lists every overridden key path, never the values. Overriding an `Id` or
  `DefaultStoreId` changes which object is meant, and logs a warning.

**Values from configuration never reach a file.** Before the admin UI saves, the server restores
every overridden key to its value from the files, so a secret from configuration is never saved. The
settings pages lock overridden keys.

The section is merged before `OnServerSettingsInit` runs, so every settings callback sees the merged
settings. `ServerOptions.ConfigurationSectionName` renames the section, and `null` turns it off.

#### The default database's storage, without its ids

`RelatudeDB:DefaultStore` moves the default database without naming any id from `relatude.db.json`. It
is for a host that runs an application it did not build, such as Relatude hosting:

```bash
RelatudeDB__DefaultStore__BlobConnectionString=BlobEndpoint=https://…blob.core.windows.net/;SharedAccessSignature=…
RelatudeDB__DefaultStore__BlobContainerName=app-site
RelatudeDB__DefaultStore__IndexFolderPath=/tmp/relatude
```

- With the two blob keys, every storage provider the default database uses (database, indexes,
  backup, log, file stores) becomes that blob container, with the container lock on. A provider another database
  shares moves with it. A secondary log is turned off, as in the same container it would write the
  primary log's blobs. A database without a storage provider gets one. One blob key without the other
  is warned about and ignored.
- `IndexFolderPath` is the default database's `LocalSettings.PersistedValueIndexFolderPath`. On Azure
  App Service for Linux, give a folder outside `/home`: the old and new container share `/home` during
  a restart, and must not open the same index files.
- Both become ordinary overrides: never saved, locked in the admin UI, and followed when the overrides
  file is looked for, which is then in the container. A key of the section's own still overrides them.

### Changes made in the admin UI: relatude.db.overrides.json

The settings pages of the admin UI never write `relatude.db.json`. That file describes the
application: you write it, keep it in source control and deploy it with the code. What an
administrator changes belongs to the installation. So a save from the settings pages writes only the
difference from `relatude.db.json`, into `relatude.db.overrides.json`:

```jsonc
// Relatude.Data/overrides/relatude.db.overrides.json
{
  "Name": "Production",
  "ContainerSettings": [
    {
      "Id": "6f1d2c3b-2222-4a5b-9c8d-000000000002",
      "LocalSettings": { "NodeCacheSizeGb": 2.5 },          // a changed value
      "IOSettings": [                                       // an element added here
        { "Id": "a30d711e-…", "$added": true, "Name": "Second disk", "IOType": "LocalDisk", "Path": "second" }
      ],
      "DatamodelSources": [                                 // an element removed here
        { "Id": "6f1d2c3b-4444-…", "$removed": true }
      ]
    }
  ]
}
```

The file has the shape of `relatude.db.json` and holds only the keys that changed. List elements are
matched on their `Id`: a changed element holds its `Id` and the changed fields, an added one is
written whole with `"$added": true`, and a removed one is its `Id` with `"$removed": true`.

**Which value wins.** At every start and soft restart, the settings are built in four layers. Each is
merged over the one before, so a later layer wins:

| Layer | Where | Written by | Tag on the settings pages |
|---|---|---|---|
| 1 | `relatude.db.json` | you, or `relatude init` | *project* |
| 2 | `relatude.db.overrides.json` | the settings pages of the admin UI | *changed here* |
| 3 | the `RelatudeDB` configuration section | appsettings, environment variables, user secrets | *locked by appsettings* |
| 4 | `OnServerSettingsInit`, `OnContainerSettingsInit`, `OnStoreSettingsInit` | your code | *locked by code* |

A setting none of them gives keeps its default, with the tag *built in*. Click a tag to see what every
layer says for that setting and which files they are in, also for a locked one. One value followed
through:

1. `relatude.db.json` gives the database `"NodeCacheSizeGb": 1`.
2. An administrator sets 2.5 on the settings page. The overrides file now holds 2.5.
3. `appsettings.Production.json` gives 4 in the `RelatudeDB` section. On a Production server the
   value in force is 4, and the field is locked.
4. `OnStoreSettingsInit` sets 8. The value in force is 8 everywhere, and the field is locked.

A save takes layers 3 and 4 off before it works out the difference from layer 1. So the overrides
file still holds 2.5, and neither a secret from configuration nor a value your code sets ever lands
in either file.

Unknown keys and values that do not fit are skipped with a warning. A file that is not valid JSON
stops the start, because the next save would overwrite it. If its storage cannot be reached at
startup, the server starts without it, and the settings pages refuse to save until a restart can
read it.

**Saving to the project.** While you develop, `Relatude.Settings/` is the folder in source control, and
a change you want every installation to have belongs there:

- **Save to project**, beside **Save**, saves what you changed on the page straight to the project.
- A plain **Save** keeps it on your computer, which is the place to try a value out. The message after
  it has **Save to project** too, and so does the tag of every setting changed here.

Some things stay on the installation unless you choose them one by one: memory budgets, folders and
other settings that fit one computer. A secret is never saved to the project this way. Put it in user
secrets ([below](#appsettings-environment-variables-and-secrets)).

**Changed here: 3**, at the top right of the page, counts what is set on this installation only. It
opens a list of it, beside what the project says. Choose entries, then:

- **Save to project** writes them into `relatude.db.json` and removes them from the overrides file.
  Values from configuration are never moved. The file is rewritten, so its comments are lost, and a
  secret chosen here is stored in plain text. You are asked first about both.
- **Download for the project** gives the changes as files to commit. On a deployed server it is the one
  to use, since the next deployment replaces the `relatude.db.json` there
  ([On a server](#on-a-server)).
- **Undo** puts back what the project says, and saves.

The same tags and button are on every page that saves on this installation: **Databases**,
**Activity**, the datamodel editor ([§3.1](#31-overriding-attributes)), **Logs**
([§32.1](#321-defining-a-log)), **API** ([§33.2](#332-the-definition-file)) and the **Scheduler**
([§36.3](#363-the-scheduler-page)).

**Where the file is.** It is kept with the default database (the one `DefaultStoreId` names), in an
`overrides/` folder in that database's storage: `Relatude.Data/overrides/relatude.db.overrides.json`
on local disk with the default settings, or a blob under `overrides/` on Azure Blob storage. So the
admin UI's changes go wherever the database's files go. If you move the default database's folder by
hand in `relatude.db.json`, move the overrides file with it.

`ServerOptions.SettingsOverridesFilePath` and `UseSettingsOverridesFile` keep the file elsewhere or
turn it off ([the options](#options-and-events-in-programcs)). The CLI finds the file the same way:
`relatude settings` shows where it is and how many settings it changes, and `--overrides <file>`
points elsewhere.

### Settings of your own: custom settings

An application usually has settings of its own: a shop's currency, a payment provider's key, the
address orders are mailed to. Register them with the server, and they get a tab in the admin UI
(beside **Server settings**, or beside each database's **Settings**) with the same editors, tags and
layers as the built-in settings. Code reads them with `db.Settings.Get<T>()`.

A set of settings is a plain class and a definition that implements `ICustomSettingsDefinition<T>`.
The class must be public, have a parameterless constructor and serialize with System.Text.Json.

```csharp
using Relatude.DB.NodeServer.Settings;   // the definition, group and setting classes

public class WebshopSettings {
    public string Currency { get; set; } = "NOK";              // class defaults are the bottom layer
    public decimal FreeShippingAbove { get; set; } = 500;
    public string? PaymentApiKey { get; set; }
    public ShippingZone[] Zones { get; set; } = [];
}
public class ShippingZone {
    public Guid Id { get; set; }                                // list elements need a Guid Id
    public string Name { get; set; } = "";
    public decimal Price { get; set; }
}

public class WebshopSettingsDefinition : ICustomSettingsDefinition<WebshopSettings> {
    public string FileKey => "webshop";                         // names its files and config section
    public string Title => "Webshop";                           // the tab
    public CustomSettingsScope Scope => CustomSettingsScope.Database; // or Server: one set for the server
    public string? Description => "How the shop on this database sells.";
    public string Icon => "shop";
    public SettingGroupDefinition[] Groups => [
        new() { Id = "prices", Title = "Prices", Settings = [
            new() { Path = "Currency", Label = "Currency", Applies = SettingApplies.Live, Help = "The ISO code prices are shown in." },
            new() { Path = "FreeShippingAbove", Label = "Free shipping above", Applies = SettingApplies.Live, Help = "Orders above this ship free." },
            new() { Path = "PaymentApiKey", Label = "Payment API key", Secret = true, Applies = SettingApplies.Live, Help = "Keep it in configuration." },
        ] },
        new() { Id = "zones", Title = "Shipping zones", List = new() {
            Path = "Zones", ItemName = "zone", LabelField = "Name", EmptyHelp = "No zones.",
            Fields = [ new() { Path = "Name", Label = "Name", Help = "" }, new() { Path = "Price", Label = "Price", Help = "" } ],
        } },
    ];
    // optional: the code layer, run at every start; what it sets is locked on the tab and never saved
    public void OnInit(WebshopSettings settings, NodeStoreContainerSettingsBase? database) { }
}
```

```csharp
builder.AddRelatudeDB(options => {
    options.AddCustomSettings(new WebshopSettingsDefinition());
});
// a library registers the definition as a service instead:
// builder.Services.AddSingleton<ICustomSettingsDefinition, WebshopSettingsDefinition>();

var shop = db.Settings.Get<WebshopSettings>();   // this database's set, or the server's for a Server set
if (db.Settings.TryGet<WebshopSettings>(out var maybe)) { }   // false when no such set is registered

// with no store at hand: the default database's set, or another database's by its id
var fromRuntime = RelatudeDBRuntime.Server.CustomSettings.Get<WebshopSettings>();
var other = RelatudeDBRuntime.Server.CustomSettings.Get<WebshopSettings>(catalogStoreId);
```

`Get<T>()` throws when no set of type `T` is registered. `TryGet<T>()` answers false then, for code
that runs with or without the set, such as a library's. Both throw when a set is registered but one of
its files cannot be read.

`Groups` uses the same `SettingGroupDefinition` and `SettingDefinition` classes as the built-in
settings pages:

- `Path` is the property path into your class (`"Shipping.FreeAbove"` for a nested object). The
  editor, an enum's choices and the default are read from the property.
- `Secret`, `ReadOnly`, `Unit`, `Placeholder`, `VisibleWhen`, `HiddenWhen`, `Suggestions`,
  `Editor = SettingEditor.Color` and list groups work as they do on the built-in pages.
- `Applies` defaults to `Reopen`. Set `Live` for a value your code reads each time it uses it.
- `StaysHere` names what usually differs between installations, by path: `["Folder", "Keys"]`. It is
  then left out when changes are saved to the project together.
- Leave `Groups` out, and the tab shows every property in one group, labelled from `[DisplayName]`
  and `[Description]`. `[PasswordPropertyText(true)]` marks a secret.

The layers, each merged over the one before at every start and soft restart:

| Layer | Server set | Set per database |
|---|---|---|
| defaults | `new T()` | `new T()` |
| The project | `Relatude.Settings/{FileKey}.json` | `Relatude.Settings/{short name}/{FileKey}.json`; `Relatude.Settings/{FileKey}.json` without a short name |
| Changed here | `overrides/{FileKey}.overrides.json`, beside `relatude.db.overrides.json` | `overrides/{FileKey}.overrides.json` in the database's storage |
| appsettings | `RelatudeDB:CustomSettings:{FileKey}` | that for every database, then `RelatudeDB:CustomSettings:Databases:{short name or id}:{FileKey}` |
| code | `OnInit` | `OnInit`, told which database |

The project's file needs only what differs from the class defaults, and it may have comments. The tab
saves and goes to the project as the settings pages do ([above](#changes-made-in-the-admin-ui-relatudedboverridesjson)).
The project's file is then rewritten whole, so its comments are lost. Values from configuration and code are never saved, so a key in user
secrets stays out of every file:

```bash
dotnet user-secrets set "RelatudeDB:CustomSettings:webshop:PaymentApiKey" "sk_live_…"
```

`Get<T>()` returns the settings object in force. A save from the tab replaces that object rather than
changing it. So call `Get<T>()` each time you need the values (it is a cheap lookup), and treat the
result as read only.

Mistakes show early:

- A wrong definition stops the start with a message saying what is wrong: a file key that cannot
  name a file (letters, digits, `-` and `_`, at most 64 characters; `datamodel` and `Databases` are
  taken), two sets with the same key or class, a settings class with no public parameterless
  constructor, a `Path` that names no property, a list whose elements have no `Guid Id`, or a group
  with no `Id` or the same `Id` twice.
- A file that is not valid JSON, the project's or this installation's, makes `Get<T>()` throw, naming
  the file. It does not fall back to the defaults.

### 12.2 What goes where: source control, deployment and appsettings

An application on Relatude.DB is configured from four places: the **code**, the **settings files**
of the project in `Relatude.Settings/`, the **configuration** of each environment
(`appsettings*.json`, environment variables, secrets), and the **data folder** of each installation,
with what was changed there. Three rules decide what goes where:

- What describes the application is committed to source control and deployed with the code.
- What an installation changed or recorded stays with that installation. It is never committed, and
  a deployment neither carries it nor overwrites it.
- What differs between environments comes from configuration, and so does every secret.

**In short:** commit `Relatude.Settings/`. Never commit `Relatude.Data/` or `Relatude.Data.Temp/`,
and exclude both from the project file so that a publish does not deploy them either
([Publishing](#publishing)).

**The folders.** With the default `ServerOptions`, a project looks like this. The content root is the
project folder while you develop, and the folder the application is deployed to on a server.

```text
MyApp/                                 content root and root data folder
├── Program.cs, Relatude.Models/, …    the code                              committed
├── appsettings.json                   configuration for every environment   committed, no secrets
├── appsettings.Development.json       what Development changes              committed
├── appsettings.Production.json        what Production changes               committed, no secrets
├── Relatude.Settings/                 the project: what the application says committed, deployed
│   ├── relatude.db.json               databases, storage, index engines, model sources
│   ├── <FileKey>.json                 custom settings
│   ├── datamodel.json                 model changes (§3.1)
│   ├── logs/                          log definitions, one <key>.json per log (§32.1)
│   ├── graphql/                       GraphQL endpoints, one <name>.json each (§33.2)
│   └── <ShortName>/                   the same, per database with a short name
├── Relatude.Data/                     this installation                     never committed or deployed
│   ├── data/ state/ backup/ logs/ …   transaction log, state, backups, log entries, indexes, files
│   ├── overrides/                     what was changed here in the admin UI
│   │   ├── relatude.db.overrides.json   settings (default database only)
│   │   ├── <FileKey>.overrides.json     custom settings
│   │   ├── datamodel.overrides.json     model changes
│   │   └── logs/  graphql/              log definitions and endpoints added, changed or removed here
│   ├── datamodels/                    the model editor's draft and model history
│   ├── modelsources/                  model files of RuntimeTypes sources without a Filepath
│   └── installation/                  this installation's id
└── Relatude.Data.Temp/                scratch, emptied at every start       never committed or deployed
```

Other databases keep the folders from `data/` to `datamodels/` in their own storage.
`Relatude.Settings/` sits in the root data folder, so `ServerOptions.DefaultDataFolderPath` moves it
too. A database's files in the project are found by its short name, so set each database's `ShortName` in
`relatude.db.json`, where every installation reads it ([§12.1](#121-every-setting-in-relatudedbjson)).

At every start, what was changed here is merged over the project's files. Logs and GraphQL endpoints
are replaced whole: a definition changed here replaces the project's with the same key, and one removed
here is gone on that installation only.

#### While you develop

`dotnet run` and Visual Studio start the application with the project folder as its content root. So
the `Relatude.Settings/` the application reads is the folder in source control, and what the admin UI
writes into it is ready to commit:

- **Settings** changed on the settings pages go to the overrides file in `Relatude.Data/`, outside
  source control. That is the place to try a value out. To keep a change, choose **Save to project**,
  and commit the file.
- **Model changes** in the model editor are written into the model source where it can be written:
  the model files of a `RuntimeTypes` source, or the generated C# files of a `CompiledTypes` source
  (rebuild and restart to see them). Otherwise they are kept in `Relatude.Data/` when the
  model is activated, and **Save to project** takes them to `Relatude.Settings/…/datamodel.json`. Commit
  that.
- **Log definitions** and **GraphQL endpoints** made in the admin UI go to
  `Relatude.Data/overrides/`. **Save to project** on the Logs and API pages takes them to
  `Relatude.Settings/…/logs/` and `…/graphql/`. Commit those.
- **A `RuntimeTypes` source without a `Filepath`** keeps its model files in
  `Relatude.Data/modelsources/`, inside the data folder. For a model that belongs to the application,
  give the source a `Filepath` in the project, such as `"Models/Json"`, and commit that folder.

The `.gitignore` needs only two entries for Relatude. `Relatude.Settings/` is committed:

```text
Relatude.Data/
Relatude.Data.Temp/
```

Git tells the case of letters apart on Linux, so an installation whose folders are named
`relatude.data` and `relatude.data.temp` lists those names too.

A complete [`.gitignore`](https://github.com/Relatude/Relatude.DB/blob/main/docs/.gitignore) for a
typical project, with build output, client builds and secret files too, is in the documentation. Put
it in the root of the repository; its patterns match at any depth. The project types of
`relatude new` come with their own. A `.gitignore` does not stop a publish from copying the data
folder ([below](#publishing)).

**Secrets do not go into `relatude.db.json`.** `relatude new` and `relatude init` write a random
`TokenEncryptionSecret` into the file, and the admin password when given `--password`, so you can log
in to a new project at once. Before you share the repository, move both into user secrets
([below](#appsettings-environment-variables-and-secrets)) and remove them from the file.

#### Publishing

The Web SDK copies every `.json` file in the project folder to the publish folder. That is how
`Relatude.Settings/` and the appsettings files reach a server, but it would also deploy your
machine's data folder over the server's. The `Relatude.DB.Server` package leaves `Relatude.Data/`
and `Relatude.Data.Temp/`, by either spelling, out of the build and the publish itself, in a project that references it directly or through
another package. A data folder elsewhere in the project needs the same in the project file, as the
project types of `relatude new` write it for the folders they use:

```xml
<PropertyGroup>
  <DefaultItemExcludes>$(DefaultItemExcludes);Relatude.Data\**;Relatude.Data.Temp\**</DefaultItemExcludes>
</PropertyGroup>
```

Check the publish folder before the first deployment: `Relatude.Settings/relatude.db.json` must be
there, and `Relatude.Data/` must not. A server that finds no settings file creates one that uses the
bundled demo model. So a database full of `Relatude.DB.Demo.Models` types means the deployment left
`Relatude.Settings/` behind.

#### On a server

**A deployment leaves the data alone.** It replaces the code, `Relatude.Settings/` and the appsettings
files, but nothing in the data folder, which is `Relatude.Data/` in the application's folder by
default. That works on a virtual machine, under IIS or on Azure App Service, as long as the deployment
never deletes files it did not put there: turn off *Remove additional files at destination*, and keep
`Relatude.Data/` out of an `rsync --delete`. Two other setups are common:

- **In a container**, mount a volume at `Relatude.Data/` below the content root, such as
  `/app/Relatude.Data` for an image whose application is in `/app`. The image carries the code and
  `Relatude.Settings/`, and the volume carries the installation.
- **On Azure Blob storage** (an `IOSettings` entry of type `AzureBlobStorage` for `IoDatabase`), the
  database and its `overrides/` live in the blob container, and the application's folder holds only
  what was deployed. Use this with deployment slots: a swap exchanges the slots' folders, so a
  database kept in the folder would change places with the code.

**One process at a time has a database.** A process locks the database's log before it opens anything
else, and lets go of it last, so whoever holds the log is the one process running the database. Hosts
that start a new process before they have stopped the old one, as Azure App Service does when it
recycles, make the two meet at the files:

- **The new process asks, and the old one hands over.** A process that finds the log held leaves a
  request beside it (`data/handover.request.txt`). The process holding the database looks for one every
  two seconds, flushes, closes the database and keeps it closed. The new process has it open a few
  seconds later. A process that has just taken a database over refuses such a request for two
  minutes, so two instances on the same files do not take it from each other in turn; that setup is
  not supported, and the critical error log says so when it sees it. `HandOverToNewerProcess` turns
  the whole exchange off. With deployment slots on the same storage, a slot that starts takes the
  database from the slot that is running, so start it when the swap is about to happen.
- **A held index file is built again.** With the log in hand, no running database can be using the
  `Native` value index file or state store file. One of them still held after three seconds, by a
  process that has stopped or by the file server on its behalf, is left where it is. The engine starts
  a new file beside it (`nativekv.2.db`, `state.2.db`) and fills it from the log, which makes that open
  slower and loses nothing. A later open deletes the file left behind.
- **Index files are not memory-mapped on a network share.** See `MemoryMapIndexFiles`.

Every open that met a held file is described in the critical error log: which file, who held it where
that can be told, how long the open waited, and what it did. Each process also notes when it opens a
database, is told to stop by the host and closes it, in `logs/process.journal.txt`; an entry about a
held file quotes the last lines other processes wrote there, which shows whether the process before
was told to stop and whether it closed.

On Azure App Service, the application setting `WEBSITE_DISABLE_OVERLAPPED_RECYCLING=1` makes the host
stop the old process before it starts the new one, so the two never meet.

**Admin UI changes stay with the installation.** Settings, model changes, log definitions and GraphQL
endpoints changed on a server are kept in its data folder. They survive every deployment, and the
project's files of each deployment still apply beneath them.

**To bring a change home, download it.** On a server the files in `Relatude.Settings/` are the deployed
copy, which the next deployment (or the next container) replaces. A change written there is lost with
it, and so is a model change activated in a `RuntimeTypes` source whose `Filepath` is in the
application's folder. So outside the Development environment the admin UI offers **Download for the
project** first. Writing into the deployed files is in the menu beside it, with a warning.

**Changed here**, in the menu under Server, lists everything this installation changed in the admin UI,
grouped by kind and database: settings, custom settings, model changes, log definitions, GraphQL
endpoints and the files of `RuntimeTypes` sources. Each entry shows what the project says and what is
used here. Outside development everything that belongs in the project is chosen from the start, and what
usually stays on an installation is marked. **Download for the project** gives a zip. It holds:

- each of the application's own files with the chosen changes in it, at its path in the project, such
  as `Relatude.Settings/relatude.db.json` or `Relatude.Settings/logs/requests.json`. A file is the
  installation's copy with the changes merged in, as **Save to project** would write it.
- `relatude-changes.md`, which says what each file holds, which files to delete by hand (a log or
  endpoint removed on the installation), and which files hold secrets.

Nothing on the server changes. Unzip the files over the project, review the diff, commit and deploy.

Entries set by the configuration section are listed but never exported. Secrets are not selected at
first: a secret chosen anyway is written into the file in plain text, so move it into configuration
before you commit. `relatude.db.json` is written without its comments. A `RuntimeTypes` source
without a `Filepath` keeps its files in `Relatude.Data/`, so give the source a `Filepath` in the
project first.

**Changes that the project now has are cleared at start.** When an installation starts on the new
files, it removes every change of its own that the project's files now say the same as. Settings and
custom settings are cleaned when they are read. Model changes, log definitions and endpoints are
cleaned when their database opens. A marker that removes a definition the project no longer has is removed too. Each removal is written to the log. An entry set by configuration is never
removed, and runtime types are never touched.

**A restored data folder brings its changes along.** Production's `Relatude.Data/` restored on a test
server brings production's changes of settings, model, log definitions and GraphQL endpoints with it.
Look through **Changed here** after such a restore.

#### appsettings, environment variables and secrets

The `RelatudeDB` configuration section ([above](#overriding-settings-from-configuration)) lets one
`relatude.db.json` serve every environment. ASP.NET reads configuration in this order, a later source
winning: `appsettings.json`, `appsettings.{Environment}.json`, user secrets (in Development only),
environment variables, the command line. The environment is `Production` unless
`ASPNETCORE_ENVIRONMENT` says otherwise; `dotnet run` and Visual Studio set `Development`.

A split that works:

| Where | What goes there |
|---|---|
| `relatude.db.json` | What every environment shares: the databases and their ids, storage backends without connection strings, file stores, index engines, model sources, engine defaults. |
| `appsettings.json` | Relatude values every environment shares that you prefer to keep with the rest of the configuration. Often nothing. |
| `appsettings.{Environment}.json` | What one environment does differently: cache sizes, backups, `AllowMasterLoginOutsideLocalhost`, another blob container. |
| User secrets | A developer machine's secrets: the admin password, `TokenEncryptionSecret`, API keys, a storage connection string. They live in your user profile, outside the project folder. |
| Environment variables, a vault | A server's secrets: App Service application settings, a container's environment, Key Vault references. |

```jsonc
// appsettings.Production.json: committed, no secrets
{
  "RelatudeDB": {
    "AllowMasterLoginOutsideLocalhost": true,
    "ContainerSettings": [
      { "Id": "8f6b…", "LocalSettings": { "NodeCacheSizeGb": 4, "AutoBackUp": true } }
    ]
  }
}
```

```bash
# a developer's machine ("init" adds a UserSecretsId to the project file the first time)
dotnet user-secrets init
dotnet user-secrets set "RelatudeDB:MasterPassword" "…"
dotnet user-secrets set "RelatudeDB:TokenEncryptionSecret" "…"
```

```text
# a server: environment variables, or application settings on Azure App Service
RelatudeDB__MasterPassword=…
RelatudeDB__TokenEncryptionSecret=…
RelatudeDB__ContainerSettings__0__Id=8f6b…
RelatudeDB__ContainerSettings__0__IOSettings__0__Id=9d8c…
RelatudeDB__ContainerSettings__0__IOSettings__0__BlobConnectionString=…
```

Environment variables separate the levels with `__`, where user secrets use `:`. The numbers are
positions in the configuration's own lists. Give each element's `Id` beside them, as above, and the
element is matched by id to the one in `relatude.db.json`, not by position. Then reordering the file
never sends a connection string to the wrong backend.

A few things to know:

- **An empty value is a value.** `"ApiKey": ""` in an appsettings file blanks the setting. Leave the
  key out instead; a `//` comment can say where the real value comes from.
- **Configuration cannot remove anything or set a value to null.** Which databases and storage
  backends exist belongs in `relatude.db.json`.
- **The command line tool reads the same files.** `relatude settings --environment Production` shows
  the settings a Production server would run with, from the appsettings files and the shell's
  environment variables, but not user secrets. It reports each secret as set or not set, never its
  value ([§31](#31-the-command-line-tool)).

### Options and events in Program.cs

`ServerOptions` holds what only code can say: file converters, folder paths, how settings are loaded,
and the lifecycle callbacks. It is the argument of `AddRelatudeDB`:

```csharp
builder.AddRelatudeDB(options => {
    options.FileConverters.Add(new SkiaImageConverter(1)); // optional: tried before the built-in converters
    options.DefaultDataFolderPath = "data";                // relative to the content root, or absolute

    // applied at every start, locked on the settings pages, never saved to a file
    options.OnServerSettingsInit = s => s.TokenCookieName = "MyToken";

    // the application's *.Relatude.Models types are added with no call; add others here
    options.OnDatamodelInit = (dm, database) => dm.AddNamespace<ITicket>();
    options.OnStoreInit = db => db.RegisterTransactionPlugin(new AuditPlugin());
    options.OnStoreOpenBackground = db => Seeder.SeedIfEmpty(db);
});
```

| Option | What it does |
|---|---|
| `FileConverters` | Your own file converters, tried before the built-in image and video converters. |
| `DefaultDataFolderPath` | The root data folder, relative to the content root or absolute. Default: the content root. `Relatude.Settings/` and `Relatude.Data/` are below it. |
| `DefaultTempFolderPath` | The scratch folder for uploads and conversions, emptied at every start. Default: `Relatude.Data.Temp` below the content root. |
| `SettingsLoader` | An `ISettingsLoader` that reads and writes the settings somewhere other than `relatude.db.json`. |
| `ConfigurationSectionName` | The configuration section merged over the settings. Default `RelatudeDB`; `null` turns it off. |
| `UseSettingsOverridesFile` | `false` makes the settings pages write `relatude.db.json` instead of the overrides file. Default `true`. |
| `SettingsOverridesFilePath` | Keeps `relatude.db.overrides.json` at this path on disk instead of with the default database. |
| `CustomSettings`, `AddCustomSettings(…)` | The sets of custom settings ([above](#settings-of-your-own-custom-settings)). |
| `CreateUrlManager` | Makes each database's URL manager ([§18](#18-urls-and-the-url-manager)). |
| `ModelsByConvention` | Adds the application's own types in `…Relatude.Models` namespaces to every datamodel ([Models by convention](#models-by-convention)). Default `true`. |

The callbacks run in this order. The two settings callbacks of a database run when the settings are
loaded: at start, at a soft restart, and for a database added in the admin UI. The ones after them run
once for each database, and again every time that database opens: at a soft restart, and after a model
change is activated in the admin UI.

| Callback | When | Use it for |
|---|---|---|
| `OnServerSettingsInit(settings)` | after the settings files and configuration are merged, before any database opens | server settings set by code, the database list |
| `OnContainerSettingsInit(database)` | per database, when the settings are loaded | storage providers, file stores, model sources |
| `OnStoreSettingsInit(localSettings, database)` | per database, when the settings are loaded | the engine settings (`LocalSettings`) |
| `OnDatamodelInit(datamodel, database)` | after the model sources and the models by convention are added, before the store is made | adding types from code |
| `OnStoreInit(store)` | the store is made but not open | transaction plugins, task runners |
| `OnStoreOpen(store)` | the store is open; requests wait for it | light work only |
| `OnStoreOpenBackground(store)` | the store is open, on a thread-pool thread | seeding, warm-up |
| `OnStoreClose(store)` | after the store has closed: host shutdown, soft restart, a model activated | releasing your own resources; the store can no longer be read |

Three things to know before you rely on them:

- **The server catches every exception in a callback.** It writes the exception to the server log and
  carries on. If a callback seems to do nothing, look there.
- **Seed in `OnStoreOpenBackground`.** `OnStoreOpen` holds up the open, and while a database is still
  opening at startup, every request outside the admin UI gets the startup progress page with status
  503.
- **Each callback is one property.** Assigning it a second time replaces the first. That is why a
  library must not set them (below).

**`AddRelatudeDB` can be called any number of times.** Every call configures the same
`ServerOptions` instance, so a library and the host can each call it, in any order. A second
`UseRelatudeDB` on the same application does nothing. There is one server per process, so a second
application throws.

#### A library hooks in with services, not callbacks

A library that sets a callback loses it the moment the host assigns its own, and the host never
knows:

```csharp
// in a library: chains onto the host's callback, if one is set yet
builder.AddRelatudeDB(o => {
    var before = o.OnStoreInit;
    o.OnStoreInit = db => { before?.Invoke(db); db.RegisterTransactionPlugin(new AuditPlugin()); };
});
// later, in the host's Program.cs: the library's plugin is gone
builder.AddRelatudeDB(o => o.OnStoreInit = db => db.RegisterTransactionPlugin(new OrderPlugin()));
```

So a library registers services instead (namespace `Relatude.DB.NodeServer`; `ICustomSettingsDefinition` is in `Relatude.DB.NodeServer.Settings`). The server reads them
from the application's services when it starts, and calls each one after the host's callback of the
same kind:

| Service | Called | Use it for |
|---|---|---|
| `IDatamodelInitializer.Initialize(datamodel, database)` | for every datamodel, right after `OnDatamodelInit` | the library's model types |
| `IStoreInitializer.Initialize(store)` | for every store before it opens, right after `OnStoreInit` | transaction plugins, task runners, jobs |
| `IStoreOpenHandler.OpenedAsync(store)` | for every store once open, on a background task, after `OnStoreOpen` | seeding, work that needs an open store |
| `IAdminUILink` (`Label`, `Url`, `Hint`, `Target`) | read each time the admin UI asks for it | a link at the foot of the admin UI's menu to an application beside the database |
| `ICustomSettingsDefinition` | when the server starts | a set of custom settings ([above](#settings-of-your-own-custom-settings)) |

```csharp
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Relatude.DB.Datamodels;
using Relatude.DB.Nodes;
using Relatude.DB.NodeServer;
using Relatude.DB.NodeServer.Settings;

public sealed class AuditInitializer : IStoreInitializer, IDatamodelInitializer, IStoreOpenHandler {
    public void Initialize(Datamodel datamodel, NodeStoreContainerSettingsBase database)
        => datamodel.AddNamespace<IAuditEntry>();
    public void Initialize(NodeStore store) => store.RegisterTransactionPlugin(new AuditPlugin());
    public Task OpenedAsync(NodeStore store) => AuditSeeder.SeedIfEmptyAsync(store);
}

public static class AuditExtensions {
    public static IServiceCollection AddAudit(this IServiceCollection services) {
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IDatamodelInitializer, AuditInitializer>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IStoreInitializer, AuditInitializer>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IStoreOpenHandler, AuditInitializer>());
        return services;
    }
}
```

`TryAddEnumerable` keeps a library that is added twice from running twice.

- **Open handlers run one after another**, in the order they were registered, so a handler can build
  on what an earlier one did. If one throws, the exception is logged and the next one still runs.
  They run beside `OnStoreOpenBackground`, not after it.
- **A datamodel initializer should only add types.** The admin UI also builds datamodels to check a
  draft model before it is saved, which runs the initializers on a datamodel no store will use.
- **An admin UI link** opens in a window of its own: the one `Target` names, so each click comes back
  to it, or a new window when `Target` is null. `Url` is a path on this site or an absolute address.

An application can also open the admin UI on a type or a property in the datamodel editor:
`/relatude.db/#datamodel?store=<database id>&type=<type id>&property=<property id>` (leave out
`property` for the type). The admin UI reads that from its address when it opens and whenever the hash
changes, so a window it is open in moves to the next place without loading again. It still asks for
its own sign-in.

### Three ways to register a datamodel

The application's own models are found by their namespace, with no code. Other model types are added
in code with `OnDatamodelInit`, or as datamodel sources in `relatude.db.json`. The three add up: the
server loads the sources first, then adds the models it finds by convention, then runs
`OnDatamodelInit` on the same `Datamodel`.

#### Models by convention

Keep the model in a folder named `Relatude.Models` in the project. Its default namespace is then
`MyApp.Relatude.Models`, and at every start the server adds every class and interface in it to every
database's datamodel:

```csharp
// Relatude.Models/IVenue.cs
using Relatude.DB.Nodes;

namespace VenueApp.Relatude.Models;

public interface IVenue : IName {
    [StringProperty(Indexed = true)]
    string City { get; set; }
}
```

A namespace counts when it has the parts `Relatude.Models` or `Models.Relatude` next to each other,
after at least one part of the application's own: `VenueApp.Relatude.Models`,
`VenueApp.Relatude.Models.Blocks` and `VenueApp.Models.Relatude` all do, `Relatude.Models` alone does
not. `DatamodelExtensions.IsModelNamespace(ns)` is the test.

- **Only models go there.** Every class and interface in such a namespace becomes a node type or a
  relation. Keep view models, form models and helpers in another namespace.
- **Only the application's own assembly is searched.** For a class library that holds models, call
  `dm.AddModelsByConvention(typeof(IVenue).Assembly)` in `OnDatamodelInit`.
- **`options.ModelsByConvention = false`** turns it off, for an application that registers everything
  itself.
- A datamodel source in `relatude.db.json` may name the same namespace too, as the one `relatude new`
  writes does. The admin UI lists the types under that source. They are part of the datamodel either
  way: a type added twice is added once.

**Good to know.** Inside an application whose namespace has a part named `Relatude`
(`VenueApp.Relatude.Models`), the word `Relatude` written in the application's own namespaces means
`VenueApp.Relatude`. A `using Relatude.DB.Nodes;` line at the top of a file, above its `namespace`
line, works as always, and so do `@using` lines in MVC views. A full name written in code needs
`global::`, as in `global::Relatude.DB.Nodes.NodeStore`, and so does a using that sits inside the
namespace, as in Razor Pages and Blazor components: `@using global::Relatude.DB.Web`. With
`ImplicitUsings` on, the `Relatude.DB.Server` package adds global usings for `Relatude.DB.Common`,
`Relatude.DB.Datamodels`, `Relatude.DB.Nodes`, `Relatude.DB.Web` and `Relatude.DB.Web.Models`, so most
files need no using for them. `<RelatudeGlobalUsings>false</RelatudeGlobalUsings>` in the project file
leaves them out.

**Moving models you have into `Relatude.Models`.** A type's id, and the ids of its properties, are
made from its full name unless an attribute pins them. A type moved to another namespace gets new ids,
and the database no longer finds its nodes. So pin each type to the id it has, then move it:

```csharp
[Node(Id = "3ad77060-788d-21b2-31c1-4305dcae3437")]   // the id the admin UI shows for the type
public interface IVenue : IName { … }

[Relation(Id = "9c41d0e2-5a7b-4f13-8e60-2b9d7c1a4f08")]
public class VenueEvents : OneToMany<IVenue, IEvent> { … }
```

The admin UI's datamodel page shows each type's and relation's id. Pin them all, start the
application once to check that every node is still there, then move the files.

#### Models in code

**In `Program.cs`**, for model types outside the convention's namespaces: a class library's, or
namespaces of other names. It is refactor-safe, and a mistake fails at compile time:

```csharp
options.OnDatamodelInit = (dm, database) => {
    dm.AddNamespace<ISystemUser>();  // the engine's own model: users, groups, cultures, IName
    dm.AddNamespace<ITicket>();      // every node and relation type in ITicket's namespace
    dm.Add<IInvoice>();              // one type, and the types it references (not embedded ones)
    dm.Add(typeof(IReceipt));
    dm.AddAssembly(typeof(ITicket).Assembly, "Ticketing.*.Models");   // a namespace pattern
    dm.AddModelsByConvention(typeof(ITicket).Assembly);   // a class library's *.Relatude.Models
};
```

- `AddNamespace<T>` adds the types in exactly `T`'s namespace, from `T`'s assembly, and the types
  they reference. It skips enums, static classes and anything marked `[Exclude]`.
- `Add<T>` also adds every type `T` references, unless you pass `includeAllReferencedModels: false`.
  It does not add the types `T` inherits.
- `AddAssembly` takes one namespace, or a pattern in which `*` stands for any run of characters.
- Every type a node type inherits must be in the datamodel, or the build fails. That includes
  `IName` ([Node names](#node-names-iname)): `dm.Add<IName>()` adds it alone, and
  `dm.AddNamespace<ISystemUser>()` the engine's whole model, `Relatude.DB.Native.Models`. A
  `relatude.db.json` made by `relatude new` or `relatude init` has a source for that namespace.

With more than one database, branch on the database the callback is given:

```csharp
options.OnDatamodelInit = (dm, database) => {
    if (database.Name == "Catalog") dm.AddNamespace<IProduct>();
    else dm.AddNamespace<IAuditEntry>();
};
```

#### Models in relatude.db.json

**In `relatude.db.json`**, when the model must change without a rebuild, or differs between
deployments of the same build. You can also edit the sources in the admin UI, on the database's
**Settings → Data model → Model sources**.

```jsonc
"DatamodelSources": [
  {
    "Id": "8a3f…",                     // required, unique among the sources
    "Name": "VenueApp",
    "Type": "CompiledTypes",
    "Reference": "VenueApp",           // the assembly; empty means the application itself
    "Namespace": "VenueApp.Relatude.Models.*"   // required: one namespace, or a pattern
  },
  {
    "Id": "ff05…",
    "Name": "Native",                  // the engine's own model, IName among it
    "Type": "CompiledTypes",
    "Reference": "Relatude.DB.NodeStore",
    "Namespace": "Relatude.DB.Native.Models"
  }
]
```

There are two kinds of source:

| `Type` | What it loads |
|---|---|
| `CompiledTypes` | Types compiled into the application: every type in `Namespace` in the assembly `Reference` names. |
| `RuntimeTypes` | Model files read from disk when the database opens: datamodel JSON, as the model editor writes it. The model can change without a rebuild. |

`Code` is reserved. It marks the types added from code, and configuring it as a source throws.

| Key | What it is |
|---|---|
| `Id` | Required and unique. Every type is tagged with its source's id, which tells the admin UI where a type came from and whether it may edit it. |
| `Name` | A label for the admin UI and error messages. |
| `Type` | `CompiledTypes` or `RuntimeTypes`. |
| `Reference` | `CompiledTypes`: the assembly name, without `.dll`. Empty is the entry assembly, the application itself. |
| `Namespace` | `CompiledTypes`, required: one namespace or a pattern. `VenueApp.Relatude.Models.*` takes `VenueApp.Relatude.Models` and every namespace under it; `VenueApp.*.Models` takes `VenueApp.Web.Models` and `VenueApp.Api.Models`. |
| `Filepath` | `RuntimeTypes`: a `.json` file, or a folder searched recursively. Empty is a folder of the source's own, `Relatude.Data/modelsources/{Name}`. |
| `FileIO` | `RuntimeTypes`: the id of a storage provider to read the model from instead of disk, for a model kept in blob storage. `Reference` then names the file. |
| `SourceCodePath` | `CompiledTypes`: the folder of the model's C# files, for the model editor. |
| `GenerateModelFile` | `CompiledTypes`: the model editor owns `SourceCodePath` and generates its files. Default `false`. |
| `Enabled` | `false` leaves the source out of the model. Default `true`. |
| `Color` | The CSS colour the admin UI marks the source's types with. Empty picks one. |

Relative paths resolve against the root data folder.

**Every configured source must load.** A source that throws stops the database from opening, so a
source added in the admin UI starts with `Enabled` off: fill it in, then turn it on. While a source is
off, nodes of its types read without the properties those types declare. A source with no types yet
(an empty folder, a namespace with no model types) loads empty and leaves a note in the log, where a
typo shows up.

**A `RuntimeTypes` type uses your class when you have one**: a plain class with the type's full name.
Without one, the server generates a class when the database opens. The type then works by name
(`db.Create("Venue")`, untyped queries, the admin UI), but compiled code cannot refer to it. A source
without a `Filepath` reads from a folder named after the source, so rename that folder too if you
rename the source by hand.

**The model editor and `CompiledTypes`.** The model editor writes to a compiled source only when
`GenerateModelFile` is on and `SourceCodePath` names a folder inside the project that builds the
assembly. After a change, rebuild and restart. The folder belongs to the editor: activating a model
deletes every file in it and generates one file per node type and relation, each marked
`// <auto-generated>`. It lists the files without that mark first and asks before deleting them, so
point `SourceCodePath` at a folder of its own, not at the project root.

**Node-typed properties without a relation** become `Reference` or `References` properties
([chapter 8](#8-references--lightweight-pointers)). To make them relations instead, set the static
`DatamodelSource.AutoDeduceRelations = true` before the database opens (for sources in
`relatude.db.json`), or pass `autoDeduceRelations: true` to `Add`, `AddNamespace` or `AddAssembly`.

### The admin UI

The admin UI is a web application built into the server. It manages everything about a database that
is not code: storage, indexes, model sources, backups, logs, tasks and APIs. Learn your way around it
early.

`app.UseRelatudeDB()` serves it at `/relatude.db`. Pass a path to move it:

```csharp
app.UseRelatudeDB("/admin/db");
```

`DBAdminUIUrlPath` in the server settings wins over the argument. The routes are mapped once, at
startup, so a change to it takes effect only after the process restarts, not at a soft restart.

**On your own machine, you need no login.** `NoLoginRequiredForLocalhost` is `true` by default, so a
browser on the same machine reaches the admin UI directly.

A request counts as local only when its connection comes from loopback and nothing suggests a reverse
proxy: no forwarded headers (`X-Forwarded-For`, `Forwarded`, `X-Real-IP` and similar), and no hosting
environment that is always behind a proxy (Azure App Service, IIS, Kubernetes). Behind a proxy every
request arrives from loopback, so nothing counts as local, and you need real credentials to get in.
The server logs this the first time it refuses a request for that reason.

**To sign in from another machine:**

1. Set `MasterUserName`, in lowercase, and `MasterPassword`. Put them in the `RelatudeDB`
   configuration section (user secrets, environment variables) rather than in `relatude.db.json`.
2. Set `TokenEncryptionSecret`. Without it, the server makes a new key at every start, which signs
   everyone out.
3. Set `AllowMasterLoginOutsideLocalhost` to `true`, and serve the admin UI over HTTPS. Until then,
   the server refuses both the login and existing session cookies from remote addresses.

The user name is compared without case, so a `MasterUserName` with capitals never matches. The
password is compared exactly and kept in plain text, and failed logins are rate-limited per IP
address. Where the master account cannot be used, the login page leaves out the user name and
password, and offers *Sign in with Relatude Services* if that is set up
([§35.4](#354-connecting-an-installation)). [§12.1](#121-every-setting-in-relatudedbjson) describes
these settings.

**Mind the middleware order.** `UseRelatudeDB` adds the engine's startup-progress and authorization
middleware, so call it *after* your own `UseCors`, `UseHttpsRedirection` and `UseAuthentication`.

What you find in it. The menu has a group for the database chosen at the top, and one for the server:

| Page | What it is for |
|---|---|
| **Dashboard** | The database at a glance: activity, running operations, memory budgets and cache hit rates. |
| **Datamodel** | The model as the engine built it (every node type with its parents, properties and relations), and the model editor. |
| **Query** | Search, inspect and edit nodes. While modelling, create a node by hand to check its shape. |
| **Activity** | What the database records about itself: queries, transactions, tasks, metrics and the system trace. |
| **Storage** | Backups (take one before you upgrade Relatude.DB), the database file and its maintenance, the file storage as a whole, and a storage benchmark. |
| **Files** | The files in each of the database's storages and in the server's own folders. The **Type** column says what each of the database's files is and what it is for. The folders that hold the only copy of your data, `data` and `files`, are solid orange. |
| **Conversions** | The queue that resizes pictures, converts video and sound and reads text out of files: what is running, waiting and recently done. |
| **Logs** | Your own logs ([§32](#32-logs--recording-what-the-application-does)). |
| **Tasks** | The task queue and the **Scheduler** ([§36](#36-background-tasks-and-the-scheduler)). |
| **API** | GraphQL endpoints ([§33](#33-graphql-endpoints)). |
| **Settings** | The database's settings: model sources, storage providers, file stores, index engines, AI, and the tabs of custom settings per database. A file store's id is what `[FileProperty(FileStorageProviderId = "…")]` takes. |
| **Overview**, **Databases**, **Server settings** | The server: its state, its databases, and server-wide settings such as the admin login and the custom settings of the server. |
| **Changed here** | What was changed on this installation in the admin UI: save it to the project, download it as files to commit, or undo it ([On a server](#on-a-server)). |
| **Account**, **Test services** | Relatude Services: the installation's account, and a test page for each hosted service ([§35](#35-relatude-services)). |

**What the datamodel editor can change without a rebuild.** It depends on where a type comes from:

- A type of a `RuntimeTypes` source: everything. The editor writes the source's model files, and
  activating reopens the database on the new model.
- A type from compiled code or `OnDatamodelInit`: what the compiled code does not depend on, such as
  indexing, validation rules, defaults, access groups, titles and editor hints. The editor keeps these
  as model changes, applied when the database opens ([§3.1](#31-overriding-attributes)). Ids, names,
  property types, inheritance and relations need a change in code.

Check the **Datamodel** page after a modelling change. It shows each type's parents, so it is the
quickest way to confirm that your facet interfaces ([§2](#2-your-first-node-type)) became parent node
types, and that a property you expected to be indexed is.

### The operation registry

Every command the admin UI sends is an **operation**: a name, a handler, and who may call it. All of
them are registered in one `OperationRegistry` (namespace `Relatude.DB.NodeServer.Operations`), which
`AddRelatudeDB()` adds as a singleton. Libraries on the server register their operations there too,
so one list holds everything the server's callers can ask for.

An operation belongs to a **domain**. Its name is unique in that domain, and another domain may use
the same name. The admin UI's operations are in the domain `db` (`OperationDomains.Db`), and the
Relatude CMS has its own ([Operations](https://cms.relatude.com/manual.html#operations) in its
manual). Names are compared without case.

Names are dotted camelCase, an area and then an action: `databases.list`, `store.open`,
`settings.dbSave`, `customLogs.clear`, `server.cancel`.

**Calling one.** The admin UI sends every command to one route, `POST {admin UI path}/ui/command`,
with the operation's name as `type` and its input as `payload`. Only a signed-in administrator gets
through ([The admin UI](#the-admin-ui)).

```http
POST /relatude.db/ui/command
Content-Type: application/json

{ "type": "databases.list" }
```

The answer is the response's body, as camelCase JSON. An unknown name answers 400, and a handler
that throws answers 500 with `{ error }`. What the server reports on its own goes over the admin
UI's event stream instead.

**Stopping one.** Send a command with a `runId` of your own making beside `type` and `payload`.
`server.cancel` with `{ "runId": "…" }` then cancels its token, and the command answers 499 with
`{ error, "cancelled": true }`. A handler that does not watch its token runs to its end.

**What an operation says about itself.** An `Operation` has these members:

| Member | What it is |
|---|---|
| `Domain`, `Name` | Where it is registered, and what it is called |
| `Handler` | The work: takes an `OperationContext` and answers what is sent back as JSON |
| `Callers` | Who may call it, by the names in `OperationCallers`; the admin UI is `admin-ui` |
| `Title`, `Description` | For people and AI models. Without a description, only its own interface calls it |
| `InputSchema`, `OutputType` | The JSON Schema of its input, and the TypeScript type of its answer |
| `Area`, `Module` | What it belongs to, and the module that added it |
| `ReadOnly`, `Destructive`, `Idempotent` | It changes nothing; it can take away what was there; calling it again changes nothing more |
| `LongWork` | It starts work that goes on after it answers |
| `Capability` | The service it uses: one that costs credits, sends messages or reaches outside the site |
| `Effect` | What a call with a given input would do, worked out without doing it |
| `Core`, `AgentView` | For AI agents: it is listed to them as a tool, and what a model is given of a long answer |
| `Compress` | Its answer may go compressed to a browser that accepts it |

The admin UI's own operations use only a few of these: a name, a handler, the caller `admin-ui`, and
`Compress` for large answers. The others are there for the CMS, whose interface, AI agents and
scripts all call operations.

`Effect` answers an `OperationCallEffect` for the input given: how far the call would reach
(`OperationEffect.Read`, `Draft` or `Live`), a sentence for a person asked to allow it, the `Credits`
it would spend, and `Confirm` to ask a person first whatever it reaches. The CMS uses it to ask before
a call and to hold an AI agent to drafts
([Agent tools and the MCP server](https://cms.relatude.com/manual.html#agent-tools-and-the-mcp-server)).

**The context.** A handler gets an `OperationContext`: the `Operation` called, the raw
`PayloadElement`, a `Cancellation` token, and the `UserId` it runs as. Each domain derives a context
of its own. The admin UI's is `UICommandContext`, which adds the `Server`, the request as `Http`,
and `Payload<T>()`, which reads the payload into a record.

**Reading the registry.** `All` lists every operation, in the order they were registered.
`TryGet(domain, name, out operation)` finds one, and `Names(domain, caller)` lists the names a caller
may call:

```csharp
var operations = app.Services.GetRequiredService<OperationRegistry>();
foreach (var name in operations.Names(OperationDomains.Db, OperationCallers.AdminUI)) Console.WriteLine(name);
```

**A command of your own.** Register an operation in the `db` domain with the caller `admin-ui`, after
`app.UseRelatudeDB()`, which registers the admin UI's. A signed-in administrator can then send it to
the same route. The admin UI's pages do not show it, so call it from a script or a tool of your own.
Name it after your application: registering a name that is taken replaces that operation.

```csharp
using Relatude.DB.NodeServer;              // IRelatudeDB
using Relatude.DB.NodeServer.Operations;

app.UseRelatudeDB();

var relatude = app.Services.GetRequiredService<IRelatudeDB>();
app.Services.GetRequiredService<OperationRegistry>().Register(new Operation {
    Domain = OperationDomains.Db,
    Name = "tickets.eventCount",
    Callers = [OperationCallers.AdminUI],
    ReadOnly = true,
    Handler = ctx => Task.FromResult<object?>(new { count = relatude.AdminDB.Query<IEvent>().Count() }),
});
```

### Programmatic / embedded

Outside the server (in tests, an embedded store or an import tool), build the `Datamodel` yourself
with the same methods, then open a store on it. Nothing is added by convention there; call
`datamodel.AddModelsByConvention(assembly)` for that:

```csharp
var datamodel = new Datamodel();
datamodel.AddNamespace<ISystemUser>();   // the engine's own model, IName among it
datamodel.AddNamespace<IVenue>();
datamodel.Add<IEvent>();

// on disk in the folder "data"; DataStoreLocal.Open(datamodel) alone keeps the store in memory
var datastore = DataStoreLocal.Open(datamodel, new SettingsLocal(), new IOProviderDisk("data"));
using var db = new NodeStore(datastore);
```

Add every type before the store is created: adding to a datamodel that is already initialized
throws. Under the server, `OnDatamodelInit` is the place for this.

**A store made by hand reads and writes as an anonymous visitor.** Read access and write access are
checked against that user. With no access groups set, everyone may read and write, so a test or an
import tool does not notice, until the data it opens has access groups. For trusted code, derive a
store that reads as the master admin, with no access checks:

```csharp
var admin = db.Context.Admin().Create();
```

The server's stores are made for you; `IRelatudeDB` hands out the master admin, a user or an
anonymous visitor ([Server-hosted](#server-hosted-the-usual-case)). A test that needs that interface
gives it its store: `new RelatudeDB(db)`.

### What the model builder validates

The model is checked in three places: when it is built, when a model change is activated in the
admin UI, and when a transaction writes values.

**When the model is built** (at startup; the database does not open, and the error says which type
and member):

- A node type that is a class needs a public parameterless constructor (not an abstract class).
- A member's type must be one Relatude stores ([§3](#3-scalar-properties-and-their-attributes)). The
  value types are `bool`, `int`, `long`, `double`, `float`, `decimal`, `DateTime`, `DateTimeOffset`,
  `Guid`, `TimeSpan`, `GeoCoordinate` and enums. `byte`, `short`, `char` and the unsigned types are not
  stored. Mark a member that should not be stored with `[Exclude]`.
- Nullable value types (`int?`, `DateTime?`, `GeoCoordinate?`) are not supported.
- `Id` must be `Guid` or `string`, and the internal id `int`, `long` or `string`. A type may not
  inherit two id properties of different types.
- Marker attributes need a matching type: `[AddressProperty]` on `string`, `[CreatedUtcProperty]`
  and `[ChangedUtcProperty]` on `DateTime`.
- Two parent interfaces may not declare the same property name, and neither may two classes.
  Re-declaring an inherited property with `override` or `new` is not supported, so an interface
  inheriting `IName` does not declare `Name` again. To give a derived type its own default or text
  index setting for an inherited property, or to ask for its value index or a facet, use
  `[PropertyOverride]` ([§3.1](#31-overriding-attributes)).
- A `[PropertyOverride]` must name a property the type inherits (not a system member), with a default
  the property's type can hold.
- A `[FormerProperty]` must give a property id and name a property the type declares or inherits,
  not a system member, and a type gives each old id once ([Node names](#node-names-iname)).
- Every type a node type inherits must be in the datamodel, `IName` included. So must every type a
  reference or an embedded property points at.
- Two types with the same `[Node(Id = …)]` but different full names are an error, and so are two
  types with the same full name but different ids.
- A relation class needs the right nested side classes for its shape, and one relation class serves
  one relation.
- A `RegularExpression` must be valid, and `MaxNoInstances` can be neither negative nor below
  `MinNoInstances`.

**When a model change is activated** in the admin UI's datamodel editor, the draft is checked first,
against the model in force and the data stored. Errors (a missing parent or referenced type, a
duplicate name or id, an inheritance cycle, a pattern that does not parse, a password property that is
indexed or culture-sensitive) stop the activation. Warnings say what the change does to stored data,
and the editor asks you to accept them:

| Warning | What happens to the data |
|---|---|
| `type-removed` | The type's nodes stay as nodes without a type, and their values can no longer be read. |
| `property-removed` | The property's values are dropped at the next log rewrite. |
| `property-type-changed` | Values are converted where possible and dropped otherwise. |
| `relation-removed`, `relation-kind-changed` | Links are dropped: all of them, or those the new cardinality does not allow. |
| `over-max-instances` | The nodes stay, but no node of the type can be added until there are fewer. |
| `default-not-legal`, `own-name`, `password-plain-text` | Nothing yet: a default the property's own rules refuse (`LegalValues`, `LegalCharacters`, length, pattern), a type with a `Name` of its own beside `IName.Name`, a password kept in plain text. |

A renamed type or property keeps its id, so its nodes and values follow. New validation rules and
transforms apply to values written from then on; values already stored are not checked again.

**When a transaction writes** (the transaction fails):

- `LegalValues`, `LegalCharacters`, `RegularExpression`, min/max and length bounds, checked after
  `Trim` and `CaseTransform` have changed the value. The empty string always passes `LegalValues` and
  `LegalCharacters`, and enums are not checked against theirs.
- `MinNoInstances` and `MaxNoInstances` per type, descendants included, on the counts the
  transaction leaves.
- `MaxCount` on embedded, references and many relation ends, refused only where a write leaves a node
  holding more than before.
- `UniqueValues = true`: unique across the type. For strings, case is ignored unless
  `CaseSensitive = true`.
- `DisallowCircularReferences = true`: no cycles in a self-referencing relation.

### Do not redefine the native types

Relatude.DB has its own model in `Relatude.DB.Native.Models`: `ISystemUser`, `ISystemUserGroup`,
`ISystemCollection` and `ISystemCulture`. The admin UI, authentication and cultures depend on them.
If your domain needs users, model your own type, and relate it to `ISystemUser` if you need the link.

All four inherit `IName` ([Node names](#node-names-iname)), so a user's, a group's and a
collection's name is its `Name`. A culture's `Name` is its English name, beside `NativeName` and
`CultureCode`. `db.EnsureCultures(codes)` makes the culture nodes that are missing and fills in both
names from .NET's culture.

### 12.3 Encryption at rest

A database can encrypt what it stores, so that whoever gets its log file, a backup, a download or the
uploaded files without the key reads nothing of the content. The settings are under
`LocalSettings.Encryption` in `relatude.db.json` (the **Encryption** group on the admin UI's Content
settings page):

```json
"Encryption": {
  "Key": "<32 random bytes in base64>",
  "OldKeys": [ "<a previous key, still read with>" ],
  "EncryptLog": true,
  "EncryptBackups": true,
  "EncryptFiles": true
}
```

| Setting | What it encrypts |
|---|---|
| `EncryptLog` | The log file, which holds every node and relation, and the secondary log |
| `EncryptBackups` | Every backup written, automatic or by hand, whatever `EncryptLog` says |
| `EncryptFiles` | The files uploaded into every MultiFile FileValue provider |

Nothing is encrypted unless a switch says so, also when a key is set. A switch that is on with no
`Key` stops the database from opening, and the error says which switch.

**The key.** 32 random bytes in base64, which the settings page makes with a button; any other text is
accepted and made a key by SHA-256, which is only as strong as the text. Keep it in configuration or
user secrets ([§12.2](#appsettings-environment-variables-and-secrets)), which the server never writes
to its settings files, and keep a copy somewhere safe: nothing encrypted can be read without it. Each
file is encrypted with a key of its own, derived from the database's key. To change the key, set the
new one and move the old one into `OldKeys`: what was encrypted with the old key is still read, and
moves to the new key when it is next converted or rewritten.

**What is not encrypted**, whatever the switches say: the indexes and state files, the task queue,
the caches of service answers, the query and custom logs, converted files (thumbnails, web versions,
transcripts) and temporary copies. Encrypt the volume they are on (BitLocker, LUKS) to cover those.
Encryption at rest protects files that are copied or lost. A process running as the server reads
everything.

**The log.** An encrypted log file is format 1003: format 1002 with every byte at the same place and
the content of each action encrypted (AES-256 in counter mode). Timestamps, sizes and who wrote each
transaction stay readable, which is what lets a node be read by its position as before. There is no
tamper check: the log is protected against reading, not against changes by someone who can write to
the file. A version of Relatude.DB from before encryption cannot open a 1003 file.

A log file keeps the state it was made in. After turning `EncryptLog` on or off, the database opens
its log as it is, logs a warning, and the job `encrypt-log` converts it: into a new file with every
node at the same position, so nothing is rebuilt, with the database in use meanwhile. The old file is
deleted. A log truncation writes the new file as the switch says too.

**Backups and downloads.** A backup is kept as `EncryptBackups` says, and a download of the database
as the dialog asks: encrypted or not, whatever the log is. A copy kept otherwise than the log is
converted as it is written, so an encrypted backup or download never lies anywhere as plain text. The
download dialog starts from how the database keeps its log, and asks for a key when the database has
none; the key is sent in a command, never in an address. A backup or an uploaded file is put in place
whether it is encrypted or not, read with the database's key, an old key or a key typed for it, and
written as `EncryptLog` says. A file whose key the database lacks is refused before anything is
touched.

**Files.** With `EncryptFiles` on, a MultiFile provider stores each new file encrypted (AES-256-GCM in
frames of 64 KB, so a part of a file is read without the rest, and a changed or cut file is refused).
Encrypted and plain files lie side by side, and the job `encrypt-files` writes the files already there
again, either way. A file's hash and size are those of its content, so `SameHashSameFile` works as
before. A program that needs a file on disk (FFmpeg) is given a decrypted temporary copy. A SingleFile
provider encrypts nothing: rewrite its files into a MultiFile one.

In code, a copy of the log is kept as asked with `LogCopyEncryption`:

```csharp
store.Datastore.CopyStore(key, io, LogCopyEncryption.AsBackups);              // as EncryptBackups says
store.Datastore.CopyStore(key, io, LogCopyEncryption.Encrypted("a key"));     // with a key of its own
store.Datastore.RewriteStore(false, key, io, LogCopyEncryption.Plain);        // truncated, not encrypted
```

---
---

# Part II — Writing data

## 13. Create, insert, update, delete

In the examples, `db` is `relatude.AdminDB`, the `NodeStore`.

`Create<T>()` makes a node object in memory and gives it a new id. Nothing is stored until you insert
it:

```csharp
var venue = db.Create<IVenue>();     // in memory only
venue.Name = "Sentrum Scene";
venue.Location = new GeoCoordinate(59.9200, 10.7480);
venue.Capacity = 1750;
venue.Kind = VenueKind.Indoor;

db.Insert(venue);                    // now it is stored
db.UpdateAddress(venue.Id, "sentrum-scene");   // Slug is the node's address (§4)
```

`CreateAndInsert` does both in one transaction. The callback also gets that transaction, so you can
relate the new node in the same commit:

```csharp
var ev = db.CreateAndInsert<IEvent>((e, t) => {
    e.Title     = "Winter Session";
    e.StartsUtc = new DateTime(2026, 11, 14, 19, 0, 0, DateTimeKind.Utc);
    e.Duration  = TimeSpan.FromHours(3);
    e.Price     = 450m;
    e.Status    = EventStatus.Published;
    e.Tags      = ["live", "electronic"];
    t.AddRelation<IEvent>(e, x => x.Venue, venue);
});
```

`CreateAndInsert` puts two actions in its transaction: an insert of the empty node, then, after the
callback, an update with the values it set. Both commit together, but a
[transaction plugin](#transaction-plugins) sees the two actions: the insert with default values only,
then the update. A rule that checks values on insert alone does not see what the callback set. The
overloads `CreateAndInsert<T>(setProperties, id)` take the new node's `Guid` or `int` id.

`Insert` throws if a node with the same id exists; `InsertIfNotExists` skips it instead. `Insert` also
inserts related node objects that are not stored yet, and relates them. Pass `ignoreRelated: true`
when you have inserted them yourself. `Insert(node, cultureCode)` stores the node's values in a culture
([chapter 29](#29-cultures-visibility-and-scoped-stores)). `BulkInsert` is `Insert` for large loads:
the nodes leave the node cache once they are in the log.

### Read

```csharp
var byGuid = db.Get<IVenue>(venueId);
var byInt  = db.Get<IVenue>(1234);                     // internal int id
var many   = db.Get<IVenue>(new[] { id1, id2 });
var nb     = db.Get<IVenue>(venueId, "nb-NO");         // in a specific culture

if (db.TryGet<IVenue>(venueId, out var maybe)) { … }    // no throw
bool exists = db.Exists<IVenue>(venueId);

var fresh = db.Get(venue);                              // read a node object again

long total  = db.Count();
long venues = db.Count<IVenue>();
```

`Get` throws when the id is missing or the node is not a `T`; `TryGet` returns `false`. A node whose
type inherits from `T` counts as a `T`. A read by id applies the store's culture but not its read
access. To find out what a user may read, use a query
([chapter 29](#29-cultures-visibility-and-scoped-stores)).

### Update, upsert, delete

`Update` writes every property of the node object back. A string or an array that is `null` in the
object leaves the node without that value, and the property reads as its default from then on.
`Update` does not change relations: use the methods of [chapter 14](#14-relating-nodes) for those.
`Upsert` inserts the node when its id is unknown and updates it otherwise; unlike `Insert`, it
ignores related node objects that are not stored.

```csharp
venue.Capacity = 1800;
db.Update(venue);                    // skips the write when nothing changed
db.Upsert(venue);                    // inserts, or updates when the id exists
db.UpdateIfExists(venue);            // does nothing when the node is gone
db.ForceUpdate(venue);               // writes without comparing first

db.UpdateProperty(venue, v => v.Capacity, 1800);   // one property, leaving the others alone
db.AddToProperty(venue, v => v.Capacity, 50);      // read, add and write in one atomic step

db.Delete(venueId);                  // also removes the node's relations
db.DeleteIfExists(venueId);
db.Delete(new[] { id1, id2 });
```

The variants follow one naming rule across the API:

| Name | Behaviour |
|---|---|
| no suffix, `…OrFail` | throws when the node is missing, or already there for an insert |
| `…IfExists`, `…IfNotExists` | does nothing in that case |
| `Force…` | writes without comparing with the stored node first |

Which to use:

| You have | Call |
|---|---|
| a new node, values known now | `Create`, set the values, `Insert` |
| a new node to relate in the same commit | `CreateAndInsert((node, t) => …)` |
| a node you read and changed | `Update` |
| a node that may or may not be stored yet (an import, a seed) | `Upsert`, or `InsertIfNotExists` to leave stored ones alone |
| one value to change without reading the node | `UpdateProperty`, or `AddToProperty` for a counter |

Each call is a transaction of its own ([chapter 15](#15-transactions)). By default it returns once the
change is in the log buffer. Pass `flushToDisk: true` to wait until it is on disk. Insert, update and delete
have an `…Async` form (`InsertAsync`, `UpdateAsync`, `DeleteAsync` …), and any transaction runs with `ExecuteAsync`. Every one of them runs the
[transaction plugins](#transaction-plugins).

A write is checked against the user of the store it is made through: a store from
`db.Context.User(userId).Create()` may only change what that user may change, and a refused transaction throws
`WriteAccessException` and writes nothing. `relatude.AdminDB` is the master admin and is not checked.
See [Who may write](#who-may-write).

---

## 14. Relating nodes

Name a relation by one of its relation properties, as a lambda, and pass the two nodes or their ids:

```csharp
db.AddRelation<IVenue>(venue, v => v.Events, ev);                   // node objects
db.AddRelation<IVenue>(venueId, v => v.Events, eventId);            // ids
db.AddRelation<IVenue>(venueId, v => v.Events, new[] { eventId1, eventId2 });

db.RemoveRelation<IVenue>(venue, v => v.Events, ev);

bool related = db.RelationExists<IVenue>(venueId, v => v.Events, eventId);
```

It does not matter which end you name: `db.AddRelation<IEvent>(ev, e => e.Venue, venue)` does the
same as the first line. A symmetric relation is stated once: after
`db.AddRelation<IAttendee>(alice, a => a.Friends, bob)`, each is in the other's `Friends`.

The relation methods exist on `NodeStore`, where they commit at once, and on `Transaction`, where they
return the transaction so calls chain. `ClearAndSetRelation` and `RelationExists` are on `NodeStore` only;
in a transaction, chain `ClearRelations(...).SetRelation(...)`.

### Which verb

The six verbs differ only in what they do when the relation is already there, or when the
cardinality leaves no room:

| Verb | Already related | "One" side already taken | Not related |
|---|---|---|---|
| `AddRelation` | **throws** | **throws** | adds, at the end |
| `SetRelation` | does nothing | removes what is in the way, then adds | adds |
| `RemoveRelation` | removes | – | **throws** |
| `ClearRelation` | removes | – | does nothing |
| `ClearRelations(from, expr)` | removes every relation on that side | – | does nothing |
| `ClearAndSetRelation` | clears the side, then sets exactly the given nodes | – | – |

`AddRelation` is strict and `SetRelation` is forgiving. On a `One`, `OneFrom` or `OneTo` side,
`SetRelation` works like an assignment, because it removes the node that was there:

```csharp
db.SetRelation<IEvent>(ev, e => e.Venue, otherVenue);   // moves the event to another venue
```

`AddRelation` puts the new node at the end of the list. To change the order, use the
`MoveRelation…` methods of [§9.1](#91-relation-lists-are-ordered) rather than removing and adding
again:

```csharp
db.MoveRelationToTop<IVenue>(venue, v => v.Events, headliner);
```

---

## 15. Transactions

A transaction groups writes so they succeed or fail together. `Transaction` has the same write
methods as `NodeStore`, with the same `OrFail`, `IfExists` and `Force…` variants. Nothing is written
until you call `Execute`:

```csharp
var t = db.CreateTransaction();
t.Insert(venue);
t.Insert(ev);
t.AddRelation<IVenue>(venue, v => v.Events, ev);
t.SetRelation<IEvent>(ev, e => e.Host, organizer);
t.Update(organizer);

TransactionResult result = t.Execute();
```

If one action fails, `Execute` throws and nothing is written. `result.ResultingOperations` says what
each action did, in order: `CreateNode`, `UpdateNode`, `None` for an update that changed nothing, and
so on. After `Execute` the transaction is empty and can be filled again.

### Locks

Every transaction is atomic on its own. A lock is for longer work, such as an editing session, where
nobody else may write a node in the meantime. Writes to a locked node are retried and then rejected,
unless the transaction carries the lock id:

```csharp
Guid lockId = db.RequestLock(venue.Id, lockDurationInMs: 30_000);
try {
    var t = new Transaction(db, lockId);   // may write the locked node
    t.Update(venue);
    t.Execute();
    db.RefreshLock(lockId);                // extends the lock during long work
} finally {
    db.ReleaseLock(lockId);
}
```

A lock expires on its own after its duration, so a crashed client cannot block the database.
`TryRequestLock` returns `false` instead of throwing when the node is busy. `RequestGlobalLock` locks
the whole store, for maintenance.

### Transaction plugins

A transaction plugin runs your code in every transaction that writes nodes of a type `T`, or of a
type that inherits from it. Use it for rules that must hold however a node is written: checks,
derived values, audit trails.

What a plugin adds to a transaction is part of it, and is checked against the user's write access
with the rest ([Who may write](#who-may-write)). A plugin that must write what the user may not
writes in a transaction of its own, through `Admin()`.

```csharp
public class EventRules : NodeTransactionPlugin<IEvent> {
    public override void OnBeforeNodeAction(NodeKey id, NodeOperation operation,
            Transaction transaction, NodeHelper<IEvent> helper) {
        if (operation is NodeOperation.DeleteOrFail or NodeOperation.DeleteIfExists
                      or NodeOperation.ReIndex or NodeOperation.ChangeType) return;
        var ev = helper.GetNode();                         // the values being written
        if (ev.Status == EventStatus.Published && ev.StartsUtc == default)
            throw new InvalidOperationException($"\"{ev.Title}\" has no start time.");
        helper.SetProperty(e => e.Title, (ev.Title ?? "").Trim());
    }

    public override void OnAfterNodeAction(NodeKey id, NodeOperation operation,
            ResultingOperation result) {
        if (result == ResultingOperation.CreateNode) Console.WriteLine($"Event {id.Guid} created");
    }
}
```

Register it while the store is still closed, in `OnStoreInit`; `RegisterTransactionPlugin` throws once
the store is open. A library registers its plugins through an `IStoreInitializer` service instead
([Options and events in Program.cs](#options-and-events-in-programcs)):

```csharp
builder.AddRelatudeDB(options => {
    options.OnStoreInit = db => db.RegisterTransactionPlugin(new EventRules());
});
```

A plugin sees two kinds of action:

- **Whole-node actions** reach `OnBeforeNodeAction`: insert, update, upsert, delete, change of type
  and reindex. `helper.GetNode()` gives the node as it is being written (for a delete, as it is
  stored), `helper.HasPropertyChanged` and `GetChangedPropertyIds` compare it with the stored node,
  and `helper.SetProperty` and `SetNode` change what is written.
- **Single-property actions** reach `OnBeforePropertyAction`, with the property ids and the values:
  `UpdateProperty`, `AddToProperty`, `UpdateAddress`, file copies. Its `PropertyHelper<T>` reads the
  stored node and can add another property write.

`OnBefore…` hooks run inside `Execute`, before the transaction reaches the store and its write lock,
once for each action and node they concern. In them you may read the store, throw to cancel the whole
transaction, change what is written, or add actions to `transaction`, such as
`transaction.UpdateAddress(id.Guid, slug)`. Plugins run in the order they were registered. Actions a
plugin adds are seen by the plugins after it, not by itself. The `OnAfter…` hooks run after the
commit with what each action did (`ResultingOperation`), and the `OnError…` hooks when it fails.

- **A rule about values needs both `Before` hooks**, as a value can be written either way. Code that
  sends only the changed properties (an editing interface does) writes single-property actions.
- **One node can be in several actions.** `CreateAndInsert` inserts the empty node and then updates it
  in the same transaction, so a check on insert sees default values and the update carries the real
  ones. Make checks hold for each action on its own.
- **Every write made through `NodeStore` runs plugins**: `Execute`, `ExecuteAsync` and each write
  method, `…Async` or not, and so the admin UI's own writes too. The hooks are synchronous; an async
  write calls them before and after the write it awaits. Only transaction data given to
  `db.Datastore` itself passes them by.
- **Relation writes reach no plugin.** `AddRelation`, `SetRelation` and the other relation methods are
  relation actions, which `NodeTransactionPlugin<T>` does not receive. File uploads are not
  transactions and reach none either.

---

## 16. Older versions of a node

Every write appends the whole node to the transaction log, linked to the version before it. So the
log is a version history, and `FindOlderVersions` reads it, newest first:

```csharp
NodeVersion<IVenue>[] history = db.FindOlderVersions<IVenue>(venueId);               // up to 100
NodeVersion<IVenue>[] recent  = db.FindOlderVersions<IVenue>(venueId, maxCount: 10);

foreach (var v in history) {
    Console.WriteLine($"{v.EstimatedCreationUtc:u}  {v.Node.Name}  capacity {v.Node.Capacity}");
}
```

Each `NodeVersion<T>` holds the node as it was (`Node`), the log timestamp of the write
(`Timestamp`, UTC ticks, with `EstimatedCreationUtc` the same as a `DateTime`) and the log file it was
read from (`Source`). The current version is not included. For the history of the whole database,
who changed what and when, see [§16.2](#162-the-databases-change-history).

- **It reads the log files on every call.** Use it for history and audit screens, not on every page
  view.
- **A version is a save.** The database writes a node once more when it indexes its text, its vector or
  its links, but that is no version, and `maxCount` counts the saves alone.
- **How far back it reaches depends on the log.** A log rewrite (a backup with `TruncateBackups`, or
  `AutoTruncate`) keeps only the current state. Turn on `SecondaryBackupLog`
  ([§12.1](#121-every-setting-in-relatudedbjson)) to keep a second log that survives rewrites.
- **Relations are not versioned.** The relation properties of a version read the store as it is now.
- **Deleted nodes have no history**, and inserting the same id again starts a new one.
- **A node with revisions** is read as the store's context reads it. A context that selects a revision
  ([Revisions](#revisions)) gets that revision's own versions, followed by its id while its type
  changes, from when it was made; the revision revisions were turned on with also gets the node's
  versions from before. A write that changed only the node's other revisions is not one of them.

### 16.1 Reverting the database to an earlier point

The revert API puts the whole database back to an earlier point by permanently deleting every
transaction after it. Use it for experiments, tests and seeding, by hand or from a coding agent: try
something on real data, then keep it or throw it away.

The **revert window** is the cheap form, for when you know in advance:

```csharp
long ts = db.BeginRevertWindow();   // the point to return to
// ... insert, update, delete, query ...
db.RollbackRevertWindow();          // back to exactly the state at Begin
// ... or ...
db.CommitRevertWindow();            // keep everything
```

While a window is open, the store saves no state past its start, so a rollback is only a log
truncation and a reload. The changes are still durable: a crash inside the window keeps them. Keep
windows short, as the indexes are not made durable meanwhile. One window can be open at a time,
`db.RevertWindow` returns it (or null), and closing the store commits it.

**`DeleteTransactionsAfter`** works with any timestamp you kept, without a window, even across
restarts:

```csharp
long ts = db.Timestamp;                                       // take it BEFORE the changes
// ... changes, possibly across a restart ...
var preview = db.DeleteTransactionsAfter(ts, dryRun: true);  // counts only, changes nothing
var result  = db.DeleteTransactionsAfter(ts);                // truncates the log and reloads
```

Both forms return a `DeleteTransactionsResult`: what was deleted and what had to be rebuilt. Without a
window, state and indexes saved after the target are rebuilt from the log, which takes a while on a
large database. While a window is open, `DeleteTransactionsAfter` runs only as a dry run.

- **It is destructive and global.** The deleted transactions are gone, including writes that other
  parts of the application made in the meantime. There is no undo.
- **The target must be in the current log file.** A timestamp before its first transaction is
  refused, so a log rewrite (a truncation) since you took the timestamp puts it out of reach.
- **Not during a rewrite or a backup.** Beginning a window, rolling back and deleting all throw while
  the store rewrites or copies its log.
- **Files are not reverted.** File properties get back the values they had, but files uploaded since
  stay behind in the file store, unreferenced.
- **History goes too.** The versions of [chapter 16](#16-older-versions-of-a-node) are in the same
  log, and the [change history](#162-the-databases-change-history) drops the rows of the deleted
  transactions.
- **From the command line,** `relatude timestamp` and `relatude revert --after <timestamp>` do the
  same ([chapter 31](#31-the-command-line-tool)).

### 16.2 The database's change history

`FindOlderVersions` follows one node. The change history answers questions about the whole
database: what changed today, what did this user change, which events were published last week. It is
an index of the transaction log that a background thread keeps, a couple of seconds behind the log.
Each row is one version of one node changed by one transaction (a save), with its time, node, type,
revision, culture, collection, writer and what happened to it; links made and removed are rows too.
Nothing is added to the write path, and the versions themselves stay in the log.

It is off by default. Turn it on in `LocalSettings`, or in the admin UI (Settings › Maintenance ›
History), where the change applies without a restart. Turned on, it first reads the log that is
already there:

```jsonc
"LocalSettings": {
  "History": { "Enabled": true, "TypesByDefault": true, "BuildSpeed": "Low" }
}
```

| Key | Default | What it does |
|---|---|---|
| `Enabled` | `false` | Keep the history index. |
| `TypesByDefault` | `true` | Whether a type that says nothing itself, through the types it inherits or an override, is in it. |
| `BuildSpeed` | `Low` | How fast the index reads the log that is already there when it is turned on or rebuilt: `Low` a quarter of one core, `Medium` half, `High` a whole core. |

A type opts in or out with `[Node(History = BoolValue.False)]` (or `True`); the types inheriting from
it follow unless they say otherwise. An administrator can override it per type in the admin UI's
datamodel editor.

Read it through `db.History`. Everything but `Status` is for administrators: any other user gets an
`UnauthorizedAccessException`.

```csharp
var history = relatude.AdminDB.History;

LogHistoryStatus status = history.Status;      // on? how far back? still building?

// the latest changes to events, with names and changed properties
var page = history.Read(new LogChangeQuery {
    NodeTypes   = [db.Mapper.GetNodeTypeId(typeof(IEvent))],
    Kinds       = LogChangeKinds.Created | LogChangeKinds.Updated | LogChangeKinds.Published,
    WithLinks   = false,
    WithDetails = true,
    Take        = 50,
});
foreach (var c in page.Changes)
    Console.WriteLine($"{c.Utc:u} {c.Kind} {c.Name} by {c.Writer}");
var next = history.Read(new LogChangeQuery { /* same filters */ Cursor = page.Next });

// the event as that save left it
var then = history.VersionAt<IEvent>(page.Changes[0].NodeId, page.Changes[0].Timestamp);

// changes per day over the last month, split by type
var activity = history.Analyse(new LogActivityQuery {
    FromUtc = DateTime.UtcNow.AddDays(-30), ToUtc = DateTime.UtcNow,
    Interval = LogActivityInterval.Day, By = LogActivityBy.Type,
});
```

- **`LogChangeQuery`** filters by time (`FromUtc`, `ToUtc`), types (with the types inheriting
  them), `Writers`, `Nodes`, `Cultures`, `Collections`, `Relations` and `Kinds`, all optional and
  applied together. Pages come newest first, `Take` entries each (50 unless said, 10,000 at most);
  pass `Next` as `Cursor` for the next page. `Collapse`
  makes a save one entry per node, and a save of more than `CollapseAbove` nodes one entry with
  `Others` and `TypeCounts`. Writes the database makes for itself (indexing, file analysis) are left
  out unless `IncludeSystemWrites`.
- **`Kind` is a set of flags** (`LogChangeKinds`), as one save can do several things to a version:
  `Created`, `Updated`, `Published`, `Unpublished`, `Removed`, `LanguageMoved`, `MarkedDeleted`,
  `Unmarked`, `MetaChanged`, `NodeCreated`, `NodeRemoved`, `System`, and `Linked`/`Unlinked` for links.
- **The writer** is the user id of the context the transaction ran in, null where the log does not
  say (ask for those with `Guid.Empty` in `Writers`). Writes through `relatude.AdminDB` are the
  master admin's.
- **It reaches back as far as the log files kept.** A log rewrite keeps the old numbered log file
  unless it is deleted (`AutoTruncateDeleteOldFileOnSuccess`); a deleted log file takes its rows with
  it. The secondary log (`SecondaryBackupLog`) keeps the history across rewrites. A revert removes
  the rows of the transactions it deletes.
- **What it costs** is disk and a background thread: 80 bytes a changed version and 64 a link, in
  `indexes/history` on the index storage, and the reading, paced by `BuildSpeed` while it is more than
  2 MB behind. `history.Rebuild()` builds the index again from the log in the background.

---

## 17. Uploading files

Insert the node first: an upload writes to a stored node. It stores the bytes and sets the
`FileValue` on the node in one step, so no `Update` is needed afterwards.

```csharp
// from a local path
await db.FileUploadAsync<IVenue>(venue, v => v.Photo, @"/tmp/sentrum.jpg");

// from a stream or a byte array
await db.FileUploadAsync<IVenue>(venue, v => v.Photo, stream, "sentrum.jpg");
await db.FileUploadAsync<IVenue>(venue, v => v.Photo, bytes, "sentrum.jpg");

// into a FileValue you already hold
await db.FileUploadAsync(venue.Photo, @"/tmp/sentrum.jpg");

// take the file out of the property
await db.FileDeleteAsync<IVenue>(venue, v => v.Photo);
```

- **The store's context decides where the file goes.** An upload is a write like any other: it is
  checked against the context's user, and goes into the revision the context reads. To put a file
  into a draft, upload through a store whose context selects that draft
  ([Revisions in several cultures](#revisions-in-several-cultures)).
- **A picture is measured before the call returns.** The store waits up to 500 ms for its width and
  height, so the value returned usually has them; other files, and pictures that take longer, are
  measured in the background. `db.Datastore.FileUploadAsync` takes `maxWaitForMetaUpdate` (0 waits
  for nothing). Analyses ([§6.1](#61-file-analysis)) are queued as the file is stored.
- **Only uploads and copies put a file into a property.** A `FileValue` written with `Update` or a
  transaction can remove the file (`FileValue.Empty`) or change its name and meta data, but cannot
  name another stored file: the property keeps its own. So `b.Photo = a.Photo` copies nothing; use
  [`FileCopyAsync`](#copying-files). And a node object read before an upload, then written back,
  keeps the uploaded file.
- **Deleting takes the file out of the property, not out of storage.** `FileDeleteAsync` sets the
  value empty in the revision the context reads. The bytes stay until the job
  `delete-unreferenced-files` finds nothing pointing at them, since a node's revisions can share one
  file. The same goes for a file an upload replaces and for the files of a deleted node.

Many small files go in with one transaction, rather than one a file, through `FileUploadManyAsync`.
Each file is checked and its bytes stored first; a file the user may not write is refused before its
bytes are stored. Then all of them go in together. Should that transaction be refused, the files go
in one a transaction, so one refused node does not keep the others out. The answer has each file's
value or error, in the order given.

```csharp
var photoId = db.Mapper.GetProperty<IVenue>(v => v.Photo).Id;
FileUploadResult[] results = await db.Datastore.FileUploadManyAsync(files.Select(f =>
    new FileUpload(new PropertyPath(f.NodeId, photoId), f.Stream, f.Name)).ToList());
foreach (var r in results) {
    if (r.Error != null) { /* this file did not go in */ }
}
```

### Copying files

```csharp
var photoId = db.Mapper.GetProperty<IVenue>(v => v.Photo).Id;

// one file, from one node's property to another's
FileValue? copy = await db.FileCopyAsync(original.Id, photoId, duplicate.Id, photoId);

// several, in one transaction
FileValue?[] copies = await db.FileCopyAsync(pairs.Select(p =>
    (new PropertyPath(p.From, photoId), new PropertyPath(p.To, photoId))));
```

A copy gets the source's file with its name and meta data. When the file store keeps one copy per
content (`SameHashSameFile`, [§12.1](#121-every-setting-in-relatudedbjson)), the two share the stored
file and no bytes move. The result lists the new values in order, with null where the source has no
file.

To write a copy together with other changes, such as the insert of its node, add it to a
`TransactionData`:

```csharp
var duplicate = db.Create<IVenue>();
duplicate.Name = original.Name + " (copy)";

var td = new TransactionData();
td.InsertOrFail(db.Mapper.CreateNodeDataFromObject(duplicate, null, null), null, null);
var copy = td.CopyFile(new PropertyPath(original.Id, photoId), new PropertyPath(duplicate.Id, photoId));
db.Execute(td);
FileValue? photo = copy.Result;   // set once the transaction has run
```

The source must be stored already; the target may be inserted earlier in the same transaction.
Either may be a file property of an inner node, named by its path
(`new PropertyPath(id, embeddedId).CreatePathToInnerNode(innerId).CreatePropertyPath(fileId)`); an
inner target must be stored already.

### Very large files

Where the file store supports it, files too large for one request go up in chunks: start the upload,
append the chunks, finalize.

```csharp
if (db.FileStoreSupportsMultipartUploads(venue.Photo)) {
    var uploadId = await db.InitiateMultipartUploadAsync(venue.Photo, "walkthrough.mp4");
    while (/* more data */) {
        await db.AppendMultipartUploadAsync(uploadId, buffer, length);   // strictly in order
    }
    FileValue value = await db.FinalizeMultipartUploadAsync(uploadId);
    // …or, on failure: await db.CancelMultipartUploadAsync(uploadId);
}
```

- **Append the chunks in order**, one at a time. For speed, upload several files at once instead.
- **An upload lives in memory** on that store. After 10 minutes without activity it expires and the
  partial file is deleted.
- **The node changes only when you finalize**, so a cancelled or expired upload leaves it as it was.
- **Write access is checked when the upload starts.** `InitiateMultipartUploadAsync` and
  `FinalizeMultipartUploadAsync` take a `QueryContext`; pass the same one to both, as it decides the
  revision the file goes into.

### Serving and converting

`GetUrl` with an adjustment gives the URL of a variant of a file: resized, cropped or in another
format. The middleware that answers these URLs is in
[chapter 18](#the-middleware-that-serves-it).

```csharp
var adjustment = new FileAdjustmentImage {
    Width = 1200,
    Height = 630,
    CropMode = ImageCropMode.Fill,
    RequestedFormat = FileFormat.Webp,
    Quality = 80
};

string url = db.GetUrl(venue.Photo, adjustment);

var path = venue.Photo.PropertyPath!;
bool ready = db.IsFileReady(path, adjustment, requestIfNot: true);   // queues it when not ready
if (db.TryGetConversionInfo(path, adjustment, true, out var progress)) { … }
```

Every option of `FileAdjustmentImage` but `RequestedFormat` (adaptive unless set) is nullable. Set only what you need. Values out of range are
clamped, and two requests that ask for the same thing, however written, share one conversion.

| Group | Options |
|---|---|
| Canvas | `Width`, `Height` (1…10,000), `CropMode` (below), `BackgroundColor` (`#RRGGBB` or `#RRGGBBAA`), `AutoBackgroundColor` (the colour of the picture's edges) |
| Framing | `SourceX`, `SourceY`, `SourceWidth`, `SourceHeight`: the rectangle of the original to work from, in its pixels; `Zoom` (percent; above 100 zooms in about the focus; below 100 draws what is made smaller in the middle of the same canvas, the background round it); `FocusX` / `FocusY` (in the original's pixels); `OffsetX` / `OffsetY`; `Rotation` (degrees) |
| Tone | `Brightness`, `Contrast`, `Saturation` (−100…100), `HueShift` (−180…180), `Sharpness` (−100…100; below 0 blurs) |
| Light/dark | `InvertLuminance`, `AutoLightDarkMode` ([Light and dark mode](#light-and-dark-mode)) |
| Output | `RequestedFormat` (adaptive by default, [below](#image-variants-adapt-by-default)), `Quality` (0…100, lossy formats only) |
| From a video | `TimeOffsetMs` or `TimeOffsetPercentage`: the frame to take (none: the video's poster frame, below); or `Frames` (2…200): a series across the video, with `KeyframesOnly` and `FrameDuration` (below) |

`CropMode` says how the picture meets a `Width` and `Height` of another shape. With only one side
given, the other follows the picture's shape and the mode does not matter.

| `ImageCropMode` | Result |
| --- | --- |
| `Fit` (the default) | The whole picture inside the box, the rest of the box filled with the background. |
| `Fill` | The box filled, the picture cut about its focus point. |
| `Stretch` | The box filled, the picture distorted. |
| `Auto` | `Fit` when the picture is within 5% of the box's shape, so a sliver is not cut off; else `Fill`. |

#### Other kinds of conversion

| Adjustment | Gives | Options |
| --- | --- | --- |
| `FileAdjustmentVideo` | A video in another format or size, made with FFmpeg. An MP4 is 8-bit H.264 with its index first, so every browser plays it before the whole file has come. | `RequestedFormat` (set it, as `Mp4` or `Webm`); `Width`, `Height` (rounded up to even; give one side to keep the shape, as two sides stretch it); `TargetBitRateInMbps` (0: the encoder's choice) |
| `FileAdjustmentAudio` | The sound of a recording or a video. | `RequestedFormat` (`Mp3` by default), `Channels`, `SampleRate`, `BitRateKbps`, `StartMs`, `DurationMs`, `Speech` (tunes Opus for speech) |
| `FileAdjustmentTranscript` | What is said in a recording or a video, as `Json`, `Txt`, `Vtt` or `Srt`. Costs AI credits, and a URL never starts one ([A stored recording's transcript](#a-stored-recordings-transcript)). | `RequestedFormat`, `Language`, `Timestamps`, `TranslateTo` |
| `FileAdjustmentVoiceOver` | The sound of a recording or a video with its transcript read aloud in another language over it, as MP3. Costs credits, and a URL never starts one ([A recording heard in another language](#a-recording-heard-in-another-language)). | `SpeakIn`, `Language` |
| `FileAdjustmentMeta` | The file's metadata as JSON: size, length, codecs. | none |

#### A video's frames as a series

For a timeline, scrubbing, or a thumbnail that plays the video, ask for many frames in one file:

```csharp
// 120 frames across the video, for a timeline
var frames = new FileAdjustmentImage {
    RequestedFormat = FileFormat.Webp, Frames = 120, Width = 384, Height = 384
};
string url = db.GetUrl(product.Clip, frames);   // the readable URL form names it frm120

// 50 frames shown 100 ms each: the whole video in five seconds, as a moving thumbnail
var playing = new FileAdjustmentImage {
    RequestedFormat = FileFormat.Webp, Frames = 50, FrameDuration = 100, Width = 384, Height = 384
};
```

- **The result is an animation**, WebP (what an adaptive request gives) or GIF. Each frame is shown
  until the next one's time, so a frame's time in the video is the sum of the durations before it.
  In a WebP every frame is a whole picture, so a reader can take any one alone.
- **`Width` and `Height` bound each frame.** The video's shape is kept and nothing is enlarged; with
  neither, the longer side is 384. `Quality` defaults to 75.
- **`KeyframesOnly` makes it fast.** A keyframe decodes alone; any other frame needs every frame back
  to the keyframe before it. With `KeyframesOnly`, each frame is the keyframe at or before its time,
  and a series takes about a second whatever the video, with fewer frames than asked where keyframes
  are far apart. Without it, a short video is decoded once and its frames taken at even times; a
  long one gets keyframes anyway.
- **`FrameDuration`** (20…10,000 ms) shows every frame that long instead, so the animation lasts
  `Frames` × `FrameDuration` whatever the video's length.
- **It is made in the background**, like any picture of a video: ask `TryGetConversionInfo` until it
  is `Ready`.

#### A video's poster frame

A picture of a video that names no time (`TimeOffsetMs`, `TimeOffsetPercentage`) and is no series
is taken at the video's poster frame: `VideoFileMeta.PosterTime`, kept in the file's meta. With
none, it is taken a tenth of the way in (`FileAdjustmentImage.DefaultTimeOffsetPercentage`), past
a fade from black. So thumbnails, previews and the `poster` of a `<video>` all follow the frame you
choose, and nothing is written into the video itself.

A time the request names wins. The poster frame is part of the conversion's key and of the URL's
version, so moving it makes new pictures and browsers fetch them. Being meta, it goes with the file
wherever the value is copied.

```csharp
var clip = db.Get<Product>(id).Clip.Copy();
var meta = clip.GetMeta<VideoFileMeta>() ?? new VideoFileMeta();
meta.PosterTime = TimeSpan.FromSeconds(12.4);
clip.SetMeta(meta);
db.ForceUpdateProperty<Product, FileValue>(id, p => p.Clip, clip);

// the frame at 12.4 s, as the request names no time
string poster = db.GetUrl(clip, new FileAdjustmentImage { Width = 1280 });
```

#### A picture's own defaults

A picture can say how it meets a shape other than its own, what shows behind it, and which point of it
to keep when it is cropped. They are kept in its meta, `ImageFileMeta.CropMode`,
`ImageFileMeta.BackgroundColor` and `ImageFileMeta.FocusPoint`, and used by every request that does
not say:

- **Crop mode.** A request with a `Width` and a `Height` and no `CropMode` uses the picture's. With
  none, it is `Fit`.
- **Background.** A request with no `BackgroundColor` uses the picture's: `#RRGGBB`, or `#RRGGBBAA`
  with the alpha last. It shows where the picture is see-through, in the padding `Fit` leaves and
  round a picture a `Zoom` below 100 makes smaller.
  With none, both stay see-through where the format can be. A JPEG at its own size is served as it
  is, since nothing in it is see-through.
- **Focus point.** A request with no `FocusX` and `FocusY` uses the picture's, in its pixels from the
  top left, where the point places what is made: a `Fill` (or an `Auto` that fills) that cuts the
  picture, and the window of a `Zoom`. With a `Rotation`, the point turns with the picture. With
  none, the crop is about the middle. A request in the picture's own shape, or with a source
  rectangle, is not affected, so moving the point leaves those URLs as they were.

A request that names its own mode, background or focus wins. Changing a default changes the URLs that
use it, so browsers fetch the new pictures.

```csharp
var product = db.Get<Product>(id);
var logo = product.Logo.Copy();
var meta = logo.GetMeta<ImageFileMeta>() ?? new ImageFileMeta();
meta.CropMode = ImageCropMode.Fit;   // always all of the logo
meta.BackgroundColor = "#ffffff";    // on white, behind its see-through parts too
meta.FocusPoint = new ImageFocusPoint(420, 160);   // kept in view when a crop cuts it
logo.SetMeta(meta);
db.ForceUpdateProperty<Product, FileValue>(id, p => p.Logo, logo);

// 200 × 200, fitted, on white: the logo's defaults, as the request names neither
string url = db.GetUrl(logo, new FileAdjustmentImage { Width = 200, Height = 200 });
```

#### Conversions run in the background

Building a URL converts nothing. The first request for a variant queues its conversion, and the
result is kept, so every later request gets it at once.

- **A URL you just built may not be ready yet.** `IsFileReady` tells you, and
  `TryGetConversionInfo` gives the progress. Pass `firstInQueue: true` when a web request waits for
  the result, so it goes ahead of the conversions already queued. Leave it off for background work,
  or page views wait behind your batch jobs.
- **How long a request waits.** A picture made from a picture is waited for up to 10 seconds;
  anything made from a video, not at all. The `maxWaitMs` of `TryParseUrlForContent` and
  `GetUrlContentAsync`, and the `maxWait` of `Datastore.GetFileStream`, override it (two minutes at most).
- **A variant that is not ready does not fail.** The request gets a status picture instead: a clock
  while it is being made, a red picture saying why when it failed. It is marked as not cacheable.
  Never cache such a response.
- **A failed conversion** is tried again by the first request after an hour.

**Converters.** Conversion works without registering anything. Every store converts JPEG, PNG, WebP,
GIF and BMP pictures itself, and takes frames and sound from video with FFmpeg, which it downloads
beside the application the first time it is needed. Converters you add are tried first:

```csharp
builder.AddRelatudeDB(options => {
    options.FileConverters.Add(new SkiaImageConverter());   // adds AVIF, for example
});
```

**Pictures of layers.** An OpenRaster file (`.ora`) is a zip of layers, PNG or SVG, with `stack.xml`
saying how they stack and `mergedimage.png`, the picture they make, which the program that wrote the
file drew. The store never composes the layers: it converts, measures and shows the merged image,
so a variant of an `.ora` is made like any other picture's, and the file's own URL serves the merged
image as a PNG, as no browser shows an `.ora`. Code that reads the file gets the file itself.
`OpenRaster.Read` unpacks one and `OpenRaster.Write` packs one, writing the mimetype first and
uncompressed as the format asks, refusing a stack that names an entry it does not hold, and making
the thumbnail from the merged image when none is given:

```csharp
var content = OpenRaster.Read(stream);   // content.StackXml, content.Entries["data/layer0.png"], ...
content.Entries["mergedimage.png"] = merged;
byte[] ora = OpenRaster.Write(content);
```

**Size limits.** A small file can declare a huge picture, and asset URLs let anyone ask for any size.
So the converters refuse a picture larger than `ImageLimits.MaxPixels` (200 megapixels), and an
adjustment may enlarge a picture to at most `ImageLimits.MaxEnlargedPixels` (4096 × 4096). Lower
them at startup on a small server, where a 200-megapixel picture takes 800 MB once decoded:

```csharp
ImageLimits.MaxPixels = 50_000_000;            // namespace Relatude.DB.FileConversion
ImageLimits.MaxEnlargedPixels = 2048 * 2048;
```

### Light and dark mode

A diagram drawn on white becomes a bright slab in a dark theme. `InvertLuminance` turns light into
dark and dark into light, but keeps the hues: the blue bars below are still blue.

```csharp
var darkVariant = new FileAdjustmentImage {
    InvertLuminance = true,
    RequestedFormat = FileFormat.Png
};

string url = db.GetUrl(asset.File, darkVariant);
```

![A bar chart on a white background beside the same chart after InvertLuminance, now on black](invert-luminance.png)

`AutoLightDarkMode` lets the converter decide. It inverts only when that is likely to look better:

```csharp
var forDarkTheme = new FileAdjustmentImage {
    AutoLightDarkMode = AutoLightDarkSwitch.AdaptToDarkModeIfNeeded
};
```

| Value | Effect |
| --- | --- |
| `None` | No change. |
| `AdaptToLightModeIfNeeded` | Invert if the image looks made for a dark surface. |
| `AdaptToDarkModeIfNeeded` | Invert if the image looks made for a light surface. |

It inverts only flat artwork, such as logos, icons, diagrams and screenshots, never a photograph, and
leaves an image alone when unsure. The two options are independent: `InvertLuminance = false` does
not stop `AutoLightDarkMode`. Both are applied before the tone options. A light and a dark variant
are two URLs, so a `<picture>` element can let the browser choose:

```cshtml
<picture>
    <source media="(prefers-color-scheme: dark)" srcset="@db.GetUrl(asset.File, forDarkTheme)">
    <img src="@db.GetUrl(asset.File)" alt="Seating plan">
</picture>
```

### Pictures cropped in the browser

A URL with a `Width` and a `Height` is the right crop for one shape. When a page gives a picture a
shape that changes with the window, such as a card that is 4:3 on a desktop and square on a phone,
`GetDynamicImageHtml` writes it so that the browser crops it to whatever box it gets, as the store
would crop it to that size: by its crop mode, about its focus point, over its background.

```cshtml
@using Relatude.DB.Common
<div class="card-picture">
    @venue.Photo.GetDynamicImageHtml(db, 1200, 1200)
</div>
```

```css
.card-picture { aspect-ratio: 4 / 3; border-radius: 8px; overflow: hidden; }
@media (max-width: 600px) { .card-picture { aspect-ratio: 1 / 1; } }
```

The HTML is a box, `<span class="relatude-image">`, holding an `<img>`:

- **The box fills the element it is in**, which gives it its size: a width and a height, an aspect
  ratio, a grid cell. In an element with no height of its own the picture keeps its own proportions,
  and nothing is cut. `Style` sizes the box itself instead, as in `Style = "max-height:360px"`.
- **The two numbers limit the file, not what is shown.** The file sent is the whole picture, fitted
  inside 1200 × 1200 and never enlarged (1000 × 1000 when left out, 0 for no limit). Choose them for
  the largest the picture is shown at, times the screen's pixel density.
- **The crop is made once, in the browser**, from the picture's proportions and its focus point as a
  share of its width and height, so it is the same whatever size the file is.
- **No script.** The box is a CSS size container, and the picture is placed with the store's own
  arithmetic in container query units. Chrome 105, Safari 16, Firefox 110 and later support it;
  older browsers fill the box with `object-fit` about the focus point.
- **A picture that may be see-through is sent as WebP**, unless its background is opaque, since the
  store's default format may be JPEG. A GIF stays a GIF, and an SVG with nothing to adjust is sent
  as it is, for the browser to draw.

| `DynamicImageOptions` | |
| --- | --- |
| `Adjustment` | What the store does to the file first: format, quality, the tone options, a turn, a zoom. Its size is not used. Its crop mode, focus point and background override the picture's own, as in a URL. |
| `DefaultCropMode` | The crop mode of a picture that names none. `Fit` when not set, as for a URL. |
| `Alt` | The alternative text. When not set, the file's description, else its title. |
| `CssClass`, `Style`, `Attributes` | Of the box. `Style` comes last, so it can override the box's size. `Attributes` may not hold `class` or `style` (it throws). |
| `Lazy` | `loading="lazy"`, on by default. |
| `Absolute` | An absolute URL. |

```cshtml
@venue.Photo.GetDynamicImageHtml(db, 1600, 1600, new() {
    Adjustment = new() { Brightness = 10, RequestedFormat = FileFormat.Webp },
    DefaultCropMode = ImageCropMode.Fill,
    Alt = venue.Name,
})
```

The store passed in makes the URL, so pass the one the page reads with. A file that is not a picture,
or an empty value, gives no HTML. The method comes with the server (the `Relatude.DB.Server` package).

Use a URL with a `Width` and a `Height` instead when the shape is fixed, in an e-mail or a feed, or
for a `srcset`: there the server's crop is the one wanted, and the file sent is no larger than shown.

---

## 18. URLs and the URL manager

A URL is never stored. Each node keeps a short **address**, the slug in its `[AddressProperty]`, and
the store's *URL manager* builds URLs from addresses and live data: the node's place in a tree, its
culture, the host of the request. So renaming a section is one write, and every URL below it changes.

Without configuration the manager is `DefaultUrlManager` running flat: a node's URL is `/{address}`,
so addresses must be unique. Give it a parent relation and it builds
`/{addresses of the ancestors}/{address}` instead.

A node with no page URL still gets one from `GetUrl`: an id-based asset URL
(`/assets/{token}/…`) that `TryParseUrl` resolves to the node. That happens to a node without an
address, a node below one, and, when domains are configured, a node under none of their roots.

```csharp
// the URL of a node, and of a file variant
string pageUrl = db.GetUrl(venue);                        // absolute: true adds scheme and host
string fileUrl = db.GetUrl(venue.Photo, new FileAdjustmentImage { Width = 400 });

// the reverse: what does this URL point at?
if (db.TryParseUrl(url, out UrlKeys keys)) { … }          // node, file, variant or deeplink
if (db.TryParseUrlForContent(url, out var content)) { … } // all the way to the content to serve
var file = await db.GetUrlContentAsync(keys);             // the same, from keys already parsed

// may this node have this address? (check in an editor, before saving)
bool ok = db.WillAddressResultInUniqueUrl(new NodeKey(venue.Id), "sentrum-scene");
```

### Configuring it

Set the options in `relatude.db.json`, under the database's `LocalSettings.UrlOptions`:

```json
"LocalSettings": {
  "UrlOptions": {
    "UrlFormat": "OnlyAddress",
    "Parents": [ { "ParentRelationName": "PageTree" } ]
  }
}
```

Or give `AddRelatudeDB` a factory, which is also where a URL manager of your own goes:

```csharp
builder.AddRelatudeDB(options => {
    options.CreateUrlManager = settings => new DefaultUrlManager(new DefaultUrlManagerOptions {
        Parents = [new UrlParentRelation { ParentRelationName = "PageTree" }],
    }) {
        // the roots and their hosts; any other host, localhost too, reads below siteOneRootId
        Roots = new FixedUrlRoots(siteOneRootId, ("www.domain1.no", siteOneRootId), ("www.domain2.no", siteTwoRootId)),
    };
});
```

A store you build yourself takes the manager in its constructor:
`new DataStoreLocal(datamodel, settings, io, urlManager: manager)`.

### Where the path comes from

| Option | Meaning |
| --- | --- |
| `Parents` | The relations from a node to its parent, in priority order. Empty means flat. |
| `OwnHosts` | More hosts the site runs at, separated by commas: `"staging.site.com, localhost"` ([§18.2](#182-links-inside-html-and-markdown)). |
| `Scheme` | Scheme of absolute URLs. Default `https`. |
| `MaxDepth` | Limit on the walk up the parents, against cycles. Default 32. |

A `UrlParentRelation` names its relation by `ParentRelationName` (CodeName or full name) or
`ParentRelationId`; `ParentIsRelationSource` (default `true`) puts the parent on the source side. With
several `Parents`, the manager follows the first that accepts the node's type and has a parent for it.
So pages can hang under pages through one relation and documents under pages through another, and one
URL crosses both.

**Roots** are no option: the manager's `Roots` property (`IUrlRoots`) says them. A root's address is in
no URL, its pages' paths start below it, and a request's host picks the root its path is read below;
an absolute URL gets its root's host. With roots, a node below none has no URL. Without them, the top
node's address is the first part of the path. `FixedUrlRoots(root, (host, root)…)` sets them in code; a
site on Relatude.DB.Web takes its sites as the roots and their domains as the hosts
(`SiteUrls.Manager()`, [chapter 40](#40-pages-addresses-and-urls)). Nothing about a host is stored on a
node, so the same content runs unchanged on localhost.

```text
Shop (root)                    →  /
├─ tv                          →  /tv
│  └─ sony-x90                 →  /tv/sony-x90
│     └─ info                  →  /tv/sony-x90/info
└─ mobile
   └─ pixel
      └─ info                  →  /mobile/pixel/info
```

Both leaves have the address `info`. An address only has to be unique among nodes that would
otherwise get the same URL.

**Cultures.** A node's address belongs to its version in a culture, so its Norwegian and English
versions can have different addresses. The default manager puts no culture code in the path, so a
URL addresses one node: two different nodes never get the same URL, whatever cultures they are in.
One node's own versions may share an address, and so a URL; it then serves the version in the
reader's culture (the culture of the context `TryParseUrl` is given), else one of the others. The
culture a URL matched comes back with the result (`content.Id.CultureCode` in
[the middleware](#the-middleware-that-serves-it)). For `/en/…` and `/no/…`, write your own manager.

**Revisions.** An address is a version's own, so a draft can have another than the published
version. The node's URL in a culture is made of one version's address: the published one's, else
(for a node never published there) the draft's, else an archived one's. A draft beside a published
version is checked like any address, but readers stay at the published version's URL until the
draft is published.

**A parent readers do not read.** With tree URLs a node's URL holds its parents' addresses. A parent
with no version readers read (never published, taken down, not released yet, expired) still gives
its segment, by the address of its draft, else of an archived version. So a published page under it
is at its URL already, the one it keeps when the parent goes live, and the one its address is
checked for. The parent itself is found at no URL meanwhile. Each page's own publication decides
whether it is served: taking a section down does not take down the pages below it.

### Address uniqueness

You give a node its address with `db.UpdateAddress` ([§4](#4-marker-properties)). When the
transaction commits, the store does two things to it:

- **It normalizes it.** Upper case becomes lower case, and only `a`–`z`, `0`–`9`, `-`, `_` and `/`
  are kept: `"Sony X90!"` becomes `"sonyx90"`, and `"Ærø"` becomes `"r"`. Make a slug yourself first
  if the name has spaces or letters outside English.
- **It makes the URL unique.** If another node already has the URL the address gives, the store adds
  a number (`info-2`, then a number from higher ranges) until it is free, and writes that address on
  the node. A collision is never an error, and the same node gets the same number each time.

The check counts drafts: a page never published is compared, and counts against others, by its
draft's address. A version is checked when its values are written, and again when it is published,
as an address a draft was given may have been taken since by a page that went live first.

`WillAddressResultInUniqueUrl(node, address)` asks the manager the same question without writing;
ask it in an editor before saving. With tree URLs, a node not yet in the tree cannot be checked, as
its URL is not known: its address goes in unchecked and is checked at a later write of the node. So
with tree URLs, set the address of a new node once the relation to its parent is committed.

To address many nodes at once, such as a copied branch, use `SetAddresses`. It checks them in one
transaction. Give parents before their children: then each node is compared with its siblings
alone, so a branch of thousands costs about one full check.

```csharp
var td = new TransactionData();
// (node, address, keep the address in step with the name); null leaves that part as it is
td.SetAddresses(branch.Select(n => (n.Id, (string?)n.Slug, (bool?)null)));   // top first
db.Execute(td);
```

**After a move**, check again. A move changes a relation, not the node, so nothing is checked, yet
with tree URLs the node's URL is another. `CheckAddresses` checks the nodes' own addresses where
they now are, in every culture each has a version in, whatever the transaction's context reads,
and writes only those that had to change. Of a branch moved whole, its top is enough.

```csharp
db.RemoveRelation<Page>(oldParent, p => p.Children, page.Id);
db.AddRelation<Page>(newParent, p => p.Children, page.Id);
var td = new TransactionData();
td.CheckAddresses([page.Id]);
db.Execute(td);
```

It can go in the transaction that moves the node, after the links:
`db.CreateTransaction()` has `CheckAddresses` too. `db.Datastore.IsUrlParentRelation(relationId, out var
parentIsSource)` says whether a link of a relation moves a page at all.

An address may hold slashes (`2026/story`), and is then several segments of the URL. Such a node is
found by its URL, but the check compares addresses a level at a time, so it does not see a clash
between `2026/story` under one node and `story` under a child `2026` of it. Keep to one segment per
node where both can occur.

### An address that follows the name

A node can have its address kept in step with its name (`IName.Name`). Mark it with
`db.UpdateAutoAddress(node, true)`, or the third value of `SetAddresses`:

```csharp
td.SetAddresses([(page.Id, "spring-sale", true)]);   // the address now, and the mark
```

While a version is marked, a write that changes its name gives it the address made from the new
name, `UrlUtil.ToSlug(name)` (`"Blåbær & Øl"` is `"blabaer-ol"`), and then makes it unique as any
address. Turning the mark on makes the address from the name at once. A write that itself gives an
address keeps that address. The mark is a version's own: a draft follows its name while the
published version keeps its URL.

The store takes the mark off a version **when it is first published** in its culture: from then on
its address is a URL others may have kept, and a rename leaves it alone. Turn the mark on again and
it follows the name from then on, through later versions too. A node without revisions is published
from the start, so its mark stays until you take it off. `NodeMeta.AutoAddress` reads the mark.

> **Do not put `UniqueValues = true` on an address property** unless your URLs are flat. It demands
> addresses that are unique in the whole database, which tree URLs do not need: two `info` pages under
> different parents are fine, and the constraint would reject the second one.

### Page URL formats

`UrlFormat` decides how a page URL looks. The examples are all the same node: address `info`,
ancestors `tv/sony-x90`, internal id `1042`, public id `9c1b2a3d-4e5f-6071-8293-a4b5c6d7e8f9`.

| `NodeUrlFormat` | Example URL | Resolved by |
| --- | --- | --- |
| `OnlyAddress` (the default) | `/tv/sony-x90/info` | the path |
| `IntOrAddress` | `/tv/sony-x90/info`, or `/1042` without an address | path, else id |
| `GuidOrAddress` | `/tv/sony-x90/info`, or `/9c1b2a3d-4e5f-6071-8293-a4b5c6d7e8f9` | path, else id |
| `EncodedGuidOrAddress` | `/tv/sony-x90/info`, or `/PSobnF9OcWCCk6S1xtfo-Q` | path, else id |
| `IntAndAddress` | `/1042/tv/sony-x90/info` | the id alone |
| `GuidAndAddress` | `/9c1b2a3d-…-a4b5c6d7e8f9/tv/sony-x90/info` | the id alone |
| `EncodedGuidAndAddress` | `/PSobnF9OcWCCk6S1xtfo-Q/tv/sony-x90/info` | the id alone |
| `OnlyInt` | `/1042` | the id |
| `OnlyGuid` | `/9c1b2a3d-4e5f-6071-8293-a4b5c6d7e8f9` | the id |
| `EncodedGuidOnly` | `/PSobnF9OcWCCk6S1xtfo-Q` | the id |

The encoded forms are the public Guid in URL-safe Base64, 22 characters long
(`DefaultUrlManager.EncodeGuid` and `TryDecodeGuid`). The `…AndAddress` formats find the node by its
id alone, so the readable part is decoration: a URL keeps working after a rename, and duplicate
addresses get no number added.

### Prefixes

| Option | Applies to | Example |
| --- | --- | --- |
| `PrimaryBaseAddress` | every URL, pages and assets, outermost | `/app` → `/app/tv/sony-x90` |
| `BaseAddressPages` | page URLs, after the primary base | `/content` → `/app/content/tv/sony-x90` |
| `BaseAddressAssets` | asset URLs, after the primary base | `/files` → `/app/files/assets/…` |
| `IncludeTrailingSlash` | page URLs | `/tv/sony-x90/` |

A base can be a path (`/app`) or include scheme and host (`https://www.site.com`), which makes those
URLs absolute. A page or asset base with its own host replaces the primary base, so assets can come
from a CDN while pages keep a path prefix. Incoming URLs are matched by their path, so the absolute
and the relative form both resolve.

### 18.1 Asset URLs: files, variants and deeplinks

An asset URL points at a file property, a converted variant of it, or a deeplink into embedded
content. It carries a **token** that the store encodes and reads; the URL manager only decides where
the token goes. The defaults:

```text
/assets/{token}/sentrum.jpg                     a file
/assets/{token}/sentrum.webp                    a converted variant
https://cdn.example.com/assets/{token}/…        with BaseAddressAssets = "https://cdn.example.com"
```

The file name at the end only gives a download a sensible name.

| Option | Meaning |
| --- | --- |
| `AssetUrlStyle` | `AssetRoot` (default), or `UnderPageUrl`: on the owner's page URL, `/tv/sony-x90/sentrum.jpg?asset={token}`. |
| `AssetUrlRoot` | The asset root. Default `/assets/`. |
| `AssetUrlParamName` | The query parameter that carries the token with `UnderPageUrl`. Default `asset`. |
| `PropertyPathFormat` | How the *target* is written: which file property of which node (`PropertyPathUrlFormat`). |
| `AssetUrlFormat` | How the *adjustment* is written: size, crop, format, quality (`AssetUrlFormat`). |
| `AssetUrlSignatureKey` | A `Guid`. When set, asset URLs are signed, and edited ones stop working. |

Both formats are `Encrypted` by default, which keeps everything inside the token. `QueryParameters`
and `FriendlyShortString` take it out into the URL. With `UnderPageUrl`, a friendly format is
written as query parameters, since the path is the page's:

```text
Encrypted            /assets/aEQL7Rt7YbRadQ4Qhkmg…/sentrum.webp
AssetUrlFormat = QueryParameters
                     /assets/pXy9…/sentrum.webp?f=webp&w=1200&h=630&q=80
AssetUrlFormat = FriendlyShortString
                     /assets/pXy9…/fwebpw1200h630q80/sentrum.webp
PropertyPathFormat = QueryParameters
                     /assets/sentrum.webp?pn=Photo&pid=1042&w=1200&h=630
PropertyPathFormat = FriendlyShortString
                     /assets/Photo-1042/w1200h630/sentrum.webp
```

`pn` is the property's CodeName and `pid` the node's id (the internal one when the path has it, else its Guid; the `Photo-1042` form always has the internal one). A readable target works only for
plain node properties, not deeplinks into embedded content, and needs a readable adjustment too.

Readable URLs can be edited by hand, so anyone who sees one file can ask for other variants of it, or
for another file. `AssetUrlSignatureKey` closes that: every asset URL then carries a `sig` parameter
over the token, the target and the adjustment, and an edited URL is refused, like a URL that never
existed. Use a stable secret, such as the container id, since URLs handed out stop working when the
key changes.

```text
/assets/Photo-1042/w1200h630/sentrum.webp?sig=k7QmXn4…
```

**Caching.** A variant is converted once and kept, however it is asked for. Asset URLs carry a
version (a `v` parameter in the readable formats), so `FileHandler` lets browsers and CDNs keep a
ready response for 30 days. The version changes whenever what the URL serves would: with the file's
content, with the picture's own defaults that the request uses (crop mode, background, focus point)
or a video's poster frame, with *Delete converted files* in the admin UI, and, for adaptive
variants, with `ImageDefaultFormat` and `ImageDefaultQuality`. So build URLs when you render, never
store them: browsers and CDNs may hold an old URL's response for 30 days.

`GetUrl` with an adjustment throws for an empty file value; test `IsEmpty` first.

#### Image variants adapt by default

`FileAdjustmentImage.RequestedFormat` defaults to `FileFormat.Image`, an adaptive format resolved per
file when the request is served:

- No adjustments at all: the original file, unconverted. Except an OpenRaster file, which no browser
  shows: its merged image is converted.
- A GIF at its own size with no other changes: the original GIF, so animation and palette survive.
- A resized or edited GIF: an animated WebP when the default format is `WebP`, else a GIF. Every
  frame is adjusted, so the animation survives either way.
- Everything else: `ImageDefaultFormat` (`Jpeg`, `WebP` or `Png`; default `Jpeg`) at
  `ImageDefaultQuality` (default 85), unless the request names a quality.

So `?w=1200` alone is a complete request, and switching the whole site to WebP is one setting
([§12.1](#121-every-setting-in-relatudedbjson)). A format you name explicitly always wins.

### 18.2 Links inside HTML and Markdown

A link in a rich-text field must survive a rename of the page it points at. So properties marked
`StringValueType.HTML` or `Markdown` (`[HtmlProperty]` is the short form) store links in an id-based
form, never as public URLs:

```html
<!-- what is stored -->
<p>Read about the <a href="rdb:nARQvAABE">Sony X90</a>.</p>

<!-- what every read returns -->
<p>Read about the <a href="/tv/sony-x90/info">Sony X90</a>.</p>
```

This happens by itself, on every write and every read, in HTML inside embedded nodes too. The
store looks at `href` and `src` attributes in HTML and at link targets (`](…)`) in Markdown. A
token names the node by its public Guid, so it holds when the database is copied to another
instance. A token whose target is deleted reads as `href="#"`, and the stored value keeps the token.

- **Pages, files and file variants** become tokens. A variant's adjustment goes into the token.
- **Only this site's URLs** are resolved: paths from the root (`/tv/sony-x90`), and URLs whose host is
  the site's (a domain's host, the host of an absolute base address, or one in `OwnHosts`). Another
  site's URL stays as written, even if its path matches a page here. So does a relative path (`info`),
  as the store does not know which page the value is on, and so do anchors, `mailto:`, `tel:`,
  `javascript:` and `data:`, and a URL that resolves to nothing.
- **The query and fragment are kept:** `/tv/sony-x90?tab=specs#reviews` is stored as the token
  followed by `?tab=specs#reviews`. A file's query is part of its address, so only its fragment is
  kept (`#page=3`).

For content you handle yourself, `db.Datastore.ExternalizeContentLinks(html)` turns tokens into URLs
and `db.Datastore.InternalizeContentLinks(html)` turns URLs into tokens. An editor can also work
with tokens directly:

```csharp
string pageLink = db.GetContentLink(venue.Id);   // "rdb:…", to use as an href
string picture  = db.GetContentLink(venue.Photo.PropertyPath!, new FileAdjustmentImage { Width = 800 });
if (db.TryParseContentLink(pageLink, out var target)) { … }   // what a token points at
```

### Writing your own manager

When the built-in options do not fit, write a URL manager. Derive from `UrlManagerBase`, which brings
the whole asset side, signing included, and write the page side:

```csharp
public class PageUrlManager : UrlManagerBase {
    public override void Initialize(IDataStore store) { … }

    // outbound: the URL of a node, or null when it has none
    public override string? TryGetUrl(NodeMeta meta, bool absolute) { … }

    // inbound: every node this URL could mean, best first
    public override NodeKeyWithCulture[] GetMatches(string completeUrl) { … }

    // may this node have this address?
    public override bool WillAddressResultInUniqueUrl(NodeKey node, Guid cultureId, string address) { … }
}
```

Security is not the manager's job. `GetMatches` returns candidates whatever their publication or
access, and the store filters them through the `QueryContext`: that is how one URL shows a draft to
an editor and nothing to an anonymous visitor. Tokens are not its job either: files, variants and
deeplinks arrive encoded, and the manager only places them.

Optional overrides:

- `GetMatches(completeUrl, nowUtc)`, which the store calls with the context's time. Override it if
  you read nodes to match a URL, so a page released by that time (`QueryContext.Now`) is found.
- `IsOwnUrl(url)`, which says which URLs in HTML are the site's
  ([§18.2](#182-links-inside-html-and-markdown)).
- `IsParentRelation(relationId, out parentIsSource)`, which says whether URLs are built along a
  relation. The admin UI checks a page's address again when such a link is changed
  ([Address uniqueness](#address-uniqueness)). A manager that wraps another passes it on.
- `IUrlManagerBatch`, which lets `SetAddresses` compare a node with its siblings only.

### The middleware that serves it

A site on Relatude.DB.Web needs none of this: `MapRelatudeWeb()` serves its pages and files
([chapter 41](#41-answering-a-request)). Without it, nothing maps an endpoint for these URLs: you
add a middleware. It is about thirty lines around `TryParseUrlForContent` and
`FileHandler.HandleFileAsync`:

```csharp
public class RelatudeDBMiddleware(RequestDelegate next) {
    public async Task Invoke(HttpContext http, IRelatudeDB relatude) {
        if (RelatudeDBRuntime.IsReady) {
            // scheme and host included, so domain routing can see them
            var url = http.Request.Scheme + "://" + http.Request.Host
                    + http.Request.Path.Value + http.Request.QueryString;
            // firstInQueue: a browser waits, so this goes ahead of background conversions
            if (relatude.AdminDB.TryParseUrlForContent(url, out var content, firstInQueue: true)) {
                var result = content.Id.Target switch {
                    UrlTarget.Property or UrlTarget.PropertyAdjusted
                        => await FileHandler.HandleFileAsync(http, content.Stream, content.FileName,
                               content.Attachment, content.ContentType, content.Cacheable),
                    UrlTarget.Node or UrlTarget.EmbeddedNode => RenderPage(http, content),
                    _ => null,
                };
                if (result != null) { await result.ExecuteAsync(http); return; }
            }
        }
        await next.Invoke(http);
    }
}
```

Register it after the static files. A URL manager can own `/`, so the middleware sees every request
that gets that far:

```csharp
app.UseDefaultFiles();
app.UseStaticFiles();
app.UseMiddleware<RelatudeDBMiddleware>();
app.UseRelatudeDB();
```

Five things in the middleware matter:

- **The store you parse with decides what is served.** `AdminDB` reads as the master admin, which
  skips access checks: every published page and file is served to anyone. Where content has read
  access, parse with a store in the visitor's context, such as
  `relatude.AsUser(userId)` or `relatude.AsAnonymous()`, and a page the visitor may not read is not
  found. Each of them reads in one culture (none unless you pass a culture code), as described in
  [chapter 29](#29-cultures-visibility-and-scoped-stores).
- **Keep the `IsReady` check.** The store opens in the background, and requests that arrive before
  it is open would throw instead of passing on.
- **Pass scheme and host, not just the path.** Domain routing needs the host, and an asset token can
  be in the query string.
- **Other requests go on to `next`.** `TryParseUrlForContent` returns `false` for URLs that are not
  the store's, so a tampered asset URL ends as a plain 404.
- **Rendering pages is up to you.** For `UrlTarget.Node` and `EmbeddedNode` you get
  `content.NodeData`, and `content.Id.CultureCode` names the culture the URL matched. Return `null`
  to pass the request on to MVC or Razor Pages.

`FileHandler` answers a `Range` request with `206 Partial Content` when the stream can seek, as a file
on local disk can; video and audio players need that. A file in blob storage or in a single-file
store is served whole. If your web layer parses URLs before it decides what serves them, call
`TryParseUrl` once and then `GetUrlContentAsync(keys)`, rather than parsing twice.

---
---

# Part III — Querying

## 19. Query anatomy

You build a query with the `IQueryOfNodes<TNode, TInclude>` builder and run it with `Execute()`:

```csharp
var result = db.Query<IEvent>()                                 // entry point
               .Where(e => e.Status == EventStatus.Published)   // filter
               .WhereSearch("jazz quartet")                     // search
               .Include(e => e.Venue)                           // eager loading
               .OrderBy(e => e.StartsUtc)                       // sort
               .Page(0, 20)                                     // page
               .Execute();                                      // run
```

The calls apply in the order you write them, as in LINQ: filter, then sort, then page. Nothing runs
until you call `Execute()`, `ToList()`, `ToArray()`, `Count()` or a single-row helper. **Use the
builder methods, not LINQ on the result.** The builder's `Where` runs in the engine against the
indexes. LINQ on a result filters nodes already loaded into your process.

A query is text underneath. The builder turns each call, lambdas included, into the text form of
the query language ([§20](#the-query-as-text)), and the values you use become parameters.
`query.ToString()` shows that text, which is the quickest way to see what a query asks.

### Queries are immutable

As in LINQ, every operator returns a **new** query and leaves the original unchanged. You can keep a
base query, share it between threads and branch from it:

```csharp
var published = db.Query<IEvent>().Where(e => e.Status == EventStatus.Published);

var upcoming = published.Where(e => e.StartsUtc > DateTime.UtcNow);   // a new query
var total    = published.Count();                                     // 'published' is unchanged
```

So `q.Where(...)` on a line of its own does nothing: write `q = q.Where(...)`. The operators are
marked `[Pure]`, so code analysis rule CA1806 flags a discarded result (make it a warning with
`dotnet_diagnostic.CA1806.severity = warning` in `.editorconfig`). The facet, pivot, group and
search builders work the same way.

### Heavy queries, and stopping one

Queries run side by side, and a query that reads many nodes from disk does not hold up writes. A
query sees the database as it was when it started.

To stop a query, give its context a cancellation token. The query throws an
`OperationCanceledException` at its next check:

```csharp
using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
var ctx = QueryContext.Default.WithCancellation(cts.Token);   // or HttpContext.RequestAborted
var result = db.Query<IEvent>(ctx).Where(e => e.Description.Contains("jazz")).Execute();
```

Set the token last, after the context's other settings. `MaxQueryDurationInSeconds`
([§12.1](#121-every-setting-in-relatudedbjson)) stops every query that runs longer, with a
`TimeoutException`; it is 0, no limit, by default. A query that reads more nodes from disk than
`WarnWhenQueryReadsNodesFromDisk` (100 000 by default) is noted in the system log: page it, or
filter on indexed properties. The admin UI's Query page has a Stop button.

A query waits for a running transaction to finish, and the wait counts toward both limits. To show
"busy" rather than wait, set `WithLockWait`, also last. A query that cannot start in time throws
`StoreBusyException` (a `TimeoutException`) and has read nothing. Zero does not wait at all.

```csharp
var ctx = QueryContext.Default.WithLockWait(TimeSpan.FromMilliseconds(100));
try {
    count = db.Query<IEvent>(ctx).Count();
} catch (StoreBusyException) {
    count = null;   // a transaction is running: show "unknown" and ask again later
}
```

### Entry points

```csharp
IQueryOfNodes<object, object> Query(QueryContext? ctx = null);     // all nodes, untyped

IQueryOfNodes<T, T> Query<T>(QueryContext? ctx = null);
IQueryOfNodes<T, T> Query<T>(Guid id, QueryContext? ctx = null);
IQueryOfNodes<T, T> Query<T>(int id, QueryContext? ctx = null);
IQueryOfNodes<T, T> Query<T>(NodeKey id, QueryContext? ctx = null);
IQueryOfNodes<T, T> Query<T>(IEnumerable<Guid> ids, QueryContext? ctx = null);
IQueryOfNodes<T, T> Query<T>(Expression<Func<T, bool>> expression, QueryContext? ctx = null);
IQueryOfNodes<T, T> Query<T>(T node, QueryContext? ctx = null);          // one node, e.g. to traverse from

IQueryOfNodes<object, object> QueryType(Guid nodeTypeId, QueryContext? ctx = null);
IQueryOfNodes<object, object> QueryType(string typeName, QueryContext? ctx = null);
IQueryOfNodes<T, T> QueryRelated<T>(Guid propertyId, Guid nodeId, QueryContext? ctx = null);
```

`Query<T>()` matches every node of type `T` **and of its subtypes**; narrow it with `WhereTypes`
([§20](#20-filtering-with-where)). So a query over an interface that many types share reads them
all through one index. `IName` is the common case: every named type inherits it, so this lists
users, groups and your content by name in one query:

```csharp
var named = db.Query<IName>().OrderBy(n => n.Name).Page(0, 50).Execute();
```

`Query<T>(ids)` returns the nodes of those ids that exist and leaves the others out, without an
error. `QueryRelated<T>` starts from the nodes one node holds in a relation end; it is what a many
end's `Query()` calls ([§23](#23-relation-filters)). `QueryType` is for tooling that has only a
type name or id.

### Executing

```csharp
ResultSet<IEvent> rs = query.Execute();
ResultSet<IEvent> rs = await query.ExecuteAsync();
List<IEvent> list    = query.ToList();       // also ToArray(), ToListAsync(), ToArrayAsync()

IEvent? one   = query.FirstOrDefault();      // also FirstOrDefaultAsync()
IEvent  first = query.First();               // also FirstAsync()
IEvent  only  = query.Single();              // throws unless exactly one matches

if (query.TryGet(out var ev)) { … }          // false for none, throws for more than one
```

`TryGet` is the safe way to read something you expect at most once. `First`, `FirstOrDefault` and
`Single` add a `Take` to the query, so they read one or two nodes, not the whole result. To count,
use `Count()` ([§27](#27-aggregates)); to get ids, `SelectId()`
([§24](#when-you-only-need-ids)). Neither loads a node.

---

## 20. Filtering with Where

```csharp
// Expressions: the everyday tool
db.Query<IEvent>().Where(e => e.Price <= 500m && e.Status == EventStatus.Published);

db.Query<IVenue>().Where(v => v.Capacity > 500 && v.CountryCode == "NO");

db.Query<IEvent>().Where(e => e.Title.StartsWith("Winter"));   // a range of the value index

db.Query<IEvent>().Where(e => e.StartsUtc > DateTime.UtcNow
                           && e.StartsUtc < DateTime.UtcNow.AddDays(30));

// By id: one, or several (ids that do not exist are left out)
db.Query<IVenue>().Where(venueId);
db.Query<IVenue>().Where(new[] { id1, id2, id3 });

// One of several values
db.Query<IVenue>().WhereIn(v => v.CountryCode, new[] { "NO", "SE", "DK" });

// Only some node types (useful after Query() or a shared interface)
db.Query().WhereTypes(new[] { typeof(IVenue), typeof(IEvent) }, includeDescendants: true);

// By the node's own dates, on any type
db.Query<IEvent>().WhereMeta(m => m.ChangedUtc > since);

// The lambda as a string, for REST endpoints and tooling
db.Query<IVenue>().Where("v => v.Capacity > 500");
```

Chained `Where` calls are combined with AND:

```csharp
db.Query<IEvent>()
  .Where(e => e.Status == EventStatus.Published)
  .Where(e => e.Price == 0)
  .Execute();
```

`WhereMeta` takes only `CreatedUtc` and `ChangedUtc`
([Querying by the node's own dates](#querying-by-the-nodes-own-dates)). Filters by culture and
publication (`WhereCulture`, `WhereCultureFallback`, `WhereHidden`, `WherePublishedIn`) are in
[§29](#29-cultures-visibility-and-scoped-stores).

> Declare every property you filter, sort or facet on with `Indexed = true`. A filter on a property
> without an index still gives the right answer, but it checks the nodes one by one. Joined with `&&`
> to conditions that have an index, it checks only the nodes those leave, unless the context reads
> unpublished content or selected revisions: the indexes hold what is published, so there every
> condition is checked on the nodes.

### What a lambda can say

The lambda is not run in your process. It is translated into the query language and evaluated by
the engine, so only what the language knows works:

| In the lambda | Example |
|---|---|
| Comparisons, `&&`, `\|\|`, `!` | `v.Capacity >= 200 && !v.IsAccessible` |
| Arithmetic, and one property against another | `v.Capacity / 2 > 300`, `a.Price > a.Cost` |
| Enums | `e.Status == EventStatus.Published` |
| Dates and a range | `e.StartsUtc.InRange(from, to)` |
| A string's start, or a part of it | `e.Title.StartsWith("Winter")`, `e.Title.Contains("jazz")` |
| An element of an array property | `e.Tags.Contains("outdoor")` |
| A radius, a distance | `v.Location.IsWithin(oslo, 5_000)` ([§22](#22-geo-queries)) |
| A search in one property | `e.Title.MatchesSearch("jazz")` ([§21](#21-text-and-semantic-search)) |

Anything in the lambda that does not depend on the node is worked out once, in your process,
before the query runs: `DateTime.UtcNow.AddDays(30)`, a captured variable, a method of your own
called on values you have. It goes to the engine as a typed parameter, so a `decimal` stays a
`decimal` and a `DateTime` a `DateTime`. Give dates in UTC: a stored `DateTime` is UTC, and a
value is read as UTC whatever its `Kind`.

What depends on the node must be in the table. `e.Title.ToLower()`, `e.Title.EndsWith("x")` or a
method of your own called with `e` cannot be translated, and the query throws when it runs, not
when you build it. Relations are filtered with `WhereRelates` and its siblings
([§23](#23-relation-filters)), not in the lambda.

### Strings and case

String comparisons in a query are ordinal: `==`, `StartsWith` and `Contains` match case and
accents exactly. Passing a `StringComparison` other than `Ordinal` throws. For a match that ignores
case, choose one of these:

- Store the value normalised, with `CaseTransform = CaseTransform.ToLowerCase` on the property
  ([Strings](#strings)), and lower-case what you compare it with.
- Search the words instead: the word index holds words in lower case, so `WhereSearch`, or
  `MatchesSearch` on a property with `IndexedByWords = true`, finds "Jazz" for "jazz"
  ([§21](#21-text-and-semantic-search)).

`StartsWith` on an indexed property reads one range of the value index. `Contains` on a string
cannot narrow to a range: it tests each distinct value of an indexed property, and each node
otherwise. For words in a long text, search rather than `Contains`.

### The query as text

Every query has a text form, the language the builder writes for you. Tooling uses it directly:
`Where(string)`, the HTTP query endpoint, the admin UI's Query page, the command line tool
([§31](#running-queries)) and GraphQL views ([§33](#33-graphql-endpoints)). It starts with the
type's code name and chains the same methods:

```text
IEvent.Where(e => e.Price < @maxPrice && e.Status == 1).OrderBy(e => e.StartsUtc).Page(0, 20)
```

Run it with its parameters:

```csharp
var json = await db.EvaluateForJsonAsync(
    "IEvent.Where(e => e.Price < @maxPrice).OrderBy(e => e.StartsUtc).Page(0, 20)",
    [new Parameter("@maxPrice", 500m)]);
```

In the text, strings go in double quotes, enums are written as numbers, and the node's own dates
are `e._createdUtc` and `e._changedUtc`. A literal number has no type of its own until the engine
sees what it is compared with. **Pass decimals, dates and anything a user typed as parameters**:
the value keeps its exact type, and user input never becomes part of the query's text.

---

## 21. Text and semantic search

Relatude.DB has BM25 keyword search and vector (semantic) search built in. There are two ways to
use them: `WhereSearch` keeps the nodes that match, like any filter, and `Search` ranks them. Use
`WhereSearch` when you sort the result yourself, and `Search` for a page of results best first.

`semanticRatio` says how much each kind counts: `0.0` is keyword only, `1.0` is vector only, and
values between use both. Vector search needs an AI provider for embeddings
([`AISettings`](#aisettings--embeddings-completions-and-the-vector-index)); without one, searches
are keyword only.

### `WhereSearch` — search as a filter

`WhereSearch` keeps the matching nodes and returns a node query you can keep building on:

```csharp
var results = db.Query<IEvent>()
                .WhereSearch("outdoor jazz festival", semanticRatio: 0.5)
                .Where(e => e.Price < 800m)
                .OrderBy(e => e.StartsUtc)
                .Page(0, 20)
                .Execute();
```

As a filter, a ratio between 0 and 1 keeps the nodes that either kind finds: the words' matches
and the meaning's matches together. The ratio weighs nothing here, as nothing is ranked. Without an
`OrderBy` the result is in no particular order.

### `Search` — search as ranking

`Search` returns ranked hits, each with a score and a text sample. Use it for a search results page:

```csharp
var hits = db.Query<IEvent>()
             .Where(e => e.Status == EventStatus.Published)   // filter first
             .Search("live electronic music", semanticRatio: 0.7)
             .Page(0, 20)
             .Execute();

foreach (var hit in hits)
    Console.WriteLine($"{hit.Score:0.00} {hit.Node.Title}: {hit.Sample.FormatSample("<b>", "</b>")}");
```

Put every filter before `Search`: it ends the node query, and what it returns
(`QueryOfSearch<T, TInclude>`) has only `Page(pageIndex, pageSize)` and `Top(count)`. It has no
`Take`, `Skip`, `OrderBy` or `Include`. The page is cut from the ranking after the filters, so
page 2 continues page 1. `Execute()` gives a `ResultSetSearch<T>`, a result set of
`SearchResultHit<T>` with `Node`, `Score` and `Sample`; its `TotalCount` is every hit.

### Search settings

Both methods take the same optional settings after the text. Leave one out (or pass `null`) for its
default:

| Setting | Default | Meaning |
|---|---|---|
| `semanticRatio` | The AI settings' `DefaultSemanticRatio`, else `0.5`; `0` without an AI provider | Share of vector search |
| `minimumVectorSimilarity` | The AI settings' `DefaultMinimumSimilarity`, else `0.34` | How close in meaning a node must be to count as a vector hit, from 0 to 1. Raise it when meaning finds too much |
| `orSearch` | `false` | `false`: every word must match. `true`: any word may |
| `maxWordsEvaluated` | no limit | How many index words a wildcard or fuzzy term may expand to |
| `maxHitsEvaluated` (`Search` only) | no limit | Stop ranking after this many hits; the result is then `Capped` |

The search text is words, matched without regard to case. A word may carry an operator for the
keyword side (the vector side gets the plain words):

| In the text | Matches |
|---|---|
| `jazz` | the word |
| `jaz*` | words that start with `jaz` |
| `*azz` | words that contain `azz`, on a property with `InfixSearch = true` |
| `jaz~` | words spelled close to `jaz` |

Words shorter than the property's `MinWordLength` or longer than its `MaxWordLength` are left out of
both the index and the search.

### Stop words and replacements

A database can leave words out of its word indexes and its searches (stop words), and have a search
look for other words than the ones typed (replacements). Both are set on the store, which keeps them
with its indexes:

```csharp
var words = SearchWords.Parse(
    "en: the, and, of\nnb: og, er",       // stop words, a language a line
    "bike, bicycle\ncolour => color");    // replacements, a rule a line
db.Datastore.SetSearchWords(words);
```

- A stop word is neither indexed nor searched for, with or without `*` or `~`: `the boats` finds
  what `boats` finds. It is found nowhere, in names either, so keep the lists short.
- A list is a language's (`en`, `nb-NO`), and a line naming no language, or `*`, is every
  language's. An index of a culture leaves out the lists of its culture's language; the one index a
  database has otherwise leaves out all of them. A database gets an index per culture with
  `CultureSensitiveTextIndex`, and a culture-sensitive property has one too.
- `bike, bicycle` has a search for either word find both. `colour => color` has a search for the
  first look for the second alone. Replacements change searches only, never what is indexed.
- Words are in force at once. A stop word added is left out of searches at once and of what is
  indexed from then on. One taken off stays left out until the word indexes are made again, as they
  lack it for everything indexed meanwhile: `GetSearchWords().StillLeftOut` lists those.
- `db.Datastore.RebuildWordIndexes()` makes every word index again from the stored text, with the
  stop words as they are. Nothing reads or writes while it runs. It takes a callback that is told
  the share done, from 0 to 1.

`GetSearchWords()` answers the words in force and how the indexes stand to them. A site on
Relatude.DB.Web keeps the two texts on its installation node
([The page model](#39-the-page-model)).

### What actually gets searched

`WhereSearch` and `Search` look in each node's text index:

- A node type is in it when it has `[Node(TextIndex = BoolValue.True)]`, or every type is when
  `EnableTextIndexByDefault` is on ([§12.1](#121-every-setting-in-relatudedbjson)). `SemanticIndex`
  does the same for the vector index, and a type in the vector index is in the word index too.
  Subtypes inherit both. A node of a type in neither is never found by a search.
- A site's home page inherits the collections' `TextIndex = BoolValue.False`, so it is searched only
  with `[Node(TextIndex = BoolValue.True)]` of its own, as the one in the `csharp_web_mvc` template has.
- Every property goes in except those with `ExcludeFromTextIndex = true`. Dates, booleans, guids,
  coordinates and float or byte arrays are out by default; numbers and the text extracted from files
  are in. `TextIndexBoost` adds a property's text that many extra times.
- `[RelationProperty(TextIndexRelatedName = true)]` adds the related nodes' names (`IName.Name`), so
  a venue can be found by the names of its events.
- The index holds published values, in the version a reader with no culture gets. A draft's words
  are not found, and in a culture you find that culture's words only with `CultureSensitiveTextIndex`
  on ([§29](#29-cultures-visibility-and-scoped-stores)).
- Text is indexed in the background after a write, so a node is found shortly after it is saved,
  not at once, unless the type has `InstantTextIndexing` (or `EnableInstantTextIndexingByDefault`).

**A search that finds nothing.** A search of types without a text index is no error: it answers
nothing. The database's log then says why, once a type: *A text search of Trip finds nothing. Trip has no
text index…* The admin UI names the types a search passed by under an empty result, each a link to the
type in the data model. Its search box at the top finds nodes by their names as well, which needs no text
index. The agents' `query` tool
([The running application as an AI agent's tools](#the-running-application-as-an-ai-agents-tools)) names them too.
Turn a type's text index on, by the setting or in code, and the nodes it has already are indexed in the
background from the next open.

`IndexedByWords` and `IndexedBySemantic` give one string property an index of its own. Search that
property alone with `MatchesSearch`. It is an ordinary predicate, so it combines with `||` and `!`:

```csharp
db.Query<IEvent>().Where(e => e.Title.MatchesSearch("jazz") || e.Price == 0).Execute();
```

> The vector engines (in-memory, IVS and HNSW) are compared in the
> [vector index benchmarks](vector-matrix.html).

---

## 22. Geo queries

A radius filter is an ordinary `Where` clause. `GeoCoordinate.IsWithin(center, meters)` uses the
property's index when it has `Indexed = true`:

```csharp
var oslo = new GeoCoordinate(59.9139, 10.7522);

// Accessible venues within 5 km of Oslo central
var nearby = db.Query<IVenue>()
               .Where(v => v.Location.IsWithin(oslo, 5_000))
               .Where(v => v.IsAccessible)
               .Execute();
```

### Sorting by distance

Sort by `DistanceTo` in the query. Nodes with no location come last:

```csharp
var closest = db.Query<IVenue>()
                .Where(v => v.Location.IsWithin(oslo, 10_000))
                .OrderBy(v => v.Location.DistanceTo(oslo))
                .Take(10)
                .Execute();
```

The distance is worked out node by node, so filter by radius first to keep the set small.
`OrderBy(v => v.Location)` throws: coordinates are stored along a space-filling curve, and that
order means nothing to a reader.

### A widening search

```csharp
// The nearest venues: widen the radius until enough are found
IEnumerable<IVenue> FindNearest(NodeStore db, GeoCoordinate center, int wanted = 10) {
    ResultSet<IVenue> hits = null!;
    foreach (var radius in new[] { 1_000d, 5_000, 25_000, 100_000, 500_000 }) {
        hits = db.Query<IVenue>()
                 .Where(v => v.Location.IsWithin(center, radius))
                 .OrderBy(v => v.Location.DistanceTo(center))
                 .Take(wanted)
                 .Execute();
        if (hits.Count == wanted) break;
    }
    return hits;
}
```

### Things to remember about geo filters

- `GeoCoordinate.Empty` means "no location". It never matches `IsWithin`, and its distance to
  anything is infinite.
- Distances are great-circle metres over a mean Earth radius of 6 371 km, and `IsWithin` is exact.
- Without `Indexed = true` on the property, `IsWithin` checks the nodes one by one.

---

## 23. Relation filters

Filter nodes by what they are related to, without loading either side:

```csharp
// Events at a venue
db.Query<IEvent>().WhereRelates(e => e.Venue, venueId).Execute();

// Events not hosted by an organizer
db.Query<IEvent>().WhereNotRelates(e => e.Host, organizerId).Execute();

// Events at any of these venues
db.Query<IEvent>().WhereRelatesAny(e => e.Venue, new[] { id1, id2, id3 }).Execute();

// A relation declared on a subtype: name the subtype (a hypothetical IConcert : IEvent)
db.Query<IEvent>().WhereRelates<IConcert, object>(c => c.Performers, performerId).Execute();
```

Relation filters combine with any other filter:

```csharp
var affordable = db.Query<IEvent>()
                   .WhereRelates(e => e.Venue, venueId)
                   .Where(e => e.Price <= 300m)
                   .OrderBy(e => e.StartsUtc)
                   .Execute();
```

Or start the query from a relation property, which often reads most naturally:

```csharp
var soldOut = db.Get<IVenue>(venueId).Events
                .Query()
                .Where(e => e.Status == EventStatus.SoldOut)
                .OrderByDescending(e => e.StartsUtc)
                .Take(5)
                .Execute();
```

### What links to a node: the link index

A relation can be asked from either end. A reference cannot, and neither can a link in a text. For
those the database keeps a **link index**: for every published version of a node, the nodes it points
at through `Reference` and `References` properties, through the links, pictures and players of its
HTML and Markdown properties (inner nodes' too) and through the mirrors in its embedded lists, and the
addresses it links to.

```csharp
// The articles whose published versions link to a page, by a reference or in their text
var linking = db.Query<IArticle>().WhereLinksTo(pageId).Execute();

// The same for an address
var citing = db.Query<IArticle>().WhereLinksToUrl("https://example.com/report").Execute();

// Ids alone, of any type, and what a node itself links to
Guid[] sources = db.Links.To(pageId);
NodeLink[] links = db.Links.From(articleId);
foreach (var link in links) {
    // link.Kind: Reference, Link (an <a>), Source (a picture or player) or Mirror (an embedded item
    //            that shows another node's content)
    // link.Node: the node it points at, or link.Url: the address
    // link.PropertyId and link.Path: where in the node it is
}
```

`WhereLinksTo` combines with every other filter, and in the query language it is
`WhereLinksTo("<node id>")` and `WhereLinksToUrl("<address>")`. `db.Links.Urls()` lists the distinct
addresses linked to with how many nodes link to each, and `db.Links.TargetNodes()` the nodes linked to.

What to know about it:

- **Published versions only**, as with the search index. `db.Links.To` does not count a link that is
  only in a draft. `db.Links.From(id, revisionId)` reads a version itself, a draft too, so what a draft
  links to can still be asked.
- **Made with the search text**, by the same background task, so it is a moment behind a write.
  `db.Links.Status.Queued` says how much is waiting. Where a type's text is indexed at once
  (`InstantTextIndexing`), so are its links.
- **A link in a text is found by id** when it is a stored link (`rdb:…`, which the database writes for
  the site's own addresses), so renaming the target changes nothing. Any other address is kept as
  written, without its fragment, lower-cased in scheme and host.
- **Read access holds**: the sources answered are those the query's context reads.
- **Relations are not in it**. They have their own index and `WhereRelates`.
- `EnableLinkIndex` in the database's settings (*Index links*, on unless turned off) turns it off and
  on while the database runs. The jobs `reindex-links` and `clear-links` read every node again and
  empty it.

---

## 24. Eager loading: Include and Preload

`Include` and `Preload` load related nodes with the result, in the same round trip. Without them,
each relation you read costs a trip to the store, once per node in the result.

The two load the same way and differ only in how the related type is worked out. `Preload` takes a
relation end, a `Reference<T>` or a `References<T>` and finds the related node type from it.
`Include` takes the property as it is typed, so on a relation end it needs the related type named,
`Include<IEvent>(v => v.Events)`, before a `ThenInclude` can follow (below). For a one end or a
reference, prefer `Preload`.

What an end holds when it was not loaded:

| Property | Not included or preloaded |
|---|---|
| A many end | `foreach` loads the nodes when it starts; `Count()` and `Contains` read the relation index |
| A one end | `foreach` yields nothing; `Get()` and `TryGet` load the node |
| `Reference<T>`, `References<T>` | `foreach` yields nothing; `Get()` loads the nodes (a `Reference<T>` also has `TryGet`) |

```csharp
var events = db.Query<IEvent>()
               .Include(e => e.Venue)
               .Include(e => e.Attendees, top: 50)      // at most 50 attendees per event
               .Preload(e => e.Cover)
               .Execute();

foreach (var e in events) {
    var venue = e.Venue.Get();                  // already loaded
    foreach (var a in e.Attendees) { … }        // already loaded
    foreach (var img in e.Cover) { … }          // yields, because it was preloaded
}
```

### Going deeper: ThenInclude / ThenPreload

`ThenInclude` and `ThenPreload` load the next level, from the nodes the previous `Include` loaded.
When that `Include` names a relation end, give it the related node type, so the next level knows
what it starts from:

```csharp
var venues = db.Query<IVenue>()
               .Include<IEvent>(v => v.Events)             // venue → its events
               .ThenInclude(e => e.Attendees, top: 20)     // event → its attendees
               .Execute();
```

`.Preload(v => v.Events).ThenInclude(e => e.Attendees, top: 20)` loads the same, as `Preload`
finds `IEvent` itself. `ThenPreload` follows a one end or a reference:
`.Include<IEvent>(v => v.Events).ThenPreload(e => e.Cover)`.

### Filtering what gets included

Each of these methods also takes a filter on the related nodes. The filter applies before `top`, and
it **never changes the main result**, only what is loaded:

```csharp
var venues = db.Query<IVenue>()
               .Where(v => v.CountryCode == "NO")
               .Include(v => v.Events, e => e.StartsUtc > DateTime.UtcNow, top: 10)   // upcoming only
               .Execute();
```

Every venue in `NO` comes back, including those with no upcoming events.

### When you only need ids

`SelectId()` returns the ids without loading the nodes:

```csharp
Guid[] free = db.Query<IEvent>().Where(e => e.Price == 0).SelectId().ToArray();
```

### When you need a few values: Select

`Select` projects each node into the values you name, worked out in the engine. It ends the node
query, so filter before it. What it returns (`QueryOfObjects<T>`) can still be sorted and paged, and
counted with `Count()`:

```csharp
var rows = db.Query<IEvent>()
             .Where(e => e.Status == EventStatus.Published)
             .OrderBy(e => e.StartsUtc)
             .Page(0, 50)
             .Select(e => new { e.Title, e.StartsUtc, e.Price })
             .Execute();          // ResultSet of the anonymous type

foreach (var r in rows) Console.WriteLine($"{r.StartsUtc:d} {r.Title} {r.Price}");
```

A projection may compute (`e.Price * 1.25m`) and may select one value (`Select(e => e.Title)`).

---

## 25. Graph traversal and shortest path

Both work over **relations**, not references or embedded data.

### Traverse

`Traverse` walks a relation out from the current result, breadth first, and returns the nodes it
reaches. The current result is level 0, and you get every node whose shortest distance from it is
between `minLevel` and `maxLevel`. Cycles are safe.

```csharp
IQueryOfNodes<TProperty, TProperty> Traverse<TProperty>(
    Expression<Func<TNode, TProperty>> relationProperty,
    int maxLevel,
    int minLevel = 1,
    GraphDirection direction = GraphDirection.Default,   // or Reverse, or Both
    int? maxVisited = null);                             // a safety limit on wide graphs
```

`Default` follows the relation the way the property reads it and `Reverse` the other way. `Both`
treats it as undirected, and works only on a relation between nodes of the same types (a self
relation such as friends or a tree); on any other it throws. When the walk visits more nodes than
`maxVisited` (1 000 000 when you give none) the query throws rather than return part of the answer:
lower `maxLevel` or start from fewer nodes. The walk follows the relation as it is stored; the
query's context then decides which of the nodes reached you get back.

When the property is a relation end, as in this manual's model, name the node type you traverse to.
The result is an ordinary query of that type, so `Where`, `OrderBy`, `Count`, `Page`, `Include` and
`Facets` all chain after it:

```csharp
// Friends of Alice's friends, without her direct friends
var fof = db.Query<IAttendee>()
            .Where(aliceId)
            .Traverse<IAttendee>(a => a.Friends, maxLevel: 2, minLevel: 2)
            .Execute();

// The halls of a venue complex, at any depth
var halls = db.Query<IVenue>()
              .Where(complexId)
              .Traverse<IVenue>(v => v.Halls, maxLevel: 10)
              .Where(v => v.Capacity > 100)
              .OrderBy(v => v.Name)
              .Execute();
```

### ShortestPath

`ShortestPath` finds one shortest path between two nodes over a relation, counting steps:

```csharp
var path = db.Query<IAttendee>()
             .ShortestPath(a => a.Friends, fromNodeId: aliceId, toNodeId: zaraId, maxLevel: 6)
             .Execute();

if (path.Found)
    Console.WriteLine($"{path.Length} steps: " + string.Join(" → ", path.Nodes.Select(a => a.FullName)));
```

`Nodes` and `NodeIds` run from the first node to the last, both included. `Length` counts the steps.
When no path is found within `maxLevel` steps, or an id does not exist, `Found` is false and both
are empty. It also takes `direction` and `maxVisited`, as `Traverse` does. For one path without a
query, `db.ShortestPath<IAttendee, Friends.Peers>(aliceId, a => a.Friends, zaraId, maxLevel: 6)`
returns the same result.

---

## 26. Sorting, paging and result sets

```csharp
.OrderBy(Expression<Func<TNode, object>> expression, bool descending = false)
.OrderByDescending(Expression<Func<TNode, object>> expression)
.OrderByMeta(Expression<Func<NodeMeta, object>> expression, bool descending = false)   // m => m.ChangedUtc
.OrderByMetaDescending(Expression<Func<NodeMeta, object>> expression)
```

`OrderByMeta` sorts by the node's own `CreatedUtc` or `ChangedUtc`, on any type, whether or not the
class maps them ([Querying by the node's own dates](#querying-by-the-nodes-own-dates)).

To sort by several keys, chain `OrderBy` calls. Each sort keeps the order that equal values already
had, so **the last call is the main key**, as with LINQ's `OrderBy(…).OrderBy(…)`:

```csharp
// By start time; events that start at the same time, dearest first
db.Query<IEvent>()
  .OrderBy(e => e.Price, descending: true)   // the tie-breaker first
  .OrderBy(e => e.StartsUtc)                 // the main key last
  .Execute();
```

Strings sort ordinally, by character code, not by a culture's alphabet: "Zebra" comes before
"apple", and "Ærø" after "Zebra". To sort names as people expect, sort by a normalised copy of the
value (lower case, for instance) or sort the page in your process. A sort on an indexed property
reads the index; on any other property the engine reads the values of every match first.

A page of a sorted query does not cost a sort of everything it matched: the engine goes through the
matches once and keeps the rows of the page. That holds for numbers and dates in an index, and in the
`Native` index also for decimals and text with fewer than about 49 000 different values. Other sorts,
and pages deep into a result, sort every match.

### Paging

```csharp
.Page(int pageIndex0based, int pageSize)
.Take(int maxCount)
.Skip(int offset)
```

`Page(p, n)` returns the same rows as `.Skip(p * n).Take(n)` and also records the page in the
result. Either way, `TotalCount` is the number of matches before paging, so one query gives you both
the page and the total. Use `Page` for pagination:

```csharp
var page = db.Query<IEvent>()
             .Where(e => e.Status == EventStatus.Published)
             .OrderBy(e => e.StartsUtc)
             .Page(2, 25)                       // the third page of 25
             .Execute();

Console.WriteLine($"{page.Count} of {page.TotalCount} events in {page.DurationMs:0.0} ms");
```

Sort before you page, or the page is cut from the matches in no particular order. A ranked search
pages with its own `Page` or `Top` ([§21](#search--search-as-ranking)), as it takes no `Take` or
`Skip`.

### `ResultSet<T>`

`ResultSet<T>` is an `IEnumerable<T>` with these members:

| Member | Meaning |
|---|---|
| `Count` | Rows in this result |
| `TotalCount` | Matches in the whole query, before paging |
| `PageIndex`, `PageSize`, `PageCount` | The page asked for, and how many pages the matches fill: at least one, and one when the query is not paged |
| `IsAll` | True when the result holds every match, not a page of them |
| `IsLastPage` | True when no page comes after this one |
| `Capped` | True when the engine stopped short of counting everything |
| `DurationMs`, `InnerDurationMs` | Time in the store. `InnerDurationMs` is the search part of it for a ranked search, and the same as `DurationMs` otherwise |
| `Values`, `ToArray()`, `ToList()` | The rows |

---

## 27. Aggregates

```csharp
int count = db.Query<IEvent>().Where(e => e.Status == EventStatus.Published).Count();
int c     = await db.Query<IEvent>().CountAsync();

decimal revenue = db.Query<IEvent>()
                    .WhereRelates(e => e.Venue, venueId)
                    .Sum(e => e.Price);
```

`Count()` on the builder answers from the indexes and loads no nodes, so it is much cheaper than
`Execute().Count()`. It returns `int`; the whole-store counters `db.Count()` and `db.Count<T>()`
return `long`.

For an average, a minimum or a maximum, use a pivot with no groups ([§28.1](#281-pivot-tables)). Its
grand total holds the measures over every match:

```csharp
var prices = db.Query<IEvent>().Pivot().AddAverage(e => e.Price).AddMax(e => e.Price).Execute();

double? average = prices.GrandTotal.Get("Price.Average");
double? dearest = prices.GrandTotal.Get("Price.Max");
```

---

## 28. Faceted search

Facets count the matching nodes per value or range of a property: what a filter sidebar shows. Call
`.Facets()` to switch the builder to facet mode, then name the facets:

```csharp
var result = db.Query<IEvent>()
               .Where(e => e.Status == EventStatus.Published)
               .WhereSearch("jazz")
               .Facets()
               .AddValueFacet(e => e.Status)                 // a bucket per value
               .AddRangeFacet(e => e.Price)                  // ranges chosen by the engine
               .AddRangeFacet(e => e.Price, 0m, 250m)        // …plus a range of your own
               .AddFacet(e => e.Tags)                        // the engine picks values or ranges
               .SetFacetOptions(e => e.Tags, maxValues: 20, minCount: 1, sortByCount: true)
               .Page(0, 20)
               .Execute();

foreach (var facet in result.Facets) {
    Console.WriteLine(facet.DisplayName);
    foreach (var v in facet.Values)
        Console.WriteLine($"  {v.DisplayName} ({v.Count}){(v.Selected ? " ←" : "")}");
}
```

The result is a `ResultSetFacets<T>`, from one query: the page of nodes, `TotalCount` (the nodes
left after the user's selection), `SourceCount` (the nodes before it) and `Facets`. Each `Facets`
has the property's `PropertyId` and `DisplayName`, and `Values`. Each `FacetValue` has `Value` (for
a range its start, with `Value2` its end; `null` for the "no value" bucket), `DisplayName`, `Count`
and `Selected`. For a relation facet `Value` is the related node.

Like a node query, a facet query is immutable: every `Add…` and `Set…` returns a new one, so keep
the result (`q = q.SetFacetValue(…)`).

### Applying the user's selection

The same builder applies what the user clicks. Send each bucket's `PropertyId`, `Value` and
`Value2` to the page, and pass back the ones the user ticked:

```csharp
// picks: what the user ticked, as (PropertyId, Value, Value2) taken from an earlier result
var q = db.Query<IEvent>()
          .WhereSearch(text)
          .Facets()
          .AddValueFacet(e => e.Status)
          .AddRangeFacet(e => e.Price)
          .AddValueFacet(e => e.Tags)
          .SetFacetOptions(e => e.Tags, includeMissing: true);   // offers a "(none)" bucket
foreach (var (propertyId, value, value2) in picks) {
    if (value is null) q = q.SetFacetMissingValue(propertyId);          // the "(none)" bucket
    else if (value2 is null) q = q.SetFacetValue(propertyId, value);
    else q = q.SetFacetRangeValue(propertyId, value, value2);
}
var result = q.Page(0, 20).Execute();
```

The typed forms do the same: `SetFacetValue(e => e.Status, EventStatus.Published)`,
`SetFacetRangeValue(e => e.Price, 0m, 250m, "Under 250")`, `SetFacetMissingValue(e => e.Tags)`.
A relation facet takes the related node, or its `Guid`.

How a selection filters:

- Values selected on **one property** are alternatives: a node matching any of them is kept.
- Selections on **different properties** all apply: a node must match each.
- A selected facet is counted with every **other** selection applied but not its own, so its other
  values keep their counts and the user can add to the choice. The rest are counted on the filtered
  result.
- Selected values come back with `Selected` set, and `minCount` and `maxValues` never trim them.
- A selection filters even when its property is not among the facets counted.

### Facet declaration methods

| Method | Does |
|---|---|
| `AddFacet(…)` | Adds a facet; the engine picks values or ranges |
| `AddValueFacet(…)` | One bucket per value |
| `AddRangeFacet(…)` | Ranges of numbers or dates, chosen by the engine |
| `AddRangeFacet(…, from, to)` | Adds one range of your own |
| `AddSingleRangeFacet(…)` | One bucket from the lowest value to the highest |
| `SetFacetValue(…, value)` | Selects a value |
| `SetFacetRangeValue(…, from, to)` | Selects a range |
| `SetFacetMissingValue(…)` | Selects "no value" |
| `SetFacetOptions(…)` | `maxValues`, `minCount`, `includeMissing`, `sortByCount`, `rangeCount` |

Each method takes the property as an expression, a name or an id. A property of a subtype is named
with a type argument: `AddFacet<IConcert>(c => c.Stage)`. **Faceting needs `Indexed = true`.**
`NotFacet = true` keeps a property out, and a relation takes part only with
`[RelationProperty(Facet = true)]`. A `Guid`, file, geo coordinate or password property is never a
facet.

A relation, reference or references facet labels each bucket with the related node's name
(`IName.Name`, [Node names](#node-names-iname)), read in the version the query's context reads, else
with the node's id.

### Where the un-named facets come from

With no facet named, a facet query counts every facetable property of every node type in the result.
Naming a facet turns this off. These methods choose explicitly, and combine with the facets you
name:

| Method | Adds |
|---|---|
| `AddFacetsOfType()` | The query type's properties, own and inherited; `includeDescendants: true` adds its subtypes' |
| `AddFacetsOfResult()` | The properties of every type in the result: the default when nothing is named |
| `OnlyNamedFacets()` | Nothing. A selection still filters, but no buckets are counted |
| `ExcludeFacet(…)` | Leaves a property out, however it came in; a selection on it still filters |

```csharp
var result = db.Query<IEvent>()
               .Facets()
               .AddFacetsOfResult()                              // everything facetable in the result
               .AddRangeFacet(e => e.Price)                      // …with Price as ranges
               .ExcludeFacet(e => e.Title)
               .SetFacetValue<IConcert>(c => c.Stage, "Main")    // a property of one subtype
               .Execute();
```

A property found this way is left out when it would have more than 100 buckets of single values.
Raise the limit with `maxDistinctValues` on `AddFacetsOfType` or `AddFacetsOfResult` (`-1` for
none). `AddFacetsOfType(includeDescendants: true)` keeps a sidebar's shape: a search that matches
nothing still returns every facet, with zero counts.

---

### 28.1 Pivot tables

A pivot summarises the matching nodes as a table, like a spreadsheet pivot table. Rows and columns
are groups of nodes by property value, and each cell holds measures over its nodes. A pivot returns
the table, not the nodes.

```csharp
var pivot = db.Query<IEvent>()
              .Where(e => e.Status == EventStatus.Published)
              .Pivot()
              .AddRow(e => e.Venue)                              // a row per venue
              .AddColumn(e => e.StartsUtc, DateInterval.Month)   // a column per calendar month
              .AddCount("events")
              .AddSum(e => e.Price, "revenue")
              .AddAverage(e => e.Price)                          // named "Price.Average"
              .SetRowOptions(e => e.Venue, maxGroups: 20, sortByMeasure: "revenue", otherGroup: true)
              .Execute();

foreach (var row in pivot.EnumerateRows()) {
    Console.Write(row.Group.DisplayName);                        // the venue's name
    foreach (var cell in row.Cells) Console.Write("\t" + (cell?.Get("revenue") ?? 0));
    Console.WriteLine("\t" + row.Total!.Get("revenue"));         // the row's total
}
```

Grouping by a relation needs `[RelationProperty(Facet = true)]` on it, here on `IEvent.Venue`. With
no `AddColumn`, a pivot is a plain group-by. With no rows and no columns, it is one cell over every
match.

#### Groups

Each `AddRow` or `AddColumn` adds a level to its axis, in call order. You can group by anything you
can facet on.

| Method | Groups by |
|---|---|
| `AddRow(expr)` | Values or ranges, chosen as for `AddFacet` |
| `AddRow(expr, DateInterval.Month)` | `Year`, `Quarter`, `Month`, `Week` (ISO, Monday first), `Day` or `Hour` |
| `AddRowValues(expr)` | One group per value |
| `AddRowRanges(expr, bucketCount)` | Ranges chosen by the engine |
| `AddRowRange(expr, from, to, "label")` | One range of your own; ranges on one property form one level |
| `SetRowOptions(expr, …)` | `maxGroups`, `minCount`, `includeMissing`, `sortByMeasure`, `descending`, `otherGroup` |

The column twins (`AddColumn`, `AddColumnValues`, `SetColumnOptions`, …) work the same way.
`sortByMeasure` sorts a level's groups by a measure, largest first; `"Count"` always works.
`maxGroups` and `minCount` trim the groups, and `otherGroup: true` gathers what they trim into one
`(other)` group. `includeMissing` adds a `(none)` group for nodes without a value.

#### Measures

`AddCount`, `AddCountDistinct`, `AddSum`, `AddAverage`, `AddMin`, `AddMax` and
`AddMeasure(PivotFunction, …)`. Sum, average, min and max need a numeric property. A measure is
named `Count` or `<Property>.<Function>` unless you give it a name. Values are `double?`, and `null`
where no node in the cell has a value. An average divides by the nodes that have a value.

#### The result

`PivotResult` has `Rows` and `Columns` (with their `Levels` and `Groups`), `Measures` and `Cells`.
Cells are sparse: read one with `pivot[row, column]`, which is null when empty, and a value with
`cell.Get("revenue")`. `RowTotals`, `ColumnTotals` and `GrandTotal` are computed over their own
nodes, not added up from cells, so averages are right and a node in two groups counts once.
`EnumerateRows()` gives the table row by row, and `ToTable()` one line per cell.

A group's `Values` (one per level, the related node for a relation) and `Values2` (the top of a
range) are what `SetFacetValue` and `SetFacetRangeValue` take, so a facet query can list the nodes
behind a cell.

#### Totals, limits and paging

```csharp
.SetTotals(rows: true, columns: true, subTotals: true)   // sub-totals for every level above the last
.SetLimits(maxCells: 10_000, throwWhenExceeded: false)   // default 250 000; past it rows are cut and Capped is set
.SetRowPaging(pageIndex: 0, pageSize: 50)                // Rows.TotalGroupCount has the full count
```

Sub-totals come back in `RowSubTotals` and `ColumnSubTotals`. The grand total is always computed.

#### After a facet selection

Open a pivot on a facet query to summarise the nodes the user's selection leaves:

```csharp
var byMonth = db.Query<IEvent>()
                .Facets()
                .SetFacetValue(e => e.Status, EventStatus.Published)
                .SetFacetRangeValue(e => e.Price, 0m, 250m)
                .Pivot()
                .AddRow(e => e.StartsUtc, DateInterval.Month)
                .AddCount()
                .Execute();
```

Only the selection applies: no facet buckets are counted, and the facet page is ignored. The admin
UI's Query section has a pivot view built on this: click a cell to see the nodes behind the number.

A pivot goes to the store as a query string, which a REST client can send too. Properties are named
`"Type.Property"` or by id, and `ToString()` gives the string of a typed pivot:
`IEvent.Pivot().AddRow("IEvent.Venue").AddColumn("IEvent.StartsUtc", "Month").AddSum("IEvent.Price", "revenue")`.

---

### 28.2 GroupBy

`GroupBy` is SQL's `GROUP BY`, written the way LINQ and EF Core write it. It is the typed, one-axis
form of a pivot and runs on the same engine. Use it in application code, and a pivot for two axes,
sub-totals, or tables defined at runtime.

```csharp
// SELECT Status, COUNT(*) FROM Event GROUP BY Status
var byStatus = db.Query<IEvent>().GroupBy(e => e.Status).Execute();
foreach (var g in byStatus) Console.WriteLine($"{g.Label}: {g.Count}");   // g.Key is the EventStatus

// A composite key, aggregates, HAVING, ORDER BY and LIMIT
var report = db.Query<IEvent>()
    .Where(e => e.StartsUtc >= since)
    .GroupBy(e => new { e.Status, e.StartsUtc.Year, e.StartsUtc.Month })
    .Select(g => new {
        g.Key.Status,
        g.Key.Year,
        g.Key.Month,
        Events   = g.Count(),
        Revenue  = g.Sum(e => e.Price),
        AvgPrice = g.Average(e => e.Price),
        Dearest  = g.Max(e => e.Price),
        Prices   = g.CountDistinct(e => e.Price),
        PerEvent = g.Sum(e => e.Price) / g.Count(),   // arithmetic on the aggregates
    })
    .Where(r => r.Events >= 3)                        // HAVING; Having(...) does the same
    .OrderByDescending(r => r.Revenue)
    .Take(20)
    .Execute();
```

No node is read: the groups and aggregates come from the indexes. So **the properties you group and
aggregate must be indexed**, or the query throws when it is built. To group anything else, load the
nodes and use LINQ. `GroupBy` also works after a facet selection: `.Facets()…GroupBy(…)`.

#### Keys

The key is translated, not run, so it can only name stored values. `e => e.Price / 100` is refused;
work that out from the key on the result.

| Key | Groups by |
|---|---|
| `e => e.Status` | Each value; an enum comes back as the enum |
| `e => new { e.Status, e.StartsUtc.Year }` | Each combination, read as `g.Key.Status` and `g.Key.Year` |
| `e => e.StartsUtc.Year` (or `.Month`, `.Day`, `.Date`, `.Hour`) | A calendar interval; key months as `new { e.StartsUtc.Year, e.StartsUtc.Month }` |
| `e => Bucket.Interval(e.StartsUtc, DateInterval.Quarter)` | Quarters or weeks; the key is the start of the interval |
| `e => Bucket.Ranges(e.Price, 5)` | About five ranges; the key is a `GroupRange<decimal>` with `From`, `To`, `Label` |
| `e => Bucket.Ranges(e.Price, new[] { 0m, 100m, 500m })` | Your own ranges, here 0–100 and 100–500. Both ends are inclusive, so a value on an inner boundary is in both; a value outside the outer ones is in none |
| `e => e.Tags` | Each element, so a node with two tags is in two groups |

Nodes **without a value** for the key form a group of their own, as null does in SQL. Its `Label` is
`(none)` and its `IsMissing` is set; `IncludeMissing(false)` drops it. To group by a relation, use a
runtime key ([Without a Select](#without-a-select)) or a pivot: the group then holds the related
node.

#### Aggregates

Inside `Select`, the group is an `IGrouping<TKey, T>`, so the calls are LINQ's: `Count`,
`LongCount`, `Sum`, `Average`, `Min` and `Max`, plus `CountDistinct`. Each takes a property of the
node, and the result has the type of the LINQ call. Over a group where no node has a value, a
non-nullable result is `0` and a nullable one `null`. The nodes of a group are never read, so
`g.First()`, `g.Where(…)` and the like are refused: filter with `Where` before `GroupBy`.

#### Ordering, filtering and paging the groups

`Where` (or `Having`), `OrderBy`, `ThenBy`, `Skip`, `Take` and `Page` work on the group rows. One
sort by one aggregate of a single-key query runs in the engine with the paging, so `Take(20)` over a
million nodes does not build every group. `Execute()` returns a `ResultSetGroups<T>` with
`TotalCount` (the groups) and `SourceCount` (the nodes grouped).

#### Without a Select

`Execute()` straight after `GroupBy` gives `NodeGroup<TKey>` rows: `Key`, `Count`, `Label`, `Labels`
and `IsMissing`. When the properties are known only at runtime, as in a dynamic report, choose keys
and aggregates by property id:

```csharp
// venueProperty, startsProperty, priceProperty: property ids, e.g. from db.Datastore.Datamodel
var rows = db.Query<IEvent>()
    .GroupBy(GroupKey.Values(venueProperty), GroupKey.Interval(startsProperty, DateInterval.Year))
    .Aggregate(PivotFunction.Sum, priceProperty)
    .Aggregate(PivotFunction.Average, priceProperty)
    .OrderByDescending(g => g["Price.Sum"])
    .Page(0, 50)
    .Execute();

foreach (var g in rows) Console.WriteLine($"{g.Label}: {g.Count} events, {g["Price.Sum"]:0} in total");
```

The key is then an `object?[]` with one entry per level: the value, or a `GroupRange<object>` for a
calendar or range level. Read a measure by its name, `<Property>.<Function>` (any case); an unknown
name throws.

#### The query string and the admin UI

A `GroupBy` also goes to the store as a query string:
`IEvent.GroupBy("IEvent.Venue", "IEvent.Status").AddCount().AddSum("IEvent.Price")`. Calendar and
range levels are added with `AddRow("IEvent.StartsUtc", "Month")` or `AddRowRanges(...)`.
`ToString()` on a typed query gives its string. The admin UI's Query section has a groups view: pick
the keys and aggregates, sort by a column, and click a row to see its nodes.

---

## 29. Cultures, visibility and scoped stores

Every read and every write goes through a **context**, a `QueryContext`. It says:

- **who is asking**: a user, whose groups decide what may be read and written;
- **in which culture**, and whether to fall back to another one;
- **at what time**, for content released or expiring later;
- **what counts as there**: published content only, or drafts too; hidden types; nodes marked
  deleted; one collection or all.

A `NodeStore` has one context, `db.QueryContext`, and uses it for everything it does. To read or
write differently, make a **scoped store**: `db.Context` returns a builder, each call returns a new
builder, and `Create()` returns the store. A scoped store shares the data, indexes and caches; only
its context differs, so making one is cheap. A web app makes one per request, as the visitor:

```csharp
var visitor = db.Context.Culture("nb-NO").CultureFallbacks().User(userId).Create();

visitor.Query<IEvent>().Execute();   // what this user may read, in Norwegian
visitor.Update(ev);                  // checked against this user's groups
```

| Builder method | Effect |
|---|---|
| `User(userId)` | Read and write as this user. Its groups decide access. `Guid.Empty` is an anonymous visitor; any other id must be a user the database has, or the store throws |
| `Admin()` | Read and write as the master admin: no access checks |
| `Culture(code)` | Read in this culture |
| `CultureFallbacks()` | A node with nothing published in the culture is read in another one, or in none ([Cultures](#cultures)) |
| `Unpublished()` | Also read drafts and other unpublished versions, and ignore release and expiry dates |
| `EditView()` | Also require each node's edit-view group, as for an editor |
| `Hidden()` | Also read nodes of hidden types (a type's `Hidden`, set in the datamodel or its overrides) |
| `Now(utc)` | Judge release and expiry against this time rather than now |
| `AllContent()` | Everything stored: `Admin()`, `Unpublished()`, `CultureFallbacks()` and `Hidden()`. Nodes marked deleted stay out |
| `With(queryContext)` | Use a `QueryContext` built elsewhere, replacing every setting before it |

`QueryContext` itself has the same methods (`EditViewMode` for `EditView`; no `With`, and `AllContent` is the static `QueryContext.AllContent`), plus a few the builder
lacks: `Deleted()`, `Collections(ids)`, `RequireCulture()` and the `SelectedRevisions` property. Each
method returns a new context; start from `db.QueryContext`, `QueryContext.Anonymous`,
`QueryContext.MasterAdmin` or `QueryContext.AllContent`, and hand the result to `With`:

```csharp
var bin = db.Context.With(db.QueryContext.Deleted()).Create();   // also reads nodes marked deleted
```

A single query can take a context too. It replaces the store's context for that query, so build it
from the store's own:

```csharp
db.Query<IEvent>(db.QueryContext.Culture("nb-NO")).Execute();
db.Query<IEvent>().WhereCulture("nb-NO").WhereCultureFallback(true).Execute();
```

`QueryContext.Default` and a store made by hand (`new NodeStore(datastore)`) read and write as an
anonymous visitor. In a server application, inject `IRelatudeDB` instead: its `AdminDB`,
`AsUser(userId, culture)` and `AsAnonymous(culture)` are scoped stores made this way, and `IsOpen`
says whether the database has started ([§12](#server-hosted-the-usual-case)).

### Read access

Each node names the group that may read it. A context's user reads a node when it is in that group.

The group is the node's own `ReadAccess` (its meta, written with
[`UpdateMeta`](#writing-meta-updatemeta)), else its type's `DefaultReadAccess`, else its
[collection's](#collections) `DefaultReadAccess`, else the database's `DefaultReadAccess` setting,
which is `Everyone` until you change it. `EditViewAccess`, the group `EditView()` also asks for,
falls back the same way.

A type's defaults are set in code, `[Node(DefaultReadAccess = "…")]` with a group's id, or in the
datamodel editor, which offers the built-in groups and the database's own by name. While the database
is closed, a group of its own is given by its id. The types inheriting from it take them
unless they name their own. A type whose base types name different groups is the administrators'
until it names one.

| Group | Members |
|---|---|
| `NodeConstants.UserGroupEveryone` | Everyone, anonymous visitors too |
| `NodeConstants.UserGroupMember` | Every signed-in user: any user but `Guid.Empty` |
| `NodeConstants.UserGroupAdmins` | Users of type `Admin` |
| A group node (`ISystemUserGroup`) | Its users, and the users of the groups that are members of it |

A user of type `Admin` is in every group, and the master admin (`Admin()`) is not checked at all.

```csharp
// only members of the members' group read the article
db.UpdateMeta(article.Id, nameof(IInnerNodeMeta.ReadAccess), membersGroup.Id);

var anonymous = db.Context.User(Guid.Empty).Create();
anonymous.Query<IArticle>().Execute();          // leaves the article out
anonymous.TryGet<IArticle>(article.Id, out _);  // false
```

**Users are the administrators'.** `ISystemUser` names the administrators' group for all four rights, so
every user type does until it names another group itself. No visitor, signed-in user or key of an API
reads who your users are, not even themselves. Code that shows or changes a person's own details
does it for them, as an administrator, after checking who is asking:

```csharp
var admin = db.Context.Admin().Create();
var me = admin.Get<IMember>(signedInUserId); // from the sign-in, never from the request
me.Phone = typed.Phone;                      // the fields you let people change, one by one
admin.Update(me);
```

A site whose members may see each other says so on its own type, with
`[Node(DefaultReadAccess = "22222222-2222-2222-2222-222222222222")]` (`UserGroupMember`), or for one
database in the datamodel editor.

**A read by id applies read access too.** `Get`, `TryGet`, `TryGetNodeMeta`, `Exists` and
`GetRevisions` find only what the context's user may read, as queries and relation ends do. `Get`
throws as it does for a node that is not there, so it tells nothing. Administrators read everything,
and pay nothing for the check. Facets name no node the reader may not read: a relation facet leaves
it out, and a reference facet shows its id in place of its name.

A read by id still finds a node marked deleted, a node of a hidden type and a node outside the
context's collections, which queries leave out. To ask whether a node is shown to a reader, query:

```csharp
bool shown = visitor.Query().Where(id).Count() > 0;
```

**The master admin skips access checks and nothing else.** It still reads only published content,
in the context's culture, and no hidden types. `db.Context.Admin()` is for trusted server code;
never hand it to a request handler. An import, a migration or a maintenance job that must see every
node asks for all of it:

```csharp
var everything = db.Context.AllContent().Create();
var drafts = everything.Query<IArticle>().Execute();   // drafts, every culture, hidden types
```

### Who may write

A write runs in its store's context, as a read does. The database runs the whole transaction, then,
before it commits, compares each node as it was with what the transaction leaves and checks every
change against the user's groups. A transaction that changes anything the user may not change throws
`WriteAccessException` and writes nothing.

A node names two groups for writing: `EditAccess` for any change, and `PublishAccess` for a change
readers see. Unset, they fall back to the type's `DefaultEditAccess` and `DefaultPublishAccess`,
then to those of the node's [collection](#collections), then to the database's `DefaultWriteAccess`
setting.

| To | The user must be in |
|---|---|
| Make a node | The type's `DefaultEditAccess`, else that of the collection it is made in, else the database's `DefaultWriteAccess` |
| Change a node in any way: values, drafts, meta, address, or delete it | The node's `EditAccess`, else the type's `DefaultEditAccess`, else its collection's, else `DefaultWriteAccess` |
| Change what readers see: a published version's values or type, publishing and unpublishing, release and expiry, deleting a node with a published version, the node's access groups | Its `PublishAccess`, else the type's `DefaultPublishAccess`, else its collection's, else `DefaultWriteAccess`, as well |
| Put a node in another collection, or take it out of one, where a collection names groups | The right to make it there: the edit group, and for a published node the publish group, of the collection it goes to. It is a change readers see, so the publish group of where it was too |
| Link or unlink two nodes, or reorder a node's links | Edit access to either node. A node the same transaction makes or deletes counts |
| The same, through a relation with a [`WriteAccess`](#relation-options) group | That group as well. Links that go because one of the nodes is deleted do not take it |
| Put a user or a group in a group, or take it out | An administrator, whoever may edit the user or the group |
| Give a property with a `WriteAccess` group a value the node did not hold | That group |
| Make or change a user | An administrator, as [users are theirs](#read-access) by default. Where a type opens users to another group, `UserType` is still an administrator's to change |

A node without revisions is its published version, so any change to it takes the publish group too.
Making a node with a published version takes the type's publish group, and changing a node's type
takes the right to make nodes of the new type.

`DefaultWriteAccess` is `Everyone`, so little is refused until the database, a type or a node names
a group: users, and who is in which group, are the administrators' from the start. Administrators (users of type `SystemUserType.Admin`), the master admin (`Admin()`) and the database's own upkeep
(indexing, the file analysis it queues, measuring files) are not checked. The groups are the ones the
user had when the transaction began: a transaction that puts its user in a group gains nothing by it.

```csharp
// editors change the article, publishers change what readers see of it
var admin = db.Context.Admin().Create();
admin.UpdateMeta(article.Id, [
    new(nameof(IInnerNodeMeta.EditAccess), editors.Id),
    new(nameof(IInnerNodeMeta.PublishAccess), publishers.Id),
]);

var editor = db.Context.User(editorId).Create();
try {
    editor.Update(article);
} catch (WriteAccessException e) {
    // e.Right: Create, Edit, Publish, Property, UserType or Relation
    // e.GroupId: the group it takes, e.NodeId: the node (one of the two, for a link)
}
```

An upload, a file copy and a file analysis are checked before any bytes are stored or credits spent.
A store made by hand reads and writes as anonymous, so seed it through `db.Context.Admin().Create()`.

An interface asks what a user may write, to offer only that. The store answers it from the same
rules; every write is checked whatever it said:

```csharp
var ctx = QueryContext.Anonymous.User(editorId);
NodeWriteRights? rights = db.Datastore.GetWriteRights(article.Id, ctx);   // Edit, Publish
TypeWriteRights? make = db.Datastore.GetTypeWriteRights(typeId, ctx);     // Create, CreatePublished, ReadOnlyProperties
```

Both answer null for a node or type the store does not have, and from a store that does not say (one
reached over the network).

### Revisions in several cultures

#### Revisions

A node starts with one version, and that version is what everyone reads. To keep drafts, archives
or translations beside it, give it **revisions**: versions of the node, each with its own values, a
`RevisionId` (a `Guid`), a `RevisionType` and a culture. `EnableRevisions` turns the node's version
into its first revision, published; `CreateRevision` copies a revision into a new one.

| `RevisionType` | Readers see it |
|---|---|
| `Published` | Yes, while released and not expired. At most one per culture |
| `Preliminary` | No: a draft |
| `Archived` | No: an earlier version kept |
| `Binned` | No, nor do editors: thrown away, and read only in a context with `Deleted()` |
| `PublishOverride`, `AwaitingPublicationApproval`, `AwaitingArchiveApproval`, `AwaitingDeleteApproval` | No: for workflows of your own |

```csharp
db.EnableRevisions(id, out var published);                                 // published, as before
db.CreateRevision(id, published, RevisionType.Preliminary, out var draft);  // a copy to work on

// ...change the draft through a context that selects it (below), then publish it:
// archive the published version and publish the draft in one transaction
db.Execute(db.CreateTransaction()
    .ChangeRevisionType(id, published, RevisionType.Archived)
    .ChangeRevisionType(id, draft, RevisionType.Published));
```

`DeleteRevision` removes one revision, and `DisableRevisions(id, revisionToKeep)` makes the node
plain again. `db.GetRevisions<T>(id)` lists every revision with its meta, and
`db.Datastore.GetRevisions(id, context)` gives each one's `RevisionId`, `RevisionType` and
`RevisionKey`.

**Which revision a context reads.** A node is read once, as one of its revisions:

1. a revision the context selects (`SelectedRevisions`, below);
2. else the published revision in the context's culture;
3. else, with `Unpublished()`, another revision in the culture: one published but not yet released,
   then a draft or one awaiting approval, then an archived one, the latest of each kind first (a binned
   one last, and only with `Deleted()`);
4. else, with `CultureFallbacks()`, a published revision in another culture ([Cultures](#cultures));
5. else a published revision in no culture;
6. else, with `Unpublished()`, a revision of any type in another culture, so an editor still finds
   a node that has nothing in the culture (again a binned one only with `Deleted()`).

A context that reads no revision of a node leaves it out of queries, and `Get` does not find it. So
a reader never sees a node that has only a draft. An editor's context (`Unpublished()`) finds it, but
**a draft beside a published version is not read in place of it**: select the draft.

**Selecting a revision.** `QueryContext.SelectedRevisions` names one revision per node, by the
node's id and the revision's `RevisionKey`. Look the key up when you need it: it changes when the
revision's type changes, while its `RevisionId` does not. A selected revision is read whatever its
type, release and expiry, in `Get`, in queries and in relation ends, which is how a preview shows a
draft. Read access, culture and the deleted mark still apply.

```csharp
var key = db.Datastore.GetRevisions(id, QueryContext.AllContent).Single(r => r.RevisionId == draft).RevisionKey;
var ctx = db.Context.User(editorId).Unpublished().EditView().Create().QueryContext.WithCancellation(default);
ctx.SelectedRevisions = [new NodeIdAndRevisionId(id, key)];
var editor = db.Context.With(ctx).Create();

var article = editor.Get<IArticle>(id);   // the draft
article.Title = "New title";
editor.Update(article);                   // writes the draft, not the published version
```

`SelectedRevisions` is a settable property, and the fluent methods return the same object when
nothing changes. So set it on a copy, as above (`WithCancellation(default)` copies), never on a
shared context such as `QueryContext.Anonymous` or a store's own.

**Writes go to the revision the context reads.** `Update` of a node with revisions writes that
revision and no other: the published one for a reader's context, the selected one when there is one.
A context that reads no revision of the node refuses the write. Values are never copied between
revisions: publishing a draft does not change the others.

#### Cultures

A **culture** is a node of the native type `ISystemCulture`, named by its code (`"nb-NO"`). Make
them with `db.EnsureCultures(["en-US", "nb-NO"])`. A revision is in one culture or in none
(neutral), and a revision can only go in a culture that exists. A culture that revisions are in
cannot be deleted.

```csharp
db.EnsureCultures(["en-US", "nb-NO"]);
db.Execute(db.CreateTransaction()
    .EnableRevisions(id, out var english)
    .ChangeRevisionCulture(id, english, "en-US"));               // the node is now English
db.CreateRevision(id, english, RevisionType.Published, out var norwegian, "nb-NO");

db.Context.Culture("nb-NO").Create().Get<IArticle>(id);         // the Norwegian version
```

`Insert(node, cultureCode)` inserts a node straight into a culture.

Rules a write must keep:

- **A node's versions are all neutral or all in cultures.** A revision of a neutral node moved or
  created in a culture takes all the node's revisions into that culture. A neutral revision beside
  revisions in cultures is refused. So when a neutral node has a published version, a new published
  one in its first culture is refused (two would be published there): make a draft and publish it
  over the old one.
- **`ChangeCulture(id, code)` moves the whole node,** every revision, to a culture, or to none with
  `""`. `ChangeRevisionCulture` moves one revision.
- **A culture has at most one published revision.** To publish another, archive the current one in
  the same transaction.
- **Users, groups, collections and cultures have no revisions.** The store reads each of them as one
  node, so `EnableRevisions`, `CreateRevision`, a node with revisions written whole and a change of
  type of a node with revisions into one of these types are refused with a
  `NodeTypeConstraintException` before anything is written. Give such a node a culture with
  `ChangeCulture` if it needs one.

How a culture reads:

- **In a culture without `CultureFallbacks()`,** a query finds only nodes with a version in that
  culture. Neutral nodes are left out too, so a store in a culture with no fallback finds no users,
  groups or other neutral content.
- **With `CultureFallbacks()`,** a node with nothing published in the culture is read in another
  culture, the cultures tried in the fallback order (below), and a neutral node is read in every
  culture.
- **Indexes hold what readers read: published values.** A `Where`, a sort, a facet or a search never
  sees a draft's values, even a selected draft's. By default a property has one index, holding the
  neutral version, else the version in the culture that was created first.
  Mark a property `CultureSensitive` (a datamodel override) to give it an index per culture as well,
  so queries in a culture filter and sort by that culture's values. The store setting
  `CultureSensitiveTextIndex` does the same for text search.

### The fallback order

When a reader falls back, the cultures are tried in an order you can set. Without one it is the
order the cultures were created in.

- **For the database,** give each culture a `Rank`: the lowest comes first. Cultures with no rank
  (0) come after the ranked ones, in the order they were created.
- **For a collection,** list its cultures in `CultureOrder`. Nodes in the collection fall back
  through that list first, then through the remaining cultures in the database's order. An empty
  list means the database's order.

```csharp
var admin = db.Context.Admin().Create();

// the database: German first, then Norwegian, then English
var order = new[] { "de-DE", "nb-NO", "en-US" };
foreach (var culture in admin.Query<ISystemCulture>().Execute()) {
    culture.Rank = Array.IndexOf(order, culture.CultureCode) + 1;
    admin.Update(culture);
}

// a collection whose nodes fall back to Norwegian before German
var site = admin.Get<ISystemCollection>(siteId);
site.CultureOrder = [norwegianId, germanId];
admin.Update(site);

// a page written in Norwegian and German, read in English
var reader = db.Context.Culture("en-US").CultureFallbacks().Create();
reader.Get<IArticle>(pageInSite);   // the Norwegian version: the collection's order
reader.Get<IArticle>(otherPage);    // the German version: the database's order
```

`db.Datastore.GetCultureFallbackOrder()` returns the culture ids in the database's order, and
`GetCultureFallbackOrder(collectionId)` in the order for nodes of a collection.

The order decides which version a reader is given. It does not change the indexes: a property
that is not `CultureSensitive` keeps one index with the neutral version, else the version in the
culture created first, whatever order is set. So for a node read through fallback, a `Where` or a
sort may go by another language's values than the version returned. Make the properties you filter
and sort by `CultureSensitive` where that matters.

### Published in a culture

`WherePublishedIn(culture, has)` keeps the nodes of a query that have (`true`, the default), or have
not, a version published in the culture, as its readers read it: released, not expired, without
falling back to another culture. `null` is no culture. An editor's list, read in edit view with
fallbacks so that it holds every node, can say what Norwegian readers do not read as their own:

```csharp
var editor = db.Context.Culture("nb-NO").CultureFallbacks().Unpublished().EditView().Create();
var notInNorwegian = editor.Query<IArticle>()
    .WherePublishedIn("nb-NO", false)   // no version published in nb-NO
    .WherePublishedIn(null, false)      // nor one in no culture, which every culture reads
    .Execute();
```

No node is read: the answer comes from the meta index, cached per type and culture and kept up to
date as nodes are written. The query keeps its order, so `WherePublishedIn` may come before or after
`OrderBy`. As a string: `IArticle.WherePublishedIn("nb-NO", false)`.

`"*"` is any culture or none, so `.WherePublishedIn("*", false)` finds what was never published, or was taken down.
With `orNone: true` content in no culture counts as published in the culture too, which is what its
readers see: `.WherePublishedIn("nb-NO", false, orNone: true)` is the two calls above in one.

### Release, expiry and the deleted mark

Three meta fields decide whether a node is there for a reader, whatever its revisions. All are
written with [`UpdateMeta`](#writing-meta-updatemeta):

- **`ReleaseUtc` and `ExpireUtc`** bound the time a revision is published. Outside it, readers skip
  it, as if it were not published. `Unpublished()` ignores both. `Now(utc)` judges them at another
  time, to show the site as it will be:

  ```csharp
  var nextWeek = db.Context.Now(DateTime.UtcNow.AddDays(7)).Create();
  ```

- **`Deleted`** marks a node as deleted (a wastebin) without removing it. Its values, revisions,
  files and relations stay. Queries, counts and relation ends leave it out, unless the context asks
  with `QueryContext.Deleted()`. **A read by id still finds it**: `Get` does not check the mark.
  Clear the mark to restore the node; `Delete` removes it for good.

```csharp
db.UpdateMeta(id, nameof(IInnerNodeMeta.Deleted), true);
db.Query<IArticle>().Count();                                            // without it
db.Context.With(db.QueryContext.Deleted()).Create().Query<IArticle>().Count();   // with it
```

### Collections

A **collection** is a node of the native type `ISystemCollection`, a set of nodes such as one site's
content. A node is in one collection or none (its meta's `CollectionId`, for all its revisions).
A collection's `Cultures` relation names the cultures it uses.

Collections do not limit reads unless a context names them: `QueryContext.Collections(ids)` reads
only nodes in those collections.

```csharp
var site = db.Context.With(db.QueryContext.Collections([siteId])).Create();
```

**A collection's own groups.** A collection can name the groups its nodes take when neither the node
nor its type names one: `DefaultReadAccess`, `DefaultEditViewAccess`, `DefaultEditAccess` and
`DefaultPublishAccess`, each the id of a user group, each written by an administrator alone. So one
site's content can be its own editors' to see in edit view and to change, without a group on every
node, and a node moved into the collection is theirs from then on.

```csharp
var admin = db.Context.Admin().Create();
var editors = admin.CreateAndInsert<ISystemUserGroup>(g => g.Name = "North editors");
var north = admin.Get<ISystemCollection>(northId);
north.DefaultEditViewAccess = editors.Id; // its drafts are seen by its editors alone
north.DefaultEditAccess = editors.Id;     // and changed by them
north.DefaultPublishAccess = editors.Id;
admin.Update(north);
```

A group on the node itself, and a type's default, come first: a type that names
`[Node(DefaultEditAccess = "…")]` keeps that group in every collection. Reads cost nothing more
while no collection names a group.

---

## 30. Pitfalls and gotchas

**Modelling**

1. **`Reference`/`References` yield nothing from `foreach` unless preloaded.** Use `.Get()`,
   `.TryGet(out …)` (on a `Reference<T>`) or `.Preload(...)`. This makes accidental N+1 loads impossible.
2. **Never construct or assign a `NodeMeta`.** Default it to `NodeMeta.Empty` and write meta with
   `db.UpdateMeta` ([§4](#writing-meta-updatemeta)).
3. **Prefer interfaces.** No boilerplate, nothing to initialise, and multiple inheritance.
4. **Put property attributes on the interface that declares the property.** Attributes anywhere else
   are ignored.
5. **Two parent interfaces may not declare the same property name.** Move a shared member into a
   common base interface.
6. **A subtype cannot redeclare a property.** To change a default, a boost or text indexing per
   type, use `[PropertyOverride]` ([§3.1](#31-overriding-attributes)).
7. **Nullable value types (`int?`, `DateTime?`) are not supported.** Use the type's empty value,
   such as `GeoCoordinate.Empty` or `FileValue.Empty`.
8. **A class node type needs a parameterless constructor,** and must initialise every reference-type
   property: `string.Empty`, `FileValue.Empty`, `NodeMeta.Empty`, `[]`, `new()`.
9. **Relations are not foreign keys.** Do not add a `VenueId` property: declare the relation class
   and expose its ends.
10. **Relation lists are ordered, per side.** `AddRelation` appends, and throws for a pair that is
    already related; `SetRelation` and `ClearRelation` do not throw. Reorder with `MoveRelation…` or
    `SetRelationOrder`, never by removing and adding again.
11. **Order is no reason to choose `References<T>` over a relation.** Relations keep their order
    too. References differ in allowing duplicates and having no reverse lookup.
12. **Embedded objects are owned by their parent.** To share one, make it a node type and relate to
    it.
13. **`[EmbeddedMapProperty(KeyProperty = …)]` must name a property of the value type** with the
    map's key type.
14. **You cannot read an embedded map by key before its parent is saved.** Until then, only `Add` is
    safe.
15. **Pin `[Node(Id = …)]` and `[Relation(Id = …)]` early.** Without them the id is a hash of the
    full type name, so a rename creates a new, empty type.
16. **A node's name is `IName.Name` and nothing else.** A `Name` or `Title` a type declares itself is
    an ordinary property: inherit `IName`, and read stored names with `[FormerProperty]`
    ([Node names](#node-names-iname)).

**Geo**

17. **`GeoCoordinate.Empty` never matches `IsWithin`,** and its distance to anything is infinite.
18. **`OrderBy` on a `GeoCoordinate` throws.** Filter by radius, then
    `OrderBy(v => v.Location.DistanceTo(center))`.
19. **Coordinates snap to a grid of about 1 cm,** so a stored value is not bit for bit the input.

**Querying**

20. **Use the query an operator returns: `q = q.Where(...)`.** Queries are immutable.
21. **Filter and sort on `Indexed = true` properties.** Anything else is checked node by node.
22. **Use builder methods, not LINQ on the result.** Use `Count()` and `SelectId()` rather than
    loading nodes to count them or read their ids.
23. **The last `OrderBy` is the main sort key.** Earlier ones only break ties.
24. **`Query<T>()` includes subtypes.** Narrow it with `WhereTypes` when you want one type only.
25. **Name the node type when you go through a relation end:** `Traverse<IVenue>(v => v.Halls, …)`
    and `Include<IEvent>(v => v.Events).ThenInclude(…)`.
26. **Include filters never shrink the main result.** Parents with no matching children still come
    back.
27. **`Traverse` and `ShortestPath` work only over relations.** If you need traversal, model the
    link as a relation.
28. **`Contains` on a string is case-sensitive.** `Where(e => e.Title.Contains("jazz"))` does not
    match "Jazz". For words in any case, use `WhereSearch` ([§21](#21-text-and-semantic-search)).
29. **Facets need indexed properties.** A property that is not `Indexed`, and a relation without
    `Facet = true`, never shows up as a facet, and naming it adds nothing
    ([§28](#facet-declaration-methods)).

**Writing**

30. **Relation writes and file uploads reach no `NodeTransactionPlugin<T>`.** A rule about what may be
    linked cannot be one ([Transaction plugins](#transaction-plugins)).
31. **A file value cannot be assigned from one node to another.** `b.Photo = a.Photo` stores nothing:
    a property keeps its own file. Copy it with `FileCopyAsync` or `CopyFile`
    ([Copying files](#copying-files)).
32. **A write is checked as a whole.** One change the user may not make refuses the whole transaction
    with `WriteAccessException`, so split work that may be partly refused into transactions of its
    own ([Who may write](#who-may-write)).

**Contexts, cultures and revisions**

33. **A store made by hand reads and writes as an anonymous visitor,** and so does
    `QueryContext.Default`. Seed through `db.Context.Admin().Create()`
    ([§29](#29-cultures-visibility-and-scoped-stores)).
34. **A context given to one query replaces the store's.** Build it from `db.QueryContext`, or the
    query loses the store's user and culture.
35. **`Get` and `TryGet` ignore the deleted mark.** They apply read access, but find a node marked
    deleted, of a hidden type or outside the context's collections. To ask what a reader is shown,
    use a query ([Read access](#read-access)).
36. **A store in a culture without `CultureFallbacks()` finds only nodes with a version in that
    culture,** so neutral nodes, users and groups among them, are left out ([Cultures](#cultures)).
37. **Indexes hold published values.** A `Where`, a sort, a facet or a search never sees a draft's
    values, even when the context selects the draft.
38. **A draft beside a published version is not read in its place,** even with `Unpublished()`, and
    `Update` writes the revision the context reads. To read or write the draft, select it
    ([Revisions](#revisions)).
39. **Set `SelectedRevisions` on a copy of a context.** The fluent methods return the same object
    when nothing changes, so setting it on `QueryContext.Anonymous` or a store's own context changes
    every reader of it.

---
---

# Part IV — Tooling

## 31. The command line tool

`relatude` is the command line tool for Relatude.DB. It creates new applications, and it works on an
existing database and datamodel from the outside, without your application running. Use it to look
at the model, run a query, generate model code, check a model before you wire it up, and do routine
maintenance. Its output is plain text or JSON, so scripts and coding agents can use it too.

```bash
dotnet tool install -g Relatude.DB.Tool      # install
dotnet tool update -g Relatude.DB.Tool       # update to the latest version
relatude help
```

The tool needs the .NET 11 runtime. It binds your model types to its own copy of Relatude.DB, so keep
the tool on the same version as the Relatude.DB packages your project uses.

### A typical session

Create a content website, give it a model, and look at it from the outside:

```bash
relatude new MyShop --projecttype csharp_web_mvc
cd MyShop
# add a Product class to Relatude.Models/ (its README.md shows one), then build:
dotnet build
relatude validate                    # will the model build at startup?
relatude schema                      # the node types, properties and relations
relatude insert --type Product '{ "Name": "Rucksack", "Price": 249 }'
relatude query "Product.Where(p => p.Price > 100).Take(10)"
relatude info                        # node counts and file sizes
dotnet run                           # start the site; stop it before you use the tool again
```

The commands find `Relatude.Settings/relatude.db.json` from the current folder, and the model in the
newest build under `bin/`, so build again after you change the model. The single quotes around the
JSON are bash quoting; in other shells, put the JSON in a file and pass `--file products.json`.

### The commands

| Command | What it does |
|---|---|
| `new` | Create a new application: an API with a React client, or an MVC website |
| `init` | Write `Relatude.Settings/relatude.db.json` into an existing application |
| `info` | Report the database's state, node counts per type, file sizes and log status |
| `schema` | Print the datamodel: node types, properties, relations and ids |
| `query` | Run a query and print the result as JSON |
| `validate` | Check the model code: what would fail at startup, and what to worry about |
| `codegen` | Generate C# model code with every id spelled out |
| `settings` | Print `relatude.db.json` as the server resolves it, without secrets |
| `insert` | Insert nodes from JSON |
| `delete` | Delete nodes by id |
| `timestamp` | Print the head of the transaction log |
| `revert` | Delete every transaction after a timestamp |
| `maintenance` | Flush, truncate the log, save state, update or clear caches, back up, rebuild indexes |
| `version` | Print the Relatude.DB version the tool was built against |
| `ui` | Open the tool as a page in the browser, to publish a site to Relatude hosting |
| `deploy` | Publish a site to Relatude hosting from a pipeline or a terminal, with nothing asked |
| `skills` | Bring the project's AI agent skills up to date with the packages it references |
| `help` | Describe the commands |

`relatude help <command>` (or `relatude <command> --help`) describes one command and its options.
`relatude help all` prints the whole reference at once.

```bash
relatude schema                          # node types, members, ids, relations
relatude schema --format md > MODEL.md   # the same as a markdown document
relatude schema --format json            # ids included, for tooling
relatude schema --type Product --ids     # one type, with guids

relatude info                            # state, node counts per type, file sizes, log status

relatude query "Product.Count()"
relatude query "Product.Where(p => p.Price > 100).OrderBy(p => p.Name).Take(10)"
relatude query "Article.WhereSearch(\"backpack\").Page(0, 20)"
relatude query "Product.Where(p => p.Name == Name).Take(5)" --param Name=Rucksack

relatude codegen --out Relatude.Models/Model.g.cs   # the model as C#, every id spelled out
relatude codegen --out-dir Relatude.Models          # one file per node type and relation
relatude codegen --no-attributes         # plain interfaces

relatude validate                        # what would break at startup, and what to worry about
relatude settings                        # relatude.db.json resolved, without secrets
relatude init --namespace MyApp.Relatude.Models   # write Relatude.Settings/relatude.db.json

relatude new --list-types                # the project types and what each is suited for
relatude new MyApp                       # default type: Backend (API + Relatude.DB) + Client (React)
relatude new MySite --projecttype csharp_web_mvc   # one ASP.NET Core MVC project
relatude new MyApp --user admin --password secret

relatude insert --type Product '{ "Name": "Rucksack", "Price": 249 }'
relatude insert --type Product --file products.json
relatude delete --id 4101bdce-040a-4aa7-940f-354e31cdc4c5 --yes

relatude timestamp                       # head of the transaction log, as a bare number
relatude revert --after <ts> --dry-run   # what would be deleted after that point
relatude revert --after <ts> --yes       # delete it: the database as if it never happened

relatude maintenance flush               # write everything buffered to disk
relatude maintenance truncate-log        # rewrite the log to current state only
relatude maintenance truncate-log --delete-old   # ...and delete the log files it replaces
relatude maintenance save-state          # write state files, so the next start is fast
relatude maintenance backup --truncate   # --keep-forever keeps it out of the backup rotation
relatude maintenance update-caches       # update the persisted caches
relatude maintenance clear-cache         # drop the in-memory caches
relatude maintenance reset-indexes --yes # delete state and index files, rebuild from the log
```

### Publishing to Relatude hosting

`relatude ui` opens the tool as a page in your browser. It publishes a site to Relatude hosting:

```bash
cd MySite
relatude ui            # or: relatude ui path/to/MySite
```

The page takes you through three steps:

1. **Connect.** Paste a personal key, which you make in the portal under Hosting, Keys. The tool keeps
   it in your user folder, never in the project, so it does not end up in a repository.
2. **Choose the app.** Pick one of your apps on hosting, or make a new one on one of your servers, with
   the license the site runs under.
3. **Publish.** The tool runs `dotnet publish` in Release, zips the output and sends it to the app.
   The page follows the deployment until the site is live, and links to it.

Your local database is not sent: the site on hosting has its own, which a deployment never touches.
The tool remembers which app each project publishes to, so the next time it is one click.

The page is served from your computer alone, on `127.0.0.1`, and only to the address the command
prints, which holds a token of its own. `--port` chooses the port, `--no-browser` prints the address
without opening it, and Ctrl+C stops the tool.

### Deploying from a pipeline

`relatude deploy` does the same with no page and nothing asked, for a build pipeline, a terminal or an
AI agent. It builds the web project in the folder, sends it to the app and follows the deployment until
the site is live:

```bash
relatude deploy                  # the web project in the current folder
relatude deploy ./MySite         # or a folder, or a .csproj
relatude deploy --source         # send the source, and let the service build it
```

It reads what it deploys with from the environment variable `RELATUDE_DEPLOY_TOKEN`: a **deploy token**,
which you make in the portal on the app's Deploy page. A deploy token is for that one app. It sends a zip
to the app and follows the deployment, and it can do nothing else: it reads no settings and reaches no
other app. It deploys as whoever made it, and stops working when they lose access to the app's server.
That makes it the right thing to give a pipeline, where a personal key would reach everything you have.

On GitHub, keep the token as the repository secret `RELATUDE_DEPLOY_TOKEN`. This workflow then deploys at
every push to `main`:

```yaml
name: Deploy to Relatude hosting
on:
  push:
    branches: [main]
jobs:
  deploy:
    runs-on: ubuntu-latest
    env:
      RELATUDE_DEPLOY_TOKEN: ${{ secrets.RELATUDE_DEPLOY_TOKEN }}
    steps:
      - uses: actions/checkout@v4
      - uses: actions/setup-dotnet@v4
        with:
          dotnet-version: 11.0.x
      - run: |
          dotnet tool install --global Relatude.DB.Tool
          relatude deploy MySite.csproj
```

Without the variable, the command uses the personal key `relatude ui` keeps, and deploys to the app you
name with `--app` (its short name or id) or in `RELATUDE_APP`, else to the app the project was last
published to from the page.

| Option | What it does |
|---|---|
| `--app <name or id>` | The app to deploy to. Not needed with a deploy token. |
| `--project <path>` | The `.csproj`, when the folder has several web projects. |
| `--source` | Sends the folder's files for the service to build, leaving out `bin`, `obj`, `node_modules`, `.git` and the database's folders. |
| `--no-wait` | Ends when the service has taken the zip, without following the deployment. |
| `--from <address>` | The Relatude service, when it is not `https://services.relatude.com`. |

Progress goes to stderr and the result to stdout; with `--json` the result is one object with `state`,
`app`, `deployment`, `address`, `warnings` and `error`. The exit code is 0 when the deployment is live,
and 1 when it failed.

### Keeping an AI agent's skills current

An AI agent such as Claude Code or Codex reads **skills** before it writes code on Relatude: guides to the
API, kept in the project under `.claude/skills/` or `.agents/skills/`. The Relatude packages carry the
skills that fit their version. After you upgrade the packages, `relatude skills` copies them over the
project's, so the agent's guide is that of the version the project now builds against:

```bash
dotnet restore
relatude skills            # updates the skills from the packages the project references
relatude skills --check    # changes nothing: exit code 1 when a skill is missing or behind
```

The command finds the packages through the restored project, so run `dotnet restore` first. It writes to
`.claude/skills` and `.agents/skills`, whichever the folder has. A folder with neither gets the skills
for the agents it is set up for, going by `CLAUDE.md` and `AGENTS.md`, else both. A skill of your own,
which no package carries, is left alone.

`--references` also copies the reference files some skills come with. `--check` suits a pipeline that
should fail while the skills are behind.

### The running application as an AI agent's tools

An agent that writes an application needs to see what came of its code: whether the database opened, what
it made of the types, what a query answers, and why a request failed. `AddRelatudeAgents()` gives it that,
as tools over the Model Context Protocol (MCP), from inside the running application:

```csharp
builder.AddRelatudeDB();
builder.AddRelatudeAgents();   // tools for an AI agent, at /relatude.db/mcp, in Development only
```

It is in the package `Relatude.DB.Server`, needs no `using`, and no call after `Build()`. The projects
`relatude new` makes have the line, and an `.mcp.json` that connects Claude Code:

```json
{
  "mcpServers": {
    "relatude-app": { "type": "http", "url": "http://localhost:5074/relatude.db/mcp" }
  }
}
```

Give the `http://` address, as Claude Code refuses the ASP.NET development certificate. For Codex it is
`codex mcp add relatude-app --url http://localhost:5074/relatude.db/mcp`.

| Tool | What it does |
|---|---|
| `app_overview` | The application as it runs: addresses, whether the database is open and if not why, node types with their counts, the last errors |
| `model_describe` | The datamodel the database is running with: properties, indexes, rules and relations |
| `query` | Runs a query written as text, as an administrator, as anonymous or as a user. A text search that finds nothing says which types have no text index |
| `node_get` | One node: its values, its access and what it is related to |
| `node_write` | Inserts, updates, deletes and links nodes in one transaction. A page made with no address gets one that follows its name, and a moved page's is checked where it came |
| `logs` | The database's logs and the application's: entries, or statistics |
| `errors_recent` | The exceptions logged since the application started, with where they were thrown and the address asked for; with `warnings`, those of the application and of the database too |
| `guide` | The Relatude skills' text, by topic or by search |

**Who it answers.** The endpoint is there only where the environment is `Development`. It answers only
requests from the same computer that name a loopback host (`localhost`, `127.0.0.1`), and needs the server setting
`NoLoginRequiredForLocalhost`, which is on by default. A page in a browser on another site is refused, and so is a request a proxy
passed on. There is no key, and nothing that turns it on anywhere else: on a server, call it or not, it
does nothing. Within that, the agent is the database's administrator, as you are in the admin UI on
localhost.

**When the database does not open.** The endpoint answers all the same. `app_overview`, `errors_recent` and `logs` say
what went wrong, and the other tools refuse with the reason.

**The model is code.** No tool changes the datamodel: the agent changes the C# types and starts the
application again. `relatude query` and `relatude info` open the database themselves, so they
cannot be used while the application runs. These tools can.

`AddRelatudeAgents(o => …)` takes `Path` (another address), `WaitForDatabase` (how long a tool waits for a
database that is opening, 10 seconds) and `QueryTimeout` (30 seconds).

A site on Relatude.CMS has an MCP server of its own, for its content as well, with keys for agents
elsewhere ([Agent tools and the MCP server](https://cms.relatude.com/manual.html#agent-tools-and-the-mcp-server)).

### Finding the database and the model

Most commands start from the database's `relatude.db.json` (see
[section 12](#12-registering-the-model--the-admin-ui)). The tool looks for
`Relatude.Settings/relatude.db.json` in the current folder and in the folders above it. You can also
point at it:

```bash
relatude info                            # nearest relatude.db.json, from here upwards
relatude info --project ../MyApp         # application folder or .csproj
relatude info --settings /srv/app/Relatude.Settings/relatude.db.json
relatude info --store "Reporting"        # when the file holds more than one database
```

The tool resolves the settings as the server does. Relative paths resolve against the folder that
holds `Relatude.Settings/`. The admin UI's changes (`relatude.db.overrides.json`) apply, and so does
the `RelatudeDB` section of `appsettings.json`, `appsettings.{environment}.json` and environment
variables. `--environment` picks the environment; the default comes from `DOTNET_ENVIRONMENT` or
`ASPNETCORE_ENVIRONMENT`, else `Production`. Three more options change how the settings are read:

| Option | What it does |
|---|---|
| `--overrides <file>` | Merge this file over `relatude.db.json`, instead of the `relatude.db.overrides.json` in the database's storage |
| `--data <folder>` | Resolve the settings' relative paths against this folder |
| `--no-ai` | Open the database without its configured AI provider |

The datamodel is not stored in the database files. It lives in your code, so the tool loads it. By
default it follows the `DatamodelSources` in `relatude.db.json` and loads your assemblies from the
newest build output under `bin/`, so build the project first. Like the server, it also adds the types
your project's own assembly has in a namespace with `Relatude.Models` or `Models.Relatude` in it, and
the model of Relatude.CMS or Relatude.DB.Web when the project references one, which a site adds in
code. `--no-convention` leaves those out. These options change where the model comes from:

| Option | What it does |
|---|---|
| `--bin <folder>` | Load the application's assemblies from this folder; repeatable |
| `--assembly <file>` | Load this assembly; repeatable |
| `--source <path>` | Compile a `.cs` file, or a folder of them, in memory: inspect a model before the project builds; repeatable |
| `--namespace <ns>` | Add every model type in this namespace; repeatable |
| `--model-type <name>` | Add one model type by full name, and everything it references; repeatable |
| `--auto-deduce-relations` | Treat members typed as a node type, with no relation declared, as relations |
| `--no-native` | Leave the engine's own model out of the datamodel itself |

With `--assembly` or `--source` alone, the tool finds the model types by the Relatude attributes and
member types they use. The engine's own model (`Relatude.DB.Native.Models`: users, groups, cultures
and the like) is part of every datamodel. `schema` and `codegen` leave it out of their output
unless you pass `--include-native`; `--no-native` removes it from the model as well.

### Creating a project

`relatude new MyApp` writes a complete application into `./MyApp`. It writes source only and builds
nothing. `--projecttype` picks the kind of application:

| Type | What it writes | Suited for |
|---|---|---|
| `csharp_web_react_ts` (default) | `Backend/`, an ASP.NET Core minimal API on Relatude.DB, and `Client/`, a React + TypeScript + Vite app that calls it under `/api` | Interactive web applications where a browser client talks to an API |
| `csharp_web_mvc` | One ASP.NET Core MVC project on Relatude.DB.Web ([Part VII](#part-vii-websites)): pages in a tree with URLs, each rendered on the server by a Razor view chosen by its type, with a title and description per page, and a sign-in | Content websites with page navigation and SEO, and no JavaScript build step |

Both need the .NET 11 SDK, and the React type also needs Node.js 20 or newer.
`relatude new --list-types` prints the same list, and `--json` makes it machine readable.

Each project has a README that says how to run it and where models, pages or endpoints go. Models go
in the `Relatude.Models/` folder of the C# project, in the namespace `MyApp.Relatude.Models`, so every
class and interface you add there becomes a node type at the next start
([Models by convention](#models-by-convention)). `Relatude.Settings/relatude.db.json` also names that
namespace as a datamodel source, which is where the admin UI lists those types, and the database
keeps its data in `Relatude.Data/`.

- `--user` and `--password` set the admin UI login. On localhost you can leave them out.
- `--out <folder>` writes somewhere other than `./MyApp`. `--force` writes into a folder that is
  not empty.
- `--package-version` pins the Relatude.DB NuGet version. It defaults to the tool's own version.
  Keep the two the same, since the settings file is written for the tool's version.

### Undoing an experiment

`timestamp` and `revert` run the workflow of
[section 16.1](#161-reverting-the-database-to-an-earlier-point) from the outside. Take the head of
the log before you change anything, and put the database back afterwards:

```bash
ts=$(relatude timestamp)
# ... run the app, insert, update, delete ...
relatude revert --after $ts --yes
```

`timestamp` prints a bare number, so a script can keep it. `--after` names the last transaction to
keep, and also takes a UTC time such as `2026-08-19T14:30:00Z`. Without `--yes` (or with
`--dry-run`), `revert` only reports what it would delete. With it, the deletion is permanent.
Index and state files saved after that point are rebuilt from the log. The command reports this,
and on a large database the rebuild takes a while. Files uploaded by the deleted transactions stay
in the file store.

### Running queries

`query` takes the text form of the query API, which is also what the HTTP API and the admin UI send.
It reads like the typed API of [Part III](#part-iii--querying): a node type followed by method calls.
Pass values with `--param name=value` and use them by name in the query. Numbers, `true`/`false`,
guids and dates keep their type; anything else is a string, and so is a value in double quotes. `--file` reads the query from a file.

The result is printed as JSON in the shape a client receives. A projection such as
`Select(a => new { a.Name, a.Price })` gives one JSON object per row, keyed by the member names as
written in the query.

### Things worth knowing

- **Stop the application first.** `info`, `query`, `insert`, `delete`, `timestamp`, `revert` and
  `maintenance` open the database, and its log file has a single writer. If a running application
  holds it, the command fails and says so. The engine has no read-only access to a live database.
  `schema`, `validate`, `codegen` and `settings` do not open the database.
- **Opening writes.** Opening a database replays the log and updates index files, as the application
  does. Nothing is lost, but take care with production data.
- **Background work is off.** Auto backup, auto truncate, index state snapshots and the task queue
  do not run while a command runs. `--allow-background` keeps them as configured. `maintenance`
  finishes its work before it returns.
- **Secrets are not printed.** `settings` shows whether a password, token secret, API key or
  connection string is set, never its value.
- **Output is split.** Results go to stdout; progress and warnings go to stderr. So
  `relatude query ... 2>/dev/null > out.json` gives a clean file. Every command takes `--json`,
  `--quiet` (no diagnostics) and `--verbose` (the database's log and full exceptions on stderr);
  `query --raw` prints the JSON unindented. Exit codes: 0 success, 1 the command failed, 2 wrong
  command line.
- **`insert` sets scalar members only:** text, numbers, bool, guid, dates, timespan, enums by name or
  number, arrays of these, and geo coordinates as `[latitude, longitude]`. It refuses relations,
  references, files and embedded values. Set those from code. The JSON is one object or an array
  of them, with member names as in the model. `delete` takes a guid or the internal integer id.
  Both take `--flush` to wait until the transaction is on disk.
- **Pin ids before you rename.** `validate` warns about node types and members whose ids come from
  their names: renaming one hides the data stored under the old name. `codegen` writes the model out
  with those ids spelled out, which pins them. See the pitfall about pinning ids in
  [section 30](#30-pitfalls-and-gotchas).

---

## 32. Logs — recording what the application does

A database keeps activity logs about itself: queries, transactions, actions, tasks, and its metrics
every second. You switch them on and off on the admin UI's **Activity** page. The **Logs** page is
for logs of your own, about what the *application* does: the requests a site answers, the orders
placed, the jobs run, the errors met.

You define a log as a list of columns, the application records entries into it by the log's key,
and you read back statistics aggregated per second, minute, hour, day, week and month. This defines
a log of orders once, records an order, and reads the last week back day by day:

```csharp
using Relatude.DB.Logging;              // LogSettings, LogProperty, LogDataType, StatisticsType
using Relatude.DB.Logging.Statistics;   // IntervalType

var logs = db.CustomLogs;               // db is the NodeStore
if (!logs.HasLog("orders")) {
    var orders = new LogSettings { Key = "orders", Name = "Orders" };
    orders.Properties.Add("amount", new LogProperty {
        Name = "Amount", DataType = LogDataType.Double,
        Statistics = [new(StatisticsType.CountSumAvgMinMax)],
    });
    orders.Properties.Add("customer", new LogProperty {
        Name = "Customer", DataType = LogDataType.String,
        Statistics = [new(StatisticsType.UniqueCountEstimate)],
    });
    logs.Create(orders);
}

logs.Record("orders", ("amount", 249.90), ("customer", "acme"));

var to = DateTime.UtcNow;
var from = to.AddDays(-7);
var sales = logs.LogStore.AnalyseCountSumAvgMinMax("orders", "amount", IntervalType.Day, from, to,
    estimateNowInterval: false, fillInBlanks: true);
var customers = logs.LogStore.AnalyseEstimatedUniqueCounts("orders", "customer", IntervalType.Day, from, to,
    estimateNowInterval: false, fillInBlanks: true);
foreach (var (day, buyers) in sales.Zip(customers)) {
    if (!day.HasValue) continue;   // no orders that day
    Console.WriteLine($"{day.From:yyyy-MM-dd}: {day.Value.Count} orders, {day.Value.Sum:0.00} in all, {buyers.Value} customers");
}
```

The Logs page shows the entries as graphs over time, as a list, and as the spread of a column's
values. A log needs no node type, transaction or index. It is an append-only record, cheap enough to
write a million times a day.

### 32.1 Defining a log

You can define a log on the Logs page, in a definition file, or from code. On the Logs page,
**New log** starts from a blank definition or from a template: web requests, business events, errors
and warnings, positions, or background jobs. A definition has these parts:

| Part | What it is |
|---|---|
| **Key** | The name the application records by, which the files are named after. Letters, digits, `-` and `_`, starting with a letter or digit; at most 64 characters |
| **Name**, **description** | What the Logs page shows |
| **Columns** | What an entry holds besides its timestamp: each column's key, name, type and statistics ([§32.3](#323-statistics)) |
| **Record entries**, **Keep statistics** | Two switches. Turn one off for a log that only counts, or one that only records |
| **One file per** | Minute, hour, day or month: how the entries are split into files |
| **Keep entries for**, **At most** | The age limit in days and the size limit in MB, applied to whole files; 0 means no limit |
| **Level of statistical detail** | How far back the statistics reach ([§32.3](#323-statistics)) |
| **Weeks start on** | The first day of a week, for weekly statistics |
| **Also write a text copy**, **Compress** | A tab-separated `.txt` beside each entries file, readable without the database; smaller entries files |

The column types are text, whole number, decimal number, date and time, duration, bytes and position
([§32.8](#328-positions)). A key cannot change later, since the files are named after it; duplicate
the log instead. The activity logs' keys are taken: `system`, `query`, `transaction`, `action`,
`task`, `taskbatch` and `metrics`.

**Where definitions are kept.** A definition is a `<key>.json` file in one of two folders, like
everything the admin UI edits:

- **The project's** are in `Relatude.Settings/logs/`, kept in source control and deployed with the
  application. A database with a short name (`ShortName`, [§12.1](#121-every-setting-in-relatudedbjson))
  uses `Relatude.Settings/<short name>/logs/`.
- **Those changed here** are in `overrides/logs/` on the database's storage,
  `Relatude.Data/overrides/logs/` by default. The Logs page, `CustomLogs.Create` and `CustomLogs.Update`
  save here. A definition here replaces the project's with the same key. Deleting one of the project's
  logs writes a marker here that removes it on this installation.

On the Logs page, each log has a tag: *project*, *changed here* or *added here*. Click it to undo the
change or to save it to the project, and commit the folder. On a deployed server, download the changes
instead, since the next deployment replaces the project's files there
([§12.2](#on-a-server)).

A definition file you write by hand, or copy from another application, into either folder is picked
up when the database opens, or with **Reload from disk** on the Logs page.

**The definition file.** The Definition view of a log shows its file, and you can edit it there as
text:

```json
{
  "Key": "requests",
  "Name": "Web requests",
  "Description": "The requests the site answers.",
  "Properties": {
    "path":     { "Name": "Path", "DataType": "String", "Statistics": [ { "StatisticsType": "UniqueCountEstimate", "Resolution": 3 } ] },
    "status":   { "Name": "Status", "DataType": "Integer", "Statistics": [ { "StatisticsType": "UniqueCountWithValues", "Resolution": 3 } ] },
    "duration": { "Name": "Duration (ms)", "DataType": "Double", "Statistics": [ { "StatisticsType": "CountSumAvgMinMax", "Resolution": 3 } ] },
    "user":     { "Name": "User", "DataType": "String", "Statistics": [ { "StatisticsType": "UniqueCountEstimate", "Resolution": 3 } ] },
    "position": { "Name": "Position", "DataType": "GeoCoordinate", "Statistics": [ { "StatisticsType": "GeoHeatmap", "Resolution": 3 } ] }
  },
  "FileInterval": "Hour",
  "EnableLog": true,
  "EnableStatistics": true,
  "EnableLogTextFormat": false,
  "ResolutionRowStats": 3,
  "FirstDayOfWeek": "Monday",
  "MaxAgeOfLogFilesInDays": 14,
  "MaxTotalSizeOfLogFilesInMb": 100,
  "Compressed": false
}
```

Comments, trailing commas, names in any case, and enums by name or number are accepted. A file that
is not a valid log is left alone and listed on the Logs page with the error, so you can fix it there
or delete it.

**From code**, the same definition is a `LogSettings`:

```csharp
using Relatude.DB.IO;        // FileInterval
using Relatude.DB.Logging;   // LogSettings, LogProperty, LogDataType, StatisticsType

if (!db.CustomLogs.HasLog("requests")) {
    var requests = new LogSettings {
        Key = "requests",
        Name = "Web requests",
        FileInterval = FileInterval.Hour,
        MaxAgeOfLogFilesInDays = 14,
        ResolutionRowStats = 3,
    };
    requests.Properties.Add("path", new LogProperty {
        Name = "Path", DataType = LogDataType.String,
        Statistics = [new(StatisticsType.UniqueCountEstimate)],
    });
    requests.Properties.Add("duration", new LogProperty {
        Name = "Duration (ms)", DataType = LogDataType.Double,
        Statistics = [new(StatisticsType.CountSumAvgMinMax)],
    });
    db.CustomLogs.Create(requests);   // saved on this installation; the log starts at once
}
```

A `LogSettings` you leave at its defaults records entries and statistics, writes one file a day,
keeps entries for 100 days and at most 100 MB, keeps the entry count at level 10, and starts weeks
on Sunday. Set what matters to you.

`Create` throws an `ArgumentException` for a key that is taken or invalid, and `CheckNewKey` returns
why beforehand (null when the key can be used). `GetDefinition` and `GetDefinitions` return copies,
so changing one has no effect until you pass it to `Update` ([§32.6](#326-changing-a-definition)).
`LogSettings` also reads and writes the JSON: `ToJson`, `FromJson`, `SaveToFile` and `LoadFromFile`.
`MoveToSettings(keys)` and `DiscardData(keys)` are the code behind **Save to project** and **Undo**.

### 32.2 Recording from the application

`db.CustomLogs` is the store's `ICustomLogs`. There are four ways to record, each one entry per call:

```csharp
// property-value pairs, timestamped now
db.CustomLogs.Record("requests",
    ("path", ctx.Request.Path.Value), ("status", 200), ("duration", sw.Elapsed.TotalMilliseconds));

// an object: its public properties are matched to the columns, ignoring case
db.CustomLogs.RecordObject("requests",
    new { Path = "/products", Status = 200, Duration = 12.5, Position = new GeoCoordinate(59.9139, 10.7522) });

// a dictionary, with a time of its own
db.CustomLogs.Record("requests", new Dictionary<string, object?> { ["path"] = "/cart" }, timestampUtc: startedUtc);

// an entry, when the timestamp and the values are built elsewhere
db.CustomLogs.Record("requests", new LogEntry { Timestamp = startedUtc, Values = { ["status"] = 404 } });
```

Recording is cheap. A log that does not exist or is switched off costs a dictionary lookup, and
`Record` returns `false` when no log has the key. Entries are buffered and written to disk about once
a minute, or sooner when a megabyte is waiting. `Record(key, entry, flushToDisk: true)` writes one
entry at once, and `db.CustomLogs.FlushToDiskNow()` writes everything waiting.

**A log that is stuck does not hold up your code, and can lose entries.** While something else holds
the log, such as a long read from slow storage, entries wait in memory, up to 20,000 of them. After
that, `Record` waits for a second and then lets go of the entry: it returns `false`, and the entry is
in neither the log nor its statistics. The database's messages and the server log on the **Overview**
page say when a log starts letting go of entries and how many it lost, and the **Logs** page shows
the number beside the log. For an entry that must not be lost, pass `flushToDisk: true`, which waits
for as long as the log is held.

**Values are converted to their column's type** when you record them:

| Column type | What converts into it |
|---|---|
| Text | Anything. Numbers and dates are written the same on every server (`1.5`, ISO 8601 in UTC), bytes as base64 |
| Whole number | Integer types (a `long` is clamped to the `int` range), enums, `bool` as 1/0, rounded `double` and `decimal`, numeric text |
| Decimal number | Any number, `bool`, `TimeSpan` as milliseconds, numeric text; not `NaN` or infinity |
| Date and time | `DateTime` (stored in UTC; an unspecified kind counts as UTC), `DateTimeOffset`, `DateOnly`, ISO text |
| Duration | `TimeSpan`, `TimeOnly`, a number of milliseconds, text such as `00:01:30` |
| Bytes | `byte[]`, `Memory<byte>`, `ArraySegment<byte>`, text as UTF-8 |
| Position | `GeoCoordinate`, text such as `59.91, 10.75`, a `(latitude, longitude)` tuple or a two-element array ([§32.8](#328-positions)) |

A value that is null, or does not convert, is **left out of the entry** rather than recorded as a
zero the statistics would count. Values under keys the log does not declare are kept as they are, so
a column added later can read them. Timestamps are stored in UTC.

### 32.3 Statistics

Entries are the record; **statistics** are what the graphs are drawn from. They are aggregated as
entries arrive and kept per second, minute, hour, day, week and month, so a graph of the last five
minutes and one of the last year are both instant. Every log counts its entries, and each column
adds the statistics you choose:

| Statistic | What it answers | Column types |
|---|---|---|
| **Count** | How many entries had a value in the column | All |
| **Total** (`Sum`) | The values added up | Numbers |
| **Average, min, max** (`AvgMinMax`) | The average, lowest and highest value | Numbers |
| **Count, total, average, min, max** (`CountSumAvgMinMax`) | All of the above in one statistic | Numbers |
| **Median** (`Median`) | The middle value: half are below it and half above | Numbers |
| **Histogram** (`Histogram`) | How the values are spread, with any percentile of them | Numbers |
| **Count per value** (`UniqueCountWithValues`) | How often each value occurred, such as a status code or a country | All but bytes |
| **Unique count** (`UniqueCountHashedValues`) | How many different values there were, exactly | All but bytes |
| **Unique count, estimated** (`UniqueCountEstimate`) | How many different values there were, within about one percent | All but bytes |

What each costs:

- **Count, total, average, min, max** keep a few numbers per interval, whatever the values.
- **Median** and **Histogram** keep how many values fell in each of a set of narrow ranges, a few
  bytes for each range with something in it. A busy column takes about half a megabyte at level 3. A
  column with both keeps the counts once.
- **Count per value** suits columns with few distinct values, under a hundred or so. It keeps up to
  5,000 values per interval and ignores new values past that. Once an interval is over it keeps
  only the 50 most common.
- **Unique count** keeps a 64-bit hash of every distinct value while its interval runs, up to
  50,000; past that the count stops growing. Once the interval is over it keeps only the number.
- **Unique count, estimated** uses fixed memory however many values there are
  ([§32.4](#324-estimated-unique-counts-hyperloglog)).

A statistic the column's type cannot keep (a total of a text column, say) is ignored. Columns of
positions have six more ([§32.8](#328-positions)).

**The level of statistical detail** sets how far back statistics reach. Level 1 keeps 60 seconds,
60 minutes, 48 hours, 60 days, 52 weeks and 60 months, and higher levels multiply these. Level 3, the
default, keeps seconds for 3 minutes, minutes for 3 hours, hours for 6 days, days for 6 months, weeks
for 3 years and months for 15 years. More detail costs memory and disk. A fine interval further back
than that shows only what is kept, so draw a long range with a coarser interval.

The Logs page sets one level for the whole log. In a definition file and in code, each statistic has
its own level (`Resolution`, 3 unless given), and so does the entry count (`ResolutionRowStats`, 10
unless set).

#### Medians and percentiles

An average says little about response times. If nine requests take 20 ms and one takes 5 seconds, the
average is 518 ms, which none of them took. The median is 20 ms.

No values are kept to find it. Each value is counted in one of 64 ranges for every doubling (64 from 32
to 64, 64 from 64 to 128, and so on), and the median is the middle of the range the middle value is in.
It is at most 0.8 % off, whether the values are microseconds or hours. These are exact:

- the lowest and the highest value
- the median of one or two values
- the median of a whole number column, while it is below 128

The counts add up, so the median of a month is as close as the median of an hour. Averaging the
medians of its days would not give it. The histogram is drawn from the same counts, and so is every
percentile: the 95th is what 95 of 100 values stay under.

Because statistics are aggregated as entries arrive:

- **A new statistic covers entries from then on.** To include older ones, rebuild the statistics.
  The Logs page offers this when you save, and on the log's Data view (*Rebuild the statistics*);
  in code it is `Update(settings, rebuildStatistics: true)` or `LogStore.RebuildStatistics(key)`.
  A rebuild counts from the entries still kept, and drops what the statistics held from before them
  ([§32.6](#326-changing-a-definition)).
- **Late entries count only while their interval is kept.** An entry with an older timestamp goes
  into its own interval if the statistic still keeps it. A unique count keeps only its number once
  its interval is over, so a late value reaches it only through a rebuild.
- **With statistics off, nothing is aggregated.** Switched back on, they continue with a gap.

### 32.4 Estimated unique counts: HyperLogLog

Counting *different* values, such as distinct users in an hour, cannot be done with a running total.
An exact count must remember every value it has seen, so it grows with the data. The estimated
unique count uses the [HyperLogLog](https://en.wikipedia.org/wiki/HyperLogLog) algorithm instead: a
fixed-size summary, at most 64 KB per interval, with a standard error of about 0.8 %, whether an
interval saw a hundred values or a hundred million.

A unique count **does not add up**. The number of different users in a day is not the sum of the
numbers per hour, because the same user in two hours is one user for the day. Merging the summaries
instead would need them kept, but once an interval is over only its number is kept. So a unique
count, exact or estimated, has no total over a range: there is no `AnalyseCombined…` method for it,
and its graph shows one value per interval.

Each interval size is counted on its own from the entries as they arrive, so the day's number is a
true count of the day, not something made from the hours. Ask at the size you mean: for *distinct
users per day*, read with `IntervalType.Day`; for distinct users in a whole month, with
`IntervalType.Month`.

Which unique count to use:

- **Count per value** for a column with few distinct values that you want to see by name.
- **Unique count** when the number must be exact and stays in the thousands per interval.
- **Unique count, estimated** for anything that can grow: users, sessions, paths, search terms.

### 32.5 Reading a log

Each log has a page under Logs, with the *Record* and *Statistics* switches at the top and five
views. Graphs, Entries and Analyse share one time range: a range ending now (5 minutes to 12 months),
two moments you type in, or an interval you pick on a graph.

| View | What it shows |
|---|---|
| **Graphs** | Summary tiles and a graph per statistic. Click an interval to see its entries. Each graph downloads as CSV. |
| **Entries** | The entries of the range, with a search over all of them. Open an entry to see what was recorded around it. *Download* writes TSV, CSV or JSON lines. |
| **Analyse** | How one column's values are spread, read from the entries: percentiles and a histogram for numbers, the most common values for text, maps for positions ([§32.8](#328-positions)). It reads the newest 200,000 entries of the range by default. |
| **Definition** | The form, the JSON file, and C# code that records into the log. |
| **Data** | *Try it out*: record a test entry, or up to a million made-up ones, to see the graphs before the application records anything. *Clean up*: delete entries or statistics, rebuild the statistics, write to disk. The log's files, each with a download. |

The Entries search takes terms like these. All terms must match, and case is ignored unless you ask
to match it:

```text
timeout                  "timeout" anywhere in the entry
get*nodes                * matches any run of characters, ? exactly one
"could not open"         a phrase
error -shutdown          "error" somewhere and "shutdown" nowhere
status:500               a term in one column
```

From code, `db.CustomLogs.LogStore` is the `ILogStore` behind the page, with the same reads:

```csharp
using Relatude.DB.Logging.Statistics;   // IntervalType

var store = db.CustomLogs.LogStore;
var to = DateTime.UtcNow;
var from = to.AddDays(-1);

// the newest 100 entries of the last day, and how many the range holds
var newest = store.ExtractLog("requests", from, to, skip: 0, take: 100, orderByDescendingDates: true, out var inRange);
// the same search as the Entries view
var failed = store.SearchLog("requests", "status:5??", from, to, 0, 100, true, out var failures);
// entries per hour
var perHour = store.AnalyseRows("requests", IntervalType.Hour, from, to, estimateNowInterval: false, fillInBlanks: true);
// distinct users per day, over 30 days
var users = store.AnalyseEstimatedUniqueCounts("requests", "user", IntervalType.Day, from.AddDays(-29), to, false, true);
```

Nothing is indexed: a search reads every entry in its range, so the range sets the cost. Only the
page you ask for is held in memory. Statistics cost nothing to read, whatever the range.

The statistics are read with one `Analyse…` method per kind of statistic. Each takes the log's key,
the column (not for rows), an `IntervalType` (`Second`, `Minute`, `Hour`, `Day`, `Week`, `Month`)
and a UTC range, and returns one `Interval<T>` per interval: `From`, `To`, `Value`, and `HasValue`,
false for an interval with nothing in it. The `AnalyseCombined…` forms add the intervals of the range
into one `Interval<T>`.

| Statistic | Per interval | For the whole range |
|---|---|---|
| The entry count | `AnalyseRows` → `int` | `AnalyseCombinedRows` |
| Count | `AnalyseCounts` → `int` | `AnalyseCombinedCounts` |
| Total | `AnalyseIntegerSums` → `int`, `AnalyseFloatSums` → `double` | `AnalyseCombinedIntegerSums`, `AnalyseCombinedFloatSums` |
| Average, min, max | `AnalyseAvgMinMax` → `AvgMinMax<double>` | `AnalyseCombinedAvgMinMax` |
| Count, total, average, min, max | `AnalyseCountSumAvgMinMax` → `CountSumAvgMinMax<double>` | `AnalyseCombinedCountSumAvgMinMax` |
| Median | `AnalyseMedians` → `double` | `AnalyseCombinedMedian` |
| Histogram | `AnalyseHistograms` → `Histogram` | `AnalyseCombinedHistogram` |
| Count per value | `AnalyseGroupCounts` → `Dictionary<string, int>` | `AnalyseCombinedGroupCounts` |
| Unique count | `AnalyseUniqueCounts` → `int` | none ([§32.4](#324-estimated-unique-counts-hyperloglog)) |
| Unique count, estimated | `AnalyseEstimatedUniqueCounts` → `int` | none |

Read each statistic with its own method. A method asks for one statistic, not for a kind of
answer: `AnalyseAvgMinMax` reads only an *Average, min, max* statistic, not the averages a
*Count, total, average, min, max* holds. For a column that lacks the statistic, the method returns
an empty sequence (a combined form, an interval with no value). The median and the histogram are the
exception: they are read from the same counts, so a column with either answers both.

A `Histogram` has `Count`, `Min`, `Max`, `Median` and `Percentile(95)`. `Bars(40)` gives the bars to
draw, at most as many as you ask for, with round edges. They are equally wide, or, when a few values
are far larger than the rest, each wider than the last by about as much (10, 12.5, 16, 20, 25…):

```csharp
var times = store.AnalyseCombinedHistogram("requests", "duration", IntervalType.Hour, from, to);
if (times.HasValue) {
    Console.WriteLine($"half within {times.Value.Median:0} ms, 95 of 100 within {times.Value.Percentile(95):0} ms");
    foreach (var bar in times.Value.Bars(20)) Console.WriteLine($"{bar.From}-{bar.To} ms: {bar.Count}");
}
```

The per-interval methods take two more arguments. `fillInBlanks: true` returns an empty interval
for every interval with nothing in it, so a series has one item per interval of the range; false
leaves them out. `estimateNowInterval: true` replaces the interval still under way, which has only
part of its time behind it, with the last full interval's length of the next smaller size: with
days, the last 24 hours. It applies to statistics that add up, not to unique counts. Ask for an
interval further back than its size is kept ([§32.3](#323-statistics)) and it comes back empty.

### 32.6 Changing a definition

You can change a definition while the log has entries. Before it saves, the Logs page lists what the
change does to what is recorded, for you to confirm. Nothing is lost that the list does not name.

| Change | What happens to what is recorded |
|---|---|
| Name, description, text copy, compression | Nothing. Compression and the text copy apply to new files. |
| A column added | Older entries have no value for it, unless the application already recorded values under its key: those are kept, and read as the new column. |
| A column removed | Its values stay in the entries, and the Entries view still shows them. Its statistics are dropped. |
| A column's type changed | Old values are read as the new type where they convert, and shown as stored where not. The column's statistics are rebuilt. |
| A statistic added | It starts empty; you can build it from the entries. |
| A statistic removed | What it held is dropped. |
| The level of detail, the first day of the week | Every statistic starts over; a rebuild is offered. |
| One statistic's level (`Resolution`) | That statistic starts over at the new level. |
| Statistics turned off, then on again | They go on from what they held, with a gap for what was recorded in between, unless rebuilt. |
| The file interval | Every entry is moved into files of the new size, which reads and writes the whole log. |
| A tighter age or size limit | Files past the limit are deleted at the next cleanup, within a minute. |

**Building new statistics from the entries**, which the list offers when a change adds statistics or
starts them over, counts the entries still on disk into those statistics alone. The others keep what
they hold.

**Rebuilding the statistics**, on the log's Data and Graphs views, deletes every statistic of the log,
its entry count included, and counts them again from the entries still on disk. Statistics usually
reach further back than the entries: a log that keeps entries for 14 days may keep monthly statistics
for years. A rebuild loses everything before the oldest entry kept, so weigh that first.

In code, `PlanUpdate` returns the same list without changing anything, and `Update` makes the change.
`SetEnabled` turns recording or statistics on or off, and saves the switch:

```csharp
var requests = db.CustomLogs.GetDefinition("requests")!;   // a copy
requests.MaxAgeOfLogFilesInDays = 30;

var plan = db.CustomLogs.PlanUpdate(requests);              // nothing changes yet
foreach (var note in plan.Notes) Console.WriteLine(note);
db.CustomLogs.Update(requests, rebuildStatistics: plan.CanRebuildStatistics);

db.CustomLogs.SetEnabled("requests", log: false, statistics: null);   // stop recording entries
```

### 32.7 Files, limits and cleaning up

A log keeps what it records in `logs/<key>/` in the database's log storage, with the key in lower
case:

- one entries file per minute, hour, day or month, such as `log.requests.hour.2026-09-26-14.bin`;
- a `.txt` copy of each, when text copies are on;
- the statistics, `log.requests.statistics.bin`, with a `.bkup` of the previous save.

The activity logs use the same layout (`logs/query/`, `logs/system/`, …). The critical error log is
`logs/critical.error.txt`, and the journal of the processes that opened the database
`logs/process.journal.txt`.

While the database is open, a cleanup runs about once a minute. It saves the statistics, deletes
files older than the age limit, and deletes the oldest files when the log is over its size limit. It
always deletes whole files, never the one being written. *Delete older entries* on the Data view also
works by whole files.

Deleting a log asks what goes with it. **The definition only** leaves the entries and statistics on
disk, and a new log with the same key picks them up. **The definition and everything it recorded**
deletes them too. In code, this is `db.CustomLogs.Delete(key, deleteRecorded)`.

The Logs page works while the database is closed: you can define and change logs, read entries and
record test entries. The application records only through an open store.

Two things to know:

- **A value that does not convert is left out silently.** A column that stays empty in the Entries
  view usually gets values of the wrong kind, such as text in a number column.
- **Made-up entries mix with real ones.** You cannot delete them alone: they go only with the
  entries of their time.

**Activity logs** work the same way, but the database defines them. A switch on the Activity page
takes effect at once, and lasts across a restart only when you click *Save and remember changes*.
That saves it in the `LogRecording` setting ([§12.1](#121-every-setting-in-relatudedbjson)), in
`relatude.db.overrides.json`. The **Built-in logs** switch on the Logs page adds a read-only tab for
each activity log, with the Graphs, Entries and Analyse views.

### 32.8 Positions

A column can hold a position. Its type is **Position** (`LogDataType.GeoCoordinate`), the same
`GeoCoordinate` the node store uses ([§5](#5-geo-coordinates)). The **Positions** template starts a
log with a position column, a text column naming what moved, and one for what happened.

```csharp
using Relatude.DB.Common;   // GeoCoordinate

db.CustomLogs.Record("deliveries", ("position", new GeoCoordinate(59.9139, 10.7522)), ("vehicle", "van-7"));
db.CustomLogs.Record("deliveries", ("position", "60.3913, 5.3221"));   // text: latitude, then longitude
db.CustomLogs.Record("deliveries", ("position", (63.4305, 10.3951)));  // a (latitude, longitude) tuple
```

A position converts from a `GeoCoordinate`, from text such as `"59.91, 10.75"` (a comma, semicolon
or space between the numbers), from a `GeoCoordinate`'s JSON, from a `(latitude, longitude)` tuple,
and from an array of the two. Latitude always comes first. `GeoCoordinate.Empty` and coordinates out
of range are left out. A position reads as text with six decimals, `59.9139, 10.7522`, which is what
the Entries view shows and a search matches.

**Searching by distance.** A term naming a column of positions, with a place and a distance, finds
the entries within that distance. `near:` searches every column of positions:

```text
position:59.9139,10.7522~2km        within 2 km of the middle of Oslo
near:60.39,5.32~500m                any column of positions, within 500 m
-position:59.9139,10.7522~50km      everything further out than 50 km
```

The distance is in `m` or `km`, or metres without a unit. Other terms search the position's text:
`position:59.91*` finds the positions whose text starts that way.

**Statistics.** A column of positions can have *Count* and *Count per value*, which counts exact
positions and suits a small set of known places such as shops or sensors. It also has six statistics
of its own:

| Statistic | What it answers | Measured against |
|---|---|---|
| **Centre and spread** (`GeoSpread`) | The centre of each interval's positions, how far and which way they spread, and their bounding box | — |
| **Heatmap** (`GeoHeatmap`) | How many positions each grid cell held, drawn as a map | A cell size (`Level`) |
| **Distance from a point** (`GeoDistance`) | Count, total, average, nearest and farthest distance from a point, in metres | A point (`Reference`) |
| **Distance bands** (`GeoDistanceBands`) | How many fell in each band of distance from a point: under 1 km, 1–5 km, … | A point and the band edges in metres (`Bands`) |
| **Zones** (`GeoZones`) | How many fell in each named circle (the first that holds them), or `Outside` | Each zone's name, centre and radius in metres (`Zones`) |
| **Areas covered** (`GeoCoverage`) | How many different grid cells had a position: how much ground was covered, estimated | A cell size (`Level`) |

Centre and spread and the heatmap have graphs of their own. The others are drawn like the general
statistics: distances like *Count, total, average, min, max*, bands and zones like *Count per value*,
areas like *Unique count, estimated*.

When you switch one on, the editor asks what it is measured against: a point, the bands in
kilometres, the zones as rows, or a cell size from about 20 m to 20 km. The definition file keeps it
beside the statistic:

```json
"position": { "Name": "Position", "DataType": "GeoCoordinate", "Statistics": [
  { "StatisticsType": "GeoSpread", "Resolution": 3 },
  { "StatisticsType": "GeoHeatmap", "Resolution": 3, "Level": 16 },
  { "StatisticsType": "GeoDistance", "Resolution": 3, "Reference": { "latitude": 59.9139, "longitude": 10.7522 } },
  { "StatisticsType": "GeoDistanceBands", "Resolution": 3, "Reference": "59.9139, 10.7522", "Bands": [1000, 5000, 20000] },
  { "StatisticsType": "GeoZones", "Resolution": 3, "Zones": [
    { "Name": "Oslo", "Center": { "latitude": 59.9139, "longitude": 10.7522 }, "RadiusMeters": 3000 } ] } ] }
```

In code, these are optional arguments of `StatisticsInfo`:
`new(StatisticsType.GeoDistance, reference: depot)` or
`new(StatisticsType.GeoZones, zones: [new GeoZone("Oslo", oslo, 3000)])`. A statistic missing what
it needs is refused when you save. Measured against something else, a statistic counts as a new one:
it starts empty, and the confirmation offers to rebuild it from the entries.

How the two with graphs of their own behave:

- **Centre and spread** uses the *spherical* mean, so it is right across the date line and near the
  poles, and intervals combine exactly. The spread is the *standard distance*, the root mean square
  distance from the centre. The *standard deviational ellipse* shows one standard deviation along
  the main direction of spread and one across it.
- **Heatmap** cells are about 305 m tall at level 16 (the default), 1.2 km at level 14 and 4.9 km at
  level 12. Once an interval is over, sparse cells are merged to save space, but no count is lost.
  Cells shrink toward the poles, so compare positions per square kilometre, not per cell.

**Analyse** reads a column of positions from its entries and shows what the statistics cannot:

| | |
|---|---|
| **The median centre** | The place with the least total distance to every position. A few far-off positions barely move it. |
| **How far from it** | Percentiles and a histogram of the distances |
| **Where they crowd** | Clusters of grid cells holding at least twice the average; click one to list its entries |
| **Tracks** | With *Tracks by* set to the column naming what moved: each one's route in time order, with distance, time moving, speeds and stops. Bad fixes are left out of the distance. |
| **A map** | Every position read, up to 250,000, coloured by another column if you choose one |

From code, read the centre and spread with `AnalyseGeoSpread` (per interval) or
`AnalyseCombinedGeoSpread` (for the range), and the heatmap with `AnalyseGeoHeatmap` or
`AnalyseCombinedGeoHeatmap`. Read the other four with the general methods, such as
`AnalyseCombinedGroupCounts`, naming the statistic. With `from` and `to` as in
[§32.5](#325-reading-a-log):

```csharp
var store = db.CustomLogs.LogStore;
var spread = store.AnalyseCombinedGeoSpread("deliveries", "position", IntervalType.Day, from, to).Value;
Console.WriteLine($"centre {spread.Center}, spread {spread.StandardDistanceMeters:0} m");
var heat = store.AnalyseCombinedGeoHeatmap("deliveries", "position", IntervalType.Day, from, to, maxCells: 1000).Value;
var densest = heat.Cells.MaxBy(c => c.Count / c.Cell.AreaSquareMeters);
var zones = store.AnalyseCombinedGroupCounts("deliveries", "position", IntervalType.Day, from, to, StatisticsType.GeoZones).Value;
```

`Relatude.DB.Common` has the same mathematics for use anywhere:

- `GeoMoments` adds positions, merges sets, and turns them into a `GeoSpread` with `Summarize()`.
- `GeoCell` is a position's cell at a level, with its parent, neighbours, bounds and area.
- `GeoCellCounts.Compress` fits counts per cell into a budget of cells, keeping every count.

Made-up entries for a log with a position and a column naming what moves (*vehicle*, *device*,
*courier*, …) come from a simulated fleet, so every view has something to show before the
application records anything.

---
---

# Part V — APIs

## 33. GraphQL endpoints

A database can answer GraphQL, with a schema generated from the datamodel. Each node type you expose
becomes a GraphQL type with a field per property, and root fields that fetch a node by id or page
through nodes with filters, text search and ordering. Relations become fields a query can follow,
and mutations can be switched on. You write no resolvers. The schema follows the datamodel and the
endpoint as they change.

```graphql
{
  events(filter: { price: { gte: 200 } }, orderBy: starts, pageSize: 2) {
    totalCount
    items { id title starts price venue { name } }
  }
}
```

There are two ways to set up an endpoint.

**In the admin UI, with no code.** Open the database, choose **API**, then **New endpoint**. In the
**Types** view, tick the node types to expose and give each a GraphQL name, such as `Event` for
`IEvent`. Choose **Save**. The endpoint answers on `/graphql` at once, and the **Try it** view runs
queries against it. See [§33.1](#331-an-endpoint-in-the-admin-ui).

**In code.** Map a route in `Program.cs` that exposes the whole datamodel. See
[§33.9](#339-code-first-mapping-an-endpoint-in-programcs).

```csharp
using Relatude.DB.GraphQL;
using Relatude.DB.NodeServer;

app.UseRelatudeDB();
app.MapRelatudeDBGraphQL("/graphql", o => {
    o.StoreResolver = _ => RelatudeDBRuntime.AdminDB.Datastore;
    o.EnableExplorer = true;   // open /graphql in a browser to try it
});
```

Both are part of the `Relatude.DB.Server` package and need no third-party libraries.

**One query per root field.** Each root field runs as one store query
([§19](#19-query-anatomy)–[§26](#26-sorting-paging-and-result-sets)), with its filter, search,
ordering, paging and the relations the selection follows. A page of 25 events with their venues and
hosts is one query, not 51. Values from the request go in as parameters, never as query text.

### 33.1 An endpoint in the admin UI

Open a database, choose **API**, then **New endpoint**. The new endpoint answers on `/graphql`, or
`/graphql2` and so on when that is taken, and starts with no types chosen. The editor has seven
views:

| View | What it is for |
|---|---|
| **Settings** | Name, url, description, mode, switches, limits and API keys ([§33.2](#332-the-definition-file)). |
| **Types** | The node types and properties to expose, and their GraphQL names. **Read only** keeps a type out of the mutations. Used in the *Selected* mode only. |
| **Views** | Root fields defined by a query ([§33.5](#335-views)). |
| **Code** | The schema as SDL, and TypeScript and C# types and clients, to copy or download. |
| **Try it** | Runs a query. Pick a type and an example query to start from. It runs as the master admin, so it can read and change more than a client may. |
| **Explorer** | The explorer of [§33.8](#338-the-explorer-and-the-facet-page), run as the master admin here too. |
| **Json** | The definition file, editable as text. |

**Add key**, in **Settings**, adds a generated API key that expires in a year. Name it after the
client that uses it. You can change or clear the expiry date. **Runs as** says who the key's
requests run as: an anonymous visitor, a user of the database (chosen from its users by name), or
the master admin ([§33.10](#3310-who-reads-and-the-limits)). Without keys, **Requests run as** says
it for the endpoint.

The editor works on a draft, so you see the schema a change gives before you save. Warnings say
what the schema leaves out or renames. Errors, such as a url another endpoint uses, block saving.
**Save** writes the file, and the next request gets the new schema, with no restart.

In the endpoint list, buttons open each endpoint's public pages: **Explore** (the explorer),
**Pivot** (the facet page) and **SDL** (the schema as text).

An endpoint's url can be any path the admin UI does not use, and must be unique on the server,
across databases. While the database is not open, the url answers `503`.

> **The url is public.** The admin UI's login does not cover an endpoint. An endpoint made here
> runs as an anonymous visitor unless the endpoint or the request's API key says otherwise, so it serves
> only the nodes everyone may read ([§33.10](#3310-who-reads-and-the-limits)). To decide who may query
> it at all, give it API keys or put it behind a reverse proxy.

### 33.2 The definition file

An endpoint is a JSON file, `<name>.json`, kept in one of two places like the other definitions
the admin UI edits ([§12.2](#122-what-goes-where-source-control-deployment-and-appsettings)):

- **The project's**: `Relatude.Settings/graphql/`, or `Relatude.Settings/<ShortName>/graphql/` for a
  database with a short name. Commit it and deploy it with the application.
- **Changed here**: `overrides/graphql/` on the database's storage, which is
  `Relatude.Data/overrides/graphql/` by default. The API page saves here, and an endpoint here
  replaces the project's with the same id.

The tag of an endpoint says which it is, and has **Save to project**. Every `.json` file in either folder
is an endpoint, so you can also write one by hand and choose **Reload from disk**. Comments and
trailing commas are allowed, and enum values are written by name.

```json
{
  "name": "Public API",
  "description": "Events and venues for the web site.",
  "url": "/api/graphql",
  "mode": "Selected",
  "allowMutations": false,
  "enableExplorer": true,
  "enableFacetSearch": true,
  "apiKeys": [
    { "name": "Web site", "key": "6f1c…", "expires": "2027-10-07T00:00:00Z" },
    { "name": "Mobile app", "key": "a93e…", "readAs": "User", "userId": "5b0e2c71-8d3f-4a96-b1e4-07c9a6f2d813" },
    { "name": "Backoffice", "key": "d27b…", "readAs": "Admin" }
  ],
  "defaultPageSize": 25,
  "maxPageSize": 200,
  "types": [
    {
      "nodeTypeId": "0c7f9a52-1e4b-4f0a-9a7e-3d1c2b5e8f61", // IEvent
      "name": "Event",
      "properties": [
        { "propertyId": "5a1d3c7e-2b9f-4e61-8c0d-7f3e1a2b4c59" },                    // Title
        { "propertyId": "9e2b4d61-7c3a-4f58-b1e0-2d6f8a9c3e17", "name": "starts" },  // StartsUtc
        { "propertyId": "3c8e1f27-6d4b-4a90-9e5c-1b7d2f4a6e83" },                    // Price
        { "propertyId": "7b4f2e91-3a6c-4d18-8f2b-5e9c1d3a7b46" },                    // Status
        { "propertyId": "1f6a8c34-9b2e-4c57-a3d1-6e4b7f9c2a08" }                     // Venue
      ]
    },
    {
      "nodeTypeId": "4d2e6b81-8f3a-4c19-b7e2-9a5c3d1f6e24", // IVenue
      "name": "Venue",
      "readOnly": true,
      "properties": null
    }
  ],
  "views": [
    { "name": "upcoming", "query": "IEvent.Where(e => e.Status == 1)", "description": "Published events." }
  ]
}
```

Types and properties are referenced by their **datamodel ids**, so renaming a property in the
model does not break the endpoint, except that a field without a name of its own follows the
rename. The **Types** view fills in the ids, so start a file there.

| Field | Default | What it does |
|---|---|---|
| `id` | from the file name | Identifies the endpoint. |
| `name`, `description` | | Shown in the admin UI, the explorer and the generated code. The file is named after `name`. |
| `url` | `/graphql` | The path the endpoint answers on. Case and a trailing slash do not matter. |
| `enabled` | `true` | When `false`, the url is not answered and requests pass on to the application. |
| `mode` | `Selected` | `Selected` exposes what `types` lists. `WholeDatamodel` exposes every node type and property, and follows the datamodel as it changes. |
| `exactNames` | `false` | Use the datamodel's names as they are, not GraphQL-style names ([§33.3](#333-the-schema)). |
| `allowMutations` | `false` | Adds create, update and delete fields ([§33.6](#336-mutations)). |
| `enableIntrospection` | `true` | Serves the schema: `__schema`, `__type`, `?sdl` and the explorer's data. Queries work either way. |
| `enableGetRequests` | `true` | Accepts `GET ?query=` requests. POST is always accepted. |
| `enableExplorer` | `false` | Serves the explorer page on the url ([§33.8](#338-the-explorer-and-the-facet-page)). |
| `enableFacetSearch` | `false` | Serves the facet search and its pivot page on the url ([§33.8](#338-the-explorer-and-the-facet-page)). |
| `maxFacetCards` | 200,000 | The most nodes the facet page draws. |
| `defaultNodeTypeId` | none | The type the explorer and the facet page open on. |
| `includeSystemTypes` | `false` | Whole-datamodel mode only: also expose the built-in users, groups, collections and cultures, and your own types that inherit from a user, group or culture. A type inheriting from a collection, such as a website, is always exposed. |
| `apiKeys[]` | none | With any keys, every request needs one that has not expired ([§33.7](#337-over-http)). Each has a `name`, the `key`, `expires` in UTC, and `readAs` with `userId`: who its requests run as ([§33.10](#3310-who-reads-and-the-limits)). |
| `readAs`, `userId` | `Anonymous` | Who requests run as while the endpoint has no `apiKeys`: `Anonymous`, `User` with the user node in `userId`, or `Admin` ([§33.10](#3310-who-reads-and-the-limits)). |
| `maxQueryDepth` | 16 | How deeply a selection may nest, fragments included. |
| `maxIncludeDepth` | 8 | How many relations deep a selection may follow. |
| `defaultPageSize`, `maxPageSize` | 25, 200 | The page size when a query gives none, and the largest allowed. A larger `pageSize` is cut down, not refused. |
| `types[]` | | Selected mode only. Each entry has `nodeTypeId`, and optionally `name` (the GraphQL type name), `singleName` and `listName` (the root field names), `readOnly` and `properties`. |
| `views[]` | | Each view has `name`, `query` and `description` ([§33.5](#335-views)). |

In `types[]`, `"properties": null` exposes every property of the type, and a list exposes only the
properties it names, each with a `propertyId` and an optional field `name`. In `apiKeys[]`, leave
out `expires` for a key that never expires. `readAs` is `Anonymous` (the default), `User` or
`Admin`, and a `User` key names the user node in `userId`; saving refuses a user key without a user,
or with one the database does not have. An endpoint without keys says the same two for itself, beside
`apiKeys`.

Hidden node types and inner node types are never exposed, in either mode; listing one in `types[]`
leaves it out with a warning. A file written by hand is not checked as the editor checks it: an
endpoint whose `url` another endpoint already serves is not served, and the server's trace says so.

### 33.3 The schema

Every exposed node type gets a GraphQL type and two root fields on `Query`:

- one that fetches a node by id, such as `event(id: ID!)`;
- one that returns a page of nodes, such as
  `events(filter, search, orderBy, descending, page, pageSize, ids)`.

Every node type implements the `Node` interface and its four system fields: `id` (the node's
`Guid`), `name` (its `IName.Name`, null for a type without a name,
[Node names](#node-names-iname)), `createdUtc` and `changedUtc`. Here is the schema of the endpoint
above, trimmed:

```text
type Query {
  event(id: ID!): Event
  events(filter: EventFilterInput, search: String, orderBy: EventOrderBy, descending: Boolean = false,
         page: Int = 0, pageSize: Int, ids: [ID!]): EventResult!
  venue(id: ID!): Venue
  venues(filter: VenueFilterInput, search: String, orderBy: VenueOrderBy, descending: Boolean = false,
         page: Int = 0, pageSize: Int, ids: [ID!]): VenueResult!
  upcoming(filter: EventFilterInput, search: String, orderBy: EventOrderBy, descending: Boolean = false,
           page: Int = 0, pageSize: Int, ids: [ID!]): EventResult!
}

interface Event implements Node {
  id: ID!
  name: String
  createdUtc: DateTime!
  changedUtc: DateTime!
  price: Decimal!
  starts: DateTime!
  status: EventStatus!
  title: String
  venue: Venue
}

type EventNode implements Node & Event { ... }   # the same fields

interface Venue implements Node {
  ...                            # the system fields; name is the venue's IName.Name
  capacity: Int!
  events(top: Int): [Event!]!
  location: GeoCoordinate
}

type EventResult {
  items: [Event!]!
  totalCount: Int!
  pageIndex: Int!
  pageSize: Int
  durationMs: Float!
}

enum EventOrderBy { price starts status title }
enum EventStatus { Draft Published SoldOut Cancelled }

input EventFilterInput {
  price: DecimalFilterInput
  starts: DateTimeFilterInput
  status: EventStatusFilterInput
  title: StringFilterInput
  venue: RelatedNodeFilterInput
  and: [EventFilterInput!]
  or: [EventFilterInput!]
  not: EventFilterInput
}
```

**Names.** By default, names follow GraphQL conventions. With `exactNames`, the datamodel's names
are used as they are:

| | Default | With `exactNames` |
|---|---|---|
| Type | `Article` | `Article` |
| Field | `title` | `Title` |
| Root fields | `article`, `articles` | `Article`, `Articles` |
| Mutations | `createArticle`, … | `CreateArticle`, … |

- `IName.Name` is the field `name` itself, so filters, `orderBy` and mutation inputs call it `name`
  too. Under exact names, or named otherwise by the endpoint, it is a field of its own beside `name`.
- System fields keep their names. A property that would clash with one gets `Value` added: a type's
  own `Name`, one that is not `IName.Name`, becomes `nameValue`, as properties clashing with `id`,
  `createdUtc` and `changedUtc` do.
- A field name that is taken gets `_2` added. A type name that is taken gets the namespace in
  front (`Shop_Models_Event`), and a root field name that is taken gets the type name after it.
  Each comes with a warning.
- An inherited property keeps the field name its base type gives it. A different name set on the
  subtype is ignored, with a warning.

> **Name your interface types.** In whole-datamodel mode, an interface such as `IEvent` keeps its
> name, so its root fields are `iEvent` and `iEvents`. In the *Selected* mode, name the type
> `Event`, as the file above does, to get `event`, `events` and `createEvent`.

**Interfaces.** A datamodel interface becomes a GraphQL interface, plus an object type for the nodes
created as that interface (`db.Create<IEvent>()`), since GraphQL values cannot have an interface
type. The object type drops the leading `I` (`IEvent` gives `Event`), or adds `Node` when it cannot
(`Event` gives `EventNode`). Queries use the interface name; `__typename` returns the object type.

A class with exposed subclasses also gets an interface, `<Class>Interface`, so a field of the
class's type can return subclass nodes. Read a subclass's own fields with `... on Subclass { }`. A
node of a type the endpoint does not expose is shown as its nearest exposed ancestor.

**How properties map:**

| Datamodel property | GraphQL field | `filter` operators | In `orderBy` | Mutation input |
|---|---|---|---|---|
| `bool` | `Boolean!` | `eq` `ne` | yes | `Boolean` |
| `int` | `Int!` | `eq` `ne` `gt` `gte` `lt` `lte` `in` `nin` | yes | `Int` |
| enum (`int` with an enum type) | the enum, by name | `eq` `ne` `in` `nin` | yes | the enum |
| `long` | `Long!` | as `int` | yes | `Long` |
| `double`, `float` | `Float!` | as `int` | yes | `Float` |
| `decimal` | `Decimal!` | as `int` | yes | `Decimal` |
| `string` | `String` | `eq` `ne` `in` `nin` | yes | `String` |
| `DateTime`, `DateTimeOffset` | `DateTime!`, an ISO-8601 UTC string | `eq` `ne` `gt` `gte` `lt` `lte` | yes | `DateTime` |
| `TimeSpan` | `String!` | – | – | `String`, such as `"01:30:00"` |
| `Guid` | `ID!` | `eq` `ne` `in` `nin` | – | `ID` |
| `string[]`, `Guid[]`, enum `[]` | `[String!]!`, `[ID!]!`, `[Enum!]!` | – | – | a list |
| `GeoCoordinate` | `GeoCoordinate { latitude longitude }`, null when unset | – | – | `GeoCoordinateInput` |
| `FileValue` | `FileInfo { name size width height contentType url }`, null when empty | – | – | – |
| relation, "one" side | the related type | `eq` `in` (by id) | – | `ID` |
| relation, "many" side | `[T!]!` with a `top` argument | `eq` `in` (by id) | – | `[ID!]`, which replaces the whole set |
| `Reference<T>` | `T` | `eq` `in` (by id) | – | `ID` |
| `References<T>` | `[T!]!` with a `top` argument | – | – | `[ID!]` |
| `Embedded`, `EmbeddedMap`, `byte[]`, `float[]`, `object`, password | left out | | | |

A relation or reference to a type the endpoint does not expose is left out, with a warning in the
*Selected* mode. Its filter stays, since it takes only an id.

The system fields `id`, `createdUtc` and `changedUtc` can be selected but not filtered or ordered
by. A type with nothing to filter on has no `filter` argument, and one with nothing to order by has
no `orderBy` or `descending`.

### 33.4 Querying

A list root field returns a page: `items`, `totalCount` (the matches before paging), the
`pageIndex` and `pageSize` used, and `durationMs`. Its arguments:

| Argument | What it does |
|---|---|
| `filter` | Conditions on the type's fields. All must match; `and`, `or` and `not` combine them. |
| `search` | Free-text search, matched as `WhereSearch` does ([§21](#21-text-and-semantic-search)). It filters, so the result is not ordered by relevance. |
| `orderBy`, `descending` | Order by one field. Only orderable fields are in the enum. Without `orderBy`, nodes come in the store's order. |
| `page`, `pageSize` | A zero-based page index, and the page size: `defaultPageSize` when not given, capped at `maxPageSize`. |
| `ids` | Only the nodes with these ids. |

```graphql
query Upcoming($from: DateTime!) {
  events(filter: { starts: { gte: $from } }, orderBy: starts, pageSize: 2) {
    totalCount
    items { id title starts price venue { name } }
  }
}
```

```json
{
  "data": {
    "events": {
      "totalCount": 3,
      "items": [
        { "id": "7e51b1dd-a7a1-4c99-b16b-4f373ab2573b", "title": "Concert 2",
          "starts": "2026-11-02T19:00:00.0000000Z", "price": 200, "venue": { "name": "Opera House" } },
        { "id": "1459bd5a-9b4d-48c1-8c49-288fff8d5a2e", "title": "Concert 3",
          "starts": "2026-11-03T19:00:00.0000000Z", "price": 300, "venue": { "name": "Opera House" } }
      ]
    }
  },
  "extensions": { "durationMs": 46.223 }
}
```

**Filters.** A filter has one entry per field, each holding operators. Several operators on one
field must all match, so `{ price: { gte: 100, lt: 300 } }` is a range. Write enum values by name:

```graphql
{
  cheapOrSoldOut: events(filter: { or: [ { price: { lt: 150 } }, { status: { eq: SoldOut } } ] }) { totalCount }
  notAtTheOpera:  events(filter: { not: { venue: { eq: "0b6e…" } } }) { totalCount }
  some:           events(filter: { status: { in: [Published, SoldOut] } }) { totalCount }
}
```

- Relations and references are filtered by the related node's id only, with `eq` or `in`
  (`{ venue: { id: { eq: "0b6e…" } } }` works too). To filter on a venue's name, get the venue ids
  from a `venues` query first.
- On a "many" relation, the condition matches when one of the related nodes has that id.
- Strings match by equality only. Use `search` to match text.

**Following relations.** A relation field returns the related nodes, loaded with the root field's
query. A "many" field returns all of them unless `top` limits them:

```graphql
{
  venues {
    items {
      name
      events(top: 3) { title starts }
    }
  }
}
```

Nested lists cannot be filtered or ordered. Start from the other side instead, for example
`events(filter: { venue: { eq: $venue } }, orderBy: starts)`.

**Files.** A file property gives a `FileInfo`: `name`, `size`, `contentType`, `width`, `height`,
and the `url` that `db.GetUrl(file)` gives ([§18.1](#181-asset-urls-files-variants-and-deeplinks)).
Give `url` a `width`, `height`, `crop` (`Fill`, `Fit`, `Stretch`, `Auto`), `format` (`Jpeg`,
`Png`, `Webp`, `Avif`, `Gif`) or `quality`, and it points to an image made from the file, or from a
frame of a video. The image is made when the URL is first requested. Aliases ask for several sizes.
If `Venue` had a `[FileProperty] FileValue Photo`:

```graphql
{
  venues {
    items {
      name
      photo {
        url
        thumbnail: url(width: 320, height: 180, crop: Fill)
        large: url(width: 1600, format: Webp, quality: 80)
      }
    }
  }
}
```

Other files ignore the image arguments. Without `format`, the server picks one
([Image variants adapt by default](#image-variants-adapt-by-default)). URLs are relative unless the
URL manager has a host (`PrimaryBaseAddress` or `BaseAddressAssets`). For clients on another
origin, `url(absolute: true)` adds the scheme and host of the request. Serving the URL is the web
application's job, as for any asset URL ([§18](#18-urls-and-the-url-manager)).

**The rest of GraphQL** works as the specification says: variables with defaults, aliases,
fragments, `@include` and `@skip`, `__typename`, several root fields in one request, and several
operations in one document with `operationName`. Subscriptions are not supported.

**Errors.** A request that cannot run at all gets `errors` and no `data`. That happens for a syntax
error, an unknown field, a wrong variable, or a depth limit:

```json
{ "errors": [ { "message": "Field \"nope\" is not defined on type \"Event\".", "locations": [ { "line": 1, "column": 20 } ] } ] }
```

A root field that fails while running, such as one given a malformed id or a rejected mutation,
becomes `null` with an error that carries its `path`. The other root fields still answer.

### 33.5 Views

A view is a root field defined by a query. It returns the same result type as the type's list field
and takes the same arguments, so clients can still filter, search, order and page within it. The
view's own query is applied first:

```json
"views": [
  { "name": "upcoming", "query": "IEvent.Where(e => e.Status == 1)", "description": "Published events." },
  { "name": "jazz",     "query": "IEvent.WhereSearch(\"jazz\").OrderBy(e => e.StartsUtc)" }
]
```

```graphql
{ upcoming(orderBy: starts, pageSize: 10) { totalCount items { title starts } } }
```

The query is written in the text form of the query language ([§20](#20-filtering-with-where)). It
starts with a type's code name, without its namespace, and uses the datamodel's property names, not
the endpoint's. Enum values are written as numbers. A view can use only methods that keep the
result a set of nodes the endpoint can page:

`Where`, `WhereSearch`, `WhereInIds`, `WhereIn`, `WhereTypes`, `Relates`, `RelatesNot`,
`RelatesAny`, `OrderBy`, `WhereCulture`, `WhereCultureFallback`, `WhereHidden` and `Traverse`.

`Page`, `Include`, `Select` and `Count` are not allowed, because the endpoint adds paging and
includes itself. A view whose type the endpoint does not expose is left out, with a warning.

Use a view to give clients a selection they cannot build with `filter`: an `or` across relations, a
traversal, or a culture.

### 33.6 Mutations

With `allowMutations` on, every exposed type that can be created gets three fields on `Mutation`:

```text
type Mutation {
  createEvent(input: EventInput!): EventNode
  updateEvent(id: ID!, input: EventInput!): Event
  deleteEvent(id: ID!): Boolean!
}

input EventInput { price: Decimal  starts: DateTime  status: EventStatus  title: String  venue: ID }
```

Types marked `readOnly` get none, which is why there is no `createVenue` here, and neither do
interfaces that a class implements. An abstract type gets `update` and `delete` but no `create`:
they act on its nodes, which are of the types inheriting it. The input has the fields that the
table in [§33.3](#333-the-schema) gives a mutation input, so no files.

```graphql
mutation NewEvent($venue: ID!) {
  createEvent(input: { title: "Late show", price: 250, status: Published,
                       starts: "2026-12-01T21:00:00Z", venue: $venue }) {
    id
    title
    venue { name }
  }
}
```

- **create** inserts a node with a new id. Properties the input leaves out get the type's default
  values. The new node is read back, so the selection can follow its relations.
- **update** changes only the fields the input gives. `null` sets a field back to its default
  value. A "many" relation field replaces the whole set of related nodes, and `null` or `[]`
  removes them all. An id that no node has gives `null` with an error.
- **delete** returns `true`, or `false` when no node has the id.

"No node has the id" means no node the request reads: `update` and `delete` look the node up as the
request's reader ([§33.10](#3310-who-reads-and-the-limits)), and the node a `create` or `update`
returns is read back the same way, so it is `null` when the reader cannot see it.

```graphql
mutation {
  updateEvent(id: "7e51b1dd-…", input: { price: 300, status: SoldOut }) { title price status }
  deleteEvent(id: "1459bd5a-…")
}
```

Relations and references take the related node's id. A relation is set, not added to: giving an
event a new venue moves it from its old one.

Each mutation field is one transaction, run in the order written. The datamodel's validation rules
([§3](#3-scalar-properties-and-their-attributes)) apply, and a rejected change becomes an error on
its field. Files cannot be set through GraphQL: upload them as described in
[§17](#17-uploading-files).

**Who writes.** A mutation writes as whoever its request reads as
([§33.10](#3310-who-reads-and-the-limits)), so write access is checked for that reader: a change it
may not make is rejected, with an error on its field. An anonymous visitor changes only what everyone
may edit, and makes no users, as users are the administrators' alone. Everything is everyone's to edit
unless a node, its type, its collection or the database names a group, so give a client that writes a
key that reads as a user, and give that user's group what the client may change.

On an endpoint made in the admin UI, the transaction runs through the database's `NodeStore`, so
transaction plugins ([§15](#15-transactions)) see it. A code-first endpoint writes through its
`TransactionExecutor` ([§33.9](#339-code-first-mapping-an-endpoint-in-programcs)): by default
`IDataStore.Execute`, which skips transaction plugins.

### 33.7 Over HTTP

| Request | Answer |
|---|---|
| `POST {url}` with `{ "query", "operationName", "variables" }` as `application/json` | The result, as `application/graphql-response+json`. |
| `POST {url}` with the query as the body, `Content-Type: application/graphql` | The same. |
| `GET {url}?query=…&variables=…&operationName=…` | The same, when `enableGetRequests` is on. Otherwise `405`. |
| `GET {url}?sdl` | The schema as SDL text, when introspection is on. Otherwise `403`. |
| `GET {url}` from a browser (`Accept: text/html`), or `?explorer` | The explorer or the facet page, when switched on ([§33.8](#338-the-explorer-and-the-facet-page)). |
| `OPTIONS {url}` | `204` with `Allow: GET, POST, OPTIONS`. |

The explorer page and its files are served without an API key, since the page is where the key is
typed in. Every other request, `OPTIONS` and `?sdl` included, needs the key when the endpoint has
keys.

The status codes are:

- `200` when there is `data`, even if some fields failed;
- `400` when the request produced no data at all (syntax, validation, variables), the body is
  empty or not valid JSON, or a GET has no `query`;
- `401` when the API key is missing, wrong or expired;
- `403` when the key reads as a user the database does not have, or for `?sdl` and the explorer's
  data while introspection is off;
- `404` for the facet page's requests while the facet search is off;
- `405` for a GET query while `enableGetRequests` is off, and for methods other than GET, POST and
  OPTIONS;
- `500` when an endpoint made in the admin UI cannot build its schema;
- `503` while the database is not open.

A response with a status other than `200` and `400` carries `{ "errors": [ { "message" } ] }`
with the reason.

Every result carries `extensions.durationMs`, the time the request took on the server.

**API keys.** An endpoint with `apiKeys` needs one of them on every request, in an `X-Api-Key`
header or as `Authorization: Bearer <key>`. An expired key gets a `401` that says so, and when
every key has expired, every request is turned away. Give each client its own key. To replace one,
add the new key, move the client over, then remove the key it replaces or let it expire. A key also
says who its requests read as, so two clients of one endpoint can see different nodes.

```bash
curl -s https://example.com/api/graphql -H "Content-Type: application/json" -H "X-Api-Key: $KEY" \
  -d '{"query":"query($n:Int){ events(pageSize:$n){ totalCount items { title } } }","variables":{"n":5}}'
```

```typescript
const response = await fetch("/api/graphql", {
  method: "POST",
  headers: { "Content-Type": "application/json", "X-Api-Key": apiKey },
  body: JSON.stringify({ query, variables: { from: "2026-11-01T00:00:00Z" } }),
});
const { data, errors } = await response.json();
```

The editor's **Code** view writes typed clients like this for you, in TypeScript and C#.

A browser on another origin needs the application's own `UseCors`, called before `UseRelatudeDB`.
The CORS middleware answers the browser's preflight request itself, so the endpoint never sees it.

### 33.8 The explorer and the facet page

Two switches put a page on the endpoint's url, for a browser that opens it. With both on, the page
has a tab for each, and `?explorer` opens the explorer directly.

**The explorer** (`enableExplorer`) builds, runs and documents queries, much like GraphiQL. It has:

- a schema tree to build a query by ticking fields, and documentation for every type and field;
- an editor with completion and validation, and results as JSON or as a table;
- the code to run a query in curl, PowerShell, JavaScript, TypeScript, C#, Python, Java and Go;
- a guide of runnable examples in the endpoint's own names.

It reads the schema through introspection, so it stays empty when introspection is off. The page
loads without an API key and asks for one, which it keeps for the browser session. The admin UI's
**Explorer** view is the same explorer, run against the draft.

**The facet page** (`enableFacetSearch`) is the admin UI's faceted search
([§28](#28-faceted-search)) as a public page: a facet rail beside a visual pivot of the matching
nodes. It uses only what the endpoint exposes, its types and facets on their exposed properties,
and opens on `defaultNodeTypeId` or the first type. A facet on a relation or reference needs the
target type exposed too. It differs from the admin UI's faceted search in three ways:

- it uses the datamodel's names, because the endpoint's renames apply only to its schema;
- it matches text by words only, since a semantic search would make a paid AI call per keystroke
  on a page anyone can open;
- it draws at most `maxFacetCards` nodes, the first ones of a larger result.

The page's requests go to `?facets=…` on the same url, behind the same API key. The server answers
them for endpoints made on the API page; a code-first endpoint needs `FacetSearch`
([§33.9](#339-code-first-mapping-an-endpoint-in-programcs)).

### 33.9 Code-first: mapping an endpoint in Program.cs

`MapRelatudeDBGraphQL` maps one route that exposes the **whole datamodel** in GraphQL-style names,
with its options set in code. An interface `IEvent` gives the root fields `iEvent` and `iEvents`
([§33.3](#333-the-schema)).

```csharp
using Relatude.DB.Datamodels;    // QueryContext
using Relatude.DB.GraphQL;
using Relatude.DB.NodeServer;

app.UseRelatudeDB();
app.MapRelatudeDBGraphQL("/graphql", o => {
    // the store to answer from
    o.StoreResolver = _ => RelatudeDBRuntime.AdminDB.Datastore;
    // read as an anonymous visitor, in the culture the request names
    o.QueryContextFactory = http =>
        QueryContext.Anonymous.Culture(http.Request.Query["culture"].FirstOrDefault());
    // for mutations: run them through the NodeStore, so transaction plugins see them,
    // as whoever the request reads as, so write access is checked
    o.TransactionExecutor = (_, transaction, reader) =>
        RelatudeDBRuntime.AdminDB.Context.With(reader ?? QueryContext.Anonymous).Create().Execute(transaction);
    o.TypeFilter = type => type.CodeName != "IAttendee";   // keep a type out of the schema
    o.EnableExplorer = true;
    o.EnableFacetSearch = true;
    o.FacetSearch = RelatudeDBRuntime.Server.GraphQL.FacetSearch;
});
```

| Option | Default | What it does |
|---|---|---|
| `StoreResolver` | `IDataStore` from the request's services | The store to answer from. `AddRelatudeDB` registers no `IDataStore`, so set this, as above. While it returns `null` or throws, such as before the database opens, the route answers `503`. |
| `QueryContextFactory` | an anonymous visitor | The query context per request: user, culture, unpublished or hidden nodes ([§29](#29-cultures-visibility-and-scoped-stores)). A request reads as an anonymous visitor when there is no factory or it returns `null`. |
| `TransactionExecutor` | `IDataStore.Execute` | Runs a mutation's transaction. It gets the store, the transaction and the request's query context. The default runs the transaction in that context, so write access is checked, and skips transaction plugins. One of your own that leaves the context out writes as the store it uses, whoever asks. |
| `TypeFilter` | none | Return `false` to keep a node type out of the schema. Hidden and inner node types, and the system types unless `IncludeSystemTypes`, are out already. |
| `FacetSearch` | none | Answers the facet page's requests. |
| `AllowMutations`, `EnableIntrospection`, `EnableGetRequests`, `EnableExplorer`, `EnableFacetSearch`, `MaxFacetCards`, `IncludeSystemTypes`, `MaxQueryDepth`, `MaxIncludeDepth`, `DefaultPageSize`, `MaxPageSize` | as in [§33.2](#332-the-definition-file) | The same settings as the definition file. |

An endpoint mapped this way has no API keys. Protect its path with the application's own
middleware or a reverse proxy. The route builds its schema on the first request, and again when the
store is replaced, for example by a soft restart.

**Without HTTP.** `RelatudeGraphQL` runs requests from your own code. It takes a data store and
options, or a definition:

```csharp
var gql = new RelatudeGraphQL(db.Datastore, new GraphQLOptions { AllowMutations = true });
var request = new GraphQLRequest { Query = "{ iEvents { totalCount } }" };
GraphQLResult result = gql.Execute(request, QueryContext.Anonymous);   // without one: the store's default context
string json = result.ToJson();
string sdl = gql.ToSDL();
IReadOnlyList<string> warnings = gql.Warnings;   // what the schema left out or named otherwise
```

An instance is immutable and safe to share. Its schema is the one the datamodel had when it was
built. Without a query context, a request reads in the store's default context, which for a
database the server opens is the master admin. `url(absolute: true)` on a file needs
`GraphQLRequest.Origin` (such as `"https://example.com"`), which the HTTP handler sets from the
request.

### 33.10 Who reads, and the limits

**Who reads.** Every query runs in a query context
([§29](#29-cultures-visibility-and-scoped-stores)), and an endpoint, its facet page included, shows
only what that context can read.

- An endpoint made in the admin UI reads as its request's API key says (`readAs`), or, when it has no
  keys, as the endpoint itself says:
  - `Anonymous`, the default: the published nodes that are not hidden and that everyone may read
    (`QueryContext.Anonymous`);
  - `User`: the user node `userId` names, with what its user type and its groups may read. If the
    user is deleted, the requests are turned away with a `403`;
  - `Admin`: the master admin, every published node that is not hidden, whatever its access.
    Keep such a key on servers you control. On an endpoint without keys it opens every node of the
    exposed types to anyone who can reach the url; saving warns of it.
- A code-first endpoint reads in the context its `QueryContextFactory` returns, such as a signed-in
  user read from the request, and as an anonymous visitor without one.

Mutations write as the same reader ([§33.6](#336-mutations)).

**Keeping it closed.** The switches that matter:

- `apiKeys` turns away every request without a valid key, the facet page's data included.
- With `enableIntrospection` off, the schema is not served (`__schema`, `__type`, `?sdl` and the
  explorer). Queries themselves are not affected.
- With `enableGetRequests` off, a query cannot be put in a link.
- Leave `allowMutations` off unless the endpoint has a key, and mark types that clients must not
  change as `readOnly`.

**The limits** keep one request from costing too much:

- `maxQueryDepth` caps how deeply a selection nests;
- `maxIncludeDepth` caps how many relations deep it goes;
- `maxPageSize` caps the page size.

A request over a depth limit is refused as a whole, with an error and no data. A page size over the
maximum is cut down to it. A "many" relation field without `top` returns all its related nodes, so
where one node has thousands of related nodes, query from the other side or use a view.

---

## 34. AI services

`db.Services` gives your code five AI services. Each goes through a provider configured for the
database, so your code uses the installation's account and needs no vendor keys of its own.

| Service | Reached through | What it does | Settings |
|---|---|---|---|
| **Text** | `db.Services.AI` | Embeddings and completions. Semantic search ([§21](#21-text-and-semantic-search)) uses the embeddings by itself | `AISettings` ([§12.1](#aisettings--embeddings-completions-and-the-vector-index)) |
| **Images** | `db.Services.Imaging` | Creates and changes images, describes them and answers questions about them | `ImagingSettings` |
| **Files to text** | `db.Services.FileToText` | The text of documents, PDFs, e-mails and pictures (by OCR), and transcripts of recordings | `FileToTextSettings` |
| **Translation** | `db.Services.Translation` | Translates texts and detects their language | `TranslationSettings` |
| **Voice** | `db.Services.Voice` | Reads texts aloud, as MP3 or WAV | `VoiceSettings` |

On a server, all but text work without any settings. They call the hosted
Relatude services and charge each call to the installation's license, which needs an API key
([§35.4](#354-connecting-an-installation)). Text needs `AISettings`, either for the hosted service
or for your own OpenAI, Azure OpenAI or Anthropic account
([§34.1](#341-text-embeddings-and-completions)). Each service is an interface, so you can swap the
hosted service for a provider of your own ([§35.2](#352-a-provider-of-your-own)) without changing
the code that calls it.

The database also calls Images and Files to text itself when file analysis is turned on: it reads
the text of uploaded files and describes uploaded pictures, so they can be found by search
([§6.1](#61-file-analysis)).

`ImagingSettings`, `FileToTextSettings`, `TranslationSettings` and `VoiceSettings` share these
keys. On a server you usually set none of them:

| Key | What it does |
|---|---|
| `TypeName` | Empty or `RelatudeServices` for the hosted service, otherwise your own provider's type |
| `ServiceUrl` | Set it only for a self-hosted service |
| `ApiKey` | Only where there is no license key: a store built from code, or your own provider |
| `CacheType` | Where answers are kept on the server: `Native` (the default), `Memory` or `None`. Not in `VoiceSettings` ([§34.6](#346-prices-answers-kept-and-errors)) |

`db.Services.HasAI`, `HasImaging`, `HasFileToText`, `HasTranslation`, `HasVoice`,
`HasIPLookup`, `HasSMS` and `HasEmail` tell you whether a service is there. `db.Services.AI` and the others throw an exception
saying how to configure the service when it is not, so check first on a path that has to work
either way. A store built from code, without a server, is given its providers in the `NodeStore`
constructor: `new NodeStore(datastore, imaging: new RelatudeServicesImagingProvider(settings))`.

### 34.1 Text: embeddings and completions

```csharp
// a completion with the configured model, or with a model from CompletionModelsByKey
string summary = await db.Services.AI.GetCompletionAsync("Summarise in one sentence: " + article.Body);
string careful = await db.Services.AI.GetCompletionAsync(prompt, modelKey: "strong");

// one vector per paragraph, in order
List<float[]> vectors = await db.Services.AI.GetEmbeddingsAsync(["first paragraph", "second paragraph"]);
```

To use the hosted Relatude AI service, set `AISettings` for the database
([§12.1](#aisettings--embeddings-completions-and-the-vector-index) lists every key and provider):

```jsonc
"AISettings": {
  "TypeName": "RelatudeServices",
  "CompletionModel": "fast",
  "CompletionModelsByKey": { "strong": "thorough" }
}
```

- **Model names.** The hosted service has its own model keys: `embedding-small` and
  `embedding-large` for `EmbeddingModel`; `fast` (the default), `balanced` and `thorough` (smarter
  but slower) for `CompletionModel`. Leave them empty for the service's default.
  `CompletionModelsByKey` maps your own keys onto them.
- **Semantic search** computes embeddings by itself, so most applications never call
  `GetEmbeddingsAsync`.
- **Embeddings are cached** on the server by text and model (`AISettings.CacheType`), so each text
  is paid for once. Completions are not cached.

#### Instructions, conversations and pictures

`GetChatCompletionAsync` takes an `AIChatRequest`: your instructions apart from what the user wrote,
the conversation so far, and pictures for the model to look at.

```csharp
byte[] screenshot = await db.FileDownloadAsync(ticket, t => t.Screenshot);

// one question with a picture
string answer = await db.Services.AI.GetChatCompletionAsync(
    new AIChatRequest("Why can't I publish this page?", AIImage.FromBytes(screenshot)) {
        Instructions = "You help the editors of our website. Answer in one short paragraph.",
    });

// a conversation, with a model from CompletionModelsByKey and a limit of its own
string next = await db.Services.AI.GetChatCompletionAsync(new AIChatRequest(
    AIChatMessage.User("Hi"),
    AIChatMessage.Assistant("Hello, how can I help?"),
    AIChatMessage.User("What is on my screen?", AIImage.FromBytes(screenshot, detail: "low"))) {
    Instructions = "You help the editors of our website.",
    ModelKey = "strong",
    MaxOutputTokens = 800,
});
```

- **Instructions** are sent as the system prompt: a system message for OpenAI and Azure OpenAI,
  `system` for Anthropic. Kept apart, the user's text is less easily taken for instructions.
- **Pictures** are PNG, JPEG, GIF or WebP, and only a user message carries them.
  `AIImage.FromBytes` reads the type from the bytes; `new AIImage(bytes, "image/png", "high")` names
  it. `Detail` is `low`, `high` or `auto` (the default); a low look costs less. Anthropic has no such
  setting and ignores it.
- **`db.Services.AI.SupportsImages`** says whether the provider can send pictures. Every built-in
  provider can, though with an OpenAI-compatible endpoint the model has to take pictures too. A
  provider of your own that does not implement chat gets the request as one prompt, and pictures
  throw `NotSupportedException`.
- **`RelatudeServices`** sends the instructions and the turns as they are, each message with its own
  pictures: at most 8, 5 MB each and 16 MB together.
- A request of one user message, without instructions or pictures, is the same call as
  `GetCompletionAsync`.

#### Effort, and why the model stopped

A reasoning model thinks before it answers. `Effort` says how hard: `AIEffort.Low`, `Medium` or
`High` (`Minimal` where the model has it), null for the model's own default. Less effort answers
sooner and costs less; more reasons further. `GetChatResultAsync` gives the whole answer: why the
model stopped, the tokens it used and, from the Relatude AI service, what it cost.

```csharp
AIChatResult result = await db.Services.AI.GetChatResultAsync(new AIChatRequest(question) {
    Instructions = "You answer questions about our products.",
    ModelKey = "strong",
    Effort = AIEffort.Medium,
    MaxOutputTokens = 8000,
});
if (result.WasCut) { /* it reached MaxOutputTokens: the text is cut short, or empty */ }
// result.Usage: InputTokens (CachedInputTokens among them), OutputTokens (ReasoningTokens among them)
// result.FinishReason, result.Effort, result.Credits, result.CreditsLeft
```

- **`MaxOutputTokens` bounds the thinking too.** A reasoning model that thinks long can spend it all
  and answer nothing, `FinishReason` `length` (`WasCut`) and an empty text. Give it room: thousands
  of tokens, not hundreds. You pay for the tokens used, not the ceiling.
- **Where it goes.** OpenAI and Azure OpenAI get `reasoning_effort`, and a model that does not
  reason refuses it. The Azure provider's default `api-version`, `2024-10-21`, does not take it: set
  `AISettings.ApiVersion` to `2024-12-01-preview` or later to use `Effort` on Azure. The Relatude AI
  service sends it to the models that reason and leaves it out for the others, and says in `Effort`
  what the model ran with. Anthropic leaves it out.
- **What is known.** Each part of the result is null where the provider does not say: a provider of
  your own that does not implement `GetChatResultAsync` gives the text alone. `FinishReason` is
  `stop`, `length`, `content_filter` or `tool_calls` (`AIFinishReason`) whichever the provider.
- **What it costs on the Relatude AI service.** The tokens the call used, as the vendor counts them,
  each weighted by the model: input, input read from the vendor's prompt cache (cheaper), and output,
  the thinking among it, which costs the most. `fast`, `balanced` and `thorough` cost more in that
  order. A share of the input is charged before the call and the rest once the model has answered.
  `GET /api/ai/models` with the license key lists every model's weights and efforts.

#### Keeping an answer

A completion is made afresh every time unless the request says `CacheAnswer = true`. Then your
server keeps the answer and gives it back, at no cost, to the same request. Use it where the answer
should not change from call to call, such as a translation.

```csharp
AIChatResult result = await db.Services.AI.GetChatResultAsync(new AIChatRequest(text) {
    Instructions = "Translate into French. Answer with the translation alone.",
    CacheAnswer = true,
    CacheAnswerIf = r => !r.Text.StartsWith("Sorry"),
});
// result.Cached: given from your server, Credits 0
```

- **The same request.** An answer is kept by everything that decides it: the provider and its
  models, `ModelKey`, `Effort`, `MaxOutputTokens`, the instructions, every message (pictures by
  their content), the tools, `ToolChoice` and `ResponseSchema`. `CacheKey` is left out, as it only
  routes calls to the vendor's prompt cache.
- **What is not kept.** An answer cut short (`WasCut`), withheld (`content_filter`) or empty, and one
  `CacheAnswerIf` turns down, so an answer you cannot use is asked for again next time.
- **Where.** In `native.completion.cache.bin`, beside the other answer caches, for 90 days.
  `ClearAiCache` empties it. A store built from code keeps nothing unless it is given a cache:
  `new NodeStore(data, aiAnswers: new NativeKvServiceAnswerCache(path))`.
- **A provider you call yourself** keeps its answers in the same place through
  `db.Services.WithAnswerCache(provider, CachingAIProvider.IdentityOf(settings))`.
- **Looking without asking.** `db.Services.AI.TryGetCachedAnswer(request)` gives the answer kept, or
  null, and sends nothing. `CachingTranslationProvider.TryGetCached` does the same for translations.

#### Tools

A model can ask for your code to be called. Give the request the tools there are, each with a name,
a description written for the model and the JSON Schema of its arguments. The answer then has either
text or the calls the model wants. Make the calls, add the answer and their results to the
conversation, and ask again, until it answers in words.

```csharp
using var schema = JsonDocument.Parse("""
    {"type":"object","properties":{"city":{"type":"string"}},"required":["city"]}
    """);
var tools = new[] { new AITool("weather", "The weather in a city today.", schema.RootElement.Clone()) };

var messages = new List<AIChatMessage> { AIChatMessage.User("Do I need a coat in Bergen?") };
while (true) {
    AIChatResult result = await db.Services.AI.GetChatResultAsync(new AIChatRequest(messages) {
        Instructions = "You help travellers.",
        Tools = tools,
    });
    if (result.ToolCalls.Count == 0) return result.Text;
    messages.Add(result.ToMessage());                       // the model's turn, calls and all
    messages.Add(AIChatMessage.Tool(result.ToolCalls.Select(call =>
        new AIToolResult(call.Id, WeatherIn(call.Arguments().GetProperty("city").GetString()!)))));
}
```

- **`db.Services.AI.SupportsTools`** says whether the provider has them. `RelatudeServices`, `OpenAI`
  and `AzureAI` do, though on an OpenAI-compatible endpoint the model has to take tools too.
  `Anthropic` does not. A provider without them throws `NotSupportedException` for a request with tools, or with a conversation in
  which tools were called.
- **On the Relatude AI service** a request with tools or a `ResponseSchema` goes to its chat route and
  is charged as a completion is, with `Credits` and `CreditsLeft` in the answer. A long conversation
  costs less than its length suggests: what the model has read before it reads from its cache at a
  lower price, and `Usage.CachedInputTokens` says how much that was.
- **A model may ask for several tools in one answer.** Answer each call in one `AIChatMessage.Tool`,
  by its `Id`. `ParallelToolCalls = false` asks for one at a time. A tool that failed answers
  `new AIToolResult(id, why, IsError: true)`, and the model reads why.
- **`ToolChoice`** is `AIToolChoice.Auto` (the default), `None`, `Required`, or the name of the one
  tool to call.
- **Send calls back as they came.** `AIToolCall.ArgumentsJson` is the arguments as the model wrote
  them, and `ToMessage()` keeps them so. Written out again, even with other white space, the
  vendor's prompt cache misses from there on. Keep the tools in the same order from call to call
  for the same reason, and set `CacheKey` to something the calls of one conversation share.
- **`ResponseSchema`** asks for an answer that fits a JSON Schema:
  `ResponseSchema = new("plan", schema)`. A provider without structured answers leaves it out, so
  check the answer all the same.
- **`StreamChatAsync`** gives the answer as it is made: `AITextDelta` for more text,
  `AIToolCallDelta` for a call taking shape, and last an `AIChatDone` with the whole `AIChatResult`.
  The built-in providers do not stream: they give the text as one `AITextDelta` once they have it,
  then the `AIChatDone`. Code written against the deltas works unchanged with a provider that does.
- **`ScriptedAIProvider`** answers from a script, for tests of code that calls tools:
  `new ScriptedAIProvider(ScriptedAIProvider.Calls(new AIToolCall("1", "weather", "{}")), ScriptedAIProvider.Says("Yes."))`.
  `Requests` holds what it was asked.

### 34.2 Images

Images go in as bytes (PNG, JPEG or WebP) and come back as PNG:

```csharp
byte[] photo = await db.FileDownloadAsync(venue, v => v.Photo);

// what the image shows, in Norwegian
var meta = await db.Services.Imaging.ImageToMetaAsync(photo, "nb");
string title = meta.Title;              // "Fullsatt konsertsal"
string[] keywords = meta.Keywords;      // ["konsert", "publikum", "scene", ...]

// change the image and store the result
var cutout = await db.Services.Imaging.RemoveBackgroundAsync(photo);
var larger = await db.Services.Imaging.UpscaleAsync(cutout.Png, 2);
await db.FileUploadAsync(venue, v => v.Photo, larger.Png, "venue.png");
```

| Method | What it returns |
|---|---|
| `CreateImageAsync(description, inspiration?, width?, height?, transparent?)` | A new image from a description, optionally in the style of other images |
| `ManipulateImageAsync(image, instruction, references?, mask?)` | The image changed as instructed ("make it winter"); with a mask, only where it is white |
| `ManipulateImageAsync(image, instruction, size, references?, mask?)` | The same at another size: a width and a height, or `ImagingSize.Auto` for the size the service chooses ([below](#a-change-at-another-size)) |
| `SuggestSizeAsync(image, instruction)` | The size a change should have, without making it |
| `RemoveBackgroundAsync(image)` | The subject on a transparent background |
| `UpscaleAsync(image, factor)` | The image 2 or 4 times larger each way, with added detail |
| `RemoveObjectAsync(image, mask)` | The image without what the mask covers, filled in to match |
| `ExpandImageAsync(image, margins, hint?)` | The image on a larger canvas, with the new space filled in |
| `ShrinkImageAsync(image, margins)` | The image on a smaller canvas, with the subject kept whole |
| `RotateIfNeededAsync(image)` | The image turned upright if it is upside down or on its side ([below](#turning-an-image-the-right-way-up)) |
| `ImageToMetaAsync(image, language?)` | A title, a description and keywords, a focus point, and the objects in the image |
| `AskAboutImageAsync(image, question)` | An answer in words ([below](#asking-about-an-image)) |
| `AskAboutImageBoolAsync(image, question)` | Yes or no, with a certainty from 0 to 100 |
| `VectorizeAsync(image, detail?, shapes?, colours?, gradients?)` | The image drawn again as vector shapes: an SVG ([below](#drawing-an-image-as-an-svg)) |
| `GetOperationsAsync()` | The operations offered, their price and the largest file allowed. Free |

An image answer is an `ImagingImage`: the `Png`, its `Width`, `Height` and `Sha256`, and the price
fields of [§34.6](#346-prices-answers-kept-and-errors).

- **A mask** has the image's size. White or opaque marks what to change; black or transparent marks
  what to keep.
- **Margins** are pixels per side: `new ImageMargins(Top: 100, Left: 50)` or `ImageMargins.All(64)`.
- **`Focus`** is the point to keep when you crop the image, such as the main face. Not every
  provider finds it, so `Focus` can be null and `Objects` empty.
- **Chained calls upload nothing again.** The service keeps each image it receives or makes, by its
  SHA-256, so passing `cutout.Png` on sends only its hash.
- **Text in an image** is read by `db.Services.FileToText`. `ImageToMetaAsync` leaves the words out.

#### A change at another size

A change keeps the image's size unless it is given another. A photograph of a page made a scan of it
needs the page's shape, or the page comes back stretched to the photograph's:

```csharp
var scan = await db.Services.Imaging.ManipulateImageAsync(photo,
    "a scan of the document: only the sheet, flat and straight, the text sharp", ImagingSize.Auto);
```

With `ImagingSize.Auto` the service looks at the image and the instruction first and chooses the
proportions, usually the image's own; a page comes back as a page. The call costs one operation.
`new ImagingSize(1240, 1754)` gives the size yourself. A change with a mask keeps the image's size.

To show the size before paying for the change, ask for it alone:

```csharp
var size = await db.Services.Imaging.SuggestSizeAsync(photo, "a scan of the document");
// size.Keep, size.Width, size.Height, size.Shape: "an A4 page, portrait"
var scan = await db.Services.Imaging.ManipulateImageAsync(photo, "a scan of the document", size.Size);
```

The suggestion is in about as many pixels as the image has. The model draws text again, so check
numbers and names in a scan made this way.

#### Turning an image the right way up

```csharp
var turn = await db.Services.Imaging.RotateIfNeededAsync(photo);
if (turn.Rotated) await db.FileUploadAsync(venue, v => v.Photo, turn.Image!.Png, "photo.png");
```

The service looks at what the image shows (people standing, sky at the top, text the right way) and
turns it clockwise by `Rotation`: 90, 180 or 270 degrees. When the image is upright already, or up
cannot be told, `Rotation` is 0 and `Image` is null. The call costs the same either way. Exif
orientation is applied already; this is for images whose pixels are the wrong way round.

#### Asking about an image

```csharp
var sign = await db.Services.Imaging.AskAboutImageAsync(photo, "Hva står det på skiltet over døra?");
Console.WriteLine(sign.Answer);   // in the language of the question

var dog = await db.Services.Imaging.AskAboutImageBoolAsync(photo, "Is there a dog in the picture?");
bool surelyADog = dog.Answer && dog.Certainty >= 80;
```

`AskAboutImageAsync` answers briefly, and says so when the image does not show what you asked about.
`AskAboutImageBoolAsync` gives `Answer` and `Certainty`, from 0 (a guess) to 100 (plainly shown).
Decide on both: a `false` at 20 says little, while a `false` at 95 means the image shows it is not so.

#### Drawing an image as an SVG

```csharp
var logo = await db.Services.Imaging.VectorizeAsync(scan, ImagingVectorDetail.Simple, colours: 3, gradients: false);
await File.WriteAllTextAsync("logo.svg", logo.Svg);
```

The answer is an `ImagingSvg`: the SVG's text, its `Width` and `Height` as the SVG gives them, and the price
fields. `detail` is `Auto`, `Simple` (fewer shapes) or `Detailed` (fine detail kept). `shapes`, 1 to 16, and
`colours`, 1 to 8, are how many relative to what the service can do; leave them out to let it choose. With
`gradients: false` every shape is one flat colour. Treat the SVG as any SVG from outside: show it in an `<img>`,
or remove scripts before you put it in a page. A provider that cannot vectorize throws `NotSupportedException`.

### 34.3 Files to text

```csharp
byte[] bytes = await db.FileDownloadAsync(contract, c => c.Document);
var result = await db.Services.FileToText.ExtractTextAsync(bytes, "contract.pdf", ["nb", "en"]);
string text = result.Text;
```

The file type is found from the content, not the name. The languages, most likely first, help OCR.
You can pass a stream instead of bytes. In the `FileToTextResult`, `Text` has lines ending in `\n`
and pages separated by a form feed (`PageTexts` splits them). `Truncated` says the text was cut at a
limit, and `Ocr` that some of it was read from pictures. `Title`, `Author` and `Language` are what the
file says about itself.

A file type nothing can read is refused with a 415 before anything is charged. `GetFormatsAsync()`
lists the file types the service reads.

**Recordings and videos** are transcribed. `Timed` is then true, `Duration` is the length in
seconds, and each line of `Text` starts with when it is spoken:

```text
[00:01:02.500 --> 00:01:05.250] And that is how it began.
```

- **For an index**, use `TextWithoutTimestamps`. **For a video player**, use `ToWebVtt()` or
  `ToSrt()`, or `Cues` for the lines one by one.
- **Videos are sent as sound.** The service reads sound only, so your server takes the sound out of
  a video first, with the built-in video converter (FFmpeg, downloaded the first time it is
  needed). A video format the converter cannot read is refused with a 415. A recording is sent as
  it is.
- **Long recordings**, longer than `GetFormatsAsync()`'s `MaxAudioMinutes`, are sent in parts and
  the transcript is put together, timed from the start of the whole. Each part is charged as a file.
- **Progress.** The overload `ExtractTextAsync(stream, fileName, languages, fresh, progress,
  cancellationToken)` reports a `FileToTextProgress`: a `Message` and a `Share` from 0 to 1. While the
  service works on what was sent it says nothing, so `UpTo` is where the share will be once it
  answers and `Seconds` how long the sound sent plays, enough for a progress bar to creep forward.

#### A stored recording's transcript

A recording or video your database holds has its transcript as a file conversion, like a picture's
size: one adjustment, `FileAdjustmentTranscript`, and the text comes back.

```csharp
var path = new PropertyPath(talkId, propertyId);
var vtt = await db.Datastore.GetFileStream(path, new FileAdjustmentTranscript { RequestedFormat = FileFormat.Vtt });
string track = db.GetUrl(talk.Recording, new FileAdjustmentTranscript { RequestedFormat = FileFormat.Vtt });
// <video src="…"><track kind="captions" src="@track" srclang="en"></video>
```

| `RequestedFormat` | What you get |
|---|---|
| `Json` (the default) | The transcript and what was learnt of it: `text`, `timed`, `language`, `duration`, `characters`, `truncated`, `format`, `provider`, `credits`, `madeUtc` (`TranscriptData`) |
| `Txt` | The timed lines, as `TextExtract` keeps them; `Timestamps = false` leaves the times out |
| `Vtt` | WebVTT subtitles, for a `<track>` |
| `Srt` | SubRip subtitles |

- **It is made in steps, all inside the conversions.** The speech is taken out part by part (each a
  cached `FileAdjustmentAudio`), sent to `db.Services.FileToText`, and the parts are joined. Every
  step is queued, listed in the admin UI's conversions and cached, so the sound is taken out once.
- **It is paid for once.** Every format is written from the one `Json` transcript, at no cost.
  `Language` names the language spoken; left out, it is the language the text analysis uses (the
  database's default culture), so it is the transcript the analysis makes and keeps in `TextExtract`.
- **A URL never starts one.** Anyone can ask for a URL, and a transcript costs credits, so a URL
  serves a transcript once it is made, or being made, and otherwise answers its status (not
  cacheable) and queues nothing. Code that asks the store starts it, as does the text analysis.
  When the text analysis has already stored a timed transcript in the file's `TextExtract`, that
  one is used without asking the service.
- **Made again** with the text analysis and force:
  `await db.Datastore.AnalyseFileAsync(path, FileAnalysisKinds.Text, force: true)`. The transcript
  is made anew, while the sound stays kept.
- **Translated.** `TranslateTo` names a language, by two or three letters, and the transcript comes
  back in it, line by line with the times kept:
  `new FileAdjustmentTranscript { RequestedFormat = FileFormat.Vtt, TranslateTo = "de" }`. It is made
  from the transcript as spoken by `db.Services.Translation`, charged as a translation, and kept like
  any conversion, so a language is paid for once. It never starts the transcript itself: asked for
  before the spoken one is made, it fails. As with every transcript, a URL serves it only once code
  has asked for it. A transcript made again has its translations made again, at new URLs.

### 34.4 Translation

```csharp
// one text
string norwegian = await db.Services.Translation.TranslateAsync("Good morning", "nb");

// many texts in one call; a TranslationText can name languages of its own
var result = await db.Services.Translation.TranslateAsync(
    ["Good morning", new TranslationText("Hej och välkommen", From: "sv"), new TranslationText("Free delivery", To: "de")],
    to: "nb");
string[] texts = result.Texts;                // in the order they were sent
string? from = result.Translations[0].From;   // "en", detected

// the language of a text
var found = await db.Services.Translation.DetectLanguageAsync("Hei på deg");   // found.Language is "nb"
```

- **Languages** are BCP 47 codes such as `en`, `nb`, `zh-Hans` and `pt-PT`. Answers use the codes
  `GetLanguagesAsync()` lists, so `nb-NO` and `no` come back as `nb`. A language the service does not
  translate is refused with a 400 before anything is charged.
- **Send many texts in one call.** It is cheaper and faster than one call per text. Without a `from`,
  each text's language is detected.
- **HTML**: pass `format: TranslationFormat.Html` to keep the markup and translate only the text.
- **`GetLanguagesAsync()`** gives the languages (each with its direction, `ltr` or `rtl`), the price
  and the most one call may carry, for free: `MaxTexts` texts, `MaxTextChars` characters in one text
  and `MaxTotalChars` in all. The provider does not split a call for you, so send larger work in
  several calls. `DetectLanguagesAsync` costs the same as translating the texts.

### 34.5 Voice

```csharp
// the text read aloud, as an MP3
SpeechAudio spoken = await db.Services.Voice.SpeakAsync(article.Body, "nb");
await db.FileUploadAsync(article, a => a.Recording, spoken.Bytes, "article" + spoken.FileExtension);

// a voice of your choosing, as WAV and a little slower
var slow = await db.Services.Voice.SpeakAsync("Welcome aboard.", new SpeechOptions {
    Voice = "en-GB-SoniaNeural", Format = SpeechFormat.Wav, Speed = 0.9,
});
```

- **Language or voice.** Name the language of the text (`nb`, `en-GB`) and the service chooses a voice
  for it, or name a `Voice`. With both, the voice reads the text in that language, if it speaks it.
- **A female or a male voice.** Set `Gender = SpeechGender.Female` or `SpeechGender.Male` with the
  language, and the service has one of each for most languages. It is a wish: another voice is taken
  where a language has none of the kind. The one you get may be an HD voice, and is then priced as one
  (`SpeechAudio.Voice` says which it was). A `Voice` is what it is, and `Gender` is then not used.
- **`GetVoicesAsync()`** lists the voices for free, each with its language, the other languages it
  speaks and its quality. `Chosen` marks the one the service takes for its language. It also gives the prices, the longest text one call takes
  (`MaxTextChars`) and the range of `Speed`.
- **HD voices** sound more natural and cost more, some more than others: `CharsPerCredit` of a voice is how many
  characters a credit buys read by it. Set `Quality = SpeechQuality.Hd` to have the service
  choose one. Not every language has an HD voice, and a call for one that is missing is refused with a
  400 before anything is charged. An HD voice has one speed (`TakesSpeed` is false).
- **`SpeakTrackAsync(cues, length, options)`** reads many texts at their times as one WAV: each
  `SpeechCue` is heard from its `Start`, or as soon after it as the one before is done, and is read
  faster only when it would run into the next. It is one call and one charge. `MaxTrackSeconds` of
  `GetVoicesAsync()` is the longest track, and 0 for a provider that makes none.
- **The text is plain text.** Markup is read out as it stands, so take the text out of HTML first. A
  blank line is read as a new paragraph. A few tags can be turned on
  ([How words are said](#how-words-are-said)).
- **Store the sound you serve.** Each answer carries the whole sound file, with its `Duration`, the
  `Voice` and the `Language`. Put it in a file property and play it from there. Your server keeps it
  too, and answers the same call itself for nothing, but only 500 MB in all and for 90 days
  ([§34.6](#346-prices-answers-kept-and-errors)).

#### How words are said

A voice gets some words wrong: names, abbreviations, words of another language. A `Pronunciation`
says how a word is said, wherever it is in a text:

```csharp
var spoken = await db.Services.Voice.SpeakAsync("Ask the SQL server about tomatoes.", new SpeechOptions {
    Language = "en",
    Pronunciations = [
        new("SQL") { Say = "sequel" },                          // in ordinary letters
        new("tomatoes") { Ipa = "təˈmɑːtəʊz", Language = "en-GB" }, // by its sounds
    ],
});
```

- **`Say`** is the word in other letters, for any voice. **`Ipa`** is its sounds in the phonetic
  alphabet, as dictionaries write them, which is more exact. Some voices take no `Ipa`
  (`SpeechVoice.TakesIpa`), Icelandic ones for example. With both, `Say` is used there.
- **A word is found whole**, in any case, unless it is written in capitals: `US` is not "us". The
  longest word is taken first, and one for the text's own language before one for every language.
- **A spelling that cannot be used is left out**, and the text is read all the same. `IpaSkipped` of
  the answer says that it happened.
- **For every call**, set `db.Services.VoicePronunciations` as the database opens. The words then
  hold for everything the database has read aloud, voice-overs too, after those of the call itself.
  A site keeps them on its installation node ([The other base types](#the-other-base-types)).
  The Relatude service may have words of its own. Yours go before them.
  Sound made before is kept as it is. A text with none of the words is not read again.

With `Markup = true` the text itself can have three tags:

```csharp
await db.Services.Voice.SpeakAsync(
    "The <sub alias=\"sequel\">SQL</sub> server <break time=\"500ms\"/> eats a <phoneme ph=\"təˈmeɪtoʊ\">tomato</phoneme>.",
    new SpeechOptions { Language = "en", Markup = true });
```

`<sub>` says its `alias`, `<phoneme>` the sounds in `ph`, and `<break>` pauses for its `time`, 10
seconds at most. Any other tag is refused with a 400. Write a `<` that begins no tag as `&lt;`. Tags
count as characters of the text, and `SpeakTrackAsync` takes none.

#### A recording heard in another language

A video or a recording with a transcript can be heard in another language: the transcript is
translated, read aloud, and laid over the original sound, which is turned down while somebody
speaks and comes back up in between.

```csharp
var german = new FileAdjustmentVoiceOver { SpeakIn = "de" };
db.Datastore.EnsureConversionRequested(path, german);     // starts it
if (db.Datastore.TryGetConversionInfo(path, german, false, out var state) && state.Status == FileConversionStatus.Ready) {
    string sound = db.GetUrl(talk.Recording, german);     // an MP3 as long as the recording
}
```

- **It is a converted file**, kept with the others, so each language is made and paid for once. The
  cost is that of the translation, unless it is kept from before, and of reading it: about 15
  characters for a second of speech.
- **It needs a transcript** ([A stored recording's transcript](#a-stored-recordings-transcript)),
  which it never starts, a translation service and a voice for the language. What is missing is
  found before anything is paid for, and is the `Message` of the failure. A failure is kept for an
  hour; `ClearFailedConversion(path, german)` has it tried again.
- **The voice** is the service's own choice for the language. What is in brackets in a transcript,
  such as `[music]`, is not read.
- **A URL never starts one**, as with a transcript. Until it is made, its URL is a second of
  silence that is not cached.
- **Made again** when the transcript is, at a new URL. A change of how words are said does not have
  one made again.

[The video player](#the-video-player) of a site offers it to visitors.

### 34.6 Prices, answers kept, and errors

This applies to every hosted Relatude service. Each call is charged to the license's credit account
for the service, and every answer carries `Credits` (what the call cost) and `CreditsLeft` (what is
left). `GetOperationsAsync`, `GetFormatsAsync`, `GetLanguagesAsync` and `GetVoicesAsync` give the
prices for free.

| Service | Charged | Kept on your server |
|---|---|---|
| Embeddings | By the tokens sent, each model at its own price | Every embedding, by text and model |
| Completions | By the tokens sent and received, a reasoning model's thinking among them, each model at its own price ([§34.1](#341-text-embeddings-and-completions)) | The answers a request asks to keep (`CacheAnswer`) |
| Images | The same price for every operation | Descriptions, answers to questions and "already upright". Not the images the service makes |
| Files to text | Per file; a long recording per part | The text, by file content and languages |
| Translation | By the characters sent | Each translation and each detected language, text by text |
| Voice | By the characters of the text, more for an HD voice | The sound, by text, voice or language, quality, format, speed and how its words are said, up to a size. Not tracks |
| IP lookup | Free | Nothing |
| Text messages | Per message part | Nothing |
| E-mail | Per recipient | Nothing |

**Repeated calls.** Your server keeps the answers in the last column, so the same call is not sent
again. Only what is missing goes to the service: translate a hundred texts with one new, and only
that one is sent. An answer from your server says `Cached` and costs nothing; its `CreditsLeft` is
what the last answer from the service said, or -1 before there was one. The hosted services keep
answers too, and answer a repeated call at the price they set for that. Pass `fresh: true` for a new
answer, such as another take on a description; it is charged in full.

- `CacheType` in the image, file and translation settings chooses where your server keeps their
  answers: `Native` (the default, a file beside the AI embedding cache), `Memory` or `None`. Answers
  are kept for 90 days. The voice settings have it too: there `Native` keeps the sound as files in
  a folder beside the others, and `CacheMaxSizeInMb` (500) says how much. The least lately used goes
  first. An hour of MP3 is about 43 MB.
- `db.MaintenanceAsync(MaintenanceAction.ClearAiCache)` empties these caches, the completions kept
  and the embedding cache.
- A store built from code wraps its provider itself:
  `new CachingTranslationProvider(provider, new NativeKvServiceAnswerCache(path))`, and likewise
  `CachingImagingProvider` and `CachingFileToTextProvider`. For sound it is
  `new CachingVoiceProvider(provider, new FolderServiceFileCache(folder, maxBytes))`.

**Errors.** A refused call throws a `RelatudeServiceException` (namespace `Relatude.DB.Common`). Its
message is the service's own reason, written for whoever configured the installation, so it can be
logged or shown as it is; `Reason` holds the reason alone. `StatusCode` says what went wrong:

| Status | Meaning |
|---|---|
| 0 | No answer: a timeout or a dropped connection. The call may have been charged |
| 400 | The call is wrong, such as a language the service does not translate |
| 401 | No usable API key |
| 402 | Out of credits, or the license has no credit account for the service |
| 403 | The key or the license may not be used |
| 413 | Too large |
| 415 | A file type nothing can read |
| 422 | The image or the text was turned down |
| 424 | The license server did not confirm the charge. The call may have been charged all the same |
| 429 | Too many calls; slow down |
| 501 | The operation is not offered |
| 502 | Every vendor behind the service failed |
| 503 | The service could not reach the license server. Nothing was charged |

A call with no API key at all, on a server with no license key and settings with none, fails before
anything is sent, with an exception that says where to set one.

`MayHaveBeenCharged` is false for refusals made before anything is charged, and true otherwise.
Credits are never given back. The providers retry by themselves only when nothing can have been
charged, so no call is paid for twice. Retry a call that may have been charged only if paying twice
is acceptable.

## 35. Relatude Services

Relatude Services, run by Relatude at <https://services.relatude.com>, puts the third-party
services an application tends to need behind one license: language models, image AI, text from
files, translation, voice, IP lookup, text messages and e-mail. Relatude holds the vendor
agreements and keys. You hold one license and its API key, and pay for calls with credits on the license.

### 35.1 A license is not needed

**Relatude.DB runs fully without a license.** The engine, the admin UI and everything else in this
manual work the same with or without one. Nothing expires and nothing is held back. A license only
connects an installation to Relatude Services. The license is free; you pay for the credits the
hosted services use.

Without an API key, nothing is charged and the installation does not report in. On a server,
`db.Services.Imaging`, `FileToText`, `Translation`, `Voice` and `IPLookup` point at the hosted
services from the start, but a call throws, saying why, before anything leaves the server. `db.Services.AI`,
`db.Services.SMS` and `db.Services.Email` exist only when `AISettings`, `SMSSettings` and
`EmailSettings` are set.

Every service is an interface. Implement it against your own vendor account, a model on your own
hardware or any code you like, and name your class in the database's settings
([§35.2](#352-a-provider-of-your-own)). The code that calls the service does not change.

| Service | Reached through | Interface | Settings | Paid from |
|---|---|---|---|---|
| Embeddings and completions | `db.Services.AI` | `IAIProvider` | `AISettings` | `ai_embeddings`, `ai_completion` |
| Image AI | `db.Services.Imaging` | `IImagingProvider` | `ImagingSettings` | `ai_image` |
| Files to text, OCR included | `db.Services.FileToText` | `IFileToTextProvider` | `FileToTextSettings` | `filetotext` |
| Translation | `db.Services.Translation` | `ITranslationProvider` | `TranslationSettings` | `translation` |
| Voice | `db.Services.Voice` | `IVoiceProvider` | `VoiceSettings` | `voice` |
| IP lookup and the bot check | `db.Services.IPLookup` | `IIPLookupProvider` | `IPLookupSettings` | free; the license needs the feature `iplookup` |
| Text messages | `db.Services.SMS` | `ISMSProvider` | `SMSSettings` | `sms` |
| E-mail | `db.Services.Email` | `IEmailProvider` | `EmailSettings` | `email` |
| Admin UI sign-in with a Relatude account | the login page | none | `AllowLicenseeAdminLogin` | free |

The interfaces are in the namespaces `Relatude.DB.AI`, `Relatude.DB.Imaging`,
`Relatude.DB.FileToText`, `Relatude.DB.Translation`, `Relatude.DB.Voice`,
`Relatude.DB.IPLookup`, `Relatude.DB.SMS` and `Relatude.DB.Email`.
For embeddings and completions, `AISettings` also offers the built-in providers `AzureAI`, `OpenAI`
(any OpenAI-compatible endpoint, a local Ollama included) and `Anthropic`
([§12.1](#aisettings--embeddings-completions-and-the-vector-index)). The admin UI always has the
master login as well ([§12](#the-admin-ui)).

#### Sending text messages

Text messages go through the hosted service when `SMSSettings` is set. `From` in the settings is
the sender shown on the phone when a call names none; the hosted service sends only as a sender
approved for the license.

```jsonc
"SMSSettings": { "TypeName": "RelatudeServices" }
```

```csharp
var quote = await db.Services.SMS.QuoteAsync("+4712345678", text);   // parts and credits; nothing is sent
var receipt = await db.Services.SMS.SendAsync("+4712345678", text);
```

- **Quote a template before you send it to many people.** One character outside the GSM alphabet,
  such as a curly quote or an emoji, puts the whole text in an encoding where less than half as much
  fits in a part, which can double the price. `SmsQuote.Unicode` says when that happened.
- **A number without a country code** gets the service's default; `SmsReceipt.To` says which number
  was used.
- **`SendBatchAsync`** sends many `SmsBatchMessage`s in one call, all of them or none: every message
  is checked and the whole batch paid for before it returns, and one bad number refuses the batch.
  The messages then go in the background; `GetBatchAsync(receipt.BatchId)` says how it is going.

#### Sending e-mail

E-mail goes through the hosted service when `EmailSettings` is set:

```jsonc
"EmailSettings": { "TypeName": "RelatudeServices", "From": "orders@myshop.no", "FromName": "My Shop" }
```

```csharp
using Relatude.DB.Email;

await db.Services.Email.SendAsync("kari@example.com", "Your order", "Thank you for your order.");

await db.Services.Email.SendAsync(new EmailMessage {
    From = new EmailAddress("orders@myshop.no", "My Shop"),
    To = ["kari@example.com"],
    Bcc = ["archive@myshop.no"],
    ReplyTo = ["support@myshop.no"],
    Subject = "Your order 1042",
    Text = "Thank you for your order.",
    Html = "<p>Thank you for your order.</p><img src=\"cid:logo\">",
    Attachments = [new EmailAttachment("order-1042.pdf", pdf, "application/pdf"), EmailAttachment.Inline("logo", png, "image/png")],
    Tags = ["orders"],
    Reference = "order-1042",
});
```

- **The license needs the `email` credit account.** Every recipient is charged once, whether in
  `To`, `Cc` or `Bcc`. No feature is needed. `QuoteAsync` gives the recipients, the size and the
  credits of a message without sending it or charging for it.
- **A message goes as the service's own sender, or as any address at a domain approved for the
  license.** The approval is for the domain, such as `myshop.no`, never for what is before the @:
  `orders@`, `news@` and every other address at exactly that domain may then send, but not those at
  its subdomains. Ask for domains on the license's **E-mail domains** page at services.relatude.com;
  Relatude approves them. A license with the feature `emailanysender` may name any sender. On a server
  the sender is checked with the license server before anything is sent, so a sender that is not
  approved is refused with the reason, and nothing is sent or charged.
- **Where replies go needs no approval.** `ReplyTo` takes any address.
- **`From` in the settings** is the sender when a message names none, and `FromName` the name shown
  beside it. Empty sends as the service's own.
- **A message is up to 20 MB, attachments included.** An attachment with a `ContentId` is
  shown in the HTML, as `<img src="cid:logo">`, rather than listed. The service takes your own
  `Headers` when they start with `X-`, and `List-Unsubscribe`, `List-Unsubscribe-Post`, `List-Id`,
  `In-Reply-To`, `References`, `Auto-Submitted` and `Precedence`, and at most three `Tags`.
- **A send that may have been charged is not repeated.** Only a 429 or a 503, which the service gives
  before it charges anything, is tried again. Any other failure, a timeout or a dropped connection
  included, is thrown, and you decide whether to send again.

`EmailSettings` takes `TypeName`, `ServiceUrl`, `ApiKey`, `From` and `FromName`. The service URL and
API key are only for a provider of your own: the hosted service sends with the installation's
license.

### 35.2 A provider of your own

Implement the service's interface and name your class in the database's settings. A text message
gateway of your own, as an example:

```csharp
using System.Net.Http.Json;
using Relatude.DB.SMS;

namespace MyApp.Messaging;

public sealed class MyGatewaySmsProvider(SMSProviderSettings settings) : ISMSProvider {
    readonly HttpClient _http = new();

    public string Name => "My gateway";

    public async Task<SmsReceipt> SendAsync(string to, string message, string? from = null,
        string? reference = null, CancellationToken cancellationToken = default) {
        using var request = new HttpRequestMessage(HttpMethod.Post, settings.ServiceUrl) {
            Content = JsonContent.Create(new { to, text = message, from = from ?? settings.From }),
        };
        request.Headers.Add("Authorization", "Bearer " + settings.ApiKey);
        using var response = await _http.SendAsync(request, cancellationToken);
        response.EnsureSuccessStatusCode();
        var messageId = await response.Content.ReadAsStringAsync(cancellationToken);
        return new SmsReceipt(messageId, to, Parts: 1, Credits: 0, CreditsLeft: 0, reference);
    }

    public Task<SmsQuote> QuoteAsync(string to, string message, CancellationToken cancellationToken = default)
        => Task.FromResult(new SmsQuote(to, Parts: 1, Credits: 0, Unicode: false, Characters: message.Length));

    public void Dispose() => _http.Dispose();
}
```

```jsonc
{
  // one database in ContainerSettings, in relatude.db.json
  "SMSSettings": {
    "TypeName": "MyApp.Messaging.MyGatewaySmsProvider, MyApp",
    "ServiceUrl": "https://sms.example.com/send",
    "From": "MyShop"
    // ApiKey: in the RelatudeDB configuration section, not in this file
  }
}
```

The same rules apply to every service:

- **`TypeName` is the assembly-qualified name**, `Namespace.Type, Assembly`, loaded when the database
  opens. An empty `TypeName` or `RelatudeServices` means the hosted service, except in `AISettings`,
  where empty means Azure OpenAI.
- **A public constructor takes the settings**: `AIProviderSettings`, `ImagingProviderSettings`,
  `FileToTextProviderSettings`, `TranslationProviderSettings`, `VoiceProviderSettings`,
  `IPLookupProviderSettings`,
  `SMSProviderSettings` or `EmailProviderSettings`. Your class gets `ServiceUrl`, `ApiKey` and the rest from the same settings,
  and the same settings page, as the built-in providers. Keep the key in the `RelatudeDB`
  configuration section ([§12.2](#appsettings-environment-variables-and-secrets)).
- **One instance serves the whole database.** It is created when the database opens, so a type that
  cannot be created stops the open with the reason. It must be thread-safe, and it is disposed when
  the database closes.
- **Implement only what you offer.** `ISMSProvider`'s batch methods throw `NotSupportedException` by
  default. An `IImagingProvider` throws it from operations it does not support and leaves them out of
  `GetOperationsAsync`. Leave `Credits` and `CreditsLeft` at 0. An `IAIProvider` needs only
  `GetEmbeddingsAsync` and `GetCompletionAsync`: by default `GetChatCompletionAsync` sends a chat as
  one prompt, and `SupportsImages` and `SupportsTools` are false, so a request with pictures or
  tools throws `NotSupportedException`. Override them to send instructions, pictures and tools,
  `GetChatResultAsync` to say why the model stopped and what it used, and `StreamChatAsync` to
  stream. An `IFileToTextProvider` is given a stored recording as the file itself; set
  `TranscribesRecordings` and implement `TranscribeAsync` to be handed an `IRecording` instead,
  whose `SpeechAsync(start, duration, …)` gives the speech part by part, made once by the database's
  cached file conversions.
- **Answers are cached** for your own imaging, file-to-text and translation providers too
  ([§34.6](#346-prices-answers-kept-and-errors)).
- **A store built from code** gets the provider in the `NodeStore` constructor:
  `new NodeStore(datastore, sms: new MyGatewaySmsProvider(settings))`. The other provider parameters are
  `imaging`, `fileToText`, `translation`, `voice`, `ipLookup` and `email`; `aiAnswers` takes the
  answer cache.

### 35.3 The account at services.relatude.com

Create an account by signing in at <https://services.relatude.com> with Google, Microsoft, a passkey
or a code sent by SMS. In the account you create **licenses**: free, and as many as you need, for
example one per customer or project. Each license has these pages:

| Page | What it holds |
|---|---|
| **Keys** | The license's API keys. An installation needs one and nothing else. Give each server its own, so you can delete one without stopping the rest |
| **Entitlements** | Features, limits and credit accounts: one credit account per service, named as in [§35.1](#351-a-license-is-not-needed) |
| **SMS senders** | The sender names text messages may use, each approved separately. A message without a sender uses the service's own |
| **E-mail domains** | The domains e-mail may be sent from, each approved separately: any address at an approved domain may be the sender. A message without a sender uses the service's own |
| **Installations** | The license's sign-in addresses, where its installations may be signed in from, and the installations that have reported in |
| **Uptime** | For licenses that include it: texts the people you choose when an installation changes state |
| **Access** | Who may see and use the license. They can all sign in to its installations where cloud sign-in is on, from the license's sign-in addresses |

What calls cost and which errors may have been charged is the same for every hosted service; see
[§34.6](#346-prices-answers-kept-and-errors).

### 35.4 Connecting an installation

Use the **Relatude Services** page of the admin UI, in the server menu:

1. **Create a free license** opens the portal. Sign in and pick or create a license, and its API key
   comes back to the installation by itself. If you already have a key, choose **I have an API key**
   and paste it; the page checks it with the license server before saving it.
2. The page then shows the license and what it carries, and has a test for each service. The tests
   make real calls, so they are charged, except IP lookup, which is free.
3. **Cloud sign-in** adds *Sign in with Relatude Services* to the admin UI's login page, for anyone
   with access to the license in the portal. It works on localhost, and on any other address once
   someone with access to the license adds it under **Sign-in addresses** on the license's
   Installations page: the host name, with the port if it is not 443. The master login is not
   affected. Turning it off ends those sessions at once.

**Remove**, beside the API key, takes the installation out from under the license. It clears the keys
and turns cloud sign-in off.

Anyone who has the API key can spend the license's credits. On a server, keep it out of
`relatude.db.json` like other secrets
([§12.2](#122-what-goes-where-source-control-deployment-and-appsettings)), and set it in
configuration:

```bash
dotnet user-secrets set "RelatudeDB:ApiKey" "…"
```

```text
# on a server: an environment variable, or an application setting on Azure App Service
RelatudeDB__ApiKey=…
```

A key set in configuration is locked on the page; change it where it is set. The settings involved
are listed under [Server level](#server-level) in §12.1.

#### Reporting in

With an API key, the installation reports in to the license server shortly after it starts, and then
every minute while it shares usage counts (below), else every ten minutes. A report holds the API key,
the installation's key and name, the server and machine names, the build version and the number of
nodes in the open databases. It holds no content,
no queries and nothing about the people who use the database. Nothing acts on the answer, so a lapsed
license or an unreachable license server never stops a database. To stop the reports, set
`"DisableHeartbeat": true` in `relatude.db.json`; the setting is not on the settings pages.

#### Sharing usage data

**Anonymous usage data**, under Cloud sign-in on the Account page, is on unless turned off (the setting
`DoNotShareUsageCounts`). While on, the report carries anonymous figures and is sent every minute: requests by HTTP method
and by response status, how long they took (the average, median, 95th percentile and longest, and how many took a second
or more), the bytes sent, requests that ended in an exception, requests that look like attacks (probes for other software,
requests for secret files, injection in the address) and how often a secret file was served, page views (GET requests answered with an HTML page, not
the admin UI's), CPU and memory use, how long the process has run, the .NET version and the operating system (its family,
version and architecture), the number of nodes, the transactions and queries since the last report, the tasks queued,
redundant actions in the log and the log file's size, and sign-ins to the admin UI that worked and failed. Relatude.CMS adds its sign-ins, how many use it and are active, the blades
opened, the skins (custom ones not named), the time in each of its modes and the number of messages sent
to Rela, its AI agent, and of conversations begun. Only counts and readings are shared, each under a
name the software itself gives (an HTTP method, a status code, a blade's or a built-in skin's key), with the .NET and
operating system versions: no other text, no site
content, no user names or addresses, nothing that names a person or a site. The counts are since the
last report. *What is shared* on the page lists it. Nothing is shared until the site has served a request from
outside its own machine, so a site run on a developer's computer and opened at `localhost` sends no usage at all, and its
report goes every ten minutes as with the setting off. A request through a reverse proxy counts as from outside.

Whether shared or not, a request for a secret file (`.env`, `.git/`, `appsettings*.json`, `web.config`, keys,
database dumps, the database's own folders) that the site answers with content, other than an HTML page, writes an
entry to the critical error log, once an hour for each kind of secret. Such a file should be taken out of what the site
serves, and every password, key and connection string it held changed.

A library adds its own part with `UsageMeter.AddSource(name, take)`, where `take` answers the part
and starts its counts again, and keeps its own pages out of the page views with
`UsageMeter.NotAPageView(request => …)` (namespace `Relatude.DB.NodeServer.Usage`).

### 35.5 Who is behind a request: IP lookup

`db.Services.IPLookup` tells code that logs or analyses traffic who is behind a request: where the
address is, whether it belongs to a bot, and what the user agent says it is. It also finds a site's
icon, to show beside a referrer. The hosted service is free, but the license needs the feature
`iplookup`.

```csharp
var visitor = await db.Services.IPLookup.LookUpAsync("195.159.120.66", userAgent);
string? country = visitor.Ip?.CountryCode;    // "NO"
bool bot = visitor.IsBot;
string? icon = await db.Services.IPLookup.GetFaviconUrlAsync("https://www.example.com/a/page");

// many at once, from a queue of logged requests
var found = await db.Services.IPLookup.LookUpAsync(
    queued.Select(r => new IPLookupRequest(r.Ip, r.UserAgent)).ToArray());
```

An `IPLookupResult` has two parts, each null when nothing was asked or found:

- **`Ip`**: the country, region, city and position of the address, and whether it is a bot's
  (`IsBot`, `BotName`). An address is a bot's when it is in a network a bot's owner publishes
  ("google", "bing") or when the bot check found a bot there ("Script"). Missing values are "-".
  The locations are IP2Location LITE data, and a page that shows them must say "This site or
  product includes IP2Location LITE data available from https://lite.ip2location.com".
- **`UserAgent`**: the browser, operating system and device type, or the bot it names itself as.

`IsBot` on the result is true when either part says bot, and `BotName` says which, the user agent's
name first. `IsHuman` is true when a browser at the
address has passed the bot check and nothing says bot. An address where no browser has run the check
is neither.

#### The bot check

Bots that run no scripts are known by their address or user agent. Bots that drive a real browser
are found by Fingerprint's BotD, which your page runs in the browser:

```csharp
// in the page's head, or at the end of its body
string tag = db.Services.IPLookup.GetInlineScriptTag();
// <script>(function (root) { … })("/-info/");</script>, about 500 bytes
```

The browser only talks to your own server. The server serves the scripts and takes the answers under
its info path, and passes the answers on to the IP lookup service:

| Route | What it is |
|---|---|
| `GET /-info/bot.js` | The bot check as a file, for `GetBotScriptTag()` |
| `GET /-info/botd.js?v=…` | Fingerprint's BotD (MIT), which the check imports. Browsers cache it for a year |
| `POST /-info/report?isBot=…` | The browser's answer |

- **The answer is for the address, and a bot's answer sticks.** Once a browser at an address is found
  to be a bot, everyone at that address counts as one.
- **The tag is the same for every visitor**, so pages with it can be output cached.
- **`GetInlineScriptTag`** saves the request for `bot.js`, so a page view costs one request: the
  report. Use `GetBotScriptTag` when the page's Content-Security-Policy allows no inline script. Both
  take a `nonce`.
- **Behind a proxy or a load balancer**, call `app.UseForwardedHeaders()` before `UseRelatudeDB()`,
  so the address is the browser's and not the proxy's.
- **Timing.** The report arrives a few hundred milliseconds after the page loads, so look requests up
  a few seconds after they were served.
- **After a start**, the server fetches the scripts from the service when a page first asks for them,
  and the first pages may go without the check. `GetBotCheckScriptsAsync()` fetches them ahead.
- **`InfoUrlPath`** in the server settings (Hosting) moves the routes, and the tags follow it.

`IPLookupSettings` takes `TypeName`, `ServiceUrl` and `ApiKey`. Lookups are not cached on your
server: they are free, and what browsers report about an address changes.

---
---

# Part VI — Background work

## 36. Background tasks and the scheduler

Work that does not belong in a transaction runs in the database's **task queue**: text indexing,
embeddings, backups, log rewrites, and tasks your own code queues with `EnqueueTask`
([§36.4](#364-tasks-of-your-own)). The
**scheduler** runs *jobs* through that queue at set times: a backup every night, a log truncation
every Sunday, a report of your own every fifteen minutes on working days.

- A **job** is work registered under a name. The database brings its own maintenance jobs, and your
  code can add more.
- A **schedule** says which job runs when. Schedules are settings, `LocalSettings.Schedules` in
  `relatude.db.json`, so they are deployed with the application. The admin UI can also set them on
  one installation, in `relatude.db.overrides.json`
  ([§12](#changes-made-in-the-admin-ui-relatudedboverridesjson)).

Every run, scheduled or started by hand, is a batch in the task queue and shows on the Tasks page.
Up to four different jobs run at once, but two runs of the same job never do. A long run takes only
its own slot, so backups and other jobs run beside it.

### 36.1 Jobs

The database registers these jobs itself:

| Job | What it does | Argument |
|---|---|---|
| `backup` | Writes a backup: a copy of the log, or of the current state when *Truncate backups* is on. The database is read and written as usual while it is written | `keep`: never deleted by `delete-old-backups`. `truncate` or `copy` overrides the setting. Combine: `keep,truncate` |
| `delete-old-backups` | Deletes the backups the retention settings do not keep. Backups marked keep stay | none |
| `truncate-log` | Rewrites the log as the current state, giving up the history and the option to revert into it. Skipped while a revert window is open | `delete-old`: deletes the old log file afterwards |
| `delete-old-log-files` | Deletes the log files that truncations left behind | none |
| `save-state` | Writes the state snapshot and the index states, so the next open does not replay the log | none |
| `purge-caches` | Halves the node and set caches and frees the memory | none |
| `reindex-text` | Queues every node of the text-indexed types for text indexing again, and every stored file still missing its file analysis ([§6.1](#61-file-analysis)) | none |
| `rebuild-history-index` | Throws away the index of the change history (`LocalSettings.History`) and builds it again from the log files kept, in the background. Does nothing while the change history is off | none |
| `delete-unreferenced-files` | Deletes the files no node refers to, except those uploaded in the last 15 minutes | `count`: only counts them |
| `encrypt-log` | Converts the log file, and the secondary log, to what `Encryption.EncryptLog` says: encrypted with the key in use, or plain ([§12.3](#123-encryption-at-rest)). The database stays in use, and the old log file is deleted | none |
| `encrypt-files` | Writes the files already in the MultiFile providers again as `Encryption.EncryptFiles` says, encrypted or plain. The old copies stay until `delete-unreferenced-files` | none |

A built-in job given an argument it does not take fails its run and names the ones it takes, so a
typo in a schedule does not go unnoticed.

Register your own jobs in `OnStoreInit`. It runs every time the database is set up, before it opens,
so a schedule that names the job finds it from the first tick:

```csharp
builder.AddRelatudeDB(options => {
    options.OnStoreInit = db => {
        db.Jobs.Add("send-digest", async ctx => {
            var sent = await Digest.SendAsync(db, ctx.Argument, ctx.CancellationToken);
            ctx.Report(sent + " mails sent"); // shown beside the run on the Scheduler page
        }, "Mails the daily digest to every subscriber", "Who gets it: all, or staff");
    };
});
```

The last two arguments describe the job and its argument on the Scheduler page. `Add` replaces a job
already registered under the name; names are not case sensitive. `db.Jobs` also has `Remove`,
`TryGet` and `All`. A library registers its jobs from an `IStoreInitializer` service instead
([§12](#options-and-events-in-programcs)), so the host's own `OnStoreInit` cannot replace them. The
job is handed a `JobContext`:

| Member | What it is |
|---|---|
| `Argument` | The schedule's `Argument`, or the one given when the job was started by hand |
| `CancellationToken` | Cancelled when the database closes or someone stops the run. Pass it on: a closing database waits only a few seconds |
| `Report(message)` | One line on how it went, shown on the Scheduler page and written to the system log |
| `Progress(percentage, text)` | Shown with the database's other activities while the job runs |
| `ScheduleId`, `ScheduleName`, `DueUtc`, `Trigger` | Which schedule started it, for which time, and how: `Schedule`, `Missed` or `Manual` |

A job that throws fails its run. The error is shown on the Scheduler page and logged, and the failed
batch stays on the Tasks page for a day, where *Queue again* runs it again. To start a run from code,
call `db.Jobs.Run("send-digest", "staff")`. It queues the run and returns at once with a `JobRun`;
`db.Jobs.GetRun(run.RunId)` follows it. The database must be open.

**At a restart.** Job runs live in the in-memory queue. A run under way when the database closes is
cancelled and not started again; its schedule comes due at its next time. What the scheduler has to
remember (when each schedule last came due, and the recent runs) is kept in a small file in the
database's state folder, so a time that fell due while the database was closed runs once when it
opens, unless the schedule's `RunMissed` is off.

### 36.2 Schedules

```jsonc
"LocalSettings": {
  "Schedules": [
    { "Id": "2f6d0c1e-5a7b-4c39-9f0e-0b3c2d1e4f50", "Job": "backup", "Unit": "Days", "At": "02:00" },
    { "Id": "8b1c4e2a-0d3f-4b6a-a1c2-7e9f0a1b2c3d", "Job": "delete-old-backups", "Unit": "Days", "At": "03:00" },
    { "Id": "c47e9a10-2b3c-4d5e-8f60-718293a4b5c6", "Name": "Weekly truncation", "Job": "truncate-log",
      "Argument": "delete-old", "Unit": "Weeks", "Days": "Sun", "At": "04:00", "TimeZone": "Europe/Oslo" },
    { "Id": "e09a5b6c-7d8e-4f90-a1b2-c3d4e5f60718", "Job": "send-digest", "Every": 15, "Unit": "Minutes",
      "At": "08:00", "Until": "18:00", "Days": "Mon-Fri" }
  ]
}
```

| Field | Default | What it does |
|---|---|---|
| `Id` | — | Identifies the schedule. Use any new guid |
| `Job` | — | The job to run, not case sensitive. While no such job is registered, its runs are skipped with the reason |
| `Name` | the job's name | What the Scheduler page and the log call the schedule |
| `Argument` | none | Handed to the job |
| `Enabled` | `true` | Off keeps the schedule without running it |
| `Every`, `Unit` | `1`, `Days` | The interval. `Unit` is `Seconds`, `Minutes`, `Hours`, `Days`, `Weeks` or `Months` |
| `At` | midnight | `HH:mm` or `HH:mm:ss`. For days, weeks and months, the time of the run. Below a day, the first run of the day |
| `Until` | midnight | Below a day only: the last time of day a run may start |
| `Days` | every day | Days of the week: `Mon,Wed,Fri` or `Mon-Fri`. A weekly schedule without days runs on Mondays. Not used by months |
| `DayOfMonth` | `1` | Months only, 1 to 31. A shorter month runs on its last day, so `31` means the last day of every month |
| `TimeZone` | the server's | An IANA id such as `Europe/Oslo`, a Windows id, or `UTC`. 02:00 stays 02:00 across summer time. A cloud host's own zone is usually UTC |
| `RunMissed` | `true` | Runs that fell due while the database was closed run once when it opens. Off skips them |

How the times work:

- **Below a day**, runs follow the interval from `At` until `Until`, and the next day starts again at
  `At`, as in cron. So every 7 hours leaves a shorter gap before midnight.
- **Intervals of several days, weeks or months** count from a fixed point in the calendar, so a
  restart does not shift them.
- **Summer time.** A time the clock skips runs at the first minute after the jump. A time the clock
  passes twice runs the first time.
- **A changed schedule starts from the change.** Moving a daily run from 14:00 to 08:00 at 10:30 does
  not count this morning's 08:00 as missed.
- **No overlap.** While a schedule's previous run is queued or running, the schedule skips its time
  and says so.

The scheduler reads the schedules from the settings at every tick, so a change applies without
reopening the database. Nothing runs while `AutoDequeTasks` is off: the runs are queued, but nothing
takes them.

### 36.3 The Scheduler page

*Tasks › Scheduler* in the admin UI lists the schedules with their next and last runs, the jobs with
the arguments they take, and the recent runs. There you can add, change, turn off, remove and run
schedules, start any job by hand with an argument, and stop a run. The editor shows the next run
times as you type, so you can check a time zone or a list of days.

The page saves on this installation, in `relatude.db.overrides.json`, and each schedule has a tag that
says whether it is the project's or was changed here. *Save to project* takes it to `relatude.db.json`,
so a timetable you have tried out becomes part of the application. A list set in appsettings or by
`OnStoreSettingsInit` is shown but locked.

A run's batch shows on *Tasks › Queue* under the job's name. *Batches at once* in the settings
changes how many jobs may run at the same time. With the **Tasks** log on (Activity page), every run
is logged with how it was started, how long it took, and what it reported or why it failed.

### 36.4 Tasks of your own

A job is one named piece of work on a timetable. When your code instead has many small units of work
to do after a write, such as a thumbnail per uploaded picture or a mail per order, queue them as
**tasks**. Tasks of one type are run in batches by a runner you register, and can be kept on disk so
they survive a restart, as the database's own text indexing does.

```csharp
using System.Text.Json;
using Relatude.DB.Tasks;

public sealed class ThumbnailTask : TaskData {
    public Guid NodeId { get; set; }
}

public sealed class ThumbnailTaskRunner(NodeStore db) : TaskRunner<ThumbnailTask> {
    public override BatchTaskPriority Priority => BatchTaskPriority.Low;
    public override bool PersistToDisk => true;        // kept across a restart
    public override bool DeleteOnSuccess => true;
    public override int MaxTaskCountPerBatch => 50;    // tasks queued close together run as one batch
    public override TimeSpan GetMaximumAgeInQueueAfterExecution() => TimeSpan.FromDays(1);
    public override byte[] TaskToBytes(ThumbnailTask task) => JsonSerializer.SerializeToUtf8Bytes(task);
    public override ThumbnailTask TaskFromBytes(byte[] bytes) => JsonSerializer.Deserialize<ThumbnailTask>(bytes)!;

    public override async Task ExecuteAsync(Batch<ThumbnailTask> batch, TaskLogger? log) {
        foreach (var task in batch.Tasks) await Thumbnails.MakeAsync(db, task.NodeId);
    }
}

// in Program.cs
options.OnStoreInit = db => db.RegisterRunner(new ThumbnailTaskRunner(db));

// anywhere, once the database is open
db.EnqueueTask(new ThumbnailTask { NodeId = pictureId });
```

- **Register the runner before the database opens**, in `OnStoreInit` or an `IStoreInitializer`.
  `RegisterRunner` throws on an open database, and `EnqueueTask` throws for a task type with no
  runner.
- **A task type is known by its class's full name.** Persisted tasks are stored under it, so renaming
  or moving the class leaves the tasks already queued without a runner.
- **Batches.** Tasks of the same type, and the same optional `groupKey` of `EnqueueTask`, are
  gathered into batches of up to `MaxTaskCountPerBatch`. A batch that throws fails as a whole and
  stays on the Tasks page for `GetMaximumAgeInQueueAfterExecution()`, where it can be queued again.
- **At a restart** a persisted batch that was waiting runs, and one that had started but neither
  finished nor failed is started again, unless the runner sets
  `RestartTaskBatchesOnStartupThatStartedButNeverFailedOrCompleted` to false. A runner with
  `PersistToDisk` false keeps its tasks in memory only.
- **One batch at a time** by default. A runner that is safe to run beside itself raises
  `MaxConcurrency`, and `GetConcurrencyKey` keeps two tasks with the same key from running at once.
  `LocalSettings.TaskConcurrency` (*Batches at once*) overrides the number per type.
- `GetTaskLogId` and `DescribeTask` name a task in the Tasks log and among the database's activities.

---
---

# Part VII — Websites

## 37. What Relatude.DB.Web is

Relatude.DB.Web is the web layer for a site on Relatude.DB. Pages are nodes in a tree, every URL is a
page or a stored file, and each page renders on the server by its type or its template: an MVC view,
a controller, a Razor Page or any `IResult`. It is a class library with no entry point: your ASP.NET
Core application hosts it.

It is MIT licensed and comes in the NuGet package `Relatude.DB.Server`, beside the database, as
`Relatude.DB.Web.dll`: a site on Relatude.DB references that one package.

| Part | What it gives you | Namespace | Chapter |
| --- | --- | --- | --- |
| Setup | `AddRelatudeWeb()`, `UseRelatudeWeb()`, `MapRelatudeWeb()`, `AddWebModel()` | global | [38](#38-setting-up-a-site) |
| The page model | `IItem`, `IPage` and the page tree `RTree`, `ISite`, `ITemplate` and its kinds, users and groups | `Relatude.DB.Web.Models` | [39](#39-the-page-model) |
| URLs | the page tree as the site's URLs, the home page, addresses | `Relatude.DB.Web` | [40](#40-pages-addresses-and-urls) |
| The request | `RelatudeRequest`: the visitor, the culture, what the URL addresses, the stores to read with | `Relatude.DB.Web` | [41](#41-answering-a-request) |
| Rendering | a URL to a page, rendered by a view, a controller, a Razor Page or an `IResult` | `Relatude.DB.Web.Rendering` | [42](#42-what-renders-a-page)–[45](#45-reading-the-content) |
| Field marks | `relatude-for` and `RelatudeField`: where a page shows each field | `Relatude.DB.Web` | [46](#46-field-marks) |
| HTML utilities | a fast HTML reader and rewriter | `Relatude.DB.Web.Html` | [47](#47-html-utilities) |
| Objects in a text | things such as a list of links, written out as the page is read | `Relatude.DB.Web` | [49](#49-objects-in-a-text) |

Content types are C# interfaces, relations are small marker classes, and every read and write goes
through a `NodeStore`, as in the rest of this manual. This part assumes Parts I to III.

`relatude new MySite --projecttype csharp_web_mvc` makes a site on the package
([chapter 31](#31-the-command-line-tool)): page types, a home page seeded at the first start, URLs
from the page tree, a view per type and a cookie sign-in.

[Relatude.CMS](https://cms.relatude.com) is built on Relatude.DB.Web. It adds the interface editors
work in, with drafts, previews and editing in place. A site on Relatude.DB.Web takes it by changing
its package and a few calls, and its database, types, views and URLs stay as they are
([Moving to Relatude.CMS](#moving-to-relatudecms)).

## 38. Setting up a site

### The smallest setup

Six lines in `Program.cs` make a working site:

```csharp
var builder = WebApplication.CreateBuilder(args);
builder.AddRelatudeWeb().AddMvcRendering();

var app = builder.Build();
app.UseRelatudeWeb();
app.MapRelatudeWeb();
app.Run();
```

| Call | What it does |
| --- | --- |
| `AddRelatudeWeb()` | adds Relatude.DB, the request context `RelatudeRequest`, content routing, which turns a URL into a page or a stored file, and the request timer ([Timing a page](#timing-a-page)) |
| `.AddMvcRendering()` | renders pages with MVC views and controllers; `.AddRazorPagesRendering()` adds Razor Pages |
| `UseRelatudeWeb()` | starts the database and its admin UI (`UseRelatudeDB()`) |
| `MapRelatudeWeb()` | answers every URL the database knows: it renders the page or sends the file |

The calls are in the global namespace, so they need no `using`. `MapRelatudeWeb()` throws if
`AddRelatudeWeb()` was not called.

### What the defaults give you

With this setup the site:

- keeps its database in `Relatude.Data/` and its settings in `Relatude.Settings/relatude.db.json`,
  both in the project folder, and creates them on the first start
  ([chapter 12](#12-registering-the-model--the-admin-ui));
- serves the admin UI at `/relatude.db`;
- gives a page with the address `spring-service` the URL `/spring-service`, and serves nothing at `/`
  until it has a home page ([chapter 40](#40-pages-addresses-and-urls));
- sends stored files, such as images and video, at the URLs `db.GetUrl(file)` makes;
- leaves every URL the database does not know to the rest of the application, which ends in a 404.

### A first page

A page needs three more pieces: a content type, the page model it builds on, and something to render
it. Content types go in the folder `Relatude.Models`, whose namespace makes them part of the datamodel
with no registration ([Registering content types](#registering-content-types)).

```csharp
// Relatude.Models/IArticle.cs: a content type is an interface; Relatude.DB writes the class
using Relatude.DB.Nodes;
using Relatude.DB.Web.Models;

namespace BikeShop.Relatude.Models;

public interface IArticle : IPage {
    [HtmlProperty] string Body { get; set; }
}
```

```csharp
// Program.cs
using BikeShop.Relatude.Models;

var builder = WebApplication.CreateBuilder(args);
builder.AddRelatudeDB(o => o.OnDatamodelInit = (dm, _) => {
    dm.AddWebModel();       // IItem, IPage, the templates and what they build on
});                         // the site's own types in BikeShop.Relatude.Models need no call
builder.AddRelatudeWeb()
    .AddMvcRendering()
    .AddRendering(o => o.RenderRazorView<IArticle>());   // articles render with the view "Article"

var app = builder.Build();
app.UseRelatudeWeb();
app.MapRelatudeWeb();
app.Run();
```

```cshtml
@* Views/Shared/Article.cshtml *@
@using BikeShop.Relatude.Models
@model IArticle
<h1>@Model.Name</h1>
@Html.Raw(Model.Body)
```

An article needs an address to have a URL. This creates one on the first start:

```csharp
builder.AddRelatudeDB(o => o.OnStoreOpenBackground = db => {
    if (db.Query<IArticle>().Count() > 0) return;
    var article = db.CreateAndInsert<IArticle>(a => {
        a.Name = "Spring service";
        a.Body = "<p>Bring your bike in before the season starts.</p>";
    });
    db.UpdateAddress(article.Id, "spring-service");
});
```

`GET /spring-service` now renders `Views/Shared/Article.cshtml` with the article as its model.
Calling `AddRelatudeDB` twice is fine: every call configures the same options.

### The options

Each option below adds to the smallest setup, in any order.

#### Configuring the database

`AddRelatudeWeb()` adds Relatude.DB with its defaults. To configure it, call `AddRelatudeDB(o => …)`
yourself, before or after, as often as you like. A site uses these most:

| Option | Use it to | Example |
| --- | --- | --- |
| `OnDatamodelInit` | register content types in code | `(dm, _) => dm.AddWebModel()` |
| `CreateUrlManager` | shape the URLs: the page tree below the sites, their domains ([chapter 40](#40-pages-addresses-and-urls)) | `_ => SiteUrls.Manager()` |
| `OnStoreInit` | register transaction plugins and task runners before the store opens | `db => db.RegisterTransactionPlugin(new PageAddressPlugin())` |
| `OnStoreOpenBackground` | seed content and warm caches after the store opens, off the request path | `db => Seeder.SeedIfEmpty(db)` |
| `DefaultDataFolderPath` | keep `Relatude.Data/` and `Relatude.Settings/` outside the project folder | `"D:/sites/bikeshop"` |

[Options and events in Program.cs](#options-and-events-in-programcs) lists the rest, and
[A library hooks in with services, not callbacks](#a-library-hooks-in-with-services-not-callbacks)
says how a library adds its own types, plugins and seeds without them.

#### Registering content types

A site's own content types are found by their namespace. Every class and interface of the site's
assembly in a namespace with the parts `Relatude.Models` next to each other, after a part of the
site's own, is added to the datamodel at every start: `BikeShop.Relatude.Models`,
`BikeShop.Relatude.Models.Blocks`. So keep them in a folder named `Relatude.Models` and write no
registration code. Every class and interface there becomes a node type or a relation, so keep view
models and form models in another folder ([Models by convention](#models-by-convention)).

Other types are registered in code, or as *datamodel sources* in the admin UI. They add up: the
sources load first, then the types found by convention are added, then `OnDatamodelInit` runs.

In code:

- `dm.AddWebModel()` adds the page model:
  - `IItem`, `IPage`, `IReusableBlock`, `ISite`, the page tree `RTree`, `ITemplate` and its three kinds;
  - the users and groups, `IWebUser` and `IWebUserGroup`;
  - the Relatude.DB types all of these build on, `Relatude.DB.Native.Models` (`IId`, `IName`,
    users, groups, collections, cultures).
- `dm.AddNamespace<IProduct>()` adds every type in the namespace of `IProduct`, for types outside
  `Relatude.Models`. `dm.Add<IProduct>()` adds that type and the types it refers to.
- `dm.AddModelsByConvention(typeof(IProduct).Assembly)` adds a class library's types in its own
  `…Relatude.Models` namespaces.

**Good to know: the word `Relatude` in a site's code.** In a site whose namespace has a part named
`Relatude` (`BikeShop.Relatude.Models`), the word `Relatude` written inside the site's own namespaces
means `BikeShop.Relatude`. What works as always:

- `using Relatude.DB.Web;` lines at the top of a `.cs` file, above its `namespace` line;
- `@using Relatude.DB.Web` lines in MVC views and `_ViewImports.cshtml`.

What needs `global::`:

- `@using` lines in Razor Pages and Blazor components: `@using global::Relatude.DB.Web`;
- a full name written in code: `global::Relatude.DB.Nodes.NodeStore`.

With `ImplicitUsings` on, the `Relatude.DB.Server` package adds global usings for
`Relatude.DB.Common`, `Relatude.DB.Datamodels`, `Relatude.DB.Nodes`, `Relatude.DB.Web` and
`Relatude.DB.Web.Models`, so most files need no using for them at all.
`<RelatudeGlobalUsings>false</RelatudeGlobalUsings>` in the project file leaves them out.

**Moving content types you have into `Relatude.Models`.** A type's id, and its properties' ids, are
made from its full name unless `[Node(Id = "…")]` pins it (a relation: `[Relation(Id = "…")]`). A type
moved to another namespace without a pinned id gets new ids, and the database no longer finds its
nodes. The admin UI's datamodel page shows each type's id: pin every type and relation to the id it
has, then move the files into `Relatude.Models` and change their namespace.

```csharp
[Node(Id = "6f1e2c9a-0b47-4d8e-9a3f-5c7d1e2b4a60")]   // the id it had in BikeShop.Models
public interface IArticle : IPage { … }
```

A datamodel source takes the node types of one namespace in one assembly, so the page model and the
Relatude.DB types it builds on each need a source of their own:

```json
"DatamodelSources": [
  { "Id": "<unique guid>", "Name": "Native",    "Namespace": "Relatude.DB.Native.Models", "Type": "CompiledTypes", "Reference": "Relatude.DB.NodeStore" },
  { "Id": "<unique guid>", "Name": "Web",       "Namespace": "Relatude.DB.Web.Models",    "Type": "CompiledTypes", "Reference": "Relatude.DB.Web" },
  { "Id": "<unique guid>", "Name": "Bike shop", "Namespace": "BikeShop.Relatude.Models",           "Type": "CompiledTypes", "Reference": null }
]
```

[Three ways to register a datamodel](#three-ways-to-register-a-datamodel) has the rules: every source
needs a unique `Id`, and every base interface of a type must be in the datamodel, or the store does
not start.

#### Choosing how pages render

Add the rendering systems the site uses, one call each:

| Call | Adds | Needed for |
| --- | --- | --- |
| `AddMvcRendering()` | MVC controllers and views (`AddControllersWithViews()`) | pages rendered by a view or a controller |
| `AddRazorPagesRendering()` | Razor Pages (`AddRazorPages()`) | pages rendered by a Razor Page |
| `AddRendering(o => …)` | code defaults per type, selectors and template kinds ([chapter 42](#42-what-renders-a-page)) | deciding in code |

With none of them, stored files, `IResult` targets and `GetContent<T>()` still work. Your own
`AddControllersWithViews(o => …)` or `AddRazorPages()` works beside these calls. They configure the
same MVC, so its filters and options apply to content requests too.

#### The request pipeline

The smallest setup leaves the middleware order to ASP.NET Core. A real site adds static files, its
own routes and a fallback. This order works:

```csharp
var app = builder.Build();

app.UseRelatudeWeb();                        // first: while the database opens, requests get a progress page
app.UseStaticFiles();                        // before routing, so a static file never looks for content
app.UseRouting();
app.UseAuthentication();                     // middleware after UseRouting runs for content requests too
app.UseAuthorization();

app.MapGet("/api/status", () => "ok");       // explicit routes win over content
app.MapRelatudeWeb();                        // pages and stored files
app.MapFallback(() => Results.NotFound());   // what neither answers

app.Run();
```

`UseRelatudeWeb()` calls `UseRelatudeDB()`. If you call both, the database still starts once.

#### Who the visitor is

Authentication is ASP.NET Core's: cookies, Identity, OpenID Connect or whatever the site uses. The
site needs to know one thing: which user node the visitor is. The store then reads as that user, so
the read access set on content, by group, applies ([Read access](#read-access)).

Users are `IWebUser` nodes and groups are `IWebUserGroup` nodes ([Users and
groups](#users-and-groups)). `dm.AddWebModel()` adds both types.

Sign a user in with `RelatudePrincipal.For` (namespace `Relatude.DB.Web`). It writes the user's id,
name and email as claims, and the names of the groups the user is a direct member of as roles. Here
the site's own controller checks the user name or email and the password stored on the user. The
store lower-cases a `Username` when it is written and keeps an `Email` as it was written, so look an
email up lower-cased and then as typed:

```csharp
// Program.cs
builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(o => o.LoginPath = "/login");
// …
app.UseAuthentication();
app.MapControllers();                        // the site's own routes, such as POST /login
app.MapRelatudeWeb();
```

```csharp
// Controllers/AccountController.cs (SignInAsync is in Microsoft.AspNetCore.Authentication)
public class AccountController(RelatudeRequest current) : Controller {
    [HttpPost("/login")]
    public async Task<IActionResult> Login(string login, string password) {
        var typed = login.Trim();
        var lower = typed.ToLowerInvariant();
        var db = current.AdminDB;   // a sign-in reads users whatever their read access
        var user = db.Query<IWebUser>().Where(u => u.Username == lower).Execute().FirstOrDefault()
            ?? db.Query<IWebUser>().Where(u => u.Email == lower).Execute().FirstOrDefault()
            ?? db.Query<IWebUser>().Where(u => u.Email == typed).Execute().FirstOrDefault();
        if (user == null || !user.Password.Verify(password)) return Unauthorized();
        await HttpContext.SignInAsync(RelatudePrincipal.For(user, CookieAuthenticationDefaults.AuthenticationScheme));
        return Redirect("/");
    }
}
```

`[Authorize(Roles = "Mechanics")]` then works on the site's own controllers. A sign-in for a user node
the store does not have counts as anonymous.

A page or file the visitor may not read sends an anonymous visitor to sign in, and refuses a
signed-in one with 403 or the scheme's access-denied page ([chapter 41](#41-answering-a-request)).
Without an authentication scheme, it answers as if it did not exist.

`AddRelatudeWeb(o => …)` changes how a request is read:

| Option | Default | Change it to |
| --- | --- | --- |
| `UserId` | the `NameIdentifier` claim as the node id, else the user whose email is in the `Email` claim | find the user another way, such as from a header a gateway sets |
| `CultureCode` | the URL's culture. For a URL that names none, such as `/`, the page's own: the user's preferred culture when the page has a version in it, none when it has one in no culture, else the first culture it has one in. For a URL that is no page, the user's preferred culture, else none | choose the culture by host name or cookie |
| `LoginRedirect` | `true` | `false`: content the visitor may not read answers as if it did not exist |
| `StartPage` | for "/", the start page of the site the host is a domain of, else the only site or the installation's default ([What "/" shows](#what-shows)) | decide by cookie, address or referrer |

```csharp
builder.AddRelatudeWeb(o => {
    o.CultureCode = current => current.Http.Request.Host.Host.EndsWith(".no") ? "nb-NO" : "en-GB";
    o.UserId = (http, relatude) => Guid.TryParse(http.Request.Headers["X-User-Id"], out var id) ? id : null;
});
```

`UserId` is asked before the request knows its visitor, so it gets the `HttpContext` and the
application's `IRelatudeDB`. `CultureCode` gets the request, and may read its `User`, `Url` and
`CultureOfPage`. The request's stores read in the culture, so they throw until it is chosen.

#### The start page in code

`StartPage` answers what "/" shows, whatever its query string: `StartPageAnswer.Show(pageId)`,
`Redirect(url)` (a 302), `Fail(why)` (a 500 saying why), or null to leave "/" to the URL manager.
Decide what you need and leave the rest to the default:

```csharp
builder.AddRelatudeWeb(o => o.StartPage = current => {
    var request = current.Http.Request;
    if (request.Cookies["market"] == "se") return StartPageAnswer.Show(swedishHomeId);
    if (request.Headers.Referer.ToString().Contains("partner.example")) return StartPageAnswer.Redirect("/partners");
    return StartPages.Default(current);
});
```

It is asked while the culture is worked out, so read with `StartPages.StoreOf(current)`, never
`VisitorDB`. `StartPages.DomainOf`, `DefaultSiteOf` and `Show` are the default's parts, and
`current.StartPage` is the answer the request got.

### The request's stores

`NodeStore` (namespace `Relatude.DB.Nodes`) is the whole data API. A store always reads as someone,
and its name says who. In a request, inject `RelatudeRequest` (namespace `Relatude.DB.Web`). Code
with no request injects `IRelatudeDB` (namespace `Relatude.DB.NodeServer`,
[chapter 12](#12-registering-the-model--the-admin-ui)).

| Store | Reads as | Use it in |
| --- | --- | --- |
| `RelatudeRequest.VisitorDB` | the visitor: their read access, the request's culture, published content only | controllers, views and services in a request |
| `RelatudeRequest.AdminDB` | the same request with access checks off: its culture first, then what is in no culture or only in another | trusted code in a request, such as a sign-in; never to render content for the visitor |
| `IRelatudeDB.AdminDB` | the master admin: no access checks, published content, no culture | hosted services, jobs and other code with no request |
| `IRelatudeDB.AsUser(id, culture)`, `AsAnonymous(culture)` | a user, or a visitor who is not signed in | emails, feeds and caches made for visitors outside a request |
| `RelatudeDBRuntime.AdminDB` | the master admin | places without dependency injection |

```csharp
public class NewsController(RelatudeRequest current) : Controller {
    public IActionResult Index() => View(current.VisitorDB.Query<IArticle>().Page(0, 10).Execute());
}

public class Warmup(IRelatudeDB relatude) : BackgroundService {
    protected override async Task ExecuteAsync(CancellationToken stop) {
        while (!relatude.IsOpen) await Task.Delay(500, stop);       // false until the database has opened
        var published = relatude.AdminDB.Query<IArticle>().Count(); // as the master admin
    }
}
```

A store in a culture reads only what is in that culture, unless it is made with
`CultureFallbacks()` ([chapter 29](#29-cultures-visibility-and-scoped-stores)). So on a site with
languages, `VisitorDB` does not read what is in no culture, such as the users, and
`IRelatudeDB.AdminDB`, which reads in none, does not read the pages. The request's `AdminDB` reads
both.

There is one `RelatudeRequest` per request, and each member is worked out the first time you use
it:

| Member | What it is |
| --- | --- |
| `VisitorDB`, `AdminDB` | the store as the visitor, and the same with access checks off |
| `FileDB` | the store to read the stored file the URL addresses with, the visitor's. Null when the URL is no file or the visitor may not read it |
| `User`, `UserId`, `IsAuthenticated` | the signed-in visitor's `IWebUser` node, or null. A sign-in naming a user the store does not have gives null |
| `AuthenticateAsync()` | reads the visitor's identity now, as the authentication middleware would. Call it first in code that runs during routing, before that middleware ([Which route wins](#which-route-wins)) |
| `CultureCode` | the culture the request reads in |
| `CultureOfPage(preferred)` | the culture the URL's page is read in: the URL's, else the page's own, with `preferred` first |
| `Url`, `Node` | what the URL addresses, and that node read as the visitor |
| `ParseUrl(context)` | the URL taken apart as another context reads it |
| `AccessDenied`, `CanRead(key)` | whether the URL's page or file exists but the visitor may not read it, and whether the visitor may read a node |
| `Content`, `Render` | the page with its template, and what renders it ([chapter 45](#45-reading-the-content)) |
| `GetUrl(node)`, `GetUrl(file)`, `GetUrl(file, adjustment)` | URLs for links and pictures, read through `VisitorDB`; each takes `absolute: true` |
| `GetDynamicImageHtml(file, …)` | a picture cropped to whatever size the page shows it at ([Pictures cropped in the browser](#pictures-cropped-in-the-browser)) |
| `GetVideoPlayerHtml(file, options)` | a video in the site's player, with subtitles and qualities to choose ([The video player](#the-video-player)) |
| `Preview`, `PreviewVersions`, `PreviewTime`, `PreviewNodes`, `PreviewTemplates` | what an editing system above previews in this request ([An editing system on top](#an-editing-system-on-top)); null on a site alone |
| `Http`, `IsOpen` | the `HttpContext`, and whether the database is open yet |

A read by id (`Get`, `TryGet`) applies the visitor's read access, as queries and relation ends do: a
node the visitor may not read is not found. Unlike a query, it still finds a node marked deleted.

### What AddRelatudeWeb registers

Besides `RelatudeRequest` (scoped) and `IRelatudeDB` (singleton), three singletons are worth
knowing: `ContentResolver`, which you subclass to find content another way
([chapter 41](#finding-content-another-way)), and the two options instances, `RelatudeRequestOptions`
and `ContentRenderingOptions`, which every setup call configures. To replace a service, register your
own before or after `AddRelatudeWeb()`.

### Everything together

A bike shop with a page tree, its home page at `/`, a code default for every page type and a
selector. Its page types are `IHomePage : ISite` (a site, at the top of its page tree), and
`ISectionPage`, `IProductPage` (with a `bool InStock`) and `ILandingPage`, each an `IPage`.

```csharp
using BikeShop.Relatude.Models;
using Relatude.DB.Web;
using Relatude.DB.Web.Models;
using Relatude.DB.Web.Rendering;

var homeId = new Guid("6f0c2a9e-3b7d-4e51-8a26-d94c1f0b7e35");   // the home page has a fixed id

var builder = WebApplication.CreateBuilder(args);

builder.AddRelatudeDB(o => {
    o.OnDatamodelInit = (dm, _) => {
        dm.AddWebModel();                            // pages, their tree (RTree) and templates
    };                                               // the page types in BikeShop.Relatude.Models need no call
    o.CreateUrlManager = _ => SiteUrls.Manager();   // /products/bikes/trail-one, below the site
    o.OnStoreOpenBackground = db => {                // the home page, on the first start
        if (!db.TryGet<IHomePage>(homeId, out _)) db.CreateAndInsert<IHomePage>(h => h.Name = "Home", homeId);
    };
});

builder.AddRelatudeWeb()
    .AddMvcRendering().AddRazorPagesRendering()
    .AddRendering(o => o
        .Select((http, m) => http.Request.Query["format"] == "json"       // ?format=json: any page as JSON
            ? new ResultTarget((_, c) => Results.Json(new { c.Content.Id, c.Content.Name }))
            : null)
        .RenderRazorView<IHomePage>("Home")
        .RenderMvcController<ISectionPage>("Section")
        .RenderRazorView<IProductPage>(p => p.InStock ? "Product" : "ProductSoldOut")
        .RenderRazorPage<ILandingPage>("Landing")
        .RenderRazorView<IPage>("Default"));        // any other page

var app = builder.Build();

app.UseRelatudeWeb();
app.UseStaticFiles();
app.UseRouting();
app.MapRelatudeWeb();
app.MapFallback(() => Results.NotFound("No page here."));

app.Run();
```

Once the tree below the home page is built:

```text
/                                        the home page, with the view Home
/products                                a section page, with SectionController.Index
/products/bikes/trail-one                a product, with the view Product, or ProductSoldOut
/products/bikes/trail-one?format=json    the selector: the page's id and name as JSON
```

A template a page names wins over its code default ([Templates](#templates)).

### Moving to Relatude.CMS

[Relatude.CMS](https://cms.relatude.com) adds the interface editors work in to a site set up as this
chapter sets one up. It needs a license that includes the CMS.

**The package.** The CMS depends on the exact `Relatude.DB.Server` version it was built with and
brings it along, so remove the site's own reference:

```bash
dotnet remove package Relatude.DB.Server
dotnet add package Relatude.DB.CMS
```

**The calls.** Each CMS call does what the site's call does, then adds the CMS's part:

| Was | Is |
| --- | --- |
| `builder.AddRelatudeWeb(o => …)` | `builder.AddRelatudeCMS(o => …)` |
| `app.UseRelatudeWeb()` | `app.UseRelatudeCMS()` |
| `app.MapRelatudeWeb()` | `app.MapRelatudeCMS()` |

The CMS adds its own types to the datamodel beside the page model, and `MapRelatudeCMS()` maps the
CMS's interface and the API it runs on. The rendering calls, `AddRelatudeDB(o => …)` with its model,
URL manager and seed, and the site's own sign-in and routes stay as they are.

**The license key.** Set `RelatudeDB:ApiKey` to it.

**Who may sign in.** The CMS interface signs in only users whose `AccessToCMS` is on (off by
default) and administrators, so the site's members stay out. Give editors `AccessToCMS`. The default
write access is *Everyone* ([Who may write](#who-may-write)): set **Settings › Content › Content
defaults › Default write access** to *Administrators*, and give editors a group.

Then start the site and open `/relatude.cms`. The first time, sign in as the database's
administrator: the login screen offers it on localhost, and the admin UI's **Open CMS** anywhere.

The database, the types, the views and the URLs stay as they are, and the `relatude-for` marks
([chapter 46](#46-field-marks)) let the CMS's preview open the field clicked on. The CMS manual's
[Upgrading a site on Relatude.DB.Web](https://cms.relatude.com/manual.html#upgrading-a-site-on-relatudedbweb)
says what editors then find and what to set before going live.

## 39. The page model

### Content types

Content types build on `IItem`. Routable content is an `IPage`. Both are in the namespace
`Relatude.DB.Web.Models`:

```csharp
[Node(Id = "…", Abstract = true)]
public interface IItem : IId, IName { }          // from Relatude.DB: Guid Id, and an indexed string Name

[Node(Id = "…", Abstract = true)]
public interface IPage : IItem {
    string MetaTitle { get; set; }
    string MetaDescription { get; set; }
    bool ShowInMenu { get; set; }                   // true by default, indexed
    bool ShowInTree { get; set; }                   // true by default, indexed
    Reference<ITemplate> Template { get; set; }     // the page's template, or none
    RTree.Parent Parent { get; }                    // the page above it in the page tree
    RTree.Children Children { get; }                // the pages below it
    Embedded<EmbeddedFile> PageFiles { get; }       // files kept with the page
    Guid ChildrenReadAccess { get; set; }           // the group that reads pages made below this one
    Guid ChildrenEditViewAccess { get; set; }       // … sees them in edit view
    Guid ChildrenEditAccess { get; set; }           // … edits them
    Guid ChildrenPublishAccess { get; set; }        // … publishes them
}

[Relation(Id = "…", DisallowCircularReferences = true)]
public class RTree : OneToMany<IPage, IPage> {    // the page tree
    public class Parent : One { }
    public class Children : Many { }
}
```

`IItem` and `IPage` are *abstract*: no node is of either type itself, only of a type built on them.
`ShowInMenu` is yours to read when you build menus, and `ShowInTree` is for an editor's view of the
tree: Relatude.CMS leaves a page and its branch out of its content tree when it is off.

The four `Children…Access` properties say what access a page made below this one starts with: each
is the id of a user group, or `Guid.Empty` for none. They are settings only. Nothing in
Relatude.DB.Web applies them, so code that makes a page reads its parent's and writes them to the
new page's meta. Relatude.CMS does that for every page its interface and API make:

```csharp
var parent = db.Get<IPage>(parentId);
var page = db.Create<IArticle>();
page.Name = "Spring news";
db.Insert(page);
db.SetRelation<IPage>(page.Id, p => p.Parent, parentId);
if (parent.ChildrenReadAccess != Guid.Empty)
    db.UpdateMeta(page.Id, nameof(IInnerNodeMeta.ReadAccess), parent.ChildrenReadAccess);
```

A node's name is its `Name`, from Relatude.DB's `IName` ([Node names](#node-names-iname)). Every
type with a name inherits that one property: content through `IItem`, and users, groups, cultures
and sites too. So one query sorts or searches them all by name.

A site declares its own content types on top of them:

```csharp
using Relatude.DB.Nodes;
using Relatude.DB.Web.Models;

namespace BikeShop.Relatude.Models;

public interface IArticle : IPage {
    string Intro { get; set; }
    [HtmlProperty] string Body { get; set; }
}

public interface INewsList : IPage {
    int PageSize { get; set; }
}
```

Creating, reading and changing them is plain Relatude.DB:

```csharp
var article = db.Create<IArticle>();     // not stored yet
article.Name = "Spring service";
article.Intro = "Bring your bike in before the season.";
db.Insert(article);
db.AddRelation<IPage>(newsListId, p => p.Children, article.Id);   // below the news list in the page tree

var loaded = db.Get<IArticle>(article.Id);
loaded.Intro = "Changed.";
db.Update(loaded);                       // a changed node is stored only by Update

var latest = db.Query<IArticle>().OrderByMetaDescending(m => m.CreatedUtc).Take(10).Execute();
```

- `Template` is a `Reference<ITemplate>`. Read it with `.TryGet(out var template)` or `.IsSet()`, and
  set it with `.Set(id)` before you save the page.
- Relation ends, such as `Parent` and `Children`, are objects, not collections. Change them with
  `db.SetRelation`, `AddRelation` and `RemoveRelation`, never by assignment
  ([chapter 14](#14-relating-nodes)).

Every page has its place in one tree, `RTree`: `Parent` is the page above it and `Children` the pages
below. The URL manager builds URLs from it when it is listed among the URL parents
([chapter 40](#40-pages-addresses-and-urls)). Do not declare another `Parent` or `Children` on a page
type: the datamodel refuses a property declared twice in a type's hierarchy ("declared by more than
one interface"), and the store does not start. For another tree, such as documents in folders, make
a relation of your own and give its ends other names. `RTree` refuses circles: a page cannot be moved
below itself.

What may be made of your own types is said on `[Node]`. `Abstract = true` makes a base type that no
node is of itself, such as a shared base for the site's pages. `InnerNode = true` makes a type whose
nodes live only inside another node, in an embedded property, such as a page's blocks. The database
refuses a node of either kind where it is not allowed
([Abstract types and inner node types](#optional-abstract-types-and-inner-node-types)). A type whose
nodes are settings and no pages says `NoPreview`, `NoCultures` and `NoRevisions`, as `IInstallation`
does ([Types that are settings, not content](#optional-types-that-are-settings-not-content)).

```csharp
using Relatude.DB.Datamodels.Properties;
using Relatude.DB.Nodes;
using Relatude.DB.Web.Models;

[Node(Id = "0c6f6f4e-5d1a-4c55-9f4b-2b9c1a7e4d10", Abstract = true)]
public interface IShopPage : IPage { }               // every page of the shop is one of its kinds

[Node(Id = "a8e2d4b1-77c3-4e0a-b6f5-3d91c2e8f047")]
public interface ILandingPage : IShopPage {
    [EmbeddedProperty(IncludeTypes = IncludeTypeOptions.DescendingTypesOnly)]
    Embedded<PageBlock> Blocks { get; }               // blocks of any type built on PageBlock
}

public abstract class PageBlock {                     // an abstract class is abstract without saying so
    public Guid Id { get; set; }
}

[Node(Id = "5b17e0c9-2f84-4d6a-a3e1-8c40f9d2b765", Title = "Text", InnerNode = true)]
public class TextBlock : PageBlock {
    public string Heading { get; set; } = "";
    public string Text { get; set; } = "";
}
```

**Give every type a fixed id.** A type without `[Node(Id = "…")]` gets its id from its full name, and
its properties get theirs from the type's. Rename the type or move it to another namespace, and the
stored nodes are left with a type the datamodel no longer has: their values are gone from the site,
and templates that name the type point at nothing ([Templates](#templates)). Pin a new Guid on each
type from the start, as above, and never change it. The page model's own types all have fixed ids.

### The other base types

| Type | Extends | Members | Use |
| --- | --- | --- | --- |
| `ISite` | `ISystemCollection`, `IPage` | `Cultures`, `HtmlEditorStylesheet`, `SubtitleLanguages`, and those of a page | a site: a collection of content with its cultures, and the page at the top of its tree |
| `IReusableBlock` | `IItem` | none | a shared block: content of any inner type kept once and shown on many pages ([Shared blocks](#shared-blocks)) |
| `IWebUser` | `ISystemUser` | `Name`, `Email`, `Username`, `Password`, `AllowCloudSignIn`, `AccessToCMS`, `Forename`, `Surname`, `Company`, `JobTitle`, `Mobile`, `CultureCode`, `Meta` | a person who signs in |
| `IWebUserGroup` | `ISystemUserGroup` | `Name`, and from Relatude.DB `UserMembers`, `GroupMembers`, `GroupMemberships` | a group of users |

A site is both a collection and a page. Let your home page type extend `ISite`, as in
[Everything together](#everything-together), and each home page is a site at the top of its own
tree. A node belongs to one collection or none, and a site's `Cultures` names the cultures it is in
(none means any). A site never limits what code reads: shared content, such as templates, is in no
site and is read from every one.

Two of a site's members are settings for what is built on it. `HtmlEditorStylesheet` is the path of
a style sheet an editing system shows the site's HTML with; the web layer only keeps it.
`SubtitleLanguages` lists language codes, such as `"de"` and `"fr"`, that
[the video player](#the-video-player) offers subtitles, and voices, in besides the site's own
languages.

The installation node (`IInstallation`, one in a database) holds the words of searches:
`SearchStopWords`, a language a line (`en: the, and`), and `SearchReplacements`, a rule a line
(`bike, bicycle`), as [Stop words and replacements](#stop-words-and-replacements) reads them. The
database is given them when the node is saved and when it opens (`InstallationSearchWords.Apply`).
With no installation node it gets a short list of English and Norwegian stop words
(`InstallationSearchWords.DefaultStopWords`), which a new installation node holds too.

It also holds how a voice says words, in `Pronunciations`, a word a line: `SQL = sequel`,
`en: tomato = /təˈmeɪtoʊ/`, or both, `nb: Relatude = rela-tyde /rɛlaˈtyːdə/`
([How words are said](#how-words-are-said)). The database is given them at the same times.

### Shared blocks

A part that many pages show, such as opening hours or a notice, is kept once, in a **block**: an
`IReusableBlock` node, whose `Content` holds the part, an inner node of any type. Each page that shows it
holds a mirror of it among its own blocks
([Mirrors](#mirrors-one-embedded-object-shown-in-many-lists)). A site needs no type of its own.

```csharp
var hours = db.CreateAndInsert<IReusableBlock>(b => {
    b.Name = "Opening hours";
    b.Content.Set(new TextBlock { Heading = "Opening hours", Text = "Weekdays 10 to 18." });
});

var about = db.Get<ILandingPage>(aboutId);
about.Blocks.AddMirror(hours.Content);                // the block is stored first
db.Update(about);
```

`Content` is an `EmbeddedOne<object>` that takes any inner node, so the lists a block can be shown
in are told by its content's type: `AddMirror` refuses content the list does not take
(`ArgumentException`), and a list never shows such content. A type that extends `IReusableBlock` adds
fields beside the content; it cannot narrow what the content is.

A view needs nothing new. `foreach (var block in page.Blocks)` gives the shared block among the
page's own, and [field marks](#46-field-marks) mark its fields as any block's.

- A visitor is shown the block as the request reads it: its published version, in the request's
  language. A block that is not published, is deleted, or that the visitor may not read shows
  nothing on the page.
- Changing the block changes every page that shows it. `db.GetMirrorHosts(hours.Id)` lists those
  pages, `db.GetMirrors(hours.Id)` the place of each mirror in them, and
  `page.Blocks.MirrorOf(item.Id)` says whether an item is the page's own (null) or a block's.
- A block has no place in the page tree and no URL. Relatude.CMS lets editors make an item of a
  page reusable, insert a block in a list (offering the blocks whose content the list takes) and
  see where each block is used.

### Users and groups

On `IWebUser`, `Email`, `Username` and `Mobile` are unique when not empty. `Username` is trimmed and
lower-cased when written, so compare it in lower case; `Email` is kept as written. `CultureCode` is
the user's preferred culture, such as `nb-NO`, which the request's default culture follows
([Who the visitor is](#who-the-visitor-is)). `Name` is Relatude.DB's indexed `IName.Name`, so you
can query and sort users by name. Users are the administrators' to read and change
([Read access](#read-access)): `RelatudeRequest.User` gives you the signed-in one, and
`RelatudeRequest.AdminDB` saves what you let people change of their own. A user's groups are `Memberships`, from Relatude.DB's
`ISystemUser`, which only an administrator changes. Relatude.CMS reads two of them: `AccessToCMS`, without which a user who is no
administrator may not sign in to it (only an administrator changes it), and `AllowCloudSignIn`,
with which it can sign a user in with Relatude Cloud.

`Password` is Relatude.DB's `PasswordValue` ([Passwords](#passwords)). The store hashes it
(Argon2id) when the user is written, refuses one shorter than 8 characters, and never sends it out of
the server.

```csharp
user.Password.SetPassword(typed);                 // hashed when the user is written
db.Update(user);
var ok = db.Get<IWebUser>(id).Password.Verify(typed);
```

Groups are what read access names ([Read access](#read-access)). A page whose read access is a
group of riders is there for the riders alone, and the store reads a request as its visitor, so the
site needs no code for it:

```csharp
db.UpdateMeta(clubPage.Id, nameof(IInnerNodeMeta.ReadAccess), ridersGroup.Id);
```

### Templates

A template is a layout chosen for a page. If every page of a type looks the same, you need no
template: code says what renders the type ([chapter 42](#42-what-renders-a-page)). If there is a
choice, say between a standard and a wide article layout, each choice is a template, and the page
points at the one it uses:

```text
the page                        the template                      the code
"Spring service", an IArticle   "Article, wide"
  Template ──────────────────►    ViewName  = "ArticleWide" ────►  Views/Shared/ArticleWide.cshtml,
                                  NodeTypes = [IArticle]            rendered with the page as its model
```

Templates are nodes, created like other content. Each template has:

| Field | What it is |
| --- | --- |
| `NodeTypes` | the ids of the page types it is for. A type includes the types derived from it, so `IPage` means every page. Empty means any type, as the last choice. |
| its kind | what renders it: the template's own node type, one of those below |

| Kind | Renders with | Its fields |
| --- | --- | --- |
| `IRazorViewTemplate` | a Razor view, with the page as its model | `ViewName`: a view name found the MVC way, or a path such as `~/Views/Pages/Article.cshtml` |
| `IMvcControllerTemplate` | an action of one of the site's conventionally routed controllers | `Controller` (without the `Controller` suffix), and `Action` (`Index` when blank) |
| `IRazorPageTemplate` | a Razor Page | `PagePath`, the page's path below the pages root, such as `/Landing` |
| `ITemplate`, a plain template | only a selector in `Program.cs` ([Deciding per request: selectors](#deciding-per-request-selectors)) | |

All are in `Relatude.DB.Web.Models`, and `AddWebModel()` adds them. A template of a kind of your own
is a node type built on `ITemplate` ([A template kind of your own](#a-template-kind-of-your-own)).

A page uses the template it points at. That template must list the page's type, or one it is built
on, in `NodeTypes` (or list none); a page pointing at a template that does not fit it fails when it is
requested. A page that points at none is rendered by the template whose `NodeTypes` lists its type
most closely, or by its code default ([chapter 42](#42-what-renders-a-page)).

In code, a template is created like any other node:

```csharp
Guid typeOf<T>() => db.Datastore.Datamodel.NodeTypesByFullName[typeof(T).FullName!].Id;

var wide = db.CreateAndInsert<IRazorViewTemplate>(t => {
    t.Name = "Article, wide";
    t.ViewName = "ArticleWide";
    t.NodeTypes = [typeOf<IArticle>()];
});

var article = db.CreateAndInsert<IArticle>(p => {
    p.Name = "Spring service";
    p.Template.Set(wide.Id);
});
```

Two things to know:

- **A view name in a template ties content to code.** Rename `ArticleWide.cshtml` and every template
  that names it breaks. A check logs every name that no longer exists when the database opens and
  whenever templates change ([Mistakes are caught early](#mistakes-are-caught-early)).
- **`NodeTypes` holds type ids.** If `IArticle` has no fixed id and you rename or move it, the
  templates that list it point at nothing. Pin your types' ids ([Content types](#content-types)).

## 40. Pages, addresses and URLs

A URL is never stored. A page has an **address**, one path segment such as `spring-service`, and the
store's URL manager builds the URL from it. The same manager turns a requested URL back into the
page, so the two directions always agree. [Chapter 18](#18-urls-and-the-url-manager) describes the
URL manager and every option it has; this chapter is about the URLs of a site of pages.

### One address, one URL

```csharp
var article = db.CreateAndInsert<IArticle>(a => a.Name = "Spring service");
db.UpdateAddress(article.Id, "spring-service");

db.GetUrl(article);                    // "/spring-service"
```

A request for `/spring-service` now reaches the article ([chapter 41](#41-answering-a-request)). With
nothing configured:

- every page answers at `/{address}`;
- an address is unique across the site, so a second `spring-service` is saved as `spring-service-2`;
- a page without an address has no readable URL, and `GetUrl` gives it an id-based one under
  `/assets/`. A page made in the admin UI has one that follows its name, until you type another on its
  *Meta* tab;
- `/` addresses nothing until the site has a home page ([below](#the-home-page)).

### The page tree as the site's URLs

`Parents` names the relation that leads from a page to its parent. For pages that is `RTree`, the
page tree every `IPage` has ([chapter 39](#39-the-page-model)). A page's URL is then the addresses of
its ancestors followed by its own, below its site:

```csharp
using Relatude.DB.Web;
using Relatude.DB.Web.Models;

// the page tree, IPage's Parent and Children, below the sites
builder.AddRelatudeDB(o => o.CreateUrlManager = _ => SiteUrls.Manager());
```

```text
Home (the site)            /
├─ Products                /products
│  └─ Bikes                /products/bikes
│     └─ Trail One         /products/bikes/trail-one
└─ News                    /news
   └─ Bikes                /news/bikes
```

- **An address only has to be unique among its siblings.** Both `bikes` pages above are fine.
- **The path is not stored.** Moving a page, or renaming a section, changes every URL below it at
  once.
- **The site's own address is not part of the URLs:** `/products`, not `/home/products`.
- **Several relations** can lead to a parent, such as pages under pages and documents under pages.
  `SiteUrls.Manager(o => o.Parents = [...])` lists them all, in priority order.

`SiteUrls.Manager()` is the store's `DefaultUrlManager` over the page tree, with the sites as its roots
(`SiteRoots`), kept up to date as sites and domains are written. The rest of its options are its
argument's: `SiteUrls.Manager(o => o.IncludeTrailingSlash = true)`.

Add the relation before you set the child's address, so the store checks the address against the
right siblings:

```csharp
db.AddRelation<IPage>(products.Id, p => p.Children, bikes.Id);
db.UpdateAddress(bikes.Id, "bikes");
```

### The home page

A page whose type extends `ISite` is a site: the top of its tree, and the root of its pages' URLs
([The other base types](#the-other-base-types)). Make the home page one, and `/` shows it:

```csharp
public interface IHomePage : ISite { }

db.CreateAndInsert<IHomePage>(p => p.Name = "Home");
```

```text
/                  the home page
/spring-service    the article, as before
```

Once there is a site, a page below none has no URL.

#### What "/" shows

On a site on Relatude.DB.Web, "/" shows a site's start page, chosen from the content rather than from
the URL manager:

1. The request's host is one of a site's domains (`IDomain`, by its `Host`): that site. A secondary
   domain is sent on with a 302 to the site's primary domain, query string and all, but never on
   this computer (`localhost`, `*.localhost`, a loopback address).
2. Else the only site, or, with several, the installation's default site (`IInstallation.DefaultSite`).
3. The site's `StartPage`, else the site page itself.

With no site, or several sites and no default for a host that is no domain, "/" answers a 500 that
says what is missing: in plain text, and in Development as a page
([Which route wins](#which-route-wins)).

```csharp
var www = db.CreateAndInsert<IDomain>(d => d.Host = "www.bikes.no");
var bare = db.CreateAndInsert<IDomain>(d => d.Host = "bikes.no");
db.SetRelation<ISite>(bikesHome, s => s.PrimaryDomain, www.Id);
db.AddRelation<ISite>(bikesHome, s => s.SecondaryDomains, bare.Id);
```

```text
https://www.bikes.no/           the start page of bikesHome
https://bikes.no/?ref=ad        302 to https://www.bikes.no/?ref=ad
```

A host with a port (`localhost:5053`) matches that port alone; one without matches any port. To
decide by something else, such as a cookie or the visitor's address, set
`AddRelatudeWeb(o => o.StartPage = current => … ?? StartPages.Default(current))`
([The start page in code](#the-start-page-in-code)).

#### Several sites, one per domain

A host reads the pages of the site it is a domain of, so two sites may both have `/products`. A host
that is no domain (localhost, staging) reads the only site, else the installation's default one,
else every site's pages:

```text
https://www.bikes.no/products   the products page below bikesHome
https://www.skis.no/products    the products page below skisHome
http://localhost:5000/products  the default site's
```

`db.GetUrl(page, absolute: true)` gives the site's primary domain, `https://www.skis.no/products`. A
site with no primary domain has no host to add, and the URL stays relative. Pages store nothing
about their domain, so the same database runs locally unchanged.

### Good addresses

**Slugs.** An address holds plain ASCII only: of what it is given, the store keeps `a`–`z`, `0`–`9`,
`-`, `_` and `/`, in lower case ([Address uniqueness](#address-uniqueness)). `UrlUtil.ToSlug`
(namespace `Relatude.DB.Web`) makes a readable one from a name. It lower-cases the name, spells `æ`,
`ø`, `å` and letters with accents in `a`–`z`, and turns everything else into single dashes:

```csharp
UrlUtil.ToSlug("Blåbær og Øl");   // "blabaer-og-ol"
UrlUtil.ToSlug("Café Crème!");    // "cafe-creme"
UrlUtil.ToSlug("!!!");            // "", as nothing is left
```

**Collisions** are the store's job. A URL is one page's: when an address would give two pages the
same URL, the store adds `-2`, or another number if that is taken. Code that sets an address never
checks for collisions; read the address back if you need it. Languages, drafts and a parent that is
not published follow the same rule ([Where the path comes from](#where-the-path-comes-from)): two
pages never share a URL, one page's own language versions may, and a draft's address leaves the
published page's URL alone until it is published.

**Moves.** A move changes where a page is, and so its URL, but changes only a relation, which checks
nothing. Check the moved page again where it lands:

```csharp
db.RemoveRelation<IPage>(oldParent.Id, p => p.Children, page.Id);
db.AddRelation<IPage>(newParent.Id, p => p.Children, page.Id);
var td = new TransactionData();
td.CheckAddresses([page.Id]);     // of a branch moved whole, its top is enough
db.Execute(td);
```

The admin UI and the agents' `node_write` do this for the pages they move.

Changing a page's address changes its URL, and links to the old URL of a published page stop
working. In code, use `db.UpdateAddress`. To read the address as a property, declare a getter-only
member marked `[AddressProperty]`:

```csharp
public interface IArticle : IPage {
    [AddressProperty] string Slug { get; }      // the page's address, read-only
    [HtmlProperty] string Body { get; set; }
}
```

#### Addresses kept in step with the name

A page can have its address made from its name and kept in step with it. The mark is Relatude.DB's
(`AutoAddress`), and the store follows it whoever writes the name
([An address that follows the name](#an-address-that-follows-the-name)):

```csharp
db.UpdateAutoAddress(page, true);      // made from the name now, and kept in step with it
db.UpdateAutoAddress(page, false);     // set by hand from now on
```

A page with drafts loses the mark when it is first published, so the URL people have linked to stays
when it is renamed later. A page without revisions is published from the start and keeps the mark
until you take it off.

#### An address for every new page

A transaction plugin can give every new page an address made from its name, once:

```csharp
using Relatude.DB.Common;
using Relatude.DB.Nodes;
using Relatude.DB.Transactions;
using Relatude.DB.Web;
using Relatude.DB.Web.Models;

public class PageAddressPlugin : NodeTransactionPlugin<IPage> {
    public override void OnBeforeNodeAction(NodeKey key, NodeOperation operation, Transaction transaction, NodeHelper<IPage> helper) {
        if (operation is NodeOperation.InsertOrFail or NodeOperation.InsertIfNotExists
            && helper.GetProperty(p => p.Name) is string { Length: > 0 } name) {
            transaction.UpdateAddress(key, UrlUtil.ToSlug(name));
        }
        base.OnBeforeNodeAction(key, operation, transaction, helper);
    }
}

// Program.cs
builder.AddRelatudeDB(o => o.OnStoreInit = db => db.RegisterTransactionPlugin(new PageAddressPlugin()));
```

The plugin acts on inserts only, so renaming a page does not move it, and links to it keep working.
It reads the name from the insert, so set the name before you call `db.Insert`. `CreateAndInsert`
inserts the page empty and sets its values in a separate update, which this plugin ignores.

### Making URLs

Make every URL when the page is rendered, never store one. In a request, `RelatudeRequest` makes them
as the visitor's store does:

```cshtml
@inject RelatudeRequest Current
@foreach (var child in Model.Children) {
    <a href="@Current.GetUrl(child)">@child.Name</a>
}
<img src="@Current.GetUrl(Model.Picture, new FileAdjustmentImage { Width = 400 })" alt="">
```

A link in an `[HtmlProperty]` survives when the page it points to is renamed or moved. The store
keeps the link by the page's id and writes the current URL into every read
([Links inside HTML and Markdown](#182-links-inside-html-and-markdown)).

The other options, a base path, trailing slashes, URLs that carry the page's id, and where file URLs
live and how they look, are the URL manager's ([chapter 18](#18-urls-and-the-url-manager)).

### Redirects

A page that is renamed or moved gets a new URL, and the old one would answer not found. A redirect
sends a request for an old address on. It is a node of the type `IRedirect`, part of the web model,
so redirects are in backups and are read and written like any content.

A site makes most of them itself. When a published page's address changes, because it is renamed,
moved in the tree or published at another address, a redirect from the old URL to the page is made.
It covers the URLs below it too, so renaming a section takes one redirect, not one for every page in
it:

```
/products          renamed to    /shop
/products/bikes    now answers   301 to /shop/bikes
```

If the page is renamed back, the redirect is taken away, since a page is at the address again. A
redirect to a page that is deleted for good goes with the page.

An address the store makes from a page's name never takes a redirect's place. While a page's address
follows its name, a name that gives an address a redirect is at gets a number after it:

```text
/news              redirects to /latest
a new page "News"  gets the address news-2, at /news-2
```

The old address goes on leading where it did. This is checked after each write of the page, and once
more before a version of it is published. An address you give by hand is kept as you gave it: the
page is then at the address, and the redirect there is no longer used. Only a redirect at the address
itself counts, not a pattern, not a redirect of an address above it, and not one that is turned off
or that leads to the page itself.

```csharp
// the redirect an address would take the place of, where the page is in the tree
var held = Redirects.Of(db)!.HeldFor(page.Id, "news");
if (held != null) Console.WriteLine($"{held.Url} redirects to {held.Redirect.ToUrl}");
```

Make one by hand for an address the site never had, such as one from an older system:

```csharp
var r = db.Create<IRedirect>();
r.Name = "/artikkel.aspx?id=42";         // the address redirected from
r.ToNode = article.Id;                   // the page it goes to
r.Status = RedirectStatus.Permanent;     // 301
db.Insert(r);
```

| Property | What it says |
|---|---|
| `Name` | The address redirected from: a path, with a query when the query counts, or a whole address (`https://old.example.com/page`) for one host alone. For a pattern, the pattern. |
| `Match` | `Exact` (the default), `Wildcard` or `Regex`. |
| `ToNode` | The page it goes to, by id. The redirect follows the page wherever it moves. `ToCulture` picks a language when the page has several. |
| `ToUrl` | Where it goes when not to a page: a path of the site, or another site's address. |
| `Status` | `Permanent` (301), `Found` (302), `Temporary` (307), `PermanentKeepMethod` (308) or `Gone` (410, which needs no target). |
| `IncludeBelow` | Also redirects every address below this one, to the same place below the target. |
| `KeepQuery` | Passes the request's query on to the new address. On by default. |
| `Forced` | Used even when a page is at the address. |
| `Disabled` | Kept, and not used. |
| `Site` | The site it is for; empty for every site. |
| `Priority` | Among redirects that match the same address, the highest is used. |

**How a request is matched.** A redirect is looked for only when the address is no page's and no
file's, so a page always wins over a redirect, unless the redirect is `Forced`. Addresses are compared
in lower case, without a last slash, with the query's parameters sorted and tracking parameters
(`utm_source`, `fbclid` and the like) left out. A redirect whose address has a query matches that
query alone; one without matches any query. The order is: the address itself, then a redirect of an
address above it that includes those below, then the patterns.

**Patterns.** In a `Wildcard` pattern `*` stands for one part of a path and `**` for anything, and
`$1`, `$2` in `ToUrl` are what they matched:

```csharp
r.Name = "/blog/*/comments";  r.Match = RedirectMatch.Wildcard;  r.ToUrl = "/news/$1";
// /blog/2019-review/comments  ->  /news/2019-review
```

`Regex` is a regular expression over the path and query, with `$1`… its groups. Keep patterns few:
they are tried one after the other, while a plain address is found at once however many there are.

**Chains and loops.** When a redirect leads to an address that is itself redirected, the site
follows them and sends the request straight to where they end, in one step. Redirects that go in a
circle, or to a page that is not published, lead nowhere, and the request is answered as not found.
`Resolve` says what happens to an address and why:

```csharp
var answer = Redirects.Of(db)!.Resolve(RedirectRequest.Of("/a", "www.example.com"), trace: true);
if (answer is { Acts: true }) Console.WriteLine($"{answer.Status} to {answer.Url}");
else if (answer != null) Console.WriteLine(answer.Problem);   // "The redirects go in a circle."
foreach (var step in answer?.Steps ?? []) Console.WriteLine($"{step.Kind}: {step.Address} -> {step.Target}");
```

**Redirects found by code.** For rules that are easier to write than to list, register an
`IRedirectSource`. It is asked last, for an address nothing else matched, and must answer quickly:

```csharp
public sealed class LegacyArticles : IRedirectSource {
    public string Name => "Legacy articles";
    public RedirectSourceAnswer? Find(NodeStore db, RedirectLookup lookup) =>
        lookup.Path == "/article.aspx" && lookup.Query?.StartsWith("id=") == true
            ? new() { Url = "/articles/" + lookup.Query[3..], Status = 301 } : null;
}
builder.Services.AddSingleton<IRedirectSource, LegacyArticles>();
```

`ConfigureRedirects` on the builder sets the options: `Enabled` (off, no request is redirected),
`Capture` (off, a page that moves leaves no redirect), `AutoAddressesAvoid` (off, an address made
from a name may take a redirect's address) and `MaxHops` (how many redirects may follow each other,
8).

## 41. Answering a request

### The default

`app.MapRelatudeWeb()` is all it takes. For a request that no other route answers, it asks the URL
manager once what the URL addresses, and answers by what it finds:

```text
GET /products/bikes/trail-one
       │
       ▼
  the URL manager: what does this URL address?
       │
       ├── a page ──────────────────────►  rendered; a page nothing renders falls through
       │                                   (in Development: a page saying what to add)
       ├── a stored file ───────────────►  sent, with range requests and caching
       ├── a page or file the visitor ──►  a login redirect, or 403 once signed in
       │   may not read
       └── nothing ─────────────────────►  the request goes on: other routes, MapFallback, or a 404
```

[Chapter 42](#42-what-renders-a-page) covers how a page is rendered, and [Stored files](#stored-files)
how a file is sent.

With the article from [chapter 40](#40-pages-addresses-and-urls):

```text
GET /spring-service               Views/Shared/Article.cshtml, with the article as its model
GET /assets/{token}/photo.jpg     the photo
GET /no-such-page                 MapFallback, or a 404
```

#### Who reads the page

Content is read as the visitor: anonymous, or the signed-in user
([Who the visitor is](#who-the-visitor-is)). The visitor must be an `IWebUser` node of the database. A
sign-in cookie that names a user the database does not have, such as one from before the database was
made again, reads as anonymous.

The URL is taken apart as the master admin, so a page that exists is told apart from one the
visitor may not read:

| The page or file is | The answer |
| --- | --- |
| published, and the visitor may read it | the page, or the file |
| unpublished, or marked deleted | as if it did not exist: the request goes on |
| one the visitor may not read, the visitor anonymous | a challenge: the login page of the default authentication scheme |
| one the visitor may not read, the visitor signed in | forbidden: 403, or the scheme's access-denied page |

With `RelatudeRequestOptions.LoginRedirect` set to `false`, or with no authentication scheme to
challenge with, a page the visitor may not read is answered as if it did not exist. A stored file
gets the answer its page gets.

Read the page in your own code through the request's stores, `RelatudeRequest.VisitorDB` for what
the visitor sees ([The request's stores](#the-requests-stores)). A read by id (`Get`, `TryGet`)
applies read access, as queries and relation ends do, so a node the visitor named by id, in a query
string for example, is found only if the visitor may read it.

#### Pages in languages

On a site with languages a page's version in each culture can have an address of its own, so its URL
names the culture, and the request reads in it. A URL that names none, such as `/`, reads the page in
its own culture: the signed-in user's preferred one when the page has a version in it, none when it
has a version in no culture, else the first culture it has a version in.
`RelatudeRequestOptions.CultureCode` replaces that rule
([Who the visitor is](#who-the-visitor-is)), and `RelatudeRequest.CultureCode` says what was chosen.

### Which route wins

- **Explicit routes win.** The content routes are catch-alls on `{**url}`, the lowest precedence, so
  `app.MapGet("/search", …)` answers `/search` even when a page has the address `search`.
- **Static files come first** when `UseStaticFiles()` runs before `UseRouting()`. A request for
  `/css/site.css` then never asks the database.
- **Everything else falls through** to the host's other routes, `MapFallback`, or a 404.
- **In Development** a page the database has that nothing renders does not fall through: it answers
  a 404 page naming the page, its type and the line that would render it, such as
  `.AddRendering(o => o.RenderRazorView<IArticle>("Article"))`. "/" with no site to show answers a
  500 page with the reason ([What "/" shows](#what-shows)). Elsewhere the
  first falls through and the second is the reason in plain text. Only GET and HEAD requests get them.
- **While the database opens**, Relatude.DB answers every request with a progress page.

`MapRelatudeWeb()` maps one route for each rendering system you added (`AddMvcRendering()`,
`AddRazorPagesRendering()`), and one more for stored files and `ResultTarget`s. Each route answers
only the URLs whose target it renders, so they never compete. It throws when `AddRelatudeWeb()` was
not called.

The URL is resolved during routing, the first time a route asks, and the answer is kept for the
rest of the request. Routing runs before the authentication middleware, so the routes read the
sign-in themselves first. Do not resolve content in a middleware of your own placed before
`UseRouting()`.

### Stored files

Images, video and downloads are served by the same routes as pages. Make their URLs with `GetUrl`:

```cshtml
@inject RelatudeRequest Current
<img src="@Current.GetUrl(Model.Picture)" alt="">
<img src="@Current.GetUrl(Model.Picture, new FileAdjustmentImage { Width = 400 })" alt="">
<video src="@Current.GetUrl(Model.Film)" controls></video>
```

- **Variants**, such as a resized image or a converted video, are made the first time they are
  requested ([Asset URLs](#181-asset-urls-files-variants-and-deeplinks)). One that takes a while,
  such as a frame of a video, answers a placeholder picture until it is made. The placeholder is not
  cached.
- **A picture of a video** is a frame: `GetUrl(Model.Film, new FileAdjustmentImage { Width = 800 })`
  gives the video's poster frame, else the frame a tenth of the way in.
- **Range requests** get `206 Partial Content`, which video and audio players need to seek. This
  works for files on local disk. A file on blob storage is sent whole.
- **Caching.** A file or a finished variant may be cached for 30 days. Its URL changes when the file
  does.
- **Read access.** A file of a page the visitor may not read gets the same answer as the page.

`RelatudeRequest.GetDynamicImageHtml(file, maxWidth, maxHeight, options)` writes a picture the browser
crops to whatever size the page shows it at, read as the visitor
([Pictures cropped in the browser](#pictures-cropped-in-the-browser)):

```cshtml
<div class="card-picture">
    @Current.GetDynamicImageHtml(Model.Picture, 1200, 1200)
</div>
```

### The video player

A `<video>` tag plays one file. The site's player plays a stored video with a quality the visitor
chooses and subtitles, in the language spoken or translated. `GetVideoPlayerHtml` writes it:

```cshtml
@Current.GetVideoPlayerHtml(Model.Film, new VideoPlayerOptions { Width = 800, Captions = true })
```

```html
<relatude-video src="/assets/…/film.mp4" width="800" captions>
    <video src="/assets/…/film.mp4" controls preload="none"></video>
</relatude-video>
```

The HTML is an element with a plain video inside, so nothing is converted as the page is made, and
the video plays anywhere the script does not run. HTML stored with the element, as an editor may
write it into a text, works the same when written with `Html.Raw`. In the browser a script makes a
player of each element: play, a scrubber, volume, full screen, a quality and subtitles. Its keys are
Space or K, the arrows, M, C and F.

| Option | Attribute | What it does |
|---|---|---|
| `Width` | `width` | The widest the player is, in CSS pixels. Left out, it fills the element it is in |
| `Poster` | `poster` | A picture's URL shown before it plays. Left out, the video's poster frame |
| `Autoplay` | `autoplay` | Starts by itself, without sound, as browsers allow nothing else |
| `Loop`, `Muted` | `loop`, `muted` | Plays again when it ends; starts without sound |
| `Captions` | `captions` | Subtitles on to begin with |
| `Title` | `title` | The video's name, for screen readers |

- **The script** is added to every HTML page that holds `<relatude-video`, before its last
  `</body>`. A page without one is sent as it is. To add it yourself, turn that off and write the
  tag: `builder.AddRelatudeWeb().ConfigureVideoPlayer(o => o.AddScript = false)`, then
  `@VideoPlayer.ScriptTag()` in the layout.
- **Read access.** The player asks the site for the video's data as the visitor. A video the
  visitor may not read is not found, and the plain video, which is refused too, is all there is.
- **Qualities** are MP4 versions smaller than the video itself: 360, 720 and 1080 pixels on the
  shorter side unless `o.Qualities` says otherwise. The database makes them when a player first asks,
  and each is offered once made. *Auto* picks by the player's size.
- **The poster** is the video's poster frame, made the same way and shown once made.
- **Scrubbing.** The scrubber shows the frame and the time where it is pointed at, and while it is
  dragged the frame there stands in the video's place at once, the video itself following a seek at
  a time and going to the very time when the drag ends. The frames are 120 across the video
  (`o.ScrubFrames`, 2 to 200, 0 for none), one animated WebP the database makes when a player
  first asks, with a quick one of its keyframes to show meanwhile. The player fetches them once
  someone is at it, not as the page loads.
- **Subtitles** are the video's transcript
  ([A stored recording's transcript](#a-stored-recordings-transcript)). A visitor never starts one:
  the player offers subtitles only for a video whose transcript the text analysis or your code has
  made.
- **Other languages.** With a translation service, the player offers the transcript in the
  languages of the site the request is in (the database's, when the site names none) and in the
  site's `SubtitleLanguages`. The first visitor to choose a language has the transcript translated
  into it, which is charged once for that video and language; everyone after gets the one kept.
  Only these languages can be asked for.
- **Heard in another language.** With a voice service on the license, the player has a choice of
  audio language too: the same languages, where there is a voice for them. The first visitor to
  choose one has [the voice-over](#a-recording-heard-in-another-language) made, charged once for
  that video and language, and it plays when it is ready. `o.Voices = false` leaves it out.
- **Its look** follows two CSS custom properties, `--relatude-video-accent` and
  `--relatude-video-bar`.
- **Its addresses** are under `/relatude.web` (`o.Path`): `video.js`, `video`, `video/subtitles`
  and `video/voice`.

### Options

#### A part of the site only

`MapRelatudeWeb` takes a route pattern. Combine it with a base path for the URLs, and the database
answers below `/site` while the rest of the application keeps every other path:

```csharp
builder.AddRelatudeDB(o => o.CreateUrlManager = _ => new DefaultUrlManager(new DefaultUrlManagerOptions { PrimaryBaseAddress = "/site" }));

app.MapRelatudeWeb("site/{**url}");
```

#### Finding content another way

`ContentResolver.Resolve` is the one place where a URL becomes content. Override it to find content
another way, such as an older URL scheme or links of your own. `base.Resolve` keeps the default,
and `Match(node)` gives any node its template or code default, as a URL would:

```csharp
using Relatude.DB.NodeServer;
using Relatude.DB.Web.Models;
using Relatude.DB.Web.Rendering;

// ?page=<page id> shows any published page to the shop's staff; everything else resolves by URL
public sealed class PageByIdResolver(IRelatudeDB relatude, ContentRenderingOptions options)
    : ContentResolver(relatude, options) {

    protected override ContentMatch? Resolve(HttpRequest request) {
        if (request.HttpContext.User.IsInRole("Staff")
            && Guid.TryParse(request.Query["page"].ToString(), out var id)
            && RequestOf(request.HttpContext).AdminDB.TryGet<IPage>(id, out var page)) {
            return Match(page);
        }
        return base.Resolve(request);
    }
}

// Program.cs, before or after AddRelatudeWeb()
builder.Services.AddSingleton<ContentResolver, PageByIdResolver>();
```

`ContentResolver` is a singleton, so an override keeps no state of its own. The protected
`RequestOf(http)` gives the request's `RelatudeRequest`, with the URL taken apart (`Url`), the node
read as the visitor (`Node`) and the request's stores. `Match` throws for a page whose template is
not made for its type, or when two templates or code defaults fit it equally
([Mistakes are caught early](#mistakes-are-caught-early)). The file a URL addresses is not resolved
here, so files are always found by URL.

#### Another router beside it

A site that also routes an older system maps its own transformer beside `MapRelatudeWeb()`. Let it
answer only URLs the database does not address. Then content, files included, always comes first,
and the two never answer the same URL:

```csharp
using Microsoft.AspNetCore.Mvc.Routing;
using Relatude.DB.Web;
using Relatude.DB.Web.Rendering;

// LegacyRouter is your own router for the older URLs
public sealed class LegacyRouting(RelatudeRequest current, ContentResolver content, LegacyRouter legacy) : DynamicRouteValueTransformer {
    public override async ValueTask<RouteValueDictionary> TransformAsync(HttpContext http, RouteValueDictionary values) {
        await current.AuthenticateAsync();   // routing runs before the authentication middleware
        var ours = content.GetContent(http) != null || content.GetFile(http) != null || content.IsDenied(http);
        return !ours && legacy.TryRoute(http, values) ? values : null!;   // null: no match
    }
}

// Program.cs
builder.AddRelatudeWeb().AddMvcRendering();
builder.Services.AddScoped<LegacyRouting>();
app.MapRelatudeWeb();
app.MapDynamicControllerRoute<LegacyRouting>("{**url}");
```

Call `AuthenticateAsync()` before you ask the resolver. Its answer is kept for the whole request, so
asking before the visitor is known would read every page as an anonymous visitor.

For a host that builds its routing from scratch, `MvcContentRouteTransformer.TrySetRouteValues` sets
the route values for MVC targets.

### An editing system on top

A site works as it is. An editing system on top, such as Relatude.CMS, changes what some requests
read by registering services the site layer asks for. Each is optional, and none is registered on a
site alone:

| Service | What it changes |
| --- | --- |
| `IRequestPreviews` | what a request previews (`RequestPreview`): unpublished versions read in place of the published ones, the time the site is read at, older versions of nodes. `VisitorDB` and `AdminDB` read so, and `RelatudeRequest.Preview` and the other `Preview…` members say what |
| `IRequestFileReader` | a user who may read the request's stored files besides its visitor, such as an editor's browser asking for a draft's picture. `FileDB` reads as that user then |
| `IFieldMarks` | which pages mark the fields they show ([chapter 46](#46-field-marks)) |
| `ITemplateCheck` | problems of template nodes the rendering checks do not know of, such as a template kind of the editing system's own |
| `IContentEditorLinks` | where the site's content is edited (`ContentEditorLink`: a name and an address), which the pages a site in Development shows when it has nothing to show link to ([Which route wins](#which-route-wins)) |

A page that reads through the request's stores needs no code of its own for a preview. Code that
reads through `IRelatudeDB` does not see one.

### Timing a page

Add `?rdebug=timer` to a page's URL to see what it costs. A panel at the page's top left shows the
time the request took, the store's queries, the nodes retrieved and the nodes not found in the
cache. Links on the page to the same site keep the parameter, so you can click on through the
site.

- It works for any GET answered with HTML, for any visitor, with nothing to configure:
  `AddRelatudeWeb()` adds it.
- The counts are the whole store's while the request runs. Two timed requests at once both show
  zeros, so time one page at a time.

## 42. What renders a page

Two things can say what renders a page: **code**, once per page type, or a **template** the page
names ([Templates](#templates)). A site can use either or both. Code is the simplest: one line per
type, and nothing in the database. Templates are for pages that choose between layouts.

For each request, the first of these that gives an answer renders the page:

1. **A selector.** Selectors see every request, in the order you add them
   ([below](#deciding-per-request-selectors)).
2. **The page's own template**, when it names one. It must be made for the page's type.
3. **The closest template or code default** for the page's type, with two rules for ties
   ([below](#both-together)).
4. **The view named after the type**, when `ViewPerType()` is on.
5. **Nothing.** The page is not rendered, and the request goes on to `MapFallback` or a 404.

The page's template is checked before the selectors run. A page whose own template is not made for
its type, or whose type two templates fit equally, fails the request even when a selector would
have rendered it ([Mistakes are caught early](#mistakes-are-caught-early)).

All of this is configured in `AddRendering(o => …)`, on one `ContentRenderingOptions` for the whole
application (namespace `Relatude.DB.Web.Rendering`). `AddRendering` may be called more than once,
and each call adds to the same options.

### Code decides: code defaults

A code default says what renders every page of a type that has no template:

```csharp
builder.AddRelatudeWeb()
    .AddMvcRendering().AddRazorPagesRendering()
    .AddRendering(o => o
        .RenderRazorView<IHomePage>("Home")             // Views/Shared/Home.cshtml
        .RenderRazorView<IArticle>()                    // no name: the type's, so Views/Shared/Article.cshtml
        .RenderMvcController<ISectionPage>("Section")   // SectionController.Index
        .RenderRazorPage<ILandingPage>("Landing")       // Pages/Landing.cshtml
        .RenderRazorView<IPage>("Default"));            // every other page
```

| Call | Renders the type with |
| --- | --- |
| `RenderRazorView<IArticle>()` | the view `Article`: the type's name without its `I` |
| `RenderRazorView<IArticle>("ArticleWide")` | the view `ArticleWide` |
| `RenderRazorView<IProductPage>(p => p.InStock ? "Product" : "SoldOut")` | a view chosen per page, or none for `null` |
| `RenderMvcController<INewsList>("News")` | `NewsController.Index`; `("News", "List")` for another action |
| `RenderRazorPage<ILandingPage>("Landing")` | `Pages/Landing.cshtml` |
| `RenderResult<IFeedPage>((http, feed) => Results.Text(…))` | any `IResult`: JSON, a Blazor component, a file ([chapter 44](#44-any-iresult-blazor-json-and-the-rest)) |
| `Render<ICampaign>(c => c.Live ? new RazorViewTarget("Live") : new RazorViewTarget("Teaser"))` | any target, chosen per page |

A default covers its type and every type derived from it. The closest type wins:

```text
IPage ◄── IArticle ◄── INews        RenderRazorView<IPage>("Default")
                                    RenderRazorView<IArticle>()

an INews         → "Article"     IArticle is one step up, IPage two
an IProductPage  → "Default"     only the IPage default covers it
```

A second default for the same type replaces the first. A default that decides per page and returns
`null` leaves that page unrendered. Code defaults work for any content type with an address, not
only pages; templates are for pages alone.

`ViewPerType()` suits sites where every type has a view named after it. Content that nothing else
renders gets that view, so an `IFaqPage` renders with `FaqPage`. It is off by default, and needs
`AddMvcRendering()`.

### The page decides: templates

Templates need no code. A template renders by its kind: a view template renders its view, a
controller template its action, and a Razor Page template its page ([Templates](#templates)). A
kind of your own renders as you say ([below](#a-template-kind-of-your-own)). A page without a
template gets the template made for its type: the one whose `NodeTypes` is closest to the page's
type, chosen the same way as code defaults.

So when every page of a type looks the same, one template for the type is enough. To let a page
choose, make more than one template for the type. A page must then choose, since neither template is
closer than the other:

```text
templates "article" and "article-wide", both for IArticle

an IArticle with Template = "article-wide"   → ArticleWide.cshtml
an IArticle with Template = "article"        → Article.cshtml
an IArticle with no template                 → error: both fit equally, so the page has to choose
```

The store refuses to save such a page without a template, so whoever saves it sees the problem, not
visitors. The check applies when a page is updated, not when it is inserted, so code that inserts
pages should set their template in the insert.

### Both together

A page without a template of its own gets the closest template or code default. Two rules settle
ties:

- **A template wins over a code default that is just as close.** A type can be taken over by making
  a template for it, with no change to the code.
- **A template made for no types comes last**, after every code default. It is the layout for
  whatever nothing else covers.

```text
IPage ◄── IArticle ◄── INews        code:       RenderRazorView<IArticle>()      for IArticle
                                    templates:  "news"                           for INews
                                                "fallback"                       for no type

an INews         → template "news"        the closest
an IArticle      → RenderRazorView        the only one for IArticle itself
an IProductPage  → template "fallback"    nothing closer; a template for no type is last
                                          (with RenderRazorView<IPage>("Default") added: "Default")
```

### Deciding per request: selectors

A selector looks at the request before anything else, for every page. The first selector that
returns a target wins. Return `null` to pass the page on:

```csharp
.AddRendering(o => o
    .Select((http, m) => http.Request.Query["view"] == "print" && m.Content is IArticle ? new RazorViewTarget("ArticlePrint") : null)
    .Select((http, m) => http.Request.Query["format"] == "json" ? new ResultTarget((_, c) => Results.Json(new { c.Content.Name })) : null))
```

Print views, A/B tests and a theme per site all start here. A selector that needs a service takes it
from `http.RequestServices`.

A selector is also how code overrides a template, and the only way a plain `ITemplate` renders. It
tells templates apart by name or id:

```csharp
.AddRendering(o => o
    // every page with the template "Campaign": a Blazor component
    .Select((http, m) => m.Template?.Name == "Campaign"
        ? new ResultTarget((_, c) => new RazorComponentResult<CampaignPage>(new { Content = c.Content }))
        : null)
    // per page: a long article gets another view; null leaves the page to its template
    .Select((http, m) => m.Template?.Name == "Article" && m.Content is IArticle { Body.Length: > 20_000 } ? new RazorViewTarget("ArticleLong") : null))
```

A template's name is data and may change. For a template that always renders the same way, a kind of
its own is sturdier.

### A template kind of your own

A site adds a kind of template by deriving from `ITemplate` and saying what renders it. Register the
interface with the site's other content types, and templates of the new kind are created like the
built-in ones:

```csharp
public interface IJsonTemplate : ITemplate {
    string Fields { get; set; }
}

.AddRendering(o => o.TemplateKind<IJsonTemplate>(t =>
    new ResultTarget((http, m) => Results.Json(new { m.Content.Id, m.Content.Name, fields = t.Fields }))))
```

Kinds of your own are asked in the order you add them, before the built-in view, controller and
Razor Page kinds, so a kind derived from one of those renders as you say.

### Mistakes are caught early

A wrong setup shows up before a visitor sees it: when a page is saved, and in the log when the site
starts or a template changes.

| Problem | Saving the page | The log at start | A request |
| --- | --- | --- | --- |
| a page's template is not made for its type | refused | | error |
| a page has no template, and two templates fit its type equally | refused | a note | error |
| two code defaults fit a type equally (a type with two base types) | refused | error | error |
| a plain template, and no selector to render it | | error, when there are no selectors | error |
| a template or code default names a view, action or Razor Page that does not exist | | error | the framework's error |
| a template lists a type that is not in the datamodel | | warning | |
| a code default is for a type that is not in the datamodel | | warning | |

The log also reports a target whose rendering system was not added, and a controller action with
attribute routing ([chapter 43](#43-mvc-views-controllers-and-razor-pages)). A code default that
decides per page names nothing in advance, so the log cannot check it. The check runs when the
database opens and again whenever a template is saved; its entries come from the logger category
`Relatude.DB.Web.Rendering.TemplateCheckService`. `TemplateCheck.Run(store, options, services)`
runs it on demand, for a health check or a test.

### The targets

Every decision above ends in a target, which names the code that renders the page:

| Target | Needs | What renders |
| --- | --- | --- |
| `RazorViewTarget("Article")` | `AddMvcRendering()` | the view, with the page as its model and no controller of your own |
| `MvcControllerTarget("News", "Index")` | `AddMvcRendering()` | the action, which gets the page through `[FromContent]` |
| `RazorPageTarget("/Landing")` | `AddRazorPagesRendering()` | the Razor Page, which gets the page through `[FromContent]` |
| `ResultTarget((http, match) => IResult)` | nothing more | the `IResult` the code returns |

The `Render…` shorthands and the template kinds make targets for you. A selector returns one itself.
A target whose rendering system was not added is not rendered.

## 43. MVC views, controllers and Razor Pages

### Views

A view renders the page directly, with the page as its model and no controller of your own. MVC
finds it by name in `Views/Shared`, or by a full path such as `~/Views/Pages/Article.cshtml`. The
model is the page as the visitor reads it, typed as its own interface, so `@model IArticle` fits
every page rendered as an `IArticle`, a derived `INews` too. Other services come with `@inject`,
such as `@inject RelatudeRequest Current` for the visitor's store.

```cshtml
@* Views/Shared/Article.cshtml, from RenderRazorView<IArticle>() or a view template *@
@using BikeShop.Relatude.Models
@model IArticle

<article>
    <h1>@Model.Name</h1>
    <p class="intro">@Model.Intro</p>
    @Html.Raw(Model.Body)
</article>
```

Put the namespaces the views share in `Views/_ViewImports.cshtml`:

```cshtml
@using BikeShop.Relatude.Models
@using Relatude.DB.Web
@using Relatude.DB.Web.Models
@addTagHelper *, Microsoft.AspNetCore.Mvc.TagHelpers
@addTagHelper *, Relatude.DB.Web
```

### Controllers

Use a controller when a page needs more than a view: query parameters, a model built from several
queries, a form. The action gets the page through `[FromContent]`, and other parameters bind as
usual.

```csharp
using Microsoft.AspNetCore.Mvc;
using BikeShop.Relatude.Models;
using Relatude.DB.Web;
using Relatude.DB.Web.Rendering;

// from RenderMvcController<INewsList>("News") or a controller template
public class NewsController(RelatudeRequest current) : Controller {
    public IActionResult Index([FromContent] INewsList list, int page = 0) {
        var articles = current.VisitorDB.Query<IArticle>().Page(page, list.PageSize).Execute();
        return View(new NewsListModel(list, [.. articles], articles.TotalCount));
    }
}

public record NewsListModel(INewsList List, IArticle[] Articles, int TotalCount);
```

The controller is reached through the page's URL, not a route of its own. Leave out `[Route]` and
`[ApiController]`: an action with attribute routing cannot be reached this way.

`[FromContent]` (namespace `Relatude.DB.Web.Rendering`) binds the request's page. A parameter of type
`ContentMatch` gets the page with its template and culture ([chapter 45](#45-reading-the-content)).
The parameter is `null` when the page is not of the parameter's type. MVC does not validate what it
binds, as validation would follow every relation of the page. Model validation of the action's other
parameters works as usual.

### Razor Pages

A Razor Page is named by its path below `Pages/`. Its handler gets the page through `[FromContent]`
([Controllers](#controllers)), and the `@page` directive needs no route of its own.

```csharp
// Pages/Landing.cshtml.cs, from RenderRazorPage<ILandingPage>("Landing") or a Razor Page template
using Microsoft.AspNetCore.Mvc.RazorPages;
using BikeShop.Relatude.Models;
using Relatude.DB.Web.Rendering;

public class LandingModel : PageModel {
    public ILandingPage? Landing { get; private set; }

    public void OnGet([FromContent] ILandingPage? page) => Landing = page;
}
```

```cshtml
@* Pages/Landing.cshtml *@
@page
@model LandingModel

<h1>@Model.Landing?.Headline</h1>
```

`RenderRazorPage<ILandingPage>("Landing")` and `"/Landing"` both name `Pages/Landing.cshtml`. The
page also keeps the route Razor Pages gives it, `/Landing`. Requested there it gets whatever
content that URL addresses, usually none, so `[FromContent]` binds `null`. Handle that case, as
above, or answer `NotFound()` from the handler.

A Razor Page, and a Blazor component, reads its `@using` lines inside the site's namespace, where
`Relatude` means `BikeShop.Relatude`. Write them with `global::`, as in
`@using global::Relatude.DB.Web.Rendering`, or rely on the global usings the package adds
([Good to know](#registering-content-types)).

## 44. Any IResult: Blazor, JSON and the rest

A `ResultTarget` returns any `IResult`, so it needs neither MVC nor Razor Pages. Use it for JSON to
a headless client, a file, a template engine of your own, or a Blazor component rendered on the
server.

```csharp
builder.AddRelatudeWeb()
    .AddRendering(o => o
        // JSON for a headless client: a projection, never the node itself
        .RenderResult<IApiPage>((http, page) => Results.Json(new { page.Id, page.Name }))
        // RSS, through a class of the site's own
        .RenderResult<IFeedPage>((http, feed) => Results.Text(FeedWriter.Rss(feed), "application/rss+xml")));
```

Serialize a projection, never the node itself. A node's relations are enumerable, so a serializer
handed the node would walk into every related node, and on through theirs.

### Blazor

A Blazor component renders a page through `RazorComponentResult`. The component is a plain one,
with no `@page`, and gets the page through a parameter named `Content`:

```razor
@* Components/ArticlePage.razor *@
@using BikeShop.Relatude.Models
<PageTitle>@Content.Name</PageTitle>
<h1>@Content.Name</h1>
@((MarkupString)Content.Body)
<LikeButton ArticleId="@Content.Id" @rendermode="InteractiveServer" />

@code {
    [Parameter] public IArticle Content { get; set; } = default!;
}
```

```csharp
using Microsoft.AspNetCore.Http.HttpResults;   // RazorComponentResult

builder.Services.AddRazorComponents().AddInteractiveServerComponents();

builder.AddRelatudeWeb()
    .AddRendering(o => o
        .RenderResult<IArticle>((http, article) => new RazorComponentResult<ArticlePage>(new { Content = article })));

app.UseAntiforgery();                           // MapRazorComponents needs it, even for static pages
app.MapRazorComponents<App>().AddInteractiveServerRenderMode();
app.MapRelatudeWeb();
```

Two rules keep this working:

- **Render content pages statically, with interactive islands inside them.** The page is found from
  the request, which exists only while the component renders on the server. Put interactive parts in
  child components with their own `@rendermode`, like `LikeButton` above.
- **Never pass a node into an interactive component.** Its parameters are serialized to the browser
  or the circuit, and a node's relations would pull in every related node. Pass an id or a small
  projection. Once the component runs interactively there is no request, so it reads what it needs
  through `IRelatudeDB` or a service of its own, not through `RelatudeRequest`.

`RazorComponentResult` renders the component as a whole document, outside the host's `App.razor`,
`Routes.razor` and layout. The component, or a layout component it wraps itself in, must produce
the `<html>` and `<head>` it needs, and the Blazor script when it has interactive parts.

A `@page "/"` in the host's own Blazor pages hides the site's home page, since a literal route beats
the content routes' catch-all. So does any `@page` whose route matches the URL of a page.

## 45. Reading the content

The page is found once per request and shared with everything that asks for it:

| Where | How |
| --- | --- |
| an action or a page handler | a `[FromContent] IArticle article` parameter, or `[FromContent] ContentMatch match` for the template and culture too |
| a view, a layout, a tag helper: anywhere with an `HttpContext` | `Context.GetContent<IArticle>()`, or `Context.GetContentMatch()` (namespace `Relatude.DB.Web.Rendering`) |
| a service | inject `RelatudeRequest` and read `Content`, or `Render` for the target too |

All of them give `null` when the request has no page. `[FromContent]` and `GetContent<T>()` also
give `null` for a page of another type. The page is read as the visitor, so it is `null` too for a
page the visitor may not read.

The first of them to ask resolves the URL, and the answer is kept for the request. Ask after the
visitor is known: in a middleware, place it after `UseAuthentication()`, or call
`await current.AuthenticateAsync()` on the `RelatudeRequest` first. Asked earlier, the page is read
as an anonymous visitor for the rest of the request.

A shared layout reads the page for its title, whichever view renders the body:

```cshtml
@* Views/Shared/_Layout.cshtml *@
@using Relatude.DB.Web.Models
@using Relatude.DB.Web.Rendering
@{
    var page = Context.GetContent<IPage>();
    var title = page?.MetaTitle is { Length: > 0 } metaTitle ? metaTitle : page?.Name;
}
<title>@(title ?? "Bike shop")</title>
<meta name="description" content="@page?.MetaDescription">
```

| `ContentMatch` | Holds |
| --- | --- |
| `Content` | the page, as `IItem` |
| `Template` | its template, the one it names or one found by its type; `null` when it has none |
| `TemplateByType` | `true` when the template was found by type rather than named by the page |
| `TypeDefault` | the target its code default gave, or the view `ViewPerType()` names, when it has no template; else `null` |
| `CultureId`, `CultureCode` | the culture the URL named, such as `nb-NO`; empty for a URL that names none |

A URL that names no culture, such as `/`, is still read in a culture: the page's own
([Pages in languages](#pages-in-languages)). `RelatudeRequest.CultureCode` is the culture the request
reads in, whichever way it was chosen.

`ContentMatch` says what renders the page by default. What actually renders it, after the
selectors, is `RelatudeRequest.Render`: a `ContentRender` of the match and its `Target`.

MVC does not validate a page bound with `[FromContent]`, since validation would follow every
relation of the page and read every related node.

Read everything else the page shows through the request's stores, as the visitor
([The request's stores](#the-requests-stores)): relation ends of the page are read as the visitor
already, and `current.VisitorDB` queries apply the visitor's read access and culture.

## 46. Field marks

A view can say where it shows each field. The element that shows a field's value gets the attribute
`data-relatude-field`, which names the node and the property. A marked element is that field
whatever its text, so a formatted price or date, a value with no text of its own, or two fields with
the same value are told apart surely. An editing system's preview reads the marks to find the field
a click lands on: Relatude.CMS's opens that field in its editor.

On Relatude.DB.Web alone nothing is written. A page is marked only when a layer above asks for the
marks for that request (`IFieldMarks`, [An editing system on top](#an-editing-system-on-top)), so
visitors get the HTML as it would be without them, and marking costs a site nothing until then.

### Marking fields in views

Register the tag helper (`@addTagHelper *, Relatude.DB.Web`) and mark the elements:

```cshtml
<h1 relatude-for="() => Model.Name">@Model.Name</h1>
<p class="price" relatude-for="() => Model.Price">@Model.Price.ToString("N0") kr</p>
<span class="badge" relatude-for="() => Model.InStock">Sold out</span>

@foreach (var article in articles) {
    <a href="@Current.GetUrl(article)" relatude-for="() => article.Name">@article.Name</a>
}
@foreach (var spec in Model.Specifications) {
    <dd relatude-for="() => spec.Value" relatude-in="Model.Specifications">@spec.Value</dd>
}
<a href="@item.Url" relatude-node="item.Id" relatude-property="Name">@item.Name</a>
```

Inner nodes can hold inner nodes. Mark a field of one with the `Embedded<T>` it is read from, which
knows the inner nodes down to it, and mark a list's container with the list itself, so there is
something to point at and add to even when the list is empty:

```cshtml
<div class="blocks" relatude-node="Model" relatude-property="Blocks">
    @foreach (var block in Model.Blocks.OfType<ColumnsBlock>()) {
        <h2 relatude-for="() => block.Heading" relatude-in="Model.Blocks">@block.Heading</h2>
        <div class="columns" relatude-for="() => block.Columns" relatude-in="Model.Blocks">
            @foreach (var column in block.Columns) {
                <p relatude-for="() => column.Text" relatude-in="block.Columns">@column.Text</p>
            }
        </div>
    }
</div>
```

| Attribute | What it says |
|---|---|
| `relatude-for` | The property the element shows, as an expression. The node is whatever the property is read from: the view's model, a loop variable, or a node reached from either. A view naming a property that is gone does not compile. An embedded property marks the list itself. |
| `relatude-in` | With `relatude-for`, for a property of an inner node: the `Embedded<T>` the inner node is from, the holder's, or an inner node's for one it holds. |
| `relatude-node`, `relatude-property` | A node, as itself or its id, and the name of its property, for a view model that holds only the id. |

The tag helper writes `data-relatude-field` only on the pages whose marks are asked for. A
`relatude-for` expression that reads no property, such as `() => Model`, throws on every page, so
the mistake shows at once. `RelatudeField.IsShown(Context)` tells a view whether the page is marked.
A picture written with `RelatudeRequest.GetDynamicImageHtml` is marked as the field it shows.

Code that writes HTML itself marks with `RelatudeField.Attribute` (namespace `Relatude.DB.Web`),
which gives the attribute with a space before it, or an empty string on a page that is not marked.
`RelatudeField.ValueOf` gives the value alone, or null:

```csharp
html.Append("<h3").Append(RelatudeField.Attribute(http, () => article.Name)).Append('>');
html.Append("<a").Append(RelatudeField.Attribute(http, page.Id, "Name")).Append('>');
```

### The marks' values

A site built another way, such as a page rendered by a script, writes the attribute itself. Its value
names the field:

| Value | The field |
|---|---|
| `Headline` | A property of the page's own node |
| `7e1a0001-5eed-4c0d-9a11-000000000001/Name` | A property of another node, by its id |
| `7e1a0001-…/Specifications/d2f0…/Value` | A property of an inner node: the holder, the embedded property, the inner node's id |
| `7e1a0001-…/Blocks/9c41…/Columns/03be…/Text` | A property of an inner node's inner node: each step down an embedded property and an inner node in it |
| `7e1a0001-…/Specifications` | An embedded list, marked whole |

A value of an odd number of parts leaves the node out and is the page's own node's (`Headline`,
`Specifications/d2f0…/Value`); an even number names the node first. Ids are Guids and properties
are code names. A field is named at most eight inner nodes deep (`RelatudeField.MaxDepth`). A page
rendered in the browser that moves to another page without loading says which node it shows now with
`data-relatude-page` on any element (`""` for a page of no node).

### Marks and the rest of the page

**Lists.** Mark a list whole on the element holding its items. Where a list is empty, show something
to point at on marked pages alone:

```cshtml
@if (Model.Specifications.Any() || RelatudeField.IsShown(Context)) {
    <dl class="specs" relatude-for="() => Model.Specifications">
        @foreach (var spec in Model.Specifications) { … }
        @if (!Model.Specifications.Any()) {
            <dd class="empty-note">No specifications yet</dd>
        }
    </dl>
}
```

**Values shown twice.** A value shown in several places, such as a page's name in the breadcrumbs and
its heading, is several marks of one field. Mark each place.

**Caches.** A cache that keeps parts of a page must tell marked pages apart, or a part made for a
marked page reaches visitors with its marks:

```cshtml
<cache vary-by="@RelatudeField.IsShown(Context)">
    <partial name="_Menu" />
</cache>
```

## 47. HTML utilities

`Relatude.DB.Web.Html` has a forward-only HTML scanner and a rewriter built on it. Neither builds a
DOM or allocates per token, so both are cheap enough to run on every response. The rewriter copies
the document through unchanged apart from what a handler replaces, so hand-tuned markup such as an
email's keeps its casing, odd attributes and conditional comments.

### Reading

```csharp
using Relatude.DB.Web.Html;

var images = 0;
var reader = new HtmlReader(html);
while (reader.Read()) {
    if (reader.Kind == HtmlTokenKind.StartTag && reader.Name.Equals("img", StringComparison.OrdinalIgnoreCase)) images++;
}
```

`HtmlReader` is a `ref struct` over a `ReadOnlySpan<char>`. Each call to `Read()` moves to the next
token, which has:

- a `Kind`: `Text`, `StartTag`, `EndTag`, `Comment`, `Doctype`, `CData` or `ProcessingInstruction`;
- its `Name`, its source text `Raw`, its `Start` and `End` offsets, `IsSelfClosing` and
  `CommentData`;
- for a start tag, `Attributes`, which `foreach` lists with their `Name`, `Value` (still
  entity-encoded) and `Quote`.

The bodies of `script`, `style`, `textarea` and `title` are read as text.

### Rewriting

`HtmlRewriter.Rewrite` copies HTML through and splices in only what a handler changes. A handler can
rewrite attribute values, insert markup before a tag, and replace text. `Rewrite` is generic over
the handler, so a handler written as a `struct` costs no virtual calls; a class works too.

```csharp
// adds a campaign to every external link in an article body
sealed class CampaignLinks(string campaign) : IHtmlRewriteHandler {
    public string? RewriteAttribute(ReadOnlySpan<char> tag, ReadOnlySpan<char> attribute, ReadOnlySpan<char> value) =>
        tag.Equals("a", StringComparison.OrdinalIgnoreCase)
        && attribute.Equals("href", StringComparison.OrdinalIgnoreCase)
        && value.StartsWith("https://")
            ? string.Concat(value, value.Contains('?') ? "&amp;" : "?", "utm_campaign=", campaign)
            : null;                                    // null leaves the value as it is

    public string? InsertBefore(ReadOnlySpan<char> tag, bool isEndTag) => null;
}

var html = HtmlRewriter.Rewrite(article.Body, new CampaignLinks("spring"));
```

| Member | Does |
| --- | --- |
| `IHtmlRewriteHandler.RewriteAttribute` | a new value for an attribute, or `null` |
| `IHtmlRewriteHandler.TryWriteAttribute` | the same, written into an `HtmlValueWriter` without allocating (optional) |
| `IHtmlRewriteHandler.InsertBefore` | markup to insert before a start or end tag, or `null` |
| `IHtmlRewriteHandler.OnText`, `RewriteText` | see or replace text, still entity-encoded, outside `script`, `style`, `textarea` and `title` (optional) |
| `HtmlRewriteOptions` | `RewriteInsideConditionalComments` (on) and `MaxConditionalDepth` (4), for Outlook's conditional comments in email |
| `HtmlRewriter.ToText(html)` | the visible text: tags stripped, the bodies of `script`, `style`, `textarea` and `title` dropped, whitespace collapsed, entities decoded |
| `HtmlEntities.Encode`, `Decode` | escape the five HTML special characters; decode numeric and common named entities, leaving unknown ones as written |

A new attribute value is HTML source, as the value it replaces was: the writer escapes only what
would end the attribute (a quote, or for an unquoted value whitespace and `>`), so write `&` as
`&amp;`, as the example does. Markup from `InsertBefore` and text from `RewriteText` are written
exactly as given, so encode anything a user supplied with `HtmlEntities.Encode` first.

`HtmlRewriter.ToText` suits search snippets and meta descriptions:

```csharp
var text = HtmlRewriter.ToText(article.Body);
article.MetaDescription = text.Length > 160 ? text[..157] + "…" : text;
```

### Adding markup to a page

`HtmlInjector.InsertBeforeLastBodyEnd(html, markup)` (namespace `Relatude.DB.Web`) puts markup just
before a page's last `</body>`, as the reader sees the page, so a `</body>` in a script or a comment
does not count. It answers `null` for a page with none.

`HtmlInjectionStream` does the same to a response as it is written. Wrapped round the response body
in a middleware, it holds a 200 page that is HTML in UTF-8 and not compressed, up to 16 MB, and
writes it out with the markup in it and a `Content-Length` to match. Anything else, an image, JSON,
a redirect, a compressed or a very large page, goes through untouched. With `everyPage: true` a 404
or an error page gets the markup too. The markup is asked for as the page is written, so it can say
what the request found out. The request timer ([Timing a page](#timing-a-page)) adds its panel this
way:

```csharp
using Microsoft.AspNetCore.Http.Features;
using Relatude.DB.Web;

app.Use(async (http, next) => {
    var body = http.Features.Get<IHttpResponseBodyFeature>()!;
    var injecting = new HtmlInjectionStream(body.Stream, http.Response, "<script src=\"/js/chat.js\" async></script>");
    var feature = new StreamResponseBodyFeature(injecting, body);
    http.Features.Set<IHttpResponseBodyFeature>(feature);
    try {
        await next(http);
        await feature.CompleteAsync();
        await injecting.CompleteAsync(http.RequestAborted);   // writes the held page
    } finally {
        http.Features.Set(body);
    }
});
```

---

## 48. Search engines and AI

Each site has one settings node, `ISiteMeta` (made the first time it is asked for; no page, language or versions),
and Relatude.DB.Web serves from it what search engines and AI read. Nothing to configure for a site to get it. An editing system, such as Relatude.CMS, edits the
settings; on Web alone they are a node like any other:

```csharp
var meta = SiteMeta.Of(db)!;                       // the store's Meta, kept by AddRelatudeWeb()
var admin = db.Context.Admin().Create();
var settings = admin.Get<ISiteMeta>(meta.Ensure(siteId).Id);
settings.BlockAiTraining = true;
settings.TitleTemplate = "{page} – {site}";
admin.Update(settings);                            // in force at once
```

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

### Whether a site is indexed

It is one rule (`SiteIndexing.Of(http)`): only in the Production environment, with the
site's `AllowIndexing` on, for a request that previews nothing, at the site's primary domain (a site with no domain:
at any host). Staging, localhost, Azure's own host name and secondary domains are never indexed, and say so in an
`X-Robots-Tag: noindex, nofollow` header, a robots meta tag and robots.txt. A site's code can have the last word:

```csharp
builder.AddRelatudeWeb().ConfigureSiteMeta(o => o.Indexable = (http, verdict) => verdict.Indexed && !http.Request.Host.Host.EndsWith(".test"));
```

### Head tags

For a page the content resolver rendered, the tags its head lacks are added before `</head>` as the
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

### The sitemap on a large site

It is kept as files in the database's storage, a file for each 10,000 internal ids, so a
page never changes file. A write of a page marks its file stale, a page whose address changed marks the files of the
pages below it, and a loop writes one stale file again every few seconds; a sweep of page ids every few minutes catches
pages a release or an expiry shows or hides. Nothing is kept or runs until the sitemap is first asked for. On a
database of 390,000 pages a file of 10,000 is made in under a second, and served from storage in a few milliseconds.

### Turning it off

Each part has a switch on the site's settings (robots.txt, sitemap, the noindex header, head tags,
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

---

## 49. Objects in a text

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

---

## Where to look when this manual runs out

Relatude.DB is open source, and its public types are commented. When this manual does not
answer a question, or does not match your build, start with these files in the
[repository](https://github.com/Relatude/Relatude.DB):

| Topic | Where |
|---|---|
| Attributes | `src/Relatude.DB.NodeStore/Nodes/Attributes.cs` |
| How the datamodel is built from your types | `src/Relatude.DB.NodeStore/Datamodels/BuildUtils.cs` |
| Relations, `Reference<T>` and `References<T>` | `src/Relatude.DB.NodeStore/Nodes/Relation.cs`, `Reference.cs`, `References.cs` |
| Every query method | `src/Relatude.DB.NodeStore/Query/IQueryOfNodes.cs` |
| The store and transactions | `src/Relatude.DB.NodeStore/Nodes/NodeStore.cs`, `Transaction.cs` |
| A working model | `src/Relatude.DB.NodeStore/Demo/Models/DemoArticle.cs` |
| Server wiring and the admin UI | `src/Relatude.DB.NodeServer/`, `src/Relatude.DB.UI/` |
| The command line tool | `src/Relatude.DB.Console/`, or run `relatude help all` |
| GraphQL endpoints | `src/Relatude.DB.GraphQL/` |
| AI and Relatude Services | The interfaces in `src/Relatude.DB.DataStore/` (`AI/`, `Imaging/`, `FileToText/`, `Translation/`, `Voice/`, `IPLookup/`, `SMS/`, `Email/`); the hosted services' clients in `src/Relatude.DB.Providers/` |
| Tasks, jobs and the scheduler | The task queue and `TaskRunner<T>` in `src/Relatude.DB.DataStore/Tasks/`; jobs and schedules in `Tasks/Scheduling/`; the built-in jobs in `src/Relatude.DB.DataStoreLocal/DataStores/DataStoreLocal.Jobs.cs` |
| Websites (Relatude.DB.Web) | `src/Relatude.DB.Web/Web/`: the setup calls in `WebExtensions.cs` and `Rendering/RenderingExtensions.cs`, the page model in `Models/`, the request in `RelatudeRequest.cs`, rendering in `Rendering/`, files answered in `FileHandler.cs` |

For measured performance, see the [vector index benchmarks](vector-matrix.html): the three vector
engines compared by corpus size and cache budget, with throughput, recall, restart cost and memory.
