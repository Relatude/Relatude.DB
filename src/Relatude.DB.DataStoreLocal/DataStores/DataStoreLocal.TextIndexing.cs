using Relatude.DB.Common;
using Relatude.DB.Datamodels;
using Relatude.DB.DataStores.Transactions;
using Relatude.DB.Tasks.TextIndexing;
using Relatude.DB.Transactions;
namespace Relatude.DB.DataStores;

public sealed partial class DataStoreLocal : IDataStore {
    public TextExtract[] GetTextExtract(IEnumerable<int> ids, TextIndexType indexType) {
        _lock.EnterReadLock();
        try {
            validateDatabaseState();
            var matchingIds = ids.Where(_nodes.Contains).ToArray();
            var nodes = _nodes.Get(matchingIds);
            Interlocked.Add(ref _noNodeGetsSinceClearCache, nodes.Length);
            List<TextExtract> extracts = [];
            foreach (var node in nodes) {
                if (node is NodeData nd) {
                    add(nd, null);
                } else if (node is NodeDataRevisions nr) {
                    foreach (var revision in nr.Revisions) {
                        if (revision.RevisionType == RevisionType.Published) add(revision, revision.RevisionId); // the container has no values
                    }
                }
            }
            // the search text of a text indexed type, and with it the version's links where they changed: a version
            // with nothing to write gives no extract
            void add(INodeData version, Guid? revisionId) {
                if (indexType != TextIndexType.PlainTextSearch) {
                    extracts.Add(new(version.__Id, getExtract(version, indexType), revisionId));
                    return;
                }
                var text = _definition.Datamodel.NodeTypes[version.NodeType].TextIndex == true ? getExtract(version, indexType) : null;
                linksToWrite(version, out var linkNodes, out var linkUrls);
                if (text == null && linkNodes == null && linkUrls == null) return;
                extracts.Add(new(version.__Id, text, revisionId) { LinkNodes = linkNodes, LinkUrls = linkUrls });
            }
            return extracts.ToArray();
        } finally {
            _lock.ExitReadLock();
        }
    }
    public int ReIndexAllText() {
        _lock.EnterReadLock();
        int[][] idsPerType;
        try {
            validateDatabaseState();
            // read the ids under the lock, queue outside it: queueing writes batches to the task
            // queue store, which is not work to hold a read lock over
            idsPerType = [.. _definition.Datamodel.NodeTypes.Values
                .Where(nodeType => nodeType.TextIndex == true)
                // the exact type only: every node is reached through its own type, and a type that
                // is not text indexed must not be pulled in by an indexed ancestor - the same rule
                // the transaction path applies when it decides what to index
                .Select(nodeType => _definition.GetAllIdsForTypeNoAccessControl(nodeType.Id, false).ToArray())];
        } finally {
            _lock.ExitReadLock();
        }
        var count = 0;
        foreach (var ids in idsPerType) {
            foreach (var id in ids) {
                EnqueueTask(new TextIndexTask(id));
                count++;
            }
        }
        LogInfo("Queued " + count.To1000N() + " nodes for text indexing. ");
        QueueMissingFileAnalyses();
        return count;
    }
    public int ReIndexText(IEnumerable<Guid> nodeTypeIds) {
        var wanted = nodeTypeIds.ToHashSet();
        _lock.EnterReadLock();
        List<(int[] ids, bool text, bool semantic)> perType;
        try {
            validateDatabaseState();
            // the exact types only, as in ReIndexAllText; a type indexed neither way has nothing to queue
            perType = [.. _definition.Datamodel.NodeTypes.Values
                .Where(nodeType => wanted.Contains(nodeType.Id))
                .Select(nodeType => (text: nodeType.TextIndex == true, semantic: _ai != null && nodeType.SemanticIndex == true, nodeType.Id))
                .Where(x => x.text || x.semantic)
                .Select(x => (_definition.GetAllIdsForTypeNoAccessControl(x.Id, false).ToArray(), x.text, x.semantic))];
        } finally {
            _lock.ExitReadLock();
        }
        var count = 0;
        foreach (var (ids, text, semantic) in perType) {
            foreach (var id in ids) {
                if (text) { EnqueueTask(new TextIndexTask(id)); count++; }
                if (semantic) { EnqueueTask(new SemanticIndexTask(id)); count++; }
            }
        }
        LogInfo("Queued " + count.To1000N() + " text and semantic indexing tasks for " + perType.Count + " node type" + (perType.Count == 1 ? "" : "s") + ". ");
        QueueMissingFileAnalyses(wanted);
        return count;
    }
    Guid[]? _textIndexedTypes; // read with the index record (readIndexRecord)
    const int oldestLookedAt = 20;
    /// <summary>
    /// Queues the stored nodes of the types that were not text indexed when the database was last open and are now, by
    /// the setting or in code: a node is otherwise indexed as it is written, so a search would go on finding none of them.
    /// </summary>
    void indexTypesNowTextIndexed() {
        try {
            var now = _definition.Datamodel.NodeTypes.Values.Where(t => t.TextIndex == true).Select(t => t.Id).ToHashSet();
            if (_textIndexedTypes != null && now.SetEquals(_textIndexedTypes)) return;
            List<int[]> added = [];
            _lock.EnterReadLock();
            try {
                validateDatabaseState();
                foreach (var type in now.Except(_textIndexedTypes ?? [])) {
                    var ids = _definition.GetAllIdsForTypeNoAccessControl(type, false).ToArray();
                    if (ids.Length > 0 && (_textIndexedTypes != null || !isTextMade(ids))) added.Add(ids);
                }
            } finally {
                _lock.ExitReadLock();
            }
            foreach (var id in added.SelectMany(ids => ids)) EnqueueTask(new TextIndexTask(id));
            _lock.EnterWriteLock();
            try {
                if (_state != DataStoreState.Open) return;
                _textIndexedTypes = [.. now];
                writeIndexRecord();
            } finally {
                _lock.ExitWriteLock();
            }
            if (added.Count > 0) LogInfo("Queued " + added.Sum(ids => ids.Length).To1000N() + " nodes of " + added.Count + " node type" + (added.Count == 1 ? "" : "s") + " for text indexing, as their text was not indexed before. ");
        } catch (Exception err) {
            LogError("Could not queue the nodes of the types that are text indexed now. ", err);
        }
    }
    // for a database from before the types were kept: the oldest nodes were written before a type was turned on
    bool isTextMade(int[] ids) => _nodes.Get([.. ids.Order().Take(oldestLookedAt).Where(_nodes.Contains)])
        .SelectMany(n => n is NodeDataRevisions r ? r.Revisions : (IEnumerable<INodeData>)[n])
        .Any(v => v.TryGetValue(NodeConstants.SystemTextIndexPropertyId, out var text) && text is string { Length: > 0 });
    public int ClearIndexedText(IEnumerable<Guid> nodeTypeIds) {
        var wanted = nodeTypeIds.ToHashSet();
        List<(int nodeId, Guid? revisionId)> targets = [];
        _lock.EnterReadLock();
        try {
            validateDatabaseState();
            var ids = _definition.Datamodel.NodeTypes.Values.Where(t => wanted.Contains(t.Id))
                .SelectMany(t => _definition.GetAllIdsForTypeNoAccessControl(t.Id, false).ToArray()).ToArray();
            // the text of a node with revisions is indexed per published revision, as in GetTextExtract
            foreach (var node in _nodes.Get(ids.Where(_nodes.Contains).ToArray())) {
                if (node is NodeData nd) targets.Add((nd.__Id, null));
                else if (node is NodeDataRevisions nr) foreach (var r in nr.Revisions) if (r.RevisionType == RevisionType.Published) targets.Add((nr.__Id, r.RevisionId));
            }
        } finally {
            _lock.ExitReadLock();
        }
        foreach (var batch in targets.Chunk(1000)) {
            var t = new TransactionData { SystemWrite = true };
            foreach (var (nodeId, revisionId) in batch) t.ForceUpdateProperty(nodeId, NodeConstants.SystemTextIndexPropertyId, revisionId, string.Empty);
            Execute(t);
        }
        if (targets.Count > 0) LogInfo("Cleared the indexed text of " + targets.Count.To1000N() + " nodes. ");
        return targets.Count;
    }
    string getExtract(INodeData node, TextIndexType indexType) {
        return indexType == TextIndexType.PlainTextSearch ? UtilsText.GetTextExtract(this, node) : UtilsText.GetSemanticExtract(this, node);
    }
}
