using System.Diagnostics;
using System.Globalization;
using Microsoft.AspNetCore.Http.Features;
using Relatude.DB.Web.Html;
using Relatude.DB.DataStores;
using Relatude.DB.NodeServer;

namespace Relatude.DB.Web;

/// <summary>
/// A GET with <c>?rdebug=timer</c> is timed, and the store's queries and node reads during it counted
/// (<see cref="IDataStore.StartBasicCountMetric"/>), shown in a panel at the top left of an HTML page. What runs beside
/// it is counted too, and two such requests at once both show zeros. Added before everything else by
/// <c>AddRelatudeWeb()</c> (<see cref="RequestTimerStartupFilter"/>), as a page's URL is resolved during routing.
/// </summary>
public sealed class RequestTimerMiddleware(RequestDelegate next, IRelatudeDB db) {
    public const string Parameter = "rdebug";
    public const string Value = "timer";

    public static bool Wanted(HttpContext http) =>
        HttpMethods.IsGet(http.Request.Method) && string.Equals(http.Request.Query[Parameter], Value, StringComparison.OrdinalIgnoreCase);

    public async Task InvokeAsync(HttpContext http) {
        if (!Wanted(http) || !db.IsOpen || http.Features.Get<IHttpResponseBodyFeature>() is not { } original) {
            await next(http);
            return;
        }
        var store = db.AdminDB.Datastore;
        var watch = Stopwatch.StartNew();
        BasicCountMetric? counted = null;
        BasicCountMetric end() => counted ??= store.EndBasicCountMetric();
        var host = http.Request.Host.Value ?? "";
        var injecting = new HtmlInjectionStream(original.Stream, http.Response, () => Panel(watch.Elapsed, end()),
            response => response.Headers.CacheControl = "no-store", everyPage: true,
            rewrite: page => HtmlRewriter.Rewrite(page, new TimerLinks(host)));
        var feature = new StreamResponseBodyFeature(injecting, original);
        http.Features.Set<IHttpResponseBodyFeature>(feature);
        store.StartBasicCountMetric();
        try {
            await next(http);
            await feature.CompleteAsync();
            await injecting.CompleteAsync(http.RequestAborted);
        } finally {
            end(); // a page not held (no HTML, an error) still ends its count, or every later one would overlap it
            http.Features.Set(original);
        }
    }

    // a declarative shadow root, so the page's CSS reaches none of it
    internal static string Panel(TimeSpan elapsed, BasicCountMetric counted) {
        static string row(string label, string value) => "<div><span>" + label + "</span><b>" + value + "</b></div>";
        var n = CultureInfo.InvariantCulture;
        var rows = row("Time", elapsed.TotalMilliseconds.ToString("0.0", n) + " ms")
            + row("Queries", counted.Queries.ToString(n))
            + row("Nodes retrieved", counted.NodesRetrieved.ToString(n))
            + row("Not cached", counted.NodesNotCached.ToString(n))
            + (counted.Overlapped ? "<p>Another request overlapped this one, so the counts are 0.</p>" : "");
        return "<relatude-debug-timer style=\"all:initial\"><template shadowrootmode=\"open\"><style>"
            + ".panel{position:fixed;top:8px;left:8px;z-index:2147483647;min-width:180px;padding:8px 10px;border-radius:6px;"
            + "background:rgba(17,24,39,.92);color:#f9fafb;font:12px/1.5 ui-monospace,Consolas,monospace;box-shadow:0 2px 10px rgba(0,0,0,.4)}"
            + "h2{margin:0 0 4px;font:inherit;font-weight:700;color:#93c5fd}"
            + "div{display:flex;justify-content:space-between;gap:16px}b{font-weight:600}"
            + "p{margin:6px 0 0;max-width:200px;color:#fcd34d}"
            + "</style><section class=\"panel\"><h2>Request timer</h2>" + rows + "</section></template></relatude-debug-timer>";
    }
}

/// <summary>
/// Adds <c>rdebug=timer</c> to the links of a timed page that lead to the same site, so the page followed is timed too.
/// Runs after the panel's time is read, so it is not in it.
/// </summary>
internal readonly struct TimerLinks(string host) : IHtmlRewriteHandler {
    const string Pair = RequestTimerMiddleware.Parameter + "=" + RequestTimerMiddleware.Value;

    public string? RewriteAttribute(ReadOnlySpan<char> tagName, ReadOnlySpan<char> attributeName, ReadOnlySpan<char> value) => null;
    public string? InsertBefore(ReadOnlySpan<char> tagName, bool isEndTag) => null;

    public bool TryWriteAttribute(ReadOnlySpan<char> tagName, ReadOnlySpan<char> attributeName, ReadOnlySpan<char> value, ref HtmlValueWriter writer) {
        if (!attributeName.Equals("href", StringComparison.OrdinalIgnoreCase)) return false;
        if (!tagName.Equals("a", StringComparison.OrdinalIgnoreCase) && !tagName.Equals("area", StringComparison.OrdinalIgnoreCase)) return false;
        var url = value.Trim();
        if (!IsOwn(url, host)) return false;
        var hash = url.IndexOf('#');
        var beforeHash = hash < 0 ? url : url[..hash];
        if (HasTimer(beforeHash)) return false;
        writer.Append(beforeHash);
        if (beforeHash.IndexOf('?') < 0) writer.Append('?');
        else if (!beforeHash.EndsWith('?') && !beforeHash.EndsWith('&') && !beforeHash.EndsWith("&amp;")) writer.Append("&amp;");
        writer.Append(Pair);
        if (hash >= 0) writer.Append(url[hash..]);
        return true;
    }

    /// <summary>A link to the site itself: a path, a relative address, or an absolute one with the request's host and port.</summary>
    internal static bool IsOwn(ReadOnlySpan<char> url, string host) {
        if (url.IsEmpty || url[0] == '#') return false;
        if (url.StartsWith("//")) return hostIs(url[2..], host);
        if (url[0] == '/') return true;
        var end = url.IndexOfAny(":/?#");
        if (end < 0 || url[end] != ':') return true; // relative
        var scheme = url[..end];
        if (!scheme.Equals("http", StringComparison.OrdinalIgnoreCase) && !scheme.Equals("https", StringComparison.OrdinalIgnoreCase)) return false;
        var rest = url[(end + 1)..];
        return rest.StartsWith("//") && hostIs(rest[2..], host);
    }

    static bool hostIs(ReadOnlySpan<char> authority, string host) {
        var end = authority.IndexOfAny("/?#");
        return host.Length > 0 && (end < 0 ? authority : authority[..end]).Equals(host, StringComparison.OrdinalIgnoreCase);
    }

    internal static bool HasTimer(ReadOnlySpan<char> url) {
        var name = RequestTimerMiddleware.Parameter + "=";
        for (var at = url.IndexOf(name, StringComparison.OrdinalIgnoreCase); at >= 0;) {
            if (at > 0 && url[at - 1] is '?' or '&' or ';') return true; // ';' ends an &amp;
            var next = url[(at + 1)..].IndexOf(name, StringComparison.OrdinalIgnoreCase);
            at = next < 0 ? -1 : at + 1 + next;
        }
        return false;
    }
}

/// <summary>Puts <see cref="RequestTimerMiddleware"/> first in the pipeline, before the routing that resolves pages.</summary>
internal sealed class RequestTimerStartupFilter : IStartupFilter {
    public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app => {
        app.UseMiddleware<RequestTimerMiddleware>();
        next(app);
    };
}
