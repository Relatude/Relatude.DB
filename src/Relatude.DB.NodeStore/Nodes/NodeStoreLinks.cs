using Relatude.DB.Common;
using Relatude.DB.DataStores;

namespace Relatude.DB.Nodes;

/// <summary>
/// The links of a <see cref="NodeStore"/> (<see cref="NodeStore.Links"/>): what each node links to, read from its
/// values, and what links to a node or a URL, read from the link index of published versions. Asked in the store's
/// own context.
/// </summary>
public sealed class NodeStoreLinks {
    readonly NodeStore _store;
    internal NodeStoreLinks(NodeStore store) => _store = store;
    /// <summary>Whether links are indexed, and how much indexing is waiting.</summary>
    public LinkIndexStatus Status => _store.Datastore.GetLinkIndexStatus();
    /// <summary>The links of the version the context reads, or of the revision named, a draft too.</summary>
    public NodeLink[] From(Guid nodeId, Guid? revisionId = null) => _store.Datastore.GetLinksFrom(nodeId, null, revisionId);
    /// <summary>The ids of the nodes with a published version, in any language, that links to the node.</summary>
    public Guid[] To(Guid nodeId) => _store.Datastore.GetLinkSources(nodeId);
    /// <summary>The ids of the nodes with a published version, in any language, that links to the URL.</summary>
    public Guid[] ToUrl(string url) => _store.Datastore.GetLinkSources(url);
    /// <summary>The URLs published versions link to, in order, with how many nodes link to each.</summary>
    public LinkedUrl[] Urls(string? prefix = null, int skip = 0, int take = 100) => _store.Datastore.GetLinkedUrls(prefix, skip, take);
    /// <summary>Every node some published version links to, whether or not it still exists.</summary>
    public Guid[] TargetNodes() => _store.Datastore.GetLinkedNodeIds();
    /// <summary>Queues every node that can hold a link to have its links read again.</summary>
    public int ReIndex() => _store.Datastore.ReIndexLinks();
}
