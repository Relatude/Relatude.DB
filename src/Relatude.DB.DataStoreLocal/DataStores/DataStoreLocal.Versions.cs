using Relatude.DB.Datamodels;
using Relatude.DB.DataStores.Stores;
using Relatude.DB.Serialization;

namespace Relatude.DB.DataStores;

// Node versions: every write of a node appends the full node to the log together with the position
// of the node's previous version in the same file (the version chain), so older versions are found
// by following the chain backwards — one read per version — instead of scanning the log. The
// primary log holds the versions since the last log rewrite; the secondary backup log survives
// rewrites and extends the reach. Versions are read straight from the log files and never cached.
// A version is a save: the write an indexing task makes after it, of the search text, the vector or the
// links of the same values, is none of its own (contentOf).
public sealed partial class DataStoreLocal : IDataStore {
    public NodeVersionData[] FindOlderVersions(Guid nodeId, int maxCount = 100, QueryContext? ctx = null) {
        validateDatabaseState();
        if (maxCount <= 0) return [];
        if (_wal.GetQueueActionCount() > 0) FlushToDisk(false, 0); // versions are read from the log files, so queued writes must reach them first
        _lock.EnterReadLock();
        try {
            validateDatabaseState();
            if (!_guids.TryGetId(nodeId, out var id)) return []; // unknown or deleted nodes have no reachable chain head
            if (!_nodes.TryGetSegment(id, out var currentSegment) || !_nodes.TryGet(id, out var inMemory, out _)) return [];
            // read back as the log's records are: deserializing materializes datamodel defaults, so the
            // node in memory, or the stored bytes, would differ from a record of the same content
            using var ms = new MemoryStream();
            ToBytes.NodeData(inMemory, Datamodel, ms);
            ms.Position = 0;
            var current = FromBytes.NodeData(Datamodel, ms, null);
            var currentContent = contentOf(current);
            var records = _wal.CollectOlderVersions(id, nodeId, currentSegment, maxCount, currentContent, contentOf);
            var ordered = records.OrderByDescending(r => r.Timestamp).ToList();
            // several writes can hold the same content: a save and the indexing after it, or the copy a log
            // rewrite makes under a fresh timestamp of a version the secondary log has the original of. The
            // oldest, the save itself, stands for them; those with the content of the node as it is now are the
            // current version, not an older one:
            for (var i = ordered.Count - 2; i >= 0; i--) {
                if (ordered[i].Content.AsSpan().SequenceEqual(ordered[i + 1].Content)) ordered.RemoveAt(i);
            }
            if (ordered.Count > 0 && ordered[0].Content.AsSpan().SequenceEqual(currentContent)) ordered.RemoveAt(0);
            if (selectedRevision(current, nodeId, ctx) is { } picked) return versionsOfRevision(picked, current, ordered, maxCount);
            return ordered.Take(maxCount).Select(r => new NodeVersionData {
                Source = r.Source,
                Timestamp = r.Timestamp,
                Node = ToOuter(r.Node, ctx),
            }).ToArray();
        } finally {
            _lock.ExitReadLock();
        }
    }

    // what a write of a node holds that someone wrote: everything but what the engine indexes of it
    // (NodeConstants.IsIndexProperty), in an order of its own, as one node may hold its values in another than the next
    byte[] contentOf(INodeData node) {
        using var ms = new MemoryStream();
        if (node is NodeDataRevisions revs) foreach (var r in revs.Revisions) write(r);
        else write(node);
        return ms.ToArray();
        void write(INodeData version) {
            var values = new Properties<object>(version.ValueCount);
            foreach (var v in version.Values.Where(v => !NodeConstants.IsIndexProperty(v.PropertyId)).OrderBy(v => v.PropertyId)) values.Add(v.PropertyId, v.Value);
            ms.Write((version is NodeDataRevision r ? r.RevisionId : Guid.Empty).ToByteArray());
            ToBytes.NodeData(new NodeData(version.Id, version.__Id, version.NodeType, version.CreatedUtc, version.ChangedUtc, values, version.Meta), Datamodel, ms);
        }
    }

    static NodeDataRevision? selectedRevision(INodeData current, Guid nodeId, QueryContext? ctx) {
        if (ctx?.SelectedRevisions is not { } selected || current is not NodeDataRevisions revs) return null;
        foreach (var s in selected) {
            if (s.NodeId != nodeId) continue;
            var r = revs.Revisions.FirstOrDefault(r => r.RevisionKey == s.RevisionId);
            if (r != null) return r;
        }
        return null;
    }

    // a revision's key changes with its type, so its older versions are found by its id; the node's versions from
    // before revisions were enabled are the first revision's, and a write of another revision alone is not a version
    NodeVersionData[] versionsOfRevision(NodeDataRevision current, INodeData node, List<NodeVersionRecord> ordered, int maxCount) {
        var revisionId = current.RevisionId;
        // the node as it is now, where every older version is from before it had revisions
        var first = (ordered.Select(r => r.Node).LastOrDefault(n => n is NodeDataRevisions) ?? node) as NodeDataRevisions;
        var plainIsIt = first is { Revisions.Length: 1 } && first.Revisions[0].RevisionId == revisionId;
        var newer = contentOf(current);
        var result = new List<(NodeVersionRecord record, INodeDataExternal node, byte[] bytes)>();
        foreach (var r in ordered) {
            INodeDataExternal? version = r.Node switch {
                NodeDataRevisions revs => revs.Revisions.FirstOrDefault(x => x.RevisionId == revisionId),
                NodeData plain when plainIsIt => plain,
                _ => null,
            };
            if (version == null) continue;
            var bytes = contentOf(version);
            if (result.Count == 0 && bytes.AsSpan().SequenceEqual(newer)) continue;
            if (result.Count > 0 && result[^1].bytes.AsSpan().SequenceEqual(bytes)) result[^1] = (r, version, bytes);
            else result.Add((r, version, bytes));
        }
        return result.Take(maxCount).Select(v => new NodeVersionData {
            Source = v.record.Source,
            Timestamp = v.record.Timestamp,
            Node = v.node,
        }).ToArray();
    }
}
