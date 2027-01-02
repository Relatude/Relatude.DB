using Relatude.DB.Common;
using Relatude.DB.Datamodels;
using Relatude.DB.DataStores;
using Relatude.DB.FileConversion;

namespace Relatude.DB.Web;

/// <summary>
/// The roots of a tree of pages, and the hosts they are served at, as <see cref="DefaultUrlManager.Roots"/> asks them.
/// A root's address is in no URL: its pages' paths start below it. Asked on every URL made and matched, from inside the
/// store, so an implementation answers from memory and never reads the store.
/// </summary>
public interface IUrlRoots {
    /// <summary>
    /// The root a request at the host reads paths below; Guid.Empty to read them below any root. The host is lower case,
    /// with its port when the URL names one ("localhost:5053"); null for a URL with none.
    /// </summary>
    Guid RootOf(string? host);
    bool IsRoot(Guid nodeId);
    /// <summary>The host an absolute URL of a page below the root gets, or null to keep it relative.</summary>
    string? HostOf(Guid rootId);
    /// <summary>Whether a link to the host, without its port, is to this site.</summary>
    bool IsOwnHost(string host);
    /// <summary>Every root. None: the top of the tree is part of the path, and every node has a URL.</summary>
    IReadOnlyCollection<Guid> All { get; }
    /// <summary>Called as the URL manager is, with the store it serves, before the store opens.</summary>
    void Initialize(IDataStore store) { }
}

/// <summary>Roots set in code, for a store with no sites: one root every other host reads below, and hosts with roots of their own.</summary>
public sealed class FixedUrlRoots : IUrlRoots {
    readonly Guid _root;
    readonly Dictionary<string, Guid> _byHost = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<Guid, string> _hostOf = [];
    readonly HashSet<Guid> _all = [];

    /// <param name="root">The root of a host with no root of its own; Guid.Empty for none.</param>
    /// <param name="hosts">Hosts with their roots, a root's first host the one its absolute URLs get.</param>
    public FixedUrlRoots(Guid root, params (string Host, Guid Root)[] hosts) {
        _root = root;
        if (root != Guid.Empty) _all.Add(root);
        foreach (var (host, id) in hosts) {
            _byHost[host] = id;
            _hostOf.TryAdd(id, host);
            _all.Add(id);
        }
    }
    public Guid RootOf(string? host) =>
        host != null && (_byHost.TryGetValue(host, out var id) || _byHost.TryGetValue(UrlUtil.WithoutPort(host), out id)) ? id : _root;
    public bool IsRoot(Guid nodeId) => _all.Contains(nodeId);
    public string? HostOf(Guid rootId) => _hostOf.GetValueOrDefault(rootId);
    public bool IsOwnHost(string host) => _byHost.Keys.Any(h => string.Equals(UrlUtil.WithoutPort(h), host, StringComparison.OrdinalIgnoreCase));
    public IReadOnlyCollection<Guid> All => _all;
}

/// <summary>How <see cref="DefaultUrlManager"/> renders the page URL of a node.</summary>
public enum NodeUrlFormat {
    EncodedGuidAndAddress,

    IntAndAddress, 
    OnlyAddress, // what DefaultUrlManagerOptions.UrlFormat is unless set
    OnlyGuid,
    OnlyInt,
    IntOrAddress,
    GuidOrAddress,
    GuidAndAddress,
    EncodedGuidOrAddress,
    EncodedGuidOnly,
}

/// <summary>How <see cref="DefaultUrlManager"/> renders the adjustment part of asset URLs (resized images, converted formats).</summary>
public enum AssetUrlFormat {
    /// <summary>The adjustment travels inside the opaque token. The default; supports every adjustment, and with <see cref="UrlManagerBase.AssetUrlSignatureKey"/> the whole variant is tamper proof.</summary>
    Encrypted,
    /// <summary>Readable query parameters, e.g. "?w=100&amp;h=200&amp;f=jpeg" (see <see cref="FileAdjustmentUrlCodec"/>). Hand editable, so anyone who can see a file can request other variants of it - unless <see cref="UrlManagerBase.AssetUrlSignatureKey"/> is set, which adds a "sig" parameter covering the adjustment and makes edited URLs stop resolving.</summary>
    QueryParameters,
    /// <summary>A short readable path segment after the token, e.g. "w100h200fjpeg" (see <see cref="FileAdjustmentUrlCodec"/>). Hand editable like <see cref="QueryParameters"/>, and equally covered by the "sig" parameter when <see cref="UrlManagerBase.AssetUrlSignatureKey"/> is set. With <see cref="AssetUrlStyle.UnderPageUrl"/> the adjustment is rendered as query parameters instead, since the path belongs to the page.</summary>
    FriendlyShortString,
}

/// <summary>How <see cref="DefaultUrlManager"/> renders the target of asset URLs: which file property on which node.</summary>
public enum PropertyPathUrlFormat {
    /// <summary>The target travels inside the opaque token. The default; supports embedded-content deeplinks and, with <see cref="UrlManagerBase.AssetUrlSignatureKey"/>, tamper proofing.</summary>
    Encrypted,
    /// <summary>Readable query parameters: "?pn={propertyName}&amp;pid={node id}". Guessable unless <see cref="UrlManagerBase.AssetUrlSignatureKey"/> is set, which adds a "sig" parameter covering the target and the adjustment - then only URLs the store handed out resolve.</summary>
    QueryParameters,
    /// <summary>A readable path segment in the token's place: "{propertyName}-{internal int id}", e.g. "/assets/File-123/pic.jpg". Guessable unless <see cref="UrlManagerBase.AssetUrlSignatureKey"/> is set, like <see cref="QueryParameters"/>. With <see cref="AssetUrlStyle.UnderPageUrl"/> the target is rendered as query parameters instead, since the path belongs to the page.</summary>
    FriendlyShortString,
}

/// <summary>How <see cref="DefaultUrlManager"/> places asset URLs (files, adjusted files, deeplinks).</summary>
public enum AssetUrlStyle {
    /// <summary>Under the reserved asset root: "{AssetUrlRoot}{token}/{fileName}". The default.</summary>
    AssetRoot,
    /// <summary>On top of the owning node's page URL: "{pageUrl}/{fileName}?{AssetUrlParamName}={token}". Falls back to the asset root when the owner has no page URL.</summary>
    UnderPageUrl,
}
/// <summary>
/// One relation a <see cref="DefaultUrlManager"/> can follow from a node to its parent. Several can
/// be configured (see <see cref="DefaultUrlManagerOptions.Parents"/>) to build URLs across a tree
/// held together by more than one relation.
/// </summary>
public class UrlParentRelation {
    /// <summary>Identifies this entry in the settings file so the admin UI can edit and remove it. Generated when the entry is added there; nothing resolves by it.</summary>
    public Guid Id { get; set; }
    /// <summary>The relation to follow. Alternatively set <see cref="ParentRelationName"/>.</summary>
    public Guid ParentRelationId { get; set; }
    /// <summary>CodeName or full name of the relation, resolved against the datamodel when the store initializes.</summary>
    public string? ParentRelationName { get; set; }
    /// <summary>True when the parent is on the source side of the relation (a node reaches its parent by following the relation from target to source).</summary>
    public bool ParentIsRelationSource { get; set; } = true;
}

