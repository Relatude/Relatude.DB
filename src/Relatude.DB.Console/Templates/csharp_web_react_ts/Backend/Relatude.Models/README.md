# Relatude.Models

Node classes for __NAME__ go in this folder, in the namespace `__NAMESPACE__.Relatude.Models`.
Every class in a `…Relatude.Models` namespace of the project, `__NAMESPACE__.Relatude.Models` or one
below it, is a node type the next time the Backend starts: no registration code, no migrations.
`Relatude.Settings/relatude.db.json` also names this namespace as a datamodel source, which is where the
admin UI lists these types. The types are part of the datamodel either way.

```csharp
using Relatude.DB.Common;
using Relatude.DB.Nodes;

namespace __NAMESPACE__.Relatude.Models;

public class Product {
    [PublicIdProperty] public Guid Id { get; set; }
    [StringProperty(Indexed = true)] public string Name { get; set; } = "";
    public string Description { get; set; } = "";        // no attribute needed
    [DoubleProperty(Indexed = true)] public double Price { get; set; }
    [BooleanProperty(Indexed = true)] public bool InStock { get; set; }
    [StringArrayProperty(Indexed = true)] public string[] Tags { get; set; } = [];
}
```

- **Only node types belong in this namespace.** Every class in it becomes a node type, so keep
  request/response DTOs and helpers elsewhere, for example in `__NAMESPACE__.Api`.
- `Indexed = true` makes a property filterable, sortable and facetable.
- `WhereSearch("…")` searches a node's whole text, name included: the project's settings have
  `EnableTextIndexByDefault` on. `[Node(TextIndex = BoolValue.False)]` leaves a type out.
- Scalars, strings, arrays, `DateTime`, `Guid`, enums, `GeoCoordinate`, `FileValue` (uploaded
  files), `Reference<T>` and `References<T>` (links to other nodes) and `Embedded<T>` (owned
  sub-objects) are all plain properties.
- A relation that must be navigable from both sides is a class deriving from `OneToMany<,>`,
  `ManyToMany<,>`, `OneToOne<,>`, `OneOne<>` or `ManyMany<>`.
- Renaming a type or property loses the data under the old name unless its id is pinned with an
  attribute. `relatude validate` (from the Backend folder) warns about that and other model problems.

Reference: <https://db.relatude.com>
