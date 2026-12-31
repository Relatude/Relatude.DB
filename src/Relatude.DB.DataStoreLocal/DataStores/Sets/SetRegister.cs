using Relatude.DB.DataStores.Indexes;
using Relatude.DB.DataStores.Definitions;
using Relatude.DB.Query.Expressions;
using Relatude.DB.Common;
using Relatude.DB.Datamodels;
using System.Diagnostics;
using System.Runtime.InteropServices;
namespace Relatude.DB.DataStores.Sets;

public class SetRegister(long maxSize) {
    static bool _debugInfo = false;
    bool _disabled = maxSize == 0;
    static int _aggregateCacheSize = 10000;
    private readonly SetCache _cache = new(maxSize);
    private readonly AggregateCache _aggregateCache = new(_aggregateCacheSize);
    static long _setStateId = 0;
    public void AddInfo(DataStoreInfo s) {
        s.SetCacheSize = _cache.Size;
        if (_cache.MaxSize > 0) s.SetCacheSizePercentage = 100d * _cache.Size / _cache.MaxSize;

        s.SetCacheHits = _cache.Hits;
        s.SetCacheMisses = _cache.Misses;
        s.SetCacheOverflows = _cache.Overflows;
        s.SetCacheCount = _cache.Count;

        s.AggregateCacheHits = _aggregateCache.Hits;
        s.AggregateCacheCount = _aggregateCache.Count;
        s.AggregateCacheMisses = _aggregateCache.Misses;
        s.AggregateCacheOverflows = _aggregateCache.Overflows;

    }
    static public long NewStateId() => Interlocked.Increment(ref _setStateId);
    /// <summary>Bytes of cached id sets, against the budget below. The aggregate cache is counted by entries, not bytes, and is not part of it.</summary>
    public long SetCacheBytes => _cache.Size;
    public long SetCacheMaxBytes => _cache.MaxSize;
    public int SetCacheCount => _cache.Count;
    public void SetSetCacheMaxBytes(long bytes) {
        _disabled = bytes == 0;
        _cache.SetMaxSize(bytes);
    }
    public void InvalidateAll() {
        if (_disabled) return;
        _cache.ClearAll_NotSize0();
        _aggregateCache.ClearAll_NotSize0();
    }
    private IdSet createOrLookup(SetCacheKey key, Func<ICollection<int>> create) {
        ICollection<int>? collection;
        Stopwatch? sw = _debugInfo ? Stopwatch.StartNew() : null;
        if (key.NotCachable || _disabled) {
            collection = create();
            if (sw != null) Console.WriteLine("NotCachable:{0} {1}, count={2}", key.Operation, sw.ToMs(), collection.Count);
            return collection.Count == 0 ? IdSet.EmptyUncachable : IdSet.UncachableSet(collection);
        }
        if (_cache.TryGet(key, out IdSet? set)) {
#if DEBUG
            // COSTLY: checking if the cache is correct
            var testCacheValue = create();
            if (set.Count != testCacheValue.Count) throw new Exception("Cache error: Count mismatch. Different result second time...");

            var setValues = set.Enumerate().ToHashSet();
            var testValues = testCacheValue.ToHashSet();
            if (setValues.Count != testValues.Count) throw new Exception("Cache error: Unique values mismatch");

#endif
            return set;
        }
        collection = create();
        if (sw != null) Console.WriteLine("Cachable:{0} {1}, count={2}", key.Operation, sw.ToMs(), collection.Count);
        if (collection.Count == 0) {
            set = IdSet.Empty;
        } else if (collection.Count == 1) {
            set = IdSet.SingleIdSet(collection.First());
        } else {
            set = new IdSet(collection, NewStateId());
        }
        _cache.Set(key, set, set.MemSizeEstimate);
#if DEBUG
        //Console.WriteLine($"SetRegister: {key} added to cache");
#endif
        return set;
    }
    // memoization helpers for counts that are cheap to compute but repeated per query
    // (e.g. facet counts during page navigation over the same result set):
    public int CountCached(SetOperation op, long stateIdA, long stateIdB, object[]? values, Func<int> compute)
        => countOrLookup(new SetCacheKey(op, [stateIdA, stateIdB], values), compute);
    public bool TryGetCachedCount(SetOperation op, long stateIdA, long stateIdB, object[]? values, out int count) {
        var key = new SetCacheKey(op, [stateIdA, stateIdB], values);
        if (key.NotCachable || _disabled) { count = 0; return false; }
        return _aggregateCache.TryGet(key, out count);
    }
    public void SetCachedCount(SetOperation op, long stateIdA, long stateIdB, object[]? values, int count) {
        var key = new SetCacheKey(op, [stateIdA, stateIdB], values);
        if (key.NotCachable || _disabled) return;
        _aggregateCache.Set(key, count, 1);
    }
    private int countOrLookup(SetCacheKey key, Func<int> count) {
        if (key.NotCachable || _disabled) return count();
        if (_aggregateCache.TryGet(key, out int cnt)) return cnt;
        cnt = count();
        _aggregateCache.Set(key, cnt, 1);
        return cnt;
    }

