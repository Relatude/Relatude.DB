using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Html;
using Microsoft.AspNetCore.WebUtilities;
using Relatude.DB.NodeServer;
using Relatude.DB.Web.Models;
using Relatude.DB.Web.Rendering;
using Relatude.DB.Common;
using Relatude.DB.Datamodels;
using Relatude.DB.FileConversion;
using Relatude.DB.Native.Models;
using Relatude.DB.Nodes;
using Relatude.DB.Web;

namespace Relatude.DB.Web;

/// <summary>
/// The request as Relatude sees it: who is asking, in which culture, what the URL addresses, and the stores to
/// read and write with, each named for who it reads as: <see cref="VisitorDB"/> and <see cref="AdminDB"/>. One per
/// request, and every part of it is worked out on first use. Inject it in controllers, views and services; code
/// with no request takes <see cref="IRelatudeDB"/>.
/// </summary>
public sealed class RelatudeRequest(IHttpContextAccessor accessor, IRelatudeDB relatude, RelatudeRequestOptions options, ContentResolver resolver) {
    public HttpContext Http => accessor.HttpContext
        ?? throw new InvalidOperationException("RelatudeRequest is only available during a request. Code with no request takes IRelatudeDB.");

    /// <summary>False while the database is still starting. The stores throw until it is open.</summary>
    public bool IsOpen => relatude.IsOpen;

    // the master admin in no culture: for working out who asks and what the URL addresses, before the culture is known
    NodeStore store => relatude.IsOpen ? relatude.AdminDB : throw new InvalidOperationException("The database is not open yet. Check IsOpen first.");

    (Guid? Value, bool Done) _userId;
    /// <summary>
    /// The id of the signed-in visitor's user node, or null. How it is found is RelatudeRequestOptions.User. An id the store
    /// has no user for, such as a sign-in cookie from before the database was seeded again, is null: the store refuses
    /// to read as a user it does not have, so the visitor reads as anonymous instead.
    /// </summary>
    public Guid? UserId => once(ref _userId, () => options.UserId(Http, relatude) is { } id && isUser(id) ? id : null);

    bool isUser(Guid id) {
        if (!relatude.IsOpen || id == NodeConstants.MasterAdminUserId) return true;
        return store.Datastore.Datamodel.NodeTypesByFullName.ContainsKey(typeof(ISystemUser).FullName!) && store.TryGet<ISystemUser>(id, out _);
    }

    (IWebUser? Value, bool Done) _user;
    /// <summary>The signed-in visitor's user node, or null.</summary>
    public IWebUser? User => once(ref _user, () => UserId is { } id && store.TryGet<IWebUser>(id, out var user) ? user : null);

    public bool IsAuthenticated => UserId != null;

    bool _authenticated;
    /// <summary>
    /// Reads the visitor's identity from the request, the way the authentication middleware does. Routing runs
    /// before that middleware, so the route adapters call this first; later callers find the identity in place.
    /// Does nothing without an authentication scheme, or once the request is authenticated.
    /// </summary>
    public async ValueTask AuthenticateAsync() {
        if (_authenticated) return;
        _authenticated = true;
        var http = Http;
        if (http.User.Identity?.IsAuthenticated == true) return;
        var schemes = http.RequestServices.GetService<IAuthenticationSchemeProvider>();
        if (schemes == null || await schemes.GetDefaultAuthenticateSchemeAsync() == null) return;
        var result = await http.AuthenticateAsync();
        if (result.Succeeded) http.User = result.Principal;
    }

    (UrlKeys? Value, bool Done) _url;
    /// <summary>
    /// What the URL addresses, taken apart by the store's URL manager: a page, a stored file, or null for a URL that is
    /// not the store's. A previewed revision's page is found at the revision's own URL, published or not. A page marked
    /// deleted (in an editing system's wastebin), and its files, are not there: the URL manager reads nodes by id, which
    /// finds them, so they are left out here and answer 404 rather than a sign-in.
    /// </summary>
    public UrlKeys? Url => once(ref _url, () => {
        if (!relatude.IsOpen) return null;
        // as the master admin, so a page the visitor may not read is still told apart from one that does not exist
        var admin = selecting(QueryContext.MasterAdmin);
        if (previewed(admin) is { } shown) return deleted(shown) ? null : shown;
        if (StartPage is { } start) return start.Page is { } page && rootKeys(page) is { } keys && !deleted(keys) ? keys : null;
        return (parse(admin) ?? inAnyCulture()) is { } found && !deleted(found) ? found : null;
    });

