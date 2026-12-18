using Relatude.DB.Common;
using Relatude.DB.Datamodels;
using Relatude.DB.DataStores;

namespace Relatude.DB.Transactions;

public class TransactionData {
    public TransactionData() {
        Actions = [];
    }
    public TransactionData(List<ActionBase> actions) {
        Actions = actions;
    }
    public bool NoRetriesIfLocked;
    /// <summary>
    /// Hint that the inserted nodes are unlikely to be read back soon. They are dropped from the node
    /// cache as soon as they are written to the log, instead of filling it with the whole data set.
    /// </summary>
    public bool BulkInsert;
    public Action? InnerCallbackBeforeCommitting;
    // the engine's own upkeep (indexing, measuring and analysing files, moving them between file stores): not checked
    // for write access, as it changes nothing a user asked for
    internal bool SystemWrite;
    public List<Guid>? LockExcemptions { get; set; }
    public List<ActionBase> Actions { get; set; }
    public long Timestamp { get; set; }

    public void Add(ActionBase action) => Actions.Add(action);

    void ensureCultureAndRevision(INodeDataExternal node, string? cultureCode, RevisionType? revisionType) {
        if (cultureCode != null) ChangeRevisionCulture(node.Id, cultureCode);
        if (revisionType != null && revisionType != RevisionType.Published) {
            var revisionId = Guid.NewGuid();
            EnableRevisions(node.Id, revisionId);
            ChangeRevisionType(node.Id, revisionId, revisionType.Value);
        }
    }
    public void InsertOrFail(INodeDataExternal node, string? cultureCode, RevisionType? revisionType) {
        Add(NodeAction.InsertOrFail(node));
        ensureCultureAndRevision(node, cultureCode, revisionType);
    }
    public void InsertIfNotExists(INodeDataExternal node, string? cultureCode, RevisionType? revisionType) {
        Add(NodeAction.InsertIfNotExists(node));
        ensureCultureAndRevision(node, cultureCode, revisionType);
    }
    public void ForceUpdateNode(INodeDataExternal node) => Add(NodeAction.ForceUpdate(node));
    public void UpdateIfExists(INodeDataExternal node) => Add(NodeAction.UpdateIfExists(node));
    public void UpdateOrFail(INodeDataExternal node) => Add(NodeAction.UpdateOrFail(node));
    public void ForceUpsert(INodeDataExternal node) => Add(NodeAction.ForceUpsert(node));

    public void Upsert(INodeDataExternal node) {
        Add(NodeAction.Upsert(node));
    }

    public void DeleteOrFail(int nodeId) => Add(NodeAction.DeleteOrFail(nodeId));
    public void DeleteOrFail(Guid nodeGuid) => Add(NodeAction.DeleteOrFail(nodeGuid));
    public void DeleteIfExists(int nodeId) => Add(NodeAction.DeleteIfExists(nodeId));
    public void DeleteIfExists(Guid nodeGuid) => Add(NodeAction.DeleteIfExists(nodeGuid));

    public void AddRelation(Guid relationId, int source, int target) => Add(new RelationAction(RelationOperation.Add, relationId) { Source = source, Target = target, ChangeUtc = DateTime.UtcNow });
    public void AddRelation(Guid relationId, int source, int target, DateTime dtUtc) => Add(new RelationAction(RelationOperation.Add, relationId) { Source = source, Target = target, ChangeUtc = dtUtc });
    public void AddRelation(Guid relationId, Guid source, Guid target) => Add(new RelationAction(RelationOperation.Add, relationId) { SourceGuid = source, TargetGuid = target, ChangeUtc = DateTime.UtcNow });
    public void AddRelation(Guid relationId, Guid source, Guid target, DateTime dtUtc, bool ensuring) => Add(new RelationAction(RelationOperation.Add, relationId) { SourceGuid = source, TargetGuid = target, ChangeUtc = dtUtc });

    public void ForceUpdateProperty(PropertyPath target, object value) => Add(new NodePropertyAction(NodePropertyOperation.ForceUpdate, target, value));
    public void ForceUpdateProperty(Guid nodeId, Guid propetyId, object value) => Add(new NodePropertyAction(NodePropertyOperation.ForceUpdate, null, [nodeId], null, null, propetyId, value));
    public void ForceUpdateProperty(int nodeId, Guid propetyId, object value) => Add(new NodePropertyAction(NodePropertyOperation.ForceUpdate, null, null, [nodeId], null, propetyId, value));
    public void ForceUpdateProperty(Guid[] nodeIds, Guid propetyId, object value) => Add(new NodePropertyAction(NodePropertyOperation.ForceUpdate, null, nodeIds, null, null, propetyId, value));
    public void ForceUpdateProperty(int[] nodeIds, Guid propetyId, object value) => Add(new NodePropertyAction(NodePropertyOperation.ForceUpdate, null, null, nodeIds, null, propetyId, value));

