using System.Linq.Expressions;
using Relatude.DB.Common;
using Relatude.DB.Datamodels;
using Relatude.DB.Transactions;
namespace Relatude.DB.Nodes;

public class PropertyValuePair(Guid propertyId, object? oldValue, object? newValue) {
    public Guid PropertyId { get; } = propertyId;
    public object? OldValue { get; } = oldValue;
    public object? NewValue { get; } = newValue;
}
public class PropertyHelper<T>(NodeStore store, Transaction transaction) where T : notnull {
    public Guid GetPropertyId(Expression<Func<T, object?>> expression) => store.Mapper.GetProperty(expression).Id;
    public Guid GetPropertyId(string propertyName) => store.Mapper.GetProperty<T>(propertyName).Id;
    public IEnumerable<T> GetNodes(Guid[]? nodeIds) {
        if (nodeIds == null || nodeIds.Length == 0) return [];
        return store.Query<T>(nodeIds).Execute();
    }
    public void SetProperty(Guid nodeId, Expression<Func<T, object?>> property, object value) {
        transaction.UpdateIfDifferentProperty(nodeId, GetPropertyId(property), value);
    }
    public object? GetProperty(Guid nodeId, Expression<Func<T, object?>> property) {
        var nodeData = store.Datastore.Get(nodeId);
        if (nodeData == null) throw new InvalidOperationException($"Node with ID {nodeId} not found.");
        var propertyId = GetPropertyId(property);
        if (nodeData.TryGetValue(propertyId, out var value)) return value;
        throw new InvalidOperationException($"Property {propertyId} not found on node with ID {nodeId}.");
    }
}
public class NodeHelper<T>(NodeStore store, NodeAction action) where T : notnull {
    public List<PropertyValuePair> GetChangedPropertiesAndValues() {
        var nodeData = action.Node;
        var oldNodeData = store.Datastore.Get(nodeData.Id);
        if (oldNodeData == null) return [];
        var changedProperties = new List<PropertyValuePair>();
        foreach (var p in nodeData.Values) {
            if (oldNodeData.TryGetValue(p.PropertyId, out var oldValue)) {
                if (!object.Equals(oldValue, p.Value)) {
                    changedProperties.Add(new(p.PropertyId, oldValue, p.Value)); // value has changed
                }
            } else {
                changedProperties.Add(new(p.PropertyId, null, p.Value)); // property was added
            }
        }
        foreach (var p in oldNodeData.Values) {
            if (!nodeData.TryGetValue(p.PropertyId, out var oldValue)) {
                changedProperties.Add(new(p.PropertyId, p.Value, null)); // property was removed
            }
        }
        return changedProperties;
    }
    public List<Guid> GetChangedPropertyIds() {
        var nodeData = action.Node;
        var oldNodeData = store.Datastore.Get(nodeData.Id);
        if (oldNodeData == null) return [];
        var changedProperties = new List<Guid>();
        foreach (var p in nodeData.Values) {
            if (oldNodeData.TryGetValue(p.PropertyId, out var oldValue)) {
                if (!object.Equals(oldValue, p.Value)) changedProperties.Add(p.PropertyId); // value has changed                
            } else {
                changedProperties.Add(p.PropertyId); // property was added
            }
        }
        foreach (var p in oldNodeData.Values) {
            if (!nodeData.TryGetValue(p.PropertyId, out _)) changedProperties.Add(p.PropertyId); // property was removed
        }
        return changedProperties;
    }
    public Guid GetPropertyId(Expression<Func<T, object?>> expression) => store.Mapper.GetProperty(expression).Id;
    public Guid GetPropertyId(string propertyName) => store.Mapper.GetProperty<T>(propertyName).Id;
    public T GetNode() {
        if (action.Node is NodeDataOnlyId) return store.Get<T>(action.Node.Id);
        return store.Mapper.CreateObjectFromNodeData<T>(action.Node, null, store);
    }
    public void SetNode(T node) {
        action.Node = store.Mapper.CreateNodeDataFromObject(node, null, null);
        action.ResetProperties = store.Mapper.NullsOf(action.Node);
    }
    public bool HasPropertyChanged(Expression<Func<T, object?>> expression) {
        var nodeData = action.Node;
        var oldNodeData = store.Datastore.Get(nodeData.Id);
        if (oldNodeData == null) return false;
        var propertyId = store.Mapper.GetProperty(expression).Id;
        if (nodeData.TryGetValue(propertyId, out var newValue)) {
            if (oldNodeData.TryGetValue(propertyId, out var oldValue)) {
                return !object.Equals(oldValue, newValue);
            }
        }
        return true;
    }
    public void SetProperty(Expression<Func<T, object?>> property, object value) {
        action.Node.AddOrUpdate(GetPropertyId(property), value);
    }
    public object? GetProperty(Expression<Func<T, object?>> property) {
        var propertyId = GetPropertyId(property);
        if (action.Node.TryGetValue(propertyId, out var existingValue)) return existingValue;
        throw new InvalidOperationException($"Property {propertyId} not found in node {action.Node.Id}.");
    }
}
public interface IPlugin {
    NodeStore Database { get; set; }
}
public interface ITransactionPlugin : IPlugin {
}
public interface INodeTransactionPlugin : ITransactionPlugin {
    void AddIdKeysThatNeedTypeInfo(ActionBase action, ref List<NodeKey>? keys);
    List<NodeKey> GetRelevantNodeIds(ActionBase action, Dictionary<NodeKey, Guid>? typeInfo);
    bool IsTypeRelevantForUploadAction(Guid typeId);
    void OnBefore(NodeKey id, ActionBase action, Transaction transaction);
    void OnAfter(NodeKey id, ActionBase action, ResultingOperation resultingOperation);
    void OnAfterError(NodeKey id, ActionBase action, Exception error);
    void OnAfterFileUpload(FileValue fileValue, object node);
}
public interface IRelationTransactionPlugin : IPlugin {
    void OnBefore(NodeKey id, RelationAction action, Transaction transaction);
    void OnAfter(NodeKey id, RelationAction action);
    void OnError(NodeKey id, RelationAction action, Exception error);
    bool IsRelevant(RelationAction action);
}
public abstract class NodeTransactionPlugin<T> : INodeTransactionPlugin where T : notnull {
    public NodeStore Database { get; set; } = null!; // will be set by the NodeStore
    NodeTypeModel? _nodeTypeModel;
    NodeTypeModel nodeTypeModel {
        get {
            if (_nodeTypeModel == null) {
                var typeId = Database.Mapper.GetNodeTypeId(typeof(T));
                _nodeTypeModel = Database.Datastore.Datamodel.NodeTypes[typeId];
            }
            return _nodeTypeModel;
        }
    }

