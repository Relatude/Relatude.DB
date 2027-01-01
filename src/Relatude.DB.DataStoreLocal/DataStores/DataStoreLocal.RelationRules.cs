using Relatude.DB.Datamodels;
using Relatude.DB.Datamodels.Properties;
using Relatude.DB.DataStores.Definitions;
using Relatude.DB.DataStores.Indexes.Meta;

namespace Relatude.DB.DataStores;

// What the rules of a relation's end (RelationRules) come to: where a node may go. The store holds nobody to them; it
// answers from what is in memory, reading no node, as a tree or a wizard asks while someone waits.
public sealed partial class DataStoreLocal {
    /// <summary>The most nodes one question looks at, whatever it has found by then: some milliseconds.</summary>
    internal int PlacesLookedAt = 20_000;
    public RelationPlaces GetRelationPlaces(Guid nodeTypeId, Guid propertyId, Guid siteId = default, int max = 100, int from = 0, QueryContext? ctx = null, RelationRules? rules = null) =>
        findPlaces(ctx, c => new PlaceFinder(this, nodeTypeId, propertyId, Guid.Empty, siteId, c, rules).Places(max, from));
    public RelationFit[] FitsRelationRules(Guid nodeTypeId, Guid propertyId, IReadOnlyList<Guid> others, Guid nodeId = default, Guid siteId = default, bool leads = false, QueryContext? ctx = null, RelationRules? rules = null) =>
        findPlaces(ctx, c => new PlaceFinder(this, nodeTypeId, propertyId, nodeId, siteId, c, rules).Fits(others, leads));
    public RelationsOutside GetRelationsOutsideRules(Guid nodeTypeId, Guid propertyId, int max = 100, int from = 0, QueryContext? ctx = null, RelationRules? rules = null) =>
        findPlaces(ctx, c => new PlaceFinder(this, nodeTypeId, propertyId, Guid.Empty, Guid.Empty, c, rules, asStored: true).Outside(max, from));
    T findPlaces<T>(QueryContext? ctx, Func<QueryContext, T> find) {
        ctx ??= _defaultQueryCtx;
        enterReadLock(ctx);
        try {
            validateDatabaseState();
            _queryActivity.Record();
            return find(ctx);
        } finally {
            _lock.ExitReadLock();
        }
    }

    // One question, under the read lock. "This" is the node to be linked, made or not; "a place" the one at the other end.
    sealed class PlaceFinder {
        readonly DataStoreLocal _store;
        readonly Definition _definition;
        readonly NodeTypesByIds _nodes;
        readonly QueryContext _ctx;
        readonly RelationPropertyModel _property;
        readonly Relation _relation;
        readonly RelationRules _rules;
        readonly NodeTypeModel _type;
        readonly bool _thisIsTarget;
        readonly int _this; // 0 while it is not made
        readonly Guid _site;
        readonly bool _isTree, _placeSaysSite; // in a tree the two are in one site, that of the one above
        readonly HashSet<Guid> _placeTypes;
        readonly HashSet<Guid> _siteTypes; // the types at either end that are a site themselves
        readonly ReadableIds _readable;
        readonly Writer _writer;
        readonly bool _relationClosed;
        readonly Dictionary<Guid, (RelationRule[] limits, RelationRule[] defaults)> _own = [];
        readonly Dictionary<(Guid type, Guid site), RelationRule[]> _ofPlaces = [];
        readonly Dictionary<(Guid type, bool isTarget), int> _mostByType = [];
        readonly Dictionary<Guid, bool> _mayMakeIn = [];
        readonly Dictionary<int, Guid> _siteFrom = [];
        readonly Dictionary<RelationRuleEnd, Dictionary<int, bool>> _below = [];
        bool? _mayEditThis;

