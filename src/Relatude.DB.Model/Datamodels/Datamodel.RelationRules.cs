using System.Diagnostics.CodeAnalysis;
using System.Text.Json.Serialization;
using Relatude.DB.Datamodels.Properties;

namespace Relatude.DB.Datamodels;

public partial class Datamodel {
    /// <summary>
    /// Part of a model read on its own, as one source is: rules may name types that are in the rest, so they are not read.
    /// </summary>
    [JsonIgnore]
    public bool IsPartial { get; set; }

    readonly Dictionary<(Guid nodeType, Guid property), string?> _rulesBeforeOverride = [];

    // The rules types set on their ends of relations (RelationPropertyModel.Rules, PropertyOverride.Rules). What the code
    // says wrong stops the model, and an override of the database's is skipped with a notice, as with ReplaceType.
    void resolveRelationRules() {
        foreach (var r in Relations.Values) r.Rules = new RelationRules(this, r);
        if (IsPartial) return;
        var problems = new List<(Guid, Guid, string)>();
        foreach (var t in NodeTypes.Values) {
            foreach (var p in t.Properties.Values.OfType<RelationPropertyModel>()) read(t, p, p.Rules, before => p.Rules = before);
            if (t.PropertyOverrides == null) continue;
            foreach (var (propertyId, o) in t.PropertyOverrides) {
                if (string.IsNullOrWhiteSpace(o.Rules) || !t.AllProperties.TryGetValue(propertyId, out var p)) continue;
                if (p is RelationPropertyModel r) read(t, r, o.Rules, before => o.Rules = before);
                else notice(t.FullName + " overrides Rules of " + p.CodeName + ", which a " + p.PropertyType + " property does not have; it is ignored. ");
            }
        }
        if (problems.Count > 0) throw new RelationRulesException(problems);
        foreach (var relation in Relations.Values.Where(r => r.Rules!.Rules.Count > 0)) resolvePerType(relation.Rules!, notice);

        void read(NodeTypeModel t, RelationPropertyModel p, string? text, Action<string?> goBack) {
            if (string.IsNullOrWhiteSpace(text)) return;
            if (tryReadRules(t, p, text, out var rules, out var problem)) {
                Relations[p.RelationId].Rules!.Add(rules);
            } else if (_rulesBeforeOverride.Remove((t.Id, p.Id), out var before)) {
                notice("The override of Rules on " + t.FullName + "." + p.CodeName + " (\"" + text + "\") is skipped: " + problem + " ");
                goBack(before);
                read(t, p, before, goBack);
            } else {
                problems.Add((t.Id, p.Id, "The rules on " + t.FullName + "." + p.CodeName + " (\"" + text + "\") cannot be used: " + problem));
            }
        }
    }
    /// <summary>
    /// The rules of a relation as they would be with another text on a type's end of it: for an editor to say what the
    /// text comes to before it is used. The datamodel, which has to be initialized, stays as it is.
    /// </summary>
    public bool TryReadRules(Guid nodeTypeId, Guid propertyId, string? text, [MaybeNullWhen(false)] out RelationRules rules, [MaybeNullWhen(true)] out string problem) {
        rules = null;
        if (!NodeTypes.TryGetValue(nodeTypeId, out var t) || !t.AllProperties.TryGetValue(propertyId, out var found) || found is not RelationPropertyModel p) {
            problem = "the type has no such end of a relation.";
            return false;
        }
        if (!tryReadRules(t, p, text ?? "", out var own, out problem)) return false;
        var relation = Relations[p.RelationId];
        rules = new RelationRules(this, relation);
        rules.Add(relation.GetDefaultRelationsRules().Rules.Where(r => r.NodeTypeId != t.Id || r.PropertyId != p.Id));
        rules.Add(own);
        resolvePerType(rules, _ => { });
        return true;
    }
    // as resolvePropertySettingsPerType: the most specific type that says something wins
    void resolvePerType(RelationRules rules, Action<string> notice) {
        var byProperty = rules.Rules.GroupBy(r => r.PropertyId).Select(g => (property: g.Key, saying: g.GroupBy(r => r.NodeTypeId).ToList())).ToList();
        foreach (var t in NodeTypes.Values) {
            foreach (var (propertyId, saying) in byProperty) {
                var relevant = saying.Where(s => t.ThisAndAllInheritedTypes.ContainsKey(s.Key)).ToList();
                if (relevant.Count == 0) continue;
                var p = (RelationPropertyModel)Properties[propertyId];
                var closest = relevant.Where(c => !relevant.Any(o => o != c && NodeTypes[o.Key].ThisAndAllInheritedTypes.ContainsKey(c.Key))).ToList();
                var inForce = closest[0];
                if (closest.Select(RelationRuleText.Write).Distinct().Count() > 1) {
                    notice(t.FullName + " gets different values for Rules of " + p.CodeName + " from " + string.Join(" and ", closest.Select(c => NodeTypes[c.Key].FullName))
                        + ", so it uses what " + NodeTypes[p.NodeType].FullName + " declares. Override it on " + t.FullName + " to choose. ");
                    inForce = relevant.FirstOrDefault(r => r.Key == p.NodeType);
                }
                if (inForce == null || rules.TrySetOf(t.Id, p.FromTargetToSource, [.. inForce])) continue;
                notice(t.FullName + " has more than one property with rules at the same end of " + Relations[rules.RelationId].FullName() + "; those of " + p.CodeName + " are not used. ");
            }
        }
    }
    bool tryReadRules(NodeTypeModel t, RelationPropertyModel p, string text, [MaybeNullWhen(false)] out RelationRule[] rules, [MaybeNullWhen(true)] out string problem) {
        if (!RelationRuleText.TryParse(text, out rules, out problem)) return false;
        problem = problemWith(p, rules);
        foreach (var rule in rules) {
            rule.NodeTypeId = t.Id;
            rule.PropertyId = p.Id;
            rule.ThisIsTarget = p.FromTargetToSource;
        }
        return problem == null;
    }
    string? problemWith(RelationPropertyModel p, RelationRule[] rules) {
        var relation = Relations[p.RelationId];
        var otherTypes = p.FromTargetToSource ? relation.SourceTypes : relation.TargetTypes;
        foreach (var site in rules.SelectMany(r => r.For).Where(f => f.TypeName != null)) {
            if (!TryFindReplacedType(site.TypeName, out var type, out var problem)) return problem + ".";
            if (!type.ThisAndAllInheritedTypes.ContainsKey(NodeConstants.BaseCollectionId)) return type.FullName + " is not a type of site: it does not inherit from the type of collections.";
            site.NodeTypeId = type.Id;
        }
        foreach (var end in rules.SelectMany(r => r.Others).SelectMany(o => o)) {
            NodeTypeModel? type = null;
            if (end.TypeName != null) {
                if (!TryFindReplacedType(end.TypeName, out type, out var problem)) return problem + ".";
                end.NodeTypeId = type.Id;
            }
            if (end.Reach == RelationRuleReach.Itself) {
                if (type != null && !meet(type, otherTypes)) return relation.FullName() + " takes no " + type.FullName + " at that end.";
                continue;
            }
            var tree = relation;
            if (end.Via != null && !tryFindRelation(end.Via, out tree, out var notFound)) return notFound;
            if (tree.RelationType != RelationType.OneToMany) return end.Via == null
                    ? "\"" + end + "\" is below something in a tree, and " + relation.FullName() + " is not one. Name the tree, as in \"" + end + " via MyTree\"."
                    : tree.FullName() + " is not a tree: only in a one to many relation is something below something else.";
            if (!otherTypes.Any(o => NodeTypes.TryGetValue(o, out var other) && meet(other, tree.TargetTypes))) return "\"" + end + "\": the nodes at that end of " + relation.FullName()
                    + " are below nothing in " + tree.FullName() + "." + (end.Via == null ? " Name the tree they are in, as in \"" + end + " via MyTree\"." : "");
            if (type != null && !meet(type, tree.SourceTypes)) return "\"" + end + "\": " + type.FullName + " has nothing below it in " + tree.FullName() + ".";
            end.ViaRelationId = tree.Id;
        }
        foreach (var all in rules.SelectMany(r => r.Others)) {
            var types = all.Where(e => e.TypeName != null && e.Reach == RelationRuleReach.Itself).Select(e => NodeTypes[e.NodeTypeId]).ToList();
            if (types.Count > 1 && !types[0].ThisAndDescendingTypes.Keys.Any(id => types.All(t => t.ThisAndDescendingTypes.ContainsKey(id))))
                return "no type is both " + string.Join(" and ", types.Select(t => t.FullName)) + ". Put a comma between them where either will do.";
        }
        foreach (var same in rules.GroupBy(r => string.Join(",", r.For.Select(f => f.ToString()).Order(StringComparer.OrdinalIgnoreCase)))) {
            var where = same.Key.Length == 0 ? "" : " for " + same.Key;
            var limits = same.Where(r => !r.IsDefault).ToList();
            var defaults = same.Where(r => r.IsDefault && !r.Nothing).SelectMany(r => r.Others).ToList();
            if (limits.Count > 1 && limits.FirstOrDefault(r => r.Anything || r.Nothing) is { } alone) return "\"" + (alone.Nothing ? "none" : "*") + "\" and other places are both given" + where + ".";
            if (defaults.Count > 0 && limits.Any(r => r.Nothing)) return "there is a default" + where + ", though nothing may be related.";
            if (defaults.Count > 1 && !p.IsMany) return p.CodeName + " holds one node, and there are " + defaults.Count + " defaults" + where + ".";
        }
        return null;
    }
    // whether a node can be both of the type and of one of the others
    bool meet(NodeTypeModel type, List<Guid> others) => others.Any(o => NodeTypes.TryGetValue(o, out var other) && other.ThisAndDescendingTypes.Keys.Any(type.ThisAndDescendingTypes.ContainsKey));
    bool tryFindRelation(string idOrName, [MaybeNullWhen(false)] out RelationModel relation, [MaybeNullWhen(true)] out string problem) {
        problem = null;
        if (Guid.TryParse(idOrName, out var id) && Relations.TryGetValue(id, out relation)) return true;
        bool named(string name) => string.Equals(name, idOrName, StringComparison.OrdinalIgnoreCase);
        var found = Relations.Values.Where(r => named(r.FullName())).ToList();
        if (found.Count == 0) found = [.. Relations.Values.Where(r => named(r.CodeName))];
        relation = found.Count == 1 ? found[0] : null;
        if (relation != null) return true;
        problem = found.Count == 0 ? "no relation of the datamodel is named \"" + idOrName + "\"."
            : "more than one relation has the name \"" + idOrName + "\" (" + string.Join(", ", found.Select(r => r.FullName())) + "): give the full name.";
        return false;
    }
}
