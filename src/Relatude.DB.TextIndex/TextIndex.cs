using Relatude.DB.Common;
using Relatude.DB.DataStores.Indexes.TextIndexing;
using Relatude.DB.DataStores.Sets;
using Relatude.DB.Query.Data;
using System.Diagnostics;
using System.Numerics;

namespace Relatude.DB.DataStores.Indexes;

/// <summary>
/// A persistent, disk-based word index owned by <see cref="TextIndexEngine"/>, functionally
/// equivalent to the in-memory trie index (BM25 ranking with identical scoring, and/or search,
/// prefix, infix and fuzzy terms, spelling suggestions, the same word-length gates and evaluation
/// caps) while keeping the bulk of its data — the postings — on disk.
///
/// <para><b>Storage.</b> A small log-structured merge tree: writes go to an in-memory
/// <see cref="MemTable"/> as last-write-wins ops keyed on (word, nodeId) — a positive value is the
/// word's hit count in that document, a tombstone cancels older segments — and are flushed into
/// immutable sorted segment files. Newer sources win over older ones, so an update is simply
/// remove + add, and replaying already-applied WAL ops is idempotent. Similar-sized adjacent
/// segments are merged into a size ladder, keeping the segment count logarithmic.</para>
///
/// <para><b>Reads.</b> Each segment's sorted term dictionary is navigated through an in-memory
/// skip level (one first-term per prefix-compressed block); a lookup binary-searches that, decodes
/// one block, and reads the term's postings with a positional read — any number of searches can
/// read concurrently. Decoded blocks and per-word disk-merged postings live in a shared LRU cache
/// with a configurable byte budget (<see cref="TextIndexOptions.MaxCacheBytes"/>); the memtable is
/// applied as an overlay at read time so writes never invalidate that cache, only flushes do.
/// What stays permanently in memory is O(unique words / documents), not O(text): the skip levels
/// and the per-document word counts BM25 needs.</para>
///
/// <para><b>Durability.</b> This index carries its own persisted
/// position: the manifest records the live segments together with the timestamp and WAL file id
/// they correspond to, and is replaced atomically after the segments are fsynced. On open, a
/// missing, corrupt or foreign-WAL manifest resets the index to empty (position 0), and the
/// startup loader replays exactly the missing part of the WAL.</para>
/// </summary>
public class TextIndex : IWordIndex, IWordCountIndex {
    const byte cacheKindPostings = 1;
    const byte cacheKindSimilar = 2;
    static int _ownerCounter;
    readonly int _ownerId = Interlocked.Increment(ref _ownerCounter);
    readonly TextIndexEngine _engine; // owns this index; single source of the current WAL file id
    readonly SetRegister _sets;
    readonly StateIdValueTracker<string> _stateId;
    readonly TextIndexOptions _options;
    readonly TextIndexCache _cache;
    readonly string _folder;
    readonly List<Segment> _segments = []; // oldest first; later entries win during reads
    MemTable _mem = new();
    DocLengths _docs = new();
    readonly WordCountCostModel _countCost = new(); // what CountWords is expected to cost, calibrated by what it did cost
    long _nextSegmentId = 1;
    long _generation; // bumped when the segment list changes; stamps the merged-postings cache keys
    long _persistedTimestamp;
    Guid _persistedWalFileId;
    public int MinWordLength { get; }
    public int MaxWordLength { get; }
    public bool PrefixSearch { get; }
    public bool InfixSearch { get; }
    readonly WordIndexWords? _words;
    public SpanStringSet? StopWords => _words?.StopWords;
    bool _filledAgain;
    public void Reset() {
        ResetToEmpty();
        _filledAgain = true;
        _stateId.RegisterAddition(0, string.Empty); // sets cached of what it held are of no use
    }
    internal TextIndex(SetRegister sets, string indexId, string friendlyName, string folderPath, WordIndexOptions options, TextIndexOptions indexOptions, TextIndexCache cache, TextIndexEngine engine) {
        _sets = sets;
        _stateId = new();
        _engine = engine;
        _options = indexOptions;
        _cache = cache;
        _folder = folderPath;
        UniqueKey = indexId;
        FriendlyName = friendlyName;
        MinWordLength = Math.Max(1, options.MinWordLength); // 0 would allow empty words, crashing the tokenizer
        MaxWordLength = Math.Max(MinWordLength, options.MaxWordLength);
        PrefixSearch = options.PrefixSearch;
        InfixSearch = options.InfixSearch;
        _words = options.Words;
        open();
    }
    public string UniqueKey { get; }
    public string FriendlyName { get; }

    /// <summary>The timestamp of the last durable manifest; 0 for a fresh (or reset) index, which
    /// makes the startup loader rebuild it from the whole WAL.</summary>
    public long PersistedTimestamp => _persistedTimestamp;
    // The first-commit protocol is for indexes that borrow their engine's timestamp; this index
    // carries its own (in the manifest), so there is nothing to flag.
    public void FlagFirstCommit() { }
    // Data lives in the segment files, not in the memory-index state files.
    public void ReadStateForMemoryIndexes(Guid walFileId) { }
    // A state save is where the full merge runs: it can rewrite the whole index, which is too heavy
    // for the WAL flush the store runs under its write lock every second (see mergeIfNeeded).
    public void SaveStateForMemoryIndexes(long logTimestamp, Guid walFileId) {
        if (_filledAgain) { // all of it goes to disk: its manifest may say this timestamp already, and no replay would bring the rest
            _filledAgain = false;
            Flush(logTimestamp, walFileId, force: true);
        }
        if (_segments.Count >= _options.MergeSegmentThreshold) OptimizeDisk();
    }
    // After a log rewrite hot-swap the engine re-stamps every index in one call.
    public void WriteNewTimestampDueToRewriteHotswap(long newTimestamp, Guid walFileId) { }