    public void ForceUpdateProperties(Guid nodeId, Guid[] propetyIds, object[] values) => Add(new NodePropertyAction(NodePropertyOperation.ForceUpdate, null, [nodeId], null, null, propetyIds, values));
    public void ForceUpdateProperties(int nodeId, Guid[] propetyIds, object[] values) => Add(new NodePropertyAction(NodePropertyOperation.ForceUpdate, null, null, [nodeId], null, propetyIds, values));
    public void ForceUpdateProperties(int nodeId, Guid[] propetyIds, Guid revisionId, object[] values) => Add(new NodePropertyAction(NodePropertyOperation.ForceUpdate, null, null, [nodeId], [revisionId], propetyIds, values));
    public void ForceUpdateProperties(int[] nodeIds, Guid[] propetyIds, object[] values) => Add(new NodePropertyAction(NodePropertyOperation.ForceUpdate, null, null, nodeIds, null, propetyIds, values));
    public void ForceUpdateProperties(Guid[] nodeIds, Guid[] propetyIds, object[] values) => Add(new NodePropertyAction(NodePropertyOperation.ForceUpdate, null, nodeIds, null, null, propetyIds, values));

    public void ForceUpdateProperty(Guid nodeId, Guid propetyId, Guid? revisionId, object value) => Add(new NodePropertyAction(NodePropertyOperation.ForceUpdate, null, [nodeId], null,revisionId.HasValue ? [revisionId.Value] : null, propetyId, value));
    public void ForceUpdateProperty(int nodeId, Guid propetyId, Guid? revisionId, object value) => Add(new NodePropertyAction(NodePropertyOperation.ForceUpdate, null, null, [nodeId], revisionId.HasValue ? [revisionId.Value] : null, propetyId, value));
    public void ForceUpdateProperty(Guid[] nodeIds, Guid propetyId, Guid[]? revisionIds, object value) => Add(new NodePropertyAction(NodePropertyOperation.ForceUpdate, null, nodeIds, null, revisionIds, propetyId, value));
    public void ForceUpdateProperty(int[] nodeIds, Guid propetyId, Guid[]? revisionIds, object value) => Add(new NodePropertyAction(NodePropertyOperation.ForceUpdate, null, null, nodeIds, revisionIds, propetyId, value));

    /// <summary>
    /// Gives the target file property the source's file (see NodeFileCopyAction); its Result is the target's value once the
    /// transaction has run. readFrom is the context the source is read in, when not the transaction's: another version of
    /// the same node, say.
    /// </summary>
    public NodeFileCopyAction CopyFile(PropertyPath from, PropertyPath to, QueryContext? readFrom = null) {
        var action = new NodeFileCopyAction(from, to) { ReadFrom = readFrom };
        Add(action);
        return action;
    }

    /// <summary>
    /// Checks the nodes' addresses again where they now are, in every culture each has a version in, and gives one whose
    /// URL another node has a number after it (see NodeAddressesAction.Recheck): after a move, which changes only a
    /// relation. Give a branch top first, as for SetAddresses; of a branch moved whole only its top needs it.
    /// </summary>
    public NodeAddressesAction CheckAddresses(IEnumerable<Guid> nodes) {
        var action = new NodeAddressesAction(nodes);
        Add(action);
        return action;
    }
    /// <summary>Gives the nodes their addresses, checked for unique URLs together (see NodeAddressesAction): give a branch top first, parents before their children.</summary>
    public NodeAddressesAction SetAddresses(IEnumerable<(Guid Node, string? Address, bool? AutoAddress)> nodes) {
        var action = new NodeAddressesAction([.. nodes]);
        Add(action);
        return action;
    }

