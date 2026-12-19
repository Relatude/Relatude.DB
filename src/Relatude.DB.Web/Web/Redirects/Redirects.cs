using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Relatude.DB.Common;
using Relatude.DB.Datamodels;
using Relatude.DB.Nodes;
using Relatude.DB.Transactions;
using Relatude.DB.Web.Models;

namespace Relatude.DB.Web;

/// <summary>How a site redirects. Set with ConfigureRedirects on the builder AddRelatudeWeb() returns.</summary>
public sealed class RedirectOptions {
    /// <summary>Whether a request whose address is no page's is looked up among the redirects.</summary>
    public bool Enabled { get; set; } = true;
    /// <summary>Whether a redirect is made when a published page's address changes: renamed, moved, or published at another address.</summary>
    public bool Capture { get; set; } = true;
    /// <summary>
    /// Asked for a store besides <see cref="Capture"/>, as each page is written: false makes no redirect. For an editing
    /// system whose own settings say, per database.
    /// </summary>
    public Func<NodeStore, bool>? CaptureWhen { get; set; }
    /// <summary>
    /// Whether an address the store makes from a page's name steps past one a redirect is at ("news-2"), so the
    /// redirect stays in use. An address given by hand is kept as given.
    /// </summary>
    public bool AutoAddressesAvoid { get; set; } = true;
    /// <summary>How many redirects may follow each other before it counts as a loop.</summary>
    public int MaxHops { get; set; } = 8;
}

/// <summary>The address a redirect is looked for: as a request gave it.</summary>
public sealed record RedirectRequest(string Scheme, string Host, string Path, string? Query) {
    public static RedirectRequest Of(HttpRequest request) =>
        new(request.Scheme, request.Host.Value ?? "", request.PathBase.Add(request.Path).Value ?? "/", request.QueryString.Value);

    /// <summary>Of an address as written, a path or a whole address; one with no host is asked at <paramref name="host"/>.</summary>
    public static RedirectRequest Of(string address, string? host = null, string scheme = "https") {
        var a = address.Trim();
        var at = a.IndexOf("://", StringComparison.Ordinal);
        if (at >= 0) {
            scheme = a[..at];
            var end = a.IndexOfAny(['/', '?', '#'], at + 3);
            if (end < 0) end = a.Length;
            host = a[(at + 3)..end];
            a = a[end..];
        }
        var hash = a.IndexOf('#');
        if (hash >= 0) a = a[..hash];
        var mark = a.IndexOf('?');
        var path = mark < 0 ? a : a[..mark];
        if (!path.StartsWith('/')) path = "/" + path;
        return new(scheme, host ?? "", path, mark < 0 ? null : a[mark..]);
    }
}

/// <summary>A redirect as it is matched: what its node said when it was read.</summary>
public sealed record RedirectEntry(Guid Id, string From, string Key, RedirectMatch Match, Guid Site, Guid ToNode, string? ToCulture, string? ToUrl,
    int Status, bool IncludeBelow, bool KeepQuery, bool Forced, bool Disabled, RedirectOrigin Origin, int Priority) {
    public static RedirectEntry Of(IRedirect r) => new(r.Id, r.Name ?? "", r.Key ?? "", r.Match, r.Site, r.ToNode,
        string.IsNullOrWhiteSpace(r.ToCulture) ? null : r.ToCulture.Trim(), string.IsNullOrWhiteSpace(r.ToUrl) ? null : r.ToUrl.Trim(),
        (int)r.Status == 0 ? 301 : (int)r.Status, r.IncludeBelow, r.KeepQuery, r.Forced, r.Disabled, r.Origin, r.Priority);
}

/// <summary>One step of how an address was resolved, for whoever tests a redirect.</summary>
/// <param name="Kind">exact, below, pattern or source for a redirect that matched; page, external, address, gone, dead or loop for where it ended.</param>
public sealed record RedirectStep(string Kind, string Address, Guid Rule, string? RuleName, string? Target, string? Note);

/// <summary>
/// What the redirects say of an address. It <see cref="Acts"/> when there is somewhere to send the request, or it is
/// gone for good; else <see cref="Problem"/> says why a redirect that matched leads nowhere.
/// </summary>
public sealed class RedirectAnswer {
    /// <summary>The address to go to.</summary>
    public string? Url { get; init; }
    /// <summary>301, 302, 307, 308 or 410.</summary>
    public int Status { get; init; }
    /// <summary>The redirect that matched the request's address.</summary>
    public RedirectEntry? Rule { get; init; }
    /// <summary>The name of the source that matched, when a redirect source did (<see cref="IRedirectSource"/>).</summary>
    public string? Source { get; init; }
    public bool Forced { get; init; }
    public bool Loop { get; init; }
    public string? Problem { get; init; }
    public IReadOnlyList<RedirectStep> Steps { get; init; } = [];
    public bool Acts => Status == 410 || !string.IsNullOrEmpty(Url);
}

/// <summary>What a redirect source is asked: the address as compared, and as it came.</summary>
public sealed record RedirectLookup(string Scheme, string Host, Guid Site, string Path, string? Query, string? RawQuery);

/// <summary>What a redirect source answers: a node, an address, or gone.</summary>
public sealed record RedirectSourceAnswer {
    public Guid Node { get; init; }
    public string? Culture { get; init; }
    public string? Url { get; init; }
    public int Status { get; init; } = 301;
    public bool Gone { get; init; }
    /// <summary>What matched, said to whoever tests an address.</summary>
    public string? Name { get; init; }
}