    // ---- writes --------------------------------------------------------------------------------

    public void Add(int nodeId, object value) {
        var text = (string)value;
        if (!string.IsNullOrEmpty(text)) {
            var entries = IndexUtil.CleanToStrings(text, MinWordLength, MaxWordLength, out var wordCount, StopWords);
            _docs.Set(nodeId, wordCount);
            _mem.SetDocOp(nodeId, wordCount);
            foreach (var kv in entries) _mem.Set(kv.Key, nodeId, kv.Value);
        }
        _stateId.RegisterAddition(nodeId, text ?? string.Empty); // invalidates cached result sets in the SetRegister
    }
    public void Remove(int nodeId, object value) {
        var text = (string)value;
        if (!string.IsNullOrEmpty(text)) {
            var entries = IndexUtil.CleanToStrings(text, MinWordLength, MaxWordLength, out _, StopWords);
            _docs.Remove(nodeId);
            _mem.SetDocOp(nodeId, -1);
            foreach (var kv in entries) _mem.Set(kv.Key, nodeId, MemTable.Tombstone);
        }
        _stateId.RegisterRemoval(nodeId, text ?? string.Empty);
    }
    public void RegisterAddDuringStateLoad(int nodeId, object value) => Add(nodeId, value);
    public void RegisterRemoveDuringStateLoad(int nodeId, object value) => Remove(nodeId, value);

    // ---- searches ------------------------------------------------------------------------------

