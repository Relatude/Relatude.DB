using Relatude.DB.Datamodels;
using Relatude.DB.DataStores.Relations;
using Relatude.DB.IO;
using Relatude.DB.DataStores.Sets;
using System.Diagnostics.CodeAnalysis;
namespace Relatude.DB.DataStores.Definitions {
    internal class Relation {
        IRelationIndex _index = null!; // Always initialized in Initialize
        DataStoreLocal _store;
        public Relation(RelationModel rm, DataStoreLocal store) {
            Model = rm;
            _store = store;
            (MaxCountTo, MaxCountFrom) = MaxCountsOf(RelationType, rm.MaxCountTo, rm.MaxCountFrom);
            (_kindsMaxTo, _kindsMaxFrom) = MaxCountsOf(RelationType, int.MaxValue, int.MaxValue);
        }
        // what limits come to in a relation of a kind, where an end of one holds one whatever they are
        internal static (int to, int from) MaxCountsOf(RelationType kind, int maxTo, int maxFrom) => kind switch {
            RelationType.OneOne or RelationType.OneToOne => (1, 1),
            RelationType.OneToMany => (maxTo, 1),
            RelationType.ManyMany => (Math.Min(maxTo, maxFrom), Math.Min(maxTo, maxFrom)),
            _ => (maxTo, maxFrom),
        };
        readonly int _kindsMaxTo, _kindsMaxFrom;
        public bool IsSymmetric { get => _index.IsSymmetric; }
        readonly System.Threading.Lock _stateLock = new();
        long? _stateId = null;
        void newState() {
            lock (_stateLock) {
                if (_stateId.HasValue) _stateId = null;
            }
        }
        public long GeneralStateId {
            get {
                lock (_stateLock) {
                    if (!_stateId.HasValue) _stateId = SetRegister.NewStateId();
                }
                return _stateId.Value;
            }
        }
        public readonly RelationModel Model;
        public Guid Id { get => Model.Id; }
        public HashSet<Guid> AllSourceTypes = null!; // Always initialized in Initialize
        public HashSet<Guid> AllTargetTypes = null!; // Always initialized in Initialize
        public RelationType RelationType { get => Model.RelationType; }
        public void Initialize(Definition def) {
            _index = _store._stateStore.CreateRelationIndex(Model);
            var types = _store._definition.Datamodel.NodeTypes;
            AllSourceTypes = Model.SourceTypes.Select(t => types[t].ThisAndDescendingTypes.Keys).SelectMany(t => t).ToHashSet();
            AllTargetTypes = Model.TargetTypes.Select(t => types[t].ThisAndDescendingTypes.Keys).SelectMany(t => t).ToHashSet();
        }
        /// <summary>Adds a link. One put back as a transaction is undone is not new, and is not held to the relation's limits.</summary>
        public void Add(int source, int target, DateTime dtUtc, bool isNew = true) {
            if (!canAdd(source, target, isNew, out var reason))
                throw new ExceptionWithoutIntegrityLoss(reason);
            newState();
            _index.Add(source, target, dtUtc);
        }
        public void Remove(int source, int target) {
            if (!canRemove(source, target, out var reason)) throw new ExceptionWithoutIntegrityLoss(reason);
            newState();
            _index.Remove(source, target);
        }
        // A link from the log was let in by the limits of its day. Held to those of today one could be lost, also where the
        // links there are keep within them: a node may have held more for a while.
        public void OnlyAddIfValid(int source, int target, DateTime dtUtc) {
            if (!canAdd(source, target, isNew: false, out _)) return;
            newState();
            _index.Add(source, target, dtUtc);
        }
        public void OnlyRemoveIfValid(int source, int target) {
            if (!canRemove(source, target, out _)) return;
            newState();
            _index.Remove(source, target);
        }
        public void DeleteIfReferenced(int id) {
            newState();
            _index.DeleteIfReferenced(id);
        }
        public void Move(int owner, int moved, bool fromTargetToSource, int toIndex) {
            if (!Contains(owner, moved, fromTargetToSource))
                throw new ExceptionWithoutIntegrityLoss($"Unable to move {moved} in the relation {Model}. It is not related to {owner}. ");
            newState();
            _index.Move(owner, moved, fromTargetToSource, toIndex);
        }
        public void OnlyMoveIfValid(int owner, int moved, bool fromTargetToSource, int toIndex) {
            if (!Contains(owner, moved, fromTargetToSource)) return;
            newState();
            _index.Move(owner, moved, fromTargetToSource, toIndex);
        }
        public IEnumerable<RelData> GetOtherRelationsThatNeedsToRemovedBeforeAdd(int source, int target) => _index.GetOtherRelationsThatNeedsToRemovedBeforeAdd(source, target);
        public bool Contains(int source, int target) => _index.Contains(source, target);
        public bool Contains(int from, int to, bool fromTargetToSource) => fromTargetToSource ? _index.Contains(to, from) : _index.Contains(from, to);
        public IdSet GetRelated(int id, bool fromTargetToSource) => _index.Get(id, fromTargetToSource);
        public int CountRelated(int id, bool fromTargetToSource) => _index.CountRelated(id, fromTargetToSource);
        public int IndexOfRelated(int owner, int related, bool fromTargetToSource) => _index.IndexOfRelated(owner, related, fromTargetToSource);
        public IEnumerable<int> DistinctIds(bool fromTargetToSource) => _index.DistinctIds(fromTargetToSource);
        public void CompressMemory() => _index.CompressMemory();
        public int MaxCountTo { get; }
        public int MaxCountFrom { get; }
        string getDescription(int source, int target) {
            // dissabled as this could be called while loading state and _wal file is closed, causing exceptions
            //return $"from " + _store._nodes.Get(source).Id + " and " + _store._nodes.Get(target).Id; 
            return $"from " + source + " and " + target;
        }
        string tooMany(string end, int count) => $"One link too many in {Model.CodeName}: the {end} has {count} already, and may have no more. Take one away first. ";
        bool canAdd(int source, int target, bool isNew, [MaybeNullWhen(true)] out string reason) {
            _store._nodes.Contains(source, target, out var sourceExists, out var targetExists);
            if (!sourceExists) { reason = $"Unable to add {source} to the relation {Model}. It does not exist. "; return false; }
            if (!targetExists) { reason = $"Unable to add {target} to the relation {Model}. It does not exist. "; return false; }
            if (!_store._definition.TryGetTypeOfNode(source, out var typeIdFrom)) { reason = $"Unable to add {source} to the relation {Model}. It does not have a valid type. "; return false; }
            if (!_store._definition.TryGetTypeOfNode(target, out var typeIdTo)) { reason = $"Unable to add {target} to the relation {Model}. It does not have a valid type. "; return false; }
            if (!AllSourceTypes.Contains(typeIdFrom)) { reason = $"Relation {Model} does not support from type {_store._definition.NodeTypes[typeIdFrom]}"; return false; }
            if (!AllTargetTypes.Contains(typeIdTo)) { reason = $"Relation {Model} does not support to type {_store._definition.NodeTypes[typeIdTo]}"; return false; }
            if (_index.Contains(source, target)) { reason = $"Relation {getDescription(source, target)} already exists. "; return false; }
            if (_index.CountSource(target) >= (isNew ? MaxCountFrom : _kindsMaxFrom)) { reason = tooMany("target", _index.CountSource(target)); return false; }
            if (_index.CountTarget(source) >= (isNew ? MaxCountTo : _kindsMaxTo)) { reason = tooMany("source", _index.CountTarget(source)); return false; }
            if (isNew && Model.DisallowCircularReferences) {
                if (RelationUtils.WillCauseCircularReference(source, target, _index, out var loop)) {
                    reason = $"Adding relation would cause circular references which is disallowed for relation {Model}. Circle: {string.Join(" -> ", loop)}";
                    return false;
                }
            }
            reason = null;
            return true;
        }
        bool canRemove(int source, int target, [MaybeNullWhen(true)] out string reason) {
            if (!_index.Contains(source, target)) { reason = $"Relation {getDescription(source, target)} does not exists. "; return false; }
            reason = null;
            return true;
        }
        internal void SaveState(IAppendStream stream) => _index.SaveState(stream);
        internal void ReadState(BufferReader stream) => _index.ReadState(stream);
        internal int Count => _index.TotalCount;
        internal IEnumerable<RelData> Values => _index.Values;

    }
}