/// <summary>
/// Redirects found by code, asked after the stored ones for an address that matched none: every one registered as a
/// service, in order. An editing system's script rules are one. It must be quick, and an exception counts as no answer.
/// </summary>
public interface IRedirectSource {
    string Name { get; }
    RedirectSourceAnswer? Find(NodeStore db, RedirectLookup lookup);
}

/// <summary>A node's page address in a language it is published in.</summary>
public sealed record PageUrl(Guid CultureId, string Url);

/// <summary>
/// The redirects of a store (<see cref="IRedirect"/>): looked up by address, followed to where they end and kept as
/// pages move. An address is looked up by its key through the store's index, behind a filter in memory that says at
/// once when an address has no redirect, so an address that is nobody's costs no read. Patterns and forced redirects
/// are few and kept in memory. Redirects that follow each other are followed here, and the request is sent straight
/// to where they end; a loop ends nowhere and is said in the answer.
/// </summary>
public sealed class Redirects {
    static readonly ConditionalWeakTable<Datamodel, Redirects> byModel = new();
    static readonly QueryContext anyVersion = QueryContext.MasterAdmin.Unpublished().CultureFallbacks();
    const int maxCached = 20_000;
    const int buildInTurnUpTo = 20_000;

    readonly RedirectOptions _options;
    readonly Lock _filtering = new();
    readonly ConcurrentDictionary<string, RedirectEntry[]> _cache = new(StringComparer.Ordinal);
    NodeStore _root;
    NodeStore? _admin;
    SiteRoots? _ownRoots;
    long _generation;
    volatile RuleSet? _rules;
    volatile KeyFilter? _filter;
    bool _building;
    List<string>? _during; // keys written while the filter is made

    Redirects(NodeStore root, RedirectOptions options) {
        _root = root;
        _options = options;
    }

    public RedirectOptions Options => _options;

    /// <summary>The store's redirects; null for a datamodel without them, or a store they are not kept for.</summary>
    public static Redirects? Of(NodeStore db) => byModel.TryGetValue(db.Datastore.Datamodel, out var found) ? found : null;

    /// <summary>
    /// Keeps the redirects of a store: call it before the store opens, as AddRendering() does for the server's stores.
    /// Null for a datamodel without <see cref="IRedirect"/>.
    /// </summary>
    public static Redirects? Track(NodeStore db, RedirectOptions? options = null) {
        var dm = db.Datastore.Datamodel;
        if (!dm.NodeTypesByFullName.ContainsKey(typeof(IRedirect).FullName!)) return null;
        var redirects = new Redirects(db, options ?? new());
        byModel.AddOrUpdate(dm, redirects);
        db.RegisterTransactionPlugin(new RedirectKeyPlugin());
        if (dm.NodeTypesByFullName.ContainsKey(typeof(IPage).FullName!)) db.RegisterTransactionPlugin(new RedirectCapturePlugin());
        return redirects;
    }

    bool isOpen => _root.Datastore.State == DataStoreState.Open;
    NodeStore admin => _admin ??= _root.Context.Admin().CultureFallbacks().Create();
    SiteRoots roots => SiteRoots.Registered(_root) ?? (_ownRoots ??= SiteRoots.Of(admin));

    /// <summary>The store the redirects are read and written with: as the master admin.</summary>
    public NodeStore Store => admin;

    // lookup ////////////////////////////////////////////////////////////////////////////////////

    /// <summary>The redirects in force at a key, the one that counts first. Disabled ones are left out.</summary>
    public RedirectEntry[] At(string key) {
        if (_cache.TryGetValue(key, out var hit)) return hit;
        ensureFilter();
        if (_filter is { } filter && !filter.MightContain(key)) return [];
        var generation = Volatile.Read(ref _generation);
        RedirectEntry[] found = [.. admin.Query<IRedirect>().Where(r => r.Key == key).Execute()
            .Select(RedirectEntry.Of).Where(e => !e.Disabled).OrderByDescending(e => e.Priority).ThenBy(e => e.Origin)];
        if (_cache.Count > maxCached) _cache.Clear();
        if (generation == Volatile.Read(ref _generation)) _cache[key] = found;
        return found;
    }

    /// <summary>False when no redirect has the key, said without a read; true when one may.</summary>
    bool mayHave(string key) {
        ensureFilter();
        return _filter is not { } filter || filter.MightContain(key);
    }

    /// <summary>Every redirect node at a key, disabled or not.</summary>
    public IRedirect[] NodesAt(string key) => [.. admin.Query<IRedirect>().Where(r => r.Key == key).Execute()];

    /// <summary>Whether any redirect is forced, which a request then looks for before it looks for a page.</summary>
    public bool HasForced => isOpen && rules.HasForced;

    /// <summary>The patterns in force, in the order they are tried.</summary>
    public IReadOnlyList<RedirectEntry> Patterns => [.. rules.Patterns.Select(p => p.Entry)];

    /// <summary>Why a pattern is not in force (a regular expression that is none); null when it is.</summary>
    public string? ProblemOf(Guid rule) => rules.Problems.GetValueOrDefault(rule);

    sealed record RuleSet(Compiled[] Patterns, Dictionary<string, RedirectEntry> Forced, Dictionary<Guid, string> Problems) {
        public bool HasForced => Forced.Count > 0 || Patterns.Any(p => p.Entry.Forced);
    }

    sealed record Compiled(RedirectEntry Entry, Regex Regex, bool WithQuery, string Start) {
        public bool TryMatch(string path, string? query, out Match match) {
            match = System.Text.RegularExpressions.Match.Empty;
            if (Start.Length > 1 && !path.StartsWith(Start, StringComparison.Ordinal)) return false;
            var subject = Entry.Match == RedirectMatch.Regex ? (query == null ? path : path + "?" + query)
                : WithQuery ? path + "?" + (query ?? "") : path;
            try {
                match = Regex.Match(subject);
            } catch (RegexMatchTimeoutException) {
                return false;
            }
            return match.Success;
        }
    }