    public IdSet SearchForIdSetUnranked(TermSet value, bool orSearch, int maxWordsEval) {
        if (value.Terms.Length == 0) return IdSet.Empty;
        return _sets.SearchForIdSetUnranked(_stateId.Current, value, orSearch, () => searchIdsUnsorted(value, orSearch, maxWordsEval));
    }
    ICollection<int> searchIdsUnsorted(TermSet expressions, bool orSearch, int maxWordsEval) {
        DenseBitSet? result = null;
        foreach (var expression in expressions.Terms) {
            DenseBitSet? ids = null;
            if (!eachView(expression, maxWordsEval, (view, _) => view.AddTo(ref ids))) continue;
            if (!orSearch && ids == null) return []; // AND search with a term without hits can never match
            result = combine(result, ids, orSearch);
        }
        return result == null ? [] : asIds(result);
    }
    static DenseBitSet? combine(DenseBitSet? a, DenseBitSet? b, bool or) => a == null ? b : b == null ? a : or ? DenseBitSet.Or(a, b) : DenseBitSet.And(a, b);
    // a few ids in a wide window are smaller as a list, ascending either way
    static ICollection<int> asIds(DenseBitSet bits) {
        if (bits.Count == 0) return [];
        if ((long)bits.MemSizeEstimate <= bits.Count * 8L) return bits;
        var ids = new int[bits.Count];
        bits.CopyTo(ids, 0);
        return ids;
    }
    /// <summary>
    /// The postings of every word an expression stands for, with the number of the variation it is of (1 is the word
    /// itself). False when no word of it is long enough to be indexed, so the search is asked without it.
    /// </summary>
    bool eachView(SearchTerm expression, int maxWordsEval, Action<PostingsView, int> view) {
        var searched = false;
        foreach (var alternative in expression.Words) {
            var word = alternative;
            if (word.Length > MaxWordLength) word = word[..MaxWordLength];
            if (word.Length < MinWordLength) continue; // words below min length are never indexed
            searched = true;
            var variation = 1;
            foreach (var w in getWordVariations(word, expression.Infix, expression.Fuzzy, maxWordsEval)) {
                foreach (var v in expression.Prefix ? prefixViews(w, maxWordsEval) : exactViews(w)) view(v, variation);
                variation++;
            }
        }
        return searched;
    }
    /// <summary>
    /// Finds which documents match first, by their sets alone, and scores only those: a word's postings are gone through
    /// once, and what is not in the result costs a test of a bit. Equal scores are in the order of their ids.
    /// </summary>
    public List<RawSearchHit> SearchForRankedHitData(TermSet value, IdSet within, int pageIndex, int pageSize, int maxWordsEvaluated, bool orSearch, out int totalHits) {
        totalHits = 0;
        if (value.Terms.Length == 0 || within.Count == 0) return [];
        DenseBitSet? matching = null;
        var views = new List<(PostingsView view, int variation)>();
        foreach (var expression in value.Terms) {
            DenseBitSet? ids = null;
            if (!eachView(expression, maxWordsEvaluated, (view, variation) => {
                view.AddTo(ref ids);
                views.Add((view, variation));
            })) continue;
            if (!orSearch && ids == null) return []; // AND search with a term without hits can never match
            matching = combine(matching, ids, orSearch);
        }
        if (matching == null) return [];
        if (within.LookupBits is { } allowed) {
            matching = DenseBitSet.And(matching, allowed);
        } else {
            var few = new DenseBitSet(matching.Base, matching.Base + (matching.WordCount << 6) - 1);
            foreach (var id in within.Enumerate()) if (matching.Contains(id)) few.Add(id);
            matching = few;
        }
        if (matching.Count == 0) return [];
        // a document's score is kept at its place among the matching ones: the bits before its word, and those before it in the word
        var words = matching.Words;
        var firstBit = matching.Base;
        var before = new int[words.Length];
        for (var w = 1; w < before.Length; w++) before[w] = before[w - 1] + BitOperations.PopCount(words[w - 1]);
        var scores = new double[matching.Count];
        double totalDocCount = _docs.DocCount;
        var averageDocWordCount = _docs.AverageWordCount;
        foreach (var (view, variation) in views) {
            var idf = Bm25.Idf(view.Count, totalDocCount);
            if (view.TryGetPlain(out var ids, out var hits)) {
                for (var p = 0; p < ids.Length; p++) {
                    var i = ids[p] - firstBit;
                    if ((uint)i >= (uint)words.Length << 6) continue;
                    var word = words[i >> 6];
                    if ((word >> i & 1) == 0) continue;
                    if (_docs.TryGet(ids[p], out var length)) scores[before[i >> 6] + BitOperations.PopCount(word & ((1UL << i) - 1))] += Bm25.Score(idf, hits[p], length, averageDocWordCount) / variation;
                }
            } else {
                foreach (var (id, hit) in view.Enumerate()) {
                    if (!matching.Contains(id) || !_docs.TryGet(id, out var length)) continue;
                    var i = id - firstBit;
                    scores[before[i >> 6] + BitOperations.PopCount(words[i >> 6] & ((1UL << i) - 1))] += Bm25.Score(idf, hit, length, averageDocWordCount) / variation;
                }
            }
        }
        // a score is never 0: a document without one no longer has a word count
        var total = 0;
        foreach (var s in scores) if (s > 0) total++;
        totalHits = total;
        var skip = (long)pageIndex * pageSize;
        var wanted = (int)Math.Min(total, skip + pageSize);
        if (skip >= total || wanted <= 0) return [];
        var best = bestOf(scores, wanted);
        var page = new List<RawSearchHit>(best.Length - (int)skip);
        foreach (var place in best.AsSpan((int)skip)) page.Add(new() { NodeId = idAt(matching, before, place), Score = (float)(scores[place] / 100d) });
        return page;
    }
    // the places of the highest scores, highest first, equal ones in the order of their places
    static int[] bestOf(double[] scores, int take) {
        var kept = new int[Math.Min(scores.Length, take * 2L + 500)];
        var n = 0;
        var least = 0d; // what a score has to be above, once there are enough
        for (var i = 0; i < scores.Length; i++) {
            if (scores[i] <= least) continue;
            if (n == kept.Length) {
                cut();
                if (scores[i] <= least) continue;
            }
            kept[n++] = i;
        }
        cut();
        return kept[..n];
        void cut() {
            kept.AsSpan(0, n).Sort((a, b) => scores[b].CompareTo(scores[a]) is var c and not 0 ? c : a.CompareTo(b));
            if (n < take) return;
            n = take;
            least = scores[kept[n - 1]];
        }
    }
    // the id at a place of a set, given how many ids there are before each word
    static int idAt(DenseBitSet set, int[] before, int place) {
        var w = Array.BinarySearch(before, place);
        if (w < 0) w = ~w - 1;
        while (w + 1 < before.Length && before[w + 1] == place) w++; // past the words that hold nothing
        var word = set.Words[w];
        for (var skip = place - before[w]; skip > 0; skip--) word &= word - 1;
        return set.Base + (w << 6) + BitOperations.TrailingZeroCount(word);
    }
    public List<RawSearchHit> SearchForRankedHitData(TermSet value, int pageIndex, int pageSize, int maxHitsEvaluated, int maxWordsEvaluated, bool orSearch, out int totalHits) {
        totalHits = 0;
        if (value.Terms.Length == 0) return [];
        var results = new List<Dictionary<int, double>>();
        double totalDocCount = _docs.DocCount;
        var averageDocWordCount = _docs.AverageWordCount;
        foreach (var expression in value.Terms) {
            var scorePerNodeId = new Dictionary<int, double>();
            var searched = false;
            foreach (var alternative in expression.Words) {
                var word = alternative;
                if (word.Length > MaxWordLength) word = word[..MaxWordLength];
                if (word.Length < MinWordLength) continue; // words below min length are never indexed
                searched = true;
                var variation = 1;
                foreach (var w in getWordVariations(word, expression.Infix, expression.Fuzzy, maxWordsEvaluated)) {
                    foreach (var view in expression.Prefix ? prefixViews(w, maxWordsEvaluated) : exactViews(w)) {
                        double docsWithHit = view.Count;
                        var taken = 0;
                        foreach (var (nodeId, hits) in view.Enumerate()) {
                            if (++taken > maxHitsEvaluated) break;
                            if (!_docs.TryGet(nodeId, out var docWordCount)) continue; // stale hit, doc no longer has a word count
                            var score = Bm25.Score(hits, docsWithHit, docWordCount, averageDocWordCount, totalDocCount) / variation; // variation 1 == exact match
                            if (scorePerNodeId.TryGetValue(nodeId, out var score0)) scorePerNodeId[nodeId] = score0 + score;
                            else scorePerNodeId.Add(nodeId, score);
                        }
                    }
                    variation++;
                }
            }
            if (!searched) continue;
            if (!orSearch && scorePerNodeId.Count == 0) return []; // AND search with a term without hits can never match
            results.Add(scorePerNodeId);
        }
        var combined = orSearch ? SearchSetOperations.Union(results) : SearchSetOperations.Intersection(results);
        totalHits = combined.Count;
        IEnumerable<KeyValuePair<int, double>> ordered = combined.OrderByDescending(i => i.Value);
        var skip = pageIndex * pageSize;
        if (skip > 0) ordered = ordered.Skip(skip);
        if (pageSize > 0) ordered = ordered.Take(pageSize);
        List<RawSearchHit> page = [];
        foreach (var r in ordered) page.Add(new() { NodeId = r.Key, Score = (float)(r.Value / 100d) });
        return page;
    }
    public IEnumerable<string> SuggestSpelling(string query, bool boostCommonWords) {
        var word = query.ToLowerInvariant(); // the index only contains lowercased words
        if (word.Length < MinWordLength) return new List<string>();
        return suggestCandidates(word, int.MaxValue)
            .Select(c => (c.term, c.dist, count: getView(c.term).Count))
            .Where(c => c.count > 0) // skip words no longer present in any document
            .OrderBy(c => c.dist / (boostCommonWords ? (double)c.count : 1d))
            .Take(10)
            .Select(c => c.term)
            .ToList();
    }

