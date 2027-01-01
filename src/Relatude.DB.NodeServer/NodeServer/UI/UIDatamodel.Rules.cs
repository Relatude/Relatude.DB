using System.Diagnostics;
using System.Text.Json;
using Relatude.DB.Datamodels;
using Relatude.DB.Datamodels.Properties;
using Relatude.DB.DataStores;
using Relatude.DB.Nodes;

namespace Relatude.DB.NodeServer.UI;

// The rule editor: what the rules of a relation's end say, and what they come to among the nodes there are, for a text
// that is not saved yet and in the draft it is written in.
sealed partial class UIDatamodel {
    const int placesShown = 100;
    static readonly TimeSpan countingTakes = TimeSpan.FromMilliseconds(400);

    sealed record RuleItem(Guid TypeId, Guid PropertyId, string? Text);
    /// <summary>Model is the draft, left out while it is what the database runs with.</summary>
    sealed record RulesPayload(Guid StoreId, JsonElement? Model, RuleItem[] Items, bool Count = false);

    object rulesCheck(RulesPayload p) {
        var c = container(p.StoreId);
        var store = c.IsOpen() ? c.Store : null;
        Datamodel dm;
        try {
            dm = modelOf(c, store, p);
        } catch (Exception error) {
            return p.Items.Select(_ => new { Problem = "The draft has something else that must be mended first. " + error.Message }).ToArray();
        }
        var words = new RelationRuleWords(dm, id => {
            if (store == null) return (shortId(id), dm.NodeTypes[NodeConstants.BaseNodeTypeId]);
            if (!store.Datastore.TryGet(id, out var n, countContext)) return (null, null);
            return (NodeName.Of(n) ?? "", dm.NodeTypes.GetValueOrDefault(n.NodeType) ?? store.Datastore.Datamodel.NodeTypes.GetValueOrDefault(n.NodeType));
        });
        return p.Items.Select(item => {
            if (!dm.TryReadRules(item.TypeId, item.PropertyId, item.Text, out var rules, out var problem)) return (object)new { Problem = char.ToUpperInvariant(problem[0]) + problem[1..] };
            var type = dm.NodeTypes[item.TypeId];
            var end = (RelationPropertyModel)type.AllProperties[item.PropertyId];
            var inForce = rules.Of(type.Id, end.FromTargetToSource);
            var found = p.Count && store != null ? new RuleCount(store, type, end, rules, inForce, words).Find() : null;
            return new { Problem = (string?)null, Says = inForce.Select(r => words.Statement(type, end, r)), Rules = inForce.Select(ruleView), Found = found };
        }).ToArray();
    }
    static string shortId(Guid id) => id.ToString()[..4] + "…" + id.ToString()[^4..];

    // the texts asked about are left out of it: they may be the ones that cannot be read
    Datamodel modelOf(NodeStoreContainer c, NodeStore? store, RulesPayload p) {
        if (p.Model == null && store != null) return store.Datastore.Datamodel;
        var dm = p.Model != null ? DatamodelJson.Deserialize(p.Model.Value.GetRawText())
            : c.DatamodelAsLoadedJson is { } json ? DatamodelJson.Deserialize(json) : c.LoadDatamodelFromSettings();
        dm.ApplyOverrides();
        foreach (var item in p.Items) {
            if (!dm.NodeTypes.TryGetValue(item.TypeId, out var type)) continue;
            if (type.Properties.TryGetValue(item.PropertyId, out var own)) { if (own is RelationPropertyModel r) r.Rules = null; }
            else if (type.PropertyOverrides?.TryGetValue(item.PropertyId, out var inherited) == true) inherited.Rules = null;
        }
        dm.EnsureInitalization();
        return dm;
    }

    static object ruleView(RelationRule rule) => new {
        rule.IsDefault,
        rule.Anything,
        rule.Nothing,
        Sites = rule.For.Select(endView),
        Others = rule.Others.Select(all => all.Select(endView)),
    };
    static object endView(RelationRuleEnd e) => new {
        NodeId = e.NodeId == Guid.Empty ? (Guid?)null : e.NodeId,
        TypeId = e.NodeId == Guid.Empty ? e.NodeTypeId : (Guid?)null,
        e.TypeName,
        Reach = e.Reach switch { RelationRuleReach.DirectlyBelow => "directly", RelationRuleReach.AnywhereBelow => "anywhere", _ => "itself" },
        e.Via,
    };

