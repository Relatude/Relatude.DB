
using System.Collections;
using System.Collections.Frozen;
using System.Numerics;
using System.Runtime.InteropServices;

namespace Relatude.DB.DataStores.Sets;
/// <summary>
/// Immutable set of ids.
/// StateId is used to identify the state of the set.
/// If StateId is long.MaxValue, the set or resulting sets are not cached.
/// Large dense sets are held as a <see cref="DenseBitSet"/> (ascending enumeration, O(1) lookup,
/// word-parallel intersection counts), also when they were given as a list that is ascending already;
/// everything else keeps the given order in an int array.
/// NB: passing a DenseBitSet to the constructor transfers ownership of it - callers holding on
/// to a live bit set (e.g. MutableSet) must pass a clone.
/// </summary>
public class IdSet {
    const int arrayHashLimit = 200;
    readonly ICollection<int> _ids;
    ISet<int>? _fastSet; // lookup accelerator for the int[] representation when its ids are too far apart for _fastBits
    DenseBitSet? _fastBits; // the same as bits, which take less memory and make the set count word-parallel; both created on demand
    int[]? _asArray;
    public IdSet(ICollection<int> uniqueListOfIds, long stateId) {
        StateId = stateId;
        if (uniqueListOfIds is DenseBitSet bits) { // ownership transferred, see class notes
            _ids = bits;
            return;
        }
        if (uniqueListOfIds is MutableSet ms && ms.TryGetBits(out var liveBits)) {
            _ids = liveBits.Clone(); // snapshot: one word-array copy instead of materializing ids
            return;
        }
        // only collections without meaningful order may switch to the (ascending) bit set
        // representation; arrays, lists and ordered sets keep their given order:
        if (uniqueListOfIds is HashSet<int> or MutableSet && uniqueListOfIds.Count > arrayHashLimit) {
            int min = int.MaxValue, max = int.MinValue;
            foreach (var id in uniqueListOfIds) {
                if (id < min) min = id;
                if (id > max) max = id;
            }
            if (DenseBitSet.WorthIt(uniqueListOfIds.Count, min, max)) {
                _ids = DenseBitSet.From(uniqueListOfIds, min, max);
                return;
            }
        }
        if (uniqueListOfIds.Count > arrayHashLimit) { // ascending already: bits enumerate in the same order
            var given = uniqueListOfIds switch { int[] a => a, List<int> l => CollectionsMarshal.AsSpan(l), _ => default(ReadOnlySpan<int>) };
            if (given.Length > 0 && DenseBitSet.WorthIt(given.Length, given[0], given[^1]) && isAscending(given)) {
                var ascending = new DenseBitSet(given[0], given[^1]);
                ascending.AddRange(given);
                _ids = ascending;
                return;
            }
        }
        var arr = new int[uniqueListOfIds.Count];
        uniqueListOfIds.CopyTo(arr, 0);
        _ids = arr;
    }
    static bool isAscending(ReadOnlySpan<int> ids) {
        for (var i = 1; i < ids.Length; i++) if (ids[i - 1] >= ids[i]) return false;
        return true;
    }
    private IdSet(int id, long stateId) {
        _ids = new int[1] { id };
        StateId = stateId;
    }
    public static readonly IdSet Empty = new(EmptySet.Instance, 0);
    public static readonly IdSet EmptyUncachable = UncachableSet(EmptySet.Instance);
    public static IdSet SingleIdSet(int id) => new IdSet(id, long.MaxValue - id); // using id as stateId, avoiding collisions by using long.MaxValue - id
    public static IdSet UncachableSet(ICollection<int> ids) => new(ids, long.MaxValue); // MaxValue means not cached
    /// <summary>What <see cref="UncachableSet"/> makes of a HashSet the ids were added to in this order, without the HashSet.</summary>
    internal static IdSet UncachableSetOfUnordered(List<int> uniqueIds) {
        if (uniqueIds.Count > arrayHashLimit) {
            int min = int.MaxValue, max = int.MinValue;
            foreach (var id in uniqueIds) {
                if (id < min) min = id;
                if (id > max) max = id;
            }
            if (DenseBitSet.WorthIt(uniqueIds.Count, min, max)) return new(DenseBitSet.From(uniqueIds, min, max), long.MaxValue);
        }
        return new(uniqueIds, long.MaxValue);
    }
    public long StateId { get; }
    public int Count => _ids.Count;
    public IEnumerable<int> Enumerate() => _ids;
    internal DenseBitSet? Bits => _ids as DenseBitSet; // enables word-parallel set operations in SetRegister
    /// <summary>The set as bits whatever order it holds its ids in, for what does not ask for an order. Null when the ids are few or far apart.</summary>
    internal DenseBitSet? LookupBits {
        get {
            if (_ids is DenseBitSet bits) return bits;
            ensureFastSetIfBetter();
            return _fastBits;
        }
    }
    public bool Has(int id) { // Using "Has" name instead of "Contains" to avoid confusion with the "Contains" method of Enumerable or LINQ
        if (_ids is DenseBitSet bits) return bits.Contains(id);
        ensureFastSetIfBetter();
        if (_fastBits is { } fast) return fast.Contains(id);
        return _fastSet != null ? _fastSet.Contains(id) : _ids.Contains(id);
    }
    public int First() => _ids.First();
    string? _s = null;
    public string AsStringList() {
        if (_s == null) {
            var sb = new System.Text.StringBuilder();
            foreach (var id in _ids) {
                sb.Append(id);
                sb.Append(',');
            }
            if (sb.Length > 0) sb.Length--;
            _s = sb.ToString();
        }
        return _s;

    }
    void ensureFastSetIfBetter() {
        // never replaces _ids, only adds a lookup accelerator, so enumeration order is preserved
        if (_fastSet != null || _fastBits != null || _ids.Count <= arrayHashLimit) return;
        if (_ids is int[] arr) {
            int min = int.MaxValue, max = int.MinValue;
            foreach (var id in arr) {
                if (id < min) min = id;
                if (id > max) max = id;
            }
            if (min >= 0 && (long)max - min < (long)arr.Length * 128) { // at most 16 bytes an id, what a hash set takes at the least
                var bits = new DenseBitSet(min, max);
                bits.AddRange(arr);
                _fastBits = bits;
                return;
            }
        }
        _fastSet = _ids.ToFrozenSet();
    }
    /// <summary>
    /// Splits the set into up to maxParts independently enumerable slices that together cover
    /// every id exactly once, for parallel scans. Slices follow the backing representation
    /// (bit set word ranges or array segments); their combined order is NOT Enumerate()'s order,
    /// so only use this for order-independent work like counting.
    /// </summary>
    internal IEnumerable<int>[] Partition(int maxParts) {
        if (maxParts <= 1 || Count == 0) return [Enumerate()];
        if (_ids is DenseBitSet bits) {
            var words = bits.WordCount;
            var parts = Math.Min(maxParts, words);
            var result = new IEnumerable<int>[parts];
            var from = 0;
            for (var i = 0; i < parts; i++) {
                var to = (int)((long)words * (i + 1) / parts);
                result[i] = bits.EnumerateWordRange(from, to);
                from = to;
            }
            return result;
        } else {
            var arr = ToArray();
            var parts = Math.Min(maxParts, arr.Length);
            var result = new IEnumerable<int>[parts];
            var from = 0;
            for (var i = 0; i < parts; i++) {
                var to = (int)((long)arr.Length * (i + 1) / parts);
                result[i] = new ArraySegment<int>(arr, from, to - from);
                from = to;
            }
            return result;
        }
    }
    /// <summary>
    /// Collects an enumeration of DISTINCT ids into the best set representation in one pass:
    /// a <see cref="DenseBitSet"/> when large and dense enough, otherwise a plain list.
    /// This replaces the old "new HashSet&lt;int&gt;(ids)" pattern in the set builders, which paid
    /// a hash insert and ~8x the memory per id only to be converted to a bit set right after -
    /// that materialization dominated the cold cost of large range and text queries.
    /// NB: the input must not contain duplicates (a list would keep them and corrupt Count);
    /// all callers enumerate index structures that hold each id at most once.
    /// </summary>
    static internal ICollection<int> CollectUnique(IEnumerable<int> uniqueIds) {
        var list = new List<int>();
        int min = int.MaxValue, max = int.MinValue;
        foreach (var id in uniqueIds) {
            if (id < min) min = id;
            if (id > max) max = id;
            list.Add(id);
        }
        if (DenseBitSet.WorthIt(list.Count, min, max)) return DenseBitSet.From(list, min, max);
        return list;
    }
    static internal int IntersectionCount(IdSet set1, IdSet set2) {
        if (set1.Count == 0 || set2.Count == 0) return 0;
        if (set1.Bits is { } b1 && set2.Bits is { } b2) return DenseBitSet.AndCount(b1, b2);
        var (small, big) = set1.Count < set2.Count ? (set1, set2) : (set2, set1);
        if (big.LookupBits is { } bits) {
            // a test per id costs about what two words of an AND do
            if ((long)small.Count * 2 > bits.WordCount && small.LookupBits is { } both) return DenseBitSet.AndCount(both, bits);
            if (small._ids is int[] ids) return bits.CountOf(ids);
        }
        var count = 0;
        foreach (var id in small._ids) if (big.Has(id)) count++;
        return count;
    }
    /// <summary>Walks the ids in the set's own order as spans, for loops over many of them: an enumerator costs two calls an id.</summary>
    internal ref struct Chunks(IdSet set, Span<int> buffer) {
        readonly DenseBitSet? _bits = set.Bits;
        readonly ReadOnlySpan<int> _all = set.Bits != null ? default : set._ids as int[] ?? set.ToArray();
        readonly Span<int> _buffer = buffer;
        int _word;
        ulong _left;
        bool _started;
        public bool Next(out ReadOnlySpan<int> ids) {
            if (_bits == null) {
                ids = _started ? default : _all;
                _started = true;
                return ids.Length > 0;
            }
            var words = _bits.Words;
            var n = 0;
            if (!_started) {
                _started = true;
                _left = words[0];
            }
            while (true) {
                var at = _bits.Base + (_word << 6);
                while (_left != 0) {
                    if (n == _buffer.Length) {
                        ids = _buffer;
                        return true;
                    }
                    _buffer[n++] = at + BitOperations.TrailingZeroCount(_left);
                    _left &= _left - 1;
                }
                if (_word + 1 >= words.Length) break;
                _left = words[++_word];
            }
            ids = _buffer[..n];
            return n > 0;
        }
    }
    public int MemSizeEstimate => _ids is DenseBitSet bits ? bits.MemSizeEstimate : 3 * sizeof(int) * _ids.Count + 30;
    public int[] ToArray() {
        if (_asArray == null) {
            if (_ids is int[] arr) return arr;
            _asArray = new int[_ids.Count];
            var i = 0;
            foreach (var id in _ids) _asArray[i++] = id;
        }
        return _asArray;
    }
}
