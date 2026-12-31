using Relatude.DB.Datamodels;

namespace Relatude.DB.DataStores;

/// <summary>A version as the store's memory has it: the type of the node, and the meta.</summary>
public readonly record struct StoredVersion(Guid NodeType, IInnerNodeMeta Meta);

/// <summary>
/// Many nodes and, of each that has one version, which (<see cref="IDataStore.GetSingleVersions"/>). Many nodes share a
/// meta, so what it decides is worked out once for each of <see cref="Versions"/>, not once a node.
/// </summary>
public sealed class SingleVersions(int[] ids, int[] of, StoredVersion[] versions) {
    /// <summary>The number of each node in the store, in the order asked for; 0 for one that is not there.</summary>
    public int[] Ids => ids;
    /// <summary>The place in <see cref="Versions"/> of each node's version; -1 for a node with several, or one that is not there.</summary>
    public int[] Of => of;
    public StoredVersion[] Versions => versions;
}

/// <summary>
/// The values many nodes have in the index of a property (<see cref="IDataStore.GetIndexedValues"/>): what readers of
/// no culture read. Values held by many nodes may be there once.
/// </summary>
public sealed class IndexedValues(int[] of, Array values) {
    /// <summary>The place in <see cref="Values"/> of each node's value, in the order asked for; -1 for a node the index has none of.</summary>
    public int[] Of => of;
    /// <summary>An array of the property's own type: string[], decimal[], DateTime[]. It may hold more than the nodes asked about have.</summary>
    public Array Values => values;
}
