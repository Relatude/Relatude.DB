using Relatude.DB.Common;
using Relatude.DB.Datamodels;
using Relatude.DB.DataStores;
using Relatude.DB.DataStores.Definitions.PropertyTypes;
using Relatude.DB.DataStores.Indexes;
using Relatude.DB.DataStores.Sets;
namespace Relatude.DB.Query.Data;

internal class SearchQueryResultData : ISearchQueryResultData, IDeferredNodeRetrieval {
    DataStoreLocal _db;
    StringProperty _searchProperty;
    IEnumerable<RawSearchHit> _rawHits;
    List<SearchResultHitData>? _hits;
    Metrics _metrics;
    QueryContext _ctx;
    public SearchQueryResultData(DataStoreLocal db, Metrics metrics, List<IncludeBranch>? includeBranches, StringProperty searchProperty, string search,
        IEnumerable<RawSearchHit> hits, int pageUsed, int? pageSizeUsed, int totalHits, bool capped, double innerSearchTimeMs, QueryContext ctx) {
        Search = search;
        _metrics = metrics;
        _rawHits = hits;
        _ctx = ctx;
        PageIndexUsed = pageUsed;
        PageSizeUsed = pageSizeUsed;
        TotalCount = totalHits;
        Capped = capped;
        InnerSearchTimeMs = innerSearchTimeMs;
        _db = db;
        _searchProperty = searchProperty;
        _includeBranches = includeBranches;
    }
    public string Search { get; }
    public List<SearchResultHitData> Hits {
        get {
            EnsureRetrivalOfRelationNodesDataBeforeExitingReadLock(_metrics);
            return _hits!;
        }
    }

    public int Count => Hits.Count;
    public int TotalCount { get; }
    public bool Capped { get; }
    public double InnerSearchTimeMs { get; }
    public int PageIndexUsed { get; }
    public int? PageSizeUsed { get; }
    public double DurationMs { get; set; }

    List<IncludeBranch>? _includeBranches;
    public void IncludeBranch(IncludeBranch relationPropertyIdBranch) {
        if (_includeBranches == null) _includeBranches = new();
        _includeBranches.Add(relationPropertyIdBranch);
    }
    public void EnsureRetrivalOfRelationNodesDataBeforeExitingReadLock(Metrics metrics) {
        if (_hits != null) return;
        using var pending = beginNodes(metrics);
        setHits(pending.Complete(_ctx.CancellationToken));
    }
    // the node data is read after the read lock is let go; the hits are built from it right after
    public PendingRetrieval? BeginRetrievalUnderReadLock(Metrics metrics) {
        if (_hits != null) return null;
        return new PendingRetrieval(beginNodes(metrics), setHits);
    }
    PendingNodeData beginNodes(Metrics metrics) {
        // the hits are taken while the lock is held: setHits may run after it is let go
        _rawHits = _rawHits as RawSearchHit[] ?? _rawHits.ToArray();
        if (_includeBranches != null) _includeBranches = IncludeUtil.JoinPathsToUniqueBranches(_includeBranches);
        var ids = IdSet.UncachableSet(new FixedOrderedSet(_rawHits.Select(h => h.NodeId), metrics.NodeCount));
        return IncludeUtil.BeginNodesWithIncludes(metrics, ids, _db, _includeBranches, _ctx);
    }
    void setHits(INodeDataExternal[] nodes) {
        var hits = new List<SearchResultHitData>(_rawHits.Count());
        var nodeIdsById = nodes.ToDictionary(n => n.__Id, n => n);
        // the words the hits were found by, so a sample marks a replacement's words too
        var searchTerms = _searchProperty.TermsOf(Search, _searchProperty.IndexedByWords ? _searchProperty.GetWordIndex(_ctx) : null, _db);
        foreach (var hit in _rawHits) {
            var node = nodeIdsById[hit.NodeId];
            if (node.TryGetValue(_searchProperty.Id, out var textO)) {
                var text = (string)textO;
                var sample = _searchProperty.GetTextSample(searchTerms, text, 255);
                hits.Add(new(node, hit.Score, sample));
            }
        }
        _hits = hits;
    }
}
