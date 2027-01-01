using System.Diagnostics.CodeAnalysis;

namespace Relatude.DB.Datamodels;

/// <summary>How far below the node it names a rule reaches.</summary>
public enum RelationRuleReach {
    /// <summary>The node itself.</summary>
    Itself,
    /// <summary>The nodes directly below it, written <c>/*</c>.</summary>
    DirectlyBelow,
    /// <summary>The nodes anywhere below it, written <c>/**</c>. Not the node itself.</summary>
    AnywhereBelow,
}

/// <summary>What a rule names: a node, or the nodes of a type and of those inheriting it, or what is below either.</summary>
public sealed class RelationRuleEnd {
    /// <summary>The node, or empty when a type is named.</summary>
    public Guid NodeId { get; init; }
    /// <summary>The type as written, or null when a node is named.</summary>
    public string? TypeName { get; init; }
    /// <summary>The type named.</summary>
    public Guid NodeTypeId { get; internal set; }
    public RelationRuleReach Reach { get; init; }
    /// <summary>The tree as written after "via", or null for the rule's own relation.</summary>
    public string? Via { get; init; }
    /// <summary>The relation "below" goes by, when <see cref="Reach"/> goes below.</summary>
    public Guid ViaRelationId { get; internal set; }
    public override string ToString() => (TypeName ?? NodeId.ToString())
        + Reach switch { RelationRuleReach.DirectlyBelow => "/*", RelationRuleReach.AnywhereBelow => "/**", _ => "" }
        + (Via == null ? "" : " via " + Via);
}

/// <summary>
/// One statement of the rules on a relation's end: which nodes one of a type may be related to, or which it is related
/// to by itself (<see cref="IsDefault"/>).
/// </summary>
public sealed class RelationRule {
    /// <summary>"This": the rule is for nodes of the type, and of the types inheriting it that say nothing themselves.</summary>
    public Guid NodeTypeId { get; internal set; }
    /// <summary>The relation property the rule is set on.</summary>
    public Guid PropertyId { get; internal set; }
    /// <summary>Whether nodes of the type are the relation's targets, and the ones named its sources.</summary>
    public bool ThisIsTarget { get; internal set; }
    /// <summary>A suggestion of what to relate a new node to, which limits nothing.</summary>
    public bool IsDefault { get; init; }
    /// <summary>The sites (collections, or types of them) the rule is for. Empty for every site without a rule of its own.</summary>
    public RelationRuleEnd[] For { get; init; } = [];
    /// <summary>Any node will do, written <c>*</c>.</summary>
    public bool Anything { get; init; }
    /// <summary>No node will do, written <c>none</c>. As a default, that there is none.</summary>
    public bool Nothing { get; init; }
    /// <summary>What the other node has to be: one of these, and all of what that one says.</summary>
    public RelationRuleEnd[][] Others { get; init; } = [];
    public override string ToString() => (For.Length == 0 ? "" : "for " + string.Join(", ", For.AsEnumerable()) + ": ")
        + (IsDefault ? "default " : "")
        + (Anything ? "*" : Nothing ? "none" : string.Join(", ", Others.Select(all => string.Join(" & ", all.AsEnumerable()))));
}

