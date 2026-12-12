using Relatude.DB.Common;
using Relatude.DB.Datamodels;
using Relatude.DB.Datamodels.Properties;
using Relatude.DB.Query;
using Relatude.DB.Query.Expressions;
using System.Diagnostics.CodeAnalysis;
using System.Linq.Expressions;
using System.Reflection;

namespace Relatude.DB.Nodes;
/// <summary>
/// A mapper that can map between INodeData and model objects, and vice versa.
/// It is using runtime generated libraries to optimize the performance.
/// It is also used to get the node type id and property ids from model objects in queries.
/// </summary>
public class NodeMapper {
    readonly Dictionary<Guid, IValueMapper> _nodeValueMapperByTypeId;
    readonly Dictionary<Type, KeyValuePair<IValueMapper, Guid>> _mapperByType;
    readonly System.Threading.Lock _mapperLock = new(); // on the path of every insert, update and typed query
    readonly System.Threading.Lock _nameCacheLock = new();
    readonly NodeStore _store;
    readonly System.Collections.Concurrent.ConcurrentDictionary<Guid, Guid[]> _canBeNull = new();
    public NodeMapper(Dictionary<Guid, Type> mapperTypesById, NodeStore store) {
        _nodeValueMapperByTypeId = mapperTypesById.ToDictionary(kv => kv.Key, kv => {
            var m = Activator.CreateInstance(kv.Value);
            if (m == null) throw new NullReferenceException("Unable to create mapper for: " + kv.Value);
            return (IValueMapper)m;
        });
        _store = store;
        _mapperByType = new();
    }
    public PropertyModel GetProperty<T>(Expression<Func<T, object?>> expression) {
        var exp = expression.Body;
        if (exp is UnaryExpression unExp && unExp.NodeType == ExpressionType.Convert) {
            exp = unExp.Operand;
        }
        if (exp is not MemberExpression memExp) throw new Exception("Only property references accepted. ");
        var propertyName = memExp.Member.Name;
        return GetProperty<T>(propertyName);
    }
    public PropertyModel GetProperty<T, TProperty>(Expression<Func<T, TProperty>> expression) {
        var exp = expression.Body;
        if (exp is UnaryExpression unExp && unExp.NodeType == ExpressionType.Convert) {
            exp = unExp.Operand;
        }
        if (exp is not MemberExpression memExp) throw new Exception("Only property references accepted. ");
        var propertyName = memExp.Member.Name;
        var prop = GetProperty<T>(propertyName);
        return prop;
    }
    public Guid GetNodeTypeId(Type nodeType) {
        lock (_mapperLock) {
            if (_mapperByType.TryGetValue(nodeType, out var kv)) return kv.Value;
        }
        getNodeValueMapper(nodeType, out var typeId);
        return typeId;
    }
    Dictionary<string, Type?> _nodeTypeByNameCache = new();
    public Type GetNodeType(string nameShortOrFull) {
        if (TryGetNodeType(nameShortOrFull, out var type)) return type;
        throw new Exception("Unable to find node type for: " + nameShortOrFull);
    }
    public bool TryGetNodeType(string nameShortOrFull, [MaybeNullWhen(false)] out Type type) {
        lock (_nameCacheLock) {
            if (_nodeTypeByNameCache.TryGetValue(nameShortOrFull, out type)) return type != null;
            Guid typeId;
            if (_store.Datamodel.NodeTypesByShortName.TryGetValue(nameShortOrFull, out var typeDefs)) {
                if (typeDefs.Length > 1) throw new Exception("Multiple node types found for short name: " + nameShortOrFull);
                if (typeDefs.Length == 0) throw new Exception("No node type found for short name: " + nameShortOrFull);
                typeId = typeDefs[0].Id;
            } else if (_store.Datamodel.NodeTypesByFullName.TryGetValue(nameShortOrFull, out var typeDef)) {
                typeId = typeDef.Id;
            } else {
                _nodeTypeByNameCache[nameShortOrFull] = null;
                return false;
            }
            var mapper = _nodeValueMapperByTypeId[typeId];
            type = mapper.GetCreatedType();
            _nodeTypeByNameCache[nameShortOrFull] = type;
            return true;
        }
    }
    /// <summary>
    /// The class the store makes for a node type: the model class, the implementation generated for a model
    /// interface, or the class generated for a runtime type the application has no class for. False for a type
    /// that is not in the datamodel.
    /// </summary>
    public bool TryGetNodeType(Guid nodeTypeId, [MaybeNullWhen(false)] out Type type) {
        if (_nodeValueMapperByTypeId.TryGetValue(nodeTypeId, out var mapper)) {
            type = mapper.GetCreatedType();
            return true;
        }
        type = null;
        return false;
    }
    public PropertyModel GetProperty<T>(string propertyName) {
        return _store.Datastore.Datamodel.NodeTypes[GetNodeTypeId(typeof(T))].AllPropertiesByName[propertyName];
    }
    IValueMapper getNodeValueMapper(Type objectType, out Guid typeId) {
        IValueMapper? mapper;
        lock (_mapperLock) {
            if (_mapperByType.TryGetValue(objectType, out var kv)) {
                typeId = kv.Value;
                mapper = kv.Key;
            } else {
                var orgType = objectType;
                if (objectType.InheritsFromOrImplements<INodeShellAccess>()) {
                    objectType = objectType.GetInterfaces().First(); // Use the first interface as the type for interface implementations
                }
                var guidS = DatamodelExtensions.GetOrCreateNodeAttributeWithId(objectType).Id
                    ?? throw new NullReferenceException("Unable create id for: " + objectType);
                typeId = Guid.Parse(guidS);
                if (!_nodeValueMapperByTypeId.TryGetValue(typeId, out mapper)) {
                    if (this._store.Datastore.Datamodel.NodeTypesByFullName.TryGetValue(objectType.FullName!, out var typeDef)) {
                        // the model may carry another id than the one hashed from the type name,
                        // e.g. when the model is defined in a JSON datamodel source; retry with it:
                        typeId = typeDef.Id;
                        _nodeValueMapperByTypeId.TryGetValue(typeId, out mapper); // null when no mapper is defined for the type
                        // a runtime type whose class was not loaded when the database opened got a class of
                        // its own then, and the mapper casts to that one: say so, not "invalid cast"
                        if (mapper != null && !mapper.GetCreatedType().IsAssignableFrom(orgType)) throw new Exception(
                            "The class " + objectType.FullName + " (" + objectType.Assembly.GetName().Name + ") is not the class the database maps the node type "
                            + typeDef.FullName + " to. No assembly with that class was loaded when the database opened, so the class was generated from the datamodel. "
                            + "Make sure the assembly is loaded before the database opens. ");
                    } else {
                        throw new Exception(objectType.FullName + " is not part of the datamodel. ");
                    }
                }
                _mapperByType.Add(orgType, new(mapper!, typeId));
            }
        }
        return mapper!;
    }
    /// <summary>
    /// Maps node data to an object. <paramref name="store"/> is the store the object reads its relations and
    /// references through, and so the context they are read in: pass the store that read the node, as a store
    /// scoped to a visitor shares this mapper with the root store it was made from. Null is the root store.
    /// </summary>
    public object CreateObjectFromNodeData(INodeDataExternal nodeData, PropertyPath? propertyPath, NodeStore? store = null) {
        if (!_nodeValueMapperByTypeId.TryGetValue(nodeData.NodeType, out var mapper)) {
            throw new Exception(nodeData.NodeType + " is not part of the datamodel. ");
        }
        return mapper.NodeDataToObject(nodeData, store ?? _store, propertyPath);
    }
    public T CreateObjectFromNodeData<T>(INodeDataExternal nodeData, PropertyPath? propertyPath, NodeStore? store = null) {
        if (!_nodeValueMapperByTypeId.TryGetValue(nodeData.NodeType, out var mapper)) {
            throw new Exception(nodeData.NodeType + " is not part of the datamodel. ");
        }
        if (mapper.NodeDataToObject(nodeData, store ?? _store, propertyPath) is T node) return node;
        // a plain cast fails here too, but names only the generated class, and not the node or its type
        throw new InvalidCastException("Node " + nodeData.Id + " is of type " + _store.Datamodel.NodeTypes[nodeData.NodeType].FullName
            + ", not " + typeof(T).FullName + ". ");
    }
    /// <summary>
    /// Whether a node stored as the given node type is a <typeparamref name="T"/>: of that type, or of one inheriting
    /// from it. The datamodel answers, as it does for <see cref="NodeStore.Exists{T}(Guid)"/>, so no object is made
    /// just to see whether it casts. Every node is an object, which is not itself a type in the datamodel.
    /// </summary>
    internal bool IsOfType<T>(Guid nodeTypeId) {
        if (typeof(T) == typeof(object)) return true;
        return _store.Datamodel.NodeTypes.TryGetValue(nodeTypeId, out var nodeType)
            && nodeType.ThisAndAllInheritedTypes.ContainsKey(GetNodeTypeId(typeof(T)));
    }
    public bool TryGetIdGuidAndCreateIfPossible(object node, out Guid id) {
        return getNodeValueMapper(node.GetType(), out _).TryGetIdGuidAndCreateIfPossible(node, out id);
    }
    public Guid GetIdGuidOrCreate(object? node) {
        if (node == null) throw new ArgumentNullException(nameof(node));
        if (TryGetIdGuidAndCreateIfPossible(node, out var id)) return id;
        throw new Exception("Unable to determine id for: " + node.GetType().FullName);
    }