public class DefaultUrlManagerOptions {
    /// <summary>
    /// The relations that connect a node to its parent, in priority order. When a URL is built, the
    /// first entry whose child side accepts the node's type (the type itself or a base type of it)
    /// and that actually has a parent for the node is followed; entries after it are only consulted
    /// when an earlier one has no parent for that node. When the list is empty the manager runs
    /// flat: every node is top level and its URL is "/{address}".
    /// </summary>
    public UrlParentRelation[] Parents { get; set; } = [];
    /// <summary>
    /// Hosts this site is served at besides its roots' (<see cref="DefaultUrlManager.Roots"/>) and the absolute base addresses, separated by
    /// commas: "staging.site.com, localhost". A link in HTML or Markdown with one of these hosts, or theirs, is kept as
    /// an id based link that survives renames; a link with any other host is another site's and stays as written, even
    /// when its path is one of this site's. Compared case-insensitively, without port. See <see cref="UrlManagerBase.OwnHosts"/>.
    /// </summary>
    public string? OwnHosts { get; set; }
    /// <summary>Scheme used for absolute URLs.</summary>
    public string Scheme { get; set; } = "https";
    /// <summary>Upper bound on the parent-chain walk, guarding against relation cycles.</summary>
    public int MaxDepth { get; set; } = 32;

    /// <summary>How page URLs are rendered: readable paths, ids, or both.</summary>
    public NodeUrlFormat UrlFormat { get; set; } = NodeUrlFormat.OnlyAddress;
    /// <summary>
    /// Base address prepended to every URL, pages and assets alike, and applied first - before
    /// <see cref="BaseAddressPages"/> and <see cref="BaseAddressAssets"/>. May be a path ("/app")
    /// or include scheme and host ("https://www.site.com"), which makes every URL absolute.
    /// A lane base that carries its own scheme and host (a CDN origin) is a complete origin and
    /// replaces this rather than being appended to it. Inbound URLs are matched by their path, so
    /// both absolute and relative requests resolve.
    /// </summary>
    public string? PrimaryBaseAddress { get; set; }
    /// <summary>Appends a trailing slash to page URLs.</summary>
    public bool IncludeTrailingSlash { get; set; }
    /// <summary>
    /// Base address prepended to page URLs, after <see cref="PrimaryBaseAddress"/>, e.g. "/content".
    /// May also include scheme and host, which then replaces the primary base.
    /// </summary>
    public string? BaseAddressPages { get; set; }
    /// <summary>Base address prepended to asset URLs, after <see cref="PrimaryBaseAddress"/>, e.g. a CDN origin ("https://cdn.site.com") or a path ("/files"). See <see cref="UrlManagerBase.BaseAddressAssets"/>.</summary>
    public string? BaseAddressAssets { get; set; }

    /// <summary>How the target of asset URLs (which file property on which node) is rendered: inside the opaque token (Encrypted), as readable query parameters, or as a readable path segment. Readable targets only apply to plain node properties - embedded-content deeplinks always use the token - and require the adjustment to be readable too (see <see cref="AssetUrlFormat"/>), since an adjusted token cannot address a readable target.</summary>
    public PropertyPathUrlFormat PropertyPathFormat { get; set; } = PropertyPathUrlFormat.Encrypted;

    /// <summary>How the adjustment part of asset URLs is rendered: inside the opaque token (Encrypted), as readable query parameters, or as a short readable path segment.</summary>
    public AssetUrlFormat AssetUrlFormat { get; set; } = AssetUrlFormat.Encrypted;
    /// <summary>Where asset URLs live: under <see cref="UrlManagerBase.AssetUrlRoot"/> or on top of the owner's page URL.</summary>
    public AssetUrlStyle AssetUrlStyle { get; set; } = AssetUrlStyle.AssetRoot;
    /// <summary>Query parameter carrying the asset token when <see cref="AssetUrlStyle.UnderPageUrl"/> is used.</summary>
    public string AssetUrlParamName { get; set; } = "asset";
    /// <summary>URL root of asset URLs, "/assets/" unless changed.</summary>
    public string? AssetUrlRoot { get; set; }
    /// <summary>When set, asset tokens are HMAC signed and tampered or guessed asset URLs stop resolving. See <see cref="UrlManagerBase.AssetUrlSignatureKey"/>.</summary>
    public Guid AssetUrlSignatureKey { get; set; }
}

/// <summary>
/// The built-in url manager, and the default when none is configured. URLs follow the node tree:
/// the address of every node on the path from (but not including) its root down to the node
/// itself, joined by slashes. Addresses only have to be unique among nodes that share the same
/// parent-chain path, so "tv/sony-x90/info" and "mobile/pixel/info" can both carry the plain
/// address segment "info". <see cref="Roots"/> says the roots and the hosts they are at, so the same
/// path can resolve to different nodes per host.
/// Without a parent relation configured the manager runs flat - every node is top level - which is
/// the plain "/{address}" behavior. <see cref="NodeUrlFormat"/> adds id based URL variants, and
/// <see cref="AssetUrlStyle"/> lets asset URLs build on top of the owning node's page URL.
/// </summary>
public class DefaultUrlManager : UrlManagerBase, IUrlManagerBatch {
    /// <summary>A configured parent relation, resolved against the datamodel: the relation to follow and the node types it can find a parent for.</summary>
    sealed record parentRelation(Guid RelationId, bool ParentIsSource, HashSet<Guid> ChildTypes);

    readonly DefaultUrlManagerOptions _o;
    IDataStore _db = default!;
    readonly List<parentRelation> _parents = [];

    /// <summary>
    /// The roots of the tree and their hosts; none by default, so the top of the tree is part of the path. A site on
    /// Relatude.DB.Web has its sites as roots and their domains as hosts.
    /// </summary>
    public IUrlRoots? Roots { get; set; }

    string _basePages = string.Empty;     // effective page base: primary + pages, no trailing slash
    string _basePagesPath = string.Empty; // the path portion, used to match inbound URLs

    public DefaultUrlManager(DefaultUrlManagerOptions options) {
        _o = options;
        if (options.AssetUrlRoot != null) AssetUrlRoot = options.AssetUrlRoot;
        AssetUrlSignatureKey = options.AssetUrlSignatureKey;
        PrimaryBaseAddress = options.PrimaryBaseAddress; // applies to both lanes, before the lane bases
        BaseAddressAssets = options.BaseAddressAssets;
        OwnHosts = (options.OwnHosts ?? "").Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        (_basePages, _basePagesPath) = CombineBaseAddresses(options.PrimaryBaseAddress, options.BaseAddressPages);
    }
    protected override bool IsOwnHost(string host) {
        return base.IsOwnHost(host) || Roots?.IsOwnHost(host) == true
            || string.Equals(UrlUtil.GetHost(_basePages), host, StringComparison.OrdinalIgnoreCase);
    }
    public override void Initialize(IDataStore store) {
        _db = store;
        Roots?.Initialize(store);
        _parents.Clear();
        foreach (var parent in _o.Parents) {
            var relationId = parent.ParentRelationId;
            if (relationId == Guid.Empty) {
                if (string.IsNullOrEmpty(parent.ParentRelationName)) throw new Exception("A url manager parent relation requires either ParentRelationId or ParentRelationName.");
                var byName = store.Datamodel.Relations.Values.FirstOrDefault(r =>
                    string.Equals(r.FullName(), parent.ParentRelationName, StringComparison.Ordinal)
                    || string.Equals(r.CodeName, parent.ParentRelationName, StringComparison.Ordinal));
                if (byName == null) throw new Exception("DefaultUrlManager could not find the relation \"" + parent.ParentRelationName + "\" in the datamodel.");
                relationId = byName.Id;
            }
            if (!store.Datamodel.Relations.TryGetValue(relationId, out var relation)) {
                throw new Exception("DefaultUrlManager could not find the relation " + relationId + " in the datamodel.");
            }
            // the child side is the end the node itself occupies; a node of a derived type occupies
            // it too, so the declared types are expanded downwards
            var declaredChildTypes = parent.ParentIsRelationSource ? relation.TargetTypes : relation.SourceTypes;
            var childTypes = new HashSet<Guid>();
            foreach (var typeId in declaredChildTypes) {
                if (!store.Datamodel.NodeTypes.TryGetValue(typeId, out var type)) continue;
                foreach (var descendantId in type.ThisAndDescendingTypes.Keys) childTypes.Add(descendantId);
            }
            _parents.Add(new parentRelation(relationId, parent.ParentIsRelationSource, childTypes));
        }
    }
    bool isFlat => _parents.Count == 0;
    public override bool IsParentRelation(Guid relationId, out bool parentIsSource) {
        var parent = _parents.Find(p => p.RelationId == relationId);
        parentIsSource = parent?.ParentIsSource == true;
        return parent != null;
    }