    public void UpdateIfDifferentProperty(Guid nodeId, Guid propetyId, object value) => Add(new NodePropertyAction(NodePropertyOperation.UpdateIfDifferent, null, [nodeId], null, null, propetyId, value));
    public void UpdateIfDifferentProperty(int nodeId, Guid propetyId, object value) => Add(new NodePropertyAction(NodePropertyOperation.UpdateIfDifferent, null, null, [nodeId], null, propetyId, value));
    public void UpdateIfDifferentProperty(Guid[] nodeIds, Guid propetyId, object value) => Add(new NodePropertyAction(NodePropertyOperation.UpdateIfDifferent, null, nodeIds, null, null, propetyId, value));
    public void UpdateIfDifferentProperty(int[] nodeIds, Guid propetyId, object value) => Add(new NodePropertyAction(NodePropertyOperation.UpdateIfDifferent, null, null, nodeIds, null, propetyId, value));

    public void UpdateIfDifferentProperties(Guid nodeId, Guid[] propetyIds, object[] values) => Add(new NodePropertyAction(NodePropertyOperation.UpdateIfDifferent, null, [nodeId], null, null, propetyIds, values));
    public void UpdateIfDifferentProperties(int nodeId, Guid[] propetyIds, object[] values) => Add(new NodePropertyAction(NodePropertyOperation.UpdateIfDifferent, null, null, [nodeId], null, propetyIds, values));
    public void UpdateIfDifferentProperties(int[] nodeIds, Guid[] propetyIds, object[] values) => Add(new NodePropertyAction(NodePropertyOperation.UpdateIfDifferent, null, null, nodeIds, null, propetyIds, values));
    public void UpdateIfDifferentProperties(Guid[] nodeIds, Guid[] propetyIds, object[] values) => Add(new NodePropertyAction(NodePropertyOperation.UpdateIfDifferent, null, nodeIds, null, null, propetyIds, values));

    public void ResetProperty(Guid nodeId, Guid propetyId) => Add(new NodePropertyAction(NodePropertyOperation.Reset, null, [nodeId], null, null, propetyId, null));
    public void ResetProperty(int nodeId, Guid propetyId) => Add(new NodePropertyAction(NodePropertyOperation.Reset, null, null, [nodeId], null, propetyId, null));
    public void ResetProperty(Guid[] nodeIds, Guid propetyId) => Add(new NodePropertyAction(NodePropertyOperation.Reset, null, nodeIds, null, null, propetyId, null));
    public void ResetProperty(int[] nodeIds, Guid propetyId) => Add(new NodePropertyAction(NodePropertyOperation.Reset, null, null, nodeIds, null, propetyId, null));
    public void AddToProperty(Guid nodeId, Guid propetyId, object value) => Add(new NodePropertyAction(NodePropertyOperation.Add, null, [nodeId], null, null, propetyId, value));
    public void AddToProperty(int nodeId, Guid propetyId, object value) => Add(new NodePropertyAction(NodePropertyOperation.Add, null, null, [nodeId], null, propetyId, value));
    public void AddToProperty(Guid[] nodeIds, Guid propetyId, object value) => Add(new NodePropertyAction(NodePropertyOperation.Add, null, nodeIds, null, null, propetyId, value));
    public void AddToProperty(int[] nodeIds, Guid propetyId, object value) => Add(new NodePropertyAction(NodePropertyOperation.Add, null, null, nodeIds, null, propetyId, value));
    public void MultiplyProperty(Guid nodeId, Guid propetyId, object value) => Add(new NodePropertyAction(NodePropertyOperation.Multiply, null, [nodeId], null, null, propetyId, value));
    public void MultiplyProperty(int nodeId, Guid propetyId, object value) => Add(new NodePropertyAction(NodePropertyOperation.Multiply, null, null, [nodeId], null, propetyId, value));
    public void MultiplyProperty(Guid[] nodeIds, Guid propetyId, object value) => Add(new NodePropertyAction(NodePropertyOperation.Multiply, null, nodeIds, null, null, propetyId, value));
    public void MultiplyProperty(int[] nodeIds, Guid propetyId, object value) => Add(new NodePropertyAction(NodePropertyOperation.Multiply, null, null, nodeIds, null, propetyId, value));

    public void ValidateProperty(Guid nodeId, Guid propetyId, ValueRequirement requirement, object value) => Add(new NodePropertyValidation(requirement, [nodeId], null, propetyId, value));
    public void ValidateProperty(int nodeId, Guid propetyId, ValueRequirement requirement, object value) => Add(new NodePropertyValidation(requirement, null, [nodeId], propetyId, value));
    public void ValidateProperty(Guid[] nodeIds, Guid propetyId, ValueRequirement requirement, object value) => Add(new NodePropertyValidation(requirement, nodeIds, null, propetyId, value));
    public void ValidateProperty(int[] nodeIds, Guid propetyId, ValueRequirement requirement, object value) => Add(new NodePropertyValidation(requirement, null, nodeIds, propetyId, value));

