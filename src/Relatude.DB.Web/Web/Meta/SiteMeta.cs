using System.Runtime.CompilerServices;
using Relatude.DB.Common;
using Relatude.DB.Datamodels;
using Relatude.DB.DataStores;
using Relatude.DB.Nodes;
using Relatude.DB.NodeServer;
using Relatude.DB.Query;
using Relatude.DB.Transactions;
using Relatude.DB.Web.Models;

namespace Relatude.DB.Web;

/// <summary>The parts of <see cref="SiteMeta"/>, each turned off in code for every site or on a site's settings for that site.</summary>
public enum SiteMetaPart {
    RobotsTxt, Sitemap, RobotsHeader, HeadTags, Icons, LlmsTxt, MarkdownPages, CustomHtml, SecurityTxt, IndexNow,
}

/// <summary>
/// What a site may have of <see cref="SiteMeta"/>, set in code (<c>ConfigureSiteMeta</c>): a part off here is off for
/// every site, and <see cref="Enabled"/> false registers nothing at all.
/// </summary>
public sealed class SiteMetaOptions {
    /// <summary>False: no settings are read, no address is answered and no page is touched.</summary>
    public bool Enabled { get; set; } = true;
    public bool RobotsTxt { get; set; } = true;
    public bool Sitemap { get; set; } = true;
    public bool RobotsHeader { get; set; } = true;
    public bool HeadTags { get; set; } = true;
    public bool Icons { get; set; } = true;
    public bool LlmsTxt { get; set; } = true;
    public bool MarkdownPages { get; set; } = true;
    public bool CustomHtml { get; set; } = true;
    public bool SecurityTxt { get; set; } = true;
    public bool IndexNow { get; set; } = true;
    /// <summary>
    /// Has the last word on whether a request's site is indexed: given the request and the verdict the rule came to,
    /// answers whether it is. Null leaves it to the rule (<see cref="SiteIndexing"/>).
    /// </summary>
    public Func<HttpContext, IndexVerdict, bool>? Indexable { get; set; }
    /// <summary>
    /// Paths robots.txt disallows besides the database's admin UI and Relatude.DB.Web's own: an editing system adds
    /// its own here.
    /// </summary>
    public List<string> PrivatePaths { get; } = ["/relatude.web/"];

    public bool Allows(SiteMetaPart part) => Enabled && part switch {
        SiteMetaPart.RobotsTxt => RobotsTxt,
        SiteMetaPart.Sitemap => Sitemap,
        SiteMetaPart.RobotsHeader => RobotsHeader,
        SiteMetaPart.HeadTags => HeadTags,
        SiteMetaPart.Icons => Icons,
        SiteMetaPart.LlmsTxt => LlmsTxt,
        SiteMetaPart.MarkdownPages => MarkdownPages,
        SiteMetaPart.CustomHtml => CustomHtml,
        SiteMetaPart.SecurityTxt => SecurityTxt,
        SiteMetaPart.IndexNow => IndexNow,
        _ => false,
    };
}

/// <summary>
/// The Meta settings of a store's sites (<see cref="ISiteMeta"/>) as a snapshot in memory, so a request reads no node
/// for them: made again after a write of a settings node, a site, a domain or the installation, and when the store
/// opens. A site without a settings node has the defaults. Kept by <see cref="Track"/>, which AddRendering() calls for
/// the server's stores.
/// </summary>
public sealed class SiteMeta {
    static readonly ConditionalWeakTable<Datamodel, SiteMeta> byModel = new();

    sealed record Snapshot(bool Loaded, Dictionary<Guid, ISiteMeta> BySite, ISiteMeta Defaults);

    readonly NodeStore _root;
    readonly Lock _refreshing = new();
    volatile Snapshot? _now;
    int _version, _pages;
    long _readAt;
    string _print = "";

    SiteMeta(NodeStore root, SiteMetaOptions options) {
        _root = root;
        Options = options;
    }

    public SiteMetaOptions Options { get; }

    /// <summary>The Meta of the store; null when it is not kept (no <see cref="ISiteMeta"/> in its datamodel, or off in code).</summary>
    public static SiteMeta? Of(NodeStore db) => byModel.TryGetValue(db.Datastore.Datamodel, out var found) ? found : null;

    /// <summary>Keeps the Meta of a store, and its sitemaps: call it before the store opens, as AddRendering() does for the server's stores. Null when its datamodel has no <see cref="ISiteMeta"/> or the options are off.</summary>
    public static SiteMeta? Track(NodeStore db, SiteMetaOptions? options = null) {
        options ??= new();
        var dm = db.Datastore.Datamodel;
        if (!options.Enabled || !dm.NodeTypesByFullName.ContainsKey(typeof(ISiteMeta).FullName!)) return null;
        var meta = new SiteMeta(db, options);
        byModel.AddOrUpdate(dm, meta);
        db.RegisterTransactionPlugin(new SiteMetaPlugin());
        if (options.Sitemap) Sitemaps.Track(db);
        return meta;
    }