        public PlaceFinder(DataStoreLocal store, Guid nodeTypeId, Guid propertyId, Guid nodeId, Guid siteId, QueryContext ctx, RelationRules? rules, bool asStored = false) {
            _store = store;
            _definition = store._definition;
            _nodes = _definition.NodeTypeIndex;
            _ctx = ctx;
            _property = relationProperty(_definition.Datamodel, propertyId);
            _relation = _definition.Relations[_property.RelationId];
            _rules = rules ?? _relation.Model.GetDefaultRelationsRules();
            _thisIsTarget = _property.FromTargetToSource;
            if (nodeId != Guid.Empty && store._guids.TryGetId(nodeId, out int id) && _nodes.TryGetType(id, out var actual)) {
                _this = id;
                nodeTypeId = actual;
            } else if (!asStored) {
                nodeTypeId = _definition.Datamodel.ReplacementOf(nodeTypeId); // what it is made as
            }
            if (!_definition.NodeTypes.TryGetValue(nodeTypeId, out var type)) throw new ArgumentException("There is no node type with the id " + nodeTypeId + ". ");
            _type = type.Model;
            var (placeTypes, thisTypes) = _thisIsTarget ? (_relation.AllSourceTypes, _relation.AllTargetTypes) : (_relation.AllTargetTypes, _relation.AllSourceTypes);
            if (!thisTypes.Contains(nodeTypeId)) throw new ArgumentException(_type + " is not at that end of the relation " + _relation.Model + ". ");
            _placeTypes = placeTypes;
            _siteTypes = [.. placeTypes.Union(thisTypes).Where(t => _definition.NodeTypes[t].Model.ThisAndAllInheritedTypes.ContainsKey(NodeConstants.BaseCollectionId))];
            _isTree = _relation.RelationType == RelationType.OneToMany && placeTypes.Overlaps(thisTypes);
            _placeSaysSite = _isTree && _thisIsTarget;
            _site = siteId == Guid.Empty && !_placeSaysSite && _this != 0 && _nodes.TryGetFirstVersion(_this, out var version) ? siteOf(_this, version) : siteId;
            var ends = _thisIsTarget ? _relation.Model.SourceTypes : _relation.Model.TargetTypes;
            _readable = _nodes.Readable(ctx, ends.Count == 1 ? ends[0] : default, placeTypes);
            _writer = store.writerOf(ctx);
            var group = _relation.Model.WriteAccess;
            _relationClosed = group != NodeConstants.UserGroupUnspecified && !_writer.IsIn(group);
        }
        // each place is judged by the rules of the site it is in
        bool eachItsSite => _placeSaysSite && _site == Guid.Empty;