    // pages, outbound ///////////////////////////////////////////////////////////////////////////

    public override string? TryGetUrl(NodeMeta meta, bool absolute) {
        string? path = tryBuildPath(meta, out var segmentPath, out var rootId) ? segmentPath : null;
        string? url = _o.UrlFormat switch {
            NodeUrlFormat.OnlyAddress => path,
            NodeUrlFormat.IntOrAddress => path ?? (meta.InternalId != 0 ? "/" + meta.InternalId : null),
            NodeUrlFormat.GuidOrAddress => path ?? "/" + meta.Id,
            NodeUrlFormat.EncodedGuidOrAddress => path ?? "/" + EncodeGuid(meta.Id),
            NodeUrlFormat.IntAndAddress => meta.InternalId == 0 ? null : "/" + meta.InternalId + (path == null || path == "/" ? "" : path),
            NodeUrlFormat.GuidAndAddress => "/" + meta.Id + (path == null || path == "/" ? "" : path),
            NodeUrlFormat.EncodedGuidAndAddress => "/" + EncodeGuid(meta.Id) + (path == null || path == "/" ? "" : path),
            NodeUrlFormat.OnlyInt => meta.InternalId != 0 ? "/" + meta.InternalId : null,
            NodeUrlFormat.OnlyGuid => "/" + meta.Id,
            NodeUrlFormat.EncodedGuidOnly => "/" + EncodeGuid(meta.Id),
            _ => throw new NotImplementedException(),
        };
        if (url == null) return null;
        if (_o.IncludeTrailingSlash && !url.EndsWith('/')) url += "/";
        url = _basePages + url; // primary base + page base
        if (!absolute || _basePages.Contains("://", StringComparison.Ordinal)) return url; // a base with scheme and host is absolute already
        if (rootId != Guid.Empty && Roots?.HostOf(rootId) is { Length: > 0 } host) return _o.Scheme + "://" + host + url;
        return url; // no host to make it absolute against
    }

    // pages, inbound ////////////////////////////////////////////////////////////////////////////

    /// <summary>The time the URL is matched at on this thread, when another than now: the nodes are read as at then.</summary>
    [ThreadStatic] static DateTime? matchingAt;
    public override NodeKeyWithCulture[] GetMatches(string completeUrl, DateTime? nowUtc) {
        if (nowUtc == null) return GetMatches(completeUrl);
        var was = matchingAt;
        matchingAt = nowUtc;
        try {
            return GetMatches(completeUrl);
        } finally {
            matchingAt = was;
        }
    }
    public override NodeKeyWithCulture[] GetMatches(string completeUrl) {
        var path = TryStripBasePath(UrlUtil.GetPath(completeUrl), _basePagesPath);
        if (path == null) return []; // outside the base address
        switch (_o.UrlFormat) {
            case NodeUrlFormat.OnlyInt:
            case NodeUrlFormat.IntAndAddress:
                return matchByFirstSegmentId(path, idKind.Int);
            case NodeUrlFormat.OnlyGuid:
            case NodeUrlFormat.GuidAndAddress:
                return matchByFirstSegmentId(path, idKind.Guid);
            case NodeUrlFormat.EncodedGuidOnly:
            case NodeUrlFormat.EncodedGuidAndAddress:
                return matchByFirstSegmentId(path, idKind.EncodedGuid);
            case NodeUrlFormat.IntOrAddress: {
                    var byTree = matchByTree(completeUrl, path);
                    return byTree.Length > 0 ? byTree : matchByFirstSegmentId(path, idKind.Int, requireSingleSegment: true);
                }
            case NodeUrlFormat.GuidOrAddress: {
                    var byTree = matchByTree(completeUrl, path);
                    return byTree.Length > 0 ? byTree : matchByFirstSegmentId(path, idKind.Guid, requireSingleSegment: true);
                }
            case NodeUrlFormat.EncodedGuidOrAddress: {
                    var byTree = matchByTree(completeUrl, path);
                    return byTree.Length > 0 ? byTree : matchByFirstSegmentId(path, idKind.EncodedGuid, requireSingleSegment: true);
                }
            default:
                return matchByTree(completeUrl, path);
        }
    }
    enum idKind { Int, Guid, EncodedGuid }
    NodeKeyWithCulture[] matchByFirstSegmentId(string path, idKind kind, bool requireSingleSegment = false) {
        if (path.Length <= 1) return [];
        var posEnd = path.IndexOf('/', 1);
        if (posEnd == -1) posEnd = path.Length;
        else if (requireSingleSegment) return [];
        var segment = path[1..posEnd];
        switch (kind) {
            case idKind.Guid:
                if (Guid.TryParse(segment, out var guid)) return [new NodeKeyWithCulture(new NodeKey(guid), Guid.Empty)];
                break;
            case idKind.EncodedGuid:
                if (TryDecodeGuid(segment, out var encodedGuid)) return [new NodeKeyWithCulture(new NodeKey(encodedGuid), Guid.Empty)];
                break;
            default:
                if (int.TryParse(segment, out var id) && id > 0) return [new NodeKeyWithCulture(new NodeKey(id), Guid.Empty)];
                break;
        }
        return []; // existence and access are checked by the store
    }
    /// <summary>A node id as a compact URL safe Base64 token: 22 characters instead of the 36 of a guid string.</summary>
    public static string EncodeGuid(Guid id) => B64.EncodeForUrl(id.ToByteArray());
    /// <summary>The reverse of <see cref="EncodeGuid"/>. False when the text is not a Base64 encoded guid.</summary>
    public static bool TryDecodeGuid(string text, out Guid id) {
        id = Guid.Empty;
        if (text.Length != 22) return false; // 16 bytes as unpadded Base64
        byte[] bytes;
        try {
            if (!B64.TryDecodeFromUrlParameter(text, out bytes) || bytes.Length != 16) return false;
        } catch (FormatException) {
            return false;
        }
        id = new Guid(bytes);
        return true;
    }
    NodeKeyWithCulture[] matchByTree(string completeUrl, string path) {
        var rootId = Roots?.RootOf(UrlUtil.GetAuthority(completeUrl)) ?? Guid.Empty;
        if (path.Length <= 1) {
            // the root node itself
            if (rootId == Guid.Empty) return [];
            return [new NodeKeyWithCulture(new NodeKey(rootId), Guid.Empty)];
        }
        var matches = new List<NodeKeyWithCulture>();
        // the holders of the path's last segment, which is the address of the node it ends in. An address may hold
        // slashes, and is then the last two segments, or more: looked for too, a lookup for each
        var pos = path.Length;
        for (var segments = 1; segments <= maxAddressSegments; segments++) {
            pos = pos > 0 ? path.LastIndexOf('/', pos - 1) : -1;
            if (pos < 0) break;
            var last = path[(pos + 1)..];
            var owners = _db.GetNodeIdsFromAddress(last);
            if (owners.Length == 0) continue;
            // narrowing follows the path a segment a level, so only for an address of one segment
            foreach (var candidate in segments > 1 || owners.Length <= narrowFrom ? owners : candidatesAt(path, rootId, owners)) {
                if (!tryGetMeta(candidate.IdKey, candidate.CultureId, out var meta)) continue;
                if (!tryBuildPath(meta, out var candidatePath, out var candidateRoot)) continue;
                if (!string.Equals(candidatePath, path, StringComparison.Ordinal)) continue;
                if (rootId != Guid.Empty && candidateRoot != Guid.Empty && candidateRoot != rootId) continue; // other domain
                matches.Add(candidate);
            }
        }
        return [.. matches];
    }
    // an address of more segments than this (slashes in it) is not found by its URL
    const int maxAddressSegments = 6;
    /// <summary>
    /// The owners of the path's last address that can have the path, found from the root down: the root's children
    /// holding the first address, their children holding the next, and so on, so a request costs a few steps for each
    /// level rather than building the URL of every node holding the last address, which copies of a branch multiply.
    /// No more than a narrowing: matchByTree checks each one it gets. All the owners when a level is too wide to follow.
    /// </summary>
    NodeKeyWithCulture[] candidatesAt(string path, Guid rootId, NodeKeyWithCulture[] owners) {
        var segments = path.Split('/'); // the path starts with "/", so the first is empty
        HashSet<Guid> level;
        var k = 1;
        if (rootId != Guid.Empty) {
            level = [rootId];
        } else if (hasRoots) {
            level = [.. Roots!.All]; // a host with no root of its own: under any root
        } else {
            // no roots: the first address is a top-level node's, and a node whose parent cannot be read counts as top level
            if (segments.Length < 3) return owners;
            var top = _db.GetNodeIdsFromAddress(segments[1]);
            if (top.Length > maxTwins) return owners;
            level = [.. top.Select(guidOf)];
            k = 2;
        }
        for (; k < segments.Length - 1; k++) {
            if (segments[k].Length == 0) return []; // an empty address is in no URL
            var below = childrenHolding(level, [.. _db.GetNodeIdsFromAddress(segments[k])]);
            if (below.Count == 0) return [];
            if (below.Count > maxTwins) return owners;
            level = [.. below.Values];
        }
        var under = childrenHolding(level, [.. owners]);
        return [.. owners.Where(o => under.ContainsKey(internalIdOf(o)))];
    }