    /// <summary>The store as the master admin, published, in any culture.</summary>
    public NodeStore Store => _root.Context.Admin().CultureFallbacks().Create();

    /// <summary>Moves at every change of the settings, the sites or the domains: what is made of them is made again when it moved.</summary>
    public int Version => Volatile.Read(ref _version);
    /// <summary>Moves at every write of a page: what is made of the pages (llms.txt) is made again when it moved.</summary>
    public int PagesVersion => Volatile.Read(ref _pages);

    bool isOpen => _root.Datastore.State == DataStoreState.Open;

    /// <summary>
    /// How long the settings read are trusted. A write of a settings node tells the plugin, and they are read again at
    /// once; a file stored in one, a revert and a log put in place tell no plugin, so they are also read again this often.
    /// </summary>
    public static TimeSpan ReadAgainAfter { get; set; } = TimeSpan.FromSeconds(15);

    Snapshot now {
        get {
            var snapshot = _now;
            if (snapshot is { Loaded: true }) {
                var at = Volatile.Read(ref _readAt);
                if (Environment.TickCount64 - at > ReadAgainAfter.TotalMilliseconds && isOpen && Interlocked.CompareExchange(ref _readAt, Environment.TickCount64, at) == at) {
                    _ = Task.Run(() => { try { ReadAgain(); } catch { } });
                }
                return snapshot;
            }
            if (!isOpen) return snapshot ?? new(false, [], defaults());
            Refresh();
            return _now!;
        }
    }

    ISiteMeta defaults() => _root.Create<ISiteMeta>();

    static readonly System.Reflection.PropertyInfo[] settingsProperties = typeof(ISiteMeta).GetProperties();

    (Dictionary<Guid, ISiteMeta> BySite, string Print) read() {
        var bySite = new Dictionary<Guid, ISiteMeta>();
        // a site with two settings nodes (made at once by two requests, before that was guarded) keeps to one
        foreach (var settings in Store.Query<ISiteMeta>().Execute().OrderBy(s => s.Id)) bySite.TryAdd(settings.Site, settings);
        var print = new System.Text.StringBuilder();
        foreach (var s in bySite.Values.OrderBy(s => s.Site)) {
            print.Append(s.Id).Append('|');
            foreach (var p in settingsProperties) {
                print.Append(p.GetValue(s) switch {
                    FileValue f => f.IsEmpty ? "" : f.Hash + f.FileId,
                    string[] list => string.Join('\u001f', list),
                    null => "",
                    var v => v.ToString(),
                }).Append('\u001e');
            }
        }
        return (bySite, print.ToString());
    }

    /// <summary>Reads the settings again.</summary>
    public void Refresh() {
        lock (_refreshing) {
            var (bySite, print) = read();
            _print = print;
            _now = new Snapshot(true, bySite, defaults());
            Volatile.Write(ref _readAt, Environment.TickCount64);
            Interlocked.Increment(ref _version);
        }
    }

    /// <summary>Reads the settings again, and takes them (<see cref="Version"/> moves) only when they differ from those read before.</summary>
    public bool ReadAgain() {
        lock (_refreshing) {
            var (bySite, print) = read();
            Volatile.Write(ref _readAt, Environment.TickCount64);
            if (_now is { Loaded: true } && print == _print) return false;
            _print = print;
            _now = new Snapshot(true, bySite, defaults());
            Interlocked.Increment(ref _version);
            return true;
        }
    }

    internal void PagesWritten() => Interlocked.Increment(ref _pages);

    /// <summary>The site's settings: its node's, else the defaults.</summary>
    public ISiteMeta For(Guid site) {
        var snapshot = now;
        return snapshot.BySite.TryGetValue(site, out var settings) ? settings : snapshot.Defaults;
    }

    /// <summary>The id of the site's settings node; null when it has none yet.</summary>
    public Guid? NodeOf(Guid site) => now.BySite.TryGetValue(site, out var settings) ? settings.Id : null;

    /// <summary>Whether the part is on for the site: in code (<see cref="Options"/>), for the site, and the part's own switch.</summary>
    public bool IsOn(Guid site, SiteMetaPart part) => IsOn(For(site), part);