    public IdSet Filter<T>(IValueIndex<T> index, IdSet nodeIds, IndexOperator op, T v) where T : notnull {
        if (tryProbe(index, nodeIds, op, v, out var probed)) return probed;
        var matches = op switch {
            IndexOperator.Equal => this.WhereEqual(index, v),
            IndexOperator.NotEqual => this.WhereNotEqual(index, v),
            IndexOperator.Greater => this.WhereGreater(index, v),
            IndexOperator.Smaller => this.WhereLess(index, v),
            IndexOperator.GreaterOrEqual => this.WhereGreaterOrEqual(index, v),
            IndexOperator.SmallerOrEqual => this.WhereLessOrEqual(index, v),
            _ => throw new NotImplementedException(),
        };
        return this.Intersection(nodeIds, matches);
    }
    public IdSet FilterInValues<T>(IValueIndex<T> index, IdSet nodeIds, IEnumerable<T> selectedValues) where T : notnull {
        // optimize later, intersect in index directly
        var matches = this.WhereIn(index, selectedValues);
        return this.Intersection(nodeIds, matches);
    }
    public IdSet FilterRanges<T>(IValueIndex<T> index, IdSet nodeIds, List<Tuple<T, T>> selectedRanges) where T : notnull {
        IdSet? matches = null; // ranges are inclusive at both ends
        foreach (var range in selectedRanges) {
            var rangeMatch = this.WhereValueInRange(index, range.Item1, range.Item2, true, true);
            matches = matches == null ? rangeMatch : this.Union(matches, rangeMatch);
        }
        if (matches == null) return IdSet.Empty;
        return this.Intersection(nodeIds, matches);
    }
    /// <summary>The ids of the set whose value lies between two bounds: one range of the index, where two half open filters would each collect most of it.</summary>
    public IdSet FilterRange<T>(IValueIndex<T> index, IdSet nodeIds, T from, T to, bool fromInclusive, bool toInclusive) where T : notnull {
        if (nodeIds.Count == 0) return IdSet.Empty;
        if (index.HasFastPointLookup && worthProbing(index, nodeIds, index.CountInRange(from, to, fromInclusive, toInclusive))) {
            var key = new SetCacheKey(SetOperation.WhereProbedRange, [index.StateId, nodeIds.StateId], [
                .. index.GetCacheKey(from, fromInclusive ? QueryType.GreaterOrEqual : QueryType.Greater),
                .. index.GetCacheKey(to, toInclusive ? QueryType.LessOrEqual : QueryType.Less),
                fromInclusive,
                toInclusive]);
            return createOrLookup(key, () => {
                var comparer = ValueIndex<T>.comparer;
                var values = unwrapped(index);
                var hits = new List<int>();
                foreach (var id in nodeIds.Enumerate()) {
                    if (!values.TryGetValue(id, out var value)) continue;
                    var low = comparer.Compare(value, from);
                    if (low < 0 || (low == 0 && !fromInclusive)) continue;
                    var high = comparer.Compare(value, to);
                    if (high < 0 || (high == 0 && toInclusive)) hits.Add(id);
                }
                return hits;
            });
        }
        return Intersection(nodeIds, WhereValueInRange(index, from, to, fromInclusive, toInclusive));
    }
    // A set much smaller than what the index holds for a filter is tested id by id: the other way is to collect
    // everything the index matches, a set made for this one value, only to keep a fraction of it.
    // the index under its write-optimizing wrapper, which takes a lock on every call: a loop over ids reads the inner one
    static IValueIndex<T> unwrapped<T>(IValueIndex<T> index) where T : notnull => index is IValueIndexWrapper<T> wrapper ? wrapper.DequeueAndGetInner() : index;
    static bool worthProbing<T>(IValueIndex<T> index, IdSet nodeIds, long matches) where T : notnull
        => index.HasFastPointLookup && nodeIds.Count > 0 && (long)nodeIds.Count * 4 <= matches;
    bool tryProbe<T>(IValueIndex<T> index, IdSet nodeIds, IndexOperator op, T v, out IdSet result) where T : notnull {
        result = null!;
        if (op == IndexOperator.Equal || !index.HasFastPointLookup) return false; // the ids of one value are a set the index already has
        long matches;
        QueryType type;
        switch (op) {
            case IndexOperator.NotEqual: matches = index.IdCount - index.CountEqual(v); type = QueryType.NotEqual; break;
            case IndexOperator.Greater: matches = index.CountGreaterThan(v, false); type = QueryType.Greater; break;
            case IndexOperator.GreaterOrEqual: matches = index.CountGreaterThan(v, true); type = QueryType.GreaterOrEqual; break;
            case IndexOperator.Smaller: matches = index.CountLessThan(v, false); type = QueryType.Less; break;
            case IndexOperator.SmallerOrEqual: matches = index.CountLessThan(v, true); type = QueryType.LessOrEqual; break;
            default: return false;
        }
        if (!worthProbing(index, nodeIds, matches)) return false;
        var key = new SetCacheKey(SetOperation.WhereProbed, [index.StateId, nodeIds.StateId], index.GetCacheKey(v, type));
        result = createOrLookup(key, () => {
            var comparer = ValueIndex<T>.comparer;
            var equality = EqualityComparer<T>.Default;
            var values = unwrapped(index);
            var hits = new List<int>();
            foreach (var id in nodeIds.Enumerate()) {
                if (!values.TryGetValue(id, out var value)) continue;
                var keep = op switch {
                    IndexOperator.NotEqual => !equality.Equals(value, v),
                    IndexOperator.Greater => comparer.Compare(value, v) > 0,
                    IndexOperator.GreaterOrEqual => comparer.Compare(value, v) >= 0,
                    IndexOperator.Smaller => comparer.Compare(value, v) < 0,
                    _ => comparer.Compare(value, v) <= 0,
                };
                if (keep) hits.Add(id);
            }
            return hits;
        });
        return true;
    }
    public IdSet FilterRangesObject<T>(IValueIndex<T> index, IdSet set, object from, object to) where T : notnull {
        return FilterRanges(index, set, [new Tuple<T, T>((T)from, (T)to)]);
    }
    /// <summary>
    /// Ids whose coordinate lies within the given great-circle distance of center: candidates are
    /// collected from the Z-order ranges covering the radius, then refined with the exact
    /// distance. The refined (pre-intersection) set is cached by (index state, center, meters).
    /// </summary>
    public IdSet WhereWithinRadius(IValueIndex<GeoCoordinate> index, IdSet nodeIds, GeoCoordinate center, double meters) {
        var key = new SetCacheKey(SetOperation.WhereWithinRadius, [index.StateId], [center, meters]);
        var matches = createOrLookup(key, () => {
            var hits = new List<int>();
            foreach (var (from, to) in GeoSpatial.CoverRadius(center, meters)) {
                foreach (var id in index.RangeSearch(from, to, true, true)) { // cover ranges never overlap, so ids stay unique
                    if (index.TryGetValue(id, out var v) && v.DistanceTo(center) <= meters) hits.Add(id);
                }
            }
            return hits;
        });
        return Intersection(nodeIds, matches);
    }