    RuleSet rules {
        get {
            if (_rules is { } made) return made;
            var generation = Volatile.Read(ref _generation);
            var pattern = RedirectKeys.Pattern;
            var problems = new Dictionary<Guid, string>();
            var patterns = new List<Compiled>();
            foreach (var entry in admin.Query<IRedirect>().Where(r => r.Key == pattern).Execute().Select(RedirectEntry.Of)) {
                if (entry.Match == RedirectMatch.Wildcard) {
                    var regex = RedirectKeys.Wildcard(entry.From, out var withQuery);
                    if (!entry.Disabled) patterns.Add(new(entry, regex, withQuery, RedirectKeys.LiteralStart(entry.From)));
                } else if (entry.Match == RedirectMatch.Regex) {
                    if (RedirectKeys.Expression(entry.From, out var problem) is { } regex) {
                        if (!entry.Disabled) patterns.Add(new(entry, regex, true, ""));
                    } else problems[entry.Id] = problem ?? "Not a regular expression";
                }
            }
            var forced = new Dictionary<string, RedirectEntry>(StringComparer.Ordinal);
            foreach (var entry in admin.Query<IRedirect>().Where(r => r.Forced == true).Execute().Select(RedirectEntry.Of)) {
                if (entry.Match == RedirectMatch.Exact && !entry.Disabled && entry.Key.Length > 0) forced.TryAdd(entry.Key, entry);
            }
            made = new RuleSet([.. patterns.OrderByDescending(p => p.Entry.Priority).ThenByDescending(p => p.Start.Length)], forced, problems);
            if (generation == Volatile.Read(ref _generation)) _rules = made;
            return made;
        }
    }

    // the filter ////////////////////////////////////////////////////////////////////////////////

    /// <summary>Keys that may have a redirect: a Bloom filter, so a key it lacks has none, and one it has is looked up.</summary>
    sealed class KeyFilter {
        readonly ulong[] _bits;
        readonly uint _mask;
        public readonly int Capacity;
        public int Count;
        public KeyFilter(int capacity) {
            Capacity = Math.Max(capacity, 4096);
            var bits = (uint)System.Numerics.BitOperations.RoundUpToPowerOf2((uint)Capacity * 16u);
            _bits = new ulong[bits / 64];
            _mask = bits - 1;
        }
        static (uint, uint) hashes(string key) {
            var second = 2166136261u;
            foreach (var c in key) second = (second ^ c) * 16777619u;
            return ((uint)string.GetHashCode(key, StringComparison.Ordinal), second | 1u);
        }
        public void Add(string key) {
            var (a, b) = hashes(key);
            for (var i = 0u; i < 7; i++) {
                var bit = (a + i * b) & _mask;
                _bits[bit >> 6] |= 1UL << (int)(bit & 63);
            }
            Count++;
        }
        public bool MightContain(string key) {
            var (a, b) = hashes(key);
            for (var i = 0u; i < 7; i++) {
                var bit = (a + i * b) & _mask;
                if ((_bits[bit >> 6] & (1UL << (int)(bit & 63))) == 0) return false;
            }
            return true;
        }
    }

    void ensureFilter() {
        if (_filter != null) return;
        int count;
        lock (_filtering) {
            if (_filter != null || _building) return;
            _building = true;
            _during = [];
        }
        try {
            count = admin.Query<IRedirect>().Count();
        } catch {
            lock (_filtering) _building = false;
            throw;
        }
        if (count <= buildInTurnUpTo) buildFilter(count);
        else Task.Run(() => buildFilter(count)); // lookups go to the index meanwhile
    }

    void buildFilter(int count) {
        try {
            var made = new KeyFilter(count * 2);
            const int pageSize = 5000;
            for (var page = 0; ; page++) {
                var keys = admin.Query<IRedirect>().Page(page, pageSize).Execute().Select(r => r.Key).ToList();
                foreach (var key in keys) if (!string.IsNullOrEmpty(key)) made.Add(key);
                if (keys.Count < pageSize) break;
            }
            lock (_filtering) {
                foreach (var key in _during ?? []) made.Add(key);
                _during = null;
                _building = false;
                _filter = made;
            }
        } catch {
            lock (_filtering) {
                _during = null;
                _building = false;
            }
        }
    }

    /// <summary>A redirect was written: what is kept in memory is read again, and its key may now have a redirect.</summary>
    internal void Changed(string? key) {
        Interlocked.Increment(ref _generation);
        _cache.Clear();
        _rules = null;
        if (string.IsNullOrEmpty(key)) return;
        lock (_filtering) {
            _during?.Add(key);
            if (_filter is not { } filter) return;
            filter.Add(key);
            if (filter.Count > filter.Capacity) _filter = null; // too full to say much: made again at the next lookup
        }
    }

    // resolving /////////////////////////////////////////////////////////////////////////////////

    sealed record Found(RedirectEntry? Entry, string Kind, string? Rest = null, Match? Match = null, bool QueryUsed = false,
        RedirectSourceAnswer? FromSource = null, string? Source = null) {
        public int Status => FromSource is { } s ? (s.Gone ? 410 : s.Status) : Entry!.Status;
        public Guid RuleId => Entry?.Id ?? Guid.Empty;
        public string? RuleName => Entry?.From ?? FromSource?.Name ?? Source;
    }