    (RedirectAnswer? Value, bool Done) _redirect;
    /// <summary>
    /// Where the request is sent when its address is no page's or file's but a redirect's (<see cref="Redirects"/>), or a
    /// forced redirect's whatever is there. Null when no redirect matches; one that matches and leads nowhere (a loop, a
    /// page that is gone) is answered too, and does not act (<see cref="RedirectAnswer.Acts"/>). For GET and HEAD alone.
    /// </summary>
    public RedirectAnswer? Redirect => once(ref _redirect, () => {
        if (!relatude.IsOpen || !(HttpMethods.IsGet(Http.Request.Method) || HttpMethods.IsHead(Http.Request.Method))) return null;
        if (Redirects.Of(store) is not { Options.Enabled: true } redirects) return null;
        if (preview != null) return null; // an editor's preview shows the page that is there
        var request = RedirectRequest.Of(Http.Request);
        if (redirects.HasForced && redirects.Resolve(request, forcedOnly: true) is { Acts: true } forced) return forced;
        if (StartPage != null || Url != null) return null;
        return redirects.Resolve(request, sources: Http.RequestServices.GetServices<IRedirectSource>());
    });

    /// <summary>What <see cref="Redirect"/> answered, when it has been asked: for what logs requests after they are answered.</summary>
    public RedirectAnswer? RedirectAsked => _redirect.Done ? _redirect.Value : null;

    (StartPageAnswer? Value, bool Done) _start;
    /// <summary>
    /// What a request for "/" shows, as RelatudeRequestOptions.StartPage decides: by default the start page of the site
    /// the host is a domain of, a redirect to the site's primary domain, or a problem. Null for any other address, and
    /// when the option leaves "/" to the URL manager.
    /// </summary>
    public StartPageAnswer? StartPage => once(ref _start, () => relatude.IsOpen && StartPages.IsRoot(Http.Request) ? options.StartPage(this) : null);

    // the start page in no culture: the culture it is read in is the page's own (CultureOfPage)
    UrlKeys? rootKeys(Guid page) => store.Datastore.TryGet(page, out _, QueryContext.MasterAdmin.CultureFallbacks(true))
        ? new UrlKeys { Target = UrlTarget.Node, NodeKey = new NodeKey(page), CultureId = Guid.Empty }
        : null;

    /// <summary>
    /// A URL that names no culture, as the root's ("/") does, addresses its page in whichever culture the page is in. The
    /// store keeps such a match only when the context reads a version of the page, which the master admin reads only in
    /// no culture, so a page whose versions are all in cultures was not found at all.
    /// </summary>
    UrlKeys? inAnyCulture() => parse(selecting(QueryContext.MasterAdmin.CultureFallbacks(true))) is { CultureId: var culture } keys && culture == Guid.Empty ? keys : null;

    static readonly QueryContext anyVersion = QueryContext.MasterAdmin.Unpublished().CultureFallbacks();

    /// <summary>Whether the page the keys address, or the page of the file they address, is marked deleted.</summary>
    bool deleted(UrlKeys keys) {
        var node = keys.Target switch {
            UrlTarget.Node => keys.NodeKey,
            UrlTarget.Property or UrlTarget.PropertyAdjusted when keys.PropertyPath is { } path => path.NodePath.NodeKey,
            _ => (NodeKey?)null,
        };
        return node is { } key && store.Datastore.TryGetNodeMeta(key, out var meta, anyVersion) && meta.Deleted;
    }

    UrlKeys? parse(QueryContext ctx) {
        var request = Http.Request;
        var url = string.Concat(request.Scheme, "://", request.Host.Value, request.PathBase.Value, request.Path.Value, request.QueryString.Value);
        return store.TryParseUrl(url, out var keys, ctx) ? keys : null;
    }