    /// <summary>What rules come to in the open database: where one of the type can go now, and what is somewhere else.</summary>
    sealed class RuleCount(NodeStore store, NodeTypeModel type, RelationPropertyModel end, RelationRules rules, RelationRule[] inForce, RelationRuleWords words) {
        readonly IDataStore _data = store.Datastore;
        readonly bool _isPlace = end.FromTargetToSource && RelationRuleWords.IsTree(store.Datastore.Datamodel, store.Datastore.Datamodel.Relations.GetValueOrDefault(end.RelationId) ?? new());

        public object Find() {
            var live = _data.Datamodel;
            if (!live.NodeTypes.TryGetValue(type.Id, out var known) || !known.AllProperties.ContainsKey(end.Id))
                return new { Notes = new[] { ModelNames.Of(type) + " is new in this draft, so there is no content to look at yet." } };
            var (free, places, morePlaces) = this.places();
            var (outside, looked, complete) = this.outside();
            var notes = named().Concat(defaults());
            if (!free && places.Count == 0 && !morePlaces) notes = notes.Append(_isPlace
                ? "There is no such place in this database yet, so nobody can make " + RelationRuleWords.A(type) + " in a CMS."
                : "Nothing in this database fits yet.");
            return new {
                Notes = notes.Distinct().ToArray(),
                Free = free,
                Places = places.Take(placesShown).Select(view).Where(v => v != null),
                MorePlaces = morePlaces || places.Count > placesShown,
                Outside = outside.Take(placesShown).Select(l => new { Node = view(l.Node), Other = view(l.Other) }).Where(l => l.Node != null),
                OutsideCount = outside.Count,
                Looked = looked,
                Complete = complete,
            };
        }
        object? view(Guid id) => _data.TryGet(id, out var n, countContext) ? UIQuery.RefView(store, _data.Datamodel, n) : null;

        (bool free, List<Guid> places, bool more) places() {
            var found = new List<Guid>();
            var began = Stopwatch.GetTimestamp();
            for (int? from = 0; from != null;) {
                var page = _data.GetRelationPlaces(type.Id, end.Id, default, placesShown + 1 - found.Count, from.Value, countContext, rules);
                if (page.Free) return (true, [], false);
                found.AddRange(page.Places);
                from = page.Next;
                if (from != null && (found.Count > placesShown || Stopwatch.GetElapsedTime(began) > countingTakes)) return (false, found, true);
            }
            return (false, found, false);
        }
        (List<RelationLink> links, int looked, bool complete) outside() {
            var links = new List<RelationLink>();
            var looked = 0;
            var began = Stopwatch.GetTimestamp();
            for (int? from = 0; from != null;) {
                var page = _data.GetRelationsOutsideRules(type.Id, end.Id, int.MaxValue, from.Value, countContext, rules);
                links.AddRange(page.Links);
                looked += page.Looked;
                from = page.Next;
                if (from != null && Stopwatch.GetElapsedTime(began) > countingTakes) return (links, looked, false);
            }
            return (links, looked, true);
        }
        // ids that are no node here, as when the rule was written for another database
        IEnumerable<string> named() => inForce.SelectMany(r => r.For.Concat(r.Others.SelectMany(all => all))).Where(e => e.NodeId != Guid.Empty).Select(e => e.NodeId).Distinct()
            .Where(id => !_data.TryGet(id, out _, countContext)).Select(id => "No node in this database has the id " + id + ".");
        IEnumerable<string> defaults() {
            foreach (var rule in inForce.Where(r => r.IsDefault)) {
                var sites = rule.For.Where(f => f.NodeId != Guid.Empty).Select(f => f.NodeId).DefaultIfEmpty().ToArray();
                foreach (var id in rule.Others.Select(all => all[0].NodeId)) {
                    foreach (var site in sites) {
                        var match = _data.FitsRelationRules(type.Id, end.Id, [id], default, site, false, countContext, rules)[0].Match;
                        var why = match switch {
                            RelationMatch.NotTaken => " cannot be linked to " + RelationRuleWords.A(type) + " here",
                            RelationMatch.OtherSite => " is not in " + words.Called(site),
                            RelationMatch.OwnRules => _isPlace ? " is not one of the places" : " is not one of those it can be linked to",
                            RelationMatch.OthersRules => " has rules of its own that do not take " + RelationRuleWords.A(type),
                            RelationMatch.Full => " holds as many as it may",
                            _ => null,
                        };
                        if (why != null) yield return words.Called(id) + why + (_isPlace ? ", so nothing goes there by itself." : ", so a new one does not start with it.");
                    }
                }
            }
        }
    }
}