    /// <summary>
    /// Where a request for the address is sent: the redirect that matches it, followed through any that match where it
    /// goes, to an address that is a page's, another site's, or that the store knows nothing of. Null when no redirect
    /// matches the address at all.
    /// </summary>
    /// <param name="forcedOnly">Looks among the forced redirects alone: what is asked before the address is looked for as a page.</param>
    /// <param name="sources">Redirects found by code, asked last.</param>
    /// <param name="trace">Keeps the steps taken (<see cref="RedirectAnswer.Steps"/>).</param>
    public RedirectAnswer? Resolve(RedirectRequest request, bool forcedOnly = false, IEnumerable<IRedirectSource>? sources = null, bool trace = false) {
        if (!_options.Enabled || !isOpen) return null;
        var host = request.Host.ToLowerInvariant();
        var siteRoots = roots;
        var site = siteRoots.Supported ? siteRoots.RootOf(host) : Guid.Empty;
        string[] scopes = site != Guid.Empty
            ? [RedirectKeys.HostScope(host), RedirectKeys.SiteScope(site), RedirectKeys.AnySite]
            : [RedirectKeys.HostScope(host), RedirectKeys.AnySite];
        var path = RedirectKeys.Path(request.Path);
        var query = RedirectKeys.Query(request.Query);
        var start = query == null ? path : path + "?" + query;
        var visited = new HashSet<string>(StringComparer.Ordinal) { start };
        var steps = trace ? new List<RedirectStep>() : null;
        Found? first = null;
        string? pending = null; // an address a redirect gave that the store knows nothing of: the answer when nothing more matches
        var current = request;
        var sourceList = sources?.ToList();

        RedirectAnswer answer(string? url, string? problem = null, bool loop = false, int? status = null) => new() {
            Url = url, Status = status ?? (url != null ? first!.Status : 0), Rule = first!.Entry, Source = first.Entry == null ? first.RuleName : null,
            Forced = first.Entry?.Forced == true, Loop = loop, Problem = problem, Steps = steps ?? [],
        };

        for (var hop = 0; hop <= _options.MaxHops; hop++) {
            var found = find(scopes, site, path, query, forcedOnly && hop == 0, sourceList, current);
            if (found == null) break;
            first ??= found;
            var address = query == null ? path : path + "?" + query;
            if (found.Status == 410) {
                steps?.Add(new(found.Kind, address, found.RuleId, found.RuleName, null, "Gone"));
                steps?.Add(new("gone", address, Guid.Empty, null, null, null));
                return answer(null, status: 410);
            }
            var (url, isNode, problem) = targetOf(found, current);
            steps?.Add(new(found.Kind, address, found.RuleId, found.RuleName, url, problem));
            if (url == null) {
                steps?.Add(new("dead", address, Guid.Empty, null, null, problem));
                return answer(null, problem);
            }
            if (!isLocal(url, request, siteRoots, out var local)) {
                steps?.Add(new("external", url, Guid.Empty, null, url, null));
                return answer(url);
            }
            var mark = local.IndexOf('?');
            var toPath = RedirectKeys.Path(local);
            var toQuery = mark < 0 ? null : RedirectKeys.Query(local[mark..]);
            var to = toQuery == null ? toPath : toPath + "?" + toQuery;
            if (to == start) {
                steps?.Add(new("loop", to, Guid.Empty, null, null, "It goes back to the address asked for"));
                return answer(null, "It goes back to the address asked for.", loop: true);
            }
            if (isNode || pageAt(url, request)) {
                steps?.Add(new("page", to, Guid.Empty, null, url, null));
                return answer(url);
            }
            if (!visited.Add(to)) {
                steps?.Add(new("loop", to, Guid.Empty, null, null, "The redirects go in a circle"));
                return answer(null, "The redirects go in a circle.", loop: true);
            }
            // nothing the store knows is there: another redirect may know the address, else it is taken on trust,
            // but for an address made by going below another, where nothing is known to be
            pending = found.Kind == "below" ? null : url;
            current = current with { Path = mark < 0 ? local : local[..mark], Query = mark < 0 ? null : local[mark..] };
            path = toPath;
            query = toQuery;
            if (hop == _options.MaxHops) {
                steps?.Add(new("loop", to, Guid.Empty, null, null, "Too many redirects in a row"));
                return answer(null, $"More than {_options.MaxHops} redirects follow each other.", loop: true);
            }
        }
        if (first == null) return null;
        if (pending != null) {
            steps?.Add(new("address", pending, Guid.Empty, null, pending, "Not a page of the store's: taken as it is"));
            return answer(pending);
        }
        steps?.Add(new("dead", path, Guid.Empty, null, null, "Nothing is at the address it goes to"));
        return answer(null, "Nothing is at the address it goes to.");
    }