    /// <summary>
    /// The request's URL taken apart by the store's URL manager as the context reads, whatever the request previews; null
    /// when it is not the store's, or the database is not open.
    /// </summary>
    public UrlKeys? ParseUrl(QueryContext context) => relatude.IsOpen ? parse(context) : null;

    /// <summary>
    /// The page of a previewed revision, when the URL is the revision's URL. The URL manager finds a page by its published
    /// version, so it would not find one that has none, a draft of a new page, nor a draft at another address.
    /// </summary>
    UrlKeys? previewed(QueryContext admin) {
        if (Preview is not { } selected || preview is not { } shown) return null;
        var request = Http.Request;
        UrlKeys keysOf(Guid node, int revisionKey) {
            var cultureId = store.Datastore.GetRevisions(node).FirstOrDefault(r => r.RevisionKey == revisionKey)?.CultureId ?? Guid.Empty;
            return new UrlKeys { Target = UrlTarget.Node, NodeKey = new NodeKey(node), CultureId = cultureId, CultureCode = cultureCodeOf(cultureId) };
        }
        if (shown.PageAt is { } pageAt) {
            foreach (var path in new[] { request.Path.Value, request.PathBase.Value + request.Path.Value }) {
                if (string.IsNullOrEmpty(path) || pageAt(path, admin) is not { } node) continue;
                var chosen = selected.FirstOrDefault(s => s.NodeId == node);
                if (chosen.NodeId == node) return keysOf(node, chosen.RevisionId);
            }
        }
        foreach (var revision in selected) {
            if (!shown.Named.Contains(revision.NodeId)) continue;
            string url;
            try {
                url = store.GetUrl(revision.NodeId, false, admin);
            } catch {
                continue; // no URL to give it
            }
            if (!samePath(url, request.Path.Value) && !samePath(url, request.PathBase.Value + request.Path.Value)) continue;
            return keysOf(revision.NodeId, revision.RevisionId);
        }
        return null;
    }

    /// <summary>The code of the culture node with the id, such as "nb-NO"; null for none.</summary>
    string? cultureCodeOf(Guid cultureId) {
        if (cultureId == Guid.Empty) return null;
        return store.Datastore.TryGet(cultureId, out var c, QueryContext.MasterAdmin)
            && c.TryGetValue(NodeConstants.NativeCulturePropertyCultureCode, out var v) && v is string s && s != "" ? s : null;
    }

    /// <summary>Whether a URL the store gave is at the path: its path alone, a trailing slash aside.</summary>
    static bool samePath(string url, string? path) {
        if (Uri.TryCreate(url, UriKind.Absolute, out var absolute) && absolute.Scheme is "http" or "https") url = absolute.AbsolutePath;
        var end = url.IndexOfAny(['?', '#']);
        if (end >= 0) url = url[..end];
        static string trimmed(string p) => p.Length > 1 ? p.TrimEnd('/') : p;
        return string.Equals(trimmed(url), trimmed(string.IsNullOrEmpty(path) ? "/" : path), StringComparison.Ordinal);
    }

    (RequestPreview? Value, bool Done) _shown;
    /// <summary>What the request previews (<see cref="IRequestPreviews"/>); null when it previews nothing.</summary>
    RequestPreview? preview => once(ref _shown, () =>
        relatude.IsOpen && Http.RequestServices.GetService<IRequestPreviews>() is { } previews ? previews.Find(this) : null);

    (NodeIdAndRevisionId[]? Value, bool Done) _preview;
    /// <summary>
    /// The revisions the request previews, which it reads whether they are published or not (<see cref="IRequestPreviews"/>).
    /// Null when the request previews none. Read access applies to them as to any version.
    /// </summary>
    public NodeIdAndRevisionId[]? Preview => once(ref _preview, () => {
        if (PreviewVersions is not { } versions) return null;
        var selected = new List<NodeIdAndRevisionId>();
        foreach (var (node, revisionId) in versions) {
            NodeDataRevision[] revisions;
            try {
                revisions = store.Datastore.GetRevisions(node);
            } catch {
                continue; // the node is gone
            }
            // by its key now: it changes as the revision is published or archived, its id does not
            if (revisions.FirstOrDefault(r => r.RevisionId == revisionId && r.RevisionId != Guid.Empty) is { } revision) selected.Add(new(node, revision.RevisionKey));
        }
        return selected.Count > 0 ? [.. selected] : null;
    });