    /// <summary>
    /// Ids whose string starts with prefix. The prefixed values lie in the half open range
    /// [prefix, prefix.OrdinalPrefixUpperBound()), so one range scan answers this, usually without
    /// reading a single value. Only for the prefixes where that range is not exact
    /// (see <see cref="StringExtenstions.HasExactOrdinalPrefixRange"/>) is each candidate confirmed.
    /// The matching (pre-intersection) set is cached by (index state, prefix).
    /// </summary>
    public IdSet WhereStringStartsWith(IValueIndex<string> index, IdSet nodeIds, string prefix) {
        var key = new SetCacheKey(SetOperation.WhereStringStartsWith, [index.StateId], [prefix]);
        var matches = createOrLookup(key, () => {
            var upper = prefix.OrdinalPrefixUpperBound();
            var candidates = upper == null
                ? index.CollectGreaterThan(prefix, true) // no upper bound: every value from the prefix onwards
                : index.CollectRangeSearch(prefix, upper, true, false);
            if (prefix.HasExactOrdinalPrefixRange()) return candidates;
            var hits = new List<int>(); // the range is a superset here, so confirm against the value
            foreach (var id in candidates) {
                if (index.TryGetValue(id, out var v) && v.StartsWith(prefix, StringComparison.Ordinal)) hits.Add(id);
            }
            return hits;
        });
        return Intersection(nodeIds, matches);
    }

    /// <summary>
    /// Ids whose string holds value as a substring. No index answers a substring query directly, so
    /// the unique values are scanned and the ids of the matching ones unioned: work proportional to
    /// the number of distinct values rather than to the number of nodes, and no node is read. The
    /// matching (pre-intersection) set is cached by (index state, value).
    /// </summary>
    public IdSet WhereStringContains(IValueIndex<string> index, IdSet nodeIds, string value) {
        var key = new SetCacheKey(SetOperation.WhereStringContains, [index.StateId], [value]);
        var matches = createOrLookup(key, () => {
            var hits = new List<int>();
            foreach (var v in index.UniqueValues) { // an id holds one value, so ids stay unique across values
                if (v.Contains(value, StringComparison.Ordinal)) hits.AddRange(index.GetIds(v));
            }
            return hits;
        });
        return Intersection(nodeIds, matches);
    }