    Found? find(string[] scopes, Guid site, string path, string? query, bool forcedOnly, List<IRedirectSource>? sources, RedirectRequest current) {
        var set = rules;
        if (forcedOnly) {
            foreach (var scope in scopes) {
                if (query != null && set.Forced.TryGetValue(RedirectKeys.Key(scope, path, query), out var withQuery)) return new(withQuery, "exact");
                if (set.Forced.TryGetValue(RedirectKeys.Key(scope, path), out var plain)) return new(plain, "exact");
            }
            foreach (var p in set.Patterns) {
                if (p.Entry.Forced && fits(p.Entry, site) && p.TryMatch(path, query, out var m)) return new(p.Entry, "pattern", Match: m, QueryUsed: p.WithQuery);
            }
            return null;
        }
        foreach (var scope in scopes) {
            if (query != null && At(RedirectKeys.Key(scope, path, query)) is [var withQuery, ..]) return new(withQuery, "exact", QueryUsed: true);
            if (At(RedirectKeys.Key(scope, path)) is [var plain, ..]) return new(plain, "exact");
        }
        for (var cut = path.LastIndexOf('/'); cut > 0; cut = path.LastIndexOf('/', cut - 1)) {
            var above = path[..cut];
            foreach (var scope in scopes) {
                if (At(RedirectKeys.Key(scope, above)).FirstOrDefault(e => e.IncludeBelow) is { } entry) return new(entry, "below", Rest: path[cut..]);
            }
        }
        foreach (var p in set.Patterns) {
            if (fits(p.Entry, site) && p.TryMatch(path, query, out var m)) return new(p.Entry, "pattern", Match: m, QueryUsed: p.WithQuery);
        }
        if (sources != null) {
            var lookup = new RedirectLookup(current.Scheme, current.Host, site, path, query, current.Query);
            foreach (var source in sources) {
                RedirectSourceAnswer? said;
                try {
                    said = source.Find(admin, lookup);
                } catch {
                    continue;
                }
                if (said != null && (said.Gone || said.Node != Guid.Empty || !string.IsNullOrWhiteSpace(said.Url))) return new(null, "source", FromSource: said, Source: source.Name);
            }
        }
        return null;
    }

    static bool fits(RedirectEntry entry, Guid site) => entry.Site == Guid.Empty || entry.Site == site;

    /// <summary>
    /// Where a redirect that need not be saved would send an address, by itself: one step, nothing followed. Null when
    /// it does not match the address.
    /// </summary>
    public (string? Url, int Status, string? Problem)? Try(RedirectEntry draft, RedirectRequest request) {
        var host = request.Host.ToLowerInvariant();
        var site = SiteOf(host);
        if (!fits(draft, site)) return null;
        var path = RedirectKeys.Path(request.Path);
        var query = RedirectKeys.Query(request.Query);
        Found? found = null;
        if (draft.Match == RedirectMatch.Exact) {
            var at = RedirectKeys.AddressOf(KeyOf(draft.From, draft.Site));
            if (query != null && at == path + "?" + query) found = new(draft, "exact", QueryUsed: true);
            else if (at == path) found = new(draft, "exact");
            else if (draft.IncludeBelow && path.StartsWith(at + "/", StringComparison.Ordinal)) found = new(draft, "below", Rest: path[at.Length..]);
        } else {
            Regex? regex;
            var withQuery = true;
            string? problem = null;
            if (draft.Match == RedirectMatch.Wildcard) regex = RedirectKeys.Wildcard(draft.From, out withQuery);
            else regex = RedirectKeys.Expression(draft.From, out problem);
            if (regex == null) return (null, 0, problem ?? "Not a regular expression.");
            var compiled = new Compiled(draft, regex, withQuery, draft.Match == RedirectMatch.Wildcard ? RedirectKeys.LiteralStart(draft.From) : "");
            if (compiled.TryMatch(path, query, out var match)) found = new(draft, "pattern", Match: match, QueryUsed: withQuery);
        }
        if (found == null) return null;
        if (found.Status == 410) return (null, 410, null);
        var (url, _, why) = targetOf(found, request);
        return (url, found.Status, why);
    }

    /// <summary>Where a redirect that matched goes: the address, whether it is a node's own, and why there is none.</summary>
    (string? Url, bool IsNode, string? Problem) targetOf(Found found, RedirectRequest current) {
        var node = found.FromSource?.Node ?? found.Entry!.ToNode;
        var culture = found.FromSource != null ? found.FromSource.Culture : found.Entry!.ToCulture;
        // a source has seen the query, and answers the address whole
        var keepQuery = found.FromSource == null && found.Entry!.KeepQuery;
        string url;
        var isNode = false;
        if (node != Guid.Empty) {
            var urls = PageUrls(admin, new NodeKey(node));
            if (urls.Count == 0) return (null, false, "The page it goes to has no address now: it is not published, or is deleted.");
            var chosen = urls[0];
            if (!string.IsNullOrEmpty(culture)) {
                foreach (var candidate in urls) {
                    if (string.Equals(CultureCodeOf(admin, candidate.CultureId), culture, StringComparison.OrdinalIgnoreCase)) chosen = candidate;
                }
            }
            url = chosen.Url;
            isNode = found.Rest == null;
            if (found.Rest != null) url = url.TrimEnd('/') + found.Rest;
        } else {
            var to = found.FromSource?.Url ?? found.Entry!.ToUrl;
            if (string.IsNullOrWhiteSpace(to)) return (null, false, "It says nowhere to go.");
            url = to.Trim();
            if (found.Match is { } match) {
                for (var i = Math.Min(match.Groups.Count - 1, 9); i >= 0; i--) url = url.Replace("$" + i, match.Groups[i].Value);
            }
            if (found.Rest != null) {
                var at = url.IndexOf('?');
                url = at < 0 ? url.TrimEnd('/') + found.Rest : url[..at].TrimEnd('/') + found.Rest + url[at..];
            }
        }
        if (keepQuery && !found.QueryUsed && !string.IsNullOrEmpty(current.Query) && current.Query != "?" && !url.Contains('?')) url += current.Query;
        return (url, isNode, null);
    }

    /// <summary>Whether the address is on this site, and then its path and query; an address of another site is sent to as it is.</summary>
    static bool isLocal(string url, RedirectRequest request, SiteRoots siteRoots, out string local) {
        local = url;
        var authority = UrlUtil.GetAuthority(url);
        if (authority == null) {
            if (url.StartsWith("//", StringComparison.Ordinal)) return false;
            if (!url.StartsWith('/')) local = "/" + url;
            return true;
        }
        if (!string.Equals(authority, request.Host, StringComparison.OrdinalIgnoreCase) && !siteRoots.IsOwnHost(UrlUtil.WithoutPort(authority))) return false;
        var path = url.IndexOf('/', url.IndexOf("://", StringComparison.Ordinal) + 3);
        local = path < 0 ? "/" : url[path..];
        var hash = local.IndexOf('#');
        if (hash >= 0) local = local[..hash];
        return true;
    }

