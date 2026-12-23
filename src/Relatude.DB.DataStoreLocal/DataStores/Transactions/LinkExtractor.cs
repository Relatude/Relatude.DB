using System.Net;
using System.Text.RegularExpressions;
using Relatude.DB.Common;
using Relatude.DB.Datamodels;
using Relatude.DB.Datamodels.Properties;
using Relatude.DB.Web;
namespace Relatude.DB.DataStores.Transactions;

/// <summary>
/// The links of a version of a node, read from its values: every Reference and References value, and in its HTML and
/// Markdown every stored link (an rdb: token, wherever it is written), <c>href</c>, <c>src</c>, <c>poster</c>, each
/// candidate of a <c>srcset</c>, and Markdown's <c>](url)</c>, <c>&lt;url&gt;</c> and <c>[id]: url</c>, in the node's
/// inner nodes too, and every mirror in its embedded lists, as a link to the node whose content it shows. Relations
/// are not links: they have both ends. Nothing is asked of the store but what a stored link names, so a version is
/// read the same whenever it is read.
/// </summary>
internal sealed class LinkExtractor(DataStoreLocal db) {
    /// <summary>Raised when the same values would give other links, so that every version is read again (the index record).</summary>
    public const int Version = 1;

    sealed class TypePlan {
        public Guid[] Html = [];
        public Guid[] Markdown = [];
        public Guid[] References = [];
        public Guid[] ReferenceLists = [];
        public Guid[] Embedded = [];
        public Guid[] Lists = []; // every embedded property: a mirror can be in any
        public bool Bears;
    }
    Dictionary<Guid, TypePlan>? _plans;
    Dictionary<Guid, TypePlan> plans() {
        var plans = _plans;
        if (plans != null) return plans;
        plans = [];
        var dm = db.Datamodel;
        foreach (var type in dm.NodeTypes.Values) {
            var properties = type.AllProperties.Values;
            var plan = new TypePlan {
                Html = [.. properties.OfType<StringPropertyModel>().Where(p => p.StringType == StringValueType.HTML).Select(p => p.Id)],
                Markdown = [.. properties.OfType<StringPropertyModel>().Where(p => p.StringType == StringValueType.Markdown).Select(p => p.Id)],
                References = [.. properties.OfType<ReferencePropertyModel>().Select(p => p.Id)],
                ReferenceLists = [.. properties.OfType<ReferencesPropertyModel>().Select(p => p.Id)],
                Lists = [.. properties.OfType<EmbeddedPropertyModel>().Select(p => p.Id)],
            };
            plan.Bears = plan.Html.Length + plan.Markdown.Length + plan.References.Length + plan.ReferenceLists.Length > 0;
            plans[type.Id] = plan;
        }
        // an embedded property bears links when a type its inner nodes may be of does, at any depth
        var embedded = dm.NodeTypes.Values.ToDictionary(t => t.Id, t => t.AllProperties.Values.OfType<EmbeddedPropertyModel>()
            .Select(p => (p.Id, Inner: innerTypesOf(dm, p))).ToArray());
        var bearing = dm.NodeTypes.Keys.ToDictionary(id => id, _ => new HashSet<Guid>());
        for (var changed = true; changed;) {
            changed = false;
            foreach (var (typeId, properties) in embedded) {
                foreach (var (propertyId, inner) in properties) {
                    if (bearing[typeId].Contains(propertyId) || !inner.Any(i => plans[i].Bears)) continue;
                    bearing[typeId].Add(propertyId);
                    plans[typeId].Bears = true;
                    changed = true;
                }
            }
        }
        foreach (var (typeId, properties) in bearing) plans[typeId].Embedded = [.. properties];
        _plans = plans; // benign race: the same content if built twice
        return plans;
    }
    static Guid[] innerTypesOf(Datamodel dm, EmbeddedPropertyModel p) => [.. dm.NodeTypes.Values.Where(t => p.IncludeTypes switch {
        IncludeTypeOptions.ThisTypeOnly => p.InnerNodeTypes.Contains(t.Id),
        IncludeTypeOptions.DescendingTypesOnly => !p.InnerNodeTypes.Contains(t.Id) && p.InnerNodeTypes.Any(t.ThisAndAllInheritedTypes.ContainsKey),
        _ => p.InnerNodeTypes.Any(t.ThisAndAllInheritedTypes.ContainsKey),
    }).Select(t => t.Id)];

