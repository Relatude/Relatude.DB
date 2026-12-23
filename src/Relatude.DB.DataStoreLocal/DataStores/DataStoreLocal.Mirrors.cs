using Relatude.DB.Common;
using Relatude.DB.Datamodels;
using Relatude.DB.DataStores.Definitions.PropertyTypes;
using Relatude.DB.DataStores.Indexes.Meta;
using Relatude.DB.Query;
namespace Relatude.DB.DataStores;

// Mirrors. An inner node that holds only a mark (NodeConstants.SystemMirrorOfPropertyId) shows the content of another
// node's embedded property: the node it names is where that content is kept and edited, and every list holding a
// mirror of it shows it. A mirror is stored as the mark alone. A reader is handed the content in its place, under the
// mirror's id and with the mark still on it, resolved here, after the context has picked the version of each node:
// so the version of the content is the one the reader's context reads, and what the reader may not be shown is left
// out. Writes keep a mirror a mirror (EmbeddedProperty.TransformFromOuterToInnerValue). Which nodes hold mirrors is
// kept in memory (MirrorRegistry), so a read of a node that holds none looks nothing up.
public sealed partial class DataStoreLocal {
    /// <summary>
    /// Under the read lock, where the read of the nodes is begun: the read of what their mirrors show, or null when
    /// none of them holds a mirror, which is all it is where no node does.
    /// </summary>
    internal MirrorRead? BeginMirrorRead(int id) {
        var registry = _definition.NodeTypeIndex.Mirrors;
        if (!registry.Any || !registry.TryGetMirrored(id, out var mirrored)) return null;
        return beginMirrorRead(mirrored, null);
    }
    internal MirrorRead? BeginMirrorRead(int[] ids) {
        var registry = _definition.NodeTypeIndex.Mirrors;
        if (!registry.Any) return null;
        HashSet<Guid>? all = null;
        HashSet<int>? hosts = null;
        foreach (var id in ids) {
            if (!registry.TryGetMirrored(id, out var mirrored)) continue;
            (hosts ??= []).Add(id);
            all ??= [];
            foreach (var m in mirrored) all.Add(m);
        }
        return all == null ? null : beginMirrorRead(all, hosts);
    }
    MirrorRead beginMirrorRead(IReadOnlyCollection<Guid> mirrored, HashSet<int>? hosts) {
        var guids = new List<Guid>(mirrored.Count);
        var ids = new List<int>(mirrored.Count);
        foreach (var guid in mirrored) {
            if (!_guids.TryGetId(guid, out int id)) continue; // gone: its mirrors show nothing
            guids.Add(guid);
            ids.Add(id);
        }
        return new MirrorRead(_definition, [.. guids], _nodes.BeginRead([.. ids], throwIfMissing: false), hosts);
    }
    /// <summary>
    /// Under the write lock: whether a writer in the context was handed the content of a stored mirror when it read the
    /// node holding it. A mirror that was not handed out and is left out of what is written is kept (the write rules).
    /// </summary>
    internal bool IsMirrorShown(Guid[] mark, EmbeddedProperty list, QueryContext ctx, out bool gone) {
        INodeDataInternal? node = null;
        gone = mark.Length < 2 || !_guids.TryGetId(mark[0], out int id) || !_nodes.TryGet(id, out node, out _);
        return !gone && MirrorRead.Shown(node, mark, list, GetOuterConverter(ctx)) != null;
    }
    public Guid[] GetMirrorHosts(Guid nodeId, QueryContext? ctx = null) {
        ctx ??= _defaultQueryCtx;
        enterReadLock(ctx);
        try {
            validateDatabaseState();
            var hosts = _definition.NodeTypeIndex.Mirrors.HostsOf(nodeId);
            if (hosts.Count == 0) return [];
            var readable = _definition.NodeTypeIndex.Readable(ctx);
            var result = new List<Guid>(hosts.Count);
            foreach (var host in hosts) if (readable.Has(host)) result.Add(_guids.GetGuid(host));
            return [.. result];
        } finally {
            _lock.ExitReadLock();
        }
    }
    public NodePath[] GetMirrors(Guid nodeId, QueryContext? ctx = null) {
        ctx ??= _defaultQueryCtx;
        OuterConverter outer;
        Stores.NodeStore.NodeRead read;
        Guid[] guids;
        enterReadLock(ctx);
        try {
            validateDatabaseState();
            var hosts = _definition.NodeTypeIndex.Mirrors.HostsOf(nodeId);
            if (hosts.Count == 0) return [];
            var readable = _definition.NodeTypeIndex.Readable(ctx);
            int[] ids = [.. hosts.Where(readable.Has).Order()];
            if (ids.Length == 0) return [];
            guids = [.. ids.Select(_guids.GetGuid)];
            outer = GetOuterConverter(ctx);
            read = _nodes.BeginRead(ids, throwIfMissing: false);
        } finally {
            _lock.ExitReadLock();
        }
        using (read) {
            var nodes = read.Complete(CancellationToken.None); // no store lock taken from here on
            var found = new List<NodePath>();
            for (var i = 0; i < nodes.Length; i++) {
                if (nodes[i] is not { } stored || !outer.TryToReadable(stored, out var version)) continue;
                mirrorsIn(version, new NodePath(guids[i]), nodeId, found);
            }
            return [.. found];
        }
    }
    // the stored node as it is: a mirror is its mark, so nothing below one is walked
    void mirrorsIn(INodeData node, NodePath at, Guid of, List<NodePath> found) {
        if (!_definition.NodeTypeIndex.EmbeddedPropertiesByType.TryGetValue(node.NodeType, out var propertyIds)) return;
        foreach (var propertyId in propertyIds) {
            if (!node.TryGetValue(propertyId, out var value) || value is not IInnerNodeDataMap map) continue;
            var list = at.CreatePropertyPath(propertyId);
            foreach (var inner in map) {
                if (inner.MirrorMark is { } mark) {
                    if (mark[0] == of) found.Add(list.CreatePathToInnerNode(inner.Id));
                } else {
                    mirrorsIn(inner, list.CreatePathToInnerNode(inner.Id), of, found);
                }
            }
        }
    }
}
/// <summary>
/// The read of what the mirrors of some nodes show, begun under the store's read lock with the read of the nodes
/// themselves (<see cref="DataStoreLocal.BeginMirrorRead(int)"/>) and used after the lock is let go. It takes no store
/// lock, and must not.
/// </summary>
internal sealed class MirrorRead(Definitions.Definition definition, Guid[] guids, Stores.NodeStore.NodeRead read, HashSet<int>? hosts) : IDisposable {
    Dictionary<Guid, INodeDataInternal>? _mirrored;
    Dictionary<Guid, INodeDataInternal> mirrored(CancellationToken cancel, ref int diskReads, ref int nodesFromDisk) {
        if (_mirrored != null) return _mirrored;
        var nodes = read.Complete(cancel, ref diskReads, ref nodesFromDisk);
        var byGuid = new Dictionary<Guid, INodeDataInternal>(guids.Length);
        for (var i = 0; i < guids.Length; i++) if (nodes[i] is { } node) byGuid[guids[i]] = node;
        return _mirrored = byGuid;
    }
    /// <summary>
    /// The node as the reader is handed it: a copy in which each mirror is replaced by what it shows the reader, or
    /// left out where it shows nothing. The node itself, and never changed, when it holds no mirror.
    /// </summary>
    public INodeDataExternal Resolve(INodeDataExternal node, in OuterConverter outer, CancellationToken cancel = default) {
        int diskReads = 0, nodesFromDisk = 0;
        return Resolve(node, outer, cancel, ref diskReads, ref nodesFromDisk);
    }
    public INodeDataExternal Resolve(INodeDataExternal node, in OuterConverter outer, CancellationToken cancel, ref int diskReads, ref int nodesFromDisk) {
        if (hosts != null && !hosts.Contains(node.__Id)) return node;
        var shown = mirrored(cancel, ref diskReads, ref nodesFromDisk);
        var lists = resolved(node, shown, outer, 8);
        if (lists == null) return node; // the version read holds none
        NodeDataAbstract copy = node switch {
            NodeData plain => plain.CopySharing(),
            NodeDataRevision revision => revision.CopySharing(),
            _ => throw new NotSupportedException("A node of type " + node.GetType().Name + " cannot hold mirrors. "),
        };
        foreach (var (propertyId, list) in lists) copy.AddOrUpdate(propertyId, list);
        copy.EnsureReadOnly(); // it shares lists with the cached node, as that node is shared
        return (INodeDataExternal)copy;
    }
    // the embedded lists of the node in which something is shown in place of a mirror, at any depth; null when none is
    List<(Guid propertyId, IInnerNodeDataMap list)>? resolved(INodeData node, Dictionary<Guid, INodeDataInternal> shown, in OuterConverter outer, int depthLeft) {
        if (!definition.NodeTypeIndex.EmbeddedPropertiesByType.TryGetValue(node.NodeType, out var propertyIds)) return null;
        List<(Guid, IInnerNodeDataMap)>? lists = null;
        foreach (var propertyId in propertyIds) {
            if (!node.TryGetValue(propertyId, out var value) || value is not IInnerNodeDataMap map) continue;
            List<NodeData>? items = null; // made at the first item that differs
            var at = 0;
            foreach (var inner in map) {
                NodeData? item = inner;
                if (inner.MirrorMark is { } mark) {
                    shown.TryGetValue(mark[0], out var of);
                    item = definition.Properties[propertyId] is EmbeddedProperty list ? Shown(of, mark, list, outer)?.CopySharingAs(inner.Id) : null;
                    item?.AddOrUpdate(NodeConstants.SystemMirrorOfPropertyId, mark);
                } else if (depthLeft > 0 && resolved(inner, shown, outer, depthLeft - 1) is { } nested) {
                    item = inner.CopySharing();
                    foreach (var (nestedId, nestedList) in nested) item.AddOrUpdate(nestedId, nestedList);
                }
                if (items == null && !ReferenceEquals(item, inner)) {
                    items = new(map.Count);
                    foreach (var before in map) {
                        if (items.Count == at) break;
                        items.Add(before);
                    }
                }
                if (items != null && item != null) items.Add(item);
                at++;
            }
            if (items != null && definition.Properties[propertyId].Model is Datamodels.Properties.EmbeddedPropertyModel model) {
                (lists ??= []).Add((propertyId, model.CreateInnerNodeDataMap(map.PropertyPath!, items)));
            }
        }
        return lists;
    }
    /// <summary>
    /// What a mirror shows a reader: the content of the embedded property it names, in the version of that node the
    /// reader's context reads. Null where there is nothing to show the reader: the node is gone, the reader reads no
    /// version of it or may not read it, it is in the wastebin, its property is empty, its content is a mirror itself
    /// (one level is followed), or the content is of a type the list holding the mirror does not take.
    /// </summary>
    internal static NodeData? Shown(INodeDataInternal? of, Guid[] mark, EmbeddedProperty list, in OuterConverter outer) {
        if (of == null || mark.Length < 2 || !outer.TryToShown(of, out var version)) return null;
        if (!version.TryGetValue(mark[1], out var value) || value is not IInnerNodeDataMap content) return null;
        foreach (var inner in content) return inner.MirrorMark == null && list.Takes(inner.NodeType) ? inner : null;
        return null;
    }
    public void Dispose() => read.Dispose();
}
