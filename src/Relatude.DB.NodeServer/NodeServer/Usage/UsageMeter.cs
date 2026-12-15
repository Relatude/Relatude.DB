using System.Collections.Concurrent;
using System.Diagnostics;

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
    static long _pageViews, _adminLoginsOk, _adminLoginsFailed;
    static readonly ConcurrentDictionary<string, long> _requests = new(StringComparer.Ordinal);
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

    internal static async Task Middleware(HttpContext context, Func<Task> next) {
        var method = context.Request.Method.ToUpperInvariant();
        _requests.AddOrUpdate(_methods.Contains(method) ? method : "OTHER", 1, (_, n) => n + 1);
        await next();
        if (method != "GET") return;
        var status = context.Response.StatusCode;
        if (status < 200 || status >= 300) return;
        if (context.Response.ContentType?.StartsWith("text/html", StringComparison.OrdinalIgnoreCase) != true) return;
        if (isAdminUI(context)) return;
        foreach (var test in _notPageViews) {
            try { if (test(context)) return; } catch { }
        }
        Interlocked.Increment(ref _pageViews);
    }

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

        long nodes = 0, redundant = 0, logBytes = 0;
        int databases = 0;
        foreach (var container in server.GetContainers()) {
            try {
                if (container.Store is not { } store) continue;
                var info = store.Datastore.GetInfo();
                nodes += store.Count();
                redundant += info.LogTruncatableActions;
                logBytes += info.LogFileSize;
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
            Sections: sections);
    }
}

/// <summary>
/// One beat's usage: <see cref="Seconds"/> since the last one, the counts made in them, and readings of now. The
/// license server's side is Relatude.DB.Services' Licensing/LicensingContracts.cs: change both together.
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
    Dictionary<string, object?>? Sections);

sealed class UsageStartupFilter : IStartupFilter {
    public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app => {
        app.Use(UsageMeter.Middleware);
        next(app);
    };
}
