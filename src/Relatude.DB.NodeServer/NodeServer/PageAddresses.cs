using Relatude.DB.Datamodels;
using Relatude.DB.Datamodels.Properties;
using Relatude.DB.DataStores;

namespace Relatude.DB.NodeServer;

/// <summary>What an editing tool keeps to for addresses, as the store leaves it to whoever writes: a new page's follows its name, and a moved one's is checked where it came.</summary>
public static class PageAddresses {
    static readonly Guid _page = new("3d3c10ca-0b05-9da2-2faa-ae821647f5b5"); // IPage of Relatude.DB.Web, which pins it

    public static bool IsPage(NodeTypeModel type) => type.ThisAndAllInheritedTypes.ContainsKey(_page);

    /// <summary>Adds the node that a link between the two, made or taken away, moves in the tree URLs are built from. Most relations move none.</summary>
    public static void AddMoved(IDataStore store, RelationPropertyModel property, Guid node, Guid other, HashSet<Guid> moved) {
        if (!store.IsUrlParentRelation(property.RelationId, out var parentIsSource)) return;
        moved.Add(property.FromTargetToSource == parentIsSource ? node : other);
    }
}