        public RelationPlaces Places(int max, int from) {
            var defaults = defaultsThatTakeIt();
            if (isFree()) return new() { Free = true, Defaults = defaults };
            int at = 0, full = 0, refused = 0;
            int? next = null;
            var places = new List<Guid>();
            foreach (var (place, ownFits) in candidates()) {
                if (at++ < from) continue;
                if (at - from > _store.PlacesLookedAt) {
                    next = at - 1;
                    break;
                }
                switch (judge(place, ownFits)) {
                    case RelationMatch.Full: full++; break;
                    case RelationMatch.Refused: refused++; break;
                    case RelationMatch.Fits when places.Count < max: places.Add(_store._guids.GetGuid(place)); break;
                    case RelationMatch.Fits: next = at - 1; break;
                }
                if (next != null) break;
            }
            return new() { Defaults = defaults, Places = [.. places], Next = next, Full = full, Refused = refused };
        }
        public RelationFit[] Fits(IReadOnlyList<Guid> others, bool leads) {
            var ids = new int[others.Count];
            for (var i = 0; i < ids.Length; i++) if (_store._guids.TryGetId(others[i], out int id) && _readable.Has(id)) ids[i] = id;
            var leading = leads && _placeSaysSite ? thatLead(ids) : [];
            return [.. ids.Select(id => id == 0 ? new RelationFit(RelationMatch.Missing, false) : new(judge(id), leading.Contains(id)))];
        }
        // the type's own end alone: a rule at the other end is found from there
        public RelationsOutside Outside(int max, int from) {
            var mine = _rules.Of(_type.Id, _thisIsTarget);
            if (mine.All(r => r.IsDefault || r.Anything)) return new();
            int at = 0;
            int? next = null;
            var links = new List<RelationLink>();
            foreach (var id in _nodes.GetAllNodeIdsForTypeFilteredByContext(_type.Id, _ctx).Enumerate()) {
                if (at++ < from) continue;
                if (at - from > _store.PlacesLookedAt || links.Count >= max) {
                    next = at - 1;
                    break;
                }
                if (!_nodes.TryGetFirstVersion(id, out var version) || !goesBy(version.TypeId, mine)) continue;
                foreach (var other in _relation.GetRelated(id, _thisIsTarget).Enumerate()) {
                    if (!_nodes.TryGetFirstVersion(other, out var otherVersion)) continue;
                    var site = _placeSaysSite ? siteOf(other, otherVersion) : siteOf(id, version);
                    if (!holds(ownIn(site).limits, e => e.Reach == RelationRuleReach.Itself ? isNamed(other, e) : isBelow(other, e)))
                        links.Add(new(_store._guids.GetGuid(id), _store._guids.GetGuid(other)));
                }
            }
            return new() { Links = [.. links], Next = next, Looked = (next ?? at) - Math.Min(from, at) };
        }
        // a type inheriting this one may have rules of its own, which are asked about by themselves
        bool goesBy(Guid type, RelationRule[] rules) => type == _type.Id || _rules.Of(type, _thisIsTarget).SequenceEqual(rules);
        // those with a place somewhere below them, found by going up from the places
        HashSet<int> thatLead(int[] ids) {
            var asked = ids.Where(id => id != 0 && _relation.CountRelated(id, false) > 0 && (_this == 0 || !wouldBeBelowItself(id))).ToHashSet();
            if (isFree()) return asked;
            var open = new HashSet<int>(asked);
            var way = new HashSet<int>();
            var looked = 0;
            foreach (var (place, ownFits) in candidates()) {
                if (open.Count == 0 || ++looked > _store.PlacesLookedAt) return asked; // all of them, or too many to say
                if (judge(place, ownFits) != RelationMatch.Fits) continue;
                for (var at = above(_relation, place); at != 0 && way.Add(at); at = above(_relation, at)) open.Remove(at);
            }
            asked.ExceptWith(open);
            return asked;
        }
        bool isFree() => eachItsSite ? _rules.Of(_type.Id, _thisIsTarget).All(r => r.IsDefault || r.Anything) : ownIn(_site).limits.Length == 0;

        Guid[] defaultsThatTakeIt() {
            var named = eachItsSite ? _rules.Of(_type.Id, _thisIsTarget).Where(r => r.IsDefault) : ownIn(_site).defaults;
            var result = new List<Guid>();
            foreach (var id in named.SelectMany(r => r.Others).Select(all => all[0].NodeId).Distinct()) {
                if (!_store._guids.TryGetId(id, out int place) || !_readable.Has(place)) continue;
                // named for another site than the one it is in
                if (eachItsSite && _nodes.TryGetFirstVersion(place, out var version) && !ownIn(siteOf(place, version)).defaults.Any(r => r.Others.Any(all => all[0].NodeId == id))) continue;
                if (judge(place) != RelationMatch.Fits) continue;
                result.Add(id);
                if (!_property.IsMany) break;
            }
            return [.. result];
        }

        // ---- the nodes the rules may allow, and what is said of each ----