    // ---- word variations (shared by ranked and unranked search) --------------------------------

    IEnumerable<PostingsView> exactViews(string word) {
        var view = getView(word);
        if (view.Count > 0) yield return view;
    }
    IEnumerable<PostingsView> prefixViews(string prefix, int maxWords) {
        var count = 0;
        foreach (var term in mergedTerms(prefix)) {
            if (!term.StartsWith(prefix, StringComparison.Ordinal)) break;
            var view = getView(term);
            if (view.Count == 0) continue;
            yield return view;
            if (++count >= maxWords) break;
        }
    }
    List<string> getWordVariations(string word, bool infix, bool fuzzy, int maxWordsEval) {
        // first variation is always the word itself, infix and fuzzy expansions are deduped
        var variations = new List<string> { word };
        if (!infix && !fuzzy) return variations;
        var seen = new HashSet<string>(StringComparer.Ordinal) { word };
        if (infix && InfixSearch) {
            foreach (var w in infixVariations(word)) {
                if (variations.Count >= maxWordsEval) return variations;
                if (seen.Add(w)) variations.Add(w);
            }
        }
        if (fuzzy) {
            foreach (var (term, _) in suggestCandidates(word, maxWordsEval)) {
                if (variations.Count >= maxWordsEval) return variations;
                if (seen.Add(term)) variations.Add(term);
            }
        }
        return variations;
    }
    IEnumerable<string> infixVariations(string word) {
        foreach (var term in mergedTerms(string.Empty)) {
            if (term.Contains(word, StringComparison.Ordinal)) yield return term;
        }
    }
    // mirrors the trie's suggest flow: try the narrow default distance first, widen only when it
    // yields too little; exact matches (distance 0) are never suggestions
    List<(string term, int dist)> suggestCandidates(string word, int max) {
        DefaultLevenshtein.GetDefaultSearchDistance(word.Length, out var distance1, out var distance2);
        if (distance1 > 0) {
            var r = scanSimilar(word, distance1, max);
            if (r.Count > 2) return r;
            if (distance1 == distance2) return r;
        }
        if (distance2 == 0) return [];
        return scanSimilar(word, distance2, max);
    }
    List<(string term, int dist)> scanSimilar(string word, int maxDist, int max) {
        // what is on disk, kept: a search that finds nothing is often asked again in other ways, with the same words
        var key = new CacheKey(_ownerId, cacheKindSimilar, _generation, maxDist, word);
        List<(string term, int dist)> result;
        if (_cache.TryGet(key, out var kept)) {
            result = [.. ((string term, int dist)[])kept];
        } else {
            result = [];
            foreach (var segment in _segments) segment.FindSimilar(word, maxDist, result);
            _cache.Set(key, result.ToArray(), 100 + result.Sum(r => 40L + r.term.Length * 2));
        }
        foreach (var term in _mem.SortedTerms) {
            var d = BoundedLevenshtein.Distance(word, term, maxDist);
            if (d >= 1 && d <= maxDist) result.Add((term, d));
        }
        result.Sort((a, b) => string.CompareOrdinal(a.term, b.term));
        var n = 0;
        for (var i = 0; i < result.Count && n < max; i++) { // a term can be in several segments
            if (n == 0 || result[n - 1].term != result[i].term) result[n++] = result[i];
        }
        result.RemoveRange(n, result.Count - n);
        return result;
    }

    // ---- postings and term access ----------------------------------------------------------------

