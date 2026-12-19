using Relatude.DB.Datamodels;
using Relatude.DB.DataStores.Stores;
using Relatude.DB.Serialization;

namespace Relatude.DB.DataStores;

// Node versions: every write of a node appends the full node to the log together with the position
// of the node's previous version in the same file (the version chain), so older versions are found
// by following the chain backwards — one read per version — instead of scanning the log. The
// primary log holds the versions since the last log rewrite; the secondary backup log survives
// rewrites and extends the reach. Versions are read straight from the log files and never cached.
public sealed partial class DataStoreLocal : IDataStore {
    public NodeVersionData[] FindOlderVersions(Guid nodeId, int maxCount = 100, QueryContext? ctx = null) {
        validateDatabaseState();
        if (maxCount <= 0) return [];
        if (_wal.GetQueueActionCount() > 0) FlushToDisk(false, 0); // versions are read from the log files, so queued writes must reach them first
        _lock.EnterReadLock();
        try {
            validateDatabaseState();
            if (!_guids.TryGetId(nodeId, out var id)) return []; // unknown or deleted nodes have no reachable chain head
            if (!_nodes.TryGetSegment(id, out var currentSegment)) return [];
            var records = _wal.CollectOlderVersions(id, nodeId, currentSegment, maxCount);
            var ordered = records.OrderByDescending(r => r.Timestamp).ToList();
            // a log rewrite re-writes the then-current version under a fresh timestamp while the
            // secondary log keeps the original record; identical adjacent versions carry no
            // information, so collapse them to the oldest. Compared through one re-serialization,
            // never on stored bytes: deserializing materializes datamodel defaults, so stored bytes
            // differ between a record and its rewrite even when the content is identical:
            if (ordered.Count > 1) {
                var normalized = ordered.Select(r => {
                    var ms = new MemoryStream();
                    ToBytes.NodeData(r.Node, Datamodel, ms);
                    return ms.ToArray();
                }).ToList();
                for (var i = ordered.Count - 2; i >= 0; i--) {
                    if (normalized[i].AsSpan().SequenceEqual(normalized[i + 1])) {
                        ordered.RemoveAt(i);
                        normalized.RemoveAt(i);
                    }
                }
            }
            if (selectedRevision(id, nodeId, ctx) is { } picked) return versionsOfRevision(picked, ordered, maxCount);
            return ordered.Take(maxCount).Select(r => new NodeVersionData {
                Source = r.Source,
                Timestamp = r.Timestamp,
                Node = ToOuter(r.Node, ctx),
            }).ToArray();
        } finally {
            _lock.ExitReadLock();
        }
    }

    NodeDataRevision? selectedRevision(int id, Guid nodeId, QueryContext? ctx) {
        if (ctx?.SelectedRevisions is not { } selected) return null;
        if (!_nodes.TryGet(id, out var current, out _) || current is not NodeDataRevisions revs) return null;
        foreach (var s in selected) {
            if (s.NodeId != nodeId) continue;
            var r = revs.Revisions.FirstOrDefault(r => r.RevisionKey == s.RevisionId);
            if (r != null) return r;
        }
        return null;
    }

    // a revision's key changes with its type, so its older versions are found by its id; the node's versions from
    // before revisions were enabled are the first revision's, and a write of another revision alone is not a version
    NodeVersionData[] versionsOfRevision(NodeDataRevision current, List<NodeVersionRecord> ordered, int maxCount) {
        var revisionId = current.RevisionId;
        var first = ordered.Select(r => r.Node).LastOrDefault(n => n is NodeDataRevisions) as NodeDataRevisions;
        var plainIsIt = first is { Revisions.Length: 1 } && first.Revisions[0].RevisionId == revisionId;
        byte[] bytesOf(INodeDataExternal node) {
            var ms = new MemoryStream();
            ToBytes.NodeData(node is NodeDataRevision rev ? new NodeDataRevisions(rev.Id, rev.__Id, rev.NodeType, [rev]) : (INodeData)node, Datamodel, ms);
            return ms.ToArray();
        }
        var newer = bytesOf(current);
        var result = new List<(NodeVersionRecord record, INodeDataExternal node, byte[] bytes)>();
        foreach (var r in ordered) {
            INodeDataExternal? node = r.Node switch {
                NodeDataRevisions revs => revs.Revisions.FirstOrDefault(x => x.RevisionId == revisionId),
                NodeData plain when plainIsIt => plain,
                _ => null,
            };
            if (node == null) continue;
            var bytes = bytesOf(node);
            if (result.Count == 0 && bytes.AsSpan().SequenceEqual(newer)) continue;
            if (result.Count > 0 && result[^1].bytes.AsSpan().SequenceEqual(bytes)) result[^1] = (r, node, bytes);
            else result.Add((r, node, bytes));
        }
        return result.Take(maxCount).Select(v => new NodeVersionData {
            Source = v.record.Source,
            Timestamp = v.record.Timestamp,
            Node = v.node,
        }).ToArray();
    }
}
