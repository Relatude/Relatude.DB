using System.Collections.Concurrent;
using System.Net.Http.Json;
using Relatude.DB.Common;
using Relatude.DB.DataStores;
using Relatude.DB.IO;
using Relatude.DB.Nodes;
using Relatude.DB.Web.Models;

namespace Relatude.DB.Web;

/// <summary>
/// Tells IndexNow (api.indexnow.org, which passes it on to Bing, Yandex and the others that take part) of the pages
/// published, changed or taken down on a site with <see cref="ISiteMeta.IndexNow"/> on and indexed: their addresses are
/// gathered as pages are written and sent at most every few minutes, 10,000 at most a post. The key is made from the
/// database's id and served at /{key}.txt. It sends addresses to another company's service, so it is off until asked for.
/// </summary>
public static class IndexNow {
    public static string Endpoint { get; set; } = "https://api.indexnow.org/indexnow";
    public static TimeSpan SendEvery { get; set; } = TimeSpan.FromMinutes(5);
    /// <summary>Stands in for the post in tests: the host and the addresses.</summary>
    public static Func<string, string, IReadOnlyList<string>, Task>? Post { get; set; }

    static readonly ConcurrentDictionary<NodeStore, Pending> pending = new(ReferenceEqualityComparer.Instance);
    static readonly HttpClient http = new() { Timeout = TimeSpan.FromSeconds(20) };

    sealed class Pending {
        public readonly ConcurrentDictionary<(Guid Site, string Path), byte> Paths = new();
        public DateTime LastSent;
        public int Sending;
    }

    static readonly ConcurrentDictionary<IIOProvider, string> keys = new(ReferenceEqualityComparer.Instance);
    static readonly string[] keyPath = ["web", "indexnow-key.txt"];

    /// <summary>The key a database is known to IndexNow by: 32 random hex characters, made once and kept in its storage.</summary>
    public static string? KeyOf(NodeStore db) {
        try {
            var io = db.Datastore.IO;
            return keys.GetOrAdd(io, _ => {
                var kept = io.Exists(keyPath) ? io.ReadAllTextUTF8(keyPath).Trim() : "";
                if (kept.Length == 32) return kept;
                var made = Guid.NewGuid().ToString("N");
                io.WriteAllTextUTF8(keyPath, made);
                return made;
            });
        } catch {
            return null;
        }
    }

    public static bool IsKeyPath(string path) => path.Length == 37 && path.StartsWith('/') && path.EndsWith(".txt", StringComparison.Ordinal);

    /// <summary>A page was written: its addresses go with the next post, on the sites it is in with IndexNow on.</summary>
    internal static void Written(NodeStore db, Guid page) {
        if (SiteMeta.Of(db) is not { } meta || !meta.Options.IndexNow || Sitemaps.Of(db) is not { } sitemaps) return;
        var admin = meta.Store;
        var roots = SiteRoots.Of(admin);
        var site = roots.Supported ? roots.SiteOfNode(admin, page) : Guid.Empty;
        if (!meta.IsOn(site, SiteMetaPart.IndexNow) || !meta.For(site).AllowIndexing) return;
        var waiting = pending.GetOrAdd(db, _ => new Pending());
        string? path = null;
        try { path = admin.GetUrl(page); } catch { }
        if (path == null || path.StartsWith("/assets/", StringComparison.OrdinalIgnoreCase)) return;
        if (Uri.TryCreate(path, UriKind.Absolute, out var absolute)) path = absolute.PathAndQuery;
        waiting.Paths[(site, path)] = 0;
        _ = sendIfDueAsync(db, waiting);
    }

    static async Task sendIfDueAsync(NodeStore db, Pending waiting) {
        if (DateTime.UtcNow - waiting.LastSent < SendEvery || Interlocked.Exchange(ref waiting.Sending, 1) == 1) return;
        try {
            await Task.Delay(TimeSpan.FromSeconds(5));
            waiting.LastSent = DateTime.UtcNow;
            var taken = waiting.Paths.Keys.ToList();
            foreach (var k in taken) waiting.Paths.TryRemove(k, out _);
            var roots = SiteRoots.Of(SiteMeta.Of(db)!.Store);
            foreach (var bySite in taken.GroupBy(t => t.Site)) {
                var host = roots.HostOf(bySite.Key);
                if (string.IsNullOrEmpty(host)) continue; // no primary domain: no address to give
                foreach (var chunk in bySite.Select(p => "https://" + host + p.Path).Chunk(10_000)) await postAsync(db, host, chunk);
            }
        } catch {
        } finally {
            Volatile.Write(ref waiting.Sending, 0);
        }
    }

    static async Task postAsync(NodeStore db, string host, IReadOnlyList<string> urls) {
        if (KeyOf(db) is not { } key) return;
        if (Post is { } stand) {
            await stand(host, key, urls);
            return;
        }
        var body = new { host, key, keyLocation = "https://" + host + "/" + key + ".txt", urlList = urls };
        using var answer = await http.PostAsJsonAsync(Endpoint, body);
    }
}