    /// <summary>
    /// The previewed versions, a revision id by node id. For what reads files apart from the store too, as templates do.
    /// Null when the request previews none.
    /// </summary>
    public IReadOnlyDictionary<Guid, Guid>? PreviewVersions => preview is { Versions.Count: > 0 } shown ? shown.Versions : null;

    /// <summary>
    /// The page templates as the preview reads them, when it shows a version of one (a draft in a project, say), in place
    /// of the published ones the resolver keeps; null otherwise.
    /// </summary>
    public IReadOnlyList<ITemplate>? PreviewTemplates => once(ref _templates, () => {
        if (Preview is not { } selected) return null;
        var dm = store.Datamodel;
        if (!dm.NodeTypesByFullName.TryGetValue(typeof(ITemplate).FullName!, out var template)) return null;
        var any = selected.Any(s => {
            try { return dm.NodeTypes[store.Datastore.GetNodeType(s.NodeId)].ThisAndAllInheritedTypes.ContainsKey(template.Id); } catch { return false; }
        });
        return any ? AdminDB.Query<ITemplate>().Execute().ToArray() : null;
    });
    (IReadOnlyList<ITemplate>? Value, bool Done) _templates;

    /// <summary>
    /// The time the request reads the site at, when a preview shows it at another than now (UTC): release and expiry
    /// dates are read as they will be then. Null for now.
    /// </summary>
    public DateTime? PreviewTime => preview?.NowUtc;

    /// <summary>The context with the previewed revisions selected, at the previewed time; as it is when the request previews neither.</summary>
    QueryContext selecting(QueryContext ctx) {
        if (Preview == null && PreviewTime == null) return ctx;
        if (PreviewTime is { } at) ctx = ctx.Now(at);
        var copy = ctx.WithCancellation(ctx.CancellationToken); // a copy of its own: the shared contexts stay as they are
        copy.SelectedRevisions = Preview;
        return copy;
    }

    (string? Value, bool Done) _culture;
    bool _findingCulture;
    /// <summary>The culture to read in, such as "nb-NO", or null for content in no culture. How it is chosen is RelatudeRequestOptions.CultureCode.</summary>
    public string? CultureCode => once(ref _culture, () => {
        _findingCulture = true;
        try {
            return options.CultureCode(this);
        } finally {
            _findingCulture = false;
        }
    });

    /// <summary>
    /// The culture the page the URL addresses (or the page of the file it addresses) is read in: the URL's own, else, as
    /// for the root's URL ("/"), which names none, the page's: the preferred culture when the page has a version in it,
    /// else null when it has one in no culture, else the first culture it has one in, in the store's fallback order.
    /// Null when the URL addresses no page.
    /// </summary>
    public string? CultureOfPage(string? preferred = null) {
        if (Url is not { } keys) return null;
        if (!string.IsNullOrEmpty(keys.CultureCode)) {
            // a page's versions in two languages may share an address, and so the URL, which then names neither: the
            // preferred one's when it is at this URL too (the store puts the context's own culture first)
            if (!string.IsNullOrEmpty(preferred) && !string.Equals(preferred, keys.CultureCode, StringComparison.OrdinalIgnoreCase)
                && keys.Target == UrlTarget.Node && parse(selecting(QueryContext.MasterAdmin.Culture(preferred))) is { Target: UrlTarget.Node } inPreferred
                && string.Equals(inPreferred.CultureCode, preferred, StringComparison.OrdinalIgnoreCase) && sameNode(inPreferred.NodeKey, keys.NodeKey)) {
                return inPreferred.CultureCode;
            }
            return keys.CultureCode;
        }
        var key = keys.Target switch {
            UrlTarget.Node => keys.NodeKey,
            UrlTarget.Property or UrlTarget.PropertyAdjusted when keys.PropertyPath is { } path => path.NodePath.NodeKey,
            _ => (NodeKey?)null,
        };
        if (key is not { } page) return null;
        // the engine's fallback order picks the version: the preferred culture's, then the one in no culture, then the
        // cultures in the order they were made in
        var ctx = selecting(store.Context.Admin().Culture(preferred).CultureFallbacks(true).Create().QueryContext);
        var found = page.Guid != Guid.Empty ? store.Datastore.TryGet(page.Guid, out var node, ctx) : store.Datastore.TryGet(page.Int, out node, ctx);
        return found ? cultureCodeOf(node!.Meta?.CultureId ?? Guid.Empty) : null;
    }