    /// <summary>Whether the address is a page's or a file's that readers read, a page in the wastebin not counted.</summary>
    bool pageAt(string url, RedirectRequest request) => keysAt(url, request) != null;

    UrlKeys? keysAt(string url, RedirectRequest request) {
        var absolute = UrlUtil.GetAuthority(url) != null ? url : request.Scheme + "://" + request.Host + (url.StartsWith('/') ? url : "/" + url);
        var data = admin.Datastore;
        if (!data.TryParseUrl(absolute, out var keys, QueryContext.MasterAdmin)
            && !(data.TryParseUrl(absolute, out keys, QueryContext.MasterAdmin.CultureFallbacks(true)) && keys.CultureId == Guid.Empty)) return null;
        var node = keys.Target == UrlTarget.Node ? keys.NodeKey : keys.PropertyPath?.NodePath.NodeKey;
        return node is not { } key || !(data.TryGetNodeMeta(key, out var meta, anyVersion) && meta.Deleted) ? keys : null;
    }

    /// <summary>Whether a page or a file readers read is at the address: a redirect from it is then used only when forced.</summary>
    public bool IsPage(RedirectRequest request) => isOpen && pageAt(request.Path + request.Query, request);

    /// <summary>The page readers find at the address, and the language it is in there; null when it is no page's.</summary>
    public (Guid Node, string? Culture)? PageAt(RedirectRequest request) {
        if (!isOpen || keysAt(request.Path + request.Query, request) is not { Target: UrlTarget.Node } keys) return null;
        var data = admin.Datastore;
        var id = keys.NodeKey.HasGuid ? keys.NodeKey.Guid : data.TryGetGuid(keys.NodeKey.Int, out var guid) ? guid : Guid.Empty;
        return id == Guid.Empty ? null : (id, keys.CultureCode);
    }

    /// <summary>The site a request's host reads; Guid.Empty for none, or a store without sites.</summary>
    public Guid SiteOf(string? host) => roots is { Supported: true } r ? r.RootOf(host?.ToLowerInvariant()) : Guid.Empty;

    /// <summary>The host a site's addresses are written with: its primary domain's; null for a site without one.</summary>
    public string? HostOf(Guid site) => roots.HostOf(site);

    /// <summary>
    /// A request for the address a redirect is at, for whoever checks it: at the host its key names, else its site's,
    /// else <paramref name="host"/>. Null for a pattern, which is at no one address.
    /// </summary>
    public RedirectRequest? RequestOf(RedirectEntry entry, string? host = null, string scheme = "https") {
        if (entry.Match != RedirectMatch.Exact || entry.Key.Length == 0) return null;
        var bar = entry.Key.IndexOf('|');
        var scope = bar < 0 ? "" : entry.Key[..bar];
        var at = scope.StartsWith('@') ? scope[1..]
            : Guid.TryParseExact(scope, "N", out var site) ? HostOf(site) ?? host
            : entry.Site != Guid.Empty ? HostOf(entry.Site) ?? host : host;
        return RedirectRequest.Of(RedirectKeys.AddressOf(entry.Key), at, scheme);
    }

    /// <summary>The key a redirect of the address and site is looked up by.</summary>
    public string KeyOf(string address, Guid site, RedirectMatch match = RedirectMatch.Exact) =>
        RedirectKeys.KeyOf(address, match, site, host => roots.SiteOf(host)?.Site);

    // pages /////////////////////////////////////////////////////////////////////////////////////

    /// <summary>
    /// The addresses readers find a node at: one for each language it is published in, none for a node that is not
    /// published, is in the wastebin or has no page address.
    /// </summary>
    public static List<PageUrl> PageUrls(NodeStore db, NodeKey key) {
        var data = db.Datastore;
        var urls = new List<PageUrl>();
        if (!data.TryGetNodeMeta(key, out var any, anyVersion) || any.Deleted) return urls;
        var cultures = new List<Guid> { Guid.Empty };
        if (any.CultureId != Guid.Empty) cultures.Add(any.CultureId);
        try {
            foreach (var revision in data.GetRevisions(any.Id)) {
                if (revision.RevisionType == RevisionType.Published && !cultures.Contains(revision.CultureId)) cultures.Add(revision.CultureId);
            }
        } catch {
            // no revisions to read
        }
        var manager = SiteRoots.Registered(db)?.Manager;
        foreach (var culture in cultures) {
            var ctx = culture == Guid.Empty ? QueryContext.MasterAdmin : QueryContext.MasterAdmin.Culture(culture);
            if (!data.TryGetNodeMeta(key, out var meta, ctx) || meta.CultureId != culture) continue;
            string url;
            try {
                url = data.GetUrl(new NodeKey(any.Id), false, ctx);
            } catch {
                continue;
            }
            // a node with no page address is given one under the asset root, by its id
            var isAsset = manager != null ? manager.TryGetAssetToken(url) != null
                : UrlUtil.GetPath(url).StartsWith(UrlManagerBase.DefaultAssetUrlRoot, StringComparison.Ordinal);
            if (!isAsset) urls.Add(new(culture, url));
        }
        return urls;
    }

