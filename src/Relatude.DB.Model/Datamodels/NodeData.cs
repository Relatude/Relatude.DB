using Relatude.DB.Common;
using System.Diagnostics.CodeAnalysis;
using System.Net;
namespace Relatude.DB.Datamodels;

public static class INodeExt {
    public static INodeData GetInnerNode(this INodeData rootNode, NodePath path) {
        if (TryGetInnerNode(rootNode, path, out var node)) return node;
        throw new Exception($"Inner node not found for path {path.NodeKey} and root node {rootNode.Id}. ");
    }
    public static INodeDataExternal GetInnerNode(this INodeDataExternal rootNode, NodePath path) {
        if (TryGetInnerNode(rootNode, path, out var node)) return node;
        throw new Exception($"Inner node not found for path {path.NodeKey} and root node {rootNode.Id}. ");
    }
    public static bool TryGetInnerNode(this INodeData rootNode, NodePath path, [MaybeNullWhen(false)] out INodeData node) {
        node = rootNode;
        foreach (var inProp in path.Path) {
            if (!node.TryGetValue(inProp.ParentPropertyId, out var v)) return false;
            if (v is not IInnerNodeDataMap inv) return false;
            if (!inv.TryGetById(inProp.InnerNodeId, out var innerNode)) return false;
            node = innerNode;
        }
        return true;
    }
    public static bool TryGetInnerNode(this INodeDataExternal rootNode, NodePath path, [MaybeNullWhen(false)] out INodeDataExternal node) {
        node = rootNode;
        foreach (var inProp in path.Path) {
            if (!node.TryGetValue(inProp.ParentPropertyId, out var v)) return false;
            if (v is not IInnerNodeDataMap inv) return false;
            if (!inv.TryGetById(inProp.InnerNodeId, out var innerNode)) return false;
            node = innerNode;
        }
        return true;
    }
}
public enum NodeDataStorageVersions {
    Legacy0 = 0,
    Legacy1 = 1,
    NodeData = 2,
    RevisionContainer = 100,
}
internal class NA : Exception {
    public NA() : base("Access to property is not relevant in this context. Internal error. ") { }
}
public interface INodeDataInternal : INodeData {
    INodeDataInternal CopyInternal();
}
public interface INodeDataExternal : INodeData {
    int RevisionKey { get; }
    RevisionType RevisionType { get; }
    INodeDataExternal CopyExternal();
}
public interface INodeData {
    Guid Id { get; set; }
    int __Id { get; set; }
    NodeKey IdKey => new(Id, __Id);
    Guid NodeType { get; }
    IInnerNodeMeta? Meta { get; }
    DateTime ChangedUtc { get; }
    DateTime CreatedUtc { get; set; }
    IEnumerable<PropertyEntry<object>> Values { get; }
    bool ReadOnly { get; }
    IRelations Relations { get; }
    int ValueCount { get; }
    void Add(Guid propertyId, object value);
    void AddOrUpdate(Guid propertyId, object value);
    void RemoveIfPresent(Guid propertyId);
    bool Contains(Guid propertyId);
    void EnsureReadOnly();
    bool TryGetValue(Guid propertyId, [MaybeNullWhen(false)] out object value);
    string? Address { get; set; }
    bool AutoAddress { get; set; }
    /// <summary>
    /// For a mirror, the node and the embedded property of it whose content the mirror shows; null for any other node.
    /// A mirror is an inner node: a reader is handed that content in its place, under the mirror's id, with this still set.
    /// </summary>
    PropertyPath? MirrorOf => null;
    /// <summary>The values, when the node holds them in the fields of a class generated for its node type.</summary>
    TypedValues? TypedValues => null;
}
public abstract class NodeDataAbstract : INodeData {  // permanently readonly once set to readonly, to ensure cached objects are immutable, Relations are alyways empty and can never be set
    readonly static EmptyRelations emptyRelations = new(); // Relations are alyways empty and can never be set
    bool _readOnly;
    int _id;
    Guid _guid;
    NodeValues _values;
    public NodeDataAbstract(Guid guid, int id, Guid nodeType,
        DateTime createdUtc, DateTime changedUtc,
        Properties<object> values, IInnerNodeMeta? meta)
        : this(guid, id, nodeType, createdUtc, changedUtc, new GenericValues(values), meta) {
    }
    public NodeDataAbstract(Guid guid, int id, Guid nodeType,
        DateTime createdUtc, DateTime changedUtc,
        NodeValues values, IInnerNodeMeta? meta) {
        _guid = guid;
        _id = id;
        NodeType = nodeType;
        CreatedUtc = createdUtc;
        ChangedUtc = changedUtc;
        _values = values;
        if (meta != null) {
            if (meta == IInnerNodeMeta.Empty) {
                Meta = null; // avoid storing empty meta, as it is the most common case and saves some memory
            } else {
                Meta = meta;
            }
        }
    }
    public int __Id {
        get => _id;
        set {
            if (_id != 0) throw new Exception("ID can only be initialized once. ");
            _id = value;
        }
    }
    public Guid Id {
        get => _guid;
        set {
            if (_guid != Guid.Empty) throw new Exception("ID can only be initialized once. ");
            _guid = value;
        }
    }
    public Guid NodeType { get; }
    public virtual IInnerNodeMeta? Meta { get; private set; }
    public DateTime CreatedUtc { get; set; }
    public DateTime ChangedUtc { get; private set; }
    /// <summary>When the node's values last changed: the database stamps it as it writes them, before the node is read-only.</summary>
    public void SetChangedUtc(DateTime changedUtc) {
        if (_readOnly) throw new Exception("Node data is readonly. ");
        ChangedUtc = changedUtc;
    }
    /// <summary>Who wrote the node's values and who made it: stamped with the change time, see <see cref="IInnerNodeMeta.ChangeWriter"/>.</summary>
    public void SetWriter(Guid changedBy, Guid createdBy) {
        if (_readOnly) throw new Exception("Node data is readonly. ");
        Meta = IInnerNodeMeta.ChangeWriter(Meta, changedBy, createdBy);
    }
    public IEnumerable<PropertyEntry<object>> Values => _values.Items;
    public int ValueCount => _values.Count;
    public bool ReadOnly => _readOnly;
    public void Add(Guid propertyId, object value) {
        if (_readOnly) throw new Exception("Node data is readonly. ");
        _values.Add(propertyId, value);
    }
    public void AddOrUpdate(Guid propertyId, object value) {
        if (_readOnly) throw new Exception("Node data is readonly. ");
        _values.Set(propertyId, value);
    }
    public void RemoveIfPresent(Guid propertyId) {
        if (_readOnly) throw new Exception("Node data is readonly. ");
        _values.Remove(propertyId);
    }
    public bool TryGetValue(Guid propertyId, [MaybeNullWhen(false)] out object value) => _values.TryGet(propertyId, out value);
    public bool Contains(Guid propertyId) => _values.Contains(propertyId);
    public void EnsureReadOnly() {
        if (_readOnly) return;
        _readOnly = true;
        // embedded maps are the only mutable values reachable from a read-only node,
        // they must be frozen too as the node is shared with the cache and queued WAL writes:
        _values.Freeze();
    }
    public IRelations Relations => emptyRelations;
    protected NodeValues CopyValues() => _values.Copy();
    /// <summary>The values in new ones that share the embedded lists: for a copy of a read-only node that is only read.</summary>
    protected NodeValues ShareValues() => _values.CopyShallow();
    public TypedValues? TypedValues => _values as TypedValues;
    /// <summary>Moves the values, and those of embedded nodes, into the typed values of the node's type. For a node written, before it is shared: a read-only node is left as it is.</summary>
    public void UseTypedValues(Datamodel datamodel) {
        if (_readOnly) return;
        var factories = datamodel.ValueFactories;
        if (factories == null || !factories.TryGetValue(NodeType, out var factory)) return;
        if (_values is not TypedValues typed || !ReferenceEquals(typed.Shape, factory.Shape)) {
            typed = factory.Create();
            typed.KeepReads();
            foreach (var v in _values.Items) typed.Add(v.PropertyId, v.Value);
            _values = typed;
        }
        foreach (var slot in factory.Shape.Embedded) {
            if (typed.GetObject(slot) is IInnerNodeDataMap { IsReadOnly: false } map) foreach (var inner in map) inner.UseTypedValues(datamodel);
        }
    }
    public bool TryEstimateBytes(out int bytes) {
        bytes = _values is TypedValues typed ? 96 + typed.EstimateBytes() : 0;
        return bytes > 0;
    }
    public override string ToString() {
        return Id.ToString();
    }
    public string? Address {
        get => _values.TryGet(NodeConstants.SystemAddressPropertyId, out var v) ? (string?)v : null;
        set {
            if (value == null) _values.Remove(NodeConstants.SystemAddressPropertyId);
            else _values.Set(NodeConstants.SystemAddressPropertyId, value);
        }
    }
    public bool AutoAddress {
        get => _values.TryGet(NodeConstants.SystemAutoAddressPropertyId, out var v) && (bool)v;
        set {
            if (value) _values.Set(NodeConstants.SystemAutoAddressPropertyId, NodeValues.Boxed(true));
            else _values.Remove(NodeConstants.SystemAutoAddressPropertyId);
        }
    }
    /// <summary>
    /// A mirror's mark as it is stored (NodeConstants.SystemMirrorOfPropertyId): the id of the node whose content it
    /// shows, then the id of that node's embedded property. Null for a node that is no mirror, which typed values
    /// answer from a field: they hold the mark beside their fields.
    /// </summary>
    public Guid[]? MirrorMark => _values is TypedValues { HasValuesBeside: false } ? null
        : _values.TryGet(NodeConstants.SystemMirrorOfPropertyId, out var v) && v is Guid[] { Length: > 0 } mark ? mark : null;
    public PropertyPath? MirrorOf => MirrorMark is { Length: >= 2 } mark ? new PropertyPath(mark[0], mark[1]) : null;
}
public class NodeData : NodeDataAbstract, INodeDataInternal, INodeDataExternal {
    public int RevisionKey => 0;
    public RevisionType RevisionType => RevisionType.Published;
    public NodeData(Guid guid, int id, Guid nodeType,
        DateTime createdUtc, DateTime changedUtc,
        Properties<object> values, IInnerNodeMeta? meta) :
        base(guid, id, nodeType, createdUtc, changedUtc, values, meta) {
    }
    public NodeData(Guid guid, int id, Guid nodeType,
        DateTime createdUtc, DateTime changedUtc,
        NodeValues values, IInnerNodeMeta? meta) :
        base(guid, id, nodeType, createdUtc, changedUtc, values, meta) {
    }
    public NodeData CopyAndChangeNodeType(Guid nodeTypeId) {
        return new NodeData(Id, __Id, nodeTypeId, CreatedUtc, ChangedUtc, CopyValues(), Meta);
    }
    public NodeDataRevision CopyAndConvertToNodeDataRevision(IInnerNodeMeta? meta, Guid revisionGuid) {
        var rev = new NodeDataRevision(Id, __Id, NodeType, CreatedUtc, ChangedUtc, CopyValues(), meta, revisionGuid);
        return rev;
    }
    public INodeDataInternal CopyAndChangeMeta(IInnerNodeMeta? meta) {
        return new NodeData(Id, __Id, NodeType, CreatedUtc, ChangedUtc, CopyValues(), meta);
    }
    public INodeDataInternal CopyInternal() {
        return new NodeData(Id, __Id, NodeType, CreatedUtc, ChangedUtc, CopyValues(), Meta);
    }
    public NodeData Copy() {
        return new NodeData(Id, __Id, NodeType, CreatedUtc, ChangedUtc, CopyValues(), Meta);
    }
    /// <summary>A copy to hand a reader, sharing this node's embedded lists: of a read-only node, and made read-only before it is handed out.</summary>
    public NodeData CopySharing() => new(Id, __Id, NodeType, CreatedUtc, ChangedUtc, ShareValues(), Meta);
    /// <summary>The same under another id, as an inner node: what a mirror shows of the content it names.</summary>
    public NodeData CopySharingAs(Guid id) => new(id, 0, NodeType, CreatedUtc, ChangedUtc, ShareValues(), Meta);
    /// <summary>An inner node that is a mirror and nothing else: its id, the type of what it shows, and its mark.</summary>
    public static NodeData Mirror(Guid id, Guid nodeType, Guid[] mark) {
        var values = new Properties<object>(1);
        values.Add(NodeConstants.SystemMirrorOfPropertyId, mark);
        return new NodeData(id, 0, nodeType, DateTime.MinValue, DateTime.MinValue, values, null);
    }
    public INodeDataExternal CopyExternal() {
        return new NodeData(Id, __Id, NodeType, CreatedUtc, ChangedUtc, CopyValues(), Meta);
    }
}
public class NodeDataOnlyId : INodeDataExternal { // readonly node data with possibility to add relations for use in "include" queries
    public NodeDataOnlyId(Guid gid) => _gid = gid;
    public NodeDataOnlyId(int id) => _id = id;
    Guid _gid;
    public Guid Id {
        get => _gid;
        set {
            if (_gid != Guid.Empty) throw new Exception("ID can only be initialized once. ");
            _gid = value;
        }
    }
    int _id;
    public int __Id { get => _id; set => throw new NA(); }
    public int RevisionKey => throw new NA();
    public RevisionType RevisionType => throw new NA();
    public Guid NodeType => throw new NA();
    public IInnerNodeMeta? Meta => throw new NA();
    public DateTime CreatedUtc { get => throw new NA(); set => throw new NA(); }
    public DateTime ChangedUtc => throw new NA();
    public Guid CollectionId { get => throw new NA(); set => throw new NA(); }
    public Guid ReadAccess { get => throw new NA(); set => throw new NA(); }
    public Guid WriteAccess { get => throw new NA(); set => throw new NA(); }
    public IEnumerable<PropertyEntry<object>> Values => throw new NA();
    public NodeDataRevision CopyAsReturnAsNodeDataRevision(Guid revisionId, RevisionType revisionType, IInnerNodeMeta meta) => throw new NA();
    public int ValueCount => throw new NA();
    public bool ReadOnly => throw new NA();
    public bool IsDerived => throw new NA();
    public bool IsReadOnly => throw new NA();
    public IRelations Relations => throw new NA();
    public void Add(Guid propertyId, object value) => throw new NA();
    public void AddOrUpdate(Guid propertyId, object value) => throw new NA();
    public void RemoveIfPresent(Guid propertyId) => throw new NA();
    public bool Contains(Guid propertyId) => throw new NA();
    public void EnsureReadOnly() => throw new NA();
    public bool TryGetValue(Guid propertyId, [MaybeNullWhen(false)] out object value) => throw new NA();
    public INodeDataInternal Copy() => throw new NA();
    public INodeDataExternal CopyExternal() => throw new NA();
    public override string ToString() => $"NodeDataOnlyId: {Id}";
    public string? Address { get => throw new NA(); set => throw new NA(); }
    public bool AutoAddress { get => throw new NA(); set => throw new NA(); }
}
public class NodeDataOnlyTypeAndId : INodeDataExternal { // readonly node data with possibility to add relations for use in "include" queries
    public NodeDataOnlyTypeAndId(int id, Guid typeId) {
        _id = id;
        _nodeType = typeId;
    }
    int _id;
    public int __Id { get => _id; set => throw new NA(); }
    Guid _nodeType;
    public Guid Id { get => throw new NA(); set => throw new NA(); }
    public NodeKey IdKey => new(_id);
    public int RevisionKey => throw new NA();
    public RevisionType RevisionType => throw new NA();
    public Guid NodeType { get => _nodeType; set => throw new NA(); }
    public NodeDataRevision CopyAsReturnAsNodeDataRevision(Guid revisionId, RevisionType revisionType, IInnerNodeMeta meta) => throw new NA();
    public IInnerNodeMeta? Meta => throw new NA();
    public DateTime CreatedUtc { get => throw new NA(); set => throw new NA(); }
    public DateTime ChangedUtc => throw new NA();
    public Guid CollectionId { get => throw new NA(); set => throw new NA(); }
    public Guid ReadAccess { get => throw new NA(); set => throw new NA(); }
    public Guid WriteAccess { get => throw new NA(); set => throw new NA(); }
    public IEnumerable<PropertyEntry<object>> Values => throw new NA();
    public int ValueCount => throw new NA();
    public bool ReadOnly => true;
    public bool IsDerived => throw new NA();
    public IRelations Relations => throw new NA();
    public void Add(Guid propertyId, object value) => throw new NA();
    public void AddOrUpdate(Guid propertyId, object value) => throw new NA();
    public void RemoveIfPresent(Guid propertyId) => throw new NA();
    public bool Contains(Guid propertyId) => throw new NA();
    public void EnsureReadOnly() => throw new NA();
    public bool TryGetValue(Guid propertyId, [MaybeNullWhen(false)] out object value) => throw new NA();
    public INodeDataInternal Copy() => throw new NA();
    public INodeDataExternal CopyExternal() => throw new NA();
    public override string ToString() => $"NodeDataOnlyTypeAndUId: {NodeType} {__Id}";
    public string? Address { get => throw new NA(); set => throw new NA(); }
    public bool AutoAddress { get => throw new NA(); set => throw new NA(); }
}
public class NodeDataOnlyTypeAndGuid : INodeDataExternal { // readonly node data with possibility to add relations for use in "include" queries
    public NodeDataOnlyTypeAndGuid(Guid id, Guid typeId) {
        _id = id;
        _nodeType = typeId;
    }
    Guid _id;
    public int __Id { get => throw new NA(); set => throw new NA(); }
    public NodeDataRevision CopyAsReturnAsNodeDataRevision(Guid revisionId, RevisionType revisionType, IInnerNodeMeta meta) => throw new NA();
    Guid _nodeType;
    public Guid Id { get => _id; set => throw new NA(); }
    public NodeKey IdKey => new(_id);
    public int RevisionKey => throw new NA();
    public RevisionType RevisionType => throw new NA();
    public Guid NodeType { get => _nodeType; set => throw new NA(); }
    public IInnerNodeMeta? Meta => throw new NA();
    public DateTime CreatedUtc { get => throw new NA(); set => throw new NA(); }
    public DateTime ChangedUtc => throw new NA();
    public Guid CollectionId { get => throw new NA(); set => throw new NA(); }
    public Guid ReadAccess { get => throw new NA(); set => throw new NA(); }
    public Guid WriteAccess { get => throw new NA(); set => throw new NA(); }
    public IEnumerable<PropertyEntry<object>> Values => throw new NA();
    public int ValueCount => throw new NA();
    public bool ReadOnly => true;
    public bool IsDerived => throw new NA();
    public IRelations Relations => throw new NA();
    public void Add(Guid propertyId, object value) => throw new NA();
    public void AddOrUpdate(Guid propertyId, object value) => throw new NA();
    public void RemoveIfPresent(Guid propertyId) => throw new NA();
    public bool Contains(Guid propertyId) => throw new NA();
    public void EnsureReadOnly() => throw new NA();
    public bool TryGetValue(Guid propertyId, [MaybeNullWhen(false)] out object value) => throw new NA();
    public INodeDataInternal Copy() => throw new NA();
    public INodeDataExternal CopyExternal() => throw new NA();
    public override string ToString() => $"NodeDataOnlyTypeAndUId: {NodeType} {_id}";
    public string? Address { get => throw new NA(); set => throw new NA(); }
    public bool AutoAddress { get => throw new NA(); set => throw new NA(); }
}