    // Generates a set with a single value, and caches it for future use.
    public IdSet SingleValueIdSet(int id) {
        var key = new SetCacheKey(SetOperation.SingleValueSet, [], [id]);
        return createOrLookup(key, () => {
            return [id];
        });
    }

    // a ∩ b
    public IdSet Intersection(IdSet a, IdSet b) {
        if (a.Count == 0 || b.Count == 0) return IdSet.Empty;
        if (b.Count == 1 && a.Has(b.First())) return b;
        if (a.Count == 1 && b.Has(a.First())) return a;
        var key = new SetCacheKey(SetOperation.Intersection, [a.StateId, b.StateId], null);
        return createOrLookup(key, () => {
            if (a.Bits is { } ba && b.Bits is { } bb) return DenseBitSet.And(ba, bb); // word-parallel
            var (small, big) = a.Count < b.Count ? (a, b) : (b, a); // the result is in the order of the smaller
            if (big.LookupBits is not { } bits) {
                var result = new List<int>();
                foreach (var id in small.Enumerate()) if (big.Has(id)) result.Add(id);
                return result;
            }
            if (small.Bits is { } sb && (long)small.Count * 2 > bits.WordCount) return DenseBitSet.And(sb, bits);
            return keep(small, bits, true);
        });
    }

    // the ids of the set that are in the bits, or are not, in the set's order
    static ICollection<int> keep(IdSet set, DenseBitSet bits, bool inside) {
        var kept = new int[set.Count];
        var n = 0;
        var chunks = new IdSet.Chunks(set, stackalloc int[256]);
        while (chunks.Next(out var ids)) {
            foreach (var id in ids) {
                kept[n] = id;
                if (bits.Contains(id) == inside) n++;
            }
        }
        if (n < kept.Length) Array.Resize(ref kept, n);
        return kept;
    }
    // a ∩ b
    public int CountIntersection(IdSet a, IdSet b) {
        if (a.Count == 0 || b.Count == 0) return 0;
        var key = new SetCacheKey(SetOperation.CountIntersection, [a.StateId, b.StateId], null);
        return countOrLookup(key, () => IdSet.IntersectionCount(a, b));
    }

    // ⋃ sets
    public IdSet Union(List<IdSet> sets) {
        if (sets.Any(s => s.Count == 0)) sets = sets.Where(s => s.Count > 0).ToList();
        if (sets.Count == 0) return IdSet.Empty;
        if (sets.Count == 1) return sets[0];
        var stateIds = new long[sets.Count];
        for (var i = 0; i < sets.Count; i++) stateIds[i] = sets[i].StateId;
        var key = new SetCacheKey(SetOperation.Union, stateIds, null);
        return createOrLookup(key, () => {
            if (sets.All(s => s.Bits != null)) { // word-parallel
                var bits = DenseBitSet.Or(sets[0].Bits!, sets[1].Bits!);
                for (var i = 2; i < sets.Count; i++) bits = DenseBitSet.Or(bits, sets[i].Bits!);
                return bits;
            }
            if (unionAsBits(CollectionsMarshal.AsSpan(sets)) is { } union) return union;
            var ids = new HashSet<int>();
            foreach (var set in sets) {
                foreach (var id in set.Enumerate()) ids.Add(id);
            }
            return ids;
        });
    }