    /// <summary>The code of a culture, such as "nb-NO"; null for none.</summary>
    public static string? CultureCodeOf(NodeStore db, Guid cultureId) {
        if (cultureId == Guid.Empty) return null;
        return db.Datastore.TryGet(cultureId, out var c, QueryContext.MasterAdmin)
            && c.TryGetValue(NodeConstants.NativeCulturePropertyCultureCode, out var v) && v is string s && s != "" ? s : null;
    }

    // keeping them as pages move ////////////////////////////////////////////////////////////////

    [ThreadStatic] static bool writing;
    /// <summary>True on a thread while the redirects themselves write, which makes no redirects.</summary>
    internal static bool Writing => writing;

    string keyOf(string address, Guid site) => KeyOf(address, site);

    /// <summary>
    /// A page left an address for another: a redirect from the old one to the node is made, with the addresses below
    /// it, unless one is there already. Null when none was made.
    /// </summary>
    public Guid? Moved(Guid node, Guid site, Guid culture, string from) {
        var key = keyOf(from, site);
        if (RedirectKeys.AddressOf(key) == "/") return null; // the root is always somebody's
        if (mayHave(key) && NodesAt(key).Length > 0) return null; // said already, to this node or by someone who chose another
        var redirect = admin.Create<IRedirect>();
        redirect.Name = RedirectKeys.AddressOf(key);
        redirect.Key = key;
        redirect.Site = site;
        redirect.ToNode = node;
        redirect.ToCulture = CultureCodeOf(admin, culture) ?? "";
        redirect.Status = RedirectStatus.Permanent;
        redirect.IncludeBelow = true;
        redirect.KeepQuery = true;
        redirect.Origin = RedirectOrigin.Auto;
        write(() => admin.Insert(redirect));
        return redirect.Id;
    }

    /// <summary>
    /// A page is at an address now: the redirects made by the site from it are taken away, and any from it to the
    /// page itself, as a page wins over a redirect and the page is back where it was.
    /// </summary>
    public int Taken(Guid node, Guid site, string url) {
        var key = keyOf(url, site);
        var gone = new List<Guid>();
        if (mayHave(key)) gone.AddRange(NodesAt(key).Where(r => r.Origin == RedirectOrigin.Auto || r.ToNode == node).Select(r => r.Id));
        if (site != Guid.Empty && keyOf(url, Guid.Empty) is var any && mayHave(any)) {
            gone.AddRange(NodesAt(any).Where(r => r.Origin == RedirectOrigin.Auto && r.ToNode == node).Select(r => r.Id));
        }
        if (gone.Count > 0) write(() => admin.Delete(gone));
        return gone.Count;
    }

    // addresses made from names ///////////////////////////////////////////////////////////////////

    /// <summary>
    /// The redirect in force at an address by the address itself, one that does not lead to the node: what a page
    /// there would take the place of. Not a redirect of an address above it, a pattern or a source. Null for none.
    /// </summary>
    public RedirectEntry? HeldAt(string path, Guid site, Guid exceptNode = default) {
        ensureFilter();
        if (_filter is { Count: 0 }) return null;
        var at = RedirectKeys.Path(path);
        if (at == "/") return null;
        var host = site != Guid.Empty ? HostOf(site) : null;
        foreach (var scope in new[] { host != null ? RedirectKeys.HostScope(host.ToLowerInvariant()) : null, site != Guid.Empty ? RedirectKeys.SiteScope(site) : null, RedirectKeys.AnySite }) {
            if (scope == null) continue;
            if (At(RedirectKeys.Key(scope, at)).FirstOrDefault(e => exceptNode == Guid.Empty || e.ToNode != exceptNode) is { } entry) return entry;
        }
        return null;
    }

    /// <summary>
    /// An address of a page that a redirect holds: the address, the URL it gives the page, the redirect there, and,
    /// where asked for, the next address free of pages and redirects.
    /// </summary>
    public sealed record HeldAddress(Guid CultureId, Guid? RevisionId, string Address, string Url, RedirectEntry Redirect, string? Free);

    /// <summary>Whether an address made from a name steps past a redirect's (<see cref="RedirectOptions.AutoAddressesAvoid"/>).</summary>
    public bool Avoids => _options.Enabled && _options.AutoAddressesAvoid;

    const int triesForFree = 200;

    sealed record UrlVersion(Guid Culture, Guid? Revision, string? Address, bool Auto, string? Name);

    /// <summary>The version each language's URL is made of (RevisionUtil.UrlRevision): the published one, else the draft.</summary>
    List<UrlVersion> urlVersions(Guid node) {
        var versions = new List<UrlVersion>();
        var data = admin.Datastore;
        if (!data.TryGetNodeMeta(new NodeKey(node), out var any, anyVersion) || any.Deleted) return versions;
        NodeDataRevision[] revisions;
        try {
            revisions = data.GetRevisions(node, QueryContext.MasterAdmin);
        } catch {
            return versions;
        }
        foreach (var culture in revisions.Select(r => r.CultureId).Distinct()) {
            if (RevisionUtil.UrlRevision(revisions, culture) is not { } r) continue;
            // a node without revisions is read as one, with no id
            versions.Add(new(culture, r.RevisionId == Guid.Empty ? null : r.RevisionId, r.Address, r.AutoAddress,
                r.TryGetValue(NodeConstants.NamePropertyId, out var name) ? name as string : null));
        }
        return versions;
    }