        // In the same order each time, as a page goes on where the last one ended. Each alternative is followed by one of the
        // ends it names and tested for the rest; ownFits is when that end is all its own rules say.
        IEnumerable<(int place, bool ownFits)> candidates() {
            RelationRule[] limits;
            if (eachItsSite) {
                limits = [.. _rules.Of(_type.Id, _thisIsTarget).Where(r => !r.IsDefault)];
                // free in the sites that have no rules of their own
                if (!limits.Any(r => r.For.Length == 0) || limits.Any(r => r.Anything)) return everyNode().Select(id => (id, false));
            } else {
                limits = ownIn(_site).limits;
            }
            var alternatives = limits.SelectMany(r => r.Others).ToList();
            if (alternatives.Count != 1) return alternatives.SelectMany(found).Distinct().Select(id => (id, false));
            var known = alternatives[0].Length == 1 && cost(alternatives[0][0]) < 4 && (!eachItsSite || limits.All(r => r.For.Length == 0));
            return found(alternatives[0]).Select(id => (id, known));
        }
        // the quickest to follow first: a node, what is right below it, a type, what is below, everything
        int cost(RelationRuleEnd e) => e.Reach == RelationRuleReach.Itself ? (e.NodeId != Guid.Empty ? 0 : 2)
            : placeIsMoved(e) ? 4 : e.NodeId != Guid.Empty && e.Reach == RelationRuleReach.DirectlyBelow ? 1 : 3;
        IEnumerable<int> found(RelationRuleEnd[] all) {
            var by = all.MinBy(cost)!;
            // a type with very many nodes, in a branch that may hold few of them
            if (cost(by) == 2 && follow(by).Skip(_store.PlacesLookedAt).Any()) by = all.FirstOrDefault(e => cost(e) == 3 && !follow(e).Skip(_store.PlacesLookedAt).Any()) ?? by;
            return follow(by);
        }
        IEnumerable<int> follow(RelationRuleEnd e) {
            if (cost(e) == 4) return everyNode();
            if (e.NodeId == Guid.Empty && !_definition.NodeTypes.ContainsKey(e.NodeTypeId)) return []; // a type of a datamodel not in use yet
            if (cost(e) == 2) return _nodes.GetAllNodeIdsForTypeFilteredByContext(e.NodeTypeId, _ctx).Enumerate();
            // what a rule names need not be the user's to read
            IEnumerable<int> named = e.NodeId == Guid.Empty ? _nodes.GetAllNodeIdsForTypeNoFilter(e.NodeTypeId, true).Enumerate()
                : _store._guids.TryGetId(e.NodeId, out int id) ? [id] : [];
            return (e.Reach == RelationRuleReach.Itself ? named : below(treeOf(e), named, e.Reach == RelationRuleReach.AnywhereBelow)).Where(_readable.Has);
        }
        IEnumerable<int> everyNode() {
            var types = _thisIsTarget ? _relation.Model.SourceTypes : _relation.Model.TargetTypes;
            var sets = types.Select(t => _nodes.GetAllNodeIdsForTypeFilteredByContext(t, _ctx).Enumerate());
            return types.Count == 1 ? sets.First() : sets.SelectMany(ids => ids).Distinct();
        }
        static IEnumerable<int> below(Relation? tree, IEnumerable<int> named, bool atAnyDepth) {
            if (tree == null) yield break;
            var seen = new HashSet<int>(); // one named may be below another, and a relation may go in circles
            var waiting = new Stack<int>();
            foreach (var top in named) {
                waiting.Push(top);
                while (waiting.TryPop(out var id)) {
                    foreach (var child in tree.GetRelated(id, false).Enumerate()) {
                        if (atAnyDepth && !seen.Add(child)) continue;
                        yield return child;
                        if (atAnyDepth) waiting.Push(child);
                    }
                }
            }
        }

        RelationMatch judge(int place, bool ownFits = false) {
            if (!_nodes.TryGetFirstVersion(place, out var version)) return RelationMatch.Missing;
            if (!_placeTypes.Contains(version.TypeId) || _this != 0 && wouldBeBelowItself(place)) return RelationMatch.NotTaken;
            var placeSite = _isTree && !_thisIsTarget ? _site : siteOf(place, version);
            var site = _placeSaysSite ? placeSite : _site;
            if (_site != Guid.Empty && site != _site) return RelationMatch.OtherSite;
            if (!ownFits && !holds(ownIn(site).limits, e => placeIs(place, e))) return RelationMatch.OwnRules;
            if (!holds(ofPlace(version.TypeId, placeSite), e => thisIs(e, place))) return RelationMatch.OthersRules;
            if (_this != 0 && _relation.Contains(_this, place, _thisIsTarget)) return RelationMatch.Fits; // linked as it is
            if (!mayLink(place, site)) return RelationMatch.Refused;
            return isFull(place, version.TypeId, !_thisIsTarget) || _this != 0 && isFull(_this, _type.Id, _thisIsTarget) ? RelationMatch.Full : RelationMatch.Fits;
        }
        static bool holds(RelationRule[] limits, Func<RelationRuleEnd, bool> test) {
            if (limits.Length == 0) return true;
            foreach (var rule in limits) foreach (var all in rule.Others) if (Array.TrueForAll(all, e => test(e))) return true;
            return false;
        }

