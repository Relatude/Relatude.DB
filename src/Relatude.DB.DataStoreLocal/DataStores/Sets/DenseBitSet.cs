using Relatude.DB.Common;
using System.Collections;
using System.Diagnostics;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;

namespace Relatude.DB.DataStores.Sets;

/// <summary>
/// Set of node ids stored as one bit per id in a window of 64-bit words. Node ids are dense
/// small integers, so this is both the smallest and the fastest representation for large sets:
/// membership is one bit test and set operations (intersection counts in particular, which
/// facet counting is made of) run word-parallel with popcount instead of per-element probing.
/// Enumeration order is always ascending id.
/// </summary>
public sealed class DenseBitSet : ICollection<int> {
    static bool _debugOutput = false;
    ulong[] _words;
    int _base; // id of bit 0, always a multiple of 64
    public int Count { get; private set; }
    public bool IsReadOnly => false;

    public DenseBitSet(int minId, int maxId) {
        _base = (minId < 0 ? 0 : minId) & ~63;
        _words = new ulong[wordsNeeded(_base, maxId)];
    }
    DenseBitSet(ulong[] words, int baseId, int count) {
        _words = words;
        _base = baseId;
        Count = count;
    }
    static int wordsNeeded(int baseId, int maxId) => ((maxId - baseId) >> 6) + 1;

    /// <summary>True when a bit set is worth it for a set of this shape: large enough to matter and
    /// dense enough that the window costs at most about twice an int array (it is then still much
    /// faster, and usually far smaller).</summary>
   // public static bool WorthIt(int count, int minId, int maxId) => false;
    public static bool WorthIt(int count, int minId, int maxId) => count > 256 && minId >= 0 && (long)maxId - minId < (long)count * 64;

    /// <summary>True when <paramref name="id"/> is inside the window, or the window grown to hold it is still worth it (see <see cref="WorthIt"/>).</summary>
    public bool WorthGrowingTo(int id) {
        if (id < 0) return false;
        var end = _base + (_words.Length << 6); // exclusive
        if (id >= _base && id < end) return true;
        long newMin = Math.Min(_base, id & ~63);
        long newMax = Math.Max(id, end - 1);
        return newMax - newMin < (Count + 1L) * 64;
    }
    public static DenseBitSet From(IEnumerable<int> ids, int minId, int maxId) {
        var set = new DenseBitSet(minId, maxId);
        if (ids is int[] arr) set.AddRange(arr);
        else if (ids is List<int> list) set.AddRange(CollectionsMarshal.AsSpan(list));
        else foreach (var id in ids) set.Add(id);
        return set;
    }
    /// <summary>Adds ids in any order, each at most a few instructions while they lie inside the window.</summary>
    public void AddRange(ReadOnlySpan<int> ids) {
        var words = _words;
        var limit = (uint)words.Length << 6;
        var added = 0;
        for (var n = 0; n < ids.Length; n++) {
            var i = ids[n] - _base;
            if ((uint)i >= limit) {
                Count += added;
                added = 0;
                Add(ids[n]); // grows the window
                words = _words;
                limit = (uint)words.Length << 6;
                continue;
            }
            ref var w = ref words[i >> 6];
            var before = w;
            w = before | 1UL << i;
            if (w != before) added++;
        }
        Count += added;
    }
    public DenseBitSet Clone() => new((ulong[])_words.Clone(), _base, Count);

