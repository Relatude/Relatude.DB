using System.Collections.Immutable;
using Relatude.DB.DataStores.Sets;
namespace Relatude.DB.DataStores.Relations;
public class RelatedList {
    // fixed order list with fast lookup and fast conversion to IdSet with StateId
    // also focus on using less memory
    static int maxBeforeHash = 100; // using hash for fewer items does not really make faster but use less mem
    readonly List<int> _list; // to facilitate fixed order
    HashSet<int>? _set; // to facilitate fast lookup
    DenseBitSet? _bits; // the same for many ids that are close to each other, in a fraction of the memory
    const int _minBeforeBits = 10_000;
    int _nextBitsCheck = _minBeforeBits;
    IdSet? _idSet; // to facilitate fast conversion to IdSet
    public RelatedList(int id) {
        _list = [id];
    }
    public RelatedList() {
        _list = [];
    }
    public bool Contains(int key) => _bits != null ? _bits.Contains(key) : _set == null ? _list.Contains(key) : _set.Contains(key);
    public int Count => _list.Count; 
    public bool Remove(int key) {
        if (!Contains(key)) throw new ItemNotInRelationException();
        _list.Remove(key);
        _set?.Remove(key);
        _bits?.Remove(key);
        if (_idSet != null) _idSet = null;
        return true;
    }
    public void Add(int key) {
        if (Contains(key)) throw new ItemAlreadyInRelationException();
        _list.Add(key);
        if (_bits != null) {
            if (_bits.WorthGrowingTo(key)) {
                _bits.Add(key);
            } else { // far from the others: back to a hash set until they fill in
                _bits = null;
                _set = new(_list);
                _nextBitsCheck = _list.Count * 2;
            }
        } else if (_set == null) {
            if (_list.Count > maxBeforeHash) _set = new(_list);
        } else {
            _set.Add(key);
            if (_list.Count >= _nextBitsCheck) tryBits();
        }
        if (_idSet != null) _idSet = null;
    }
    void tryBits() {
        int min = int.MaxValue, max = int.MinValue;
        foreach (var id in _list) {
            if (id < min) min = id;
            if (id > max) max = id;
        }
        if (DenseBitSet.WorthIt(_list.Count, min, max)) {
            _bits = DenseBitSet.From(_list, min, max);
            _set = null;
        } else {
            _nextBitsCheck = _list.Count * 2;
        }
    }
    public int IndexOf(int key) => _list.IndexOf(key);
    public void MoveTo(int key, int toIndex) {
        var fromIndex = _list.IndexOf(key);
        if (fromIndex < 0) throw new ItemNotInRelationException();
        if (toIndex < 0) toIndex = 0;
        if (toIndex > _list.Count - 1) toIndex = _list.Count - 1;
        if (fromIndex == toIndex) return;
        _list.RemoveAt(fromIndex);
        _list.Insert(toIndex, key);
        // membership is unchanged so _set stays valid, but order changed so the cached IdSet must go
        if (_idSet != null) _idSet = null;
    }
    public IEnumerator<int> GetEnumerator() {
        return _list.GetEnumerator();
    }
    public IdSet ToIdSet() {
        // parallel facet evaluation can race the memoization; publish a single winner so the
        // set identity (StateId) stays stable for the aggregate count caches
        var set = _idSet;
        if (set == null) {
            set = new(_list, SetRegister.NewStateId());
            set = Interlocked.CompareExchange(ref _idSet, set, null) ?? set;
        }
        return set;
    }
}