        // ---- the rules ----

        (RelationRule[] limits, RelationRule[] defaults) ownIn(Guid site) {
            if (_own.TryGetValue(site, out var own)) return own;
            var all = _rules.InForce(_type.Id, _thisIsTarget, site, typeOfSite(site));
            return _own[site] = ([.. all.Where(r => !r.IsDefault)], [.. all.Where(r => r.IsDefault)]);
        }
        RelationRule[] ofPlace(Guid type, Guid site) {
            if (_ofPlaces.TryGetValue((type, site), out var limits)) return limits;
            return _ofPlaces[(type, site)] = [.. _rules.InForce(type, !_thisIsTarget, site, typeOfSite(site)).Where(r => !r.IsDefault)];
        }
        Guid typeOfSite(Guid site) => site != Guid.Empty && _store._guids.TryGetId(site, out int id) && _nodes.TryGetType(id, out var type) ? type : Guid.Empty;
        // the site a node is in: itself when it is one, in a tree the closest above it, whatever collection it names, as
        // nodes made by code often name none; else the collection
        Guid siteOf(int id, metaAndType version) {
            if (_siteTypes.Contains(version.TypeId)) return _store._guids.GetGuid(id);
            var site = _isTree && _siteTypes.Count > 0 ? siteFrom(above(_relation, id)) : Guid.Empty;
            return site != Guid.Empty ? site : version.Meta.CollectionId;
        }
        Guid siteFrom(int id) {
            if (id == 0 || _siteFrom.TryGetValue(id, out var site)) return id == 0 ? Guid.Empty : _siteFrom[id];
            var way = new List<int>();
            for (var at = id; at != 0 && !_siteFrom.TryGetValue(at, out site); at = above(_relation, at)) {
                way.Add(at);
                _siteFrom[at] = site = _nodes.TryGetType(at, out var type) && _siteTypes.Contains(type) ? _store._guids.GetGuid(at) : Guid.Empty;
                if (site != Guid.Empty) break;
            }
            foreach (var one in way) _siteFrom[one] = site;
            return site;
        }
        Relation? treeOf(RelationRuleEnd e) => _definition.Relations.GetValueOrDefault(e.ViaRelationId); // none for one of a datamodel not in use yet

        // what a rule names, once the two are linked: in the relation's own tree one of them is then below the other
        bool placeIsMoved(RelationRuleEnd e) => !_thisIsTarget && e.ViaRelationId == _relation.Id;
        bool placeIs(int place, RelationRuleEnd e) {
            if (e.Reach == RelationRuleReach.Itself) return isNamed(place, e);
            if (placeIsMoved(e)) return thisIsNamed(e) || e.Reach == RelationRuleReach.AnywhereBelow && _this != 0 && isBelow(_this, e);
            return isBelow(place, e);
        }
        bool thisIs(RelationRuleEnd e, int place) {
            if (e.Reach == RelationRuleReach.Itself) return thisIsNamed(e);
            if (_thisIsTarget && e.ViaRelationId == _relation.Id) return isNamed(place, e) || e.Reach == RelationRuleReach.AnywhereBelow && isBelow(place, e);
            return _this != 0 && isBelow(_this, e);
        }
        bool isNamed(int id, RelationRuleEnd e) => e.NodeId != Guid.Empty ? _store._guids.TryGetId(e.NodeId, out int named) && named == id
            : _nodes.TryGetType(id, out var type) && _definition.NodeTypes.TryGetValue(e.NodeTypeId, out var wanted) && wanted.Model.ThisAndDescendingTypes.ContainsKey(type);
        bool thisIsNamed(RelationRuleEnd e) => _this != 0 ? isNamed(_this, e) : e.NodeId == Guid.Empty && _type.ThisAndAllInheritedTypes.ContainsKey(e.NodeTypeId);
        bool isBelow(int id, RelationRuleEnd e) {
            if (treeOf(e) is not { } tree) return false;
            var at = above(tree, id);
            if (e.Reach == RelationRuleReach.DirectlyBelow) return at != 0 && isNamed(at, e);
            // each node on the way up is asked about once, as places share most of it
            if (!_below.TryGetValue(e, out var known)) _below[e] = known = [];
            if (known.TryGetValue(id, out var below)) return below;
            var way = new List<int>();
            for (at = id; at != 0; at = above(tree, at)) {
                if (known.TryGetValue(at, out below)) break;
                known[at] = false; // where the way goes in a circle
                way.Add(at);
                if (above(tree, at) is var next && next != 0 && isNamed(next, e)) {
                    below = true;
                    break;
                }
            }
            foreach (var one in way) known[one] = below;
            return below;
        }
        static int above(Relation tree, int id) => tree.GetRelated(id, true) is { Count: > 0 } sources ? sources.First() : 0;
        bool wouldBeBelowItself(int place) {
            if (!_relation.Model.DisallowCircularReferences) return false;
            if (place == _this) return true;
            var (at, top) = _thisIsTarget ? (place, _this) : (_this, place);
            for (var steps = 0; at != 0 && steps < 10000; at = above(_relation, at), steps++) if (at == top) return true;
            return false;
        }