    bool sameNode(NodeKey a, NodeKey b) {
        if (a.HasInt && b.HasInt) return a.Int == b.Int;
        Guid guidOf(NodeKey key) => key.HasGuid ? key.Guid : store.Datastore.GetGuid(key.Int);
        return guidOf(a) == guidOf(b);
    }

    NodeStore? _visitor;
    /// <summary>
    /// The store as the visitor: it reads in the request's culture and as the signed-in user, so read access and
    /// publication apply; publication not to the revisions the request previews (<see cref="Preview"/>), and release
    /// and expiry at the time it previews (<see cref="PreviewTime"/>).
    /// </summary>
    public NodeStore VisitorDB => _visitor ??= _findingCulture
        ? throw new InvalidOperationException("The request's culture is still being worked out, and its stores read in that culture. RelatudeRequestOptions.CultureCode may use User, Url and CultureOfPage, not VisitorDB, AdminDB or FileDB.")
        : Preview == null && PreviewTime == null
            ? store.Context.Culture(CultureCode).User(UserId ?? Guid.Empty).Create()
            : store.Context.With(selecting(store.Context.Culture(CultureCode).User(UserId ?? Guid.Empty).Create().QueryContext)).Create();

    NodeStore? _admin;
    /// <summary>
    /// The visitor's store with access checks off: the same culture, previewed revisions and time, whoever may read
    /// what. With culture fallback on, as a store in a culture reads nothing that is in no culture, such as the users:
    /// so it never reads less than the visitor does. For trusted code only, never to render content for the visitor.
    /// </summary>
    public NodeStore AdminDB => _admin ??= VisitorDB.Context.Admin().CultureFallbacks().Create();

    (object? Value, bool Done) _node;
    /// <summary>
    /// The node the URL addresses, read as the visitor; null when the URL addresses none, or one the visitor may not read.
    /// An older version of it, when the request previews one (<see cref="RequestPreview.Older"/>): its values as they were,
    /// its relations as they are.
    /// </summary>
    public object? Node => once(ref _node, () => Url is { Target: UrlTarget.Node } keys && CanRead(keys.NodeKey) ? older(keys.NodeKey) ?? VisitorDB.Get(keys.NodeKey) : null);

    /// <summary>The older version of the node the request previews, as the visitor reads it; null when it previews none of the node.</summary>
    object? older(NodeKey key) {
        if (preview?.Older is not { Count: > 0 } older) return null;
        var id = key.Guid != Guid.Empty ? key.Guid : store.Datastore.TryGetGuid(key.Int, out var guid) ? guid : Guid.Empty;
        return older.TryGetValue(id, out var node) ? VisitorDB.Get<object>(node) : null;
    }

    /// <summary>
    /// The older versions of nodes the request previews, by node id: each node's values as they were. For what reads a
    /// node's data apart from <see cref="Node"/>, as templates do. Null when it previews none.
    /// </summary>
    public IReadOnlyDictionary<Guid, INodeData>? PreviewNodes => once(ref _previewNodes, () =>
        preview?.Older is { Count: > 0 } older ? older.ToDictionary(o => o.Key, o => (INodeData)o.Value) : null);
    (IReadOnlyDictionary<Guid, INodeData>? Value, bool Done) _previewNodes;

    /// <summary>True when the URL addresses a page or a file that exists but the visitor may not read (<see cref="FileDB"/> for a file).</summary>
    public bool AccessDenied => Url?.Target switch {
        UrlTarget.Node => Node == null,
        UrlTarget.Property or UrlTarget.PropertyAdjusted => FileDB == null,
        _ => false,
    };

