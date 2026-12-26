using System.Runtime.CompilerServices;
using Relatude.DB.Common;
using Relatude.DB.Datamodels;
using Relatude.DB.DataStores;
using Relatude.DB.Query;
using Relatude.DB.Nodes;
using Relatude.DB.NodeServer;
using Relatude.DB.Transactions;
using Relatude.DB.Web.Models;

namespace Relatude.DB.Web;

/// <summary>
/// The sites of a store as the roots of its URLs (<see cref="IUrlRoots"/>): a site's address is in none of its pages'
/// URLs, and a request's host picks the site its paths are read below: the site the host is a domain of
/// (<see cref="IDomain"/>), else the only site, else the installation's default (<see cref="IInstallation.DefaultSite"/>).
/// Absolute URLs get the site's primary domain. A snapshot, as the URL manager asks it from inside the store: made
/// again after every write of a site, a domain or the installation (<see cref="SiteRootsPlugin"/>), and when the store
/// opens. <see cref="StartPages"/> reads the same one. A page made a site, or no longer one, keeps its children
/// and their siblings, so no address needs checking again.
/// </summary>
public sealed class SiteRoots : IUrlRoots {
    static readonly ConditionalWeakTable<Datamodel, SiteRoots> byModel = new();

    sealed record Snapshot(bool Loaded, bool Supported, HashSet<Guid> Sites, Dictionary<string, (Guid Site, bool Secondary)> ByHost,
        Dictionary<Guid, string> PrimaryHost, Dictionary<Guid, Guid> StartPage, Guid DefaultSite, Dictionary<Guid, string> DesignFolder) {
        public static readonly Snapshot Empty = new(false, false, [], [], [], [], Guid.Empty, []);
    }

    volatile Snapshot _now = Snapshot.Empty;
    readonly Lock _refreshing = new();
    NodeStore? _db;

    public void Initialize(IDataStore store) => byModel.AddOrUpdate(store.Datamodel, this);

    /// <summary>The roots the store's URL manager uses, read now when it uses none (a manager made without them).</summary>
    public static SiteRoots Of(NodeStore db) {
        if (byModel.TryGetValue(db.Datastore.Datamodel, out var roots)) {
            if (!roots._now.Loaded) roots.Refresh(db);
            return roots;
        }
        var read = new SiteRoots();
        read.Refresh(db);
        return read;
    }

    /// <summary>
    /// For a store opened by hand, as tests do, with a URL manager made by <see cref="SiteUrls.Manager"/>: call it before
    /// the store opens. The roots are then read at their first use once it is open, and again as sites and domains are
    /// written. AddRendering(), so AddRelatudeWeb(), does this for the server's stores.
    /// </summary>
    public static void Track(NodeStore db) {
        if (!db.Datastore.Datamodel.NodeTypesByFullName.ContainsKey(typeof(ISite).FullName!)) return;
        db.RegisterTransactionPlugin(new SiteRootsPlugin());
        if (byModel.TryGetValue(db.Datastore.Datamodel, out var roots)) roots._db ??= db;
    }

    internal static SiteRoots? Registered(NodeStore db) => byModel.TryGetValue(db.Datastore.Datamodel, out var roots) ? roots : null;

    /// <summary>
    /// The roots the store's URL manager keeps (one made by <see cref="SiteUrls.Manager"/>), or null for a store with
    /// another manager. Asking them reads nothing, where <see cref="Of"/> reads the sites for a store that keeps none.
    /// </summary>
    public static SiteRoots? Kept(NodeStore db) => Registered(db);

    // read at the first use once the store is open; the store's lock lets the URL manager read inside it, as it reads metas
    Snapshot now {
        get {
            var snapshot = _now;
            if (snapshot.Loaded || _db is not { } db || db.Datastore.State != DataStoreState.Open) return snapshot;
            Refresh(db);
            return _now;
        }
    }

    /// <summary>Reads the sites, their domains and the default site again, as the master admin in any culture.</summary>
    public void Refresh(NodeStore db) {
        lock (_refreshing) _now = read(db.Context.Admin().CultureFallbacks().Create());
    }

