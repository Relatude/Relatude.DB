using System.Data;
using System.Diagnostics;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Relatude.DB.Common;
using Relatude.DB.Datamodels;
using Relatude.DB.DataStores.Definitions;
using Relatude.DB.DataStores.Definitions.PropertyTypes;
using Relatude.DB.DataStores.Transactions;
using Relatude.DB.Tasks;
using Relatude.DB.Transactions;
namespace Relatude.DB.DataStores;

public sealed partial class DataStoreLocal : IDataStore {
    internal FastRollingCounter _transactionActionActivity = new(); // for evaluating how busy the db is, to delay background tasks if needed
    // The cadence lives in Retry, with every other retry in the database. This one uses the contention
    // schedule rather than the standard one: it is waiting on a write lock held by another transaction
    // on this machine, which is usually gone in a millisecond or two, not on another process letting go
    // of a file.
    public Task<TransactionResult> ExecuteAsync(TransactionData transaction, bool? flushToDisk = null, QueryContext? ctx = null) {
        return Task.FromResult(Execute(transaction, flushToDisk, ctx));
    }
    public TransactionResult Execute(TransactionData transaction, bool? flushToDisk = null, QueryContext? ctx = null) {
        return Execute(transaction, true, flushToDisk, ctx);
    }
    public TransactionResult Execute(TransactionData transaction, bool transformValues, bool? flushToDisk = null, QueryContext? ctx = null) {
        // the passwords it sets, hashed or encrypted before the lock is taken, as a hash takes tens of milliseconds
        var passwords = transformValues ? makePasswords(transaction) : null;
        if (passwords == null) return executeWithFileCopies(transaction, transformValues, flushToDisk, ctx);
        try {
            return executeWithFileCopies(transaction, transformValues, flushToDisk, ctx);
        } finally {
            foreach (var change in passwords) _madePasswords.Remove(change);
        }
    }
    TransactionResult executeWithFileCopies(TransactionData transaction, bool transformValues, bool? flushToDisk, QueryContext? ctx) {
        // the files it copies, read and stored before the lock is taken (NodeFileCopyAction)
        var copies = resolveFileCopiesAsync(transaction, ctx ?? _defaultQueryCtx).GetAwaiter().GetResult();
        if (copies == null) return executeWithRetries(transaction, transformValues, flushToDisk, ctx);
        try {
            var result = executeWithRetries(transaction, transformValues, flushToDisk, ctx);
            fileCopiesDone(copies, ctx ?? _defaultQueryCtx);
            return result;
        } catch {
            fileCopiesFailed(copies);
            throw;
        } finally {
            foreach (var copy in copies) if (copy.Resolved != null) _storeMadeFiles.Remove(copy.Resolved);
        }
    }
    TransactionResult executeWithRetries(TransactionData transaction, bool transformValues, bool? flushToDisk, QueryContext? ctx) {
        var attempt = 0;
        while (true) {
            try {
                return ExecuteNoRetries(transaction, transformValues, flushToDisk, ctx);
            } catch (NodeLockedException err) {
                if (transaction.NoRetriesIfLocked) {
                    var error = new NodeLockedException("Node locked, no retry attempts. ", err);
                    LogError(error.Message, error);
                    throw error;
                } else if (++attempt > Retry.ContentionAttempts) {
                    var error = new NodeLockedException("Node locked, no more retry attempts. Gave up after " + Retry.ContentionAttempts + " attempts.", err);
                    LogError(error.Message, error);
                    throw error;
                }
                transaction.Timestamp = 0; // reset timestamp so that a new one will be generated for the retry
                LogWarning("Node locked, retry " + attempt + " of " + Retry.ContentionAttempts + ". " + err.Message);
                Thread.Sleep(Retry.DelayAfterContention(attempt));
            }
        }
    }
    TransactionResult ExecuteNoRetries(TransactionData transaction, bool transformValues, bool? flushToDisk = null, QueryContext? ctx = null) {
        validateDatabaseState();
        ctx ??= _defaultQueryCtx;
        bool flush = flushToDisk ?? _settings.FlushDiskOnEveryTransactionByDefault;
        if (!flush && _wal.GetQueueActionCount() >= Settings.ForceDiskFlushAfterActionCountLimit) { // if no flush is specified, and above limit, do a flush
            var activityId = this.RegisterActvity(DataStoreActivityCategory.Flushing, "Flushing due to action count limit");
            try {
                var sw = Stopwatch.StartNew();
                FlushAtCountLimit(activityId, out var t, out var a, out var w);
                if (t > 0) LogInfo("Count limit flushing "
                    + sw.ElapsedMilliseconds.To1000N() + "ms, "
                    + t + " transaction" + (t != 1 ? "s" : "") + ", "
                    + a + " action" + (a != 1 ? "s" : "") + ", "
                    + w.ToByteString() + " written. ");
            } finally {
                this.DeRegisterActivity(activityId);
            }
        }
        if (transaction.Actions.Count == 0) return TransactionResult.Empty; // nothing to do
        if (_logger.LoggingTransactionsOrActions) {
            var sw = Stopwatch.StartNew();
            var result = execute_outer(transaction, transformValues, flush, ctx, out var primitiveActionCount);
            if (_logger.LoggingActions) foreach (var a in transaction.Actions) _logger.RecordAction(result.TransactionId, a.OperationName(), a.ToString());
            if (_logger.LoggingTransactions) _logger.RecordTransaction(result.TransactionId, sw.Elapsed, transaction.Actions.Count, primitiveActionCount, flush);
            return result;
        } else { // faster path without logging:
            var result = execute_outer(transaction, transformValues, flush, ctx, out _);
            return result;
        }
    }
    TransactionResult execute_outer(TransactionData transaction, bool transformValues, bool flushToDisk, QueryContext ctx, out int primitiveActionCount) {
        var activityId = RegisterActvity(DataStoreActivityCategory.Executing, "Executing transaction", 0);
        if (flushToDisk) FlushToDisk(Settings.DeepFlushDisk, activityId); // outside write lock to reduce time lock is held
        _lock.EnterWriteLock();
        // the clock before this transaction, for giving its timestamp back if it writes nothing (see giveBackTimestamp)
        var clockBefore = 0L;
        var timestampTakenHere = false;
        var inEngineTransaction = false;
        try {
            validateDatabaseState();
            clockBefore = _wal.LastTimestamp;
            if (transaction.Timestamp <= clockBefore) {
                if (transaction.Timestamp > 0) throw new ExceptionWithoutIntegrityLoss("Invalid timestamp value. Transactions can only be executed once. ");
                transaction.Timestamp = _wal.NewTimestamp();
                timestampTakenHere = true;
            } else {
                // a timestamp given by the caller moves the clock too: otherwise the next one handed out could be
                // older than it, and the check above would let the same transaction run twice
                _wal.EnsureTimestamps(transaction.Timestamp);
            }
            var newTasks = new List<KeyValuePair<TaskData, string?>>();
            var resultingOperations = new ResultingOperation[transaction.Actions.Count];
            Engines.BeginTransaction();
            inEngineTransaction = true;
            var cultureVersion = _nativeModelStore.CultureVersion;
            var mirrors = _definition.NodeTypeIndex.Mirrors;
            if (_settings.EnableLinkIndex && !transaction.SystemWrite) mirrors.BeginTracking(); // not the index's own writes
            execute_inner(transaction, transformValues, out primitiveActionCount, resultingOperations, newTasks, activityId, ctx);
            queueMirrorLinks(mirrors.TakeTouched(), newTasks);
            if (_nativeModelStore.CultureVersion != cultureVersion) syncCultureIndexes(atOpen: false);
            _nativeModelStore.SettleCollectionAccessIfUnsettled(); // a collection deleted by the transaction's last action
            if (primitiveActionCount == 0) {
                // it changed nothing (an unchanged upsert, an insert-if-not-exists of a stored node, a delete-if-exists
                // of a missing one...), so nothing goes to the log and nothing may carry its timestamp. The engines
                // end their transaction at the timestamp the clock is back at, which they already had
                giveBackTimestamp(transaction, clockBefore, timestampTakenHere);
                Engines.CommitTransaction(_wal.LastTimestamp);
                inEngineTransaction = false;
                foreach (var t in newTasks) EnqueueTask(t.Key, t.Value);
                return new(0, resultingOperations); // like TransactionResult.Empty: no transaction was written
            }
            Engines.CommitTransaction(transaction.Timestamp);
            inEngineTransaction = false;
            foreach (var t in newTasks) EnqueueTask(t.Key, t.Value); // only enqueued after transaction is fully executed
            return new(transaction.Timestamp, resultingOperations);
        } catch (ExceptionWithoutIntegrityLoss err) {
            // database state is ok, entire transaction is cancelled and any changes have been rolled back
            if (inEngineTransaction) Engines.RollbackTransaction(); // the timestamp check above throws before the engines begin
            giveBackTimestamp(transaction, clockBefore, timestampTakenHere);
            _nativeModelStore.SettleCollectionAccessIfUnsettled(); // the rollback may have ended by taking a collection away again
            if (err is NodeLockedException) {
                // LogWarning(err.Message); // no logging as outer call wil log exception
            } else if (err is WriteAccessException) {
                LogWarning("Write refused. " + err.Message); // the store is fine: it was asked for what the user may not do
            } else {
                LogError("Transaction Error. ", err);
            }
            throw;
        } catch (Exception err) {
            Engines.CleanUpOnUnknownTransactionError();
            throw createCriticalErrorAndSetDbToErrorState("Critical Transaction Error. ", err, transaction);
        } finally {
            _lock.ExitWriteLock();
            try {
                if (flushToDisk) FlushToDisk(Settings.DeepFlushDisk, activityId); // outside write lock to reduce time lock is held
            } finally {
                DeRegisterActivity(activityId); // ensure activity is always deregistered
            }
        }
    }
    // A timestamp is handed out before the transaction runs. When the transaction writes nothing to the log, the
    // timestamp goes back: the log must contain every timestamp the engines, the indexes and the state file can
    // be stamped with. An engine stamped past the log looks like lost writes at the next open (a full rebuild),
    // and a state file stamped past the engines makes the open replay the log from the start for them.
    void giveBackTimestamp(TransactionData transaction, long clockBefore, bool takenHere) {
        _wal.ReturnUnusedTimestamp(transaction.Timestamp, clockBefore);
        if (takenHere) transaction.Timestamp = 0; // never written: the same transaction may run again, as a retry does
    }
    void execute_inner(TransactionData transaction, bool transformValues, out int primitiveActionCount,
        ResultingOperation[] resultingOperations, List<KeyValuePair<TaskData, string?>> newTasks, long activityId, QueryContext ctx) {
        HashSet<Guid>? lockExcemptions = null;
        if (transaction.LockExcemptions != null) {
            if (!_nodeWriteLocks.LocksAreActive(transaction.LockExcemptions))
                throw new ExceptionWithoutIntegrityLoss("Required locks IDs: " +
                    string.Join(", ", transaction.LockExcemptions) + " are no longer active. ");
            lockExcemptions = new(transaction.LockExcemptions);
        }
        var executed = executeActions(transaction, lockExcemptions, transformValues, resultingOperations, newTasks, activityId, ctx); // may encounter invalid data, then reverse actions and throw ExceptionWithoutIntegrityLoss
        primitiveActionCount = executed.Count;
        if (executed.Count == 0) return; // no actions executed, no need to write to disk
        // who made it and what kind of write it is go into the log's transaction header (format 1002), which the history names it by
        var executedTransaction = new ExecutedPrimitiveTransaction(executed, transaction.Timestamp, ctx.UserId,
            transaction.SystemWrite ? TransactionLogFlags.System : TransactionLogFlags.None);
        _wal.QueDiskWrites(executedTransaction);
        _rewriter?.RegisterNewTransactionWhileRewriting(executedTransaction);
        //if (flushToDisk) _wal.DequeuAllTransactionWritesAndFlushStreams(Settings.DeepFlushDisk);
        _noPrimitiveActionsSinceLastStateSnapshot += primitiveActionCount;
        _noPrimitiveActionsSinceClearCache += primitiveActionCount;
        _noPrimitiveActionsSinceStartup += primitiveActionCount;
        _noActionsSinceLastMetric += primitiveActionCount;
        _noTransactionsSinceLastStateSnapshot++;
        _noTransactionsSinceClearCache++;
        _noTransactionsSinceLastMetric++;
        _noPrimitiveActionsInLogThatCanBeTruncated += executed.Count(a => a.Operation == PrimitiveOperation.Remove);
        _noPrimitiveActionsInLog += primitiveActionCount;

    }
    internal long GetNoPrimitiveActionsSinceStartup() {
        return Interlocked.Read(ref _noPrimitiveActionsSinceStartup);
    }
    ActionConverter _converter = new();
    List<PrimitiveActionBase> executeActions(TransactionData transaction, HashSet<Guid>? lockExcemptions, bool transformValues,
        ResultingOperation[] resultingOperations, List<KeyValuePair<TaskData, string?>> newTasks, long activityId, QueryContext ctx) {
        // will attempt to execute all actions, if any fails, it will reverse all executed actions and throw ExceptionWithoutIntegrityLoss
        var executed = new List<PrimitiveActionBase>();
        _nodeJustRemoved = null;
        Writer? writer = transaction.SystemWrite ? null : writerOf(ctx);
        try {
            _guids.BeginTransaction(); // can be cancelled later in case transaction fails so that new IDs are not wasted
            _addresses.BeginTransaction();
            bool anyLocks = _nodeWriteLocks.AnyLocks();
            var i = 0;
            var count = transaction.Actions.Count;
            var lastProgress = -1;
            foreach (var action in transaction.Actions) {
                var progress = (int)(100L * i++ / count);
                if (progress != lastProgress) { // at most 100 updates per transaction, not one lock per action
                    UpdateActivityProgress(activityId, progress);
                    lastProgress = progress;
                }
                var enumerator = _converter.Convert(this, action, transformValues, newTasks, ctx).GetEnumerator();
                // not using foreach here to be able to catch exceptions from MoveNext() and know which action caused it, for better error messages.
                while (true) {
                    try {
                        if (!enumerator.MoveNext()) break;
                    } catch (ValueConstraintException) {
                        throw;
                    } catch (NodeTypeConstraintException) { // a node of a type none may be made of: said as it is
                        throw;
                    } catch (Exception err) {
                        throw new ExceptionWithoutIntegrityLoss("Failed to convert action. " + err.Message, err);
                    }
                    var primitive = enumerator.Current;
                    _transactionActionActivity.Record();
                    if (anyLocks) validateLocks(primitive, lockExcemptions);
                    executeAction(primitive, ctx, !transaction.BulkInsert); // safe errors might occur if constraints are violated ( typically for relations or unique value constraints )
                    executed.Add(primitive);
                }
                deIndexReplaced();
                resultingOperations[i - 1] = _converter.LastResultingOperation; // must be read after enumeration, as it is set during enumeration

            }
            if (writer is { } w) validateWriteAccess(executed, w);
            validateInstanceCounts(executed);
            validateRelationCounts(executed);
            validateCultureRemovals(executed);
            if (transaction.InnerCallbackBeforeCommitting != null) {
                try {
                    transaction.InnerCallbackBeforeCommitting();
                } catch (Exception err) {
                    throw new ExceptionWithoutIntegrityLoss("Transaction callback failed: " + err.Message, err);
                }
            }
            _guids.Commit();
            _addresses.Commit();
            return executed;
        } catch (ExceptionWithoutIntegrityLoss) { // rollback
            // rollback with opposite actions in reverse order:
            for (var n = executed.Count - 1; n >= 0; n--) {
                // Console.WriteLine("Rollback: " + executed[n]);
                executeAction(executed[n].Opposite(), ctx, isRollback: true);
            }
            throw;
        } finally {
            _nodeJustRemoved = null;
            _stillIndexed = null;
            _replacedNext = 0;
            _guids.RollbackIfUncommited();
            _addresses.RollbackIfUncommited();
            _urls.EndAddressBatch(); // an address batch the transaction left under way (NodeAddressesAction)
        }
    }
    INodeData? _nodeJustRemoved;
    INodeData? takeNodeReplacedBy(INodeData node) {
        var replaced = _nodeJustRemoved?.__Id == node.__Id ? _nodeJustRemoved : null;
        _nodeJustRemoved = null;
        return replaced;
    }
    // MinNoInstances/MaxNoInstances, checked on the counts the whole transaction leaves, so one that deletes
    // a node and inserts its replacement passes at the limit. Only a type whose count the transaction moves
    // is checked, and only in the direction it moves it: a count already past a limit (the limit set after
    // the nodes were) does not block the updates or the deletes that bring it back.
    void validateInstanceCounts(List<PrimitiveActionBase> executed) {
        if (!_definition.AnyInstanceLimits) return;
        Dictionary<Guid, int>? change = null;
        foreach (var a in executed) {
            if (a is not PrimitiveNodeAction na) continue;
            var d = na.Operation switch { PrimitiveOperation.Add => 1, PrimitiveOperation.Remove => -1, _ => 0 };
            if (d == 0) continue;
            foreach (var typeId in _definition.InstanceLimitedTypesOf(na.Node.NodeType)) {
                change ??= [];
                change[typeId] = change.GetValueOrDefault(typeId) + d;
            }
        }
        if (change == null) return;
        foreach (var (typeId, d) in change) {
            if (d == 0) continue;
            var type = _definition.NodeTypes[typeId].Model;
            var count = _definition.NodeTypeIndex.CountAllNodesIncludingDescendants(typeId);
            if (d > 0 && count > type.MaxNoInstances) {
                throw new NodeTypeConstraintException("There can be at most " + type.MaxNoInstances + " node" + (type.MaxNoInstances == 1 ? "" : "s") + " of the type "
                    + type.FullName + " (MaxNoInstances), and the transaction would leave " + count + ". ", typeId);
            }
            if (d < 0 && count < type.MinNoInstances) {
                throw new NodeTypeConstraintException("There must be at least " + type.MinNoInstances + " node" + (type.MinNoInstances == 1 ? "" : "s") + " of the type "
                    + type.FullName + " (MinNoInstances), and the transaction would leave " + count + ". ", typeId);
            }
        }
    }
    void validateRelationCounts(List<PrimitiveActionBase> executed) {
        if (!_definition.AnyRelationCountLimits) return;
        Dictionary<(int node, RelationProperty property), int>? change = null;
        void count(int node, PrimitiveRelationAction ra, bool fromTargetToSource, bool symmetric) {
            if (!_definition.TryGetTypeOfNode(node, out var typeId)) return;
            foreach (var p in _definition.CountLimitedRelationPropertiesOf(typeId)) {
                if (p.RelationId != ra.RelationId || (!symmetric && p.RelModel.FromTargetToSource != fromTargetToSource)) continue;
                change ??= [];
                change[(node, p)] = change.GetValueOrDefault((node, p)) + (ra.Operation == PrimitiveOperation.Add ? 1 : -1);
            }
        }
        foreach (var a in executed) {
            if (a is not PrimitiveRelationAction ra) continue;
            var symmetric = _definition.Relations[ra.RelationId].IsSymmetric;
            count(ra.Source, ra, false, symmetric);
            count(ra.Target, ra, true, symmetric);
        }
        if (change == null) return;
        foreach (var ((node, p), d) in change) {
            if (d <= 0) continue;
            var related = _definition.Relations[p.RelationId].GetRelated(node, p.RelModel.FromTargetToSource).Count;
            if (related > p.RelModel.MaxCount) throw ConstraintMessages.TooMany(p, related, p.RelModel.MaxCount);
        }
    }
    void validateLocks(PrimitiveActionBase a, HashSet<Guid>? transactionLocks) {
        if (transactionLocks != null) {
            foreach (var id in transactionLocks) {
                if (!_nodeWriteLocks.LockIsActive(id)) throw new ExceptionWithoutIntegrityLoss("Required lock with ID: " + id + " is no longer active. ");
            }
        }
        if (a is PrimitiveNodeAction na) {
            if (_nodeWriteLocks.IsLocked(na.Node.__Id, transactionLocks)) throw new NodeLockedException("Node with ID: " + na.Node.__Id + " is locked and cannot be modified with action: " + na.ToString());
        } else if (a is PrimitiveRelationAction ra) {
            if (_nodeWriteLocks.IsLocked(ra.Source, transactionLocks)) throw new NodeLockedException("Node with ID: " + ra.Source + " is locked and cannot have relations changed. ");
            if (_nodeWriteLocks.IsLocked(ra.Target, transactionLocks)) throw new NodeLockedException("Node with ID: " + ra.Target + " is locked and cannot have relations changed. ");
        } else if (a is PrimitiveRelationReorderAction rra) {
            if (_nodeWriteLocks.IsLocked(rra.Owner, transactionLocks)) throw new NodeLockedException("Node with ID: " + rra.Owner + " is locked and cannot have relations changed. ");
            if (_nodeWriteLocks.IsLocked(rra.Moved, transactionLocks)) throw new NodeLockedException("Node with ID: " + rra.Moved + " is locked and cannot have relations changed. ");
        }
    }
    // off: a node an update replaces leaves every index and the one replacing it enters them all, which a test compares with
    internal bool ReIndexByDifference = true;
    internal long NodesReIndexedByDifference;
    int _replacedNext; // the node whose removal is followed at once by the node replacing it, as the converter says
    INodeDataInternal? _stillIndexed; // that node once removed: its index entries wait for the one replacing it
    readonly List<int> _differingSlots = [];
    internal void ExpectReplacementOf(int nodeId) => _replacedNext = nodeId;
    void deIndexReplaced() {
        if (_stillIndexed is not { } node) return;
        _stillIndexed = null;
        _index.Remove(node);
    }
    void executeAction(PrimitiveActionBase action, QueryContext ctx, bool keepNodesInCache = true, bool isRollback = false) {
        if (_stillIndexed != null && (isRollback || action is not PrimitiveNodeAction { Operation: PrimitiveOperation.Add } next || next.Node.__Id != _stillIndexed.__Id)) deIndexReplaced();
        if (action is PrimitiveNodeAction na) executeNodeAction(na, ctx, keepNodesInCache, isRollback);
        else if (action is PrimitiveRelationAction ra) executeRelationAction(ra);
        else if (action is PrimitiveRelationReorderAction rra) _relations.RegisterAction(rra); // order only, no node or native model changes
        else throw new NotImplementedException();
    }
    void executeNodeAction(PrimitiveNodeAction action, QueryContext ctx, bool keepNodesInCache, bool isRollback) {
        switch (action.Operation) {
            case PrimitiveOperation.Add: {
                    if (_nodes.Contains(action.Node.__Id))
                        throw new NodeConstraintException("A node with the ID: " + action.Node.__Id + "(" + action.Node.Id + ") already exists. ", action.Node.Id);
                    useTypedValues(action.Node);
                    var byDifference = _stillIndexed != null && _index.TryCompare(_stillIndexed, action.Node, _differingSlots);
                    if (!byDifference) deIndexReplaced();
                    if (!isRollback) {
                        if (byDifference) _nodeJustRemoved = null; // no unique value changed
                        else if (_index.WillUniqueConstraintsBeViolated(action.Node, takeNodeReplacedBy(action.Node), ctx, out var p)) {
                            var value = action.Node.TryGetValue(p.Id, out var v) ? v : "";
                            throw new ValueConstraintException(Definitions.ConstraintMessages.NotUnique(p, value), p.Id);
                        }
                        validateInnerContentUniqueKeyConstrains(action.Node);
                    }
                    _nodes.Add(action.Node, action.Segment, keepNodesInCache);
                    if (byDifference) {
                        var replaced = _stillIndexed!;
                        _stillIndexed = null;
                        _index.Replace(replaced, action.Node, _differingSlots);
                        NodesReIndexedByDifference++;
                    } else {
                        _index.Add(action.Node);
                    }
                }
                break;
            case PrimitiveOperation.Remove: {
                    if (!_nodes.Contains(action.Node.__Id)) throw new ExceptionWithoutIntegrityLoss("Cannot remove unknown node: " + action.Node);
                    _nodes.Remove(action.Node, out var segmentRemoved);
                    action.Segment = segmentRemoved; // must keep segment to be able to execute opposite action later
                    var replacedNext = _replacedNext == action.Node.__Id;
                    _replacedNext = 0;
                    if (replacedNext && !isRollback && ReIndexByDifference) _stillIndexed = action.Node;
                    else _index.Remove(action.Node);
                    if (!isRollback) _nodeJustRemoved = action.Node;
                }
                break;
            default:
                break;
        }
        _nativeModelStore.UpdateNodeActionIfRelevant(action);
    }
    // before the node is indexed, cached and queued for the log: the one instance they share stays one
    void useTypedValues(INodeDataInternal node) {
        if (Datamodel.ValueFactories == null) return;
        if (node is NodeDataAbstract plain) plain.UseTypedValues(Datamodel);
        else if (node is NodeDataRevisions revisions) foreach (var revision in revisions.Revisions) revision.UseTypedValues(Datamodel);
    }
    void executeRelationAction(PrimitiveRelationAction action) {
        _relations.RegisterAction(action);
        _nativeModelStore.UpdateRelationActionIfRelevant(action);
    }