        // ---- what is left to put there, and who may ----

        bool isFull(int id, Guid type, bool isTarget) => mostIn(type, isTarget) is var most && most < int.MaxValue && _relation.CountRelated(id, isTarget) >= most;
        // how many a node of the type takes, where its end holds several; where it holds one, a link takes the place of the last
        int mostIn(Guid type, bool isTarget) {
            if (_mostByType.TryGetValue((type, isTarget), out var most)) return most;
            most = int.MaxValue;
            if (_relation.RelationType is RelationType.ManyMany or RelationType.ManyToMany || !isTarget && _relation.RelationType == RelationType.OneToMany) {
                most = isTarget && !_relation.IsSymmetric ? _relation.MaxCountFrom : _relation.MaxCountTo;
                foreach (var p in _definition.NodeTypes[type].Model.AllProperties.Values.OfType<RelationPropertyModel>()) {
                    if (p.RelationId == _relation.Id && p.MaxCount > 0 && (p.FromTargetToSource == isTarget || _relation.IsSymmetric)) most = Math.Min(most, p.MaxCount);
                }
            }
            return _mostByType[(type, isTarget)] = most;
        }
        // as validateWriteAccess: a new node may be linked by whoever may make it, one there is by whoever may edit either end
        bool mayLink(int place, Guid site) {
            if (_writer.IsAdmin) return true;
            if (_relationClosed) return false;
            if (_this != 0 || !_thisIsTarget || _relation.RelationType != RelationType.OneToMany) {
                // the links that give way to it are taken out by the same user
                var (source, target) = _thisIsTarget ? (place, _this) : (_this, place);
                foreach (var old in _relation.GetOtherRelationsThatNeedsToRemovedBeforeAdd(source, target)) if (!mayEditEither(old.Source, old.Target)) return false;
            }
            if (_this != 0) return mayEditEither(_this, place);
            if (!_mayMakeIn.TryGetValue(site, out var may)) _mayMakeIn[site] = may = _writer.IsIn(_store.defaultGroup(_type.EffectiveEditAccess, site, false));
            return may;
        }
        bool mayEditEither(int one, int other) => mayEdit(one) || mayEdit(other);
        bool mayEdit(int id) => id == _this ? _mayEditThis ??= mayEditNode(id) : mayEditNode(id);
        bool mayEditNode(int id) => _nodes.EveryVersion(id, v => _writer.IsIn(v.Meta.EditAccess != NodeConstants.UserGroupUnspecified ? v.Meta.EditAccess
            : _store.defaultGroup(_definition.NodeTypes[v.TypeId].Model.EffectiveEditAccess, v.Meta.CollectionId, false)));
    }
}