    // The union of sets of which one alone is dense enough over the window of them all to be a bit set, which is what the
    // hash set of the ids would be made into; null when that is not certain.
    static DenseBitSet? unionAsBits(ReadOnlySpan<IdSet> sets) {
        int min = int.MaxValue, max = int.MinValue, largest = 0;
        foreach (var set in sets) {
            if (set.LookupBits is not { } bits) {
                if (set.Count > 1000) return null; // far apart
                foreach (var id in set.Enumerate()) {
                    if (id < min) min = id;
                    if (id > max) max = id;
                }
                continue;
            }
            min = Math.Min(min, bits.Base);
            max = Math.Max(max, bits.Base + (bits.WordCount << 6) - 1);
            if (set.Count > largest) largest = set.Count;
        }
        if (!DenseBitSet.WorthIt(largest, min, max)) return null;
        var union = new DenseBitSet(min, max);
        foreach (var set in sets) {
            if (set.LookupBits is { } bits) union.OrWith(bits);
            else foreach (var id in set.Enumerate()) union.Add(id);
        }
        return union;
    }
    // a ∪ b
    /// <summary>
    /// a ∪ b 
    /// </summary>
    /// <param name="a"></param>
    /// <param name="b"></param>
    /// <returns></returns>
    public IdSet Union(IdSet a, IdSet b) {
        if (a.Count == 0) return b;
        if (b.Count == 0) return a;
        var key = new SetCacheKey(SetOperation.Union, [a.StateId, b.StateId], null);
        return createOrLookup(key, () => {
            if (a.Bits is { } ba && b.Bits is { } bb) return DenseBitSet.Or(ba, bb); // word-parallel
            if (unionAsBits([a, b]) is { } union) return union;
            var ids = new HashSet<int>(a.Enumerate());
            foreach (var id in b.Enumerate()) ids.Add(id);
            return ids;
        });
    }
    // a - b = { x ∈ a | x ∉ b }
    /// <summary>
    /// a - b = { x ∈ a | x ∉ b } all elements in a that are not in b
    /// </summary>
    /// <param name="a">first set</param>
    /// <param name="b">set subtracted from first set</param>
    /// <returns></returns>
    public IdSet Difference(IdSet a, IdSet b) { // subtract b from a
        if (a.Count == 0) return IdSet.Empty;
        if (b.Count == 0) return a;
        var key = new SetCacheKey(SetOperation.Difference, [a.StateId, b.StateId], null);
        return createOrLookup(key, () => {
            // safe only when a is itself a bit set: a's enumeration order is then already ascending
            if (b.LookupBits is { } bb) return a.Bits is { } ba ? DenseBitSet.AndNot(ba, bb) : keep(a, bb, false);
            var result = new List<int>();
            foreach (var v in a.Enumerate()) if (!b.Has(v)) result.Add(v);
            return result;
        });
    }
    // a Δ b = (a - b) ∪ (b - a), also known as symmetric difference
    public IdSet DisjunctiveUnion(IdSet a, IdSet b) { // not used yet
        if (a.Count == 0) return b;
        if (b.Count == 0) return a;
        var key = new SetCacheKey(SetOperation.DisjunctiveUnion, [a.StateId, b.StateId], null);
        return createOrLookup(key, () => {
            var result = new List<int>();
            foreach (var v in a.Enumerate()) if (!b.Has(v)) result.Add(v);
            foreach (var v in b.Enumerate()) if (!a.Has(v)) result.Add(v);
            return result;
        });
    }
    internal IdSet FilterByQueryContext(IdSet set, QueryContext queryOptions, Definition definition) {
        throw new NotImplementedException();
        //if (set.Count == 0) return set;
        //var contextKeys = QueryContext.Memberships.Cast<object>().ToArray(); // more context can be added here if needed
        //var key = new SetCacheKey(SetOperation.FilterByUserReadAccess, [set.StateId], contextKeys);
        //return createOrLookup(key, () => {
        //    var result = new List<int>();
        //    foreach (var id in set.Enumerate()) {

        //    }
        //    return result;
        //});
    }


    public IdSet Page(IdSet ids, int page, int pageSize) {
        if ((long)page * pageSize <= 0 && pageSize >= ids.Count) return ids; // the whole set, in its own order
        var key = new SetCacheKey(SetOperation.Page, [ids.StateId], [page, pageSize]);
        return createOrLookup(key, () => {
            var result = new List<int>();
            // iterate to start:
            var enumerator = ids.Enumerate().GetEnumerator();
            for (var i = 0; i < page * pageSize; i++) {
                if (!enumerator.MoveNext()) break;
            }
            // iterate to end:
            for (var i = 0; i < pageSize; i++) {
                if (!enumerator.MoveNext()) break;
                result.Add(enumerator.Current);
            }
            return result;
        });
    }
    /// <summary>A page of a set in the order of the keys, the most important first. What is kept is the page, not the order.</summary>
    internal IdSet PageInOrder(IdSet ids, SortKeys[] by, int page, int pageSize) {
        var stateIds = new long[by.Length + 1];
        var values = new object[by.Length + 2];
        for (var i = 0; i < by.Length; i++) {
            stateIds[i] = by[i].StateId;
            values[i] = by[i].Descending;
        }
        stateIds[^1] = ids.StateId;
        values[^2] = page;
        values[^1] = pageSize;
        return createOrLookup(new SetCacheKey(SetOperation.PageInOrder, stateIds, values), () => SortKeys.First(ids, by, (page + 1) * pageSize)[(page * pageSize)..]);
    }
    public IdSet Take(IdSet ids, int take) {
        if (take >= ids.Count) return ids;
        var key = new SetCacheKey(SetOperation.Take, [ids.StateId], [take]);
        return createOrLookup(key, () => {
            var result = new List<int>();
            // iterate to start:
            var enumerator = ids.Enumerate().GetEnumerator();
            // iterate to end:
            for (var i = 0; i < take; i++) {
                if (!enumerator.MoveNext()) break;
                result.Add(enumerator.Current);
            }
            return result;
        });
    }
    public IdSet Skip(IdSet ids, int skip) {
        if (skip <= 0) return ids;
        var key = new SetCacheKey(SetOperation.Skip, [ids.StateId], [skip]);
        return createOrLookup(key, () => {
            var result = new List<int>();
            // iterate to start:
            var enumerator = ids.Enumerate().GetEnumerator();
            for (var i = 0; i < skip; i++) {
                if (!enumerator.MoveNext()) break;
            }
            // iterate to end:
            while (enumerator.MoveNext()) {
                result.Add(enumerator.Current);
            }
            return result;
        });
    }
    public IdSet SearchForIdSetUnranked(long sourceStateKey, TermSet value, bool orSearch, Func<ICollection<int>> search) {
        var key = new SetCacheKey(SetOperation.Search, [sourceStateKey], [value.ToString(), orSearch]);
        return createOrLookup(key, () => search());
    }
    public IdSet SearchSemantic(long sourceStateKey, string value, float defaultMinimumVectorSimilarity, Func<ICollection<int>> search) {
        var key = new SetCacheKey(SetOperation.SearchSemantic, [sourceStateKey], [value, defaultMinimumVectorSimilarity]);
        return createOrLookup(key, () => search());
    }

