using Relatude.DB.DataStores.Sets;
using System.Runtime.CompilerServices;

namespace Relatude.DB.DataStores.Indexes.KvStore;

/// <summary>
/// The values of a persisted index by node id, in memory: what a pass over a result set (ranges to count, a page in
/// order, a sum) reads instead of a tree probe per id. With up to 65 535 different values an id takes two bytes, the
/// number of its value, and the pass counts numbers and looks at each value once; with more it holds the values
/// themselves. Written through by the index under the store's write lock, so readers see it as they see the index.
/// </summary>
internal sealed class ValueColumn<T> where T : notnull {
    const int _maxNumbered = ushort.MaxValue;
    const int _bytesPerNumbered = 60; // a value, its entry in the dictionary and its sort keys
    ushort[]? _numbers; // by id: 0 is no value, else the position in _values plus one
    CompactNumbers? _few; // in its place where few of the ids have a value
    T[] _values = [];
    int _valueCount;
    Dictionary<T, ushort>? _numberOf;
    ValueByIdMap<T>? _plain;
    long[]? _ascending, _descending; // the sort key of each number, made when asked for

    static bool numbered(int distinctValues) => distinctValues < _maxNumbered * 3 / 4; // with room for new values

    /// <summary>About what it takes for an index of this shape; -1 when a column is no use: text of too many different values.</summary>
    public static long EstimateBytes(int idCount, int distinctValues) {
        if (numbered(distinctValues)) return idCount * 2L + distinctValues * (long)_bytesPerNumbered;
        return RuntimeHelpers.IsReferenceOrContainsReferences<T>() ? -1 : idCount * (Unsafe.SizeOf<T>() + 1L);
    }
    /// <summary>Null when the ids are too far apart.</summary>
    public static ValueColumn<T>? Load(IEnumerable<KeyValuePair<int, T>> entries, int idCount, int distinctValues) {
        var column = new ValueColumn<T>();
        if (!numbered(distinctValues)) {
            column._plain = new(idCount);
            foreach (var (id, value) in entries) if (!column.TrySet(id, value)) return null;
            return column;
        }
        column._numberOf = new(distinctValues);
        column._values = new T[Math.Max(16, distinctValues)];
        var numbers = new List<(int Id, ushort Number)>(idCount); // first, as the highest id says what to hold them in
        var highest = 0;
        foreach (var (id, value) in entries) {
            if (id < 0 || !column.tryNumber(value, out var number)) return null;
            numbers.Add((id, number));
            if (id > highest) highest = id;
        }
        if (highest > numbers.Count * 32L + 100_000) return null;
        if (CompactNumbers.WorthIt(numbers.Count, highest)) {
            column._few = new(numbers, highest);
        } else {
            column._numbers = new ushort[highest + 1];
            foreach (var (id, number) in numbers) column._numbers[id] = number;
        }
        return column;
    }
    public long ByteSize => _plain != null ? _plain.Count * (Unsafe.SizeOf<T>() + 1L) : (_few?.ByteSize ?? _numbers!.Length * 2L) + _valueCount * (long)_bytesPerNumbered;

    /// <summary>False when the column cannot hold it and has to be made anew.</summary>
    public bool TrySet(int id, T value) {
        if (_plain != null) {
            _plain.Set(id, value);
            return _plain.IsDense;
        }
        if (id < 0 || !tryNumber(value, out var number)) return false;
        if (_few != null) return _few.TrySet(id, number);
        if (id >= _numbers!.Length) {
            if (id > _numbers.Length * 32L + 100_000) return false; // far apart
            Array.Resize(ref _numbers, Math.Max(id + 1, _numbers.Length + _numbers.Length / 4));
        }
        _numbers[id] = number;
        return true;
    }
    bool tryNumber(T value, out ushort number) {
        if (_numberOf!.TryGetValue(value, out number)) return true;
        if (_valueCount == _maxNumbered) return false;
        if (_valueCount == _values.Length) Array.Resize(ref _values, Math.Min(_maxNumbered, _values.Length * 2));
        _values[_valueCount++] = value;
        number = (ushort)_valueCount;
        _numberOf.Add(value, number);
        _ascending = _descending = null;
        return true;
    }
    public void Remove(int id) {
        if (_plain != null) _plain.Remove(id);
        else if (_few != null) _few.Remove(id);
        else if ((uint)id < (uint)_numbers!.Length) _numbers[id] = 0;
    }
    int numberOf(int id) => _few != null ? _few.Get(id) : (uint)id < (uint)_numbers!.Length ? _numbers[id] : 0;
    public bool TryGetValue(int id, out T value) {
        if (_plain != null) return _plain.TryGetValue(id, out value);
        if (numberOf(id) is var number and not 0) {
            value = _values[number - 1];
            return true;
        }
        value = default!;
        return false;
    }

