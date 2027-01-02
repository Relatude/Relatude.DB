using Relatude.DB.Common;
using Relatude.DB.Datamodels;
using Relatude.DB.DataStores;
using Relatude.DB.FileConversion;

namespace Relatude.DB.Web;

/// <summary>
/// Pluggable mapping between public URLs and content. One instance per store; every store has one
/// (the store creates a flat <see cref="DefaultUrlManager"/> when none is configured).
/// <para>
/// The manager owns two kinds of URLs. Page URLs map nodes to readable paths: addresses are local
/// segments, several nodes may share an address as long as the manager produces unique complete
/// URLs (typically by prefixing dynamic data such as the parent chain). Asset URLs carry an opaque
/// store-encoded token addressing a file, an adjusted file or an embedded-content deeplink - the
/// manager only decides where that token lives in URL space, never what is inside it.
/// </para>
/// <para>
/// The manager is never responsible for security: publication, access and revision filtering is
/// applied by the store (driven by the QueryContext) after <see cref="GetMatches"/> returns.
/// Derive from <see cref="UrlManagerBase"/> to inherit the default asset URL behavior.
/// </para>
/// </summary>
public interface IUrlManager {

    /// <summary>Called once, before the store opens. The store reference can be kept and queried later.</summary>
    void Initialize(IDataStore store);

    /// <summary>
    /// Inbound page resolution. Returns every node the URL could refer to, best candidate first.
    /// The store hands the manager the URL as received by the web layer (path and query, and when
    /// available scheme and host). Return an empty array when the URL is not recognized.
    /// The store filters the candidates through the current QueryContext afterwards, so the manager
    /// should return matches regardless of publication or access.
    /// </summary>
    NodeKeyWithCulture[] GetMatches(string completeUrl);

    /// <summary>
    /// <see cref="GetMatches(string)"/> as at a time (QueryContext.NowUtc; null for now), for a manager that reads nodes
    /// to match a URL: a node released by then is a candidate. The store calls this one.
    /// </summary>
    NodeKeyWithCulture[] GetMatches(string completeUrl, DateTime? nowUtc) => GetMatches(completeUrl);

    /// <summary>
    /// Outbound page generation. The public URL of a node, or null when the node has no public URL.
    /// The meta carries Id, InternalId, Address, CultureId and NodeTypeId; anything else
    /// (parents, domain roots) is read from the store given at <see cref="Initialize"/>.
    /// </summary>
    string? TryGetUrl(NodeMeta meta, bool absolute);

    /// <summary>
    /// True when giving this node this address produces a complete URL that collides with no other
    /// node's URL. Used for editor-side validation before saving, and by the store's commit-time
    /// suffix loop (when false, the store appends -2, -3 ... until the address passes).
    /// The node itself must be excluded from the collision check. The node may not exist yet when
    /// validating an address for a new node.
    /// </summary>
    bool WillAddressResultInUniqueUrl(NodeKey node, Guid cultureId, string address);

    /// <summary>
    /// Outbound asset placement: the URL of a file, an adjusted file, an embedded-content deeplink
    /// or the fallback URL of a node the manager declared unroutable. The token is opaque - emit it
    /// unmodified somewhere <see cref="TryGetAssetToken"/> can find it again.
    /// </summary>
    string GetAssetUrl(AssetUrl asset, bool absolute);

    /// <summary>
    /// Inbound asset detection: extracts the token from a URL that <see cref="GetAssetUrl"/>
    /// produced, or null when the URL is not an asset URL. The store calls this before
    /// <see cref="GetMatches"/>, so asset URLs never reach page resolution. A manager that renders
    /// adjustments readably returns the parsed adjustment alongside the token (see
    /// <see cref="AssetTokenMatch"/>); a plain token converts implicitly.
    /// </summary>
    AssetTokenMatch? TryGetAssetToken(string completeUrl);

    /// <summary>
    /// True when a URL in an HTML or Markdown value is one of this site's, so the store resolves it and keeps it as an
    /// id based link that survives renames. A path from the root ("/about") is; a path relative to the page it is on
    /// ("about") never is, as the store does not know that page; a URL with a host only when this site is served at
    /// that host, since another site's URL can have the path of one of this site's pages. The default knows no host.
    /// </summary>
    bool IsOwnUrl(string url) => UrlUtil.IsRootRelative(url);

    /// <summary>
    /// Whether nodes' URLs are built below the node they have in this relation, and at which end that is. A link of such
    /// a relation moves a page, so its address is to be checked again (TransactionData.CheckAddresses).
    /// </summary>
    bool IsParentRelation(Guid relationId, out bool parentIsSource) {
        parentIsSource = false;
        return false;
    }

}