    // addresses /////////////////////////////////////////////////////////////////////////////////

    public override bool WillAddressResultInUniqueUrl(NodeKey node, Guid cultureId, string address) {
        switch (_o.UrlFormat) {
            case NodeUrlFormat.OnlyInt:
            case NodeUrlFormat.OnlyGuid:
            case NodeUrlFormat.EncodedGuidOnly:
            case NodeUrlFormat.IntAndAddress:
            case NodeUrlFormat.GuidAndAddress:
            case NodeUrlFormat.EncodedGuidAndAddress:
                return true; // URLs resolve by id, so duplicate addresses never collide
        }
        var was = checking;
        checking = true;
        try {
            return willBeUnique(node, cultureId, address);
        } finally {
            checking = was;
        }
    }
    /// <summary>
    /// Set on the thread while an address is checked: the nodes are then read as an editor reads them, unpublished
    /// versions too (the published one first, RevisionUtil.UrlRevision), so a page never published is checked, and
    /// counts against others, by the address of its draft. A URL is built and matched as readers read the nodes.
    /// </summary>
    [ThreadStatic] static bool checking;
    bool willBeUnique(NodeKey node, Guid cultureId, string address) {
        var owners = ownersOf(address);
        if (owners.Count == 0) return true;
        var self = ResolveInternalId(_db, node);
        // the URL the address would give: the chain above the node, its parent first, and the root it ends in
        List<(Guid Id, string Address)> above;
        Guid prospectiveRoot;
        if (self == 0 || !tryGetSelf(new NodeKey(self), cultureId, out var selfId, out var selfType)) {
            // the node does not exist yet, so its parent chain is unknown
            if (!isFlat) return true; // checked again on later updates, once the tree position is committed
            above = []; // flat: every node is top level, the complete URL is known
            prospectiveRoot = Guid.Empty;
        } else {
            if (isRoot(selfId)) return true; // a root is served at "/", its address is not part of any URL
            var parent = getParentMeta(selfId, selfType, cultureId, Guid.Empty, out _);
            if (parent == null) {
                above = [];
                prospectiveRoot = Guid.Empty;
            } else {
                if (!tryBuildChain(parent, out above, out prospectiveRoot)) return true; // parent is not routable, so neither is this node
            }
        }
        foreach (var owner in candidatesUnder(owners, above, prospectiveRoot)) {
            // the node itself, in any culture: its versions in two languages may share an address, and with it a URL,
            // which then serves the one in the reader's language. Any other node's URL is another's, whatever
            // language either is in: a URL names no language, so it addresses one node
            if (owner.IdKey.Int == self && self != 0) continue;
            if (!tryGetMeta(owner.IdKey, owner.CultureId, out var ownerMeta)) continue;
            if (hasUrl(ownerMeta, address, above, prospectiveRoot, owner.CultureId == cultureId)) return false;
        }
        return true;
    }
    /// <summary>
    /// The node an address is checked for: its id and type. It may have no version in the culture yet (a version
    /// being made in it, or moved to it, is checked before it is stored), and is then found by any version it has.
    /// </summary>
    bool tryGetSelf(NodeKey key, Guid cultureId, out Guid id, out Guid typeId) {
        if (tryGetMeta(key, cultureId, out var meta) || _db.TryGetNodeMeta(key, out meta!, anyVersion)) {
            id = meta.Id;
            typeId = meta.NodeTypeId;
            return true;
        }
        id = typeId = Guid.Empty;
        return false;
    }
    /// <summary>
    /// The owners of the address that can have the URL it gets under the chain (parent first) in the root: those hanging
    /// from a node that can have the parent's URL (urlTwins), which is the parent alone unless the tree holds another
    /// with its URL. Every owner is read for the check, and copies of a branch give an address thousands of them, while
    /// a parent has a few children. All of them when there are few, for a top-level node, or when a level is too wide.
    /// </summary>
    List<NodeKeyWithCulture> candidatesUnder(List<NodeKeyWithCulture> owners, List<(Guid Id, string Address)> above, Guid root) {
        if (owners.Count <= narrowFrom || (above.Count == 0 && root == Guid.Empty)) return owners;
        if (urlTwins(above, root) is not { } twins) return owners;
        var under = childrenHolding(twins, owners);
        return [.. owners.Where(o => under.ContainsKey(internalIdOf(o)))];
    }
    /// <summary>
    /// The nodes that can have the URL of the chain's head (its first, the parent), found from the root down: at each
    /// level the children of the one above holding the chain's address there, and the chain's own node. Without a root
    /// the chain's top is top level, where any holder of its address may be (one whose parent cannot be read counts as
    /// top level). Null when a level is too wide to follow.
    /// </summary>
    HashSet<Guid>? urlTwins(List<(Guid Id, string Address)> above, Guid root) {
        HashSet<Guid> level;
        var i = above.Count - 1;
        if (root != Guid.Empty) {
            level = [root];
        } else {
            var top = ownersOf(above[i].Address);
            if (top.Count > maxTwins) return null;
            level = [above[i].Id, .. top.Select(guidOf)];
            i--;
        }
        for (; i >= 0; i--) {
            var below = childrenHolding(level, ownersOf(above[i].Address));
            if (below.Count > maxTwins) return null;
            level = [above[i].Id, .. below.Values];
        }
        return level;
    }
    // below this many owners an address's owners are read one by one, as narrowing them costs more than it saves
    const int narrowFrom = 8;
    // a level of a URL holding more nodes than this is a tree full of the same URL: its owners are read one by one
    const int maxTwins = 1024;
    /// <summary>
    /// The holders of an address (in any culture) that hang from one of the parents by any of the relations a node can
    /// hang from its parent by, by internal id with their ids. Gone through from the side with fewer: the parents'
    /// children while they are no more than the holders, else each holder's parents. It reads relations and the address
    /// registry alone, no nodes, so it holds what can have a URL there and possibly more (the parent a node's URL takes,
    /// and the culture of an address, are left to the caller's check).
    /// </summary>
    Dictionary<int, Guid> childrenHolding(HashSet<Guid> parents, List<NodeKeyWithCulture> holders) {
        var found = new Dictionary<int, Guid>();
        if (holders.Count == 0 || parents.Count == 0) return found;
        var budget = Math.Max(holders.Count, 64);
        var children = new List<Guid>();
        foreach (var parentId in parents) {
            foreach (var relation in _parents) children.AddRange(_db.GetAllRelatedNodeIdsFromRelationId(relation.RelationId, parentId, !relation.ParentIsSource));
            if (children.Count > budget) break;
        }
        if (children.Count <= budget) {
            var ids = holders.Select(internalIdOf).ToHashSet();
            foreach (var child in children) {
                var id = _db.GetId(child);
                if (ids.Contains(id)) found[id] = child;
            }
            return found;
        }
        foreach (var holder in holders) {
            var id = internalIdOf(holder);
            if (id == 0 || found.ContainsKey(id)) continue; // held in several cultures
            var nodeId = _db.GetGuid(id);
            foreach (var relation in _parents) {
                if (_db.GetAllRelatedNodeIdsFromRelationId(relation.RelationId, nodeId, relation.ParentIsSource).Any(parents.Contains)) {
                    found[id] = nodeId;
                    break;
                }
            }
        }
        return found;
    }
    int internalIdOf(NodeKeyWithCulture owner) => owner.IdKey.HasInt ? owner.IdKey.Int : ResolveInternalId(_db, owner.IdKey);
    Guid guidOf(NodeKeyWithCulture owner) => owner.IdKey.HasGuid ? owner.IdKey.Guid : _db.GetGuid(owner.IdKey.Int);