    public bool Contains(int id) {
        var i = id - _base;
        if ((uint)i >= (uint)_words.Length << 6) return false;
        return (_words[i >> 6] & 1UL << (i & 63)) != 0;
    }
    public void Add(int id) {
        if (id < _base || id >= _base + (_words.Length << 6)) grow(id);
        var i = id - _base;
        ref var w = ref _words[i >> 6];
        var bit = 1UL << (i & 63);
        if ((w & bit) != 0) return;
        w |= bit;
        Count++;
    }
    public bool Remove(int id) {
        var i = id - _base;
        if ((uint)i >= (uint)_words.Length << 6) return false;
        ref var w = ref _words[i >> 6];
        var bit = 1UL << (i & 63);
        if ((w & bit) == 0) return false;
        w &= ~bit;
        Count--;
        return true;
    }
    void grow(int id) {
        var newBase = Math.Min(_base, (id < 0 ? 0 : id) & ~63);
        var newMax = Math.Max(id, _base + (_words.Length << 6) - 1);
        var newWords = new ulong[Math.Max(wordsNeeded(newBase, newMax), _words.Length * 2)];
        Array.Copy(_words, 0, newWords, (_base - newBase) >> 6, _words.Length);
        _words = newWords;
        _base = newBase;
    }
    public void Clear() {
        Array.Clear(_words);
        Count = 0;
    }
    public IEnumerator<int> GetEnumerator() {
        for (var w = 0; w < _words.Length; w++) {
            var word = _words[w];
            while (word != 0) {
                var bit = BitOperations.TrailingZeroCount(word);
                yield return _base + (w << 6) + bit;
                word &= word - 1; // clear lowest set bit
            }
        }
    }
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    internal int WordCount => _words.Length;
    internal int Base => _base;
    internal ReadOnlySpan<ulong> Words => _words;
    /// <summary>Takes over words filled by the caller, bit 0 of the first being <paramref name="baseId"/> (a multiple of 64).</summary>
    internal static DenseBitSet FromWords(ulong[] words, int baseId) {
        var count = 0;
        foreach (var w in words) count += BitOperations.PopCount(w);
        return new DenseBitSet(words, baseId, count);
    }
    /// <summary>How many of the ids are in the set.</summary>
    internal int CountOf(ReadOnlySpan<int> ids) {
        var words = _words;
        var limit = (uint)words.Length << 6;
        var count = 0;
        foreach (var id in ids) {
            var i = id - _base;
            if ((uint)i < limit) count += (int)(words[i >> 6] >> i & 1);
        }
        return count;
    }
    /// <summary>The ids whose bits lie in words [wordFrom, wordToExclusive) - lets large scans be
    /// split into independent slices for parallel counting.</summary>
    internal IEnumerable<int> EnumerateWordRange(int wordFrom, int wordToExclusive) {
        for (var w = wordFrom; w < wordToExclusive; w++) {
            var word = _words[w];
            while (word != 0) {
                var bit = BitOperations.TrailingZeroCount(word);
                yield return _base + (w << 6) + bit;
                word &= word - 1; // clear lowest set bit
            }
        }
    }
    public void CopyTo(int[] array, int arrayIndex) {
        foreach (var id in this) array[arrayIndex++] = id;
    }
    public int MemSizeEstimate => _words.Length * 8 + 40;

    internal void WriteTo(BinaryWriter w) {
        w.Write(_base);
        w.Write(Count);
        w.Write(_words.Length);
        var bytes = new byte[_words.Length * 8];
        Buffer.BlockCopy(_words, 0, bytes, 0, bytes.Length);
        w.Write(bytes);
    }
    internal static DenseBitSet ReadFrom(BinaryReader r) {
        var baseId = r.ReadInt32();
        var count = r.ReadInt32();
        var wordCount = r.ReadInt32();
        if (wordCount < 0 || wordCount > 512 * 1024 * 1024 / 8) throw new InvalidDataException("Unreasonable bit set size.");
        var words = new ulong[wordCount];
        var bytes = r.ReadBytes(wordCount * 8);
        if (bytes.Length != wordCount * 8) throw new EndOfStreamException();
        Buffer.BlockCopy(bytes, 0, words, 0, bytes.Length);
        return new DenseBitSet(words, baseId, count);
    }