    PostingsView getView(string word) {
        var overlay = _mem.GetOverlay(word);
        DiskPostings disk;
        var key = new CacheKey(_ownerId, cacheKindPostings, _generation, 0, word);
        if (_cache.TryGet(key, out var cached)) {
            disk = (DiskPostings)cached;
        } else {
            disk = loadDiskPostings(word);
            _cache.Set(key, disk, disk.ByteSize);
        }
        if (overlay == null && disk.Ids.Length == 0) return PostingsView.Empty;
        return new PostingsView(disk, overlay);
    }
    DiskPostings loadDiskPostings(string word) {
        List<SegPostings>? found = null;
        for (var i = _segments.Count - 1; i >= 0; i--) { // newest first
            if (_segments[i].TryGetTerm(word, _cache, _ownerId, out var entry)) {
                (found ??= []).Add(_segments[i].ReadPostings(entry));
            }
        }
        if (found == null) return DiskPostings.Empty;
        if (found.Count == 1 && found[0].DelIds.Length == 0) return new DiskPostings(found[0].AddIds, found[0].AddHits);
        var (ids, hits, _) = resolve(found, keepDels: false);
        return ids.Length == 0 ? DiskPostings.Empty : new DiskPostings(ids, hits);
    }
    /// <summary>Last-write-wins resolution of one word's postings, newest source first. Returns
    /// surviving adds sorted by node id, plus surviving tombstones when they must be kept (a merge
    /// that does not include the oldest segment).</summary>
    static (int[] ids, byte[] hits, int[] dels) resolve(List<SegPostings> newestFirst, bool keepDels) {
        var merged = newestFirst[^1];
        for (var i = newestFirst.Count - 2; i >= 0; i--) merged = over(merged, newestFirst[i], keepDels);
        return (merged.AddIds, merged.AddHits, keepDels ? merged.DelIds : []);
    }
    // one word's postings with those of a newer segment laid over them; all are sorted by node id
    static SegPostings over(SegPostings older, SegPostings newer, bool keepDels) {
        int[] a = older.AddIds, b = newer.AddIds, gone = newer.DelIds;
        var ids = new int[a.Length + b.Length];
        var hits = new byte[ids.Length];
        int i = 0, j = 0, g = 0, n = 0;
        while (i < a.Length || j < b.Length) {
            if (i == a.Length || j < b.Length && b[j] <= a[i]) {
                if (i < a.Length && a[i] == b[j]) i++; // replaced
                ids[n] = b[j];
                hits[n++] = newer.AddHits[j++];
                continue;
            }
            while (g < gone.Length && gone[g] < a[i]) g++;
            if (g == gone.Length || gone[g] != a[i]) {
                ids[n] = a[i];
                hits[n++] = older.AddHits[i];
            }
            i++;
        }
        if (n < ids.Length) {
            Array.Resize(ref ids, n);
            Array.Resize(ref hits, n);
        }
        if (!keepDels) return new SegPostings(ids, hits, []);
        var dels = new List<int>(older.DelIds.Length + gone.Length);
        i = g = 0;
        while (i < older.DelIds.Length || g < gone.Length) {
            if (i == older.DelIds.Length || g < gone.Length && gone[g] <= older.DelIds[i]) {
                if (i < older.DelIds.Length && older.DelIds[i] == gone[g]) i++;
                dels.Add(gone[g++]);
            } else {
                if (Array.BinarySearch(b, older.DelIds[i]) < 0) dels.Add(older.DelIds[i]); // not added again since
                i++;
            }
        }
        return new SegPostings(ids, hits, [.. dels]);
    }
    /// <summary>Every unique term &gt;= <paramref name="from"/> across the memtable and all
    /// segments, in ordinal order (a k-way merge over the sorted sources).</summary>
    IEnumerable<string> mergedTerms(string from) {
        var sources = new List<IEnumerator<string>>();
        try {
            var memTerms = _mem.SortedTerms;
            var memStart = 0;
            if (from.Length > 0) {
                memStart = Array.BinarySearch(memTerms, from, StringComparer.Ordinal);
                if (memStart < 0) memStart = ~memStart;
            }
            sources.Add(enumerateFrom(memTerms, memStart).GetEnumerator());
            foreach (var s in _segments) sources.Add(s.Scan(from, _cache, _ownerId).Select(e => e.Term).GetEnumerator());
            var active = new List<IEnumerator<string>>();
            foreach (var s in sources) if (s.MoveNext()) active.Add(s);
            while (active.Count > 0) {
                var min = active[0].Current;
                for (var i = 1; i < active.Count; i++) {
                    if (string.CompareOrdinal(active[i].Current, min) < 0) min = active[i].Current;
                }
                yield return min;
                for (var i = active.Count - 1; i >= 0; i--) {
                    if (string.CompareOrdinal(active[i].Current, min) == 0 && !active[i].MoveNext()) active.RemoveAt(i);
                }
            }
        } finally {
            foreach (var s in sources) s.Dispose();
        }
    }
    static IEnumerable<string> enumerateFrom(string[] terms, int start) {
        for (var i = start; i < terms.Length; i++) yield return terms[i];
    }

    // ---- counting the words of a set of nodes ----------------------------------------------------

    /// <summary>This index keeps its own term dictionary and can walk it, so the answer is yes. What
    /// that costs is described on <see cref="CountWords"/>.</summary>
    public bool CanCountWords => true;