    /// <summary>
    /// Whether the owner's URL is the one the address gives under the chain above (its parent first) and in
    /// the root: what comparing the two URLs, root included, would say, but found a step at a time from the
    /// bottom, without building either. An owner under another parent is told apart at that parent, where
    /// the addresses differ, and one that meets the chain at a node has the same URL from there up. So a
    /// check costs a step or two for each node holding the address, however deep they are, where building
    /// every owner's URL cost its whole chain: slow once many nodes share an address, as copies of a
    /// branch do.
    /// </summary>
    /// <param name="sameCulture">Whether the owner is read in the culture the chain above was: only then is a node
    /// of the chain met again the same URL from there up, as a node's address is its version's in a culture.</param>
    bool hasUrl(NodeMeta owner, string address, List<(Guid Id, string Address)> above, Guid root, bool sameCulture) {
        if (isRoot(owner.Id)) return false; // served at "/"
        if (!string.Equals(owner.Address, address, StringComparison.Ordinal)) return false;
        var current = owner;
        for (var i = 0; ; i++) {
            var parent = getParentMeta(current, sameCulture && i < above.Count ? above[i].Id : Guid.Empty, out var met);
            if (met) return true; // the chain's own node: the rest of the URL is the same
            if (parent == null) return i == above.Count && root == Guid.Empty && !hasRoots; // top level, as is the other
            if (isRoot(parent.Id)) return i == above.Count && root == parent.Id;
            if (i == above.Count) return false; // the owner's URL goes on where the other ends
            if (!string.Equals(parent.Address, above[i].Address, StringComparison.Ordinal)) return false; // an empty one too: no URL at all
            current = parent;
        }
    }

    // assets ////////////////////////////////////////////////////////////////////////////////////