    public IdSet WhereTypes(IdSet set, IdSet[] allTypeSets) {
        var stateIds = new long[allTypeSets.Length + 1];
        stateIds[0] = set.StateId;
        var i = 1;
        foreach (var typeSet in allTypeSets) stateIds[i++] = typeSet.StateId;
        var key = new SetCacheKey(SetOperation.WhereTypes, stateIds, null);
        return createOrLookup(key, () => IdSet.CollectUnique(whereTypes(set, allTypeSets)));
        static IEnumerable<int> whereTypes(IdSet set, IdSet[] allTypeSets) {
            foreach (var id in set.Enumerate()) {
                foreach (var typeSet in allTypeSets) {
                    if (typeSet.Has(id)) {
                        yield return id;
                        break;
                    }
                }
            }
        }
    }
    internal IdSet WhereHasRelation(IdSet set, bool[] directions, Relation[] relations, int to, RelQuestion method) {
        var stateIds = new long[relations.Length + 1];
        for (var i = 0; i < relations.Length; i++) stateIds[i] = relations[i].GeneralStateId;
        stateIds[relations.Length] = set.StateId;
        var valueKeys = new object[2 + directions.Length];
        valueKeys[0] = to;
        valueKeys[1] = (int)method;
        for (var i = 0; i < directions.Length; i++) valueKeys[i + 2] = directions[i];
        var key = new SetCacheKey(SetOperation.WhereHasRelation, stateIds, valueKeys);
        return createOrLookup(key, () => {
            if (method != RelQuestion.Relates) throw new NotSupportedException();
            var result = new List<int>(); // each set id is tested once, so the list is distinct
            foreach (var id in set.Enumerate()) {
                if (containsRelation(0, id, directions, relations, to)) result.Add(id);
            }
            return result;
        });
    }
    /// <summary>
    /// Multi source BFS over one relation: all ids with min distance from the seed set within [minLevel, maxLevel].
    /// Cached; invalidated automatically when the relation or the seed set changes (state ids).
    /// </summary>
    internal IdSet TraverseRelation(IdSet seeds, Relation relation, bool fromTargetToSource, GraphDirection direction, int minLevel, int maxLevel, int maxVisited) {
        var key = new SetCacheKey(SetOperation.TraverseRelation,
            [relation.GeneralStateId, seeds.StateId],
            [fromTargetToSource, (int)direction, minLevel, maxLevel, maxVisited]);
        return createOrLookup(key, () => GraphTraversalUtils.CollectWithin(seeds, relation, fromTargetToSource, direction, minLevel, maxLevel, maxVisited));
    }
    bool containsRelation(int level, int from, bool[] directions, Relation[] relations, int to) {
        if (directions.Length - level == 1) // last level
            return relations[level].Contains(from, to, directions[level]);
        foreach (var target in relations[level].GetRelated(from, directions[level]).Enumerate()) { // recursive
            if (containsRelation(level + 1, target, directions, relations, to)) return true;
        }
        return false;
    }
    public IdSet WhereEqualId(IdSet a, int id) {
        var key = new SetCacheKey(SetOperation.WhereEqualId, [a.StateId], [id]);
        return createOrLookup(key, () => {
            if (a.Has(id)) return new SingleValueSet(id);
            return EmptySet.Instance;
        });
    }
    public IdSet WhereNotEqualId(IdSet a, int id) {
        var key = new SetCacheKey(SetOperation.WhereNotEqualId, [a.StateId], [id]);
        return createOrLookup(key, () => {
            if (a.Count == 0) return EmptySet.Instance;
            var newSet = new List<int>(a.Count); // a is a set, so removing one id keeps it distinct
            foreach (var v in a.Enumerate()) if (v != id) newSet.Add(v);
            return newSet;
        });
    }
    internal IdSet WhereEqual<T>(IValueIndex<T> index, T value) where T : notnull {
        var key = new SetCacheKey(SetOperation.WhereEqual, [index.StateId], [value]);
        return createOrLookup(key, () => index.GetIds(value));
    }
    internal IdSet WhereIn<T>(IValueIndex<T> index, IEnumerable<T> values) where T : notnull {
        var valueKeys = values.SelectMany(value => index.GetCacheKey(value, QueryType.Equal)).ToArray();
        var key = new SetCacheKey(SetOperation.WhereIn, [index.StateId], valueKeys);
        return createOrLookup(key, () => index.CollectIn(values));
    }
    internal IdSet WhereNotEqual<T>(IValueIndex<T> index, T value) where T : notnull {
        var key = new SetCacheKey(SetOperation.WhereNotEqual, [index.StateId], index.GetCacheKey(value, QueryType.NotEqual));
        return createOrLookup(key, () => index.CollectNotEqual(value));
    }
    internal IdSet WhereGreaterOrEqual<T>(IValueIndex<T> index, T value) where T : notnull {
        var key = new SetCacheKey(SetOperation.WhereGreaterOrEqual, [index.StateId], index.GetCacheKey(value, QueryType.GreaterOrEqual));
        return createOrLookup(key, () => index.CollectGreaterThan(value, true));
    }
    internal IdSet WhereGreater<T>(IValueIndex<T> index, T value) where T : notnull {
        var key = new SetCacheKey(SetOperation.WhereGreater, [index.StateId], index.GetCacheKey(value, QueryType.Greater));
        return createOrLookup(key, () => index.CollectGreaterThan(value, false));
    }
    internal IdSet WhereLessOrEqual<T>(IValueIndex<T> index, T value) where T : notnull {
        var key = new SetCacheKey(SetOperation.WhereLessOrEqual, [index.StateId], index.GetCacheKey(value, QueryType.LessOrEqual));
        return createOrLookup(key, () => index.CollectLessThan(value, true));
    }
    internal IdSet WhereLess<T>(IValueIndex<T> index, T value) where T : notnull {
        var key = new SetCacheKey(SetOperation.WhereLess, [index.StateId], index.GetCacheKey(value, QueryType.Less));
        return createOrLookup(key, () => index.CollectLessThan(value, false));
    }