/// <summary>
/// The rules of a relation, from every type that has any. The database links freely whatever they say: they are for the
/// application, which can offer the places a node may go in, or put it there without asking. See
/// <see cref="RelationModel.GetDefaultRelationsRules"/>.
/// </summary>
public sealed class RelationRules {
    readonly Datamodel _datamodel;
    readonly bool _symmetric;
    readonly List<RelationRule> _rules = [];
    readonly Dictionary<(Guid nodeType, bool thisIsTarget), RelationRule[]> _byType = [];
    internal RelationRules(Datamodel datamodel, RelationModel relation) {
        _datamodel = datamodel;
        RelationId = relation.Id;
        _symmetric = relation.RelationType is RelationType.OneOne or RelationType.ManyMany;
    }
    public Guid RelationId { get; }
    /// <summary>Every statement, as each type says it.</summary>
    public IReadOnlyList<RelationRule> Rules => _rules;
    internal void Add(IEnumerable<RelationRule> rules) => _rules.AddRange(rules);
    internal bool TrySetOf(Guid nodeTypeId, bool thisIsTarget, RelationRule[] rules) => _byType.TryAdd((nodeTypeId, thisIsTarget), rules);
    /// <summary>
    /// The statements for nodes of a type at one end of the relation: the type's own, else those of the closest type it
    /// inherits from that has any. A symmetric relation has one end.
    /// </summary>
    public RelationRule[] Of(Guid nodeTypeId, bool thisIsTarget) => _byType.TryGetValue((nodeTypeId, thisIsTarget && !_symmetric), out var rules) ? rules : [];
    /// <summary>
    /// The statements that count for a node of a type in a site: the site's own if there are any, else those for every
    /// site, limits and defaults each by themselves. "Anything" and "no default" are left out, so no limits is no limit.
    /// </summary>
    public RelationRule[] InForce(Guid nodeTypeId, bool thisIsTarget, Guid siteId = default, Guid siteTypeId = default) {
        var all = Of(nodeTypeId, thisIsTarget);
        if (all.Length == 0) return all;
        var siteTypes = _datamodel.NodeTypes.TryGetValue(siteTypeId, out var siteType) ? siteType.ThisAndAllInheritedTypes : null;
        var limits = inSite(all.Where(r => !r.IsDefault));
        if (limits.Any(r => r.Anything)) limits = [];
        return [.. limits, .. inSite(all.Where(r => r.IsDefault)).Where(r => !r.Nothing)];
        List<RelationRule> inSite(IEnumerable<RelationRule> rules) {
            var own = rules.Where(r => r.For.Any(f => f.NodeId != Guid.Empty ? f.NodeId == siteId : siteTypes?.ContainsKey(f.NodeTypeId) == true)).ToList();
            return own.Count > 0 ? own : [.. rules.Where(r => r.For.Length == 0)];
        }
    }
}

/// <summary>Rules that cannot be read, or that name something the model does not have.</summary>
public sealed class RelationRulesException(IReadOnlyList<(Guid nodeTypeId, Guid propertyId, string message)> problems)
    : Exception(string.Join(" ", problems.Select(p => p.message))) {
    public IReadOnlyList<(Guid nodeTypeId, Guid propertyId, string message)> Problems { get; } = problems;
}

/// <summary>
/// The rules as text, as in <c>INewsSection; default 4544…1125; for 9f12…3a01: 7bf3…4315/**</c>. A Guid is always a
/// node and a name a type. Reading it says nothing of whether they are there, which the datamodel checks.
/// </summary>
public static class RelationRuleText {
    /// <summary>The statements in the text. None for an empty text.</summary>
    public static bool TryParse(string? text, [MaybeNullWhen(false)] out RelationRule[] rules, [MaybeNullWhen(true)] out string problem) {
        rules = null;
        problem = null;
        try {
            rules = new Reader(text ?? "").Statements();
            return true;
        } catch (Unreadable e) {
            problem = e.Message;
            return false;
        }
    }
    /// <summary>The text of the statements, one space after each sign.</summary>
    public static string Write(IEnumerable<RelationRule> rules) => string.Join("; ", rules);

    sealed class Unreadable(string message) : Exception(message);

    sealed class Reader(string text) {
        readonly List<string> _tokens = split(text);
        int _at;
        string? next => _at < _tokens.Count ? _tokens[_at] : null;

