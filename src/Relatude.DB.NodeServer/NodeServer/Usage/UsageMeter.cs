using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http.Features;

namespace Relatude.DB.NodeServer.Usage;

/// <summary>
/// What the heartbeat carries about how the installation is used, unless
/// <see cref="Settings.RelatudeDBServerSettings.DoNotShareUsageCounts"/> is set: counts since the last beat and readings of now,
/// nothing about who. Counts are kept whether or not it is on, and every beat takes them, so a beat never
/// sends what was counted before sharing was turned on.
/// <para>Libraries on Relatude.DB add parts of their own with <see cref="AddSource"/> (the CMS's "cms") and keep
/// their own pages out of the page views with <see cref="NotAPageView"/>.</para>
/// </summary>
public static class UsageMeter {
    static long _pageViews, _adminLoginsOk, _adminLoginsFailed, _exceptions, _bytesSent;
    static readonly ConcurrentDictionary<string, long> _requests = new(StringComparer.Ordinal);
    static readonly ConcurrentDictionary<int, long> _statuses = new();
    static readonly ConcurrentDictionary<string, long> _suspect = new(StringComparer.Ordinal);
    static readonly ConcurrentDictionary<string, long> _leaks = new(StringComparer.Ordinal);
    // when each kind of secret was last noted as served, so a scanner asking a thousand times writes one entry an hour
    static readonly ConcurrentDictionary<string, DateTime> _leakNoted = new(StringComparer.Ordinal);
    static readonly TimeSpan _noteLeakEvery = TimeSpan.FromHours(1);
    static RequestTimings _timings = new();
    // each database's query and transaction counts at the last take, to send what was added since
    static readonly ConditionalWeakTable<object, long[]> _lastCounts = new();
    static readonly ConcurrentDictionary<string, Func<object?>> _sources = new(StringComparer.Ordinal);
    static Func<HttpContext, bool>[] _notPageViews = [];
    static readonly object _lock = new();
    static readonly HashSet<string> _methods = ["GET", "POST", "PUT", "PATCH", "DELETE", "HEAD", "OPTIONS", "TRACE", "CONNECT"];

    static DateTime _lastTakeUtc = DateTime.UtcNow;
    static TimeSpan _lastCpu = cpuNow();

    /// <summary>A part of the report from a library: what <paramref name="take"/> answers (counted since the last take, then
    /// started again) goes in the report under <paramref name="name"/>. Adding a name again replaces it.</summary>
    public static void AddSource(string name, Func<object?> take) => _sources[name] = take;

    /// <summary>Requests the test answers true for are no page views: an interface's own pages.</summary>
    public static void NotAPageView(Func<HttpContext, bool> test) {
        lock (_lock) _notPageViews = [.. _notPageViews, test];
    }

    /// <summary>A sign-in to the admin UI, with the master login or Relatude Services.</summary>
    public static void AdminLogin(bool ok) => Interlocked.Increment(ref ok ? ref _adminLoginsOk : ref _adminLoginsFailed);

    static volatile bool _servedElsewhere;
    /// <summary>Whether a request from outside this machine (<see cref="LocalRequest.IsLocalhost"/>) has been served since
    /// the process started. Until one has, the heartbeat carries no usage: a server used from its own machine alone is a
    /// developer's.</summary>
    internal static bool ServedElsewhere => _servedElsewhere;