    // how many of the ids have each number, those with none at 0
    int[] countNumbers(IdSet ids) {
        var counts = new int[_valueCount + 1];
        if (_few != null) {
            _few.Count(ids, counts);
            return counts;
        }
        var numbers = _numbers!;
        var chunks = new IdSet.Chunks(ids, stackalloc int[256]);
        while (chunks.Next(out var chunk)) {
            foreach (var id in chunk) counts[(uint)id < (uint)numbers.Length ? numbers[id] : 0]++;
        }
        return counts;
    }
    /// <summary>The values the ids have, each with how many of the ids have it; false for a column that holds its values plainly.</summary>
    public bool TryCountValues(IdSet ids, out List<(T Value, int Count)> counted, out int missing) {
        counted = [];
        missing = 0;
        if (_plain != null) return false;
        var counts = countNumbers(ids);
        missing = counts[0];
        for (var i = 1; i < counts.Length; i++) if (counts[i] > 0) counted.Add((_values[i - 1], counts[i]));
        return true;
    }
    /// <summary>Whether it takes little memory, as few of the nodes have a value.</summary>
    public bool IsCompact => _few != null;
    /// <summary>How many of the ids have each of the values, for a compact column.</summary>
    public int[] CountEach(IdSet ids, T[] values) {
        var counts = countNumbers(ids);
        return Array.ConvertAll(values, v => _numberOf!.TryGetValue(v, out var number) ? counts[number] : 0);
    }

    /// <summary>What each of the ids has: a value that many have is there once, when the column numbers its values.</summary>
    public IndexedValues ValuesOf(int[] ids) {
        var of = new int[ids.Length];
        if (_plain == null) {
            for (var i = 0; i < ids.Length; i++) of[i] = numberOf(ids[i]) - 1;
            return new(of, _values.AsSpan(0, _valueCount).ToArray());
        }
        var values = new T[ids.Length];
        for (var i = 0; i < ids.Length; i++) of[i] = _plain!.TryGetValue(ids[i], out values[i]) ? i : -1;
        return new(of, values);
    }

    /// <summary>The ids whose value passes the test; null for a column that holds its values plainly.</summary>
    public DenseBitSet? CollectWhere(Func<T, bool> test) {
        if (_few != null) {
            var taken = new bool[_valueCount + 1];
            for (var i = 0; i < _valueCount; i++) taken[i + 1] = test(_values[i]);
            return _few.Where(taken);
        }
        if (_numbers is not { } numbers) return null;
        var takes = new byte[_valueCount + 1];
        for (var i = 0; i < _valueCount; i++) takes[i + 1] = test(_values[i]) ? (byte)1 : (byte)0;
        var words = new ulong[(numbers.Length + 63) >> 6];
        for (var w = 0; w < words.Length; w++) {
            var part = numbers.AsSpan(w << 6, Math.Min(64, numbers.Length - (w << 6)));
            var word = 0UL;
            for (var i = 0; i < part.Length; i++) word |= (ulong)takes[part[i]] << i;
            words[w] = word;
        }
        return DenseBitSet.FromWords(words, 0);
    }

    /// <summary>What orders ids by their values here; null when the values cannot be told by a number each.</summary>
    public SortKeys? GetSortKeys(IComparer<T> comparer, long stateId, bool descending) {
        if (_plain != null) return PlainSortKeys<T>.Of(_plain, stateId, descending);
        var keys = descending ? _descending : _ascending;
        if (keys == null) {
            keys = keysOfNumbers(comparer, descending);
            if (descending) _descending = keys;
            else _ascending = keys;
        }
        return new NumberedSortKeys(_numbers, _few, keys) { StateId = stateId, Descending = descending };
    }
    long[] keysOfNumbers(IComparer<T> comparer, bool descending) {
        var values = _values.AsSpan(0, _valueCount).ToArray();
        var at = new int[_valueCount];
        for (var i = 0; i < at.Length; i++) at[i] = i;
        Array.Sort(values, at, comparer);
        var keys = new long[_valueCount + 1];
        keys[0] = long.MaxValue;
        long rank = 0;
        for (var i = 0; i < at.Length; i++) {
            if (i > 0 && comparer.Compare(values[i - 1], values[i]) != 0) rank++; // values that compare equal share a rank
            keys[at[i] + 1] = descending ? -rank : rank;
        }
        return keys;
    }
    sealed class NumberedSortKeys(ushort[]? numbers, CompactNumbers? few, long[] keyOfNumber) : SortKeys {
        public override void Fill(ReadOnlySpan<int> ids, Span<long> keys) {
            var keyOf = keyOfNumber;
            if (few != null) {
                for (var i = 0; i < ids.Length; i++) keys[i] = keyOf[few.Get(ids[i])];
                return;
            }
            var all = numbers!;
            for (var i = 0; i < ids.Length; i++) {
                var id = ids[i];
                keys[i] = keyOf[(uint)id < (uint)all.Length ? all[id] : 0];
            }
        }
    }
}

/// <summary>A persisted index that can hold its values as a <see cref="ValueColumn{T}"/>.</summary>
internal interface IColumnIndex<T> where T : notnull {
    /// <summary>The column, made now if that pays for reading the values of this many ids; null when it does not, or there is no room for one.</summary>
    ValueColumn<T>? ColumnFor(int idCount);
}
