using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Security;
using System.Text;
using System.Text.Json;
using Relatude.DB.Common;
using Relatude.DB.Datamodels;
using Relatude.DB.DataStores;
using Relatude.DB.IO;
using Relatude.DB.Nodes;
using Relatude.DB.Query;
using Relatude.DB.Transactions;
using Relatude.DB.Web.Models;

namespace Relatude.DB.Web;

/// <summary>
/// The sitemaps of a store's sites, kept up a file at a time. A page's file is its internal id divided by
/// <see cref="FileSize"/>, so a page never changes file and new pages land in the last. Files are kept in the database's
/// storage (web/sitemap/{site}/{n}.xml) with a manifest saying, per file, how many pages it lists, its newest change, a
/// fingerprint of its ids, when it was written and whether it is stale. A write of a page marks its file stale, and a
/// page whose address changed marks the files of every page below it; a loop writes one stale file again every few
/// seconds, never one written in the last minute. A sweep every few minutes, of ids alone, marks the files whose
/// pages came or went by a release or an expiry, which no write tells of. Nothing is kept, and nothing runs, for a
/// store whose sitemap has never been asked for. Files hold paths: the request's origin is put before them as they are served.
/// </summary>
public sealed class Sitemaps {
    static readonly ConditionalWeakTable<Datamodel, Sitemaps> byModel = new();

    /// <summary>How many internal ids a file covers.</summary>
    public const int FileSize = 10_000;
    /// <summary>The most URLs a file may hold, as the sitemap protocol says.</summary>
    public const int MaxUrls = 50_000;
    public static TimeSpan LoopEvery { get; set; } = TimeSpan.FromSeconds(10);
    public static TimeSpan RewriteAfter { get; set; } = TimeSpan.FromMinutes(1);
    public static TimeSpan SweepEvery { get; set; } = TimeSpan.FromMinutes(5);

    readonly NodeStore _root;
    readonly Lock _lock = new();
    readonly ConcurrentDictionary<int, byte> _branches = new(); // pages whose address changed: the files below them are marked by the loop
    readonly ConcurrentDictionary<NodeKey, string?> _before = new(); // a page's address before a write, by the plugin
    readonly ConcurrentDictionary<int, byte> _marked = new(); // files a write made stale: taken in by the loop, so a writer never waits for it
    Dictionary<Guid, Manifest>? _manifests; // by site, read when first asked for
    bool _started;
    DateTime _lastSweep;
    Task? _loop;

    Sitemaps(NodeStore root) => _root = root;

    public static Sitemaps? Of(NodeStore db) => byModel.TryGetValue(db.Datastore.Datamodel, out var found) ? found : null;

    internal static Sitemaps? Track(NodeStore db) {
        var dm = db.Datastore.Datamodel;
        if (!dm.NodeTypesByFullName.ContainsKey(typeof(IPage).FullName!)) return null;
        var sitemaps = new Sitemaps(db);
        byModel.AddOrUpdate(dm, sitemaps);
        return sitemaps;
    }

    sealed class FileState {
        public int Count { get; set; }
        public DateTime Newest { get; set; }
        public long Fingerprint { get; set; }
        public DateTime Written { get; set; }
        public bool Stale { get; set; }
        public bool Made { get; set; }
    }

    sealed class Manifest {
        public int Version { get; set; } = 1;
        public int FileSize { get; set; } = Sitemaps.FileSize;
        public SortedDictionary<int, FileState> Files { get; set; } = [];
    }

    IIOProvider io => _root.Datastore.IO;
    static string[] manifestPath(Guid site) => ["web", "sitemap", site.ToString("N"), "manifest.json"];
    static string[] filePath(Guid site, int n) => ["web", "sitemap", site.ToString("N"), n + ".xml"];

    /// <summary>The anonymous visitor of a culture: what the sitemap lists is what anybody reads.</summary>
    NodeStore reader(string? culture = null) => _root.Context.Culture(culture).User(Guid.Empty).CultureFallbacks(culture == null).Create();

    bool isOpen => _root.Datastore.State == DataStoreState.Open;

    /// <summary>Whether the sitemap has been asked for since the store opened, and is kept up.</summary>
    public bool Started => _started;

    Manifest manifestOf(Guid site) {
        _manifests ??= [];
        if (_manifests.TryGetValue(site, out var found)) return found;
        Manifest? read = null;
        try {
            if (io.Exists(manifestPath(site))) read = JsonSerializer.Deserialize<Manifest>(io.ReadAllTextUTF8(manifestPath(site)));
        } catch { }
        if (read == null || read.FileSize != FileSize) read = new Manifest();
        return _manifests[site] = read;
    }