    public override string GetAssetUrl(AssetUrl asset, bool absolute) {
        // readable formats keep the adjustment out of the token: the base token addresses the
        // original file, and the adjustment travels as query parameters or a short path segment
        var token = asset.Token;
        string? adjustmentQuery = null;   // "w=100&h=200"
        string? adjustmentSegment = null; // "w100h200"
        if (_o.AssetUrlFormat != AssetUrlFormat.Encrypted && asset.Adjustment != null && asset.BaseToken != null) {
            if (_o.AssetUrlFormat == AssetUrlFormat.QueryParameters || _o.AssetUrlStyle == AssetUrlStyle.UnderPageUrl) {
                if (FileAdjustmentUrlCodec.TryToQueryString(asset.Adjustment, out var query)) {
                    token = asset.BaseToken;
                    adjustmentQuery = query;
                }
            } else {
                if (FileAdjustmentUrlCodec.TryToShortString(asset.Adjustment, out var segment)) {
                    token = asset.BaseToken;
                    adjustmentSegment = segment;
                }
            }
        }
        // a readable property target replaces the token entirely: "pn=File&pid=123" or "File-123".
        // Only for plain node properties, and only when no adjustment is left inside the token
        // (an adjusted token cannot address a readable target):
        string? targetQuery = null;   // "pn=File&pid=123[&v=...]"
        string? targetSegment = null; // "File-123"
        string? targetText = null;    // canonical "{propertyName}-{id}", what the signature covers
        if (_o.PropertyPathFormat != PropertyPathUrlFormat.Encrypted
            && asset.PropertyPath is { } propertyPath && propertyPath.NodePath.Path.Length == 0
            && (asset.Adjustment == null || adjustmentQuery != null || adjustmentSegment != null)
            && tryGetPropertyName(propertyPath.PropertyId, out var propertyName)) {
            var key = propertyPath.NodePath.NodeKey;
            if (_o.PropertyPathFormat == PropertyPathUrlFormat.FriendlyShortString && _o.AssetUrlStyle == AssetUrlStyle.AssetRoot) {
                // the readable segment always uses the short internal id, resolved when the path is guid addressed
                var intId = ResolveInternalId(_db, key);
                if (intId != 0) targetText = targetSegment = propertyName + "-" + intId;
                // no int id (the node is not stored yet): keep the token
            } else {
                var idText = key.HasInt ? key.Int.ToString() : key.Guid.ToString();
                targetQuery = "pn=" + propertyName + "&pid=" + idText;
                targetText = propertyName + "-" + idText;
            }
            if (asset.ContentVersionId != null && targetText != null) { // cache buster; ignored on the way in
                targetQuery = targetQuery == null ? "v=" + asset.ContentVersionId : targetQuery + "&v=" + asset.ContentVersionId;
            }
        }
        // when a target or an adjustment is readable it sits outside the signed token, so the URL
        // carries its own signature binding the three together
        var isReadable = targetText != null || adjustmentQuery != null || adjustmentSegment != null;
        var signature = isReadable ? TrySignReadableAssetUrl(targetText != null ? null : token, targetText, asset.Adjustment) : null;
        if (_o.AssetUrlStyle == AssetUrlStyle.UnderPageUrl && asset.Target != UrlTarget.Node) {
            if (tryGetMeta(asset.Owner, Guid.Empty, out var ownerMeta)) {
                var ownerUrl = TryGetUrl(ownerMeta, absolute);
                if (ownerUrl != null) {
                    if (!string.IsNullOrEmpty(asset.FileName)) {
                        if (!ownerUrl.EndsWith('/')) ownerUrl += "/";
                        ownerUrl += UrlSafeFileName(asset.FileName);
                    }
                    var first = targetQuery ?? _o.AssetUrlParamName + "=" + SignTokenIfConfigured(token);
                    return ownerUrl + "?" + join(join(first, adjustmentQuery), signatureQuery(signature));
                }
            }
            // the owner has no page URL: fall through to the default placement
        }
        var url = AssetBaseAddress + AssetUrlRoot;
        if (targetSegment != null) url += targetSegment;
        else if (targetQuery != null) url += UrlSafeFileName(string.IsNullOrEmpty(asset.FileName) ? "file" : asset.FileName); // the path is cosmetic, the query addresses the target
        else url += SignTokenIfConfigured(token);
        if (adjustmentSegment != null) url += "/" + adjustmentSegment;
        if (targetQuery == null && !string.IsNullOrEmpty(asset.FileName)) url += "/" + UrlSafeFileName(asset.FileName);
        var fullQuery = join(join(targetQuery, adjustmentQuery), signatureQuery(signature));
        return fullQuery == null ? url : url + "?" + fullQuery;

        static string? signatureQuery(string? sig) => sig == null ? null : SignatureParamName + "=" + sig;
        static string? join(string? a, string? b) => a == null ? b : b == null ? a : a + "&" + b;
    }
    public override AssetTokenMatch? TryGetAssetToken(string completeUrl) {
        if (_o.AssetUrlStyle == AssetUrlStyle.UnderPageUrl) {
            var byTarget = tryMatchReadableTargetFromQuery(completeUrl);
            if (byTarget != null) return byTarget;
            var raw = UrlUtil.GetQueryParameter(completeUrl, _o.AssetUrlParamName);
            if (raw != null) {
                // the asset parameter marks this as an asset URL, so a bad signature refuses the
                // request instead of leaving the page underneath to answer it
                var token = ValidateAndStripSignature(raw);
                if (token == null) return AssetTokenMatch.Rejected;
                return tokenMatch(completeUrl, token, readableAdjustmentFromQuery(completeUrl));
            }
            // no asset parameter: the default placement below is the fallback for owners without a page URL
        }
        if (!TryGetAssetRootParts(completeUrl, out var rawToken, out var nextSegment)) return null;
        FileAdjustmentBase? adjustmentFor(string url) => _o.AssetUrlFormat switch {
            AssetUrlFormat.QueryParameters => readableAdjustmentFromQuery(url),
            AssetUrlFormat.FriendlyShortString => nextSegment == null ? null : FileAdjustmentUrlCodec.TryParseShortString(nextSegment),
            _ => null, // Encrypted: the token is self contained
        };
        if (_o.PropertyPathFormat != PropertyPathUrlFormat.Encrypted) {
            var byQuery = tryMatchReadableTargetFromQuery(completeUrl);
            if (byQuery != null) return byQuery;
            if (_o.PropertyPathFormat == PropertyPathUrlFormat.FriendlyShortString) {
                var target = tryParseTargetSegment(rawToken);
                if (target != null) return targetMatch(completeUrl, target, adjustmentFor(completeUrl));
            }
        }
        var assetToken = ValidateAndStripSignature(rawToken);
        // under the asset root nothing else can answer, so a bad signature is a refusal
        if (assetToken == null) return AssetTokenMatch.Rejected;
        return tokenMatch(completeUrl, assetToken, adjustmentFor(completeUrl));
    }
    /// <summary>A token addressed match. A readable adjustment sits outside the signed token, so the URL's own signature has to cover it.</summary>
    AssetTokenMatch tokenMatch(string completeUrl, string token, FileAdjustmentBase? adjustment) {
        if (adjustment != null && !ValidateReadableAssetUrl(completeUrl, token, null, adjustment)) return AssetTokenMatch.Rejected;
        return new AssetTokenMatch { Token = token, Adjustment = adjustment };
    }
    /// <summary>A readable target match. Nothing here is inside a token, so the URL's own signature covers the whole request.</summary>
    AssetTokenMatch targetMatch(string completeUrl, PropertyPath path, FileAdjustmentBase? adjustment) {
        var targetText = readableTargetText(path);
        if (targetText == null) return AssetTokenMatch.Rejected; // addressed a property that cannot be named
        if (!ValidateReadableAssetUrl(completeUrl, null, targetText, adjustment)) return AssetTokenMatch.Rejected;
        return new AssetTokenMatch { PropertyPath = path, Adjustment = adjustment };
    }
    /// <summary>The canonical "{propertyName}-{id}" text of a target, the form the signature covers regardless of how it was framed in the URL.</summary>
    string? readableTargetText(PropertyPath path) {
        if (!tryGetPropertyName(path.PropertyId, out var name)) return null;
        var key = path.NodePath.NodeKey;
        return name + "-" + (key.HasInt ? key.Int.ToString() : key.Guid.ToString());
    }
    FileAdjustmentBase? readableAdjustmentFromQuery(string completeUrl) {
        if (_o.AssetUrlFormat == AssetUrlFormat.Encrypted) return null;
        return FileAdjustmentUrlCodec.TryParseQuery(completeUrl);
    }
    AssetTokenMatch? tryMatchReadableTargetFromQuery(string completeUrl) {
        if (_o.PropertyPathFormat == PropertyPathUrlFormat.Encrypted) return null;
        var propertyName = UrlUtil.GetQueryParameter(completeUrl, "pn");
        var idText = UrlUtil.GetQueryParameter(completeUrl, "pid");
        if (propertyName == null || idText == null) return null;
        var propertyPath = tryResolvePropertyPath(propertyName, idText);
        if (propertyPath == null) return null;
        return targetMatch(completeUrl, propertyPath, readableAdjustmentFromQuery(completeUrl));
    }
    /// <summary>"{propertyName}-{node id}", the readable target segment. Property code names never contain '-', so the first dash is the separator.</summary>
    PropertyPath? tryParseTargetSegment(string segment) {
        var dash = segment.IndexOf('-');
        if (dash <= 0 || dash == segment.Length - 1) return null;
        return tryResolvePropertyPath(segment[..dash], segment[(dash + 1)..]);
    }
    PropertyPath? tryResolvePropertyPath(string propertyName, string idText) {
        NodeKey key;
        if (int.TryParse(idText, out var intId) && intId > 0) key = new NodeKey(intId);
        else if (Guid.TryParse(idText, out var guid)) key = new NodeKey(guid);
        else return null;
        try {
            var typeId = _db.GetNodeType(key);
            if (!_db.Datamodel.NodeTypes.TryGetValue(typeId, out var type)) return null;
            var property = type.AllProperties.Values.FirstOrDefault(p => string.Equals(p.CodeName, propertyName, StringComparison.OrdinalIgnoreCase));
            if (property == null) return null;
            return new NodePath(key).CreatePropertyPath(property.Id);
        } catch {
            return null; // an unknown node is a non-match, not an error
        }
    }
    bool tryGetPropertyName(Guid propertyId, out string propertyName) {
        propertyName = string.Empty;
        if (!_db.Datamodel.Properties.TryGetValue(propertyId, out var property) || string.IsNullOrEmpty(property.CodeName)) return false;
        propertyName = property.CodeName;
        return true;
    }