    static Snapshot read(NodeStore db) {
        var dm = db.Datastore.Datamodel;
        if (!dm.NodeTypesByFullName.ContainsKey(typeof(ISite).FullName!)) return Snapshot.Empty with { Loaded = true };
        var sites = db.Query<ISite>().Execute().ToList();
        var byHost = new Dictionary<string, (Guid, bool)>(StringComparer.OrdinalIgnoreCase);
        var primaryHost = new Dictionary<Guid, string>();
        var startPage = new Dictionary<Guid, Guid>();
        var designFolder = new Dictionary<Guid, string>();
        foreach (var site in sites) {
            if (site.StartPage.Id != Guid.Empty) startPage[site.Id] = site.StartPage.Id;
            if (site.DesignFolder?.Trim().Trim('/') is { Length: > 0 } folder) designFolder[site.Id] = folder;
            if (site.PrimaryDomain.TryGet(out var primary) && StartPages.HostOf(primary.Host) is { Length: > 0 } host) {
                primaryHost[site.Id] = host;
                byHost.TryAdd(host, (site.Id, false));
            }
        }
        foreach (var site in sites) {
            foreach (var domain in site.SecondaryDomains.Get()) {
                if (StartPages.HostOf(domain.Host) is { Length: > 0 } host) byHost.TryAdd(host, (site.Id, true));
            }
        }
        var ids = sites.Select(s => s.Id).ToHashSet();
        var defaultSite = ids.Count == 1 ? ids.First() : Guid.Empty;
        if (ids.Count > 1 && dm.NodeTypesByFullName.ContainsKey(typeof(IInstallation).FullName!)) {
            defaultSite = db.Query<IInstallation>().Execute().Select(i => i.DefaultSite.Id).FirstOrDefault(ids.Contains);
        }
        return new Snapshot(true, true, ids, byHost, primaryHost, startPage, defaultSite, designFolder);
    }

    /// <summary>Whether the store has sites at all: false for a datamodel without them.</summary>
    public bool Supported => now.Supported;
    /// <summary>Every site.</summary>
    public IReadOnlyCollection<Guid> All => now.Sites;
    /// <summary>The only site, or the installation's default one; Guid.Empty for none.</summary>
    public Guid DefaultSite => now.DefaultSite;

    /// <summary>The site the host (with its port, if any) is a domain of, and whether it is a secondary one: a domain naming the port first.</summary>
    public (Guid Site, bool Secondary)? SiteOf(string? host) {
        if (string.IsNullOrEmpty(host)) return null;
        var snapshot = now;
        return snapshot.ByHost.TryGetValue(host, out var found) || snapshot.ByHost.TryGetValue(UrlUtil.WithoutPort(host), out found) ? found : null;
    }

    /// <summary>
    /// The folder of design files that are the site's own (<see cref="ISite.DesignFolder"/>), or null. Asked with a
    /// node, the site is the one the node is below in the page tree; nothing is looked up while no site names a folder.
    /// </summary>
    public string? DesignFolderOf(Guid site) => now.DesignFolder.GetValueOrDefault(site);
    public string? DesignFolderOfNode(NodeStore db, Guid nodeId) =>
        now.DesignFolder.Count == 0 ? null : now.DesignFolder.GetValueOrDefault(SiteOfNode(db, nodeId));

    /// <summary>The page "/" shows for the site: its start page, else itself.</summary>
    public Guid StartPageOf(Guid site) => now.StartPage.GetValueOrDefault(site, site);

    /// <summary>The URL manager these are the roots of, when <see cref="SiteUrls.Manager"/> made it.</summary>
    internal DefaultUrlManager? Manager { get; set; }

    /// <summary>The site a node is below in the page tree, or is; Guid.Empty for a node below none.</summary>
    public Guid SiteOfNode(NodeStore db, Guid nodeId) {
        var sites = now.Sites;
        if (sites.Count == 0) return Guid.Empty;
        var tree = db.Mapper.GetRelationId<RTree>();
        var current = nodeId;
        for (var depth = 0; depth < 64; depth++) {
            if (sites.Contains(current)) return current;
            var parent = db.Datastore.GetAllRelatedNodeIdsFromRelationId(tree, current, true).FirstOrDefault();
            if (parent == Guid.Empty) break;
            current = parent;
        }
        return Guid.Empty;
    }

    public Guid RootOf(string? host) => SiteOf(host)?.Site ?? now.DefaultSite;
    public bool IsRoot(Guid nodeId) => now.Sites.Contains(nodeId);
    public string? HostOf(Guid rootId) => now.PrimaryHost.GetValueOrDefault(rootId);
    public bool IsOwnHost(string host) => now.ByHost.Keys.Any(h => string.Equals(UrlUtil.WithoutPort(h), host, StringComparison.OrdinalIgnoreCase));
}