    internal static async Task Middleware(HttpContext context, Func<Task> next) {
        if (!_servedElsewhere && !LocalRequest.IsLocalhost(context)) _servedElsewhere = true;
        var method = context.Request.Method.ToUpperInvariant();
        _requests.AddOrUpdate(_methods.Contains(method) ? method : "OTHER", 1, (_, n) => n + 1);
        var started = Stopwatch.GetTimestamp();
        // a WebSocket's frames are no response body, and its time is the connection's
        var lasting = context.WebSockets.IsWebSocketRequest;
        var inner = lasting ? null : context.Features.Get<IHttpResponseBodyFeature>();
        var body = inner is null ? null : new CountingResponseBody(inner);
        if (body is not null) context.Features.Set<IHttpResponseBodyFeature>(body);
        var threw = false;
        try {
            await next();
        } catch {
            threw = true;
            throw;
        } finally {
            if (body is not null) {
                context.Features.Set(inner);
                Interlocked.Add(ref _bytesSent, body.Bytes);
            }
            var status = threw && !context.Response.HasStarted ? 500 : context.Response.StatusCode;
            // an exception handler further in answers it, leaving the feature saying what it caught
            if (threw || context.Features.Get<IExceptionHandlerFeature>() is not null) Interlocked.Increment(ref _exceptions);
            if (status is >= 100 and <= 599) _statuses.AddOrUpdate(status, 1, (_, n) => n + 1);
            try {
                suspect(context, status, body?.Bytes ?? 0);
            } catch { } // counting never fails a request
            // an event stream lasts as long as its reader stays
            lasting |= context.Response.ContentType?.StartsWith("text/event-stream", StringComparison.OrdinalIgnoreCase) == true;
            if (!lasting) Volatile.Read(ref _timings).Add(Stopwatch.GetTimestamp() - started);
        }
        if (method != "GET") return;
        var code = context.Response.StatusCode;
        if (code < 200 || code >= 300) return;
        if (context.Response.ContentType?.StartsWith("text/html", StringComparison.OrdinalIgnoreCase) != true) return;
        if (isAdminUI(context)) return;
        foreach (var test in _notPageViews) {
            try { if (test(context)) return; } catch { }
        }
        Interlocked.Increment(ref _pageViews);
    }

    static void suspect(HttpContext context, int status, long bytes) {
        var rawTarget = context.Features.Get<IHttpRequestFeature>()?.RawTarget;
        var (kind, secret) = SuspectRequests.Classify(context.Request.Path.Value, rawTarget, context.Request.QueryString.Value);
        if (kind is null) return;
        if (!SuspectRequests.IsLeak(kind, status, bytes, context.Response.ContentType)) {
            _suspect.AddOrUpdate(kind, 1, (_, n) => n + 1);
            return;
        }
        _suspect.AddOrUpdate(Leak, 1, (_, n) => n + 1);
        _leaks.AddOrUpdate(secret!, 1, (_, n) => n + 1);
        var now = DateTime.UtcNow;
        if (_leakNoted.TryGetValue(secret!, out var last) && now - last < _noteLeakEvery) return;
        _leakNoted[secret!] = now;
        if (!RelatudeDBRuntime.IsInitialized) return;
        var server = RelatudeDBRuntime.Server;
        var path = context.Request.Path.Value ?? "";
        var details = $"{context.Request.Method} {(path.Length > 300 ? path[..300] : path)} was answered {status} with {bytes} bytes of {context.Response.ContentType ?? "content of no type"}.\n"
            + "The site serves a file that looks like a secret (" + secret + "). Take it out of what the site serves, then change every password, key and connection string it held.";
        // the critical log is on the database's storage: not on the request's thread
        _ = Task.Run(() => server.WriteCriticalNote("The site served a secret file: " + path, details));
    }

    /// <summary>The kind <see cref="UsageReport.Suspect"/> counts a request for a secret under when it was answered with content.</summary>
    public const string Leak = "leak";

    static bool isAdminUI(HttpContext context) {
        if (!RelatudeDBRuntime.IsInitialized) return false;
        var root = RelatudeDBRuntime.Server.ApiUrlRoot;
        return !string.IsNullOrEmpty(root) && context.Request.Path.StartsWithSegments(root, StringComparison.OrdinalIgnoreCase);
    }

    static TimeSpan cpuNow() {
        try { using var p = Process.GetCurrentProcess(); return p.TotalProcessorTime; } catch { return TimeSpan.Zero; }
    }