    public void EnableRevisions(Guid nodeId, Guid? revisionId) => Add(NodeRevisionAction.EnableRevisions(new(nodeId), revisionId));
    public void EnableRevisions(int nodeId, Guid? revisionId) => Add(NodeRevisionAction.EnableRevisions(new(nodeId), revisionId));
    public void DisableRevisions(Guid nodeId, Guid? revisionIdToKeep) => Add(NodeRevisionAction.DisableRevisions(new(nodeId), revisionIdToKeep));
    public void DisableRevisions(int nodeId, Guid? revisionIdToKeep) => Add(NodeRevisionAction.DisableRevisions(new(nodeId), revisionIdToKeep));
    public void UpdateMeta(Guid nodeId, Guid revisionId, KeyValuePair<string, object>[] metaProperties) => Add(NodeRevisionAction.UpdateMeta(new(nodeId), revisionId, metaProperties));
    public void UpdateMeta(int nodeId, Guid revisionId, KeyValuePair<string, object>[] metaProperties) => Add(NodeRevisionAction.UpdateMeta(new(nodeId), revisionId, metaProperties));
    public void UpdateMeta(Guid nodeId, KeyValuePair<string, object>[] metaProperties) => Add(NodeRevisionAction.UpdateMeta(new(nodeId), metaProperties));
    public void UpdateMeta(int nodeId, KeyValuePair<string, object>[] metaProperties) => Add(NodeRevisionAction.UpdateMeta(new(nodeId), metaProperties));
    public void DeleteRevision(Guid nodeId, Guid revisionId) => Add(NodeRevisionAction.DeleteRevision(new(nodeId), revisionId));
    public void DeleteRevision(int nodeId, Guid revisionId) => Add(NodeRevisionAction.DeleteRevision(new(nodeId), revisionId));
    public void CreateRevision(Guid nodeId, Guid sourceRevisionId, RevisionType revisionType, Guid? revisionId, Guid? newCultureId) => Add(NodeRevisionAction.CreateRevision(new(nodeId), sourceRevisionId, revisionType, revisionId, newCultureId));
    public void CreateRevision(int nodeId, Guid sourceRevisionId, RevisionType revisionType, Guid? revisionId, Guid? newCultureId) => Add(NodeRevisionAction.CreateRevision(new(nodeId), sourceRevisionId, revisionType, revisionId, newCultureId));
    public void CreateRevision(Guid nodeId, Guid sourceRevisionId, RevisionType revisionType, Guid? revisionId, string? newCultureCode) => Add(NodeRevisionAction.CreateRevision(new(nodeId), sourceRevisionId, revisionType, revisionId, newCultureCode));
    public void CreateRevision(int nodeId, Guid sourceRevisionId, RevisionType revisionType, Guid? revisionId, string? newCultureCode) => Add(NodeRevisionAction.CreateRevision(new(nodeId), sourceRevisionId, revisionType, revisionId, newCultureCode));
    public void ChangeRevisionType(Guid nodeId, Guid revisionId, RevisionType newRevisionType) => Add(NodeRevisionAction.ChangeRevisionType(new(nodeId), revisionId, newRevisionType));
    public void ChangeRevisionType(int nodeId, Guid revisionId, RevisionType newRevisionType) => Add(NodeRevisionAction.ChangeRevisionType(new(nodeId), revisionId, newRevisionType));
    public void ChangeRevisionCulture(Guid nodeId, Guid newCultureId) => Add(NodeRevisionAction.ChangeRevisionCulture(new(nodeId), newCultureId));
    public void ChangeRevisionCulture(int nodeId, Guid newCultureId) => Add(NodeRevisionAction.ChangeRevisionCulture(new(nodeId), newCultureId));
    public void ChangeRevisionCulture(Guid nodeId, string? newCultureCode) => Add(NodeRevisionAction.ChangeRevisionCulture(new(nodeId), newCultureCode));
    public void ChangeRevisionCulture(int nodeId, string? newCultureCode) => Add(NodeRevisionAction.ChangeRevisionCulture(new(nodeId), newCultureCode));
    public void ChangeRevisionCulture(Guid nodeId, Guid revisionId, Guid newCultureId) => Add(NodeRevisionAction.ChangeRevisionCulture(new(nodeId), revisionId, newCultureId));
    public void ChangeRevisionCulture(int nodeId, Guid revisionId, Guid newCultureId) => Add(NodeRevisionAction.ChangeRevisionCulture(new(nodeId), revisionId, newCultureId));
    public void ChangeRevisionCulture(Guid nodeId, Guid revisionId, string? newCultureCode) => Add(NodeRevisionAction.ChangeRevisionCulture(new(nodeId), revisionId, newCultureCode));
    public void ChangeRevisionCulture(int nodeId, Guid revisionId, string? newCultureCode) => Add(NodeRevisionAction.ChangeRevisionCulture(new(nodeId), revisionId, newCultureCode));