    /// <summary>
    /// Which words the given nodes hold, and how often (see <see cref="IWordCountIndex"/>). The
    /// memory index answers the same question and the two must agree exactly; what differs is where
    /// the cost sits. Here every term's postings have to come off disk, so the walk reads with no
    /// cache at all - the same choice <see cref="mergeRun"/> makes. Filling the shared postings
    /// cache with the whole index would evict what searches actually use, and one word cloud would
    /// then be paid for by every search after it.
    /// </summary>
    public WordCountSet CountWords(IdSet subset, WordCountOptions options) {
        if (subset.Count == 0) return WordCountSet.Empty;
        var timer = Stopwatch.StartNew();
        var maxWords = Math.Max(1, options.MaxWords);
        var minDocuments = Math.Max(1, options.MinDocuments);
        var minLength = Math.Max(MinWordLength, options.MinWordLength);
        var ignore = options.Ignore;
        var excludeNumbers = options.ExcludeNumbers;
        var budget = options.MaxPostingsEvaluated > 0 ? options.MaxPostingsEvaluated : long.MaxValue;
        // the best so far as a min-heap: its top is what the next word has to beat
        var best = new PriorityQueue<WordCount, WordCount>(Comparer<WordCount>.Create((a, b) => WordCount.Descending.Compare(b, a)));
        var distinct = 0;
        long evaluated = 0;
        var truncated = false;
        foreach (var (term, entries) in mergedTermEntries()) {
            if (term.Length < minLength) continue; // skipped before any postings are read
            if (ignore != null && ignore.Contains(term)) continue;
            if (excludeNumbers && WordCountOptions.IsNumber(term)) continue;
            var view = viewOf(entries, _mem.GetOverlay(term));
            var postings = view.Count;
            if (postings == 0) continue; // every document that held the word is gone
            if (evaluated + postings > budget) {
                // this term has been read already, but counting it would break the budget - so it is
                // dropped whole rather than counted in part, and the walk stops here
                truncated = true;
                break;
            }
            evaluated += postings;
            var documents = 0;
            long occurrences = 0;
            foreach (var (nodeId, hits) in view.Enumerate()) {
                if (!subset.Has(nodeId)) continue;
                documents++;
                occurrences += hits;
            }
            if (documents == 0) continue;
            distinct++;
            if (documents < minDocuments) continue;
            if (best.Count >= maxWords) {
                var weakest = best.Peek();
                // strictly worse is dropped; a tie goes on, because ties are settled by the word
                if (documents < weakest.Documents || (documents == weakest.Documents && occurrences < weakest.Occurrences)) continue;
            }
            var counted = new WordCount(term, documents, occurrences, postings);
            best.Enqueue(counted, counted);
            if (best.Count > maxWords) best.Dequeue();
        }
        var words = best.UnorderedItems.Select(i => i.Element).ToArray();
        Array.Sort(words, WordCount.Descending);
        _countCost.Record(evaluated, timer.Elapsed);
        return new WordCountSet(words, distinct, _docs.DocCount, evaluated, truncated);
    }
    /// <summary>What <see cref="CountWords"/> would cost now (see <see cref="WordCountCostModel"/>).
    /// The rate it learns here is a disk rate: the walk reads every segment with no cache, so the
    /// first count on a cold disk is what calibrates it, which is the honest case for this engine.</summary>
    public TimeSpan EstimateCountWordsDuration(WordCountOptions options) => _countCost.Estimate(_docs.TotalWordCount, options);

    /// <summary>One term's live postings, built from the segment entries the walk has already found
    /// and the memtable's ops for it. Deliberately not <see cref="getView"/>: that looks the term up
    /// again in every segment and caches what it reads, both of which are wrong for a walk that
    /// visits every term exactly once.</summary>
    PostingsView viewOf(List<(Segment segment, TermEntry entry)>? newestFirst, Dictionary<int, short>? overlay) {
        if (newestFirst == null || newestFirst.Count == 0) {
            return overlay == null ? PostingsView.Empty : new PostingsView(DiskPostings.Empty, overlay);
        }
        var found = new List<SegPostings>(newestFirst.Count);
        foreach (var (segment, entry) in newestFirst) found.Add(segment.ReadPostings(entry));
        if (found.Count == 1 && found[0].DelIds.Length == 0) return new PostingsView(new DiskPostings(found[0].AddIds, found[0].AddHits), overlay);
        var (ids, hits, _) = resolve(found, keepDels: false);
        return new PostingsView(new DiskPostings(ids, hits), overlay);
    }

    /// <summary>
    /// Every term the index holds, in ordinal order, with the segment entries carrying it - newest
    /// segment first, which is the order <see cref="resolve"/> wants. The same k-way merge as
    /// <see cref="mergedTerms"/>, keeping the entries so a term's postings can be read straight from
    /// where the scan already found them instead of being looked up again in every segment.
    ///
    /// A term only the memtable holds comes back with no entries: its postings are the overlay
    /// alone. The list handed over is one list reused for every term, so anything worth keeping
    /// past the next term has to be copied out of it.
    /// </summary>
    IEnumerable<(string term, List<(Segment segment, TermEntry entry)>? entries)> mergedTermEntries() {
        var scans = new IEnumerator<TermEntry>[_segments.Count];
        var live = new bool[_segments.Count];
        IEnumerator<string>? memTerms = null;
        var buffer = new List<(Segment, TermEntry)>();
        try {
            for (var i = 0; i < _segments.Count; i++) {
                scans[i] = _segments[i].Scan(string.Empty, null, 0).GetEnumerator(); // null cache: see CountWords
                live[i] = scans[i].MoveNext();
            }
            memTerms = ((IEnumerable<string>)_mem.SortedTerms).GetEnumerator();
            var liveMem = memTerms.MoveNext();
            while (true) {
                string? next = null;
                for (var i = 0; i < scans.Length; i++) {
                    if (!live[i]) continue;
                    var term = scans[i].Current.Term;
                    if (next == null || string.CompareOrdinal(term, next) < 0) next = term;
                }
                if (liveMem && (next == null || string.CompareOrdinal(memTerms.Current, next) < 0)) next = memTerms.Current;
                if (next == null) yield break;
                buffer.Clear();
                for (var i = scans.Length - 1; i >= 0; i--) { // newest segment first
                    if (live[i] && string.CompareOrdinal(scans[i].Current.Term, next) == 0) buffer.Add((_segments[i], scans[i].Current));
                }
                yield return (next, buffer.Count == 0 ? null : buffer);
                for (var i = 0; i < scans.Length; i++) {
                    if (live[i] && string.CompareOrdinal(scans[i].Current.Term, next) == 0) live[i] = scans[i].MoveNext();
                }
                if (liveMem && string.CompareOrdinal(memTerms.Current, next) == 0) liveMem = memTerms.MoveNext();
            }
        } finally {
            foreach (var scan in scans) scan?.Dispose();
            memTerms?.Dispose();
        }
    }