    void save(Guid site, Manifest manifest) {
        try {
            io.WriteAllTextUTF8(manifestPath(site), JsonSerializer.Serialize(manifest));
        } catch { }
    }

    /// <summary>
    /// The index of the site's sitemap files, with the origin ("https://www.example.com") put before their addresses.
    /// Starts keeping the sitemap up on its first call.
    /// </summary>
    public string Index(Guid site, string origin) {
        start();
        Manifest manifest;
        lock (_lock) {
            manifest = manifestOf(site);
            if (manifest.Files.Count == 0) {
                sweep(force: true);
                manifest = manifestOf(site);
            }
        }
        var xml = new StringBuilder("<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n<sitemapindex xmlns=\"http://www.sitemaps.org/schemas/sitemap/0.9\">\n");
        foreach (var (n, file) in manifest.Files) {
            if (file.Count == 0) continue;
            xml.Append("  <sitemap><loc>").Append(SecurityElement.Escape(origin + "/sitemap-" + n + ".xml")).Append("</loc>");
            if (file.Newest > DateTime.MinValue) xml.Append("<lastmod>").Append(file.Newest.ToString("yyyy-MM-ddTHH:mm:ssZ")).Append("</lastmod>");
            xml.Append("</sitemap>\n");
        }
        xml.Append("</sitemapindex>\n");
        return xml.ToString();
    }

    /// <summary>The site's sitemap file n, with the origin put before its addresses; null for a file with no pages. Made now when it never was.</summary>
    public string? File(Guid site, int n, string origin) {
        start();
        lock (_lock) {
            var manifest = manifestOf(site);
            if (manifest.Files.Count == 0) sweep(force: true);
            if (!manifest.Files.TryGetValue(n, out var state)) return null;
            if (!state.Made || !io.Exists(filePath(site, n))) write(site, n, manifest);
            else if (_marked.ContainsKey(n) || state.Stale && DateTime.UtcNow - state.Written >= RewriteAfter) {
                takeMarks();
                write(site, n, manifest);
            }
        }
        string text;
        try {
            text = io.ReadAllTextUTF8(filePath(site, n));
        } catch {
            return null;
        }
        if (text.IndexOf("<url>", StringComparison.Ordinal) < 0) return null;
        return text.Replace("<loc>/", "<loc>" + SecurityElement.Escape(origin) + "/").Replace(" href=\"/", " href=\"" + SecurityElement.Escape(origin) + "/");
    }

    /// <summary>Marks every file of every site stale, to be written again a file at a time; the old ones are served meanwhile.</summary>
    public void Rebuild() {
        start();
        lock (_lock) {
            foreach (var site in knownSites()) {
                var manifest = manifestOf(site);
                foreach (var file in manifest.Files.Values) file.Stale = true;
                save(site, manifest);
            }
        }
    }

    /// <summary>How the site's sitemap stands: files, pages listed, files stale, when it was last written.</summary>
    public SitemapState StateOf(Guid site) {
        lock (_lock) {
            var manifest = manifestOf(site);
            var files = manifest.Files.Values.Where(f => f.Count > 0).ToList();
            return new SitemapState(_started, files.Count, files.Sum(f => f.Count), files.Count(f => f.Stale || !f.Made),
                files.Count > 0 ? files.Max(f => f.Written) : null);
        }
    }

    IEnumerable<Guid> knownSites() {
        var roots = SiteRoots.Of(_root.Context.Admin().CultureFallbacks().Create());
        return roots.Supported && roots.All.Count > 0 ? roots.All : [Guid.Empty];
    }

    void start() {
        if (_started || !isOpen) return;
        lock (_lock) {
            if (_started) return;
            _started = true;
            _loop = Task.Run(loopAsync);
        }
    }

    async Task loopAsync() {
        while (isOpen) {
            try {
                await Task.Delay(LoopEvery);
                if (!isOpen) break;
                Step(DateTime.UtcNow);
            } catch { }
        }
    }

    /// <summary>One round of the loop, at a time of the caller's: the branches marked, a sweep when one is due, and the files written that are due.</summary>
    public void Step(DateTime now) {
        if (!_started || !isOpen) return;
        lock (_lock) {
            markBranches();
            takeMarks();
            if (now - _lastSweep >= SweepEvery) sweep(force: false, now);
            foreach (var site in knownSites()) {
                var manifest = manifestOf(site);
                // never made: one after the other; stale: one a round, not within a minute of the last time it was
                foreach (var (n, file) in manifest.Files) if (!file.Made && file.Count > 0) write(site, n, manifest, now);
                var due = manifest.Files.Where(f => f.Value.Stale && now - f.Value.Written >= RewriteAfter).Select(f => f.Key).FirstOrDefault(-1);
                if (due >= 0) write(site, due, manifest, now);
            }
        }
    }