    public bool TryGetIdGuid(object node, out Guid id) {
        return getNodeValueMapper(node.GetType(), out _).TryGetIdGuid(node, out id);
    }
    public bool TryGetIdUInt(object node, out int id) {
        return getNodeValueMapper(node.GetType(), out _).TryGetIdUInt(node, out id);
    }


    public Guid GetIdGuid(object node) {
        if (TryGetIdGuid(node, out var id)) return id;
        throw new Exception("Unable to get id for: " + node.GetType().FullName);
    }
    public INodeDataExternal CreateNodeDataFromObject(object node, RelatedCollection? relatedCollection, PropertyPath? propertyPath) {
        return getNodeValueMapper(node.GetType(), out _).CreateNodeDataFromObject(node, relatedCollection, _store, propertyPath);
    }
    // A null in a class object is left out of its node data, and what an update leaves out keeps its stored value:
    // these are the properties left out for a null, which the save of a whole object resets instead.
    internal Guid[]? NullsOf(INodeDataExternal node) {
        var canBeNull = _canBeNull.GetOrAdd(node.NodeType, typeId => [.. _store.Datamodel.NodeTypes[typeId].AllProperties.Values
            .Where(p => !p.Internal && p.PropertyType is PropertyType.String or PropertyType.StringArray or PropertyType.ByteArray
                or PropertyType.FloatArray or PropertyType.GuidArray or PropertyType.EnumArray).Select(p => p.Id)]);
        List<Guid>? nulls = null;
        foreach (var id in canBeNull) if (!node.Contains(id)) (nulls ??= []).Add(id);
        return nulls?.ToArray();
    }
    public Guid GetRelationId<T>() => GetRelationId(typeof(T));
    public Guid GetRelationId(Type type) {
        if (_store.Datastore.Datamodel.RelationIdByType.TryGetValue(type, out var id)) return id;
        throw new Exception("Unable to find relation id for type: " + type.FullName);
    }