    /// <summary>
    /// Whether nodes of the type can hold a link: it has a property that does. A mirror is not counted: any embedded
    /// list can hold one, and a node of a type that bears no link is indexed for those it holds (queueMirrorLinks).
    /// </summary>
    public bool Bears(Guid nodeTypeId) => plans().TryGetValue(nodeTypeId, out var plan) && plan.Bears;
    /// <summary>The type's properties that can hold a link, in a fixed order: what the index record keeps of it.</summary>
    public Guid[] BearingProperties(Guid nodeTypeId) {
        if (!plans().TryGetValue(nodeTypeId, out var plan) || !plan.Bears) return [];
        return [.. plan.Html.Concat(plan.Markdown).Concat(plan.References).Concat(plan.ReferenceLists).Concat(plan.Embedded).Order()];
    }

    /// <summary>The links of one version: a node without revisions, or a revision, never a revision container.</summary>
    public List<NodeLink> Extract(INodeData version) {
        List<NodeLink> links = [];
        extract(version, [], links, 8);
        return links;
    }
    /// <summary>
    /// What the index holds of a version: the nodes it links to, but itself, and the URLs, each once and in a fixed
    /// order, so that the same links give the same values.
    /// </summary>
    public (Guid[] Nodes, string[] Urls) Targets(INodeData version) {
        var links = Extract(version);
        if (links.Count == 0) return ([], []);
        var self = version.Id;
        var nodes = links.Where(l => l.Node is { } id && id != self).Select(l => l.Node!.Value).Distinct().Order().ToArray();
        var urls = links.Where(l => l.Url != null).Select(l => l.Url!).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        return (nodes, urls);
    }
    void extract(INodeData node, NodeLinkStep[] path, List<NodeLink> links, int depthLeft) {
        if (!plans().TryGetValue(node.NodeType, out var plan) || (!plan.Bears && plan.Lists.Length == 0)) return;
        foreach (var pid in plan.References) {
            if (node.TryGetValue(pid, out var v) && v is Guid id && id != Guid.Empty) {
                links.Add(new() { Kind = NodeLinkKind.Reference, PropertyId = pid, Path = path, Node = id, Written = id.ToString() });
            }
        }
        foreach (var pid in plan.ReferenceLists) {
            if (!node.TryGetValue(pid, out var v) || v is not Guid[] ids) continue;
            for (var i = 0; i < ids.Length; i++) {
                if (ids[i] == Guid.Empty) continue;
                links.Add(new() { Kind = NodeLinkKind.Reference, PropertyId = pid, Path = path, Node = ids[i], Written = ids[i].ToString(), Index = i });
            }
        }
        foreach (var pid in plan.Html) if (node.TryGetValue(pid, out var v) && v is string { Length: > 0 } s) scan(s, false, pid, path, links);
        foreach (var pid in plan.Markdown) if (node.TryGetValue(pid, out var v) && v is string { Length: > 0 } s) scan(s, true, pid, path, links);
        if (depthLeft == 0) return;
        foreach (var pid in plan.Lists) {
            if (!node.TryGetValue(pid, out var v) || v is not IInnerNodeDataMap map) continue;
            var index = 0;
            foreach (var inner in map) {
                if (inner.MirrorMark is { } mark) links.Add(new() { Kind = NodeLinkKind.Mirror, PropertyId = pid, Path = path, Node = mark[0], Written = inner.Id.ToString(), Index = index });
                else extract(inner, [.. path, new(pid, inner.Id)], links, depthLeft - 1);
                index++;
            }
        }
    }

