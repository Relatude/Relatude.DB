using Relatude.DB.Datamodels;
using Relatude.DB.Datamodels.Properties;
using Relatude.DB.DataStores;
using Relatude.DB.DataStores.Definitions;
using Relatude.DB.DataStores.Sets;
using Relatude.DB.Serialization;
using System.Text;
namespace Relatude.DB.Query.Data;

internal partial class NodeCollectionData : IStoreNodeDataCollection, IFacetSource {

    IdSet _set;
    // the orders asked for and not made yet, the first asked for first: a page of them needs no sort of the whole set
    List<(string Name, bool Descending, SortKeys Keys)>? _orders;
    IdSet _ids {
        get {
            if (_orders != null) applyOrders();
            return _set;
        }
        set {
            _set = value;
            _orders = null;
        }
    }
    DataStoreLocal _db;
    Definition _def;
    NodeType _nodeType;
    INodeDataExternal[]? _nodes;
    Metrics _metrics;
    QueryContext _ctx;
    bool _ordered; // an OrderBy gave the ids their order: what narrows the collection keeps it

    public DataType DataType => DataType.IStoreNodeDataCollection;
    public NodeCollectionData(DataStoreLocal db, QueryContext ctx, Metrics metrics, IdSet ids, NodeType nodeType, List<IncludeBranch>? includeBranch, int? totalCount = null, int pageIndexUsed = 0, int? pageSizeUsed = null) {
        _db = db;
        _ctx = ctx;
        _metrics = metrics;
        _def = db._definition;
        _set = ids;
        _includeBranches = includeBranch;
        _nodeType = nodeType;
        TotalCount = totalCount == null ? ids.Count : totalCount.Value;
        PageIndexUsed = pageIndexUsed;
        PageSizeUsed = pageSizeUsed;
    }
    public int Count => _set.Count;
    internal IdSet Ids => _ids;
    public IEnumerable<object> Values {
        get {
            var allpropertyIdsByName = _def.Datamodel.NodeTypes[_nodeType.Id].AllPropertyIdsByName;
            foreach (var node in NodeValues) {
                yield return new NodeObjectData(_db, node, _def, allpropertyIdsByName, _ctx);
            }
        }
    }