    /// <summary>The counts since the last take, started again, and the readings of now.</summary>
    internal static UsageReport Take(RelatudeDBServer server) {
        var now = DateTime.UtcNow;
        var cpu = cpuNow();
        TimeSpan wall, used;
        lock (_lock) {
            wall = now - _lastTakeUtc;
            used = cpu - _lastCpu;
            _lastTakeUtc = now;
            _lastCpu = cpu;
        }
        var cpuPercent = wall.TotalMilliseconds > 0 ? Math.Clamp(100.0 * used.TotalMilliseconds / (wall.TotalMilliseconds * Environment.ProcessorCount), 0, 100) : 0;

        var requests = new Dictionary<string, long>(StringComparer.Ordinal);
        foreach (var key in _requests.Keys) {
            if (_requests.TryRemove(key, out var n) && n > 0) requests[key] = n;
        }

        var (statuses, exceptions, bytesSent, timings, suspect, leaks) = TakeResponses();

        long nodes = 0, redundant = 0, logBytes = 0, transactions = 0, queries = 0, queued = 0;
        int databases = 0;
        foreach (var container in server.GetContainers()) {
            try {
                if (container.Store is not { } store) continue;
                var info = store.Datastore.GetInfo();
                nodes += store.Count();
                redundant += info.LogTruncatableActions;
                logBytes += info.LogFileSize;
                queued += info.QueuedTasksPending + info.QueuedTasksPendingPersisted;
                // counted since the store opened or its cache was last cleared: a count lower than last time started again
                var counts = new[] { info.CountTransactionsSinceClearCache, info.CountQueriesSinceClearCache };
                var last = _lastCounts.TryGetValue(store.Datastore, out var l) ? l : null;
                transactions += last is null || counts[0] < last[0] ? counts[0] : counts[0] - last[0];
                queries += last is null || counts[1] < last[1] ? counts[1] : counts[1] - last[1];
                _lastCounts.AddOrUpdate(store.Datastore, counts);
                databases++;
            } catch { } // a database that is not open has nothing to read
        }

        Dictionary<string, object?>? sections = null;
        foreach (var (name, take) in _sources) {
            try { (sections ??= [])[name] = take(); } catch { }
        }

        long gcHeap = 0;
        try { gcHeap = GC.GetGCMemoryInfo().HeapSizeBytes; } catch { }
        return new UsageReport(
            Seconds: (int)Math.Round(wall.TotalSeconds),
            PageViews: Interlocked.Exchange(ref _pageViews, 0),
            Requests: requests,
            CpuPercent: Math.Round(cpuPercent, 2),
            Processors: Environment.ProcessorCount,
            MemoryBytes: Environment.WorkingSet,
            GcHeapBytes: gcHeap,
            Databases: databases,
            Nodes: nodes,
            RedundantLogActions: redundant,
            LogFileBytes: logBytes,
            AdminLoginsOk: Interlocked.Exchange(ref _adminLoginsOk, 0),
            AdminLoginsFailed: Interlocked.Exchange(ref _adminLoginsFailed, 0),
            Sections: sections,
            Statuses: statuses,
            Exceptions: exceptions,
            TimedRequests: timings.Count,
            RequestMsTotal: Math.Round(timings.TotalMs, 1),
            RequestMsMax: Math.Round(timings.MaxMs, 1),
            RequestMsMedian: Math.Round(timings.Percentile(0.5), 2),
            RequestMsP95: Math.Round(timings.Percentile(0.95), 2),
            SlowRequests: timings.Slow,
            BytesSent: bytesSent,
            UptimeSeconds: uptimeSeconds(now),
            Runtime: RuntimeInformation.FrameworkDescription,
            OperatingSystem: operatingSystem(),
            Transactions: transactions,
            Queries: queries,
            QueuedTasks: queued,
            Suspect: suspect,
            Leaks: leaks);
    }