    // ---- persistence -----------------------------------------------------------------------------

    string manifestPath => Path.Combine(_folder, "manifest.bin");
    string segmentPath(long id) => Path.Combine(_folder, "seg_" + id.ToString("d16") + ".bin");

    /// <summary>
    /// Durably persists the committed write buffer as a new segment and re-points the manifest at
    /// the result, stamped with the index's position (timestamp + WAL file id). Skips the segment
    /// write while the buffer is below the flush threshold and the flush is not forced — the index
    /// then keeps reporting its previous durable position and the WAL replay covers a crash. Never
    /// regresses the persisted timestamp (during replay the engine may checkpoint at a position
    /// this index is already past).
    /// </summary>
    internal void Flush(long timestamp, Guid walFileId, bool force) {
        if (timestamp <= 0) return; // nothing durable to claim yet
        if (timestamp < _persistedTimestamp) return;
        if (_mem.IsEmpty) {
            // advancing the stamp on a clean index is a cheap manifest write and spares a replay
            if (timestamp != _persistedTimestamp || walFileId != _persistedWalFileId) writeManifest(timestamp, walFileId);
            return;
        }
        if (!force && _mem.ApproxBytes < _options.MemTableFlushThresholdBytes) return;
        var id = _nextSegmentId++;
        SegmentWriter.Write(segmentPath(id), id, _options.TermsPerBlock, _mem.SortedTermPostings(), _mem.SortedDocOps());
        _segments.Add(Segment.Open(segmentPath(id), id));
        _mem = new MemTable();
        var replaced = mergeIfNeeded();
        bumpGeneration();
        writeManifest(timestamp, walFileId);
        // only after the manifest swap: a crash in between leaves orphans, which open() deletes
        if (replaced != null) retireSegments(replaced);
    }