    /// <summary>Every page's internal id, as the anonymous visitor reads it in any culture, by file.</summary>
    Dictionary<int, (int Count, long Fingerprint)> idsByFile() {
        var db = reader();
        var guids = db.Query<IPage>().SelectId().Execute(); // hidden pages are left out as a file is made: a property added later has no value to query on older nodes
        var byFile = new Dictionary<int, (int Count, long Fingerprint)>();
        foreach (var guid in guids) {
            int id;
            try { id = _root.Datastore.GetId(guid); } catch { continue; }
            var n = id / FileSize;
            byFile.TryGetValue(n, out var f);
            byFile[n] = (f.Count + 1, f.Fingerprint ^ mix(id));
        }
        return byFile;
    }

    static long mix(int id) {
        var x = (ulong)id * 0x9E3779B97F4A7C15UL;
        x ^= x >> 31;
        return (long)(x * 0xBF58476D1CE4E5B9UL);
    }

    void sweep(bool force, DateTime? now = null) {
        _lastSweep = now ?? DateTime.UtcNow;
        var byFile = idsByFile();
        foreach (var site in knownSites()) {
            var manifest = manifestOf(site);
            var changed = false;
            foreach (var (n, (count, fingerprint)) in byFile) {
                if (!manifest.Files.TryGetValue(n, out var file)) {
                    manifest.Files[n] = new FileState { Count = count, Fingerprint = fingerprint, Stale = true };
                    changed = true;
                } else if (file.Fingerprint != fingerprint) {
                    file.Stale = true;
                    file.Fingerprint = fingerprint;
                    changed = true;
                }
            }
            foreach (var (n, file) in manifest.Files) {
                if (!byFile.ContainsKey(n) && file.Count > 0) {
                    file.Stale = true;
                    file.Fingerprint = 0;
                    changed = true;
                }
            }
            if (changed || force) save(site, manifest);
        }
    }

    void write(Guid site, int n, Manifest manifest, DateTime? now = null) {
        var made = make(site, n);
        try {
            io.WriteAllTextUTF8(filePath(site, n), made.Xml);
        } catch {
            return;
        }
        var file = manifest.Files.TryGetValue(n, out var f) ? f : manifest.Files[n] = new FileState();
        file.Count = made.Count;
        file.Newest = made.Newest;
        file.Written = now ?? DateTime.UtcNow;
        file.Stale = false;
        file.Made = true;
        save(site, manifest);
    }

    sealed record Made(string Xml, int Count, DateTime Newest);

    /// <summary>The XML of the site's file n: each page it covers that the anonymous visitor reads and is not hidden, a URL a language.</summary>
    Made make(Guid site, int n) {
        var admin = _root.Context.Admin().CultureFallbacks().Create();
        var roots = SiteRoots.Of(admin);
        var start = n * FileSize;
        var guids = reader().Query<IPage>().Where(Enumerable.Range(start, FileSize)).SelectId().Execute();
        var xml = new StringBuilder("<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n<urlset xmlns=\"http://www.sitemaps.org/schemas/sitemap/0.9\" xmlns:xhtml=\"http://www.w3.org/1999/xhtml\">\n");
        var count = 0;
        var newest = DateTime.MinValue;
        foreach (var guid in guids) {
            if (count >= MaxUrls) break;
            if (roots.Supported && site != Guid.Empty && roots.SiteOfNode(admin, guid) != site) continue;
            var versions = VersionsOf(guid);
            if (versions.Count == 0) continue;
            foreach (var v in versions) {
                xml.Append("  <url><loc>").Append(SecurityElement.Escape(v.Url)).Append("</loc>");
                if (v.Changed > DateTime.MinValue) xml.Append("<lastmod>").Append(v.Changed.ToString("yyyy-MM-ddTHH:mm:ssZ")).Append("</lastmod>");
                if (versions.Count > 1) {
                    foreach (var other in versions) {
                        xml.Append("<xhtml:link rel=\"alternate\" hreflang=\"").Append(SecurityElement.Escape(other.Culture ?? "x-default"))
                            .Append("\" href=\"").Append(SecurityElement.Escape(other.Url)).Append("\"/>");
                    }
                }
                xml.Append("</url>\n");
                count++;
                if (v.Changed > newest) newest = v.Changed;
            }
        }
        xml.Append("</urlset>\n");
        return new(xml.ToString(), count, newest);
    }

    /// <summary>A page's version as the sitemap lists it: its language (null for none), its path and when it changed.</summary>
    public sealed record PageVersion(string? Culture, string Url, DateTime Changed);