    // all ids whose value is within the range (used by CountInRange, i.e. range facets)
    internal IdSet WhereValueInRange<T>(IValueIndex<T> index, T from, T to, bool fromInclusive, bool toInclusive) where T : notnull {
        var key = new SetCacheKey(SetOperation.WhereInRange, [index.StateId], [
            .. index.GetCacheKey(from, fromInclusive ? QueryType.GreaterOrEqual : QueryType.Greater),
            .. index.GetCacheKey(to, toInclusive ? QueryType.LessOrEqual : QueryType.Less),
            fromInclusive,
            toInclusive
                ]);
        return createOrLookup(key, () => index.CollectRangeSearch(from, to, fromInclusive, toInclusive));
    }
    internal IdSet WhereRangeOverlapsRange<T>(IValueIndex<T> indexFrom, IValueIndex<T> indexTo, T from, T to, bool fromInclusive, bool toInclusive) where T : notnull {
        var key = new SetCacheKey(SetOperation.WherePartOfRange, [indexFrom.StateId, indexTo.StateId], [
            .. indexFrom.GetCacheKey(from, fromInclusive ? QueryType.GreaterOrEqual : QueryType.Greater),
            .. indexTo.GetCacheKey(from, fromInclusive ? QueryType.GreaterOrEqual : QueryType.Greater),
            .. indexFrom.GetCacheKey(to, toInclusive ? QueryType.LessOrEqual : QueryType.Less),
            .. indexTo.GetCacheKey(to, toInclusive ? QueryType.LessOrEqual : QueryType.Less),
            fromInclusive,
            toInclusive]);
        // each id holds exactly one (from, to) range, so the overlap enumeration is distinct
        return createOrLookup(key, () => IdSet.CollectUnique(indexFrom.WhereRangeOverlapsRange(indexTo, from, to, fromInclusive, toInclusive)));
    }