    public bool IsOn(ISiteMeta settings, SiteMetaPart part) => Options.Allows(part) && settings.Enabled && part switch {
        SiteMetaPart.RobotsTxt => settings.RobotsTxt,
        SiteMetaPart.Sitemap => settings.Sitemap,
        SiteMetaPart.RobotsHeader => settings.RobotsHeader,
        SiteMetaPart.HeadTags => settings.AddHeadTags,
        SiteMetaPart.Icons => settings.Icons,
        SiteMetaPart.LlmsTxt => settings.LlmsTxt,
        SiteMetaPart.MarkdownPages => settings.MarkdownPages,
        SiteMetaPart.CustomHtml => !string.IsNullOrWhiteSpace(settings.HeadHtml) || !string.IsNullOrWhiteSpace(settings.BodyStartHtml) || !string.IsNullOrWhiteSpace(settings.BodyEndHtml),
        SiteMetaPart.SecurityTxt => !string.IsNullOrWhiteSpace(settings.SecurityTxt),
        SiteMetaPart.IndexNow => settings.IndexNow,
        _ => false,
    };

    /// <summary>The settings node of the site, made when it has none; as the master admin.</summary>
    public ISiteMeta Ensure(Guid site) {
        if (now.BySite.TryGetValue(site, out var found)) return found;
        lock (_refreshing) {
            Refresh(); // another request may have made it meanwhile
            if (_now!.BySite.TryGetValue(site, out found)) return found;
            var db = Store;
            var made = db.Create<ISiteMeta>();
            made.Name = "Meta";
            made.Site = site;
            db.Insert(made);
            Refresh();
            return For(site);
        }
    }
}

/// <summary>Whether a request's site is indexed, and why.</summary>
/// <param name="Site">The site the request's host is of; Guid.Empty for none.</param>
/// <param name="Settings">The site's settings.</param>
/// <param name="On">Whether Meta is on for the site at all.</param>
public sealed record IndexVerdict(Guid Site, ISiteMeta Settings, bool On, bool Indexed, string Reason);

/// <summary>
/// The one rule for whether a site is indexed: only in the Production environment, with the site's
/// <see cref="ISiteMeta.AllowIndexing"/> on, for a request that previews nothing, at the site's primary domain (a site
/// with no domain: at any host). <see cref="SiteMetaOptions.Indexable"/> has the last word. A site that is not
/// indexed says noindex in its headers, its pages' heads and its robots.txt.
/// </summary>
public static class SiteIndexing {
    static readonly object key = new();

    /// <summary>The request's verdict, worked out once a request; null when the database is not open or Meta is not kept.</summary>
    public static IndexVerdict? Of(HttpContext http) {
        if (http.Items.TryGetValue(key, out var known)) return known as IndexVerdict;
        var verdict = work(http);
        http.Items[key] = verdict;
        return verdict;
    }

    static IndexVerdict? work(HttpContext http) {
        var relatude = http.RequestServices.GetService<IRelatudeDB>();
        if (relatude is not { IsOpen: true }) return null;
        var db = relatude.AdminDB;
        if (SiteMeta.Of(db) is not { } meta) return null;
        var roots = SiteRoots.Of(db);
        var host = http.Request.Host.Value ?? "";
        var site = roots.Supported ? roots.RootOf(host.ToLowerInvariant()) : Guid.Empty;
        var settings = meta.For(site);
        if (!meta.Options.Enabled || !settings.Enabled) return new(site, settings, false, true, "Meta is turned off.");
        var verdict = rule(http, roots, site, settings);
        if (meta.Options.Indexable is { } decide) {
            var indexed = decide(http, verdict);
            if (indexed != verdict.Indexed) verdict = verdict with { Indexed = indexed, Reason = indexed ? "Indexed, as the site's code says." : "Not indexed, as the site's code says." };
        }
        return verdict;
    }

    static IndexVerdict rule(HttpContext http, SiteRoots roots, Guid site, ISiteMeta settings) {
        IndexVerdict no(string why) => new(site, settings, true, false, why);
        var environment = http.RequestServices.GetService<IHostEnvironment>();
        if (environment != null && !environment.IsProduction()) return no($"The site runs in the {environment.EnvironmentName} environment, not Production.");
        if (!settings.AllowIndexing) return no("Indexing is turned off in the site's settings.");
        if (roots.Supported && site == Guid.Empty && roots.All.Count > 0) return no($"\"{http.Request.Host.Value}\" is no site's domain, and there is no default site.");
        if (http.RequestServices.GetService<RelatudeRequest>() is { } current && (current.PreviewVersions != null || current.PreviewTime != null)) return no("The request is a preview.");
        if (roots.Supported && site != Guid.Empty && roots.HostOf(site) is { Length: > 0 } primary && !SameHost(primary, http.Request.Host.Value)) {
            return no($"\"{http.Request.Host.Value}\" is not the site's primary domain, {primary}.");
        }
        return new(site, settings, true, true, "Indexed.");
    }

    /// <summary>Whether a domain's host (with a port or not) is the request's host.</summary>
    public static bool SameHost(string domain, string? requestHost) {
        if (string.IsNullOrEmpty(requestHost)) return false;
        if (string.Equals(domain, requestHost, StringComparison.OrdinalIgnoreCase)) return true;
        return !domain.Contains(':') && string.Equals(domain, UrlUtil.WithoutPort(requestHost), StringComparison.OrdinalIgnoreCase);
    }
}