    (NodeStore? Value, bool Done) _files;
    /// <summary>
    /// The store to read the stored file the URL addresses with, or null when it addresses none, or one no one here may
    /// read. The visitor's (<see cref="VisitorDB"/>) when it holds the file the URL names. Else, when another user may read
    /// the request's files (<see cref="IRequestFileReader"/>, an editor's browser), that user's, in the version of the
    /// node that holds that file and that the user reads, a draft or one the visitor may not. A file URL names its file
    /// by the file's hash as well as by its node and property, and a node's versions may each hold another file, so the
    /// version is the one whose file gives the URL: the published page's picture on the page, the draft's in an editor.
    /// Else the visitor's as it is, whatever the URL's hash.
    /// </summary>
    public NodeStore? FileDB => once(ref _files, () => {
        if (Url is not { Target: UrlTarget.Property or UrlTarget.PropertyAdjusted, PropertyPath: { } path } keys) return null;
        var visitor = CanRead(path.NodePath.NodeKey) ? VisitorDB : null;
        if (visitor != null && names(visitor.QueryContext, keys)) return visitor;
        return otherReader(keys, path) ?? visitor;
    });

    /// <summary>The store of the user who may read the request's files besides the visitor, in the version of the node whose file the URL names; null when none.</summary>
    NodeStore? otherReader(UrlKeys keys, PropertyPath path) {
        if (Http.RequestServices.GetService<IRequestFileReader>()?.UserOf(Http) is not { } userId || !isUser(userId)) return null;
        var key = path.NodePath.NodeKey;
        var nodeId = key.Guid != Guid.Empty ? key.Guid : store.Datastore.TryGetGuid(key.Int, out var guid) ? guid : Guid.Empty;
        if (nodeId == Guid.Empty) return null;
        // as an editor reads: drafts first, in every culture
        var edit = store.Context.User(userId).CultureFallbacks(true).Unpublished(true).EditView(true).Create().QueryContext;
        NodeDataRevision[] revisions;
        try {
            revisions = store.Datastore.GetRevisions(nodeId);
        } catch {
            revisions = [];
        }
        foreach (var version in revisions.Select(r => (int?)r.RevisionKey).Prepend(null)) {
            var ctx = edit;
            if (version is { } revisionKey) {
                ctx = edit.WithCancellation(edit.CancellationToken); // a copy of its own, given the revision
                ctx.SelectedRevisions = [new(nodeId, revisionKey)];
            }
            if (!names(ctx, keys)) continue;
            var reader = store.Context.With(ctx).Create();
            if (reader.Datastore.TryGet(nodeId, out _)) return reader;
        }
        return null;
    }

    /// <summary>Whether the file the context reads at the URL's property is the one the URL names: its URL is the request's.</summary>
    bool names(QueryContext ctx, UrlKeys keys) {
        string url;
        try {
            url = keys.Target == UrlTarget.PropertyAdjusted && keys.Adjustment is { } adjustment
                ? store.Datastore.GetUrl(keys.PropertyPath!, adjustment, false, ctx)
                : store.Datastore.GetUrl(keys.PropertyPath!, false, ctx);
        } catch {
            return false; // no file there
        }
        var end = url.IndexOfAny(['?', '#']);
        var at = PathString.FromUriComponent(end >= 0 ? url[..end] : url).Value;
        var request = Http.Request;
        return string.Equals(at, request.Path.Value, StringComparison.Ordinal) || string.Equals(at, request.PathBase.Add(request.Path).Value, StringComparison.Ordinal);
    }

    /// <summary>
    /// Whether the visitor may read the node: it is published, and its read access admits the visitor's groups. A read by
    /// id, which reads a node marked deleted as well, which <see cref="Url"/> has left out already.
    /// </summary>
    public bool CanRead(NodeKey key) => key.Guid != Guid.Empty ? VisitorDB.Datastore.TryGet(key.Guid, out _) : VisitorDB.Datastore.TryGet(key.Int, out _);

