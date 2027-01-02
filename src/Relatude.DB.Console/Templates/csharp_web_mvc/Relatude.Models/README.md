# Relatude.Models

Node types for __NAME__ go in this folder, in the namespace `__NAMESPACE__.Relatude.Models`.
Every class and interface in a `…Relatude.Models` namespace of the project, `__NAMESPACE__.Relatude.Models` or one
below it, is a node type the next time the app starts: no registration code, no migrations.
`Relatude.Settings/relatude.db.json` also names this namespace as a datamodel source, which is where the
admin UI lists these types. The types are part of the datamodel either way.

A page type is an interface that inherits `IPage` (or `ISite`, as the home page does), which gives it
a name, a title and description for the head, a place in the page tree and a URL. `SiteModels.cs`
holds the site's page types:

```csharp
using Relatude.DB.Datamodels.Properties;   // StringValueType

[Node(Title = "Page", Description = "A page with an intro and a body.")]
public interface ITextPage : IPage {
    [StringProperty(StringType = StringValueType.MultiLineText)]
    string Intro { get; set; }
    [StringProperty(StringType = StringValueType.HTML)]
    string Body { get; set; }
}
```

Anything else is plain data with no URL of its own:

```csharp
public class Product {
    [PublicIdProperty] public Guid Id { get; set; }
    [StringProperty(Indexed = true)] public string Name { get; set; } = "";
    public string Description { get; set; } = "";        // no attribute needed
    [DoubleProperty(Indexed = true)] public double Price { get; set; }
    [BooleanProperty(Indexed = true)] public bool InStock { get; set; }
}
```

- **Only node types belong in this namespace.** Keep view models, form models and helpers
  elsewhere, for example in `__NAMESPACE__.ViewModels`.
- `Indexed = true` makes a property filterable, sortable and facetable.
- `WhereSearch("…")` searches a node's whole text, name included: the project's settings have
  `EnableTextIndexByDefault` on. `[Node(TextIndex = BoolValue.False)]` leaves a type out.
- Scalars, strings, arrays, `DateTime`, `Guid`, enums, `GeoCoordinate`, `FileValue` (uploaded
  files), `Reference<T>` and `References<T>` (links to other nodes) and `Embedded<T>` (owned
  sub-objects) are all plain properties.
- A relation that must be navigable from both sides is a class deriving from `OneToMany<,>`,
  `ManyToMany<,>`, `OneToOne<,>`, `OneOne<>` or `ManyMany<>`. The page tree is one, `RTree`.
- Renaming a type or property loses the data under the old name unless its id is pinned with an
  attribute. `relatude validate` warns about that and other model problems.

Reference: <https://db.relatude.com>
