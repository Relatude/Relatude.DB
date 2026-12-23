using Relatude.DB.Datamodels;
using Relatude.DB.DataStores.Definitions;
using Relatude.DB.DataStores.Indexes.Meta;
using Relatude.DB.DataStores.Relations;
using Relatude.DB.DataStores.Indexes.Trie.TrieNet._Ukkonen;
using Relatude.DB.Tasks;
using Relatude.DB.Transactions;
namespace Relatude.DB.DataStores.Transactions;

internal class ActionConverter {
    ResultingOperation? _lastResultingOperation = null; // only possible as there is only one thread per transaction
    public ResultingOperation LastResultingOperation => _lastResultingOperation ?? ResultingOperation.None; // NB: only valid after the primitives returned by Convert have been enumerated
    // who writes: the transaction's user, stamped on what a write changes with its change time (none for a write with no user)
    Guid _writer;
    // the transaction's context: which revision of a node an update written as an object goes to
    QueryContext? _ctx;
    // whose values are transformed as written from outside (Property.TransformFromOuterToInnerValue); none for what the store writes itself
    QueryContext? writer(bool transformValues) => transformValues ? _ctx ?? QueryContext.Default : null;
    public IEnumerable<PrimitiveActionBase> Convert(DataStoreLocal db, ActionBase complexAction, bool transformValues, List<KeyValuePair<TaskData, string?>> newTasks, QueryContext ctx) {
        _lastResultingOperation = null; // reset for each action, set during enumeration of the returned primitives
        _writer = ctx.UserId;
        _ctx = ctx;
        var src = complexAction switch {
            RelationAction relationAction => toPrimitiveActions(db, relationAction, newTasks),
            NodeAction nodeAction => toPrimitiveActions(db, nodeAction, transformValues, newTasks),
            NodeAddressesAction addresses => toPrimitiveActions(db, addresses, transformValues, newTasks, ctx),
            NodePropertyAction nodePropertyAction => toPrimitiveActions(db, nodePropertyAction, transformValues, newTasks, ctx),
            NodePropertyValidation nodePropertyValidation => toPrimitiveActions(db, nodePropertyValidation, newTasks),
            NodeRevisionAction nodeRevisionAction => toPrimitiveActions(db, nodeRevisionAction, transformValues, ctx, newTasks),
            //NodeAddressAction nodeAddressAction => toPrimitiveActions(db, nodeAddressAction, transformValues, ctx, newTasks),
            _ => throw new NotSupportedException(),
        };
        return src;
    }
    void ensureIdAndGuid(DataStoreLocal db, INodeData node) {
        if (node.Id == Guid.Empty) {
            if (node.__Id == 0) { // both emtpy
                throw new Exception("Missing ID given. ");
            } else { // uid is set, so look up or create guid
                node.Id = db._guids.GetGuid(node.__Id);
            }
        } else {
            if (node.__Id == 0) {
                node.__Id = db._guids.GetId(node.Id);
            } else {
                db._guids.ValidateExistence(node.__Id, node.Id);
            }
        }
    }
    void ensureIdsAndCreateIdIfMissing(DataStoreLocal db, INodeDataInternal node) {
        if (node.Id == Guid.Empty) {
            if (node.__Id == 0) { // both emtpy, so create new for both
                node.Id = Guid.NewGuid();
                node.__Id = db._guids.GetIdOrCreate(node.Id);
            } else { // uid is set, so look up or create guid
                node.Id = db._guids.GetGuidOrCreate(node.__Id);
            }
        } else { // guid is set
            if (node.__Id == 0) { // get or create uid
                node.__Id = db._guids.GetIdOrCreate(node.Id);
            } else { // both set, validate and chech that both id are either existing as a pair or both are available
                db._guids.ValidateCombinationAndRegisterIfNew(node.__Id, node.Id);
            }
        }
    }
    int getIdAndVerifyIdAndGuidIfGuidIsGiven(DataStoreLocal db, NodeAction nodeAction) {
        var id = nodeAction.Node.__Id;
        var guid = nodeAction.Node.Id;
        if (guid == Guid.Empty && id == 0) throw new Exception("Both ID and GUID are empty, cannot perform action. ");
        if (id == 0) {
            id = db._guids.GetId(guid);
        } else if (guid != Guid.Empty) {
            db._guids.ValidateExistence(id, guid);
        }
        return id;
    }
    bool nodeExists(DataStoreLocal db, INodeData node) {
        int id = 0;
        if (node.Id != Guid.Empty) db._guids.TryGetId(node.Id, out id);
        else if (node.__Id != 0) id = node.__Id;
        if (id == 0) return false;
        return db._nodes.Contains(id);
    }
    // naming an index property among the ones not to regenerate is how an update says it leaves the indexes alone
    static readonly Guid[] _keepIndexes = [NodeConstants.SystemTextIndexPropertyId];
    // an update writing the index properties alone (the text, the vector, the links), as the indexing tasks do: what they hold is made
    // from the node's values, so the write changes neither its address nor its content links
    static bool writesOnlyIndexes(Guid[]? written) => written is { Length: > 0 } && written.All(NodeConstants.IsIndexProperty);
    // A node of its own may not be of an abstract type, which no node is of, nor of an inner node type, whose nodes live
    // inside other nodes' embedded properties (NodeTypeModel.IsAbstract, IsInnerNode). Checked where a node of the type
    // is made - an insert, or a change to the type - so nodes stored before the type was marked can still be updated.
    static void ensureCanBeNode(DataStoreLocal db, Guid typeId) {
        if (!db._definition.NodeTypes.TryGetValue(typeId, out var type)) return; // an unknown type: the value check says so
        var model = type.Model;
        if (model.IsAbstract) throw new NodeTypeConstraintException(model.FullName + " is abstract: no node is of the type itself, only of the types inheriting from it. ", typeId);
        if (model.IsInnerNode) throw new NodeTypeConstraintException(model.FullName + " is an inner node type: its nodes only live inside another node's embedded property, never on their own. ", typeId);
    }
    // A node made of a type another type replaces (NodeTypeModel.ReplaceType) is made of that one, which inherits the
    // type given and so holds every value it came with. Only where a node is made: one stored before keeps its type.
    static INodeDataInternal asReplacement(DataStoreLocal db, INodeDataInternal node) {
        var typeId = db._definition.Datamodel.ReplacementOf(node.NodeType);
        if (typeId == node.NodeType) return node;
        return node switch {
            NodeDataRevisions held => new NodeDataRevisions(held.Id, held.__Id, typeId, [.. held.Revisions.Select(r => r.CopyAndChangeNodeType(typeId))]),
            NodeDataRevision => node, // a revision is written into the node it is of, whose type stands
            NodeData plain => plain.CopyAndChangeNodeType(typeId),
            _ => node,
        };
    }
    // Users, groups, collections and cultures have no versions: the native model store reads each as one node, and one
    // with versions put the store in its critical error state when it was added. Refused before anything is written.
    static void ensureNoVersions(DataStoreLocal db, Guid typeId) {
        if (!db._nativeModelStore.IsNativeType(typeId)) return;
        var name = db._definition.NodeTypes.TryGetValue(typeId, out var type) ? type.Model.FullName : typeId.ToString();
        throw new NodeTypeConstraintException(name + " is one of the database's users, groups, collections or cultures, which have no versions "
            + "and are in no culture: write it as one node. ", typeId);
    }
    IEnumerable<PrimitiveActionBase> toPrimitiveActions(DataStoreLocal db, NodeAction nodeAction, bool transformValues, List<KeyValuePair<TaskData, string?>> newTasks, Guid[]? doNotRegenTheseProps = null, Guid[]? reset = null) {
        reset ??= nodeAction.ResetProperties;
        if (nodeAction.Node is NodeDataRevisions withVersions) ensureNoVersions(db, withVersions.NodeType);
        switch (nodeAction.Operation) {
            case NodeOperation.InsertOrFail: {
                    if (nodeAction.Node is not INodeDataInternal given) throw new Exception("NodeAction with operation InsertOrFail requires node to be of type INodeDataInner. ");
                    ensureIdsAndCreateIdIfMissing(db, given); // on the node as given, which its caller reads the ids from
                    var node = asReplacement(db, given);
                    ensureCanBeNode(db, node.NodeType);
                    db._urls.InternalizeContentValues(node, QueryContext.MasterAdmin);
                    db._urls.RegisterNodeAtCommit(node, Web.UrlSystem.UrlVersions(node));
                    if (node.CreatedUtc == DateTime.MinValue) node.CreatedUtc = DateTime.UtcNow;
                    stampIfNotGiven(node);
                    stampInserted(node);
                    Utils.ForceTypeValidateValuesAndCopyMissing(db._definition, node, null, writer(transformValues));
                    Utils.EnsureOrQueueIndex(db, node, doNotRegenTheseProps, newTasks);
                    if (!_lastResultingOperation.HasValue) _lastResultingOperation = ResultingOperation.CreateNode;
                    yield return new PrimitiveNodeAction(PrimitiveOperation.Add, node); // will eventually throw if node with id already exists
                }
                break;
            case NodeOperation.InsertIfNotExists: {
                    if (nodeExists(db, nodeAction.Node)) yield break;
                    nodeAction.Operation = NodeOperation.InsertOrFail;
                    if (!_lastResultingOperation.HasValue) _lastResultingOperation = ResultingOperation.CreateNode;
                    foreach (var a in toPrimitiveActions(db, nodeAction, transformValues, newTasks)) yield return a;
                }
                break;
            case NodeOperation.DeleteOrFail: { // delete if exists, otherwise throw exception
                    var id = getIdAndVerifyIdAndGuidIfGuidIsGiven(db, nodeAction);
                    if (!db._nodes.TryGet(id, out var oldNode, out _)) {
                        throw new Exception("Node with id " + nodeAction.Node.Id + " does not exist, cannot delete. Use DeleteIfExists to ignore missing nodes. ");
                    } else {
                        // adding transactions to first remove any relation related to node,
                        // NB: important to not use "yield return" here as the values of the relation will change during the loop
                        if (!_lastResultingOperation.HasValue) _lastResultingOperation = ResultingOperation.DeleteNode;
                        List<PrimitiveRelationAction> _relRemoveOperations = [];
                        var now = DateTime.UtcNow;
                        foreach (var r in db._definition.Relations.Values) {
                            foreach (var target in r.GetRelated(id, false).Enumerate()) {
                                now = now.AddTicks(1);
                                _relRemoveOperations.Add(new(PrimitiveOperation.Remove, r.Id, id, target, now));
                            }
                            if (!r.IsSymmetric) { // if symmetric, we have already removed all relations
                                foreach (var source in r.GetRelated(id, true).Enumerate()) {
                                    if (source == id) continue; // self referencing relation, would already be removed above
                                    now = now.AddTicks(1);
                                    _relRemoveOperations.Add(new(PrimitiveOperation.Remove, r.Id, source, id, now));
                                }
                            }
                        }
                        foreach (var r in _relRemoveOperations) yield return r;
                        yield return new PrimitiveNodeAction(PrimitiveOperation.Remove, oldNode);
                        db._addresses.Remove(id);
                    }
                }
                break;
            case NodeOperation.DeleteIfExists: { // delete if exists, otherwise do nothing
                    if (!nodeExists(db, nodeAction.Node)) yield break;
                    if (!_lastResultingOperation.HasValue) _lastResultingOperation = ResultingOperation.DeleteNode;
                    nodeAction.Operation = NodeOperation.DeleteOrFail;
                    foreach (var a in toPrimitiveActions(db, nodeAction, transformValues, newTasks)) yield return a;
                }
                break;
            case NodeOperation.UpdateIfExists:
            case NodeOperation.UpdateOrFail:
            case NodeOperation.ForceUpdate: {
                    var node = nodeAction.Node;
                    ensureIdAndGuid(db, node);
                    // indexing, or files moving to another store (NoReindex), writes back what the node holds: its values
                    // did not change, so it keeps its change time, its links are stored already and its address stays,
                    // and neither is run through the URL system again (the address step checks the node's URL against
                    // the nodes that could share it, under the write lock)
                    var writesBack = nodeAction.NoReindex || writesOnlyIndexes(doNotRegenTheseProps);
                    // internalize before the diff below, so an unchanged HTML value compares equal to the stored token form
                    if (!writesBack) db._urls.InternalizeContentValues(node, QueryContext.MasterAdmin);
                    if (!db._nodes.TryGet(node.__Id, out var oldNode, out _)) {// is new
                        if (nodeAction.Operation != NodeOperation.UpdateIfExists) {
                            throw new Exception("Node with id " + node.Id + " does not exist, cannot update. Use InsertIfNotExists or Upsert instead. ");
                        } else {
                            // ignore if node does not exist
                        }
                    } else {
                        // a node written as an object names no revision (the mapper makes it without meta): it goes to
                        // the one the transaction's context reads, as a property write does
                        if (oldNode is NodeDataRevisions held && node is not NodeDataRevision) node = revisionRead(db, held, node);
                        // one without revisions keeps its meta (its access groups, collection, release and expiry): an
                        // object written carries none, and the update stored the node without them
                        else if (oldNode is NodeData stored && stored.Meta != null && node is NodeData plain && plain.Meta == null) node = (NodeData)plain.CopyAndChangeMeta(stored.Meta);
                        // an object of a replaced type (NodeTypeModel.ReplaceType), inserted as the type replacing it,
                        // is written again as what it was made as: the node keeps the type it has
                        if (node.NodeType != oldNode.NodeType && node is NodeData asGiven && oldNode is NodeData
                            && db._definition.Datamodel.ReplacementOf(node.NodeType) == oldNode.NodeType) node = asGiven.CopyAndChangeNodeType(oldNode.NodeType);
                        var performUpdate = nodeAction.Operation switch {
                            NodeOperation.UpdateIfExists
                            or NodeOperation.UpdateOrFail => isChanged(db, node, oldNode),
                            NodeOperation.ForceUpdate => true,
                            _ => throw new NotImplementedException(),
                        };
                        if (performUpdate) {
                            if (!_lastResultingOperation.HasValue) _lastResultingOperation = ResultingOperation.UpdateNode;
                            // its values written: changed now, whatever time the node it came as has (the one it was read
                            // with), unless it was only indexed or its files moved to another store (writesBack)
                            if (!writesBack && node is NodeDataAbstract written) {
                                written.SetChangedUtc(DateTime.UtcNow);
                                written.SetWriter(_writer, createdByOf(oldNode, written));
                            }
                            // NB: the new node is prepared, and the address registered, BEFORE the remove primitive
                            // is yielded: primitives execute as they are enumerated, and the uniqueness probe of the
                            // url manager must still be able to see the node (its parents, its current address).
                            if (oldNode is NodeDataRevisions revsNode) { // revison handling is relevant, revision must already exists:
                                if (node is not NodeDataRevision nodeRev) throw new Exception("Cannot determine revision to update. ");
                                var typeDef = db._definition.NodeTypes[oldNode.NodeType];
                                var newNode = Utils.CreateNewRevisionsNodeWithUpdatedValues(revsNode, nodeRev, typeDef, writer(transformValues), reset);
                                // the creation time is per revision, filled in by CreateNewRevisionsNodeWithUpdatedValues: a
                                // revision container has none of its own (its CreatedUtc throws). The revision written is
                                // indexed, not the container, which has no values either: nodeRev is the one in newNode
                                Utils.EnsureOrQueueIndex(db, nodeRev, nodeAction.NoReindex ? _keepIndexes : doNotRegenTheseProps, newTasks);
                                if (!writesBack) followName(nodeRev, revsNode.Revisions.FirstOrDefault(r => r.RevisionKey == nodeRev.RevisionKey));
                                // the address is the revision's, and is written back to it when it had to change (the
                                // revisions themselves hold none); what is registered is the node, by all its revisions
                                if (!writesBack) db._urls.RegisterAddressAtCommit(nodeRev, newNode);
                                yield return new PrimitiveNodeAction(PrimitiveOperation.Remove, oldNode); // remove old first
                                yield return new PrimitiveNodeAction(PrimitiveOperation.Add, newNode);
                            } else {
                                if (node is not INodeDataInternal nodeInner) throw new Exception("NodeAction requires node to be of type INodeDataInner. ");
                                if (node.CreatedUtc == DateTime.MinValue) node.CreatedUtc = oldNode.CreatedUtc;
                                Utils.ForceTypeValidateValuesAndCopyMissing(db._definition, node, oldNode, writer(transformValues), reset);
                                Utils.EnsureOrQueueIndex(db, node, nodeAction.NoReindex ? _keepIndexes : doNotRegenTheseProps, newTasks);
                                if (!writesBack) followName(node, oldNode);
                                if (!writesBack) db._urls.RegisterAddressAtCommit(nodeInner, nodeInner);
                                db.ExpectReplacementOf(oldNode.__Id);
                                yield return new PrimitiveNodeAction(PrimitiveOperation.Remove, oldNode); // remove old first
                                yield return new PrimitiveNodeAction(PrimitiveOperation.Add, nodeInner);
                            }
                        }
                    }
                }
                break;
            case NodeOperation.Upsert: {
                    if (nodeAction.Node is not INodeDataInternal node) throw new Exception("NodeAction with operation InsertOrFail requires node to be of type INodeDataInner. ");
                    ensureIdsAndCreateIdIfMissing(db, node);
                    if (!db._nodes.TryGet(node.__Id, out var oldNode, out _)) { // is new
                        node = asReplacement(db, node);
                        ensureCanBeNode(db, node.NodeType);
                        db._urls.InternalizeContentValues(node, QueryContext.MasterAdmin);
                        db._urls.RegisterNodeAtCommit(node, Web.UrlSystem.UrlVersions(node)); // registration was missing on this path before the multi-owner registry
                        if (node.CreatedUtc == DateTime.MinValue) node.CreatedUtc = DateTime.UtcNow;
                        stampIfNotGiven(node);
                        stampInserted(node);
                        Utils.ForceTypeValidateValuesAndCopyMissing(db._definition, node, null, writer(transformValues));
                        Utils.EnsureOrQueueIndex(db, node, doNotRegenTheseProps, newTasks);
                        if (!_lastResultingOperation.HasValue) _lastResultingOperation = ResultingOperation.CreateNode;
                        yield return new PrimitiveNodeAction(PrimitiveOperation.Add, node);
                    } else { // existing
                        if (!_lastResultingOperation.HasValue) _lastResultingOperation = ResultingOperation.UpdateNode;
                        nodeAction.Operation = NodeOperation.UpdateOrFail;
                        foreach (var a in toPrimitiveActions(db, nodeAction, transformValues, newTasks)) yield return a;
                    }
                }
                break;
            case NodeOperation.ForceUpsert: {
                    if (nodeExists(db, nodeAction.Node)) {
                        nodeAction.Operation = NodeOperation.ForceUpdate;
                        if (!_lastResultingOperation.HasValue) _lastResultingOperation = ResultingOperation.UpdateNode;
                    } else {
                        nodeAction.Operation = NodeOperation.InsertOrFail;
                        if (!_lastResultingOperation.HasValue) _lastResultingOperation = ResultingOperation.CreateNode;
                    }
                    foreach (var a in toPrimitiveActions(db, nodeAction, transformValues, newTasks)) yield return a;
                }
                break;
            case NodeOperation.ChangeType: {
                    var idNode = nodeAction.Node;
                    int uid;
                    if (nodeAction.Node is not NodeDataOnlyTypeAndId nodeUid) {
                        if (nodeAction.Node is not NodeDataOnlyTypeAndGuid nodeId) {
                            throw new Exception("NodeAction.ChangeType requires NodeDataOnlyTypeAndUId. ");
                        } else {
                            uid = db._guids.GetId(nodeId.Id);
                        }
                    } else {
                        uid = nodeUid.__Id;
                    }
                    if (!db._nodes.TryGet(uid, out var oldNode, out _)) {
                        throw new Exception("Node with id " + idNode.Id + " does not exist, cannot change type. ");
                    } else {
                        // a change to a type another type replaces is a change to that one; a node of the replaced type
                        // from before, named as it is, is left as it is
                        var toType = idNode.NodeType == oldNode.NodeType ? idNode.NodeType : db._definition.Datamodel.ReplacementOf(idNode.NodeType);
                        if (toType != oldNode.NodeType) ensureCanBeNode(db, toType);
                        if (oldNode is NodeDataRevisions) ensureNoVersions(db, toType);
                        var oldType = db._definition.NodeTypes[oldNode.NodeType];
                        var newType = db._definition.NodeTypes[toType];
                        INodeDataInternal newNode;
                        if (oldNode is NodeDataRevisions held) {
                            var revisions = new NodeDataRevision[held.Revisions.Length];
                            for (var i = 0; i < revisions.Length; i++) {
                                var r = held.Revisions[i];
                                revisions[i] = r.CopyAndChangeNodeType(newType.Id);
                                retype(revisions[i], r, oldType, newType, transformValues);
                            }
                            newNode = new NodeDataRevisions(held.Id, held.__Id, newType.Id, revisions);
                            Utils.QueueIndexing(db, uid, newType.Id, doNotRegenTheseProps, newTasks);
                        } else {
                            var plain = ((NodeData)oldNode).CopyAndChangeNodeType(newType.Id);
                            if (plain.CreatedUtc == DateTime.MinValue) plain.CreatedUtc = oldNode.CreatedUtc;
                            retype(plain, oldNode, oldType, newType, transformValues);
                            Utils.EnsureOrQueueIndex(db, plain, doNotRegenTheseProps, newTasks);
                            newNode = plain;
                        }
                        if (!_lastResultingOperation.HasValue) _lastResultingOperation = ResultingOperation.UpdateNode;
                        yield return new PrimitiveNodeAction(PrimitiveOperation.Remove, oldNode);
                        yield return new PrimitiveNodeAction(PrimitiveOperation.Add, newNode);
                    }
                }
                break;
            case NodeOperation.ReIndex: {
                    int id = getIdAndVerifyIdAndGuidIfGuidIsGiven(db, nodeAction);
                    Utils.QueueIndexing(db, id, db._definition.GetTypeOfNode(id), doNotRegenTheseProps, newTasks);
                }
                break;
            default:
                throw new NotImplementedException();
        }
    }
    /// <summary>
    /// An address kept in step with the node's name (the version's AutoAddress mark): when a write changes the name, or
    /// turns the mark on, the address is made from the name again (UrlUtil.ToSlug), and then made unique as any address
    /// is. Not when the write itself gives another address, nor when the new name gives the address the old one gave
    /// (which may carry a number of its own). A version's own: a draft follows its name while the published version
    /// keeps its URL. The mark is taken off a version when it is first published in its culture (firstPublication),
    /// as from then on its address is a URL others may have kept.
    /// </summary>
    static void followName(INodeData written, INodeData? stored) {
        if (stored == null || !written.AutoAddress) return;
        if (!string.Equals(written.Address, stored.Address, StringComparison.Ordinal)) return; // given one in this write
        var name = written.TryGetValue(NodeConstants.NamePropertyId, out var now) ? now as string : null;
        var slug = Web.UrlUtil.ToSlug(name);
        if (slug.Length == 0) return;
        if (stored.AutoAddress) {
            var named = stored.TryGetValue(NodeConstants.NamePropertyId, out var before) ? before as string : null;
            if (string.Equals(name, named, StringComparison.Ordinal) || slug == Web.UrlUtil.ToSlug(named)) return;
        }
        written.Address = slug;
    }
    /// <summary>
    /// Whether a version published now is its node's first to be so in its culture: none of the others there is
    /// published or has been (archived). Its address then stops following its name (followName).
    /// </summary>
    static bool firstPublication(NodeDataRevision[] others, NodeDataRevision published) =>
        !others.Any(r => !ReferenceEquals(r, published) && r.RevisionId != published.RevisionId && r.CultureId == published.CultureId
            && r.RevisionType is RevisionType.Published or RevisionType.PublishOverride or RevisionType.Archived or RevisionType.AwaitingArchiveApproval);
    NodeDataRevision revisionRead(DataStoreLocal db, NodeDataRevisions held, INodeDataExternal node) {
        if (node is not NodeData plain) throw new Exception("Cannot determine revision to update. ");
        if (!db.GetOuterConverter(_ctx).TryToOuter(held, out var outer) || outer is not NodeDataRevision read) {
            throw new Exception("Node " + node.Id + " has revisions, and the transaction's context reads none of them, so there is no revision to update. "
                + "Write in a context that reads the revision to change, or selects it. ");
        }
        return plain.CopyAndConvertToNodeDataRevision(read.Meta, read.RevisionId);
    }
    // a revision container holds no values of its own: a revision is compared with the one it replaces
    static bool isChanged(DataStoreLocal db, INodeData node, INodeData stored) {
        if (stored is NodeDataRevisions held) {
            var replaced = node is NodeDataRevision rev ? held.Revisions.FirstOrDefault(r => r.RevisionKey == rev.RevisionKey) : null;
            if (replaced == null) return true; // written, and refused there for the revision it names
            stored = replaced;
        }
        return Utils.AreDifferentIgnoringGeneratedPropsAndMeta(node, stored, db._definition);
    }
    /// <summary>A node inserted without a change time is changed when it was made; one given (an import) keeps it.</summary>
    static void stampIfNotGiven(INodeData node) {
        if (node.ChangedUtc == DateTime.MinValue && node is NodeDataAbstract made) made.SetChangedUtc(node.CreatedUtc);
    }
    /// <summary>
    /// An insert's writers: the transaction's user made it and changed it. An insert given writers (an import) keeps
    /// them, as it keeps a change time given.
    /// </summary>
    void stampInserted(INodeData node) {
        if (node is NodeDataRevisions revisions) {
            foreach (var revision in revisions.Revisions) stampInserted(revision);
        } else if (node is NodeDataAbstract written) {
            if (written.Meta is { } given && (given.CreatedBy != Guid.Empty || given.ChangedBy != Guid.Empty)) return;
            written.SetWriter(_writer, _writer);
        }
    }
    // values of properties the new type lacks are dropped, as the node's file would drop them anyway
    void retype(NodeDataAbstract node, INodeData stored, NodeType oldType, NodeType newType, bool transformValues) {
        foreach (var gone in node.Values.Where(v => oldType.AllProperties.ContainsKey(v.PropertyId) && !newType.AllProperties.ContainsKey(v.PropertyId)).Select(v => v.PropertyId).ToList()) {
            node.RemoveIfPresent(gone);
        }
        node.SetChangedUtc(DateTime.UtcNow);
        node.SetWriter(_writer, stored.Meta?.CreatedBy ?? Guid.Empty);
        Utils.ForceTypeValidateValuesAndCopyMissing(newType, node, stored, writer(transformValues));
    }
    /// <summary>
    /// Who made the version an update writes, as the store holds it: an update stores the meta its node carries, which a
    /// node made from an object (an update after an insert in one transaction, say) has none of.
    /// </summary>
    static Guid createdByOf(INodeData stored, INodeData written) {
        if (stored is NodeDataRevisions revisions) {
            var key = (written.Meta ?? IInnerNodeMeta.Empty).RevisionKey;
            return revisions.Revisions.FirstOrDefault(r => r.RevisionKey == key)?.Meta?.CreatedBy ?? Guid.Empty;
        }
        return stored.Meta?.CreatedBy ?? Guid.Empty;
    }
    // the common case, both ends given as guids, resolves both under one guid store lock
    static void resolveEnds(DataStoreLocal db, RelationAction a, out int source, out int target) {
        if (a.Source == 0 && a.Target == 0) {
            db._guids.GetIds(a.SourceGuid, a.TargetGuid, out source, out target);
        } else {
            source = a.Source != 0 ? a.Source : db._guids.GetId(a.SourceGuid);
            target = a.Target != 0 ? a.Target : db._guids.GetId(a.TargetGuid);
        }
    }
    IEnumerable<PrimitiveActionBase> toPrimitiveActions(DataStoreLocal db, RelationAction a, List<KeyValuePair<TaskData, string?>> newTasks) {
        if (a.Operation == RelationOperation.Add) {
            resolveEnds(db, a, out var source, out var target);
            var date = a.ChangeUtc > default(DateTime) ? a.ChangeUtc : DateTime.UtcNow;
            var operation = PrimitiveOperation.Add;
            if (!_lastResultingOperation.HasValue) _lastResultingOperation = ResultingOperation.AddedRelation;
            yield return new PrimitiveRelationAction(operation, a.RelationId, source, target, date);
        } else if (a.Operation == RelationOperation.Remove) {
            resolveEnds(db, a, out var source, out var target);
            var date = a.ChangeUtc > default(DateTime) ? a.ChangeUtc : DateTime.UtcNow;
            var operation = PrimitiveOperation.Remove;
            if (!_lastResultingOperation.HasValue) _lastResultingOperation = ResultingOperation.RemovedRelation;
            yield return new PrimitiveRelationAction(operation, a.RelationId, source, target, date);
        } else if (a.Operation == RelationOperation.Set) {
            var source = a.Source != 0 ? a.Source : db._guids.GetId(a.SourceGuid);
            var target = a.Target != 0 ? a.Target : db._guids.GetId(a.TargetGuid);
            var r = db._definition.Relations[a.RelationId];
            if (r.Contains(source, target)) yield break; // nothing to do
            // NB: important to not use "yield return" here as the values of the relation will change during the loop
            List<PrimitiveRelationAction> _relRemoveOperations = [];
            if (!_lastResultingOperation.HasValue) _lastResultingOperation = ResultingOperation.SetRelation;
            foreach (var rel in r.GetOtherRelationsThatNeedsToRemovedBeforeAdd(source, target)) {
                _relRemoveOperations.Add(new(PrimitiveOperation.Remove, a.RelationId, rel.Source, rel.Target, a.ChangeUtc));
            }
            foreach (var ra in _relRemoveOperations) yield return ra;
            yield return new PrimitiveRelationAction(PrimitiveOperation.Add, a.RelationId, source, target, a.ChangeUtc);
        } else if (a.Operation == RelationOperation.Clear) {
            // if id is set use it, if guid is set look up uid, if empty return 0, indicating not given
            var source = a.Source != 0 ? a.Source : (a.SourceGuid != Guid.Empty ? db._guids.GetId(a.SourceGuid) : 0);
            var target = a.Target != 0 ? a.Target : (a.TargetGuid != Guid.Empty ? db._guids.GetId(a.TargetGuid) : 0);
            var relation = db._definition.Relations[a.RelationId];
            if (source != 0 && target != 0) {
                if (!relation.Contains(source, target)) yield break; // nothing to do
                if (!_lastResultingOperation.HasValue) _lastResultingOperation = ResultingOperation.RemovedRelation;
                yield return new PrimitiveRelationAction(PrimitiveOperation.Remove, a.RelationId, source, target, a.ChangeUtc);
            } else if (source == 0 && target != 0) { // remove all relations to target
                foreach (var r in relation.Values) { // remove all relations to target
                    if (r.Target == target) {
                        if (!_lastResultingOperation.HasValue) _lastResultingOperation = ResultingOperation.RemovedAllRelationsToTarget;
                        yield return new PrimitiveRelationAction(PrimitiveOperation.Remove, a.RelationId, r.Source, r.Target, a.ChangeUtc);
                    }
                }
            } else if (source != 0 && target == 0) { // remove all relations from source
                foreach (var r in relation.Values) { // remove all relations from source
                    if (r.Source == source) {
                        if (!_lastResultingOperation.HasValue) _lastResultingOperation = ResultingOperation.RemovedAllRelationsFromSource;
                        yield return new PrimitiveRelationAction(PrimitiveOperation.Remove, a.RelationId, r.Source, r.Target, a.ChangeUtc);
                    }
                }
            } else { // source == 0 && target == 0 // remove all relations
                // NB: these Clear loops enumerate relation.Values (a live Dictionary) while each yielded
                // Remove executes immediately and mutates that dictionary. This is only safe because
                // .NET Core 3.0+ guarantees Dictionary.Remove does not invalidate enumerators.
                foreach (var r in relation.Values) { // remove all relations
                    if (!_lastResultingOperation.HasValue) _lastResultingOperation = ResultingOperation.RemovedAllRelations;
                    yield return new PrimitiveRelationAction(PrimitiveOperation.Remove, a.RelationId, r.Source, r.Target, a.ChangeUtc);
                }
            }
        } else if (a.Operation is RelationOperation.MoveOffset or RelationOperation.MoveToTop or RelationOperation.MoveToBottom
            or RelationOperation.MoveBefore or RelationOperation.MoveAfter or RelationOperation.SetOrder) {
            foreach (var move in toMovePrimitiveActions(db, a)) yield return move;
        } else {
            throw new NotImplementedException();
        }
    }
    IEnumerable<PrimitiveActionBase> toMovePrimitiveActions(DataStoreLocal db, RelationAction a) {
        var owner = a.Owner != 0 ? a.Owner : db._guids.GetId(a.OwnerGuid);
        List<int> items = [];
        if (a.Items != null) items.AddRange(a.Items);
        if (a.ItemGuids != null) items.AddRange(a.ItemGuids.Select(db._guids.GetId));
        if (items.Count == 0) yield break; // nothing to move
        var r = db._definition.Relations[a.RelationId];
        var dir = a.ReorderSourcesOfTarget;
        var current = r.GetRelated(owner, dir).Enumerate().ToList();
        var currentSet = new HashSet<int>(current);
        var selected = new HashSet<int>(items);
        if (selected.Count != items.Count) throw new ExceptionWithoutIntegrityLoss($"Duplicate items given when reordering relation {r.Model}. ");
        foreach (var id in items) {
            if (!currentSet.Contains(id)) throw new ExceptionWithoutIntegrityLoss($"Unable to reorder relation {r.Model}. Item {id} is not related to {owner}. ");
        }
        List<int> desired;
        switch (a.Operation) {
            case RelationOperation.MoveOffset:
                if (a.Offset == 0) yield break;
                desired = RelationOrderUtils.MoveByOffset(current, selected, a.Offset);
                break;
            case RelationOperation.MoveToTop:
                desired = RelationOrderUtils.MoveToEdge(current, selected, top: true);
                break;
            case RelationOperation.MoveToBottom:
                desired = RelationOrderUtils.MoveToEdge(current, selected, top: false);
                break;
            case RelationOperation.MoveBefore:
            case RelationOperation.MoveAfter: {
                    var anchor = a.Anchor != 0 ? a.Anchor : db._guids.GetId(a.AnchorGuid);
                    if (!currentSet.Contains(anchor)) throw new ExceptionWithoutIntegrityLoss($"Unable to reorder relation {r.Model}. Anchor {anchor} is not related to {owner}. ");
                    if (selected.Contains(anchor)) throw new ExceptionWithoutIntegrityLoss($"Unable to reorder relation {r.Model}. Anchor {anchor} cannot be one of the moved items. ");
                    desired = RelationOrderUtils.MoveRelativeToAnchor(current, selected, anchor, after: a.Operation == RelationOperation.MoveAfter);
                    break;
                }
            case RelationOperation.SetOrder:
                if (items.Count != current.Count) throw new ExceptionWithoutIntegrityLoss($"Unable to set order of relation {r.Model}. {items.Count} items given but {current.Count} are related to {owner}. ");
                desired = items; // membership already validated above, and counts match, so items is a permutation of current
                break;
            default:
                throw new NotImplementedException();
        }
        foreach (var (moved, fromIndex, toIndex) in RelationOrderUtils.DiffToMoves(current, desired)) {
            if (!_lastResultingOperation.HasValue) _lastResultingOperation = ResultingOperation.MovedRelation;
            yield return new PrimitiveRelationReorderAction(a.RelationId, owner, moved, dir, fromIndex, toIndex);
        }
    }
    // revisions named are written whatever the context reads: the index tasks run in one that reads no version of a
    // node whose versions are all in cultures. A revision gone since is passed over, as a node gone is.
    static IEnumerable<INodeDataExternal> revisionsNamed(IEnumerable<INodeDataInternal> nodes, Guid[] revisionIds) {
        foreach (var node in nodes) {
            if (node is not NodeDataRevisions held) continue;
            foreach (var revision in held.Revisions) if (revisionIds.Contains(revision.RevisionId)) yield return revision;
        }
    }
    // The inner node a write by path goes into. Not a mirror, nor through one: a mirror holds nothing of its own, and
    // what it shows is written in the node it names.
    static INodeData innerToWrite(INodeDataExternal root, Relatude.DB.Common.NodePath path) {
        INodeData node = root;
        foreach (var step in path.Path) {
            if (!node.TryGetValue(step.ParentPropertyId, out var v) || v is not IInnerNodeDataMap map || !map.TryGetById(step.InnerNodeId, out var inner)) {
                throw new Exception($"Inner node not found for path {path.NodeKey} and root node {root.Id}. ");
            }
            if (inner.MirrorOf is { } shown) {
                throw new ValueConstraintException("The inner node " + inner.Id + " of node " + root.Id + " is a mirror: it shows the content of node "
                    + shown.NodePath.NodeKey.Guid + " and holds none of its own. Write to that node instead. ", step.ParentPropertyId);
            }
            node = inner;
        }
        return node;
    }
    IEnumerable<PrimitiveActionBase> toPrimitiveActions(DataStoreLocal db, NodePropertyAction a, bool transformValues, List<KeyValuePair<TaskData, string?>> newTasks, QueryContext ctx) {
        List<int> uints = [];
        if (a.PropertyPath != null) {  // temporary fix, look more at this later, what abou multiple props, what about copy inner outer etc.. (CopyExternal_>CopyInner)
            if (a.Values == null) throw new("Value cannot be null if updating a property. ");
            var key = a.PropertyPath.NodePath.NodeKey;
            var rootNode = db.GetToWrite(key, ctx);
            rootNode = rootNode.CopyExternal(); // make it non readonly
            var innerNode = innerToWrite(rootNode, a.PropertyPath.NodePath);
            innerNode.AddOrUpdate(a.PropertyPath.PropertyId, a.Values[0]);
            if (!_lastResultingOperation.HasValue) _lastResultingOperation = ResultingOperation.ChangedProperty;
            var actions = toPrimitiveActions(db, NodeAction.ForceUpdate(rootNode), transformValues, newTasks, a.PropertyIds);
            foreach (var action in actions) yield return action;
            yield break;
        }
        if (a is NodeFileCopyAction { To.NodePath.Path.Length: > 0 } toInner) {
            // into an inner node: written through the node holding it, as a property path is
            if (toInner.Resolved == null) yield break;
            var holder = db.GetToWrite(toInner.To.NodePath.NodeKey, ctx).CopyExternal();
            innerToWrite(holder, toInner.To.NodePath).AddOrUpdate(toInner.To.PropertyId, toInner.Resolved);
            if (!_lastResultingOperation.HasValue) _lastResultingOperation = ResultingOperation.ChangedProperty;
            foreach (var action in toPrimitiveActions(db, NodeAction.ForceUpdate(holder), transformValues, newTasks, [])) yield return action;
            yield break;
        }
        if (a.NodeIds != null) uints.AddRange(a.NodeIds);
        if (a.NodeGuids != null) uints.AddRange(a.NodeGuids.Select(db._guids.GetId));
        if (a.TypeId != null) {
            if (uints.Count > 0) throw new("Cannot update property for multiple nodes and a type. ");
            uints.AddRange(db._definition.GetAllIdsForType(a.TypeId.Value, ctx).Enumerate());
        }
        // ignore nodes that does not exist, copy to avoid changing original node in case of error:
        var nodesInner = db._nodes.Get([.. uints.Where(db._nodes.Contains)]).Select(n => n.CopyInternal());
        var nodesOuter = a.RevisionIds is { Length: > 0 } named ? revisionsNamed(nodesInner, named) : db.ToOuter(nodesInner, ctx);
        foreach (var node in nodesOuter) {
            switch (a.Operation) {
                case NodePropertyOperation.ForceUpdate: {
                        if (a.Values == null) throw new("Value cannot be null if updating a property. ");
                        for (var i = 0; i < a.PropertyIds.Length; i++) {
                            node.AddOrUpdate(a.PropertyIds[i], a.Values[i]);
                        }
                        if (!_lastResultingOperation.HasValue) _lastResultingOperation = ResultingOperation.ChangedProperty;
                        var actions = toPrimitiveActions(db, NodeAction.ForceUpdate(node), transformValues, newTasks, a.PropertyIds);
                        foreach (var action in actions) yield return action;
                        break; // continue with next node
                    }
                case NodePropertyOperation.UpdateIfDifferent: {
                        if (a.Values == null) throw new("Value cannot be null if ensuring a property. ");
                        bool anyChanged = false;
                        for (var i = 0; i < a.PropertyIds.Length; i++) {
                            var propDef = db._definition.Properties[a.PropertyIds[i]];
                            var isMissingOrIsDifferent = !node.TryGetValue(a.PropertyIds[i], out var existingValue)
                                || !propDef.ForceValueType(a.Values[i], out _).Equals(propDef.ForceValueType(existingValue, out _));
                            if (isMissingOrIsDifferent) {
                                node.AddOrUpdate(a.PropertyIds[i], a.Values[i]);
                                anyChanged = true;
                            }
                        }
                        if (anyChanged) { // nothing changed, so no need to update
                            if (!_lastResultingOperation.HasValue) _lastResultingOperation = ResultingOperation.ChangedProperty;
                            var actions = toPrimitiveActions(db, NodeAction.ForceUpdate(node), transformValues, newTasks, a.PropertyIds);
                            foreach (var action in actions) yield return action;
                        }
                        break; // continue with next node
                    }
                case NodePropertyOperation.Reset: {
                        for (var i = 0; i < a.PropertyIds.Length; i++) {
                            node.RemoveIfPresent(a.PropertyIds[i]);
                        }
                        if (!_lastResultingOperation.HasValue) _lastResultingOperation = ResultingOperation.ChangedProperty;
                        var actions = toPrimitiveActions(db, NodeAction.ForceUpdate(node), transformValues, newTasks, a.PropertyIds, a.PropertyIds);
                        foreach (var action in actions) yield return action;
                        break; // continue with next node
                    }
                case NodePropertyOperation.Add: {
                        if (a.Values == null) throw new("Value cannot be null if adding to a property. ");
                        for (var i = 0; i < a.PropertyIds.Length; i++) {
                            var propDef = db._definition.Properties[a.PropertyIds[i]];
                            if (node.TryGetValue(a.PropertyIds[i], out var oldValue)) {
                                node.AddOrUpdate(a.PropertyIds[i], UtilsMath.Add(propDef.Model, oldValue, a.Values[i]));
                            } else {
                                node.AddOrUpdate(a.PropertyIds[i], a.Values[i]);
                            }
                        }
                        if (!_lastResultingOperation.HasValue) _lastResultingOperation = ResultingOperation.ChangedProperty;
                        var actions = toPrimitiveActions(db, NodeAction.ForceUpdate(node), transformValues, newTasks, a.PropertyIds);
                        foreach (var action in actions) yield return action;
                        break; // continue with next node
                    }
                case NodePropertyOperation.CopyFile: {
                        // the value the store resolved before the transaction (resolveFileCopiesAsync); none when the source held no file
                        if (a is not NodeFileCopyAction copy || copy.Resolved == null) break;
                        node.AddOrUpdate(a.PropertyIds[0], copy.Resolved);
                        if (!_lastResultingOperation.HasValue) _lastResultingOperation = ResultingOperation.ChangedProperty;
                        var actions = toPrimitiveActions(db, NodeAction.ForceUpdate(node), transformValues, newTasks, a.PropertyIds);
                        foreach (var action in actions) yield return action;
                        break; // continue with next node
                    }
                case NodePropertyOperation.Multiply: {
                        if (a.Values == null) throw new("Value cannot be null if adding to a property. ");
                        for (var i = 0; i < a.PropertyIds.Length; i++) {
                            var propDef = db._definition.Properties[a.PropertyIds[i]];
                            if (node.TryGetValue(a.PropertyIds[i], out var oldValue)) {
                                node.AddOrUpdate(a.PropertyIds[i], UtilsMath.Multiply(propDef.Model, oldValue, a.Values[i]));
                            } else {
                                node.AddOrUpdate(a.PropertyIds[i], a.Values[i]);
                            }
                        }
                        if (!_lastResultingOperation.HasValue) _lastResultingOperation = ResultingOperation.ChangedProperty;
                        var actions = toPrimitiveActions(db, NodeAction.ForceUpdate(node), transformValues, newTasks, a.PropertyIds);
                        foreach (var action in actions) yield return action;
                        break; // continue with next node
                    }
                default:
                    throw new NotImplementedException();
            }
        }
    }
    /// <summary>
    /// Each node's address (and auto-address flag) written as a property update, in the order given, while the URL system
    /// is in an address batch for the action: a node whose parent got its address earlier in it is checked against its
    /// siblings alone (UrlSystem.BeginAddressBatch).
    /// </summary>
    IEnumerable<PrimitiveActionBase> toPrimitiveActions(DataStoreLocal db, NodeAddressesAction a, bool transformValues, List<KeyValuePair<TaskData, string?>> newTasks, QueryContext ctx) {
        db._urls.BeginAddressBatch(a.Nodes.Select(n => n.Node));
        if (a.Recheck) {
            foreach (var (node, _, _) in a.Nodes) {
                foreach (var primitive in recheckAddresses(db, node)) yield return primitive;
            }
            db._urls.EndAddressBatch();
            yield break;
        }
        foreach (var (node, address, auto) in a.Nodes) {
            List<Guid> ids = [];
            List<object> values = [];
            if (auto is bool on) {
                ids.Add(NodeConstants.SystemAutoAddressPropertyId);
                values.Add(on);
            }
            if (address != null) {
                ids.Add(NodeConstants.SystemAddressPropertyId);
                values.Add(address);
            }
            if (ids.Count == 0) continue;
            var update = new NodePropertyAction(NodePropertyOperation.ForceUpdate, null, [node], null, null, [.. ids], [.. values]);
            foreach (var primitive in toPrimitiveActions(db, update, transformValues, newTasks, ctx)) yield return primitive;
        }
        db._urls.EndAddressBatch(); // and executeActions ends it, however the transaction ends
    }
    /// <summary>
    /// A node's addresses checked again where it now is (TransactionData.CheckAddresses): in every culture it has a
    /// version in, the address its URL there is made of is normalized and made unique, and the node is registered as
    /// it is. Whatever context the transaction has: a move changes the URL of every version. A node whose addresses
    /// all hold is not written, only registered, which puts right a registry that had fallen behind it.
    /// </summary>
    IEnumerable<PrimitiveActionBase> recheckAddresses(DataStoreLocal db, Guid nodeId) {
        if (!db._guids.TryGetId(nodeId, out int id) || !db._nodes.TryGet(id, out var stored, out _)) yield break; // gone since
        var node = stored.CopyInternal();
        if (!db._urls.RegisterNodeAtCommit(node, Web.UrlSystem.UrlVersions(node))) yield break;
        if (!_lastResultingOperation.HasValue) _lastResultingOperation = ResultingOperation.UpdateNode;
        db.ExpectReplacementOf(stored.__Id);
        yield return new PrimitiveNodeAction(PrimitiveOperation.Remove, stored);
        yield return new PrimitiveNodeAction(PrimitiveOperation.Add, node);
    }
    IEnumerable<PrimitiveActionBase> toPrimitiveActions(DataStoreLocal db, NodePropertyValidation a, List<KeyValuePair<TaskData, string?>> newTasks) {
        List<int> uints = [];
        if (a.NodeIds != null) uints.AddRange(a.NodeIds);
        if (a.NodeGuids != null) uints.AddRange(a.NodeGuids.Select(db._guids.GetId));
        var propDef = db._definition.Properties[a.PropertyId];
        var nodes = db._nodes.Get(uints.ToArray());
        foreach (var node in nodes) {
            var value = node.TryGetValue(a.PropertyId, out var v) ? v : db.Datamodel.NodeTypes[node.NodeType].GetDefaultValue(propDef.Model);
            if (!propDef.SatisfyValueRequirement(value, a.Value!, a.Requirement)) {
                throw new("Node with id " + node.Id + " does not satisfy the requirement for property " + propDef.CodeName + ". ");
            }
        }
        yield break;
    }
    // A revision goes only in a culture there is (or none). One in a culture made after it would change where its node
    // falls back to when the culture was made, and with it what the node has put in the indexes (Definition.IteratePropertyIndexes).
    static Guid existingCulture(DataStoreLocal db, Guid cultureId) {
        if (cultureId != Guid.Empty && !db._nativeModelStore.IsCulture(cultureId)) throw new Exception("There is no culture with the id " + cultureId + ". ");
        return cultureId;
    }
    // A node's versions are all neutral or all in cultures, never both: a neutral version is what every culture without
    // one of its own reads, so beside versions in cultures it would answer for some cultures and not for others. A version
    // put in a culture takes the node's neutral ones with it when the node had no culture (the node is given its first),
    // and a version made neutral is refused while the node has others in cultures: the whole node moves to no culture
    // (ChangeRevisionCulture without a revision id). Nodes stored with both before the rule are read as they are.
    static NodeDataRevision[] withVersionIn(DataStoreLocal db, Guid nodeId, NodeDataRevision[] others, Guid cultureId, List<KeyValuePair<TaskData, string?>> newTasks, Guid writer) {
        if (cultureId == Guid.Empty) {
            if (others.Any(r => r.CultureId != Guid.Empty)) throw new Exception("Node " + nodeId + " has versions in cultures, so none of its versions can be neutral: a node's versions are all neutral or all in cultures. Move the whole node to no culture instead. ");
            return others;
        }
        if (others.Any(r => r.CultureId != Guid.Empty)) return others;
        return [.. others.Select(r => inCulture(db, r, cultureId, newTasks, writer))];
    }
    static NodeDataRevision inCulture(DataStoreLocal db, NodeDataRevision rev, Guid cultureId, List<KeyValuePair<TaskData, string?>> newTasks, Guid writer) {
        if (rev.CultureId == cultureId) return rev;
        var moved = rev.CopyAndChangeMeta(IInnerNodeMeta.ChangeWriter(IInnerNodeMeta.ChangeCulture(rev.Meta, cultureId), writer, rev.Meta?.CreatedBy ?? Guid.Empty));
        // the text of related nodes is taken in the revision's culture (UtilsText)
        if (moved.RevisionType == RevisionType.Published) Utils.EnsureOrQueueIndex(db, moved, null, newTasks);
        return moved;
    }
    static Guid cultureOf(DataStoreLocal db, NodeRevisionAction a, string verb) {
        if (a.CultureId != null) return existingCulture(db, a.CultureId.Value);
        if (a.CultureCode == string.Empty) return Guid.Empty;
        if (a.CultureCode != null) {
            if (!db._nativeModelStore.TryGetCultureId(a.CultureCode, out var cultureId)) throw new Exception("Culture with code " + a.CultureCode + " does not exist, cannot " + verb + ". ");
            return cultureId;
        }
        throw new Exception("Culture must be given to " + verb + ". ");
    }
    /// <summary>
    /// The version whose address is the node's URL in the culture (RevisionUtil.UrlRevision), to be checked: all of it
    /// when no version is named, else only when it is the one named, as any other was checked when it became so.
    /// </summary>
    static INodeData[] urlVersionIn(NodeDataRevisions node, Guid cultureId, NodeDataRevision? only) {
        var version = RevisionUtil.UrlRevision(node.Revisions, cultureId);
        return version == null || (only != null && !ReferenceEquals(version, only)) ? [] : [version];
    }
    // A revision published by one of these actions has its text made again: the text index task makes it for published
    // revisions alone, so one that was not published carries the text its source had when it was made, whatever was
    // saved in it since (unless indexing is instant)
    IEnumerable<PrimitiveActionBase> toPrimitiveActions(DataStoreLocal db, NodeRevisionAction a, bool transformValues, QueryContext key, List<KeyValuePair<TaskData, string?>> newTasks) {
        const bool _forgivingRevisionActions = true;
        int nodeId = db._guids.ValidateAndReturnIntId(a.NodeIdKey);
        if (!db._nodes.TryGet(nodeId, out var existingNode, out _)) throw new Exception("Node with id " + a.NodeIdKey + " does not exist, cannot perform revision action. ");
        // the actions that make a node with versions; taking them away (DisableRevisions) repairs one stored before
        if (a.Operation is NodeRevisionOperation.EnableRevisions or NodeRevisionOperation.CreateRevision && existingNode is not NodeDataRevisions) ensureNoVersions(db, existingNode.NodeType);
        switch (a.Operation) {
            case NodeRevisionOperation.EnableRevisions: {
                    if (existingNode is NodeData nd) {
                        int revisionType = (int)(a.RevisionType ?? RevisionType.Published);
                        var revisionId = a.RevisionId ?? Guid.NewGuid();
                        var rev = nd.CopyAndConvertToNodeDataRevision(IInnerNodeMeta.ChangeRevision(nd.Meta, revisionType), revisionId);
                        yield return new PrimitiveNodeAction(PrimitiveOperation.Remove, existingNode);
                        var newNode = new NodeDataRevisions(nd.Id, nd.__Id, nd.NodeType, [rev]);
                        yield return new PrimitiveNodeAction(PrimitiveOperation.Add, newNode);
                    } else if (existingNode is NodeDataRevisions) {
                        if (!_forgivingRevisionActions) throw new Exception("Cannot enable revisions for node with id " + a.NodeIdKey + " because it is already enabled. ");
                    }
                }
                break;
            case NodeRevisionOperation.DisableRevisions: {
                    if (existingNode is NodeDataRevisions revs) {
                        if (a.RevisionId == null && revs.Revisions.Length > 1) throw new Exception("RevisionId must be given to disable revisions if there are multiple revisions, to determine which revision to keep. ");
                        var revisionToKeep = revs.Revisions.FirstOrDefault(r => r.RevisionId == a.RevisionId);
                        if (revs.Revisions.Length == 1) revisionToKeep = revs.Revisions[0]; // if there is only one revision, we can keep that one even if no revision id is given
                        if (revisionToKeep == null) throw new Exception("Revision with id " + a.RevisionId + " does not exist, cannot disable revisions. ");
                        var newNode = revisionToKeep.CopyAndConvertToNodeData();
                        db._urls.RegisterNodeAtCommit(newNode, [newNode]); // the version kept is the node now, published: its URL is checked
                        yield return new PrimitiveNodeAction(PrimitiveOperation.Remove, existingNode);
                        if (revisionToKeep.RevisionType != RevisionType.Published) Utils.EnsureOrQueueIndex(db, newNode, null, newTasks); // published now
                        yield return new PrimitiveNodeAction(PrimitiveOperation.Add, newNode);
                    } else if (existingNode is NodeData) {
                        if (!_forgivingRevisionActions) throw new Exception("Cannot disable revisions for node with id " + a.NodeIdKey + " because it is not of type NodeDataRevisions. ");
                    } else {
                        if (!_forgivingRevisionActions) throw new Exception("Unexpected node data type for node with id " + a.NodeIdKey + " when disabling revisions. ");
                    }
                }
                break;
            case NodeRevisionOperation.CreateRevision: {
                    var sourceRevisionId = a.SourceRevisionId;

                    Guid cultureId = Guid.Empty;
                    if (a.CultureId != null) {
                        cultureId = existingCulture(db, a.CultureId.Value);
                    } else if (a.CultureCode == string.Empty) {
                        cultureId = Guid.Empty;
                    } else if (a.CultureCode != null) {
                        if (!db._nativeModelStore.TryGetCultureId(a.CultureCode, out cultureId)) {
                            throw new Exception("Culture with code " + a.CultureCode + " does not exist, cannot determine culture for new revision. ");
                        }
                    }

                    if (existingNode is not NodeDataRevisions revs) {
                        if (!_forgivingRevisionActions) throw new Exception("Cannot create revision for node with id " + a.NodeIdKey + " because revisions are not enabled for this node. ");
                        if (sourceRevisionId == null || sourceRevisionId == Guid.Empty) sourceRevisionId = Guid.NewGuid();
                        var enableAction = NodeRevisionAction.EnableRevisions(a.NodeIdKey, sourceRevisionId);
                        foreach (var subAction in toPrimitiveActions(db, enableAction, transformValues, key, newTasks)) yield return subAction;
                        existingNode = db._nodes.Get(nodeId, out _); // get the newly created revisions node
                        existingNode = existingNode.CopyInternal();
                        revs = existingNode as NodeDataRevisions ?? throw new Exception("Failed to enable revisions for node with id " + a.NodeIdKey + ", cannot create revision. ");
                    }
                    if (a.RevisionId == null) throw new Exception("RevisionId must be given to create a new revision. ");
                    if (sourceRevisionId == null || sourceRevisionId == Guid.Empty) {
                        if (revs.Revisions.Length > 1) {
                            throw new Exception("SourceRevisionId must be given to create a new revision when there are multiple existing revisions, to determine which revision to copy. ");
                        } else {
                            sourceRevisionId = revs.Revisions[0].RevisionId; // if there is only one revision, we can use that one as source even if no source revision id is given
                        }
                    }
                    if (sourceRevisionId == a.RevisionId) throw new Exception("SourceRevisionId cannot be the same as the new revision id. ");
                    var sourceRevision = revs.Revisions.FirstOrDefault(r => r.RevisionId == sourceRevisionId);
                    if (sourceRevision == null) throw new Exception("Revision with id " + a.SourceRevisionId + " does not exist, cannot create revision. ");
                    if (a.RevisionType == null) throw new Exception("RevisionType must be given to create a new revision. ");
                    var cultureGiven = a.CultureId != null || a.CultureCode != null;
                    if (!cultureGiven) cultureId = sourceRevision.CultureId; // none given: the source's culture
                    // the node's first culture: its neutral versions go into it too, its published one with them
                    var existing = withVersionIn(db, revs.Id, revs.Revisions, cultureId, newTasks, _writer);
                    if (a.RevisionType == RevisionType.Published && existing != revs.Revisions && existing.Any(r => r.RevisionType == RevisionType.Published)) {
                        throw new Exception("Node " + revs.Id + " has a published neutral version, which goes into the culture with its other versions, as a node's versions are all neutral or all in cultures: make the new version a draft and publish it over that one. ");
                    }
                    int revisionKey = RevisionUtil.CreateNewRevisionKey(a.RevisionType.Value, cultureId, existing);
                    var newMeta = IInnerNodeMeta.ChangeRevision(sourceRevision.Meta, revisionKey);
                    if (cultureGiven && (newMeta?.CultureId ?? Guid.Empty) != cultureId) newMeta = IInnerNodeMeta.ChangeCulture(newMeta, cultureId);
                    NodeDataRevision newRev = sourceRevision.CopyAndChangeMetaAndRevisionId(newMeta, a.RevisionId.Value);
                    newRev.SetChangedUtc(DateTime.UtcNow); // made now, of the source's values
                    newRev.SetWriter(_writer, _writer);
                    if (a.RevisionType == RevisionType.Published && newRev.AutoAddress && firstPublication(existing, newRev)) newRev.AutoAddress = false;
                    if (a.RevisionType == RevisionType.Published) Utils.EnsureOrQueueIndex(db, newRev, null, newTasks); // published now
                    NodeDataRevision[] newRevs = [.. existing, newRev];
                    var newNode = new NodeDataRevisions(revs.Id, revs.__Id, revs.NodeType, newRevs);
                    // a version that is the node's in its culture from now on (published, or the first there) has the
                    // URL: checked before the node is taken out, while the URL manager can still read where it is
                    db._urls.RegisterNodeAtCommit(newNode, urlVersionIn(newNode, newRev.CultureId, newRev));
                    yield return new PrimitiveNodeAction(PrimitiveOperation.Remove, existingNode);
                    yield return new PrimitiveNodeAction(PrimitiveOperation.Add, newNode);
                }
                break;
            case NodeRevisionOperation.DeleteRevision: {
                    if (existingNode is not NodeDataRevisions revs) throw new Exception("Cannot delete revision for node with id " + a.NodeIdKey + " because revisions are not enabled for this node. Enable revisions first if you want to delete a revision. ");
                    if (a.RevisionId == null) throw new Exception("RevisionId must be given to delete a revision. ");
                    var posOfRevToDelete = revs.Revisions.ToList().FindIndex(r => r.RevisionId == a.RevisionId);
                    if (posOfRevToDelete == -1 && _forgivingRevisionActions) yield break; // if forgiving, ignore if revision to delete does not exist
                    if (posOfRevToDelete == -1) throw new Exception("Revision with id " + a.RevisionId + " does not exist, cannot delete revision. ");
                    if (revs.Revisions.Length == 1) throw new Exception("Cannot delete the last revision for node with id " + a.NodeIdKey + ". ");
                    var newRevs = revs.Revisions.Where((r, i) => i != posOfRevToDelete).ToArray();
                    var newNode = new NodeDataRevisions(revs.Id, revs.__Id, revs.NodeType, newRevs);
                    db._urls.RegisterNodeAtCommit(newNode, []); // the address of the version deleted goes with it
                    yield return new PrimitiveNodeAction(PrimitiveOperation.Remove, existingNode);
                    yield return new PrimitiveNodeAction(PrimitiveOperation.Add, newNode);
                }
                break;
            case NodeRevisionOperation.ChangeRevisionType: {
                    if (existingNode is not NodeDataRevisions revs) throw new Exception("Cannot change revision type for node with id " + a.NodeIdKey + " because revisions are not enabled for this node. Enable revisions first if you want to change revision type. ");
                    if (a.RevisionId == null) throw new Exception("RevisionId must be given to change revision type. ");
                    var posOfRevToChange = revs.Revisions.ToList().FindIndex(r => r.RevisionId == a.RevisionId);
                    if (posOfRevToChange == -1) throw new Exception("Revision with id " + a.RevisionId + " does not exist, cannot change revision type. ");
                    var revToChange = revs.Revisions[posOfRevToChange];
                    if (a.RevisionType == null) throw new Exception("RevisionType must be given to change revision type. ");
                    if (revToChange.RevisionType == a.RevisionType.Value) yield break; // nothing to do if revision type is the same    
                    Guid cultureId = Guid.Empty;
                    if (revToChange.Meta != null) cultureId = revToChange.Meta.CultureId;
                    var newKey = RevisionUtil.CreateNewRevisionKey(a.RevisionType.Value, cultureId, revs.Revisions); // validate that the new revision type can be used with the existing revisions, will throw if not valid
                    // published or unpublished by the writer: the history shows it as a step of its own
                    var newMeta = IInnerNodeMeta.ChangeWriter(IInnerNodeMeta.ChangeRevision(revToChange.Meta, newKey), _writer, revToChange.Meta?.CreatedBy ?? Guid.Empty);
                    var newRev = revToChange.CopyAndChangeMeta(newMeta);
                    // first published, its address is a URL from now on: it no longer follows the name (followName)
                    if (a.RevisionType == RevisionType.Published && newRev.AutoAddress && firstPublication(revs.Revisions, revToChange)) newRev.AutoAddress = false;
                    if (a.RevisionType == RevisionType.Published) Utils.EnsureOrQueueIndex(db, newRev, null, newTasks); // published now
                    var newRevs = revs.Revisions.ToArray();
                    newRevs[posOfRevToChange] = newRev;
                    // published, the revision's values are its culture's alone: the other cultures keep theirs
                    var newNode = new NodeDataRevisions(revs.Id, revs.__Id, revs.NodeType, newRevs);
                    // published, its address goes live: its URL is made unique now, whatever it was given as a draft,
                    // when drafts are not what readers reach. Any other change only says whose address the culture's is
                    db._urls.RegisterNodeAtCommit(newNode, a.RevisionType == RevisionType.Published ? [newRev] : []);
                    yield return new PrimitiveNodeAction(PrimitiveOperation.Remove, existingNode);
                    yield return new PrimitiveNodeAction(PrimitiveOperation.Add, newNode);
                }
                break;
            case NodeRevisionOperation.ChangeRevisionCulture: {
                    var cultureId = cultureOf(db, a, "change revision culture");
                    if (a.RevisionId == null) { // the whole node, all its versions: how a node goes to no culture, or is put in its first
                        INodeDataInternal newNode;
                        if (existingNode is NodeDataRevisions all) {
                            if (all.Revisions.All(r => r.CultureId == cultureId)) yield break;
                            if (all.Revisions.Count(r => r.RevisionType == RevisionType.Published) > 1) {
                                throw new Exception("Node " + all.Id + " is published in more than one culture, and a culture has one published version: unpublish all but one before moving the node. ");
                            }
                            newNode = new NodeDataRevisions(all.Id, all.__Id, all.NodeType, [.. all.Revisions.Select(r => inCulture(db, r, cultureId, newTasks, _writer))]);
                        } else if (existingNode is NodeData plain) {
                            if ((plain.Meta?.CultureId ?? Guid.Empty) == cultureId) yield break;
                            newNode = plain.CopyAndChangeMeta(IInnerNodeMeta.ChangeWriter(IInnerNodeMeta.ChangeCulture(plain.Meta, cultureId), _writer, plain.Meta?.CreatedBy ?? Guid.Empty));
                            Utils.EnsureOrQueueIndex(db, newNode, null, newTasks);
                        } else {
                            throw new Exception("Unexpected node data type for node with id " + a.NodeIdKey + " when changing its culture. ");
                        }
                        // in another culture the pages above it may have other addresses, and so its URL be another
                        db._urls.RegisterNodeAtCommit(newNode, Web.UrlSystem.UrlVersions(newNode));
                        yield return new PrimitiveNodeAction(PrimitiveOperation.Remove, existingNode);
                        yield return new PrimitiveNodeAction(PrimitiveOperation.Add, newNode);
                        break;
                    }
                    if (existingNode is not NodeDataRevisions revs) throw new Exception("Cannot change revision culture for node with id " + a.NodeIdKey + " because revisions are not enabled for this node. Enable revisions first if you want to change revision culture. ");
                    var posOfRevToChange = revs.Revisions.ToList().FindIndex(r => r.RevisionId == a.RevisionId);
                    if (posOfRevToChange == -1) throw new Exception("Revision with id " + a.RevisionId + " does not exist, cannot change revision culture. ");
                    var revToChange = revs.Revisions[posOfRevToChange];
                    if (revToChange.CultureId == cultureId) yield break; // nothing to do if culture is the same
                    var newRev = inCulture(db, revToChange, cultureId, newTasks, _writer);
                    // the node's first culture: its other versions go into it too
                    var others = withVersionIn(db, revs.Id, [.. revs.Revisions.Where((_, i) => i != posOfRevToChange)], cultureId, newTasks, _writer);
                    NodeDataRevision[] newRevs = [.. others[..posOfRevToChange], newRev, .. others[posOfRevToChange..]];
                    var newRevsNode = new NodeDataRevisions(revs.Id, revs.__Id, revs.NodeType, newRevs);
                    db._urls.RegisterNodeAtCommit(newRevsNode, urlVersionIn(newRevsNode, cultureId, null));
                    yield return new PrimitiveNodeAction(PrimitiveOperation.Remove, existingNode);
                    yield return new PrimitiveNodeAction(PrimitiveOperation.Add, newRevsNode);
                }
                break;
            case NodeRevisionOperation.UpdateMeta: {  // changes all in meta except, culture, revision type/key. Also copy culture insensitive values to other props where relevant
                    if (a.MetaProperties == null) throw new Exception("MetaProperties must be given to update meta. ");
                    if (existingNode is NodeDataRevisions revsNode) {
                        yield return new PrimitiveNodeAction(PrimitiveOperation.Remove, existingNode);
                        var newNode = Utils.CopyRevisionNodeAndChangeMetaNotRevisionTypeOrCulture(revsNode, a.MetaProperties, a.RevisionId);
                        yield return new PrimitiveNodeAction(PrimitiveOperation.Add, newNode);
                    } else if (existingNode is NodeData nd) {
                        var meta = existingNode.Meta;
                        meta = IInnerNodeMeta.CopyAndUpdateButNotCultureOrRevision(existingNode.Meta, a.MetaProperties);
                        yield return new PrimitiveNodeAction(PrimitiveOperation.Remove, existingNode);
                        var newNode = nd.CopyAndChangeMeta(meta);
                        yield return new PrimitiveNodeAction(PrimitiveOperation.Add, newNode);
                    }
                }
                break;
            default:
                break;
        }
    }
    //IEnumerable<PrimitiveActionBase> toPrimitiveActions(DataStoreLocal db, NodeAddressAction a, bool transformValues, QueryContext key, List<KeyValuePair<TaskData, string?>> newTasks) {
    //    throw new NotImplementedException();
    //    var nodeId = db._guids.ValidateAndReturnIntId(a.IdKey);
    //    switch (a.Operation) {
    //        case NodeAddressOperation.Reset:

    //            break;
    //        case NodeAddressOperation.UpdateOrFail:
    //            break;
    //        case NodeAddressOperation.UpdateOrFallback:
    //            break;
    //        case NodeAddressOperation.SetAutomatic:
    //            break;
    //        case NodeAddressOperation.SetManual:
    //            break;
    //        default:
    //            break;
    //    }
    //}
}