    public T NewObjectFromType<T>(NodeKey? key = null) {
        return (T)NewObjectFromType(typeof(T), key);
    }
    public object NewObjectFromType(Type type, NodeKey? key = null) {
        Guid guid;
        int id;
        if (key == null) {
            guid = Guid.NewGuid();
            id = 0;
        } else {
            guid = key.Value.Guid != Guid.Empty ? key.Value.Guid : Guid.NewGuid();
            id = key.Value.Int;
        }
        // a type another type replaces (NodeTypeModel.ReplaceType) is made as that one, which is of the type asked for too
        var typeId = _store.Datastore.Datamodel.ReplacementOf(GetNodeTypeId(type));
        var nowUtc = DateTime.UtcNow;
        var nodeData = new NodeData(guid, id, typeId, nowUtc, nowUtc, new Properties<object>(10), null);
        var node = CreateObjectFromNodeData(nodeData, null);
        return node;
    }
    public object NewObjectFromType(string shortOrFullTypeName, NodeKey? key = null) {
        var type = GetNodeType(shortOrFullTypeName);
        return NewObjectFromType(type, key);
    }
}

public static class NodeMapperExtensions {
    public static bool TryGetIdKey(this NodeMapper mapper, object node, [MaybeNullWhen(false)] out NodeKey key) {
        bool found = mapper.TryGetIdGuid(node, out var guid);
        found = mapper.TryGetIdUInt(node, out var id) || found;
        key = found ? new NodeKey(guid, id) : default;
        return found;
    }
    public static NodeKey GetIdKey(this NodeMapper mapper, object node) {
        if (mapper.TryGetIdKey(node, out var key)) return key;
        throw new Exception("Unable to get id for: " + node.GetType().FullName);
    }

}