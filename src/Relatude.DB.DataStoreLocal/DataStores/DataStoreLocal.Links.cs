using Relatude.DB.Common;
using Relatude.DB.Datamodels;
using Relatude.DB.DataStores.Definitions.PropertyTypes;
using Relatude.DB.DataStores.Indexes;
using Relatude.DB.DataStores.Sets;
using Relatude.DB.DataStores.Transactions;
using Relatude.DB.Query.Expressions;
using Relatude.DB.Tasks;
using Relatude.DB.Tasks.TextIndexing;
using Relatude.DB.Transactions;
namespace Relatude.DB.DataStores;

// The link index: which nodes and URLs each published version links to, kept in two internal properties of every
// type (NodeConstants.SystemLinkNodesPropertyId, SystemLinkUrlsPropertyId) and indexed as any array property is.
// The values are made by the text indexing task, with the search text, from the version's own values (LinkExtractor),
// so they follow the log, reverts and rewrites with nothing of their own. A version keeps them through an ordinary
// update, and the task writes them only when they changed, so most saves cost a read and no second write.
public sealed partial class DataStoreLocal {
    LinkExtractor? _linkExtractor;
    internal LinkExtractor LinkExtractor => _linkExtractor ??= new(this);
    /// <summary>Whether a write of a node of the type has its links indexed: the setting, and a property that can hold one.</summary>
    internal bool IndexesLinksOf(Guid nodeTypeId) => _settings.EnableLinkIndex && LinkExtractor.Bears(nodeTypeId);
    /// <summary>
    /// The nodes whose mirrors a transaction added or took away (MirrorRegistry.Touched), of a type that can hold no
    /// link and so has nothing indexed at a write: their links are indexed all the same, as a mirror is a link.
    /// Nothing is queued by a transaction that touches no mirror.
    /// </summary>
    void queueMirrorLinks(List<int>? touched, List<KeyValuePair<TaskData, string?>> newTasks) {
        if (touched == null) return;
        foreach (var id in touched.Distinct()) {
            if (!_definition.NodeTypeIndex.TryGetType(id, out var typeId) || LinkExtractor.Bears(typeId)) continue;
            newTasks.Add(new(new TextIndexTask(id), null));
        }
    }

    /// <summary>What was indexed how, kept in the index record: the nodes of a type it differs for are indexed again.</summary>
    sealed class LinkIndexRecord {
        public int Version { get; set; }
        /// <summary>By node type, its properties that can hold a link; none while the index is off.</summary>
        public Dictionary<Guid, Guid[]> Types { get; set; } = [];
    }
    LinkIndexRecord? _linkIndexRecord; // read with the index record (readIndexRecord)
    bool _linkIndexFollowed; // the setting as the record was last brought in line with

    /// <summary>
    /// Sets the links a write gives a version at commit, where its text is made at commit too (instant indexing).
    /// Nothing is stored for a version that has no links and never had.
    /// </summary>
    internal void SetLinksAtCommit(INodeData version) {
        var (nodes, urls) = LinkExtractor.Targets(version);
        if (nodes.Length > 0 || version.Contains(NodeConstants.SystemLinkNodesPropertyId)) version.AddOrUpdate(NodeConstants.SystemLinkNodesPropertyId, nodes);
        if (urls.Length > 0 || version.Contains(NodeConstants.SystemLinkUrlsPropertyId)) version.AddOrUpdate(NodeConstants.SystemLinkUrlsPropertyId, urls);
    }
    // What the indexing task writes of a version's links: each value only when it differs from the one held. A type
    // that no longer has a property holding links has the values it holds emptied.
    void linksToWrite(INodeData version, out Guid[]? nodes, out string[]? urls) {
        nodes = null;
        urls = null;
        if (!_settings.EnableLinkIndex) return;
        var holdsNodes = version.TryGetValue(NodeConstants.SystemLinkNodesPropertyId, out var n) && n is Guid[] { Length: > 0 };
        var holdsUrls = version.TryGetValue(NodeConstants.SystemLinkUrlsPropertyId, out var u) && u is string[] { Length: > 0 };
        if (!holdsNodes && !holdsUrls && !LinkExtractor.Bears(version.NodeType) && !_definition.NodeTypeIndex.Mirrors.TryGetMirrored(version.__Id, out _)) return;
        var (madeNodes, madeUrls) = LinkExtractor.Targets(version);
        if (!madeNodes.AsSpan().SequenceEqual(holdsNodes ? (Guid[])n! : [])) nodes = madeNodes;
        if (!madeUrls.AsSpan().SequenceEqual(holdsUrls ? (string[])u! : [])) urls = madeUrls;
    }