    // tree walk /////////////////////////////////////////////////////////////////////////////////

    bool isRoot(Guid nodeId) => nodeId != Guid.Empty && Roots?.IsRoot(nodeId) == true;
    bool tryGetMeta(NodeKey key, Guid cultureId, out NodeMeta meta) {
        var at = matchingAt;
        if (at != null) {
            var then = (cultureId == Guid.Empty ? QueryContext.MasterAdmin : QueryContext.MasterAdmin.Culture(cultureId)).Now(at.Value);
            return _db.TryGetNodeMeta(key, out meta!, then);
        }
        var b = batch;
        if (b != null) {
            var id = key.HasGuid ? key.Guid : b.Guids.GetValueOrDefault(key.Int);
            if (id != Guid.Empty && b.Metas.TryGetValue(id, out var cultures) && cultures.TryGetValue(cultureId, out var kept)) {
                meta = kept;
                return true;
            }
        }
        var ctx = cultureId == Guid.Empty ? QueryContext.MasterAdmin : QueryContext.MasterAdmin.Culture(cultureId);
        if (checking) {
            if (!_db.TryGetNodeMeta(key, out meta!, ctx.Unpublished())) return false;
            // an editor's read of a node with no version in the culture answers one in another: no version of it here
            if (meta.RevisionId != Guid.Empty && meta.CultureId != cultureId && meta.CultureId != Guid.Empty) return false;
        } else if (!_db.TryGetNodeMeta(key, out meta!, ctx)) return false;
        if (b != null) {
            b.Guids[meta.InternalId] = meta.Id;
            if (!b.Metas.TryGetValue(meta.Id, out var byCulture)) b.Metas[meta.Id] = byCulture = [];
            byCulture[cultureId] = meta;
        }
        return true;
    }
    /// <summary>
    /// A node read as the parent of another in a URL: as tryGetMeta reads it, and when readers read no version of it
    /// (never published, unpublished again, not released yet, expired) by the version an editor reads: its draft, else
    /// an archived one. So a published page under a page that is not has its URL already, the one it keeps when the
    /// parent is published, and the one its address is checked for. The parent itself is found by no URL meanwhile:
    /// the node a URL ends in is read as readers read it (matchByTree).
    /// </summary>
    bool tryGetParent(NodeKey key, Guid cultureId, out NodeMeta meta) {
        if (tryGetMeta(key, cultureId, out meta)) return true;
        if (checking) return false; // read with its drafts already
        var ctx = cultureId == Guid.Empty ? QueryContext.MasterAdmin : QueryContext.MasterAdmin.Culture(cultureId);
        if (matchingAt is { } at) ctx = ctx.Now(at);
        if (!_db.TryGetNodeMeta(key, out meta!, ctx.Unpublished())) return false;
        // an editor's read of a node with no version in the culture answers one in another: no version of it here
        return meta.RevisionId == Guid.Empty || meta.CultureId == cultureId || meta.CultureId == Guid.Empty;
    }
    /// <summary>
    /// The parent of a node: the first configured relation that accepts the node's type and has a
    /// parent for it. Relations that do not apply to the type, and relations that apply but hold no
    /// parent for this particular node, are skipped, so a node reachable through none of them is
    /// treated as a top-level node.
    /// </summary>
    NodeMeta? getParentMeta(NodeMeta meta) => getParentMeta(meta, Guid.Empty, out _);
    /// <param name="known">A node the caller has read in the same culture: when it is the parent, it is not
    /// read again, and the answer is null with <paramref name="isKnown"/> true.</param>
    NodeMeta? getParentMeta(NodeMeta meta, Guid known, out bool isKnown) => getParentMeta(meta.Id, meta.NodeTypeId, meta.CultureId, known, out isKnown);
    /// <summary>The parent of the node of the id and type, read in the culture: the node need have no version in it yet.</summary>
    NodeMeta? getParentMeta(Guid nodeId, Guid nodeTypeId, Guid cultureId, Guid known, out bool isKnown) {
        isKnown = false;
        if (batch is { } b) {
            if (!b.Parents.TryGetValue((nodeId, cultureId), out var parentId)) b.Parents[(nodeId, cultureId)] = parentId = findParentId(nodeId, nodeTypeId, cultureId);
            if (parentId is not Guid id) return null;
            if (known != Guid.Empty && id == known) {
                isKnown = true;
                return null;
            }
            return tryGetParent(new NodeKey(id), cultureId, out var parentMeta) ? parentMeta : null;
        }
        foreach (var parent in _parents) {
            if (!parent.ChildTypes.Contains(nodeTypeId)) continue; // not a relation this node type can hang from
            // when the parent is the relation source, the node is the target and the walk goes target -> source
            foreach (var parentId in _db.GetAllRelatedNodeIdsFromRelationId(parent.RelationId, nodeId, parent.ParentIsSource)) {
                if (known != Guid.Empty && parentId == known) {
                    isKnown = true;
                    return null;
                }
                if (tryGetParent(new NodeKey(parentId), cultureId, out var parentMeta)) return parentMeta;
                break; // the relation has a parent, but it is not readable in this context
            }
        }
        return null;
    }
    /// <summary>The id of the parent getParentMeta finds: in a batch, looked for once for each node.</summary>
    Guid? findParentId(Guid nodeId, Guid nodeTypeId, Guid cultureId) {
        foreach (var parent in _parents) {
            if (!parent.ChildTypes.Contains(nodeTypeId)) continue;
            foreach (var parentId in _db.GetAllRelatedNodeIdsFromRelationId(parent.RelationId, nodeId, parent.ParentIsSource)) {
                if (tryGetParent(new NodeKey(parentId), cultureId, out _)) return parentId;
                break; // the relation has a parent, but it is not readable in this context
            }
        }
        return null;
    }
    bool hasRoots => Roots is { All.Count: > 0 };

    // address batches (IUrlManagerBatch) ////////////////////////////////////////////////////////

