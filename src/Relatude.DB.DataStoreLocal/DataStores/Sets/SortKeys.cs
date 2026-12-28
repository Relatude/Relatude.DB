using System.Runtime.InteropServices;

namespace Relatude.DB.DataStores.Sets;

/// <summary>
/// A number for each id that orders the ids as a value of theirs does, in the direction asked for: the smallest comes
/// first, and an id with no value has <see cref="long.MaxValue"/>, so it is last in either direction.
/// </summary>
internal abstract class SortKeys {
    /// <summary>The state of the index the keys are of, and their direction: what a cached page of the order is known by.</summary>
    public long StateId { get; init; } = long.MaxValue;
    public bool Descending { get; init; }
    public abstract void Fill(ReadOnlySpan<int> ids, Span<long> keys);
    public long Of(int id) {
        var key = 0L;
        Fill([id], new Span<long>(ref key));
        return key;
    }

    /// <summary>
    /// The first ids of a set ordered by the keys, the most important first; ids no key tells apart stay in the set's own
    /// order. It is what sorting the whole set and taking the first gives, in one pass that keeps only what can still be
    /// among them.
    /// </summary>
    public static int[] First(IdSet set, ReadOnlySpan<SortKeys> by, int take) {
        take = Math.Min(take, set.Count);
        if (take <= 0) return [];
        var width = by.Length;
        var room = take * 2 + 500;
        var kept = new Row[room];
        var others = width > 1 ? new long[room * (width - 1)] : [];
        var n = 0;
        var full = false; // from when there are enough rows, worst is the last of those that count
        var worst = new long[width];
        var position = 0;
        var chunks = new IdSet.Chunks(set, stackalloc int[256]);
        Span<long> keys = stackalloc long[256];
        Span<long> rest = stackalloc long[width];
        while (chunks.Next(out var chunk)) {
            for (; chunk.Length > 0; chunk = chunk[Math.Min(256, chunk.Length)..]) {
                var ids = chunk[..Math.Min(256, chunk.Length)];
                by[0].Fill(ids, keys);
                for (var i = 0; i < ids.Length; i++, position++) {
                    var key = keys[i];
                    if (full && key > worst[0]) continue;
                    var known = 1;
                    if (full && key == worst[0]) { // told apart by the next keys, else it comes after what is there already
                        var before = false;
                        for (; known < width; known++) {
                            rest[known] = by[known].Of(ids[i]);
                            if (rest[known] == worst[known]) continue;
                            before = rest[known] < worst[known];
                            known++;
                            break;
                        }
                        if (!before) continue;
                    }
                    for (; known < width; known++) rest[known] = by[known].Of(ids[i]);
                    if (n == room) {
                        n = sortAndCut(kept, others, width, n, take);
                        full = true;
                        setWorst();
                        if (compare(key, rest) >= 0) continue;
                    }
                    kept[n] = new Row(key, position, ids[i], n);
                    for (var k = 1; k < width; k++) others[n * (width - 1) + k - 1] = rest[k];
                    n++;
                    if (!full && n == take && take < 500) { // a bound from early on, before the room is used up
                        n = sortAndCut(kept, others, width, n, take);
                        full = true;
                        setWorst();
                    }
                }
            }
        }
        n = sortAndCut(kept, others, width, n, take);
        var result = new int[n];
        for (var i = 0; i < n; i++) result[i] = kept[i].Id;
        return result;

        void setWorst() {
            worst[0] = kept[take - 1].Key;
            for (var k = 1; k < width; k++) worst[k] = others[(take - 1) * (width - 1) + k - 1];
        }
        int compare(long key, ReadOnlySpan<long> next) {
            if (key != worst[0]) return key < worst[0] ? -1 : 1;
            for (var k = 1; k < width; k++) if (next[k] != worst[k]) return next[k] < worst[k] ? -1 : 1;
            return 0;
        }
    }
    // Slot: where the row's other keys are
    readonly record struct Row(long Key, int Position, int Id, int Slot);
    static int sortAndCut(Row[] rows, long[] others, int width, int n, int take) {
        var w = width - 1;
        rows.AsSpan(0, n).Sort((a, b) => {
            var c = a.Key.CompareTo(b.Key);
            for (var k = 0; c == 0 && k < w; k++) c = others[a.Slot * w + k].CompareTo(others[b.Slot * w + k]);
            return c != 0 ? c : a.Position.CompareTo(b.Position);
        });
        n = Math.Min(n, take);
        if (w > 0) { // the other keys follow their rows
            var moved = new long[n * w];
            for (var i = 0; i < n; i++) others.AsSpan(rows[i].Slot * w, w).CopyTo(moved.AsSpan(i * w));
            moved.CopyTo(others, 0);
        }
        for (var i = 0; i < n; i++) rows[i] = rows[i] with { Slot = i };
        return n;
    }

    /// <summary>All ids of a set ordered by one key.</summary>
    public int[] Sort(IdSet set) {
        var ids = new int[set.Count];
        var n = 0;
        var chunks = new IdSet.Chunks(set, stackalloc int[256]);
        while (chunks.Next(out var chunk)) {
            chunk.CopyTo(ids.AsSpan(n));
            n += chunk.Length;
        }
        var keys = new long[n];
        Fill(ids, keys);
        var positions = new int[n];
        for (var i = 0; i < n; i++) positions[i] = i;
        Array.Sort(keys, positions); // not stable: the positions within a run of equal keys are put back in order
        for (var start = 0; start < n;) {
            var end = start + 1;
            while (end < n && keys[end] == keys[start]) end++;
            if (end - start > 1) Array.Sort(positions, start, end - start);
            start = end;
        }
        for (var i = 0; i < n; i++) positions[i] = ids[positions[i]];
        return positions;
    }

    /// <summary>Values as whole numbers in the same order, for the types of which every value has one that can also be negated; null for the others.</summary>
    public static Func<T, long>? NumberOf<T>() {
        if (typeof(T) == typeof(int)) return (Func<T, long>)(object)(Func<int, long>)(v => v);
        if (typeof(T) == typeof(DateTime)) return (Func<T, long>)(object)(Func<DateTime, long>)(v => v.Ticks);
        if (typeof(T) == typeof(DateTimeOffset)) return (Func<T, long>)(object)(Func<DateTimeOffset, long>)(v => v.UtcTicks);
        if (typeof(T) == typeof(float)) return (Func<T, long>)(object)(Func<float, long>)(v => ofDouble(v));
        if (typeof(T) == typeof(double)) return (Func<T, long>)(object)(Func<double, long>)ofDouble;
        return null;
    }
    // the bits of a double order as the doubles do once those of the negative ones are turned round
    static long ofDouble(double v) {
        if (double.IsNaN(v)) return -long.MaxValue + 1; // before the others, as the comparer has it
        var bits = BitConverter.DoubleToInt64Bits(v);
        return bits >= 0 ? bits : long.MinValue - bits;
    }
}

/// <summary>An index that can order ids without a sort of its values (see <see cref="SortKeys"/>); null when it cannot.</summary>
internal interface ISortKeySource {
    SortKeys? GetSortKeys(bool descending, int idCount);
}
