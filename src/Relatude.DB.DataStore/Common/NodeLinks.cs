using Relatude.DB.Web;
namespace Relatude.DB.Common;

/// <summary>How a node links to something.</summary>
public enum NodeLinkKind {
    /// <summary>A Reference or References property holds the node.</summary>
    Reference,
    /// <summary>A link in HTML or Markdown: an <c>href</c>, <c>[text](url)</c>, <c>&lt;url&gt;</c> or a link definition.</summary>
    Link,
    /// <summary>What HTML or Markdown shows in place: a <c>src</c>, <c>poster</c> or <c>srcset</c>, or a Markdown picture.</summary>
    Source,
    /// <summary>
    /// A mirror in an embedded list: an item that shows the content of another node's embedded property. The link is
    /// to that node; the links inside the content are the node's own, not those of the nodes that show it.
    /// </summary>
    Mirror,
}

/// <summary>One step down into a node's inner nodes: the embedded property and the inner node in it.</summary>
public readonly record struct NodeLinkStep(Guid PropertyId, Guid InnerNodeId);

/// <summary>
/// A link a version of a node holds (<see cref="DataStores.IDataStore.GetLinksFrom"/>): where it is, and what it
/// points at, a node or a URL. Whether the target exists, and whether a URL is one of the site's own, it does not say.
/// </summary>
public sealed class NodeLink {
    public NodeLinkKind Kind { get; init; }
    /// <summary>The property holding the link, of the node itself or of the inner node <see cref="Path"/> leads to.</summary>
    public Guid PropertyId { get; init; }
    /// <summary>The inner nodes down to the one holding the link; empty for the node's own property.</summary>
    public NodeLinkStep[] Path { get; init; } = [];
    /// <summary>
    /// The node linked to: a reference's, or a stored link's (an <c>rdb:</c> token), which names a node, an inner node
    /// of it or a file of it (<see cref="Token"/>). Null for a URL, and for a token that names no node.
    /// </summary>
    public Guid? Node { get; init; }
    /// <summary>What a stored link names of <see cref="Node"/>; null for a reference and for a URL.</summary>
    public UrlKeys? Token { get; init; }
    /// <summary>The URL linked to, as the index holds it (<see cref="LinkUrl.Normalize"/>); null for a node.</summary>
    public string? Url { get; init; }
    /// <summary>The link as the value holds it: the token or URL with its query and fragment; a reference's id.</summary>
    public string Written { get; init; } = string.Empty;
    /// <summary>Which link of its property it is, from 0, in the order they are written.</summary>
    public int Index { get; init; }
}

/// <summary>A URL nodes link to, and how many do (<see cref="DataStores.IDataStore.GetLinkedUrls"/>).</summary>
public readonly record struct LinkedUrl(string Url, int Nodes);

/// <summary>How the link index stands (<see cref="DataStores.IDataStore.GetLinkIndexStatus"/>).</summary>
public sealed class LinkIndexStatus {
    /// <summary>Whether links are indexed (the setting).</summary>
    public bool Enabled { get; init; }
    /// <summary>Indexing tasks waiting or running: while there are any, the index may lack links saved a moment ago.</summary>
    public int Queued { get; init; }
    public static readonly LinkIndexStatus NotSupported = new();
}

/// <summary>How the link index writes a URL, so that a link is found by the address it was written with.</summary>
public static class LinkUrl {
    public const int MaxLength = 2000;
    /// <summary>
    /// A link's address as the index holds it, or null for what is no link to index: nothing, an anchor of the page
    /// itself, and <c>data:</c>, <c>blob:</c>, <c>javascript:</c> and <c>about:</c> addresses. The fragment is taken
    /// off, a scheme and host are lower-cased, a <c>mailto:</c> keeps its address alone, and anything else is kept
    /// as written, cut at <see cref="MaxLength"/> characters. A path, or an address relative to the page, stays one:
    /// whether it is the site's own is for whoever reads the index to say.
    /// </summary>
    public static string? Normalize(string? url) {
        if (string.IsNullOrWhiteSpace(url)) return null;
        var s = url.Trim();
        if (s[0] == '#') return null;
        var colon = schemeEnd(s);
        if (colon > 0) {
            var scheme = s[..colon].ToLowerInvariant();
            if (scheme is "data" or "blob" or "javascript" or "about" or "vbscript") return null;
            if (scheme == "mailto") {
                var address = s[(colon + 1)..];
                var query = address.IndexOfAny(['?', '#']);
                if (query >= 0) address = address[..query];
                address = address.Trim();
                return address.Length == 0 ? null : cut("mailto:" + address.ToLowerInvariant());
            }
            var rest = withoutFragment(s[(colon + 1)..]);
            if (rest.StartsWith("//", StringComparison.Ordinal)) rest = lowerHost(rest);
            return rest.Length == 0 ? null : cut(scheme + ":" + rest);
        }
        s = withoutFragment(s);
        if (s.StartsWith("//", StringComparison.Ordinal)) s = lowerHost(s);
        return s.Length == 0 ? null : cut(s);
    }
    // a scheme is a letter, then letters, digits, +, - or ., before the first colon: "c:\x" and "a/b:c" have none
    static int schemeEnd(string s) {
        if (!char.IsAsciiLetter(s[0])) return -1;
        for (var i = 1; i < s.Length; i++) {
            var c = s[i];
            if (c == ':') return i > 1 ? i : -1;
            if (!char.IsAsciiLetterOrDigit(c) && c is not ('+' or '-' or '.')) return -1;
        }
        return -1;
    }
    static string withoutFragment(string s) {
        var at = s.IndexOf('#');
        return at < 0 ? s : s[..at];
    }
    // "//Host:80/Path" with the host in lower case
    static string lowerHost(string s) {
        var end = s.IndexOfAny(['/', '?'], 2);
        if (end < 0) end = s.Length;
        return string.Concat(s.AsSpan(0, end).ToString().ToLowerInvariant(), s.AsSpan(end));
    }
    static string cut(string s) => s.Length <= MaxLength ? s : s[..MaxLength];
}