    /// <summary>What the checks of an address batch read, kept until it ends, for the thread running it (inside the
    /// store's write lock): node metas by node and culture, each node's parent, and the nodes holding each address.</summary>
    sealed class BatchReads(int thread) {
        public readonly int Thread = thread;
        public readonly Dictionary<Guid, Dictionary<Guid, NodeMeta>> Metas = [];
        public readonly Dictionary<int, Guid> Guids = [];
        public readonly Dictionary<(Guid Node, Guid Culture), Guid?> Parents = [];
        public readonly Dictionary<string, List<NodeKeyWithCulture>> Owners = new(StringComparer.Ordinal);
        public readonly Dictionary<string, AddressHolders> Holders = new(StringComparer.Ordinal);
    }
    /// <summary>The nodes holding an address, by internal id and culture, and the cultures any of them holds it in.</summary>
    sealed class AddressHolders {
        public readonly HashSet<(int Id, Guid Culture)> Nodes = [];
        public readonly HashSet<Guid> Cultures = [];
        public void Add(int id, Guid culture) {
            Nodes.Add((id, culture));
            Cultures.Add(culture);
        }
    }
    BatchReads? _batch;
    BatchReads? batch => _batch is { } b && b.Thread == Environment.CurrentManagedThreadId ? b : null;
    public void BeginBatch() => _batch = new(Environment.CurrentManagedThreadId);
    public void EndBatch() => _batch = null;
    public void AddressChanged(Guid nodeId, int internalId, Guid cultureId, string? oldAddress, string? newAddress) {
        if (batch is not { } b) return;
        b.Metas.Remove(nodeId);
        if (oldAddress == newAddress) return;
        // kept up to date rather than read again: the next node of the batch holding the address finds them as they are
        if (oldAddress != null) {
            if (b.Owners.TryGetValue(oldAddress, out var owners)) owners.RemoveAll(o => o.IdKey.HasInt && o.IdKey.Int == internalId && o.CultureId == cultureId);
            if (b.Holders.TryGetValue(oldAddress, out var holders)) holders.Nodes.Remove((internalId, cultureId));
        }
        if (newAddress != null) {
            if (b.Owners.TryGetValue(newAddress, out var owners)) owners.Add(new NodeKeyWithCulture(new NodeKey(internalId), cultureId));
            if (b.Holders.TryGetValue(newAddress, out var holders)) holders.Add(internalId, cultureId);
        }
    }
    List<NodeKeyWithCulture> ownersOf(string address) {
        if (batch is not { } b) return [.. _db.GetNodeIdsFromAddress(address)];
        if (!b.Owners.TryGetValue(address, out var owners)) b.Owners[address] = owners = [.. _db.GetNodeIdsFromAddress(address)];
        return owners;
    }
    /// <summary>The nodes holding the address, by internal id and culture: in a batch, gathered once for each address.</summary>
    AddressHolders holdersOf(string address) {
        var b = batch;
        if (b != null && b.Holders.TryGetValue(address, out var kept)) return kept;
        var holders = new AddressHolders();
        foreach (var owner in ownersOf(address)) {
            if (owner.IdKey.HasInt) holders.Add(owner.IdKey.Int, owner.CultureId);
            else if (tryGetMeta(owner.IdKey, owner.CultureId, out var meta)) holders.Add(meta.InternalId, owner.CultureId);
        }
        if (b != null) b.Holders[address] = holders;
        return holders;
    }
    public bool TryGetUrlParent(NodeKey node, Guid cultureId, out Guid parentId) {
        parentId = Guid.Empty;
        if (isFlat) return false;
        var was = checking;
        checking = true; // asked for a check, and what it reads is kept for the batch's other checks
        try {
            if (!tryGetSelf(node, cultureId, out var id, out var typeId) || isRoot(id) || getParentMeta(id, typeId, cultureId, Guid.Empty, out _) is not { } parent) return false;
            parentId = parent.Id;
            return true;
        } finally {
            checking = was;
        }
    }
    public bool WillAddressResultInUniqueUrlAmongSiblings(NodeKey node, Guid cultureId, string address, Guid parentId) {
        switch (_o.UrlFormat) {
            case NodeUrlFormat.OnlyInt:
            case NodeUrlFormat.OnlyGuid:
            case NodeUrlFormat.EncodedGuidOnly:
            case NodeUrlFormat.IntAndAddress:
            case NodeUrlFormat.GuidAndAddress:
            case NodeUrlFormat.EncodedGuidAndAddress:
                return true; // URLs resolve by id, so duplicate addresses never collide
        }
        var was = checking;
        checking = true;
        try {
            if (!tryGetSelf(node, cultureId, out var id, out var typeId) || isRoot(id) || getParentMeta(id, typeId, cultureId, Guid.Empty, out _) is not { } parent || parent.Id != parentId) {
                return willBeUnique(node, cultureId, address); // not under that parent after all: the whole check
            }
            if (!tryBuildChain(parent, out var above, out var root)) return true; // the parent has no URL, so neither has the node
            var holders = holdersOf(address);
            if (holders.Nodes.Count == 0) return true;
            foreach (var relation in _parents) { // the parent's children, through any relation a child can hang from it by
                foreach (var siblingId in _db.GetAllRelatedNodeIdsFromRelationId(relation.RelationId, parentId, !relation.ParentIsSource)) {
                    if (siblingId == id) continue;
                    var siblingInt = _db.GetId(siblingId);
                    foreach (var culture in holders.Cultures) {
                        if (!holders.Nodes.Contains((siblingInt, culture)) || !tryGetMeta(new NodeKey(siblingId), culture, out var sibling)) continue;
                        if (culture == cultureId) {
                            if (getParentMeta(sibling)?.Id == parentId) return false; // the same address under the same parent: the same URL
                        } else if (hasUrl(sibling, address, above, root, false)) {
                            return false; // in another language, where the parent's URL is the same
                        }
                    }
                }
            }
            return true;
        } finally {
            checking = was;
        }
    }
    /// <summary>
    /// The relative segment path of the node: ancestor addresses joined from the domain root
    /// (exclusive) down to the node. False when the node has no path: an empty address on the
    /// chain, a cycle, or there are roots and the chain ends in none.
    /// </summary>
    bool tryBuildPath(NodeMeta meta, out string path, out Guid rootId) {
        path = string.Empty;
        if (!tryBuildChain(meta, out var chain, out rootId)) return false;
        if (chain.Count == 0) {
            path = "/";
            return true;
        }
        path = "/" + string.Join('/', Enumerable.Reverse(chain).Select(c => c.Address));
        return true;
    }
    /// <summary>
    /// The nodes whose addresses make up the node's path, the node first and up to below the domain root, with
    /// the root (Guid.Empty for none). False when the node has no path, as for tryBuildPath.
    /// </summary>
    bool tryBuildChain(NodeMeta meta, out List<(Guid Id, string Address)> chain, out Guid rootId) {
        chain = new(8);
        rootId = Guid.Empty;
        var current = meta;
        var depth = 0;
        while (true) {
            if (isRoot(current.Id)) {
                rootId = current.Id;
                break;
            }
            if (string.IsNullOrEmpty(current.Address)) return false; // a node without an address has no path
            chain.Add((current.Id, current.Address));
            var parent = getParentMeta(current);
            if (parent == null) break; // top of the tree
            current = parent;
            if (++depth > _o.MaxDepth) return false; // cycle guard
        }
        if (rootId == Guid.Empty && hasRoots) return false; // there are roots, and this node is under none
        return true;
    }
}