    static readonly Regex _attributes = new("\\b(?<a>href|src|poster|srcset)\\s*=\\s*(?:\"(?<u>[^\"]*)\"|'(?<u>[^']*)')", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    static readonly Regex _markdownLinks = new("\\]\\(\\s*<?(?<u>[^)\\s>]+)", RegexOptions.Compiled);
    static readonly Regex _markdownAutolinks = new("<(?<u>(?:https?://|ftp://|mailto:|tel:)[^<>\\s]+)>", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    static readonly Regex _markdownDefinitions = new("^[ \\t]{0,3}\\[[^\\]\\r\\n]+\\]:[ \\t]*<?(?<u>[^\\s>]+)", RegexOptions.Multiline | RegexOptions.Compiled);

    readonly record struct Found(int At, int Length, string Raw, NodeLinkKind Kind, bool Encoded, bool Loose = false);

    void scan(string content, bool markdown, Guid propertyId, NodeLinkStep[] path, List<NodeLink> links) {
        if (content.IndexOf(UrlSystem.TokenScheme, StringComparison.Ordinal) < 0 && content.IndexOf('=') < 0 && content.IndexOf("](", StringComparison.Ordinal) < 0
            && !(markdown && (content.Contains('<') || content.Contains("]:")))) return; // nothing a link is written with
        List<Found> found = [];
        foreach (Match m in _attributes.Matches(content)) {
            var value = m.Groups["u"];
            var name = m.Groups["a"].Value;
            if (name.Equals("srcset", StringComparison.OrdinalIgnoreCase)) {
                addSrcSet(value.Value, value.Index, found);
            } else if (value.Length > 0) {
                found.Add(new(value.Index, value.Length, value.Value, name.Equals("href", StringComparison.OrdinalIgnoreCase) ? NodeLinkKind.Link : NodeLinkKind.Source, true));
            }
        }
        foreach (Match m in _markdownLinks.Matches(content)) {
            var value = m.Groups["u"];
            found.Add(new(value.Index, value.Length, value.Value, isPicture(content, m.Index) ? NodeLinkKind.Source : NodeLinkKind.Link, false));
        }
        if (markdown) {
            foreach (Match m in _markdownAutolinks.Matches(content)) found.Add(new(m.Groups["u"].Index, m.Groups["u"].Length, m.Groups["u"].Value, NodeLinkKind.Link, false));
            foreach (Match m in _markdownDefinitions.Matches(content)) found.Add(new(m.Groups["u"].Index, m.Groups["u"].Length, m.Groups["u"].Value, NodeLinkKind.Link, false));
        }
        // a stored link is found wherever it is written, as it is when the value is read out
        for (var at = content.IndexOf(UrlSystem.TokenScheme, StringComparison.Ordinal); at >= 0;) {
            var end = endOfLink(content, at + UrlSystem.TokenScheme.Length);
            found.Add(new(at, end - at, content[at..end], NodeLinkKind.Link, false, true));
            at = end >= content.Length ? -1 : content.IndexOf(UrlSystem.TokenScheme, end, StringComparison.Ordinal);
        }
        if (found.Count == 0) return;
        found.Sort((a, b) => a.At != b.At ? a.At.CompareTo(b.At) : a.Loose != b.Loose ? a.Loose.CompareTo(b.Loose) : b.Length.CompareTo(a.Length));
        var index = 0;
        var covered = -1; // a link written inside another (a token in an href) is that one
        foreach (var f in found) {
            if (f.At < covered) continue;
            covered = f.At + f.Length;
            var raw = f.Encoded && f.Raw.Contains('&') ? WebUtility.HtmlDecode(f.Raw) : f.Raw;
            raw = raw.Trim();
            if (raw.StartsWith(UrlSystem.TokenScheme, StringComparison.Ordinal)) {
                Guid? target = null;
                if (db.TryParseContentLink(raw, out var keys)) target = guidOf(keys.NodeKey);
                links.Add(new() { Kind = f.Kind, PropertyId = propertyId, Path = path, Node = target, Token = target == null ? null : keys, Written = f.Raw, Index = index++ });
            } else if (LinkUrl.Normalize(raw) is { } url) {
                links.Add(new() { Kind = f.Kind, PropertyId = propertyId, Path = path, Url = url, Written = f.Raw, Index = index++ });
            }
        }
    }
    // a token from before tokens held guids names its node by the id it has in this database
    Guid? guidOf(NodeKey key) {
        if (key.HasGuid) return key.Guid;
        return key.HasInt && db._guids.TryGetId(key.Int, out Guid guid) ? guid : null;
    }
    // "a.jpg 1x, b.jpg 2x": the address of each candidate
    static void addSrcSet(string value, int at, List<Found> found) {
        var start = 0;
        while (start < value.Length) {
            while (start < value.Length && (char.IsWhiteSpace(value[start]) || value[start] == ',')) start++;
            if (start >= value.Length) break;
            var end = start;
            while (end < value.Length && !char.IsWhiteSpace(value[end])) end++;
            var url = value[start..end].TrimEnd(',');
            if (url.Length > 0) found.Add(new(at + start, url.Length, url, NodeLinkKind.Source, true));
            var next = value.IndexOf(',', end);
            start = next < 0 ? value.Length : next + 1;
        }
    }
    // ![alt](url): the bracket the "](" closes is opened right after an exclamation mark
    static bool isPicture(string content, int closingBracket) {
        var depth = 0;
        for (int i = closingBracket, stop = Math.Max(0, closingBracket - 1000); i >= stop; i--) {
            if (content[i] == ']') depth++;
            else if (content[i] == '[' && --depth == 0) return i > 0 && content[i - 1] == '!';
        }
        return false;
    }
    // where a link ends in the text it is written in: the token, and its own query and fragment
    static int endOfLink(string content, int start) {
        var end = start;
        while (end < content.Length && content[end] is not ('"' or '\'' or ')' or '<' or '>' or ',') && !char.IsWhiteSpace(content[end])) end++;
        return end;
    }
}