    public void SetRelation(Guid relationId, int source, int target) => Add(new RelationAction(RelationOperation.Set, relationId) { Source = source, Target = target, ChangeUtc = DateTime.UtcNow });
    public void SetRelation(Guid relationId, int source, int target, DateTime dtUtc) => Add(new RelationAction(RelationOperation.Set, relationId) { Source = source, Target = target, ChangeUtc = dtUtc });
    public void SetRelation(Guid relationId, Guid source, Guid target) => Add(new RelationAction(RelationOperation.Set, relationId) { SourceGuid = source, TargetGuid = target, ChangeUtc = DateTime.UtcNow });
    public void SetRelation(Guid relationId, Guid source, Guid target, DateTime dtUtc, bool ensuring) => Add(new RelationAction(RelationOperation.Set, relationId) { SourceGuid = source, TargetGuid = target, ChangeUtc = dtUtc });

    public void RemoveRelation(Guid relationId, int source, int target) {
        if (source == 0) throw new Exception("Source cannot be 0. "); // to prevent accidental deletion of all relations
        if (target == 0) throw new Exception("Target cannot be 0. "); // to prevent accidental deletion of all relations
        Add(new RelationAction(RelationOperation.Remove, relationId) { Source = source, Target = target });
    }
    public void RemoveRelation(Guid relationId, Guid source, Guid target) {
        if (source == Guid.Empty) throw new Exception("Source cannot be empty. "); // to prevent accidental deletion of all relations
        if (target == Guid.Empty) throw new Exception("Target cannot be empty. "); // to prevent accidental deletion of all relations
        Add(new RelationAction(RelationOperation.Remove, relationId) { SourceGuid = source, TargetGuid = target });
    }
    public void ClearRelationsWithTarget(Guid relationId, int target) {
        if (target == 0) throw new Exception("Target cannot be 0. "); // to prevent accidental deletion of all relations
        Add(new RelationAction(RelationOperation.Clear, relationId) { Target = target });
    }
    public void ClearRelationsWithSource(Guid relationId, int source) {
        if (source == 0) throw new Exception("Source cannot be 0. "); // to prevent accidental deletion of all relations
        Add(new RelationAction(RelationOperation.Clear, relationId) { Source = source });
    }
    public void ClearRelationsWithTarget(Guid relationId, Guid target) {
        if (target == Guid.Empty) throw new Exception("Target cannot be empty. "); // to prevent accidental deletion of all relations
        Add(new RelationAction(RelationOperation.Clear, relationId) { TargetGuid = target });
    }
    public void ClearRelationsWithSource(Guid relationId, Guid source) {
        if (source == Guid.Empty) throw new Exception("Source cannot be empty. "); // to prevent accidental deletion of all relations
        Add(new RelationAction(RelationOperation.Clear, relationId) { SourceGuid = source });
    }
    public void ClearRelationsWithAny(Guid relationId) => Add(new RelationAction(RelationOperation.Clear, relationId));

    public void ClearRelation(Guid relationId, int source, int target) => Add(new RelationAction(RelationOperation.Clear, relationId) { Source = source, Target = target });
    public void ClearRelation(Guid relationId, Guid source, Guid target) => Add(new RelationAction(RelationOperation.Clear, relationId) { SourceGuid = source, TargetGuid = target });