    /// <summary>
    /// Retires the segments the manifest no longer references: closes the handles, deletes the
    /// files, and drops the dictionary blocks cached from them. The eviction is the point — block
    /// entries are keyed by segment id and segment ids are never reused, so entries from a merged
    /// away segment can never be read again, and without this they would sit in the shared cache
    /// until the byte budget pushed them out. In a long write-heavy run that is most of the cache:
    /// memory held for data that no longer exists, and that no GC can reclaim.
    /// </summary>
    void retireSegments(List<Segment> retired) {
        _cache.Evict(_ownerId, Segment.CacheKindBlock, retired.Select(s => s.Id).ToArray());
        foreach (var s in retired) {
            s.Dispose();
            try { File.Delete(s.Path); } catch { } // a locked file is an orphan for the next open
        }
    }
    List<Segment>? mergeIfNeeded() {
        List<Segment>? replaced = null;
        // size ladder: merge the newest two while they are within 2x of each other; segment sizes
        // then grow geometrically toward the old end and the count stays logarithmic. The full
        // merge at MergeSegmentThreshold is left to the state save (SaveStateForMemoryIndexes).
        while (_segments.Count >= 2 && _segments[^2].FileLength <= _segments[^1].FileLength * 2) {
            mergeRun(_segments.Count - 2, 2, ref replaced);
        }
        return replaced;
    }
    /// <summary>Merges <paramref name="count"/> adjacent segments into one, which takes the run's
    /// place in the recency order. Tombstones and doc removals only annihilate when the run
    /// includes the oldest segment; otherwise they must survive to cancel older data below the run.</summary>
    void mergeRun(int start, int count, ref List<Segment>? replaced) {
        var run = _segments.GetRange(start, count);
        var includesOldest = start == 0;
        var id = _nextSegmentId++;
        SegmentWriter.Write(segmentPath(id), id, _options.TermsPerBlock, mergeTerms(run, keepDels: !includesOldest), mergeDocOps(run, keepRemoves: !includesOldest));
        var merged = Segment.Open(segmentPath(id), id);
        _segments.RemoveRange(start, count);
        _segments.Insert(start, merged);
        (replaced ??= []).AddRange(run);
    }
    static IEnumerable<(string term, TermPostings postings)> mergeTerms(List<Segment> run, bool keepDels) {
        var sources = new IEnumerator<TermEntry>[run.Count]; // index-aligned with run (oldest first)
        for (var i = 0; i < run.Count; i++) sources[i] = run[i].Scan(string.Empty, null, 0).GetEnumerator();
        try {
            var active = new List<int>();
            for (var i = 0; i < sources.Length; i++) if (sources[i].MoveNext()) active.Add(i);
            var buffer = new List<SegPostings>();
            while (active.Count > 0) {
                var min = sources[active[0]].Current.Term;
                foreach (var i in active) {
                    if (string.CompareOrdinal(sources[i].Current.Term, min) < 0) min = sources[i].Current.Term;
                }
                buffer.Clear();
                for (var i = run.Count - 1; i >= 0; i--) { // newest first for last-write-wins
                    if (active.Contains(i) && string.CompareOrdinal(sources[i].Current.Term, min) == 0) {
                        buffer.Add(run[i].ReadPostings(sources[i].Current));
                    }
                }
                var (ids, hits, dels) = resolve(buffer, keepDels);
                if (ids.Length > 0 || dels.Length > 0) yield return (min, new TermPostings(ids, hits, dels));
                for (var i = active.Count - 1; i >= 0; i--) {
                    var s = active[i];
                    if (string.CompareOrdinal(sources[s].Current.Term, min) == 0 && !sources[s].MoveNext()) active.RemoveAt(i);
                }
            }
        } finally {
            foreach (var s in sources) s.Dispose();
        }
    }
    static List<(int id, int wordCountOrRemove)> mergeDocOps(List<Segment> run, bool keepRemoves) {
        var decided = new Dictionary<int, int>();
        for (var i = run.Count - 1; i >= 0; i--) { // newest first
            foreach (var (id, op) in run[i].ReadDocOps()) decided.TryAdd(id, op);
        }
        var list = new List<(int, int)>(decided.Count);
        foreach (var kv in decided) {
            if (keepRemoves || kv.Value >= 0) list.Add((kv.Key, kv.Value));
        }
        list.Sort((x, y) => x.Item1.CompareTo(y.Item1));
        return list;
    }
    void writeManifest(long timestamp, Guid walFileId) {
        new TextIndexManifest {
            WalFileId = walFileId,
            Timestamp = timestamp,
            NextSegmentId = _nextSegmentId,
            SegmentIds = _segments.Select(s => s.Id).ToArray(),
        }.Write(manifestPath);
        _persistedTimestamp = timestamp;
        _persistedWalFileId = walFileId;
    }
    /// <summary>
    /// The manifest is only trusted when it belongs to the engine's WAL file and every segment it
    /// references opens cleanly; otherwise the index holds data of unknown provenance (foreign log
    /// file, torn files, a legacy layout) and is reset to empty so the replay rebuilds it from
    /// timestamp 0 instead of duplicating or resurrecting documents.
    /// </summary>
    void open() {
        Directory.CreateDirectory(_folder);
        var m = TextIndexManifest.TryRead(manifestPath);
        if (m != null && m.WalFileId != Guid.Empty && m.WalFileId == _engine.WalFileId) {
            try {
                foreach (var id in m.SegmentIds) _segments.Add(Segment.Open(segmentPath(id), id));
                _nextSegmentId = m.NextSegmentId;
                _persistedTimestamp = m.Timestamp;
                _persistedWalFileId = m.WalFileId;
                deleteStrayFiles();
                foreach (var s in _segments) { // oldest first, newer ops overwrite older ones
                    foreach (var (docId, op) in s.ReadDocOps()) {
                        if (op >= 0) _docs.Set(docId, op);
                        else _docs.Remove(docId);
                    }
                }
                return;
            } catch {
                // fall through to the reset below
            }
        }
        resetFiles();
    }
    void resetFiles() {
        _cache.Evict(_ownerId); // the segments these entries came from are about to be deleted
        foreach (var s in _segments) s.Dispose();
        _segments.Clear();
        try { File.Delete(manifestPath); } catch { }
        deleteStrayFiles();
        _mem = new MemTable();
        _docs = new DocLengths();
        _nextSegmentId = 1;
        _persistedTimestamp = 0;
        _persistedWalFileId = Guid.Empty; // the first flush stamps the engine's WAL id
        bumpGeneration();
    }
    void deleteStrayFiles() {
        var live = _segments.Select(s => Path.GetFileName(s.Path)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var f in Directory.GetFiles(_folder, "seg_*.bin")) {
            if (!live.Contains(Path.GetFileName(f))) {
                try { File.Delete(f); } catch { }
            }
        }
        try { File.Delete(manifestPath + ".tmp"); } catch { }
    }
    void bumpGeneration() {
        _generation++;
        _cache.Evict(_ownerId, cacheKindPostings); // merged postings are per segment-list generation
        _cache.Evict(_ownerId, cacheKindSimilar);
    }
    /// <summary>Wipes the index back to empty (timestamp 0). Used by the engine's reset paths.</summary>
    internal void ResetToEmpty() {
        resetFiles();
        _cache.Evict(_ownerId);
    }
    internal long GetTotalDiskSpace() {
        long total = 0;
        foreach (var s in _segments) total += s.FileLength;
        try { if (File.Exists(manifestPath)) total += new FileInfo(manifestPath).Length; } catch { }
        return total;
    }
    /// <summary>Full merge of all segments (and the write buffer via the forced flush the engine
    /// does first), dropping every tombstone. No-op when there is nothing to merge.</summary>
    internal void OptimizeDisk() {
        if (_segments.Count < 2) return;
        List<Segment>? replaced = null;
        mergeRun(0, _segments.Count, ref replaced);
        bumpGeneration();
        writeManifest(_persistedTimestamp, _persistedWalFileId);
        if (replaced != null) retireSegments(replaced);
    }

    // ---- lifecycle -------------------------------------------------------------------------------

    public void ClearCache() => _cache.Evict(_ownerId);
    public void CompressMemory() { }
    public void Dispose() {
        // an un-flushed memtable is discarded by design: its ops are covered by the WAL and the
        // persisted timestamp still points at the last durable manifest, so the replay rebuilds them
        _cache.Evict(_ownerId); // the cache belongs to the engine and can outlive this index
        foreach (var s in _segments) s.Dispose();
        _segments.Clear();
        _mem = new MemTable();
        _docs = new DocLengths();
    }
}