        public RelationRule[] Statements() {
            var result = new List<RelationRule>();
            while (next != null) {
                if (take(";")) continue;
                result.Add(statement());
                if (next is { } more && more != ";") throw new Unreadable("\"" + more + "\" was not expected after \"" + _tokens[_at - 1]
                    + "\". Put a comma between places where either will do, & where both have to hold, and ; between statements.");
            }
            return [.. result];
        }
        RelationRule statement() {
            var sites = new List<RelationRuleEnd>();
            if (takeWord("for")) {
                do {
                    var site = end("a site's id, or a type of site,");
                    if (site.Reach != RelationRuleReach.Itself) throw new Unreadable("\"" + site + "\": a site is named by itself, without /* or /**.");
                    sites.Add(site);
                } while (take(","));
                if (!take(":")) throw new Unreadable("the sites after \"for\" are followed by a colon, as in \"for " + sites[^1] + ": ...\".");
            }
            var isDefault = takeWord("default");
            var others = new List<RelationRuleEnd[]>();
            bool anything = false, nothing = false;
            do {
                if (take("*")) anything = true;
                else if (takeWord("none")) nothing = true;
                else {
                    var all = new List<RelationRuleEnd>();
                    do all.Add(end(isDefault ? "a node's id" : "a type's name or a node's id")); while (take("&"));
                    others.Add([.. all]);
                }
            } while (take(","));
            if ((anything ? 1 : 0) + (nothing ? 1 : 0) + Math.Min(others.Count, 1) > 1) throw new Unreadable("\"" + (nothing ? "none" : "*") + "\" stands alone, with no other places beside it.");
            if (isDefault && (anything || others.Any(o => o.Length != 1 || o[0].NodeId == Guid.Empty || o[0].Reach != RelationRuleReach.Itself)))
                throw new Unreadable("a default is a node, by its id, as in \"default 7bf3...\", or none.");
            return new() { IsDefault = isDefault, For = [.. sites], Anything = anything, Nothing = nothing, Others = [.. others] };
        }
        RelationRuleEnd end(string expected) {
            if (next is not { } word || isSign(word)) throw new Unreadable(expected + " was expected " + (next == null || next == ";" ? "at the end" : "before \"" + next + "\"") + ".");
            _at++;
            var isNode = Guid.TryParse(word, out var nodeId);
            if (isNode && nodeId == Guid.Empty) throw new Unreadable("the empty id is no node.");
            if (!isNode && !isName(word)) throw new Unreadable("\"" + word + "\" is neither the name of a type nor the id of a node.");
            var reach = RelationRuleReach.Itself;
            if (take("/")) reach = take("**") ? RelationRuleReach.AnywhereBelow : take("*") ? RelationRuleReach.DirectlyBelow
                    : throw new Unreadable("after \"" + word + "/\" goes * for directly below, or ** for anywhere below.");
            string? via = null;
            if (takeWord("via")) {
                if (reach == RelationRuleReach.Itself) throw new Unreadable("\"via\" names the tree that /* and /** go by, so it goes after one of them.");
                via = next != null && (isName(next) || Guid.TryParse(next, out _)) ? _tokens[_at++] : throw new Unreadable("\"via\" is followed by the name of a relation.");
            }
            return new() { NodeId = nodeId, TypeName = isNode ? null : word, Reach = reach, Via = via };
        }
        bool take(string sign) {
            if (next != sign) return false;
            _at++;
            return true;
        }
        bool takeWord(string word) {
            if (!string.Equals(next, word, StringComparison.OrdinalIgnoreCase)) return false;
            _at++;
            return true;
        }
        const string signs = ",;&:/*";
        static bool isSign(string token) => signs.Contains(token[0]);
        static bool isName(string word) => word.Split('.', '+').All(part => part.Length > 0 && (char.IsLetter(part[0]) || part[0] == '_') && part.All(c => char.IsLetterOrDigit(c) || c == '_'));
        static List<string> split(string text) {
            var tokens = new List<string>();
            for (var i = 0; i < text.Length;) {
                if (char.IsWhiteSpace(text[i])) { i++; continue; }
                var from = i++;
                if (signs.Contains(text[from])) {
                    if (text[from] == '*' && i < text.Length && text[i] == '*') i++;
                } else {
                    while (i < text.Length && !char.IsWhiteSpace(text[i]) && !signs.Contains(text[i])) i++;
                }
                tokens.Add(text[from..i]);
            }
            return tokens;
        }
    }
}