/// <summary>Builds a site's URL manager: the page tree, its sites as the roots and their domains as hosts.</summary>
public static class SiteUrls {
    /// <summary>
    /// The URL manager of a site on Relatude.DB.Web: URLs follow the page tree (<see cref="RTree"/>) from its sites, which
    /// <see cref="SiteRoots"/> keeps. Set the rest of the options in <paramref name="configure"/>.
    /// </summary>
    public static DefaultUrlManager Manager(Action<DefaultUrlManagerOptions>? configure = null) {
        var options = new DefaultUrlManagerOptions { Parents = [new UrlParentRelation { ParentRelationName = nameof(RTree) }] };
        configure?.Invoke(options);
        var roots = new SiteRoots();
        return roots.Manager = new DefaultUrlManager(options) { Roots = roots };
    }
}

/// <summary>Reads the sites again after a write of a site, a domain, the installation or a site's domains.</summary>
internal sealed class SiteRootsPlugin : INodeTransactionPlugin {
    public NodeStore Database { get; set; } = null!;
    HashSet<Guid>? _types;
    HashSet<Guid>? _relations;

    HashSet<Guid> types => _types ??= [.. new[] { typeof(ISite), typeof(IDomain), typeof(IInstallation) }
        .SelectMany(t => Database.Datamodel.NodeTypesByFullName.TryGetValue(t.FullName!, out var type) ? type.ThisAndDescendingTypes.Keys : Enumerable.Empty<Guid>())];
    HashSet<Guid> relations => _relations ??= [Database.Mapper.GetRelationId<RSitePrimaryDomain>(), Database.Mapper.GetRelationId<RSiteSecondaryDomains>()];

    public void AddIdKeysThatNeedTypeInfo(ActionBase action, ref List<NodeKey>? keys) {
        switch (action) {
            case NodeAction { Node: NodeDataOnlyId } n: (keys ??= []).Add(n.Node.IdKey); break;
            case NodePropertyAction p:
                keys ??= [];
                if (p.NodeGuids != null) foreach (var g in p.NodeGuids) keys.Add(new(g));
                else if (p.NodeIds != null) foreach (var i in p.NodeIds) keys.Add(new(i));
                break;
            case NodeRevisionAction r: (keys ??= []).Add(r.NodeIdKey); break;
        }
    }

    public List<NodeKey> GetRelevantNodeIds(ActionBase action, Dictionary<NodeKey, Guid>? typeInfo) {
        bool relevant(NodeKey key) => typeInfo != null && typeInfo.TryGetValue(key, out var t) && types.Contains(t);
        switch (action) {
            case NodeAction n:
                var nodeType = n.Node is NodeDataOnlyId ? (typeInfo != null && typeInfo.TryGetValue(n.Node.IdKey, out var known) ? known : Guid.Empty) : n.Node.NodeType;
                return types.Contains(nodeType) ? [n.Node.IdKey] : [];
            case NodePropertyAction p: {
                var keys = p.NodeGuids?.Select(g => new NodeKey(g)) ?? p.NodeIds?.Select(i => new NodeKey(i)) ?? [];
                return keys.FirstOrDefault(relevant) is var first && relevant(first) ? [first] : [];
            }
            case NodeRevisionAction r: return relevant(r.NodeIdKey) ? [r.NodeIdKey] : [];
            case RelationAction rel when relations.Contains(rel.RelationId): return [rel.SourceGuid != Guid.Empty ? new NodeKey(rel.SourceGuid) : new NodeKey(rel.Source)];
            default: return [];
        }
    }

    public bool IsTypeRelevantForUploadAction(Guid typeId) => false;
    public void OnBefore(NodeKey id, ActionBase action, Transaction transaction) { }
    // after the commit, outside the store's lock: the sites are read as they are now
    public void OnAfter(NodeKey id, ActionBase action, ResultingOperation resultingOperation) {
        SiteRoots.Registered(Database)?.Refresh(Database);
        InstallationSearchWords.Apply(Database); // the installation's stop words and replacements, where they changed
        InstallationPronunciations.Apply(Database);
    }
    public void OnAfterError(NodeKey id, ActionBase action, Exception error) { }
    public void OnAfterFileUpload(FileValue fileValue, object node) { }
}

/// <summary>Has the roots of every store with sites kept as they are written (<see cref="SiteRoots.Track"/>).</summary>
internal sealed class SiteRootsInitializer : IStoreInitializer {
    public void Initialize(NodeStore store) => SiteRoots.Track(store);
}