    /// <summary>
    /// What is before a node's own part of its URL, as an editor reads it in a language ("/news/" for "/news/story").
    /// Null for a root, whose address is in no URL, and a node with no page address.
    /// </summary>
    string? aboveOf(Guid node, Guid culture) {
        string url;
        try {
            url = admin.Datastore.GetUrl(new NodeKey(node), false, culture == Guid.Empty ? anyVersion : anyVersion.Culture(culture));
        } catch {
            return null;
        }
        var path = UrlUtil.GetPath(url);
        var isAsset = roots.Manager is { } manager ? manager.TryGetAssetToken(url) != null : path.StartsWith(UrlManagerBase.DefaultAssetUrlRoot, StringComparison.Ordinal);
        if (isAsset) return null;
        path = path.TrimEnd('/');
        var cut = path.LastIndexOf('/');
        return cut < 0 ? null : path[..(cut + 1)];
    }

    /// <summary>The first of "address-2", "address-3"… that neither a redirect nor another page has; null when none is found.</summary>
    string? freeFrom(Guid node, Guid culture, Guid site, string above, string address, string? name) {
        var slug = UrlUtil.ToSlug(name);
        // the store's own number is left off, so "news-2" at a redirect tries "news-3", not "news-2-2"
        var from = slug.Length > 0 && address.StartsWith(slug + "-", StringComparison.Ordinal) && address[(slug.Length + 1)..].All(char.IsAsciiDigit) ? slug : address;
        var data = admin.Datastore;
        for (var n = 2; n < triesForFree; n++) {
            var candidate = from + "-" + n;
            if (candidate == address || HeldAt(above + candidate, site, node) != null) continue;
            if (data.WillAddressResultInUniqueUrl(new NodeKey(node), culture, candidate)) return candidate;
        }
        return null;
    }

    Guid siteOfNode(Guid node) => roots is { Supported: true } r ? r.SiteOfNode(admin, node) : Guid.Empty;

    /// <summary>
    /// The redirect at the URL an address would give a node, where it is in the page tree: what the page would take
    /// the place of. Null when no redirect is there, or the one there leads to the node itself.
    /// </summary>
    /// <param name="free">Also finds the next address that is free (<see cref="HeldAddress.Free"/>).</param>
    public HeldAddress? HeldFor(Guid node, string address, bool free = false) {
        if (!isOpen || string.IsNullOrWhiteSpace(address)) return null;
        ensureFilter();
        if (_filter is { Count: 0 }) return null;
        address = address.Trim().Trim('/');
        var site = siteOfNode(node);
        foreach (var v in urlVersions(node)) {
            if (aboveOf(node, v.Culture) is not { } above || HeldAt(above + address, site, node) is not { } held) continue;
            return new(v.Culture, v.Revision, address, above + address, held, free ? freeFrom(node, v.Culture, site, above, address, v.Name) : null);
        }
        return null;
    }

    /// <summary>
    /// The versions of a node whose address follows its name (AutoAddress) and is at a URL a redirect holds, each with
    /// the next address that is free. Only the version a language's URL is made of counts. Nothing is written.
    /// </summary>
    public List<HeldAddress> AvoidFor(Guid node) {
        var found = new List<HeldAddress>();
        if (!Avoids || !isOpen) return found;
        ensureFilter();
        if (_filter is { Count: 0 }) return found;
        Guid? site = null;
        foreach (var v in urlVersions(node)) {
            if (!v.Auto || v.Address is not { Length: > 0 } address || aboveOf(node, v.Culture) is not { } above) continue;
            if (HeldAt(above + address, site ??= siteOfNode(node), node) is not { } held) continue;
            if (freeFrom(node, v.Culture, site.Value, above, address, v.Name) is { } free) found.Add(new(v.Culture, v.Revision, address, above + address, held, free));
        }
        return found;
    }

    /// <summary>
    /// The redirect a node's address stepped past: its address follows its name, has a number the name does not give
    /// ("news-2" for "News"), and a redirect is at the URL the name alone would give. <see cref="HeldAddress.Address"/>
    /// is the address the name gives, <see cref="HeldAddress.Free"/> the one the node has. Null for none.
    /// </summary>
    public HeldAddress? AvoidedBy(Guid node) {
        if (!Avoids || !isOpen) return null;
        ensureFilter();
        if (_filter is { Count: 0 }) return null;
        foreach (var v in urlVersions(node)) {
            if (!v.Auto || v.Address is not { Length: > 0 } address) continue;
            var slug = UrlUtil.ToSlug(v.Name);
            if (slug.Length == 0 || !address.StartsWith(slug + "-", StringComparison.Ordinal) || !address[(slug.Length + 1)..].All(char.IsAsciiDigit)) continue;
            if (aboveOf(node, v.Culture) is { } above && HeldAt(above + slug, siteOfNode(node), node) is { } held) return new(v.Culture, v.Revision, slug, above + slug, held, address);
        }
        return null;
    }

    /// <summary>
    /// Moves an address that follows the node's name off a URL a redirect holds, to the next free one, so the redirect
    /// stays in use and the page gets an address of its own. The address goes on following the name. Answers how
    /// many versions were moved.
    /// </summary>
    public int StepPast(Guid node) {
        var moved = 0;
        foreach (var a in AvoidFor(node)) {
            var td = new TransactionData();
            td.Add(new NodePropertyAction(NodePropertyOperation.UpdateIfDifferent, null, [node], null, a.RevisionId is { } r ? [r] : null,
                NodeConstants.SystemAddressPropertyId, a.Free));
            write(() => admin.Execute(td));
            moved++;
        }
        return moved;
    }

    /// <summary>A node is deleted for good: the redirects to it go with it.</summary>
    public int Gone(Guid node) {
        var gone = admin.Query<IRedirect>().Where(r => r.ToNode == node).Execute().Select(r => r.Id).ToList();
        if (gone.Count > 0) write(() => admin.Delete(gone));
        return gone.Count;
    }

    static void write(Action work) {
        var was = writing;
        writing = true;
        try {
            work();
        } finally {
            writing = was;
        }
    }
}
