using Relatude.DB.Datamodels;
using Relatude.DB.Datamodels.Properties;
using Relatude.DB.DataStores;
using Relatude.DB.DataStores.Definitions;
using Relatude.DB.DataStores.Indexes.Trie.TrieNet._Ukkonen;
using Relatude.DB.Tasks;
using Relatude.DB.Tasks.TextIndexing;
using Relatude.DB.Transactions;
using System.Xml.Linq;
namespace Relatude.DB.DataStores.Transactions;

internal static class Utils {
    public static void ForceTypeValidateValuesAndCopyMissing(Definition definition, INodeData node, INodeData? oldNode, QueryContext? transformFor, Guid[]? reset = null) {
        // should optimize this method, it is called for every node
        // 1 ready all relevant properties for the node type ( and exclude relations and text index)
        // 2 avoid looking up property for each value, use the property id as key
        // 3 do a better diff, combine both "forceValue" and "add if missing" in one loop
        if (!definition.NodeTypes.TryGetValue(node.NodeType, out var nodeType)) {
            throw new("Node with id " + node.Id + " is of unknown type: " + node.NodeType + ". ");
        }
        ForceTypeValidateValuesAndCopyMissing(nodeType, node, oldNode, transformFor, reset);
    }
    public static void ForceTypeValidateValuesAndCopyMissing(NodeType nodeType, INodeData node, INodeData? oldNode, QueryContext? transformFor, Guid[]? reset = null) {
        // should optimize this method, it is called for every node
        // 1 ready all relevant properties for the node type ( and exclude relations and text index)
        // 2 avoid looking up property for each value, use the property id as key
        // 3 do a better diff, combine both "forceValue" and "add if missing" in one loop
        var allProps = nodeType.AllProperties;

        // forcing type and validating value on given properties in node
        // a forced value moves from beside the fields of typed values into its field: such values are listed from a copy
        var values = node is NodeDataAbstract { TypedValues.HasValuesBeside: true } ? node.Values.ToArray() : node.Values;
        foreach (var kv in values) {
            if (allProps.TryGetValue(kv.PropertyId, out var prop)) {
                var value = prop.ForceValueType(kv.Value, out var changed);
                var normalized = prop.NormalizeValue(value);
                if (!ReferenceEquals(normalized, value)) {
                    value = normalized;
                    changed = true;
                }
                if (transformFor != null) {
                    // what the property takes of a value written from outside: a file value, say, may not name a stored file
                    var transformed = prop.TransformFromOuterToInnerValue(value, oldNode, transformFor);
                    if (!ReferenceEquals(transformed, value)) {
                        value = transformed;
                        changed = true;
                    }
                }
                prop.ValidateValue(value, node, oldNode);
                if (prop is ICountLimitedProperty { MaxCount: > 0 } limited) validateCount(limited, prop, value, oldNode);
                if (changed) node.AddOrUpdate(kv.PropertyId, value);
            } else {
                // just ignore properties that does not belong to class
            }
        }
        // copying missing properties from old node
        if (oldNode != null) { // copy missing properties from old node, only props in model and not relations or text index
            foreach (var prop in allProps.Values) {
                if (prop.PropertyType != PropertyType.Relation && prop.Id != NodeConstants.SystemTextIndexPropertyId && prop.Id != NodeConstants.SystemVectorIndexPropertyId
                    && !NodeConstants.IsNodeDateProperty(prop.Id)) { // the node's own dates are on the record, never among its values
                    if (NodeConstants.IsLinkIndexProperty(prop.Id)) {
                        // the links indexed are kept until the indexing task has read the node again, which then writes
                        // them only if they changed; never a default, so a node without links stores nothing
                        if (!node.Contains(prop.Id) && oldNode.TryGetValue(prop.Id, out var links)) node.Add(prop.Id, links);
                        continue;
                    }
                    if (prop.Id == NodeConstants.SystemMirrorOfPropertyId) continue; // an inner node's alone, and never a default
                    if (!node.Contains(prop.Id)) {
                        // a property being reset is not copied: it gets the default, as one the node never held
                        if ((reset == null || !reset.Contains(prop.Id)) && oldNode.TryGetValue(prop.Id, out var oldValue)) {
                            node.Add(prop.Id, oldValue);
                        } else {
                            var value = nodeType.Model.GetDefaultValue(prop.Model); // the type may override the default of a property it inherits
                            if (value != null) node.Add(prop.Id, value);
                        }
                    }
                }
            }
        } else {
            // ignore values for missing properties
        }
    }