    public void OnBefore(NodeKey id, ActionBase action, Transaction transaction) {
        if (action is NodeAction nodeAction) {
            OnBeforeNodeAction(nodeAction.Node.IdKey, nodeAction.Operation, transaction, new(Database, nodeAction));
        } else if (action is NodePropertyAction nodePropertyAction) {
            OnBeforePropertyAction(id, nodePropertyAction.PropertyIds, nodePropertyAction.Operation, nodePropertyAction.Values, transaction, new(Database, transaction));
        }
    }
    public void OnAfter(NodeKey id, ActionBase action, ResultingOperation resultingOperation) {
        if (action is NodeAction nodeAction) {
            OnAfterNodeAction(id, nodeAction.Operation, resultingOperation);
        } else if (action is NodePropertyAction nodePropertyAction) {
            OnAfterPropertyAction(id, nodePropertyAction.PropertyIds, nodePropertyAction.Operation);
        }
    }
    public void OnAfterError(NodeKey id, ActionBase action, Exception error) {
        if (action is NodeAction nodeAction) {
            OnErrorNodeAction(id, nodeAction.Operation, error);
        } else if (action is NodePropertyAction nodePropertyAction) {
            OnErrorPropertyAction(id, nodePropertyAction.PropertyIds, nodePropertyAction.Operation, error);
        }
    }
    public bool IsTypeRelevantForUploadAction(Guid typeId) {
        if (_nodeTypeModel == null) return false;
        return _nodeTypeModel.ThisAndDescendingTypes.ContainsKey(typeId);
    }


