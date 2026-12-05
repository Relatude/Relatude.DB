using Relatude.DB.Common;
using Relatude.DB.Nodes;

namespace Relatude.DB.Datamodels;

public interface INodeShellAccess {
    [System.Text.Json.Serialization.JsonIgnore]
    public NodeDataShell __NodeDataShell { get; }
}
/// <summary>The node an object of a model interface is, with the values the object has been given, and its store.</summary>
public class NodeDataShell(NodeStore store, INodeDataExternal nodeData) {
    public INodeDataExternal NodeData = nodeData;
    public NodeStore Store = store;
    /// <summary>The path a value like a FileValue carries as its own address; pathToNode is null for a node that is not embedded.</summary>
    public static PropertyPath PathOf(INodeData node, PropertyPath? pathToNode, Guid propertyId) {
        var nodePath = pathToNode == null ? new NodePath(node.Id) : pathToNode.CreatePathToInnerNode(node.Id);
        return nodePath.CreatePropertyPath(propertyId);
    }
    /// <summary>The node an object is once it has values of its own: the node it was made of, holding those.</summary>
    public static INodeDataExternal WithValues(INodeDataExternal node, NodeValues values) => node is NodeDataRevision revision
        ? new NodeDataRevision(node.Id, node.__Id, node.NodeType, node.CreatedUtc, node.ChangedUtc, values, node.Meta, revision.RevisionId)
        : new NodeData(node.Id, node.__Id, node.NodeType, node.CreatedUtc, node.ChangedUtc, values, node.Meta);
}