    static void validateCount(ICountLimitedProperty limited, Property prop, object value, INodeData? oldNode) {
        var count = limited.CountOf(value);
        if (count <= limited.MaxCount) return;
        var grows = oldNode == null || !oldNode.TryGetValue(prop.Id, out var oldValue) || count > limited.CountOf(oldValue);
        if (grows) throw ConstraintMessages.TooMany(prop, count, limited.MaxCount);
    }
    // linkIndex: the node's links are indexed, by the text indexing task or, where the text is made at commit, with it
    static void evalIndexing(DataStoreLocal db, Guid[]? omit, Guid nodeTypeId, out bool textIndex, out bool vectorIndex, out bool instantTextIndexing, out bool linkIndex) {
        var isUpdateOfAnyIndexProp = omit != null && omit.Any(NodeConstants.IsIndexProperty);
        if (isUpdateOfAnyIndexProp) {
            instantTextIndexing = false;
            textIndex = false;
            vectorIndex = false;
            linkIndex = false;
            return; // no indexing needed, as we are updating the index properties
        }
        var nodeType = db._definition.Datamodel.NodeTypes[nodeTypeId];
        textIndex = nodeType.TextIndex!.Value;
        vectorIndex = db._ai != null && nodeType.SemanticIndex!.Value;
        instantTextIndexing = textIndex && nodeType.InstantTextIndexing!.Value && !vectorIndex; // allow instant text indexing only if no vector indexing is enabled
        linkIndex = db.IndexesLinksOf(nodeTypeId);
    }
    public static void EnsureOrQueueIndex(DataStoreLocal db, INodeData node, Guid[]? omit, List<KeyValuePair<TaskData, string?>> newTasks) {
        evalIndexing(db, omit, node.NodeType, out var textIndex, out var vectorIndex, out var instantTextIndexing, out var linkIndex);
        if (!textIndex && !vectorIndex && !linkIndex) return; // no indexing needed
        if (instantTextIndexing) {
            var text = UtilsText.GetTextExtract(db, node);
            node.AddOrUpdate(NodeConstants.SystemTextIndexPropertyId, text);
            if (linkIndex) db.SetLinksAtCommit(node);
        } else if (textIndex || linkIndex) {
            newTasks.Add(new(new TextIndexTask(node.__Id), null)); // one task makes both
        }
        if (vectorIndex) newTasks.Add(new(new SemanticIndexTask(node.__Id), null));
    }
    public static void QueueIndexing(DataStoreLocal db, int nodeId, Guid nodeTypeId, Guid[]? omit, List<KeyValuePair<TaskData, string?>> newTasks) {
        evalIndexing(db, omit, nodeTypeId, out var textIndex, out var vectorIndex, out _, out var linkIndex);
        if (!textIndex && !vectorIndex && !linkIndex) return; // no indexing needed
        if (textIndex || linkIndex) newTasks.Add(new(new TextIndexTask(nodeId), null));
        if (vectorIndex) newTasks.Add(new(new SemanticIndexTask(nodeId), null));
    }
    public static bool AreDifferentIgnoringGeneratedPropsAndMeta(INodeData node1, INodeData node2, Definition dm) {
        if (node1.Id != node2.Id || node1.__Id != node2.__Id) return true;
        //if (node1.CreatedUtc != node2.CreatedUtc) return true;
        //if (node1.ChangedUtc != node2.ChangedUtc) return true;
        if (node1.NodeType != node2.NodeType) return true;
        //var count1 = node1.Contains(NodeConstants.SystemTextIndexPropertyId) ? node1.ValueCount - 1 : node1.ValueCount;
        //var count2 = node2.Contains(NodeConstants.SystemTextIndexPropertyId) ? node2.ValueCount - 1 : node2.ValueCount;
        var count1 = node1.ValueCount;
        var count2 = node2.ValueCount;
        foreach (var generated in _generated) {
            if (node1.Contains(generated)) count1--;
            if (node2.Contains(generated)) count2--;
        }
        if (count1 != count2) return true; // different number of properties, so different node
        foreach (var kv in node1.Values) {
            if (NodeConstants.IsIndexProperty(kv.PropertyId)) continue; // made of the other values: the text, the vector and the links indexed
            if (!node2.TryGetValue(kv.PropertyId, out var oldValue)) return true; // property missing
            var propDef = dm.Properties[kv.PropertyId];
            if (!propDef.AreValuesEqual(kv.Value, oldValue)) return true; // value different            
        }
        return false;
    }
    static readonly Guid[] _generated = [NodeConstants.SystemTextIndexPropertyId, NodeConstants.SystemVectorIndexPropertyId,
        NodeConstants.SystemLinkNodesPropertyId, NodeConstants.SystemLinkUrlsPropertyId];
    internal static NodeDataRevisions CreateNewRevisionsNodeWithUpdatedValues(NodeDataRevisions orginialMainNode, NodeDataRevision newRev, NodeType typeDef, QueryContext? transformFor, Guid[]? reset = null) {

        // find old revision
        var indexOldRev = orginialMainNode.Revisions.ToList().FindIndex(r => r.RevisionKey == newRev.RevisionKey);
        if (indexOldRev == -1) throw new Exception("Revision with id " + newRev.RevisionKey + " does not exist, cannot update. ");
        var oldRev = orginialMainNode.Revisions[indexOldRev];
        if (newRev.CreatedUtc == DateTime.MinValue) newRev.CreatedUtc = oldRev.CreatedUtc;
        Utils.ForceTypeValidateValuesAndCopyMissing(typeDef, newRev, oldRev, transformFor, reset); // Fixing values in new data

        // copy entire object, to ensure it is indepenent
        orginialMainNode = orginialMainNode.CopyRevisions();

        if (newRev.RevisionType != oldRev.RevisionType) {
            throw new Exception("Unexpected revision type change. Old revision type: " + oldRev.RevisionType + ", new revision type: " + newRev.RevisionType);
        }

        // update revision: the other revisions, in other cultures too, keep their own values
        orginialMainNode.Revisions[indexOldRev] = newRev;

        return orginialMainNode;

    }
    internal static NodeDataRevisions CopyRevisionNodeAndChangeMetaNotRevisionTypeOrCulture(NodeDataRevisions revsNode, KeyValuePair<string, object>[] metaProperties, Guid? revisionId) {
        // all but revision type and culture can be updated with this action

        // updates meta of one revision and copies common meta props to other revs
        var revs = new NodeDataRevision[revsNode.Revisions.Length];
        bool revisionIdFound = false;
        for (int i = 0; i < revsNode.Revisions.Length; i++) {
            var rev = revsNode.Revisions[i];
            IInnerNodeMeta? resultingMeta;
            if (rev.RevisionId == revisionId || revisionId == null) {
                revisionIdFound = true;
                // we ignore revision type and revision key from given meta
                resultingMeta = IInnerNodeMeta.CopyAndUpdateButNotCultureOrRevision(rev.Meta, metaProperties);
            } else {
                var temporaryMeta = IInnerNodeMeta.CopyAndUpdateButNotCultureOrRevision(rev.Meta, metaProperties);
                resultingMeta = IInnerNodeMeta.DeriveCombinedMeta(rev.Meta, temporaryMeta);
            }
            revs[i] = revsNode.Revisions[i].CopyAndChangeMetaAndRevisionId(resultingMeta, rev.RevisionId);
        }
        if (revisionId != null && !revisionIdFound) throw new ArgumentException($"RevisionId {revisionId} not found in revisions");
        var data = new NodeDataRevisions(revsNode.Id, revsNode.__Id, revsNode.NodeType, revs);
        return data;
    }

}

