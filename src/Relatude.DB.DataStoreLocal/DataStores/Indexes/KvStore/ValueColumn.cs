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
        if (numbered(distinctValues)) {
            column._numbers = new ushort[idCount + 1];
            column._numberOf = new(distinctValues);
            column._values = new T[Math.Max(16, distinctValues)];
        } else {
            column._plain = new(idCount);
        }
        foreach (var (id, value) in entries) if (!column.TrySet(id, value)) return null;
        return column;
    }
    public long ByteSize => _numbers != null ? _numbers.Length * 2L + _valueCount * (long)_bytesPerNumbered : _plain!.Count * (Unsafe.SizeOf<T>() + 1L);

    /// <summary>False when the column cannot hold it and has to be made anew.</summary>
    public bool TrySet(int id, T value) {
        if (_plain != null) {
            _plain.Set(id, value);
            return _plain.IsDense;
        }
        if (id < 0) return false;
        if (!_numberOf!.TryGetValue(value, out var number)) {
            if (_valueCount == _maxNumbered) return false;
            if (_valueCount == _values.Length) Array.Resize(ref _values, Math.Min(_maxNumbered, _values.Length * 2));
            _values[_valueCount++] = value;
            number = (ushort)_valueCount;
            _numberOf.Add(value, number);
            _ascending = _descending = null;
        }
        if (id >= _numbers!.Length) {
            if (id > _numbers.Length * 32L + 100_000) return false; // far apart
            Array.Resize(ref _numbers, Math.Max(id + 1, _numbers.Length + _numbers.Length / 4));
        }
        _numbers[id] = number;
        return true;
    }
    public void Remove(int id) {
        if (_plain != null) _plain.Remove(id);
        else if ((uint)id < (uint)_numbers!.Length) _numbers[id] = 0;
    }
    public bool TryGetValue(int id, out T value) {
        if (_plain != null) return _plain.TryGetValue(id, out value);
        var numbers = _numbers!;
        if ((uint)id < (uint)numbers.Length && numbers[id] is var number and not 0) {
            value = _values[number - 1];
            return true;
        }
        value = default!;
        return false;
    }

    /// <summary>The values the ids have, each with how many of the ids have it; false for a column that holds its values plainly.</summary>
    public bool TryCountValues(IdSet ids, out List<(T Value, int Count)> counted, out int missing) {
        counted = [];
        missing = 0;
        if (_numbers is not { } numbers) return false;
        var counts = new int[_valueCount + 1];
        var chunks = new IdSet.Chunks(ids, stackalloc int[256]);
        while (chunks.Next(out var chunk)) {
            foreach (var id in chunk) counts[(uint)id < (uint)numbers.Length ? numbers[id] : 0]++;
        }
        missing = counts[0];
        for (var i = 1; i < counts.Length; i++) if (counts[i] > 0) counted.Add((_values[i - 1], counts[i]));
        return true;
    }

    /// <summary>The ids whose value passes the test; null for a column that holds its values plainly.</summary>
    public DenseBitSet? CollectWhere(Func<T, bool> test) {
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
        return new NumberedSortKeys(_numbers!, keys) { StateId = stateId, Descending = descending };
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
    sealed class NumberedSortKeys(ushort[] numbers, long[] keyOfNumber) : SortKeys {
        public override void Fill(ReadOnlySpan<int> ids, Span<long> keys) {
            var all = numbers;
            var keyOf = keyOfNumber;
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