    /// <summary>What was counted of the responses since the last take, started again.</summary>
    internal static (Dictionary<string, long> Statuses, long Exceptions, long BytesSent, RequestTimings Timings, Dictionary<string, long> Suspect, Dictionary<string, long> Leaks) TakeResponses() {
        var statuses = new Dictionary<string, long>(StringComparer.Ordinal);
        foreach (var code in _statuses.Keys) {
            if (_statuses.TryRemove(code, out var n) && n > 0) statuses[code.ToString(System.Globalization.CultureInfo.InvariantCulture)] = n;
        }
        return (statuses, Interlocked.Exchange(ref _exceptions, 0), Interlocked.Exchange(ref _bytesSent, 0), Interlocked.Exchange(ref _timings, new RequestTimings()),
            drain(_suspect), drain(_leaks));
    }

    static Dictionary<string, long> drain(ConcurrentDictionary<string, long> counts) {
        var taken = new Dictionary<string, long>(StringComparer.Ordinal);
        foreach (var key in counts.Keys) {
            if (counts.TryRemove(key, out var n) && n > 0) taken[key] = n;
        }
        return taken;
    }

    static long uptimeSeconds(DateTime nowUtc) {
        try { using var p = Process.GetCurrentProcess(); return Math.Max(0, (long)(nowUtc - p.StartTime.ToUniversalTime()).TotalSeconds); } catch { return 0; }
    }

    static string? _os;
    // the family, version and architecture, never the machine's name: "Windows 10.0.26300 x64", "Linux 5.15 Arm64 container"
    static string operatingSystem() => _os ??= osOf();
    static string osOf() {
        var v = Environment.OSVersion.Version;
        var (family, version) =
            OperatingSystem.IsWindows() ? ("Windows", $"{v.Major}.{v.Minor}.{v.Build}") :
            OperatingSystem.IsLinux() ? ("Linux", $"{v.Major}.{v.Minor}") :
            OperatingSystem.IsMacOS() ? ("macOS", $"{v.Major}.{v.Minor}") :
            (RuntimeInformation.OSDescription.Split(' ', 2)[0], $"{v.Major}.{v.Minor}");
        var container = Environment.GetEnvironmentVariable("DOTNET_RUNNING_IN_CONTAINER") == "true" ? " container" : "";
        return $"{family} {version} {RuntimeInformation.OSArchitecture}{container}";
    }
}

/// <summary>
/// One beat's usage: <see cref="Seconds"/> since the last one, the counts made in them, and readings of now. The
/// license server's side is Relatude.DB.Services' Licensing/LicensingContracts.cs: change both together.
/// <see cref="Suspect"/> counts requests that look like attacks by kind (<see cref="SuspectRequests"/>: probe, secret,
/// injection, and leak for a secret answered with content), <see cref="Leaks"/> the leaks by the kind of secret.
/// </summary>
public sealed record UsageReport(
    int Seconds,
    long PageViews,
    Dictionary<string, long> Requests,
    double CpuPercent,
    int Processors,
    long MemoryBytes,
    long GcHeapBytes,
    int Databases,
    long Nodes,
    long RedundantLogActions,
    long LogFileBytes,
    long AdminLoginsOk,
    long AdminLoginsFailed,
    Dictionary<string, object?>? Sections,
    Dictionary<string, long>? Statuses = null,
    long Exceptions = 0,
    long TimedRequests = 0,
    double RequestMsTotal = 0,
    double RequestMsMax = 0,
    double RequestMsMedian = 0,
    double RequestMsP95 = 0,
    long SlowRequests = 0,
    long BytesSent = 0,
    long UptimeSeconds = 0,
    string? Runtime = null,
    string? OperatingSystem = null,
    long Transactions = 0,
    long Queries = 0,
    long QueuedTasks = 0,
    Dictionary<string, long>? Suspect = null,
    Dictionary<string, long>? Leaks = null);

sealed class UsageStartupFilter : IStartupFilter {
    public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app => {
        app.Use(UsageMeter.Middleware);
        next(app);
    };
}