    /// <summary>
    /// Brings what is indexed in line with the setting and the datamodel: with links indexed, the nodes of every type
    /// whose link-holding properties are not the ones the record has (all of them the first time, and after the index
    /// was off) are queued. Called when the store has opened, and when the setting changes while it is open.
    /// </summary>
    void syncLinkIndex() {
        var on = _settings.EnableLinkIndex;
        Dictionary<Guid, Guid[]> now = [];
        if (on) {
            foreach (var type in _definition.Datamodel.NodeTypes.Values) {
                var properties = LinkExtractor.BearingProperties(type.Id);
                if (properties.Length > 0) now[type.Id] = properties;
            }
        }
        var before = _linkIndexRecord;
        var sameVersion = before?.Version == LinkExtractor.Version;
        List<Guid> changed = [];
        if (on) {
            foreach (var (typeId, properties) in now) {
                if (!sameVersion || !before!.Types.TryGetValue(typeId, out var had) || !had.AsSpan().SequenceEqual(properties)) changed.Add(typeId);
            }
            // a type that held links and no longer can: its nodes are read once more, which empties what they hold
            if (before != null) changed.AddRange(before.Types.Keys.Where(id => !now.ContainsKey(id) && _definition.Datamodel.NodeTypes.ContainsKey(id)));
        }
        var queued = changed.Count > 0 ? queueLinkIndexing(changed) : 0;
        var same = sameVersion && before!.Types.Count == now.Count && changed.Count == 0;
        _linkIndexFollowed = on;
        if (same) return;
        _lock.EnterWriteLock();
        try {
            if (_state != DataStoreState.Open) return;
            _linkIndexRecord = new() { Version = LinkExtractor.Version, Types = now };
            writeIndexRecord();
        } finally {
            _lock.ExitWriteLock();
        }
        if (queued > 0) LogInfo("Queued " + queued.To1000N() + " nodes of " + changed.Count + " node type" + (changed.Count == 1 ? "" : "s") + " for link indexing. ");
    }
    /// <summary>Called when the store has opened, and at every round of the task queue, where it takes up a change to the setting.</summary>
    internal void FollowLinkIndexSetting(bool atOpen = false) {
        if (_state != DataStoreState.Open || (!atOpen && _settings.EnableLinkIndex == _linkIndexFollowed)) return;
        try {
            syncLinkIndex();
        } catch (Exception err) {
            LogError("Could not bring the link index in line with its setting. ", err);
        }
    }
    int queueLinkIndexing(IEnumerable<Guid> nodeTypeIds) {
        var wanted = nodeTypeIds.ToHashSet();
        int[][] idsPerType;
        _lock.EnterReadLock();
        try {
            validateDatabaseState();
            // each type exactly, as text indexing queues: every node is reached through its own type
            idsPerType = [.. _definition.Datamodel.NodeTypes.Values.Where(t => wanted.Contains(t.Id))
                .Select(t => _definition.GetAllIdsForTypeNoAccessControl(t.Id, false).ToArray())];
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
        return count;
    }
    public int ReIndexLinks(IEnumerable<Guid>? nodeTypeIds = null) {
        if (!_settings.EnableLinkIndex) return 0;
        var wanted = nodeTypeIds?.ToHashSet();
        var types = _definition.Datamodel.NodeTypes.Keys.Where(id => (wanted == null || wanted.Contains(id)) && LinkExtractor.Bears(id)).ToList();
        var count = queueLinkIndexing(types);
        LogInfo("Queued " + count.To1000N() + " nodes for link indexing. ");
        return count;
    }
    public int ClearIndexedLinks() {
        List<(int nodeId, Guid? revisionId, bool nodes, bool urls)> targets = [];
        _lock.EnterReadLock();
        try {
            validateDatabaseState();
            var ids = new HashSet<int>();
            foreach (var p in new[] { NodeConstants.SystemLinkNodesPropertyId, NodeConstants.SystemLinkUrlsPropertyId }) {
                foreach (var index in _definition.Properties[p].AllIndexes) {
                    if (index is IGuidArrayIndex guids) foreach (var value in guids.GetUniqueValues().ToArray()) ids.UnionWith(guids.Filter(allNodes(), IndexOperator.Equal, value).Enumerate());
                    if (index is IStringArrayIndex strings) foreach (var value in strings.GetUniqueValues().ToArray()) ids.UnionWith(strings.Filter(allNodes(), IndexOperator.Equal, value).Enumerate());
                }
            }
            foreach (var node in _nodes.Get([.. ids.Where(_nodes.Contains)])) {
                if (node is NodeData nd) add(nd, null);
                else if (node is NodeDataRevisions nr) foreach (var r in nr.Revisions) add(r, r.RevisionId);
            }
            void add(INodeData version, Guid? revisionId) {
                var nodes = version.Contains(NodeConstants.SystemLinkNodesPropertyId);
                var urls = version.Contains(NodeConstants.SystemLinkUrlsPropertyId);
                if (nodes || urls) targets.Add((version.__Id, revisionId, nodes, urls));
            }
        } finally {
            _lock.ExitReadLock();
        }
        foreach (var batch in targets.Chunk(1000)) {
            var t = new TransactionData { SystemWrite = true };
            foreach (var (nodeId, revisionId, nodes, urls) in batch) {
                List<Guid> ids = [];
                List<object> values = [];
                if (nodes) { ids.Add(NodeConstants.SystemLinkNodesPropertyId); values.Add(Array.Empty<Guid>()); }
                if (urls) { ids.Add(NodeConstants.SystemLinkUrlsPropertyId); values.Add(Array.Empty<string>()); }
                t.Add(new NodePropertyAction(NodePropertyOperation.ForceUpdate, null, null, [nodeId], revisionId is { } r ? [r] : null, [.. ids], [.. values]));
            }
            Execute(t);
        }
        if (targets.Count > 0) LogInfo("Cleared the indexed links of " + targets.Count.To1000N() + " versions. ");
        return targets.Count;
    }

    // ---- reads ----

    IdSet allNodes() => _definition.GetAllIdsForTypeNoAccessControl(NodeConstants.BaseNodeTypeId, true);

    public bool IsOwnUrl(string url) => _urls.Manager.IsOwnUrl(url);
    public NodeLink[] GetLinksFrom(Guid nodeId, QueryContext? ctx = null, Guid? revisionId = null) {
        _lock.EnterReadLock();
        try {
            validateDatabaseState();
            if (!_guids.TryGetId(nodeId, out int id) || !_nodes.TryGet(id, out var stored, out _)) return [];
            var outer = GetOuterConverter(ctx);
            INodeData? version = null;
            if (revisionId is { } named) {
                // the version named, a draft too, when the reader may read it
                if (stored is NodeDataRevisions held && held.Revisions.FirstOrDefault(r => r.RevisionId == named) is { } revision && outer.MayRead(revision)) version = revision;
            } else if (outer.TryToReadable(stored, out var read)) {
                version = read;
            }
            return version == null ? [] : [.. LinkExtractor.Extract(version)];
        } finally {
            _lock.ExitReadLock();
        }
    }
    public Guid[] GetLinkSources(Guid targetNodeId, QueryContext? ctx = null) =>
        linkSources<IGuidArrayIndex, Guid>(NodeConstants.SystemLinkNodesPropertyId, targetNodeId, ctx);
    public Guid[] GetLinkSources(string url, QueryContext? ctx = null) =>
        LinkUrl.Normalize(url) is { } normalized ? linkSources<IStringArrayIndex, string>(NodeConstants.SystemLinkUrlsPropertyId, normalized, ctx) : [];
    // In any language: a culture's index holds what its readers read, so the nodes linking to a target in some
    // language are those of every index together. Of them, the ones the context reads.
    Guid[] linkSources<TIndex, TValue>(Guid propertyId, TValue value, QueryContext? ctx) where TIndex : class, IValueArrayIndex<TValue> where TValue : notnull {
        ctx ??= _defaultQueryCtx;
        enterReadLock(ctx);
        try {
            validateDatabaseState();
            _queryActivity.Record();
            var ids = sourcesOf<TIndex, TValue>(propertyId, value, _definition.GetAllIdsForType(NodeConstants.BaseNodeTypeId, ctx));
            var guids = new Guid[ids.Count];
            var i = 0;
            foreach (var id in ids.Enumerate()) guids[i++] = _guids.GetGuid(id);
            return guids;
        } finally {
            _lock.ExitReadLock();
        }
    }
    /// <summary>Of a set, the nodes linking to the value in any language. Under the read lock.</summary>
    internal IdSet sourcesOf<TIndex, TValue>(Guid propertyId, TValue value, IdSet within) where TIndex : class, IValueArrayIndex<TValue> where TValue : notnull {
        List<IdSet> sets = [];
        foreach (var index in _definition.Properties[propertyId].AllIndexes) {
            if (index is not TIndex typed || typed.MaxCount(IndexOperator.Equal, value) == 0) continue;
            var set = typed.Filter(within, IndexOperator.Equal, value);
            if (set.Count > 0) sets.Add(set);
        }
        return sets.Count switch { 0 => IdSet.Empty, 1 => sets[0], _ => _definition.Sets.Union(sets) };
    }
    public LinkedUrl[] GetLinkedUrls(string? prefix = null, int skip = 0, int take = 100) {
        _lock.EnterReadLock();
        try {
            validateDatabaseState();
            var urls = new HashSet<string>(StringComparer.Ordinal);
            foreach (var index in _definition.Properties[NodeConstants.SystemLinkUrlsPropertyId].AllIndexes) {
                if (index is not IStringArrayIndex strings) continue;
                foreach (var url in strings.GetUniqueValues()) if (prefix == null || url.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) urls.Add(url);
            }
            var all = allNodes();
            return [.. urls.Order(StringComparer.Ordinal).Skip(Math.Max(0, skip)).Take(Math.Max(0, take))
                .Select(url => new LinkedUrl(url, sourcesOf<IStringArrayIndex, string>(NodeConstants.SystemLinkUrlsPropertyId, url, all).Count))
                .Where(u => u.Nodes > 0)];
        } finally {
            _lock.ExitReadLock();
        }
    }
    public Guid[] GetLinkedNodeIds() {
        _lock.EnterReadLock();
        try {
            validateDatabaseState();
            var targets = new HashSet<Guid>();
            foreach (var index in _definition.Properties[NodeConstants.SystemLinkNodesPropertyId].AllIndexes) {
                if (index is IGuidArrayIndex guids) targets.UnionWith(guids.GetUniqueValues().Where(v => guids.MaxCount(IndexOperator.Equal, v) > 0));
            }
            return [.. targets];
        } finally {
            _lock.ExitReadLock();
        }
    }
    public LinkIndexStatus GetLinkIndexStatus() {
        var type = new[] { typeof(TextIndexTask).FullName! };
        BatchState[] waiting = [BatchState.Pending, BatchState.Running];
        var queued = TaskQueue.GetBatchMeta(waiting, type, [], 0, int.MaxValue, out _).Sum(b => b.TaskCount);
        if (TaskQueuePersisted != null) queued += TaskQueuePersisted.GetBatchMeta(waiting, type, [], 0, int.MaxValue, out _).Sum(b => b.TaskCount);
        return new() { Enabled = _settings.EnableLinkIndex, Queued = queued };
    }
}