/// <summary>
/// Optional: what a URL manager offers an address batch (NodeAddressesAction) to check many addresses at less cost
/// than one at a time. Without it, every node of a batch gets <see cref="IUrlManager.WillAddressResultInUniqueUrl"/>.
/// </summary>
public interface IUrlManagerBatch {
    /// <summary>The node's parent in URL space; false when it has none: at the top, or when URLs have no parents.</summary>
    bool TryGetUrlParent(NodeKey node, Guid cultureId, out Guid parentId);
    /// <summary>
    /// What <see cref="IUrlManager.WillAddressResultInUniqueUrl"/> answers, for a node whose parent's URL is known to
    /// be unique: then only another child of that parent can have the URL the address gives, so the parent's children
    /// are all that is compared.
    /// </summary>
    bool WillAddressResultInUniqueUrlAmongSiblings(NodeKey node, Guid cultureId, string address, Guid parentId);
    /// <summary>Keeps what the checks read, on the calling thread, until <see cref="EndBatch"/>: a batch of checks in one transaction.</summary>
    void BeginBatch();
    /// <summary>A node's address in a culture changed during the batch, from one normalized address to another: what
    /// was kept of the node is read again, and the nodes holding the two addresses are brought up to date.</summary>
    void AddressChanged(Guid nodeId, int internalId, Guid cultureId, string? oldAddress, string? newAddress);
    void EndBatch();
}

/// <summary>What <see cref="IUrlManager.GetAssetUrl"/> is asked to place in URL space.</summary>
public sealed class AssetUrl {
    /// <summary>Opaque, URL-safe payload encoding the target (and any adjustment and content version). The store encodes and parses it; managers pass it through unmodified.</summary>
    public required string Token { get; init; }
    /// <summary>Property (a file), PropertyAdjusted (a file variant), EmbeddedNode (a deeplink), or Node (the fallback URL of a node without a page URL).</summary>
    public UrlTarget Target { get; init; }
    /// <summary>The node the asset belongs to, so a manager can build asset URLs on top of the owner's page URL.</summary>
    public NodeKey Owner { get; init; }
    /// <summary>Cosmetic file name, extension already corrected for adjustments. Null when the target has no file.</summary>
    public string? FileName { get; init; }
    /// <summary>The token without the adjustment, addressing the original file. Null for targets without an adjustment. Lets a manager render the adjustment readably (see <see cref="AssetUrlFormat"/> and <see cref="FileAdjustmentUrlCodec"/>) while the token still addresses the file.</summary>
    public string? BaseToken { get; init; }
    /// <summary>The requested file variant when Target is PropertyAdjusted, otherwise null. What a readable rendering serializes.</summary>
    public FileAdjustmentBase? Adjustment { get; init; }
    /// <summary>The property behind Property and PropertyAdjusted targets, otherwise null. Lets a manager render the target readably (see <see cref="PropertyPathUrlFormat"/>) instead of using the token.</summary>
    public PropertyPath? PropertyPath { get; init; }
    /// <summary>Cache-busting version of the file content, otherwise carried inside the token. A readable rendering emits it as a "v" query parameter; inbound parsing ignores it.</summary>
    public string? ContentVersionId { get; init; }
}

/// <summary>
/// What <see cref="IUrlManager.TryGetAssetToken"/> found in a URL: a token, or a property path the
/// manager rendered readably (see <see cref="PropertyPathUrlFormat"/>) - and, when the adjustment
/// was rendered readably too, the parsed adjustment, which the store combines with the target.
/// A plain string converts implicitly, so managers without readable renderings just return the token.
/// </summary>
public sealed class AssetTokenMatch {
    /// <summary>The opaque token, null when the manager identified the target as a property path instead.</summary>
    public string? Token { get; init; }
    /// <summary>The file property the URL addresses, when the manager rendered it readably. Takes precedence over Token.</summary>
    public PropertyPath? PropertyPath { get; init; }
    /// <summary>An adjustment rendered readably by the manager, parsed back. Null when the token is self contained.</summary>
    public FileAdjustmentBase? Adjustment { get; init; }
    /// <summary>
    /// True when the URL was recognized as an asset URL but refused - a missing, invalid or tampered
    /// signature. The store then stops instead of falling back to page resolution, so the request is
    /// as unrecognized as any other. See <see cref="Rejected"/>.
    /// </summary>
    public bool IsRejected { get; init; }
    /// <summary>
    /// Return this from <see cref="IUrlManager.TryGetAssetToken"/> for a URL that is an asset URL but
    /// must not resolve. Returning null instead means "not an asset URL at all", and the store then
    /// tries the URL as a page - which, for a tampered asset URL placed under a page URL, would
    /// serve the page rather than nothing.
    /// </summary>
    public static AssetTokenMatch Rejected { get; } = new() { IsRejected = true };
    public static implicit operator AssetTokenMatch?(string? token) => token == null ? null : new AssetTokenMatch { Token = token };
}
