# Data modelling reference

Full detail on declaring node types, properties, embedded data, references and relations. `SKILL.md` has the summary; this file is the authority.

## Contents

- [Namespaces to import](#namespaces-to-import)
- [Type-level attributes](#type-level-attributes)
- [Scalar property attributes](#scalar-property-attributes)
- [Marker properties](#marker-properties)
- [Node names: IName](#node-names-iname)
- [What lives in NodeMeta](#what-lives-in-nodemeta)
- [Writing meta: UpdateMeta](#writing-meta-updatemeta)
- [Geo coordinates](#geo-coordinates)
- [Files](#files)
- [Embedded data](#embedded-data)
- [References — lightweight pointers](#references--lightweight-pointers)
- [Relations — the graph edges](#relations--the-graph-edges)
- [How an editor shows nodes a property holds: Display](#how-an-editor-shows-nodes-a-property-holds-display)
- [Validation the model builder enforces](#validation-the-model-builder-enforces)
- [Native types you must not redefine](#native-types-you-must-not-redefine)

## Namespaces to import

```csharp
using Relatude.DB.Common;         // FileValue, GeoCoordinate, IdKey
using Relatude.DB.Datamodels;     // NodeMeta, RevisionType, NodeName
using Relatude.DB.Native.Models;  // IName, ISystemUser
using Relatude.DB.Nodes;          // attributes, relation bases, Reference, References, EmbeddedMap
```

## Type-level attributes

### `[Node]`

Optional on interfaces, classes, records and structs. Everything on it is opt-in tuning.

```csharp
[Node(
    Id = "6a1d9f2e-0b41-4c8a-9d7b-3f2c5e8a1b40", // stable type id, survives renames
    TextIndex = BoolValue.True,                   // include in the BM25 index
    SemanticIndex = BoolValue.False,              // skip the vector index
    TextIndexBoost = 1.5
)]
public interface IOrganizer { /* ... */ }
```

- `BoolValue` is tri-state: `Default` (engine decides), `True`, `False`.
- Also accepts `MinNoInstances` / `MaxNoInstances`, enforced at write time on the count of nodes of the type *and its descendants* (see "Validation happens on write").
- `Abstract = true`: no node is ever of the type itself, only of the types inheriting from it (a base such as a CMS's `IPage`). An `abstract class` is abstract without saying so and needs no public constructor. `InnerNode = true`: a node of the type only lives inside another node's embedded property (a page's block). The store refuses an insert of either on its own, a new inner node of an abstract type, and a change of a node to either (`NodeTypeConstraintException`; `ValueConstraintException` for the inner node); nodes stored before the type was marked stay and can be updated. Each is the type's own, not inherited; read as `NodeTypeModel.IsAbstract` / `IsInnerNode`, overridable per database, out of the store's checksum (changing them rebuilds nothing). The admin UI and GraphQL leave inner node types out of queries, and GraphQL has no create mutation for an abstract type.
- **Without `Id`, the type id is a hash of the full type name.** Rename the type or move its namespace and the engine sees a brand-new type with no data. Pin ids at project start.

### `[Relation]`

```csharp
[Relation(
    Id = "9f4e2c11-77a3-4d5e-8b21-0c6f9a3e7d54",
    DisallowCircularReferences = true,  // enforce acyclicity on self-referential relations
    WriteAccess = NodeConstants.UserGroupAdminsString // who may link, a user group's id; left out, whoever may edit either node
)]
public class VenueTree : OneToMany<IVenue, IVenue> {
    public class Parent : One { }
    public class Children : Many { }
}
```

- `WriteAccess` is the group it takes to link, unlink and reorder through the relation, besides edit access to one of the two nodes. For links that give something away; the engine's own memberships (`UsersToGroups`, `GroupsToGroups`) are the administrators' by it. Links that go with a deleted node do not take it. Set it on the relation: `WriteAccess` on a `[RelationProperty]` is not checked, and the store logs a warning at open. Out of the store's checksum (changing it rebuilds nothing). A database can override it, with the empty id for no group (`DatamodelOverrides.Relations`, the relation's form in the datamodel editor).

Also accepts `SourceTypes` / `TargetTypes` as full type-name strings, but the generic parameters already carry that information — you rarely need them.

### `[Exclude]`

On a type or a property, tells the datamodel to skip it.

### `[FormerProperty]`

On a node type (`AllowMultiple`): `[FormerProperty("<old property id>", nameof(Member))]` reads values its nodes stored under a property the type no longer has as the member named, a property of its own or one it inherits. Its use is moving a type's own `Name` or `Title` onto `IName` without losing what is stored; see [Node names](#node-names-iname).

## Scalar property attributes

Declaring a property with no attribute at all works — the engine infers a property model from the CLR type. Attributes exist to add indexing, validation, faceting and search behaviour.

| CLR type | Attribute |
|---|---|
| `string` | `[StringProperty]` |
| `string` (rich text) | `[HtmlProperty]` — a `[StringProperty]` pre-set to `StringType = HTML` |
| `int` / enum | `[IntegerProperty]` |
| `long` | `[LongProperty]` |
| `double` | `[DoubleProperty]` |
| `float` | `[FloatProperty]` |
| `decimal` | `[DecimalProperty]` |
| `bool` | `[BooleanProperty]` |
| `Guid` | `[GuidProperty]` |
| `DateTime` | `[DateTimeProperty]` |
| `DateTimeOffset` | `[DateTimeOffsetProperty]` |
| `TimeSpan` | `[TimeSpanProperty]` |
| `GeoCoordinate` | `[GeoCoordinateProperty]` |
| `byte[]` | `[ByteArrayProperty]` |
| `float[]` | `[FloatArrayProperty]` |
| `string[]` | `[StringArrayProperty]` |
| `Guid[]` | `[GuidArrayProperty]` |
| `TEnum[]` | `[EnumArrayProperty]` |
| `FileValue` | `[FileProperty]` |
| `PasswordValue` | `[PasswordProperty]` |

All of them inherit shared options from `PropertyAttribute`:

```csharp
public abstract class PropertyAttribute : Attribute {
    public string? Id { get; set; }              // stable property id, rename-proof
    public string? ReadAccess { get; set; }      // ACL slot
    public string? WriteAccess { get; set; }     // who may give a new value; not for a relation property, whose [Relation] has its own
    public bool ExcludeFromTextIndex { get; set; }
    public int TextIndexBoost { get; set; }
    public TitleLayout TitleLayout { get; set; } // editor presentation: Default (unset), Left, Above or None
    public string? Unit { get; set; }            // editor presentation: shown right of the control, "kg"
    public string? Height { get; set; }          // editor presentation: the control's CSS height, "300px", "50%"
    public string? Width { get; set; }           // editor presentation: the field's width, "50%" of the row or "300px"
    public string? Title { get; set; }           // editor presentation: the field's label, "Main picture"
}
```

`TitleLayout`, `Unit`, `Height`, `Width` and `Title` (namespace `Relatude.DB.Datamodels.Properties` for the enum) are presentation only, like `Display`: out of the store's checksum, overridable per database, read from `PropertyModel.TitleLayout` (null for `Default`), `PropertyModel.Unit`, `.Height`, `.Width` and `.Title`; each may be left empty. `Default` lets the editor choose by the control: the CMS puts the title above a code editor, an HTML field, embedded nodes and a list of related or referenced nodes, and left of any other control (a text area and a single related or referenced node among them). `Height` is for a control with a height to give (a text area, an HTML field); the CMS reads a number alone as pixels and a percentage as a share of the height its form has in view. `Width` is a share of the form's row as a percentage (fields share a row while they fit, so two of `50%` sit side by side) or a CSS length (`300px`, at most the row); left out, the whole row. `Title` left out, the editor makes a label from the member's name.

**`Indexed` is the flag that matters.** A property must be indexed to be filtered, sorted or faceted efficiently. Without it the engine scans.

### Strings

`[StringProperty]` is the richest of the set:

```csharp
[StringProperty(
    MinLength = 0,
    MaxLength = 4000,
    StringType = StringValueType.AnyString,   // AnyString | SingleLineText | MultiLineText | Code | HTML | Markdown | JSON | ...
    TextLines = 6,                             // editor presentation: the lines a text area shows before it is resized
    Indexed = true,                            // value index: equality, range, sort, StartsWith, Contains
    IndexedByWords = true,                     // BM25 full-text index; also what MatchesSearch needs
    IndexedBySemantic = true,                  // vector / semantic index
    PrefixSearch = true,                       // allow a "term*" wildcard in a search
    InfixSearch = false,                       // allow a "*term" wildcard in a search (expensive — opt in deliberately)
    PreloadWordIndex = false,
    MinWordLength = 3,
    MaxWordLength = 30,
    LegalValues = new[] { "draft", "published", "cancelled" },
    LegalCharacters = "abcdefghijklmnopqrstuvwxyz0123456789-", // every character must be one of these
    RegularExpression = @"^[a-z0-9-]+$",
    RegularExpressionMessage = "Use lower case letters, digits and dashes", // the error text when the pattern refuses
    UniqueValues = true,
    CaseSensitive = false,                     // default: "Ole" and "ole" collide under UniqueValues
    IgnoreDuplicateEmptyValues = true,         // allow many empty values under UniqueValues
    Trim = true,                               // strip white space at both ends before the rules run
    CaseTransform = CaseTransform.ToLowerCase, // NoTransform | ToLowerCase | ToUpperCase, after Trim
    NotFacet = false,                          // exclude from faceting even when indexed
    DefaultValue = ""
)]
public string Slug { get; set; } = string.Empty;
```

`SingleLineText` and `MultiLineText` are plain text an editing interface shows as a text box or a text area, and `Code` is source code in any language, shown in a code editor (with `AnyString` the editor chooses; the CMS goes by the property's name, and highlights `Code` in the language a string property beside it, `Language`, names). The store keeps and indexes all four alike, so moving between them rebuilds nothing; `TextLines` is presentation like `Height`.

`Trim` and `CaseTransform` rewrite the value before the rules are checked and before it is stored;
queries are not rewritten, so normalise query input the same way. `CaseSensitive` only affects the
unique check - the value is still stored and queried as written. A refused value throws
`ValueConstraintException` with a message fit to show a user (`PostCode "12" is not valid: Enter four digits.`).
`CaseTransform` is in `Relatude.DB.Datamodels.Properties`.

Use `[HtmlProperty]` for rich text so markup is stripped before word indexing:

```csharp
[HtmlProperty(IndexedByWords = true, IndexedBySemantic = true)]
public string Description { get; set; } = string.Empty;
```

Links in HTML and Markdown values are stored by id. At every write, an `href` or `src` that is this site's
(a path from the root, or a URL with a domain's host, an absolute base address's host or one in the URL
options' `OwnHosts`) becomes an `rdb:` token holding the node's guid, with the link's query and fragment
after it; every read turns tokens into current URLs, and a deleted target into `#`. Embedded nodes' HTML
too. Another site's URL, or one relative to the page, stays as written. `db.GetContentLink(nodeId)` /
`db.GetContentLink(propertyPath, adjustment)` give a token to insert, `db.TryParseContentLink` takes one
apart, and `db.ExternalizeContentLinks` / `InternalizeContentLinks` convert content by hand.

### Numbers

Numeric attributes share `MinValue` / `MaxValue` / `DefaultValue` / `Indexed` / `NotFacet`, plus range-faceting controls:

```csharp
[IntegerProperty(MinValue = 0, MaxValue = 100000, Indexed = true)]
public int Capacity { get; set; }

[DoubleProperty(Indexed = true, FacetRangePowerBase = 2.0, FacetRangeCount = 8)]
public double AverageRating { get; set; }
```

`FacetRangePowerBase` and `FacetRangeCount` control how the engine auto-buckets a numeric property for a range facet.

**`decimal`, `DateTime`, `DateTimeOffset`, `TimeSpan` and `Guid` are not legal C# attribute parameter types**, so their bounds and defaults are passed as strings in a fixed format:

```csharp
// decimal — invariant culture
[DecimalProperty(MinValue = "0", MaxValue = "100000", DefaultValue = "0", Indexed = true)]
public decimal Price { get; set; }

// DateTime / DateTimeOffset — round-trip ("O") format
[DateTimeProperty(MinValue = "2000-01-01T00:00:00.0000000Z", Indexed = true)]
public DateTime StartsUtc { get; set; }

// TimeSpan — constant ("c") format
[TimeSpanProperty(MaxValue = "1.00:00:00", Indexed = true)]
public TimeSpan Duration { get; set; }

// Guid — plain string form
[GuidProperty(Indexed = true, UniqueValues = true)]
public Guid ExternalRef { get; set; }
```

### Ids of node types, properties and relations

`GuidType` on `[GuidProperty]` and `[GuidArrayProperty]` says that the ids are from the datamodel itself, so an editing interface such as the CMS offers them by name in a drop-down:

```csharp
[GuidArrayProperty(GuidType = GuidValueType.NodeType)]   // also Property, Relation; AnyGuid is the default
public Guid[] NodeTypes { get; set; } = [];
```

It only affects how the ids are shown. The store does not check or follow them, and changing `GuidType` rebuilds nothing. A database can override it, and the datamodel editor shows it as **Id of**.

### Lists of text

`ControlType` on `[StringArrayProperty]` picks the control an editing interface such as the CMS gives the values:

```csharp
[StringArrayProperty(ControlType = StringArrayControlType.ListBox)]   // also TextField; TagList is the default
public string[] Steps { get; set; } = [];
```

`TagList` shows tags in one line, `ListBox` a list whose values open in a dialog (several lines allowed), `TextField` a text area with one value a line. It only affects how the values are shown: changing it rebuilds nothing. A database can override it, and the datamodel editor shows it as **Control**.

### Enums

Declare the property as your enum type and use `[IntegerProperty]`. The engine stores it as an integer and auto-populates the enum metadata (`FullEnumTypeName`, `LegalValues`, `LegalValueNames`) so the admin UI and facets show names rather than numbers:

```csharp
public enum EventStatus { Draft = 0, Published = 1, SoldOut = 2, Cancelled = 3 }

[IntegerProperty(Indexed = true)]
public EventStatus Status { get; set; }

[EnumArrayProperty(Indexed = true)]
public AccessibilityFeature[] Accessibility { get; set; } = [];
```

### Validation happens on write

`LegalValues`, `RegularExpression`, `MinValue`/`MaxValue`, `MinLength`/`MaxLength`, `UniqueValues` and `MinNoInstances`/`MaxNoInstances` are all enforced by the engine at write time. A violating transaction **fails** as a whole (rolled back) rather than silently storing bad data. Stored values are never re-checked: a tightened rule only bites when a node is saved again.

- `RegularExpression` is matched against every value written, **the empty string too** — `^[a-z0-9-]+$` makes the property required (an insert that leaves it at `""` fails). For an optional value allow empty in the pattern: `^([a-z0-9-]+)?$`. Unanchored patterns match anywhere in the value.
- String `LegalValues` are compared ordinally, and **the empty string always passes**; add `MinLength = 1` to require a value.
- Integer `LegalValues` hold a plain `int` to the list. **Enums are not held to theirs** (the engine fills them in for display), so `[Flags]` combinations and unknown members are accepted.
- `MinNoInstances` / `MaxNoInstances` count the type plus every type inheriting from it, on what the whole transaction leaves (delete + insert of a replacement passes at the limit). A type may start below its minimum — `MinNoInstances = 1` means "the last one cannot be deleted" — and a maximum lowered below the current count only refuses inserts.

## Marker properties

Five attributes tag a property as playing a special structural role. At most one property per type per role.

| Attribute | Meaning |
|---|---|
| `[AddressProperty]` | The URL slug / address. Used for routing and `Meta.Address`. |
| `[PublicIdProperty]` | The external id used in URLs and APIs. Defaults to `Id` (`Guid`). |
| `[InternalIdProperty]` | The internal `int` id. Defaults to `__Id`. |
| `[CreatedUtcProperty]` | Stamped with the creation time. |
| `[ChangedUtcProperty]` | Stamped with the last-change time. |

```csharp
[AddressProperty]
[StringProperty(Indexed = true, UniqueValues = true)]
public string Address { get; set; } = string.Empty;

[CreatedUtcProperty] public DateTime CreatedUtc { get; set; }
[ChangedUtcProperty] public DateTime ChangedUtc { get; set; }
```

Marker attributes must sit on a compatible type — `[AddressProperty]` on `string`, `[CreatedUtcProperty]` and `[ChangedUtcProperty]` on `DateTime`. The node's name is not a marker: it is the ordinary property `IName.Name` (next section).

## Node names: IName

A node's name is one property, `IName.Name` (namespace `Relatude.DB.Native.Models`; `[StringProperty(Indexed = true)]`, id `NodeConstants.NamePropertyId`). A type has a name if and only if it inherits `IName` (`NodeTypeModel.HasName`). An interface inherits it and declares no `Name` again (two interfaces declaring `Name` fail the build); a class implements it with a plain `Name` and no attribute of its own:

```csharp
public interface IVenue : IName { Guid Id { get; set; } /* ... */ }

public class Brand : IName {
    public Guid Id { get; set; }
    public string Name { get; set; } = "";
}
```

- **One property across types.** Every named type shares it, so one value index holds all their names: `db.Query<IName>().OrderBy(n => n.Name)` sorts, and `.Where(n => n.Name == "Oslo")` filters, nodes of every named type in one query.
- **Nothing is guessed.** A node of a type without `IName`, or with an empty `Name`, has no name. `NodeName.Of(node)` (static, `Relatude.DB.Datamodels`) gives the name of an `INodeData`, or null.
- **Who uses it.** The admin UI shows a node by its name, else its address, else its id, and puts `Name` first in a type's table (a model without `IName` shows ids). GraphQL has it as the system field `name` on every node type (null for a type without one); filters, `orderBy` and mutation inputs call it `name` too, and a property of a type's own whose field would be `name` (a `Name` that is not `IName.Name`) is named `nameValue`, as properties clashing with `id`, `createdUtc` and `changedUtc` are. A reference, references or relation facet labels each bucket with the related node's name, read in the context's version, else its id. `[RelationProperty(TextIndexRelatedName = true)]` puts related nodes' names into this node's text.
- **The datamodel must contain `IName`**, as it must every type a node type inherits: `dm.Add<IName>()`, or `dm.AddNamespace<ISystemUser>()` for the engine's whole model. A settings file written by `relatude new` / `relatude init` has a `CompiledTypes` source for `Relatude.DB.Native.Models` (assembly `Relatude.DB.NodeStore`).
- **The engine's own types inherit it:** `ISystemUser`, `ISystemUserGroup`, `ISystemCollection`, `ISystemCulture`. A culture's `Name` is its English name, beside `NativeName` and `CultureCode`; `db.EnsureCultures(codes)` fills both names from .NET's culture.

**Keeping names stored under another property.** A type moving from a `Name` or `Title` of its own to `IName` reads what its nodes stored with `[FormerProperty]` on the type:

```csharp
[Node]
[FormerProperty("42c0ded9-2148-eff3-b91f-d686f8b2b3da", nameof(IName.Name))] // its own Name, stored before
public class Brand : IName {
    public Guid Id { get; set; }
    public string Name { get; set; } = "";
}
```

- The id is the old property's: the one pinned with `Id =`, or the one derived from its type's id and member name, which the datamodel JSON in the database's `datamodels` folder shows.
- The property named is one of the type's own or one it inherits. A node that also holds a value under it keeps that one.
- A node read holds the value under the new property and is stored so when next written; types inheriting the type read their nodes the same way (`NodeTypeModel.FormerPropertyIds`). `AllowMultiple`: one attribute per old id.
- The datamodel editor's validator warns (`own-name`) about a type with a property of its own called `Name` and suggests this.
- The node records on disk keep their format. The indexes of the property named are made again once, at the next open: an index's key names the old ids read as its property (`IndexFactory.getUniqueKey`), so adding or removing a `[FormerProperty]` gives that property new, empty indexes, which the open fills from the whole log, and an index engine drops the old ones (a memory index's old files stay on disk). Every other index is kept. A change to the datamodel does not by itself refill an index, so without this the shared `IName.Name` index, there and current before the type moved, would never get the type's names. As the engine's own group and culture types read old ids as `IName.Name` too, a database first opened on an engine with this rebuilds its name index once.

## What lives in NodeMeta

Every node carries system metadata. **Never construct or assign one** — default to `NodeMeta.Empty`. The store keeps it; change it through the store: `UpdateMeta` for the fields that can be written (below), `UpdateAddress` for the address.

| Field | Meaning |
|---|---|
| `Id`, `InternalId` | Public `Guid` and internal `int` id. |
| `NodeTypeId` | The type id from `[Node(Id = …)]`. |
| `CreatedUtc`, `ChangedUtc` | Timestamps. |
| `Address` | Sourced from the `[AddressProperty]` marker, set with `UpdateAddress`. |
| `CultureId` | Culture of this revision. |
| `RevisionId`, `RevisionType` | Revision tracking — `Draft`, `Published`, `Archived`, … |
| `CollectionId` | Logical grouping. |
| `ReadAccess`, `EditAccess`, `EditViewAccess`, `PublishAccess` | Guid-based ACL slots. |
| `CreatedBy`, `ChangedBy` | Who made it and who last wrote it: the writing context's user, stamped by the store (`Guid.Empty` for none, `NodeConstants.MasterAdminUserId` for `Admin()`). |
| `ReleaseUtc`, `ExpireUtc` | Scheduled publishing. |
| `Deleted` | Soft-delete flag. |

## Writing meta: UpdateMeta

`UpdateMeta` writes meta values by name: one name and value, or several as key-value pairs in one write. The names are the property names of `IInnerNodeMeta`, matched exactly — write them with `nameof`. A value must have the field's own type (`Guid`, `bool`, `DateTime?`): it is cast, not converted.

```csharp
using Relatude.DB.Datamodels;   // IInnerNodeMeta, NodeConstants

db.UpdateMeta(article.Id, nameof(IInnerNodeMeta.ReadAccess), membersGroup.Id);

db.UpdateMeta(article.Id, [
    new(nameof(IInnerNodeMeta.EditAccess), NodeConstants.UserGroupAdmins),
    new(nameof(IInnerNodeMeta.ReleaseUtc), (DateTime?)new DateTime(2027, 3, 1, 9, 0, 0, DateTimeKind.Utc)),
    new(nameof(IInnerNodeMeta.ExpireUtc), null!),   // no expiry
]);

db.CreateTransaction()
  .Update(article)
  .UpdateMeta(article.Id, nameof(IInnerNodeMeta.ReadAccess), NodeConstants.UserGroupEveryone)
  .Execute();
```

| Name | Value | Notes |
|---|---|---|
| `ReadAccess`, `EditViewAccess`, `EditAccess`, `PublishAccess` | `Guid`: a user group's id, or `NodeConstants.UserGroupEveryone` / `UserGroupMember` / `UserGroupAdmins` | `Guid.Empty` (`UserGroupUnspecified`) is none: the type's default applies (`[Node(DefaultEditAccess = "…")]`), else the default of the node's collection, else the database's `DefaultReadAccess` (read, edit view) or `DefaultWriteAccess` (edit, publish). Changing them takes the node's publish group. |
| `CollectionId` | `Guid` | `Guid.Empty` for none. A query whose context names collections reads only nodes in them. A collection (`ISystemCollection`) can name default groups for its nodes, `DefaultReadAccess`, `DefaultEditViewAccess`, `DefaultEditAccess`, `DefaultPublishAccess` (an administrator's to write): one site's content is then its own editors' without a group on every node. Putting a node in another collection takes the right to make it there. |
| `ReleaseUtc`, `ExpireUtc` | `DateTime?`, UTC | `null` for none. Queries leave the node out before its release and from its expiry on, unless their context reads unpublished nodes (`Unpublished`). |
| `Deleted` | `bool` | Soft delete: queries leave the node out unless their context includes deleted nodes; the data stays. |
| `CreatedBy`, `ChangedBy` | `Guid`, a user's id | The store stamps them with every write of values (an insert, a new revision, publishing and culture moves too; an insert keeps writers it is given); written here, they say otherwise until the next write. |

`CultureId` and `RevisionKey` cannot be written this way (the call throws), nor can the revision type, which the revision methods change; an unknown name throws too. On a node with revisions, the overloads taking a `revisionId` write that revision's meta and copy the access groups, collection and deleted flag to its other revisions; without one every revision is written. Every overload also takes the internal `int` id, and `Transaction` has the same methods.

## Geo coordinates

`GeoCoordinate` (in `Relatude.DB.Common`) is a first-class, indexable value type for WGS84 latitude/longitude. It is a `readonly struct`, so it costs nothing to pass around.

```csharp
[GeoCoordinateProperty(Indexed = true)]   // Indexed = true enables spatial query acceleration
GeoCoordinate Location { get; set; }
```

### Constructing and reading

```csharp
var oslo   = new GeoCoordinate(59.9139, 10.7522);
var bergen = new GeoCoordinate(60.3913,  5.3221);

double lat = oslo.Latitude;    // 59.9139… (NaN when empty)
double lon = oslo.Longitude;   // 10.7522… (NaN when empty)

Console.WriteLine(oslo);       // "59.9139, 10.7522"

GeoCoordinate.TryParse("59.9139, 10.7522", out var parsed);   // round-trips
```

### The empty value

`GeoCoordinate.Empty` is `default(GeoCoordinate)` and means "no location":

```csharp
var unknown = GeoCoordinate.Empty;
unknown.IsEmpty;                     // true
unknown.Latitude;                    // double.NaN
unknown.DistanceTo(oslo);            // double.PositiveInfinity
unknown.IsWithin(oslo, 100_000);     // false — never matches
```

Empty coordinates are **excluded from spatial indexes entirely**. This is what you want: a venue whose location has not been entered yet should never appear in a "within 5 km" search.

### Distance and radius tests

```csharp
double meters = oslo.DistanceTo(bergen);        // great-circle (haversine), in metres
bool near     = oslo.IsWithin(bergen, 500_000); // true — within 500 km
```

`IsWithin(center, meters)` is the important one: the query compiler recognises it inside a query lambda and accelerates it with the spatial index. See the geo section of `queries.md`.

### How it is stored, and what that implies

Coordinates snap to a ~1 cm grid (31 bits per axis) on construction and are stored as a 62-bit Morton / Z-order code. Three consequences:

1. Equality, hashing and ordering coincide exactly, and every value round-trips losslessly through `StorageValue` / `FromStorageValue`.
2. **Sort order follows the Z-order curve** — spatially coherent for index scans, meaningless as a user-facing sort. To sort by proximity, order by `DistanceTo` after materialising the page. Never `OrderBy(v => v.Location)`.
3. Radius searches over-scan slightly: the index cover is built from square Z-order cells and a circle is not square. The engine refines candidates with the exact haversine distance, so results are correct — but a very large radius touches more of the index than a small one.

### JSON shape

`GeoCoordinate` serialises as `{"latitude": 59.91, "longitude": 10.75}`, and `Empty` serialises as `null` so it survives a round trip. On read it also accepts `lat` / `lon` / `lng` aliases and a `"latitude, longitude"` string.

## Files

`FileValue` (in `Relatude.DB.Common`) is a slot into the file storage subsystem — local disk, Azure blob, and so on, configured separately in the admin UI. The property holds the reference; the bytes live in storage.

```csharp
[FileProperty]
public FileValue Photo { get; set; } = FileValue.Empty;

// pin a property to a specific storage provider (id comes from the admin UI):
[FileProperty(FileStorageProviderId = "b1c2d3e4-...")]
public FileValue Brochure { get; set; } = FileValue.Empty;
```

Uploading, serving and converting bytes: see `api-quickref.md`.

## Passwords

`PasswordValue` (in `Relatude.DB.Common`) holds a password, kept as an Argon2id hash unless the property allows it encrypted (`AllowEncrypted`, with the database's key) or as plain text (`AllowPlainText`) and the code asks for that. The store hashes or encrypts it when the node is written and checks the property's rules (`MinLength`, `MaxLength`, `RequireUppercase`, `RequireLowercase`, `RequireDigit`, `RequireSymbol`, `RegularExpression`); the password never reaches the log, JSON or any API.

```csharp
[PasswordProperty(MinLength = 10, RequireDigit = true)]
public PasswordValue Password { get; set; } = PasswordValue.Empty;

member.Password.SetPassword("correct horse battery 7");          // PasswordStorage.Hashed by default
db.Update(member);
db.Get<Member>(id).Password.Verify(typed);                       // true or false
db.Query<Member>().Where(m => m.Password.IsSet).Count();         // the one question a query may ask
```

A value holding no change (one read earlier, or `PasswordValue.Empty`) leaves the stored password as it is on an update. `GetPassword()` reads back an encrypted or plain text one; `NeedsRehash` says it was kept with older settings. The keys are `LocalSettings.Passwords` in `relatude.db.json` (`EncryptionKey`, `OldEncryptionKeys`, `Pepper`, hash cost); keep them in configuration or user secrets.

## Embedded data

Embedded objects are **owned sub-trees**. They are stored inline in the parent node, have no independent identity in the graph, and live and die with the parent. Reach for them when a value only makes sense in the context of its parent: opening hours on a venue, line items on an order, translations on a label.

### `Embedded<T>` — keyed by the embedded object's own `Guid Id`

```csharp
[EmbeddedProperty(IncludeTypes = IncludeTypeOptions.ThisTypeAndDescending)]
public Embedded<PriceTier> PriceTiers { get; set; } = [];
```

`IncludeTypeOptions` controls which subtypes are allowed in the slot.

### `EmbeddedOne<T>` — one embedded object, or none

```csharp
public EmbeddedOne<Address> Address { get; } = new();   // getter-only; on an interface just { get; }

company.Address.Set(new Address { Street = "Storgata 1" });   // replaces what was there
company.Address.Clear();
if (company.Address.TryGet(out var a)) { /* ... */ }        // also HasValue, Get(), Value (null when empty)
```

Stored like `Embedded<T>` (shape `InnerNode`); the store refuses a write leaving more than one inner node. The object read is a copy: modify it, then `Set()` it again before `Update`.

### `EmbeddedMap<TKey, TValue>` — keyed by a property of the value

```csharp
public class OpeningHours {
    public Guid Id { get; set; }
    public string DayCode { get; set; } = string.Empty;   // "mon", "tue", …
    public TimeSpan Opens { get; set; }
    public TimeSpan Closes { get; set; }
}

public interface IVenue {
    [EmbeddedMapProperty(
        KeyProperty = nameof(OpeningHours.DayCode),
        KeyType = KeyPropertyType.NodeProperty)]   // or NodeGuidId / NodeIntegerId
    EmbeddedMap<string, OpeningHours> Hours { get; }
}
```

`KeyType` defaults to `NodeProperty` when you supply `KeyProperty`. Use `NodeGuidId` to key by the embedded value's `Guid Id` instead — which is exactly what `Embedded<T>` is shorthand for. The named key property must exist on the value type and its type must match the map's key type.

### Working with an embedded map

```csharp
var venue = db.Create<IVenue>();

var monday = new OpeningHours { DayCode = "mon", Opens = new(9, 0, 0), Closes = new(23, 0, 0) };
venue.Hours.Add(monday);

db.Insert(venue);

// only *after* the parent is persisted can you read by key:
var stored = db.Get<IVenue>(venue.Id);
var mon = stored.Hours["mon"];
int days = stored.Hours.Count();

foreach (var h in stored.Hours) {          // EmbeddedMap<TKey,TValue> is IEnumerable<TValue>
    Console.WriteLine($"{h.DayCode}: {h.Opens}–{h.Closes}");
}
```

**Gotcha:** before the parent is inserted, only `Add` is safe. Reading by key on an unpersisted parent will not find anything.

### Mirrors — one embedded object shown in many lists

An embedded object belongs to one node. To show the same object in many lists, keep it once, in an `EmbeddedOne<T>` of a node of its own, and add a **mirror** to each list: an item with no content of its own, which names that node and property. Read, the item is the content, in the version the reader's context reads.

```csharp
public interface ISharedNotice { Guid Id { get; set; } string Name { get; set; } EmbeddedOne<Notice> Notice { get; } }
public interface IEvent { /* ... */ Embedded<Notice> Notices { get; } }

var doors = db.CreateAndInsert<ISharedNotice>(n => n.Notice.Set(new Notice { Heading = "Doors open at 18" }));

var ev = db.Get<IEvent>(eventId);
ev.Notices.AddMirror(doors.Notice);            // the node keeping the content is stored first
db.Update(ev);

PropertyPath? shows = ev.Notices.MirrorOf(itemId);   // the node and property an item mirrors, null for the list's own
Guid[] hosts = db.GetMirrorHosts(doors.Id);          // the nodes whose lists show it, as the context reads them
NodePath[] places = db.GetMirrors(doors.Id);         // where each mirror is, in the version of each node the context reads
```

- **`GetMirrorHosts` is an index lookup** (each node once, while any of its versions holds a mirror); **`GetMirrors` reads those nodes** and walks their lists at any depth, so it gives every place, a node twice where it shows the content twice, and leaves out a mirror only another version holds. A store without the mirror index throws `NotSupportedException` for both.

- **Change the content in the node that keeps it** (`doors.Notice.Set(…)`, `db.Update(doors)`); every list showing it follows. A change made to the item in a list is not kept: saved, the item is stored as the mirror again.
- **Remove the item** to stop showing it in one list. To make it the list's own again, remove it and add a copy, which gets a new id. Delete the node that keeps it and every list shows nothing in its place.
- **Nothing is shown** where the reader's context reads no version of the node (deleted, a draft to a visitor, no read access), the property is empty, or the content is of a type the list does not take. A mirror never shows another mirror.
- The list must be keyed by the item's id (`Embedded<T>`); an `EmbeddedMap` keyed by a property refuses a mirror. A write by path into a mirror (a file upload naming the list and the item) is refused with a `ValueConstraintException` naming the node to write to.
- In the link index a mirror is a link of kind `Mirror` to the node it shows; search finds the node that keeps the content, not the nodes showing it. Nodes without mirrors read and write as before.

## References — lightweight pointers

A reference is a `Guid` (or an ordered `Guid[]`) stored directly on the node. It is a one-way pointer: cheap to store, cheap to set, and it does **not** create a reverse index.

| Type | Stores | Use for |
|---|---|---|
| `Reference<T>` | one `Guid` | "the cover image of this event" |
| `References<T>` | ordered `Guid[]`, **duplicates preserved** | "the sponsors of this event, where one organizer may appear at two billing tiers" |

Relations are ordered too, so ordering alone does not justify a reference — **duplicates and the absence of a reverse index are what distinguish `References<T>`**. See the comparison table in `modelling-patterns.md`.

```csharp
public interface IEvent {
    [ReferenceProperty(Indexed = true)]     // Indexed = true is required to filter / facet on it
    Reference<IMediaAsset> Cover { get; }

    [ReferencesProperty(Indexed = true)]
    References<IOrganizer> Sponsors { get; }
}
```

On a concrete class, initialise them:

```csharp
public Reference<IMediaAsset> Cover { get; set; } = new();
public References<IOrganizer> Sponsors { get; set; } = new();
```

### Reading and writing a `Reference<T>`

```csharp
var ev = db.Get<IEvent>(eventId);

ev.Cover.IsSet();                       // is a target set at all?
ev.Cover.Id;                            // the raw Guid (Guid.Empty when unset)

if (ev.Cover.TryGet(out var asset)) {   // lazily loads the target
    Console.WriteLine(asset.FileName);
}

var img = ev.Cover.Get();               // throws when unset

ev.Cover.Set(someAssetId);              // by id
ev.Cover.Set(someAsset, db);            // by instance
ev.Cover.Clear();
db.Update(ev);                          // references are node data — persist with a normal Update
```

### Reading and writing a `References<T>`

```csharp
ev.Sponsors.Ids;                        // Guid[] in stored order
ev.Sponsors.Count();
ev.Sponsors.Contains(organizerId);

ev.Sponsors.Add(organizerId);
ev.Sponsors.Add(organizerNode, db);
ev.Sponsors.Remove(organizerId);        // removes every occurrence
ev.Sponsors.Clear();
ev.Sponsors.Ids = new[] { a, b, c };    // replace wholesale, order preserved
db.Update(ev);

foreach (var sponsor in ev.Sponsors.Get()) {   // lazily loads every live target, in order
    Console.WriteLine(sponsor.Name);
}
```

### The enumeration trap

Both `Reference<T>` and `References<T>` implement `IEnumerable<T>`, but **`foreach` only yields preloaded data**. If you did not `.Preload(...)` in the query, the `foreach` silently yields nothing. Use `.Get()` / `.TryGet(out …)` for lazy loading, and `foreach` only after a preload. This is a deliberate design: it makes the N+1 query cost impossible to incur by accident.

Stale targets — deleted nodes, or nodes of the wrong type — are **skipped** by `References<T>.Get()` rather than throwing. With many references per value, stale entries are routine and the engine treats them as such. A node holding a reference to a deleted node can still be saved: a write checks that every target is a stored node of the right type, but lets through a reference the stored node already holds. A deleted node cannot be referenced anew.

## Relations — the graph edges

A relation is a real, **bidirectional, indexed, ordered** edge. Relating A to B automatically relates B back to A. Relations are what make this a graph database: they are traversable, filterable and countable without loading either side. Each node's related items are held in a fixed order per side, so a "many" side is an ordered list rather than a set.

**Relations are not foreign keys.** You never store `VenueId` on an event. You declare a relation class and expose one nested property class per side.

### The five shapes

```csharp
// 1. Symmetric 1:1 — "spouse". Both sides are the same property.
public class PairedWith : OneOne<IVenue> {
    public class Pair : One { }
}

// 2. Directional 1:1 — "husband ↔ wife".
public class PrimaryContact : OneToOne<IOrganizer, IAttendee> {
    public class Organizer : OneFrom { }
    public class Contact : OneTo { }
}

// 3. Directional 1:N — "parent ↔ children". The workhorse.
public class EventsAtVenue : OneToMany<IVenue, IEvent> {
    public class Venue : One { }      // goes on IEvent — the "one" side
    public class Events : Many { }    // goes on IVenue — the "many" side
}

// 4. Symmetric N:N — "friends".
public class Friends : ManyMany<IAttendee> {
    public class Peers : Many { }
}

// 5. Directional N:N — "teachers ↔ students".
public class Attendance : ManyToMany<IEvent, IAttendee> {
    public class Events : ManyFrom { }      // goes on IAttendee
    public class Attendees : ManyTo { }     // goes on IEvent
}
```

| Base class | Symmetry | Cardinality | Nested classes available |
|---|---|---|---|
| `OneOne<T>` | symmetric | 1↔1, same type | `One` |
| `OneToOne<TFrom, TTo>` | directional | 1↔1 | `OneFrom`, `OneTo` |
| `OneToMany<TOne, TMany>` | directional | 1↔N | `One`, `Many` |
| `ManyMany<T>` | symmetric | N↔N, same type | `Many` |
| `ManyToMany<TFrom, TTo>` | directional | N↔N | `ManyFrom`, `ManyTo` |

There is **no zero-or-one and no asymmetric many-to-one**. Model the asymmetric case as `OneToMany` in the appropriate direction. If a relationship genuinely does not fit — for instance because the edge itself carries data like a ticket price or a role — **promote the edge to a node type** with two relations hanging off it.

### Using them on node types

Each nested class becomes a property type. Give the property whatever name reads best:

```csharp
public interface IVenue {
    EventsAtVenue.Events Events { get; }        // many events at this venue
}

public interface IEvent {
    EventsAtVenue.Venue Venue { get; }          // the one venue of this event
    Attendance.Attendees Attendees { get; }     // many attendees
}

public interface IAttendee {
    Attendance.Events Attending { get; }
    Friends.Peers Friends { get; }
}
```

On concrete classes, initialise with `new()`:

```csharp
public EventsAtVenue.Events Events { get; set; } = new();
```

You may omit a side you do not need. Declare both only when you want navigation in both directions.

### The "one" side API — `OneProperty<T>`

```csharp
var ev = db.Get<IEvent>(id);

ev.Venue.IsSet();                       // is there a related node?
ev.Venue.Count();                       // 0 or 1
var venue = ev.Venue.Get();             // throws when unset
if (ev.Venue.TryGet(out var v)) { … }   // safe probe
ev.Venue.Contains(someVenueId);
```

### The "many" side API — `ManyProperty<T>`

```csharp
var venue = db.Get<IVenue>(id);

int n = venue.Events.Count();           // counted from the index — does not load the nodes
bool has = venue.Events.Contains(evId);

foreach (var e in venue.Events) { … }   // enumerates; loads lazily if not preloaded
var all = venue.Events.Get();           // IEnumerable<IEvent>

// …or keep composing as a real query, which is what you want for anything non-trivial:
var upcoming = venue.Events
    .Query()
    .Where(e => e.StartsUtc > DateTime.UtcNow)
    .OrderBy(e => e.StartsUtc)
    .Page(0, 20)
    .Execute();
```

`ManyProperty<T>.Query()` returns a full `IQueryOfNodes` rooted at that relation, so everything in `queries.md` applies to it.

Unlike `Reference<T>`, `foreach` over a `Many` side **does** load lazily when nothing was preloaded. It is still worth using `.Include(...)` when iterating many parents.

### Relation lists are ordered

Each node's related items are held in a fixed-order list per side. Consequences worth designing around:

- **`Relate` appends to the bottom.** The newest related item is last.
- **Enumeration follows the stored order.** `foreach`, `Get()` and preloaded includes all yield that order, so a curated sequence survives a round trip without a `SortIndex` property.
- **Duplicates are rejected.** Relating a pair that is already related throws, as does unrelating a pair that is not. Order plus no duplicates is exactly list semantics over a set of distinct targets.
- **Each side is ordered independently.** In a many-to-many relation, the order of targets on a source and the order of sources on a target are two separate orderings. Reordering one says nothing about the other.
- **One-sided relations have nothing to order** — a `One` / `OneFrom` / `OneTo` side holds at most one item, so ordering is a `Many`-side concept.

Reorder with the `MoveRelation…` family — full overload list in `api-quickref.md`:

```csharp
db.MoveRelationToTop<IVenue>(venue, v => v.Events, headliner);
db.MoveRelationToBottom<IVenue>(venue, v => v.Events, lateAddition);
db.MoveRelation<IVenue>(venue, v => v.Events, ev, offset: -1);         // negative = toward the top
db.MoveRelationBefore<IVenue>(venue, v => v.Events, ev, anchor: other);
db.MoveRelationAfter<IVenue>(venue, v => v.Events, ev, anchor: other);
db.SetRelationOrder<IVenue>(venue, v => v.Events, orderedEvents);      // replace the whole order
```

### Feeding the parent's text index from a relation

This is how you make a venue findable by the names of the events held there:

```csharp
[RelationProperty(
    TextIndexRelatedName = true,          // the related nodes' names (IName.Name)
    TextIndexRelatedContent = false,
    TextIndexRecursiveLevelLimit = 1,
    Facet = true                          // opt in to faceting on this relation
)]
public EventsAtVenue.Events Events { get; }
```

Relation properties need `Facet = true` to be facetable.

## How an editor shows nodes a property holds: `Display`

Relation ends, references and embedded properties can say how an editing interface such as the Relatude CMS shows the nodes they hold, with `Display` on `[RelationProperty]`, `[ReferenceProperty]`, `[ReferencesProperty]`, `[EmbeddedProperty]` or `[EmbeddedMapProperty]`:

```csharp
[RelationProperty(Display = DisplayMode.Table)]
public EventsAtVenue.Events Events { get; }

[ReferencesProperty(Indexed = true, Display = DisplayMode.Cards)]
References<IOrganizer> Sponsors { get; }
```

`DisplayMode` (in `Relatude.DB.Datamodels.Properties`, beside `IncludeTypeOptions`) is `List` (the default for a relation, a reference and references), `Table` (rows with columns, paged), `Inline` (each node as a form of its own that opens in place: the default for an embedded property, `EmbeddedPropertyModel.DefaultDisplay`, so embedded nodes shown as a list say `Display = DisplayMode.List`), `Cards` (a card of information for each node) or `Thumbnail` (the type's icon and the node's first picture). It says nothing to the store: like a type's icon it is left out of the store's checksum, so changing it rebuilds no state and no index. Applications read it as `Display` on `RelationPropertyModel`, `ReferencePropertyModel`, `ReferencesPropertyModel` and `EmbeddedPropertyModel`; the datamodel editor offers it as a choice, and a database can override it on the type that declares the property.

Nodes of their own, a relation's or a reference's, are shown `Inline` only where the property says `AllowInlineEditing = true` (`[RelationProperty]`, `[ReferenceProperty]`, `[ReferencesProperty]`; `AllowInlineEditing` on their models, presentation like `Display`); without it an editor edits each in an editor of its own and does not offer `Inline`. Embedded nodes are the node's own values and can always be shown inline, which is how they are shown when the property says nothing.

`HideUpload = true` (`[RelationProperty]`, `[ReferenceProperty]`, `[ReferencesProperty]`, `[EmbeddedProperty]`; `HideUpload` on their models, presentation like `Display`: out of the checksum, overridable) has an editing interface leave out its ways of putting files into the field: a CMS's *Upload* and *From library* buttons, and files dropped on it. For a field whose nodes are chosen, never made of files, as `IPage.Parent`.

### Rules for what goes where (`Rules`)

A type says which nodes one of its own belongs with at a relation's end, and which it is linked to by itself, as text. For applications (a CMS's create wizard): **the database refuses no link because of a rule**, so code that depends on one checks it.

```csharp
[PropertyOverride(nameof(IPage.Parent), Rules = "INewsSection")]   // an inherited end
[PropertyOverride(nameof(IPage.Children), Rules = "none")]
public interface IArticle : IPage { }

[RelationProperty(Rules = "ICategory")]                            // an end of the type's own
ArticleCategories.Category Category { get; }
```

- A name is a type (inheriting types included), a Guid a node. `X/*` directly below, `X/**` anywhere below, along the rule's own one-to-many relation or `via MyTree`. `,` either, `&` both, `none` nothing, `*` anything. Statements are parted by `;`.
- `default <id>` is a suggestion that limits nothing (`default none` takes one away). `for <site id or collection type>: …` replaces the general statements in that site, limits and defaults each by themselves.
- The closest type that says something wins. Unrelated bases that disagree: the declaring type's, with a warning. A mistake in code throws `RelationRulesException` when the model initializes; one in a database override is skipped with a notice.
- Read them: `model.Relations[model.RelationIdByType[typeof(RTree)]].GetDefaultRelationsRules()` gives `Rules` (all), `Of(typeId, thisIsTarget)` and `InForce(typeId, thisIsTarget, siteId, siteTypeId)`. `RelationRuleText` parses and writes the text.
- Where a node may go, from both ends, for the store's user: `db.GetRelationPlaces<IArticle>(a => a.Parent, siteId, max, from)` gives `Free` (no limit), `Defaults`, a page of `Places` and `Next` (the next page's `from`; null = no more; a page may be empty and still have a next). `db.FitsRelationRules<IArticle>(a => a.Parent, ids, nodeId, siteId, leads)` gives each a `Match` (`Fits`, `OwnRules`, `OthersRules`, `OtherSite`, `NotTaken`, `Refused`, `Full`, `Missing`) and whether it `Leads` to a place below it.
- Links that were there before a rule stay. `db.GetRelationsOutsideRules<IArticle>(a => a.Parent, max, from)` finds them (`Links` of `Node` and `Other`, `Next`), by the type's own rules at its own end. To try a text before it is used: `model.TryReadRules(typeId, propertyId, text, out var rules, out var problem)`, then `db.Datastore.GetRelationPlaces(…, rules: rules)`.
- In the admin UI's datamodel editor, a relation property's **Rules** has a form for them, which writes this text, and a relation's own form lists and edits the rules of every type. Where the source cannot be written they become an override, which replaces all the code says for that type and end (`*` for anything).

## Validation the model builder enforces

**At build time** — you find out on startup:

- Non-interface node types must have a parameterless constructor.
- Every type a node type inherits must be in the datamodel — `IName` included.
- Two parent interfaces may not declare the same property name (so an interface inheriting `IName` does not declare `Name` again).
- Two classes may not declare the same property name — overriding is not supported.
- A `[FormerProperty]` must give a property id and name a member the type declares or inherits, not a system member (id, meta, dates, address), and a type gives each old id once.
- Nullable value types (`int?`, `DateTime?`, `GeoCoordinate?`) are not supported.
- Only these value types are allowed: `bool`, `byte`, `int`, `long`, `double`, `float`, `decimal`, `DateTime`, `DateTimeOffset`, `Guid`, `TimeSpan`, `GeoCoordinate` and any enum.
- `Id` must be `Guid` or `string`; the internal id must be `int`, `long` or `string`.
- Marker attributes must sit on a compatible type.
- Two types with the same `[Node(Id = …)]` Guid but different full names → error.
- A relation class must have the right number of nested side classes for its shape.

**At write time** — the transaction fails:

- `LegalValues` / `RegularExpression` / min/max / length bounds (empty string always passes `LegalValues`; enums are exempt).
- `MinNoInstances` / `MaxNoInstances` per type, descendants included.
- `UniqueValues = true` uniqueness across the type.
- `DisallowCircularReferences = true` acyclicity on self-referential relations. With `MaxCountTo` (the most targets of one source) and `MaxCountFrom` (the most sources of one target), which are set per database as model changes or in a JSON model and not on `[Relation]`, it holds for new links alone: links that are there stay, and setting one rebuilds nothing when it is an override. The datamodel editor refuses to activate one that existing links break. A new link too many is an `ExceptionWithoutIntegrityLoss`.

## Native types you must not redefine

The engine ships its own model in `Relatude.DB.Native.Models` — `ISystemUser`, `ISystemUserGroup`, `ISystemCollection`, `ISystemCulture`. They back the admin UI, auth and culture handling. **Do not redefine them.** If your domain needs a "user", model your own type and relate it to `ISystemUser` if you need the link. All four inherit `IName`, which lives in the same namespace and is what your own named types inherit ([Node names](#node-names-iname)).