    /// <summary>The page's versions the anonymous visitor reads, a language each, that are not hidden and have an address.</summary>
    public List<PageVersion> VersionsOf(Guid page) {
        var found = new List<PageVersion>();
        NodeDataRevision[] revisions;
        try { revisions = _root.Datastore.GetRevisions(page); } catch { return found; }
        var cultures = revisions.Where(r => r.RevisionType == RevisionType.Published).Select(r => r.CultureId).Distinct().ToList();
        if (cultures.Count == 0) cultures.Add(Guid.Empty);
        foreach (var cultureId in cultures) {
            var code = cultureId == Guid.Empty ? null : CultureCodeOf(_root, cultureId);
            if (cultureId != Guid.Empty && code == null) continue;
            var db = reader(code);
            if (!db.TryGet<IPage>(page, out var node) || node.HideFromSearch) continue;
            string url;
            try { url = db.GetUrl(node); } catch { continue; }
            if (string.IsNullOrEmpty(url) || url.StartsWith("/assets/", StringComparison.OrdinalIgnoreCase)) continue;
            if (Uri.TryCreate(url, UriKind.Absolute, out var absolute) && absolute.Scheme is "http" or "https") url = absolute.PathAndQuery;
            found.Add(new(code, url, PageHead.TimesOf(db, page)?.Changed ?? DateTime.MinValue));
        }
        return found;
    }

    /// <summary>The code of a culture node, such as "nb-NO"; null for none.</summary>
    public static string? CultureCodeOf(NodeStore db, Guid cultureId) =>
        db.Datastore.TryGet(cultureId, out var c, QueryContext.MasterAdmin)
        && c.TryGetValue(NodeConstants.NativeCulturePropertyCultureCode, out var v) && v is string s && s != "" ? s : null;

    // the plugin's part

    internal void Before(NodeKey id) {
        if (!_started) return;
        _before[id] = addressOf(id);
    }

    string? addressOf(NodeKey id) {
        try {
            var guid = id.HasGuid ? id.Guid : _root.Datastore.GetGuid(id.Int);
            return _root.Context.Admin().CultureFallbacks().Create().GetUrl(guid);
        } catch {
            return null;
        }
    }

    /// <summary>A page was written: its file is stale, and when its address changed, or it moved, the files of the pages below it.</summary>
    internal void Written(NodeKey id, ActionBase action) {
        if (!_started) return;
        int intId;
        try { intId = id.HasInt ? id.Int : _root.Datastore.GetId(id.Guid); } catch { return; }
        var moved = action is RelationAction rel && rel.RelationId == _root.Mapper.GetRelationId<RTree>();
        if (moved && action is RelationAction r) {
            var child = r.TargetGuid != Guid.Empty ? r.TargetGuid : Guid.Empty;
            try { if (child == Guid.Empty && r.Target != 0) child = _root.Datastore.GetGuid(r.Target); } catch { }
            if (child != Guid.Empty) try { intId = _root.Datastore.GetId(child); } catch { }
        }
        if (!moved && _before.TryRemove(id, out var before) && before != addressOf(id)) moved = true;
        _marked[intId / FileSize] = 0;
        if (moved) _branches[intId] = 0;
    }

    // under the lock
    void takeMarks() {
        if (_marked.IsEmpty) return;
        var files = new List<int>();
        foreach (var n in _marked.Keys) if (_marked.TryRemove(n, out _)) files.Add(n);
        foreach (var site in knownSites()) {
            var manifest = manifestOf(site);
            var changed = false;
            foreach (var n in files) {
                if (!manifest.Files.TryGetValue(n, out var file)) manifest.Files[n] = file = new FileState { Count = 1 };
                if (file.Stale) continue;
                file.Stale = true;
                changed = true;
            }
            if (changed) save(site, manifest);
        }
    }

    // the files of every page below a page whose address changed, walked by the loop, not the writer
    void markBranches() {
        if (_branches.IsEmpty) return;
        var tree = _root.Mapper.GetRelationId<RTree>();
        var files = new HashSet<int>();
        foreach (var top in _branches.Keys) {
            _branches.TryRemove(top, out _);
            var queue = new Queue<Guid>();
            try { queue.Enqueue(_root.Datastore.GetGuid(top)); } catch { continue; }
            var seen = 0;
            while (queue.Count > 0 && seen++ < 1_000_000) {
                var node = queue.Dequeue();
                foreach (var child in _root.Datastore.GetAllRelatedNodeIdsFromRelationId(tree, node, false)) {
                    try { files.Add(_root.Datastore.GetId(child) / FileSize); } catch { }
                    queue.Enqueue(child);
                }
            }
        }
        foreach (var n in files) _marked[n] = 0;
    }
}

/// <summary>How a site's sitemap stands.</summary>
public sealed record SitemapState(bool Kept, int Files, int Pages, int Stale, DateTime? LastWritten);