    /// <summary>|a ∩ b| by word-parallel AND + popcount over the overlapping window.</summary>
    public static int AndCount(DenseBitSet a, DenseBitSet b) {
        Stopwatch? sw = _debugOutput ? Stopwatch.StartNew() : null;
        if (a.Count == 0 || b.Count == 0) return 0;
        overlap(a, b, out var wa, out var wb, out var n);
        var count = andCount(a._words.AsSpan(wa, n), b._words.AsSpan(wb, n));
        if (sw != null) Console.WriteLine($"AndCount took {sw.ToMs()} Count A: {a.Count}, Count B: {b.Count}");
        return count;
    }
    public static DenseBitSet And(DenseBitSet a, DenseBitSet b) {
        Stopwatch? sw = _debugOutput ? Stopwatch.StartNew() : null;
        overlap(a, b, out var wa, out var wb, out var n);
        var words = new ulong[n < 1 ? 1 : n];
        var count = 0;
        for (var i = 0; i < n; i++) {
            var w = a._words[wa + i] & b._words[wb + i];
            words[i] = w;
            count += BitOperations.PopCount(w);
        }
        if (sw != null) Console.WriteLine($"And took {sw.ToMs()} Count A: {a.Count}, Count B: {b.Count}, Count AND: {count}");
        return new DenseBitSet(words, Math.Max(a._base, b._base), count);
    }
    public static DenseBitSet Or(DenseBitSet a, DenseBitSet b) {
        Stopwatch? sw = _debugOutput ? Stopwatch.StartNew() : null;
        var newBase = Math.Min(a._base, b._base);
        var newMax = Math.Max(a._base + (a._words.Length << 6), b._base + (b._words.Length << 6)) - 1;
        var words = new ulong[wordsNeeded(newBase, newMax)];
        var count = 0;
        var oa = (a._base - newBase) >> 6;
        var ob = (b._base - newBase) >> 6;
        for (var i = 0; i < words.Length; i++) {
            var ia = i - oa;
            var ib = i - ob;
            var w = ((uint)ia < (uint)a._words.Length ? a._words[ia] : 0) | ((uint)ib < (uint)b._words.Length ? b._words[ib] : 0);
            words[i] = w;
            count += BitOperations.PopCount(w);
        }
        if (sw != null) Console.WriteLine($"Or took {sw.ToMs()} Count A: {a.Count}, Count B: {b.Count}, Count OR: {count}");
        return new DenseBitSet(words, newBase, count);
    }
    /// <summary>this |= other. Bits of other outside this window are added individually.</summary>
    public void OrWith(DenseBitSet other) {
        Stopwatch? sw = _debugOutput ? Stopwatch.StartNew() : null;
        overlap(this, other, out var wt, out var wo, out var n);
        for (var i = 0; i < n; i++) {
            var before = _words[wt + i];
            var merged = before | other._words[wo + i];
            if (merged != before) {
                Count += BitOperations.PopCount(merged) - BitOperations.PopCount(before);
                _words[wt + i] = merged;
            }
        }
        for (var w = 0; w < other._words.Length; w++) {
            if (w >= wo && w < wo + n) continue;
            var word = other._words[w];
            while (word != 0) {
                var bit = BitOperations.TrailingZeroCount(word);
                Add(other._base + (w << 6) + bit);
                word &= word - 1;
            }
        }
        if (sw != null) Console.WriteLine($"OrWith took {sw.ToMs()} Count A: {Count}, Count B: {other.Count}");
    }
    /// <summary>a \ b (all of a except the ids also in b).</summary>
    public static DenseBitSet AndNot(DenseBitSet a, DenseBitSet b) {
        Stopwatch? sw = _debugOutput ? Stopwatch.StartNew() : null;
        var words = (ulong[])a._words.Clone();
        overlap(a, b, out var wa, out var wb, out var n);
        var removed = 0;
        for (var i = 0; i < n; i++) {
            var before = words[wa + i];
            var after = before & ~b._words[wb + i];
            words[wa + i] = after;
            removed += BitOperations.PopCount(before) - BitOperations.PopCount(after);
        }
        if (sw != null) Console.WriteLine($"AndNot took {sw.ToMs()} Count A: {a.Count}, Count B: {b.Count}, Count removed: {removed}");
        return new DenseBitSet(words, a._base, a.Count - removed);
    }
    // Facets are counted here, a bucket at a time. The bits of each byte come from a table lookup per half byte, 32 bytes
    // at once, added up as bytes and widened before they can overflow.
    static int andCount(ReadOnlySpan<ulong> a, ReadOnlySpan<ulong> b) {
        var i = 0;
        long count = 0;
        if (Avx2.IsSupported && a.Length >= 16) {
            ref var ra = ref MemoryMarshal.GetReference(a);
            ref var rb = ref MemoryMarshal.GetReference(b);
            var bitsOf = Vector256.Create((byte)0, 1, 1, 2, 1, 2, 2, 3, 1, 2, 2, 3, 2, 3, 3, 4, 0, 1, 1, 2, 1, 2, 2, 3, 1, 2, 2, 3, 2, 3, 3, 4);
            var low = Vector256.Create((byte)0x0F);
            var total = Vector256<ulong>.Zero;
            var last = a.Length - 4;
            while (i <= last) {
                var bytes = Vector256<byte>.Zero;
                for (var stop = Math.Min(last, i + 30 * 4); i <= stop; i += 4) {
                    var v = (Vector256.LoadUnsafe(ref ra, (nuint)i) & Vector256.LoadUnsafe(ref rb, (nuint)i)).AsByte();
                    bytes += Avx2.Shuffle(bitsOf, v & low);
                    bytes += Avx2.Shuffle(bitsOf, Vector256.ShiftRightLogical(v.AsUInt16(), 4).AsByte() & low);
                }
                total += Avx2.SumAbsoluteDifferences(bytes, Vector256<byte>.Zero).AsUInt64();
            }
            count = (long)Vector256.Sum(total);
        }
        for (; i < a.Length; i++) count += BitOperations.PopCount(a[i] & b[i]);
        return (int)count;
    }
    /// <summary>Find the overlapping window of two bit sets, returning the word indices and count of words in the overlap.</summary>
    static void overlap(DenseBitSet a, DenseBitSet b, out int wa, out int wb, out int n) {
        var from = Math.Max(a._base, b._base);
        var to = Math.Min(a._base + (a._words.Length << 6), b._base + (b._words.Length << 6));
        wa = (from - a._base) >> 6;
        wb = (from - b._base) >> 6;
        n = to > from ? (to - from) >> 6 : 0;
    }
}
