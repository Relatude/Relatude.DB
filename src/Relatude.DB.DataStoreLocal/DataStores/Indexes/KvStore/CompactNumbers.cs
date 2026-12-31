using Relatude.DB.DataStores.Sets;
using System.Numerics;

namespace Relatude.DB.DataStores.Indexes.KvStore;

/// <summary>
/// A number from 1 for some of the ids, where few of all the ids there are have one: a bit for every id, and two bytes for
/// each that has a number, in the order of the ids. 0 is no number.
/// </summary>
internal sealed class CompactNumbers {
    ulong[] _has;
    int[] _before; // how many ids have a number before each word of _has
    ushort[] _numbers;
    int _count; // an id that lost its number is still one of them, with 0

    /// <summary>Whether so few have a number that it takes less than two bytes for every id.</summary>
    public static bool WorthIt(int count, int highestId) => count * 4L < highestId;
    public CompactNumbers(List<(int Id, ushort Number)> numbers, int highestId) {
        _has = new ulong[(highestId >> 6) + 1];
        foreach (var (id, _) in numbers) _has[id >> 6] |= 1UL << id;
        _before = new int[_has.Length];
        for (var w = 0; w < _has.Length; w++) {
            _before[w] = _count;
            _count += BitOperations.PopCount(_has[w]);
        }
        _numbers = new ushort[_count];
        foreach (var (id, number) in numbers) _numbers[placeOf(id)] = number;
    }
    public long ByteSize => _has.Length * 12L + _numbers.Length * 2L;

    // the place of its number, or where that would be
    int placeOf(int id) => _before[id >> 6] + BitOperations.PopCount(_has[id >> 6] & (1UL << id) - 1);
    bool has(int id) => (uint)(id >> 6) < (uint)_has.Length && (_has[id >> 6] & 1UL << id) != 0;

    public int Get(int id) => has(id) ? _numbers[placeOf(id)] : 0;
    public void Remove(int id) {
        if (has(id)) _numbers[placeOf(id)] = 0;
    }
    /// <summary>False when it is no longer few that have a number, or the id is far from the others.</summary>
    public bool TrySet(int id, ushort number) {
        if (!has(id)) {
            var word = id >> 6;
            if (_count > _has.Length * 32 || word > _has.Length * 2 + 1000) return false;
            if (word >= _has.Length) {
                var length = _has.Length;
                Array.Resize(ref _has, word + 1 + word / 8);
                Array.Resize(ref _before, _has.Length);
                _before.AsSpan(length).Fill(_count);
            }
            if (_count == _numbers.Length) Array.Resize(ref _numbers, _count + 16 + _count / 8);
            var place = placeOf(id);
            Array.Copy(_numbers, place, _numbers, place + 1, _count - place);
            _has[word] |= 1UL << id;
            foreach (ref var before in _before.AsSpan(word + 1)) before++;
            _count++;
        }
        _numbers[placeOf(id)] = number;
        return true;
    }
    /// <summary>Adds up how many of the ids have each number, those with none at 0. What the ids do not share with these is passed over 64 at a time.</summary>
    public void Count(IdSet ids, int[] counts) {
        if (ids.LookupBits is not { } bits) {
            foreach (var id in ids.Enumerate()) counts[Get(id)]++;
            return;
        }
        var words = bits.Words;
        var numbers = _numbers;
        var first = bits.Base >> 6;
        var end = Math.Min(_has.Length, first + words.Length);
        var found = 0;
        for (var w = first; w < end; w++) {
            var has = _has[w];
            for (var both = has & words[w - first]; both != 0; both &= both - 1) {
                var below = (both & 0 - both) - 1;
                counts[numbers[_before[w] + BitOperations.PopCount(has & below)]]++;
                found++;
            }
        }
        counts[0] += ids.Count - found;
    }
    /// <summary>The ids that have a number that is taken.</summary>
    public DenseBitSet Where(bool[] takes) {
        var words = new ulong[_has.Length];
        for (var w = 0; w < words.Length; w++) {
            var place = _before[w];
            for (var left = _has[w]; left != 0; left &= left - 1) if (takes[_numbers[place++]]) words[w] |= left & 0 - left;
        }
        return DenseBitSet.FromWords(words, 0);
    }
}