    // building up a cache to look up node types by one call, needed for performance while evaluating which nodes are relevant for a specific plugin
    public void AddIdKeysThatNeedTypeInfo(ActionBase action, ref List<NodeKey>? keys) {
        if (action is NodeAction nodeAction) {
            if (nodeAction.Node is NodeDataOnlyId) {
                keys ??= [];
                keys.Add(nodeAction.Node.IdKey);
            }
        } else if (action is NodePropertyAction nodePropertyAction) {
            keys ??= [];
            if (nodePropertyAction.NodeGuids != null) foreach (var guid in nodePropertyAction.NodeGuids) keys.Add(new(guid));
            else if (nodePropertyAction.NodeIds != null) foreach (var id in nodePropertyAction.NodeIds) keys.Add(new(id));
        }
    }
    public List<NodeKey> GetRelevantNodeIds(ActionBase action, Dictionary<NodeKey, Guid>? typeInfo) {
        if (action is NodeAction nodeAction) {
            Guid nodeTypeId;
            if (nodeAction.Node is NodeDataOnlyId) {
                // looked up for every key AddIdKeysThatNeedTypeInfo names (Transaction.nodeTypesNeeded); a node of no known type concerns no plugin
                if (typeInfo == null || !typeInfo.TryGetValue(nodeAction.Node.IdKey, out nodeTypeId)) return [];
            } else {
                nodeTypeId = nodeAction.Node.NodeType;
            }
            var isRelevant = nodeTypeModel.ThisAndDescendingTypes.ContainsKey(nodeTypeId);
            if (isRelevant) return [nodeAction.Node.IdKey];
        } else if (action is NodePropertyAction nodePropertyAction) {
            List<NodeKey> nodeIds = [];
            if (nodePropertyAction.NodeGuids != null) {
                foreach (var guid in nodePropertyAction.NodeGuids) {
                    if (typeInfo == null || !typeInfo.TryGetValue(new(guid), out var nodeTypeId)) continue;
                    var isRelevant = nodeTypeModel.ThisAndDescendingTypes.ContainsKey(nodeTypeId);
                    if (isRelevant) nodeIds.Add(new(guid));
                }
            } else if (nodePropertyAction.NodeIds != null) {
                foreach (var id in nodePropertyAction.NodeIds) {
                    if (typeInfo == null || !typeInfo.TryGetValue(new(id), out var nodeTypeId)) continue;
                    var isRelevant = nodeTypeModel.ThisAndDescendingTypes.ContainsKey(nodeTypeId);
                    if (isRelevant) nodeIds.Add(new(id));
                }
            }
            return nodeIds;
        }
        return [];
    }

    public virtual void OnBeforeNodeAction(NodeKey nodeId, NodeOperation operation, Transaction transaction, NodeHelper<T> helper) { }
    public virtual void OnAfterNodeAction(NodeKey nodeId, NodeOperation operation, ResultingOperation resultingOperation) { }
    public virtual void OnErrorNodeAction(NodeKey nodeId, NodeOperation operation, Exception error) { }

    public virtual void OnBeforePropertyAction(NodeKey nodeId, Guid[] propertyIds, NodePropertyOperation operation, object[]? values, Transaction transaction, PropertyHelper<T> helper) { }
    public virtual void OnAfterPropertyAction(NodeKey nodeId, Guid[] propertyIds, NodePropertyOperation operation) { }
    public virtual void OnErrorPropertyAction(NodeKey nodeId, Guid[] propertyIds, NodePropertyOperation operation, Exception error) { }


    public void OnAfterFileUpload(FileValue fileValue, object node) {
        OnAfterFileUpload(fileValue, (T)node);
    }
    public virtual void OnAfterFileUpload(FileValue fileValue, T node) { }

}
public abstract class RelationTransactionPlugin<T> : IRelationTransactionPlugin where T : notnull {
    public NodeStore Database { get => throw new NotImplementedException(); set => throw new NotImplementedException(); }
    public bool IsRelevant(RelationAction action) {
        throw new NotImplementedException();
    }
    public void OnAfter(NodeKey id, RelationAction action) {
        throw new NotImplementedException();
    }
    public void OnBefore(NodeKey id, RelationAction action, Transaction transaction) {
        throw new NotImplementedException();
    }
    public void OnError(NodeKey id, RelationAction action, Exception error) {
        throw new NotImplementedException();
    }


    public virtual void OnBeforeRelationAction(RelationOperation operation, Transaction transaction) { }
    public virtual void OnAfterRelationAction(RelationOperation operation, ResultingOperation resultingOperation) { }
    public virtual void OnErrorRelationAction(RelationOperation operation, Exception error) { }


}
