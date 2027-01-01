using Relatude.DB.Datamodels.Properties;

namespace Relatude.DB.Datamodels;

/// <summary>
/// The rules of relations as sentences: "An Article goes in a News section." One wording for all who tell someone of a
/// rule, as the datamodel editor, a wizard and a refusal do.
/// </summary>
/// <param name="node">The name and type of a node, as the reader may know them: no type for one that is gone or not theirs to
/// read, no name for one that is not saved yet.</param>
public class RelationRuleWords(Datamodel datamodel, Func<Guid, (string? Name, NodeTypeModel? Type)> node) {
    /// <summary>Whether the relation's ends hold the same nodes, one above many, as a page tree's do.</summary>
    public static bool IsTree(Datamodel datamodel, RelationModel relation) {
        if (relation.RelationType != RelationType.OneToMany) return false;
        HashSet<Guid> all(IEnumerable<Guid> types) => [.. types.Where(datamodel.NodeTypes.ContainsKey).SelectMany(t => datamodel.NodeTypes[t].ThisAndDescendingTypes.Keys)];
        return all(relation.SourceTypes).Overlaps(all(relation.TargetTypes));
    }
    bool isTree(RelationPropertyModel end) => IsTree(datamodel, datamodel.Relations[end.RelationId]);

    /// <summary>The type with its article: "an Article".</summary>
    public static string A(NodeTypeModel type) {
        var name = ModelNames.Of(type);
        var vowel = "aeioAEIO".Contains(name[0]) || (name[0] is 'u' or 'U' && !name.StartsWith("us", StringComparison.OrdinalIgnoreCase) && !name.StartsWith("uni", StringComparison.OrdinalIgnoreCase));
        return (vowel ? "an " : "a ") + name;
    }
    string a(Guid type) => datamodel.NodeTypes.TryGetValue(type, out var t) ? A(t) : "a node of a type that is gone";

    /// <summary>A node in a sentence: its name, else what it is.</summary>
    public string Called(Guid id) => node(id) switch {
        (_, null) => "a node you may not read, or that is gone",
        ("", { } type) => A(type) + " with no name",
        (null, { } type) => "the new " + ModelNames.Of(type),
        ({ } name, _) => "“" + name + "”",
    };

    /// <summary>What limits a node of the type at the end, as a sentence. Null when nothing does.</summary>
    /// <param name="inForce">The statements that count (<see cref="RelationRules.InForce"/>); defaults among them are left out.</param>
    public string? Limits(NodeTypeModel type, RelationPropertyModel end, IEnumerable<RelationRule> inForce) {
        var limits = inForce.Where(r => !r.IsDefault && !r.Anything).ToArray();
        return limits.Length == 0 ? null : limit(type, end, limits) + ".";
    }
    string limit(NodeTypeModel type, RelationPropertyModel end, RelationRule[] limits) {
        var places = limits.SelectMany(r => r.Others).Select(all => other(end, all)).Distinct().ToArray();
        if (!isTree(end)) return "“" + ModelNames.Of(end) + "” of " + A(type) + " takes " + (places.Length == 0 ? "nothing" : either(places));
        if (end.FromTargetToSource) return places.Length == 0 ? "There is no place for " + A(type) : upper(A(type)) + " goes in " + either(places);
        return places.Length == 0 ? "Nothing goes in " + A(type) : "Only " + either(places) + " goes in " + A(type);
    }
    /// <summary>Where a new one goes by itself, as a sentence. Null for nowhere, as when what the rule names is gone or not for the reader.</summary>
    public string? Default(NodeTypeModel type, RelationPropertyModel end, IEnumerable<RelationRule> inForce) {
        var places = inForce.Where(r => r.IsDefault && !r.Nothing).SelectMany(r => r.Others).Select(all => all[0].NodeId).Where(id => node(id).Type != null).Select(Called).Distinct().ToArray();
        if (places.Length == 0) return null;
        return isTree(end) && end.FromTargetToSource ? "A new " + ModelNames.Of(type) + " goes in " + either(places) + " by itself."
            : "“" + ModelNames.Of(end) + "” of a new " + ModelNames.Of(type) + " starts as " + all(places) + ".";
    }
    /// <summary>One statement by itself, with the sites it is for.</summary>
    public string Statement(NodeTypeModel type, RelationPropertyModel end, RelationRule rule) {
        var says = rule.Anything ? "There is no limit." : rule is { IsDefault: true, Nothing: true } ? "There is no default."
            : rule.IsDefault ? Default(type, end, [rule]) ?? "Its default is a node you may not read, or that is gone." : Limits(type, end, [rule])!;
        if (rule.For.Length == 0) return says;
        return "In " + either([.. rule.For.Select(f => f.NodeId != Guid.Empty ? Called(f.NodeId) : a(f.NodeTypeId))]) + ": " + (says.StartsWith('“') ? says : char.ToLowerInvariant(says[0]) + says[1..]);
    }
    /// <summary>Why two nodes may not be linked: the rule of one of them, and what it says no to.</summary>
    public string Refusal(NodeTypeModel type, RelationPropertyModel end, RelationRule[] limits, Guid self, Guid related) {
        var (above, below) = end.FromTargetToSource ? (related, self) : (self, related);
        string known(Guid id) => node(id) is (_, { } t) && !limits.SelectMany(r => r.Others).Any(all => all.Any(e => e.NodeId == id)) && Called(id).StartsWith('“') ? ", " + A(t) : "";
        return limit(type, end, limits) + ", so " + Called(below)
            + (isTree(end) ? " cannot go in " + Called(above) + (end.FromTargetToSource ? known(above) : "") : " cannot be linked to " + Called(above)) + ".";
    }

    // what the other node has to be, all of what is said of it
    string other(RelationPropertyModel end, RelationRuleEnd[] all) {
        var what = all.Where(e => e.Reach == RelationRuleReach.Itself).OrderBy(e => e.NodeId == Guid.Empty).Select(e => e.NodeId != Guid.Empty ? Called(e.NodeId) : a(e.NodeTypeId)).ToArray();
        var where = all.Where(e => e.Reach != RelationRuleReach.Itself)
            .Select(e => (e.Reach == RelationRuleReach.DirectlyBelow ? "right below " : "anywhere below ") + (e.NodeId != Guid.Empty ? Called(e.NodeId) : a(e.NodeTypeId))).ToArray();
        var relation = datamodel.Relations[end.RelationId];
        var taken = end.FromTargetToSource ? relation.SourceTypes : relation.TargetTypes;
        return (what.Length > 0 ? string.Join(" that is ", what) : taken.Count == 1 ? a(taken[0]) : "a node") + (where.Length == 0 ? "" : " " + string.Join(" and ", where));
    }
    static string either(string[] items) => list(items, " or ");
    static string all(string[] items) => list(items, " and ");
    static string list(string[] items, string last) => items.Length < 2 ? string.Concat(items) : string.Join(", ", items[..^1]) + last + items[^1];
    static string upper(string text) => char.ToUpperInvariant(text[0]) + text[1..];
}