    // reordering of relation lists, owner = the node whose ordered list of related items is changed:
    public void MoveRelation(Guid relationId, int owner, int[] items, int offset, bool reorderSourcesOfTarget) => Add(new RelationAction(RelationOperation.MoveOffset, relationId) { Owner = owner, Items = items, Offset = offset, ReorderSourcesOfTarget = reorderSourcesOfTarget });
    public void MoveRelation(Guid relationId, Guid owner, Guid[] items, int offset, bool reorderSourcesOfTarget) => Add(new RelationAction(RelationOperation.MoveOffset, relationId) { OwnerGuid = owner, ItemGuids = items, Offset = offset, ReorderSourcesOfTarget = reorderSourcesOfTarget });
    public void MoveRelationToTop(Guid relationId, int owner, int[] items, bool reorderSourcesOfTarget) => Add(new RelationAction(RelationOperation.MoveToTop, relationId) { Owner = owner, Items = items, ReorderSourcesOfTarget = reorderSourcesOfTarget });
    public void MoveRelationToTop(Guid relationId, Guid owner, Guid[] items, bool reorderSourcesOfTarget) => Add(new RelationAction(RelationOperation.MoveToTop, relationId) { OwnerGuid = owner, ItemGuids = items, ReorderSourcesOfTarget = reorderSourcesOfTarget });
    public void MoveRelationToBottom(Guid relationId, int owner, int[] items, bool reorderSourcesOfTarget) => Add(new RelationAction(RelationOperation.MoveToBottom, relationId) { Owner = owner, Items = items, ReorderSourcesOfTarget = reorderSourcesOfTarget });
    public void MoveRelationToBottom(Guid relationId, Guid owner, Guid[] items, bool reorderSourcesOfTarget) => Add(new RelationAction(RelationOperation.MoveToBottom, relationId) { OwnerGuid = owner, ItemGuids = items, ReorderSourcesOfTarget = reorderSourcesOfTarget });
    public void MoveRelationBefore(Guid relationId, int owner, int[] items, int anchor, bool reorderSourcesOfTarget) => Add(new RelationAction(RelationOperation.MoveBefore, relationId) { Owner = owner, Items = items, Anchor = anchor, ReorderSourcesOfTarget = reorderSourcesOfTarget });
    public void MoveRelationBefore(Guid relationId, Guid owner, Guid[] items, Guid anchor, bool reorderSourcesOfTarget) => Add(new RelationAction(RelationOperation.MoveBefore, relationId) { OwnerGuid = owner, ItemGuids = items, AnchorGuid = anchor, ReorderSourcesOfTarget = reorderSourcesOfTarget });
    public void MoveRelationAfter(Guid relationId, int owner, int[] items, int anchor, bool reorderSourcesOfTarget) => Add(new RelationAction(RelationOperation.MoveAfter, relationId) { Owner = owner, Items = items, Anchor = anchor, ReorderSourcesOfTarget = reorderSourcesOfTarget });
    public void MoveRelationAfter(Guid relationId, Guid owner, Guid[] items, Guid anchor, bool reorderSourcesOfTarget) => Add(new RelationAction(RelationOperation.MoveAfter, relationId) { OwnerGuid = owner, ItemGuids = items, AnchorGuid = anchor, ReorderSourcesOfTarget = reorderSourcesOfTarget });
    public void SetRelationOrder(Guid relationId, int owner, int[] items, bool reorderSourcesOfTarget) => Add(new RelationAction(RelationOperation.SetOrder, relationId) { Owner = owner, Items = items, ReorderSourcesOfTarget = reorderSourcesOfTarget });
    public void SetRelationOrder(Guid relationId, Guid owner, Guid[] items, bool reorderSourcesOfTarget) => Add(new RelationAction(RelationOperation.SetOrder, relationId) { OwnerGuid = owner, ItemGuids = items, ReorderSourcesOfTarget = reorderSourcesOfTarget });

    public IEnumerable<INodeData> GetAllDeletedNodes() {
        var deletedNodes = new Dictionary<Guid, INodeData>();
        foreach (var a in Actions) {
            if (a is NodeAction na && na.Operation == NodeOperation.DeleteOrFail) {
                if (!deletedNodes.ContainsKey(na.Node.Id))
                    deletedNodes.Add(na.Node.Id, na.Node);
            }
        }
        return deletedNodes.Values;
    }

    public void ChangeType(Guid nodeId, Guid nodeTypeId) => Add(NodeAction.ChangeType(nodeId, nodeTypeId));
    public void ChangeType(int nodeId, Guid nodeTypeId) => Add(NodeAction.ChangeType(nodeId, nodeTypeId));

    public void ReIndex(Guid nodeId) => Add(NodeAction.ReIndex(nodeId));
    public void ReIndex(int nodeId) => Add(NodeAction.ReIndex(nodeId));

}