    public Task<Guid> RequestGlobalLockAsync(double lockDurationInMs, double maxWaitTimeInMs) {
        _lock.EnterWriteLock();
        try {
            validateDatabaseState();
            return _nodeWriteLocks.RequestLockAsync(0, lockDurationInMs, maxWaitTimeInMs);
        } finally {
            _lock.ExitWriteLock();
        }
    }

    public Task<Guid> RequestLockAsync(Guid nodeId, double lockDurationInMs, double maxWaitTimeInMs) {
        return RequestLockAsync(_guids.GetId(nodeId), lockDurationInMs, maxWaitTimeInMs);
    }
    public Task<Guid> RequestLockAsync(int nodeId, double lockDurationInMs, double maxWaitTimeInMs) {
        _lock.EnterWriteLock();
        try {
            validateDatabaseState();
            if (lockDurationInMs > 60 * 1000) throw new Exception("Node write locks only supported up to 60 seconds. ");
            return _nodeWriteLocks.RequestLockAsync(nodeId, lockDurationInMs, maxWaitTimeInMs);
        } finally {
            _lock.ExitWriteLock();
        }
    }
    public void RefreshLock(Guid lockId) {
        _lock.EnterWriteLock();
        try {
            validateDatabaseState();
            _nodeWriteLocks.RefreshLock(lockId);
        } finally {
            _lock.ExitWriteLock();
        }
    }
    public void ReleaseLock(Guid lockId) {
        _lock.EnterWriteLock();
        try {
            validateDatabaseState();
            _nodeWriteLocks.Unlock(lockId);
        } finally {
            _lock.ExitWriteLock();
        }
    }

    void validateInnerContentUniqueKeyConstrains(INodeDataInternal node) {
        var props = Datamodel.GetEmbeddedProps(node.NodeType);
        if (props.Length == 0) return;
        try {
            // a revision container holds no values of its own: each revision has its embedded content
            INodeData[] holders = node is NodeDataRevisions revisions ? revisions.Revisions : [node];
            foreach (var holder in holders) {
                foreach (var item in props) {
                    if (holder.TryGetValue(item, out var value)) {
                        if (value is IInnerNodeDataMap inp) {
                            inp.ValidateUniqueKeys();
                        }
                    }
                }
            }
        } catch (Exception err) {
            throw new ExceptionWithoutIntegrityLoss("Inner content of node with ID: " + node.__Id + " violates unique key constraints. " + err.Message, err);
        }
    }
}