    public IdSet OrderBy<T>(IValueIndex<T> index, IdSet unsorted, bool descending) where T : notnull {
        var key = new SetCacheKey(descending ? SetOperation.OrderByDescending : SetOperation.OrderByAscending, [index.StateId, unsorted.StateId], null);
        return createOrLookup(key, () => {
            if (index is ISortKeySource source && source.GetSortKeys(descending, unsorted.Count) is { } keys) return new FixedOrderedSet(keys.Sort(unsorted), unsorted.Count);
            // the index comparer (ordinal for strings): the default comparer is culture sensitive
            // and would order the same data differently than every other index operation
            // a node the index has no value for goes last: one only a selected revision makes readable (a preview
            // of a draft never published) is in the set, while the index holds what readers read
            var ids = new int[unsorted.Count];
            var values = new T[unsorted.Count];
            var n = 0;
            List<int>? missing = null;
            var inner = unwrapped(index);
            foreach (var id in unsorted.Enumerate()) {
                if (inner.TryGetValue(id, out var value)) { ids[n] = id; values[n++] = value; }
                else (missing ??= []).Add(id);
            }
            var sorted = sortStable(values, ids, n, descending);
            return new FixedOrderedSet(missing == null ? sorted : sorted.Concat(missing), unsorted.Count);
        });
    }
    // The ids by their values, equal values in the order they came in, as a stable sort leaves them (a second
    // OrderBy keeps the first as its tie-break). Sorting the values as a plain array is several times faster than
    // a LINQ OrderBy; it is not stable, so the positions within each run of equal values are put back in order.
    static int[] sortStable<T>(T[] values, int[] ids, int n, bool descending) where T : notnull {
        var comparer = ValueIndex<T>.comparer;
        var positions = new int[n];
        for (var i = 0; i < n; i++) positions[i] = i;
        Array.Sort(values, positions, 0, n, typeof(T) == typeof(string) ? comparer : null); // null: the default comparer, on its fast path
        var result = new int[n];
        var at = descending ? n : 0;
        for (var start = 0; start < n;) {
            var end = start + 1;
            while (end < n && comparer.Compare(values[start], values[end]) == 0) end++;
            if (end - start > 1) Array.Sort(positions, start, end - start);
            if (descending) at -= end - start;
            for (var i = start; i < end; i++) result[at + i - start] = ids[positions[i]];
            if (!descending) at += end - start;
            start = end;
        }
        return result;
    }
    public int CountEqual<T>(IValueIndex<T> index, IdSet nodeIds, T v) where T : notnull {
        var key = new SetCacheKey(SetOperation.CountEqual, [index.StateId, nodeIds.StateId], [v]);
        // counting against the cached value set intersects the smaller side over in-memory ids;
        // enumerating index.GetIds(v) directly would re-read every id of the value from the
        // index for every set the count cache has not seen (e.g. every new search string)
        return countOrLookup(key, () => IdSet.IntersectionCount(this.WhereEqual(index, v), nodeIds));
    }
    /// <summary>The key of a count by its bounds as they are: IValueIndex.GetCacheKey reads the index's tree several times for a bound no node has, more than the counting costs.</summary>
    internal static object[] RangeCountKey<T>(T from, T to, bool fromInclusive, bool toInclusive) where T : notnull => [from, to, fromInclusive, toInclusive];
    public int CountInRange<T>(IValueIndex<T> index, IdSet nodeIds, T from, T to, bool fromInclusive, bool toInclusive) where T : notnull {
        if (nodeIds.Count == 0) return 0;
        var key = new SetCacheKey(SetOperation.CountInRange, [index.StateId, nodeIds.StateId], RangeCountKey(from, to, fromInclusive, toInclusive));
        // same reasoning as CountEqual: the range's id set is cached per index state, so only the
        // first count of a given range pays for reading it from the index
        return countOrLookup(key, () => IdSet.IntersectionCount(this.WhereValueInRange(index, from, to, fromInclusive, toInclusive), nodeIds));
    }

    internal void ClearCache() {
        _cache.ClearAll_NotSize0();
        _aggregateCache.ClearAll_NotSize0();
    }
    internal void HalfCacheSize() {
        _cache.HalfSize();
        _aggregateCache.HalfSize();
    }
    internal void AddCacheCounters(StoreCounters counters) {
        counters.SetCacheHits = _cache.Hits;
        counters.SetCacheMisses = _cache.Misses;
        counters.SetCacheOverflows = _cache.Overflows;
        counters.AggregateCacheCount = _aggregateCache.Count;
        counters.AggregateCacheHits = _aggregateCache.Hits;
        counters.AggregateCacheMisses = _aggregateCache.Misses;
        counters.AggregateCacheOverflows = _aggregateCache.Overflows;
    }
    internal long CacheSize => _cache.Size + _aggregateCache.Size;
    internal int CacheCount => _cache.Count + _aggregateCache.Count;
}