    /// <summary>The page the URL addresses with its template, or null.</summary>
    public ContentMatch? Content => resolver.GetContent(Http);
    /// <summary>The page the URL addresses and what renders it, or null.</summary>
    public ContentRender? Render => resolver.GetRender(Http);

    public string GetUrl(object node, bool absolute = false) => VisitorDB.GetUrl(node, absolute);
    public string GetUrl(FileValue file, bool absolute = false) => VisitorDB.GetUrl(file, absolute);
    public string GetUrl(FileValue file, FileAdjustmentBase adjustment, bool absolute = false) => VisitorDB.GetUrl(file, adjustment, absolute);

    /// <summary>
    /// The picture as HTML that is cropped to whatever size the page gives it, as the server would crop it to that size,
    /// read as the visitor (<see cref="DynamicImageExtensions.GetDynamicImageHtml"/>). On a page that marks its fields
    /// (<see cref="RelatudeField.IsShown"/>), the box is marked as the field it shows, as <c>relatude-for</c> marks an
    /// element, and as placed about a focus point of its own (<see cref="OwnFocusAttribute"/>) when the options name one.
    /// </summary>
    public HtmlString GetDynamicImageHtml(FileValue? file, int maxWidthPx = 1000, int maxHeightPx = 1000, DynamicImageOptions? options = null) {
        if (file?.PropertyPath is { } path && RelatudeField.IsShown(Http) && path.NodePath.Path.Length == 0 && path.NodePath.NodeKey.HasGuid
            && options?.Attributes?.ContainsKey(RelatudeField.AttributeName) != true
            && store.Datamodel.Properties.TryGetValue(path.PropertyId, out var property)
            && RelatudeField.ValueOf(Http, path.NodePath.NodeKey.Guid, property.CodeName) is { } field) {
            var attributes = new Dictionary<string, string?>(options?.Attributes ?? new Dictionary<string, string?>()) { [RelatudeField.AttributeName] = field };
            // a box placed about a point of its own: a preview leaves it as it is while the picture's point moves
            var a = options?.Adjustment;
            if (a != null && (a.FocusX != null || a.FocusY != null || a.OffsetX is { } ox && ox != 0 || a.OffsetY is { } oy && oy != 0)) attributes[OwnFocusAttribute] = "own";
            options = (options ?? new()) with { Attributes = attributes };
        }
        return file.GetDynamicImageHtml(VisitorDB, maxWidthPx, maxHeightPx, options);
    }

    /// <summary>
    /// The video in the site's player, read as the visitor (<see cref="VideoPlayerExtensions.GetVideoPlayerHtml"/>). On a page
    /// that marks its fields (<see cref="RelatudeField.IsShown"/>), the element is marked as the field it shows.
    /// </summary>
    public HtmlString GetVideoPlayerHtml(FileValue? file, VideoPlayerOptions? options = null) {
        if (file?.PropertyPath is { } path && RelatudeField.IsShown(Http) && path.NodePath.Path.Length == 0 && path.NodePath.NodeKey.HasGuid
            && options?.Attributes?.ContainsKey(RelatudeField.AttributeName) != true
            && store.Datamodel.Properties.TryGetValue(path.PropertyId, out var property)
            && RelatudeField.ValueOf(Http, path.NodePath.NodeKey.Guid, property.CodeName) is { } field) {
            var attributes = new Dictionary<string, string?>(options?.Attributes ?? new Dictionary<string, string?>()) { [RelatudeField.AttributeName] = field };
            options = (options ?? new()) with { Attributes = attributes };
        }
        return file.GetVideoPlayerHtml(VisitorDB, options);
    }

    /// <summary>On pages that mark their fields, the mark of a dynamic image placed about a focus point of its own, not the picture's.</summary>
    public const string OwnFocusAttribute = "data-relatude-focus";

    static T once<T>(ref (T Value, bool Done) slot, Func<T> work) {
        if (!slot.Done) slot = (work(), true);
        return slot.Value;
    }
}