    public IEnumerable<INodeDataExternal> NodeValues {
        get {
            if (_nodes == null) _nodes = IncludeUtil.GetNodesWithIncludes(_metrics, _ids, _db, _includeBranches, _ctx);
            return _nodes;
        }
    }
    public IEnumerable<int> NodeIds {
        get {
            return _ids.Enumerate();
        }
    }
    public IEnumerable<Guid> NodeGuids {
        get {
            foreach (var id in _ids.Enumerate()) {
                yield return _db._guids.GetGuid(id);
            }
        }
    }
    public int TotalCount { get; }
    public int PageIndexUsed { get; }
    public int? PageSizeUsed { get; }
    public double DurationMs { get; set; }
    public object Evaluate(IVariables vars) {
        throw new NotImplementedException();
    }
    public ICollectionData Filter(bool[] mask) {
        ICollection<int> ids = _ordered ? new List<int>() : new HashSet<int>(); // an IdSet may make a HashSet an ascending bit set
        var i = 0;
        foreach (var id in _ids.Enumerate()) {
            if (mask[i++]) ids.Add(id);
        }
        var newIds = IdSet.UncachableSet(ids); // It is not possible to cache the result of a filter
        return new NodeCollectionData(_db, _ctx, _metrics, newIds, _nodeType, _includeBranches, newIds.Count) { _ordered = _ordered };
    }
    // What is left of this collection, in the order an OrderBy gave it: an intersection does not keep that order,
    // a difference keeps the order of the set it is taken from, so a ∩ b is taken as a - (a - b).
    NodeCollectionData narrowedTo(IdSet ids) {
        if (_ordered && !ReferenceEquals(ids, _ids)) ids = _def.Sets.Difference(_ids, _def.Sets.Difference(_ids, ids));
        return new NodeCollectionData(_db, _ctx, _metrics, ids, _nodeType, _includeBranches) { _ordered = _ordered };
    }
    public ObjectData ToObjectCollection() {
        throw new NotImplementedException();
    }
    public ICollectionData Page(int pageIndex, int pageSize) {
        var newIds = firstInOrder(pageIndex, pageSize) ?? _def.Sets.Page(_ids, pageIndex, pageSize);
        return new NodeCollectionData(_db, _ctx, _metrics, newIds, _nodeType, _includeBranches, TotalCount, pageIndex, pageSize) { _ordered = _ordered };
    }
    public ICollectionData Skip(int skip) {
        var newIds = _def.Sets.Skip(_ids, skip);
        return new NodeCollectionData(_db, _ctx, _metrics, newIds, _nodeType, _includeBranches, TotalCount, 0, null) { _ordered = _ordered };
    }
    public ICollectionData Take(int take) {
        var newIds = firstInOrder(0, take) ?? _def.Sets.Take(_ids, take);
        return new NodeCollectionData(_db, _ctx, _metrics, newIds, _nodeType, _includeBranches, TotalCount, 0, take) { _ordered = _ordered };
    }
    public void BuildTypeScriptTypeInfo(StringBuilder sb) {
        throw new NotImplementedException();
    }
    public PropertyType GetPropertyType(string name) {
        throw new NotImplementedException();
    }
    public bool TryOrderByIndexes(string propertyName, bool descending) {
        // not a property by that name (an id member, a dotted path): the row evaluation answers or explains
        if (!_def.NodeTypes[_nodeType.Id].AllPropertiesByName.TryGetValue(propertyName, out var prop)) return false;
        if (prop is not IValueProperty valueProperty) return false;
        if (_nodes == null && _set.Count >= _minIdsToPick && prop is ISortKeyProperty sortable && sortable.GetSortKeys(_set.Count, descending, _ctx) is { } keys) {
            (_orders ??= []).Add((propertyName, descending, keys));
            _ordered = true;
            return true;
        }
        if (!valueProperty.TryReorder(_ids, descending, _ctx, out var sorted)) return false;
        if (_nodes != null) { // permute already materialized nodes to match the new order, same as ReOrder
            var oldPosById = new Dictionary<int, int>(_nodes.Length);
            var i = 0;
            foreach (var id in _ids.Enumerate()) oldPosById.Add(id, i++);
            var newNodeDatas = new INodeDataExternal[_nodes.Length];
            i = 0;
            foreach (var id in sorted.Enumerate()) newNodeDatas[i++] = _nodes[oldPosById[id]];
            _nodes = newNodeDatas;
        }
        _ids = sorted;
        _ordered = true;
        return true;
    }
    const int _minIdsToPick = 500;
    // a page of the orders asked for, null when there are none or it goes so deep that a sort is as good
    IdSet? firstInOrder(int pageIndex, int pageSize) {
        if (_orders == null || pageIndex < 0 || pageSize <= 0) return null;
        var end = (pageIndex + 1L) * pageSize;
        if (end * 8 > _set.Count) return null;
        var last = _orders.Count - 1; // the order asked for last is the main one, and those before it order what it finds equal
        var keys = new SortKeys[last + 1];
        for (var i = 0; i <= last; i++) keys[i] = _orders[last - i].Keys;
        return _def.Sets.PageInOrder(_set, keys, pageIndex, pageSize);
    }
    void applyOrders() {
        var orders = _orders!;
        _orders = null;
        foreach (var (name, descending, _) in orders) {
            var property = (IValueProperty)_def.NodeTypes[_nodeType.Id].AllPropertiesByName[name];
            if (!property.TryReorder(_set, descending, _ctx, out var sorted)) throw new Exception("The nodes cannot be ordered by " + name + ". ");
            _set = sorted;
        }
    }
    public bool TrySumByIndex(string propertyName, [System.Diagnostics.CodeAnalysis.MaybeNullWhen(false)] out object sum) {
        sum = null;
        if (!_def.NodeTypes[_nodeType.Id].AllPropertiesByName.TryGetValue(propertyName, out var prop)) return false;
        return prop is IValueProperty valueProperty && valueProperty.TrySum(_ids, _ctx, out sum);
    }
    public ICollectionData ReOrder(IEnumerable<int> newPos) {
        //newPos = newPos.ToArray();
        var oldOrder = _ids.ToArray();
        var newIds = new int[_ids.Count];
        var i = 0;
        foreach (var pos in newPos) newIds[i++] = oldOrder[pos];
        var orderedSet = new FixedOrderedSet(newIds, _ids.Count);
        _ids = IdSet.UncachableSet(orderedSet);
        _ordered = true;
        //if(_includeBranches!=null) foreach(var b in _includeBranches) b.Reset();
        if (_nodes != null) {
            var newNodeDatas = new INodeDataExternal[_nodes.Length];
            i = 0;
            foreach (var pos in newPos) newNodeDatas[i++] = _nodes[pos];
            _nodes = newNodeDatas;
        }

        return this;
    }
}