/// <summary>Reads the settings again after a write of a settings node, a site, a domain or the installation, and notes page writes.</summary>
internal sealed class SiteMetaPlugin : INodeTransactionPlugin {
    public NodeStore Database { get; set; } = null!;
    HashSet<Guid>? _settings;
    HashSet<Guid>? _pages;
    HashSet<Guid>? _relations;

    HashSet<Guid> typesOf(params Type[] types) => [.. types.SelectMany(t => Database.Datamodel.NodeTypesByFullName.TryGetValue(t.FullName!, out var type)
        ? type.ThisAndDescendingTypes.Keys : Enumerable.Empty<Guid>())];
    HashSet<Guid> settingsTypes => _settings ??= typesOf(typeof(ISiteMeta), typeof(IDomain), typeof(IInstallation));
    HashSet<Guid> pageTypes => _pages ??= typesOf(typeof(IPage));
    HashSet<Guid> relations => _relations ??= [Database.Mapper.GetRelationId<RSitePrimaryDomain>(), Database.Mapper.GetRelationId<RSiteSecondaryDomains>(), Database.Mapper.GetRelationId<RTree>()];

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

    bool relevantType(Guid type) => settingsTypes.Contains(type) || pageTypes.Contains(type);

    public List<NodeKey> GetRelevantNodeIds(ActionBase action, Dictionary<NodeKey, Guid>? typeInfo) {
        bool relevant(NodeKey key) => typeInfo != null && typeInfo.TryGetValue(key, out var t) && relevantType(t);
        switch (action) {
            case NodeAction n:
                var nodeType = n.Node is NodeDataOnlyId ? (typeInfo != null && typeInfo.TryGetValue(n.Node.IdKey, out var known) ? known : Guid.Empty) : n.Node.NodeType;
                return relevantType(nodeType) ? [n.Node.IdKey] : [];
            case NodePropertyAction p: {
                var keys = p.NodeGuids?.Select(g => new NodeKey(g)) ?? p.NodeIds?.Select(i => new NodeKey(i)) ?? [];
                return keys.FirstOrDefault(relevant) is var first && relevant(first) ? [first] : [];
            }
            case NodeRevisionAction r: return relevant(r.NodeIdKey) ? [r.NodeIdKey] : [];
            case RelationAction rel when relations.Contains(rel.RelationId): return [rel.SourceGuid != Guid.Empty ? new NodeKey(rel.SourceGuid) : new NodeKey(rel.Source)];
            default: return [];
        }
    }

    public bool IsTypeRelevantForUploadAction(Guid typeId) => settingsTypes.Contains(typeId);
    // before the store's lock: a page's address, to tell after the write whether it changed
    public void OnBefore(NodeKey id, ActionBase action, Transaction transaction) {
        if (action is not RelationAction) Sitemaps.Of(Database)?.Before(id);
    }

    // after the commit, outside the store's lock
    public void OnAfter(NodeKey id, ActionBase action, ResultingOperation resultingOperation) {
        if (SiteMeta.Of(Database) is not { } meta) return;
        try {
            var type = id.HasGuid ? Database.Datastore.GetNodeType(id.Guid) : Database.Datastore.GetNodeType(id.Int);
            if (settingsTypes.Contains(type) || action is RelationAction { RelationId: var r } && r != Database.Mapper.GetRelationId<RTree>()) meta.Refresh();
            if (pageTypes.Contains(type)) {
                meta.PagesWritten();
                if (action is not RelationAction) IndexNow.Written(Database, id.HasGuid ? id.Guid : Database.Datastore.GetGuid(id.Int));
                if (Database.Datamodel.NodeTypesByFullName.TryGetValue(typeof(ISite).FullName!, out var site) && site.ThisAndDescendingTypes.ContainsKey(type)) meta.Refresh();
            }
            Sitemaps.Of(Database)?.Written(id, action);
        } catch {
            meta.PagesWritten(); // a node deleted in the same transaction has no type to read
            Sitemaps.Of(Database)?.Written(id, action);
        }
    }

    public void OnAfterError(NodeKey id, ActionBase action, Exception error) { }
    public void OnAfterFileUpload(FileValue fileValue, object node) {
        if (node is ISiteMeta) SiteMeta.Of(Database)?.Refresh();
    }
}

/// <summary>Keeps the Meta of every store with <see cref="ISiteMeta"/> (<see cref="SiteMeta.Track"/>).</summary>
internal sealed class SiteMetaInitializer(SiteMetaOptions options) : IStoreInitializer {
    public void Initialize(NodeStore store) => SiteMeta.Track(store, options);
}