/// <summary>How a request is read. Set on AddRelatudeWeb(o => …) or AddRelatudeCMS(o => …); every setting has a default that fits most sites.</summary>
public sealed class RelatudeRequestOptions {
    /// <summary>
    /// The user node of the signed-in visitor. The default reads the NameIdentifier claim as the node's id, which
    /// is what RelatudePrincipal.For writes, else finds the user by the Email claim. It is asked before the request has
    /// a visitor or a culture, so it gets the application's database, not the request.
    /// </summary>
    public Func<HttpContext, IRelatudeDB, Guid?> UserId { get; set; } = DefaultUser;

    /// <summary>
    /// The culture to read in. The default takes the URL's culture, else the page's (<see cref="RelatudeRequest.CultureOfPage"/>,
    /// with the user's preferred one first), else the user's preferred one, else none. It may use the request's User,
    /// Url and CultureOfPage; its stores read in the culture, so they throw until it is known.
    /// </summary>
    public Func<RelatudeRequest, string?> CultureCode { get; set; } = DefaultCulture;

    /// <summary>
    /// What a request for "/" shows, whatever its query string: a page, a redirect or a problem; null leaves "/" to the
    /// URL manager. The default (<see cref="StartPages.Default"/>) finds the site by the host's domain, else the only
    /// site or the installation's default one, and shows its start page. Set it to decide by anything else, such as the
    /// visitor's address, a cookie or the referrer, falling back to the default: <c>o.StartPage = r => mine(r) ??
    /// StartPages.Default(r)</c>. It is asked while the culture is being worked out, so it may use Http, User and
    /// StartPages.StoreOf, not VisitorDB or AdminDB.
    /// </summary>
    public Func<RelatudeRequest, StartPageAnswer?> StartPage { get; set; } = StartPages.Default;

    /// <summary>
    /// What a page or file the visitor may not read answers: on, a login redirect for an anonymous visitor and
    /// 403 for a signed-in one; off, the request falls through like a URL with no content, so a 404.
    /// </summary>
    public bool LoginRedirect { get; set; } = true;

    public static Guid? DefaultUser(HttpContext http, IRelatudeDB relatude) {
        var principal = http.User;
        if (principal.Identity?.IsAuthenticated != true) return null;
        if (Guid.TryParse(principal.FindFirstValue(ClaimTypes.NameIdentifier), out var id)) return id;
        var email = principal.FindFirstValue(ClaimTypes.Email)?.Trim().ToLowerInvariant();
        if (string.IsNullOrEmpty(email) || !relatude.IsOpen) return null;
        var admin = relatude.AdminDB;
        if (!admin.Datastore.Datamodel.NodeTypesByFullName.ContainsKey(typeof(IWebUser).FullName!)) return null;
        return admin.Query<IWebUser>().Where(u => u.Email == email).Execute().FirstOrDefault()?.Id;
    }

    public static string? DefaultCulture(RelatudeRequest current) {
        var preferred = current.User?.CultureCode is { Length: > 0 } code ? code : null;
        return current.CultureOfPage(preferred) ?? preferred;
    }
}

/// <summary>The principal to sign a user in with, which a request reads back as that user (<see cref="RelatudeRequestOptions.DefaultUser"/>).</summary>
public static class RelatudePrincipal {
    /// <summary>
    /// The user's id as NameIdentifier, name, email, and the names of the groups the user is a member of as roles,
    /// so [Authorize(Roles = "Editors")] works beside the store's own read access.
    /// </summary>
    public static ClaimsPrincipal For(IWebUser user, string authenticationType) {
        var claims = new List<Claim> { new(ClaimTypes.NameIdentifier, user.Id.ToString()) };
        if (!string.IsNullOrEmpty(user.Name)) claims.Add(new(ClaimTypes.Name, user.Name));
        if (!string.IsNullOrEmpty(user.Email)) claims.Add(new(ClaimTypes.Email, user.Email));
        foreach (var group in user.Memberships) {
            if (!string.IsNullOrEmpty(group.Name)) claims.Add(new(ClaimTypes.Role, group.Name));
        }
        return new ClaimsPrincipal(new ClaimsIdentity(claims, authenticationType, ClaimTypes.Name, ClaimTypes.Role));
    }
}
