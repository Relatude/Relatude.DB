using System.Text;
using System.Text.RegularExpressions;
using Relatude.DB.Web.Models;

namespace Relatude.DB.Web;

/// <summary>An address taken apart: its host when it names one, its path and its query, each as <see cref="RedirectKeys"/> compares them.</summary>
public sealed record RedirectAddress(string? Host, string Path, string? Query) {
    /// <summary>The path, and the query after a "?" when there is one.</summary>
    public string PathAndQuery => Query == null ? Path : Path + "?" + Query;
}

/// <summary>
/// How addresses are compared when a redirect is looked up (<see cref="IRedirect.Key"/>): a path in lower case with
/// its escapes read, no slash at its end and no slash twice; a query with its parameters in order, their names in lower
/// case and the ones that only track a visitor left out. A key is a scope (a site, a host, or every site) and the
/// address, so one lookup by an indexed value finds a redirect.
/// </summary>
public static class RedirectKeys {
    /// <summary>The scope of a redirect of every site.</summary>
    public const string AnySite = "*";
    /// <summary>The key of every pattern: patterns are found together and kept in memory.</summary>
    public const string Pattern = "~";

    static readonly HashSet<string> tracking = new(StringComparer.Ordinal) {
        "fbclid", "gclid", "gbraid", "wbraid", "msclkid", "mc_cid", "mc_eid", "_ga", "_gl", "igshid", "yclid", "rdebug", "relatude-preview",
    };

    /// <summary>The path as compared: "/Old//Page/" and "/old/page" are the same.</summary>
    public static string Path(string? path) {
        var p = (path ?? "").Trim();
        var cut = p.IndexOfAny(['?', '#']);
        if (cut >= 0) p = p[..cut];
        if (p.Contains('%')) {
            try { p = Uri.UnescapeDataString(p); } catch (UriFormatException) { }
        }
        var made = new StringBuilder(p.Length + 1);
        made.Append('/');
        foreach (var c in p) {
            var ch = c == '\\' ? '/' : char.ToLowerInvariant(c);
            if (ch == '/' && made[^1] == '/') continue;
            made.Append(ch);
        }
        if (made.Length > 1 && made[^1] == '/') made.Length--;
        return made.ToString();
    }

    /// <summary>The query as compared, without its "?": null when nothing of it is left.</summary>
    public static string? Query(string? query) {
        var q = (query ?? "").Trim();
        var cut = q.IndexOf('#');
        if (cut >= 0) q = q[..cut];
        if (q.StartsWith('?')) q = q[1..];
        if (q.Length == 0) return null;
        var parts = new List<(string Name, string Value)>();
        foreach (var part in q.Split('&', StringSplitOptions.RemoveEmptyEntries)) {
            var eq = part.IndexOf('=');
            var name = decode(eq < 0 ? part : part[..eq]).ToLowerInvariant();
            if (name.Length == 0 || tracking.Contains(name) || name.StartsWith("utm_", StringComparison.Ordinal)) continue;
            parts.Add((name, eq < 0 ? "" : decode(part[(eq + 1)..])));
        }
        if (parts.Count == 0) return null;
        parts.Sort((a, b) => string.CompareOrdinal(a.Name, b.Name) is var byName and not 0 ? byName : string.CompareOrdinal(a.Value, b.Value));
        return string.Join('&', parts.Select(p => Uri.EscapeDataString(p.Name) + "=" + Uri.EscapeDataString(p.Value)));
    }

    static string decode(string value) {
        value = value.Replace('+', ' ');
        if (!value.Contains('%')) return value;
        try { return Uri.UnescapeDataString(value); } catch (UriFormatException) { return value; }
    }

    /// <summary>
    /// An address as written, taken apart: "/a/b?x=1", "a/b", or with its host when it says a scheme
    /// ("https://old.example.com/a") or starts with "//". A name with a dot and no scheme is a path ("page.aspx").
    /// </summary>
    public static RedirectAddress Parse(string? address) {
        var a = (address ?? "").Trim();
        string? host = null;
        var scheme = a.IndexOf("://", StringComparison.Ordinal);
        if (scheme >= 0 || a.StartsWith("//", StringComparison.Ordinal)) {
            var start = scheme >= 0 ? scheme + 3 : 2;
            var end = a.IndexOfAny(['/', '?', '#'], start);
            if (end < 0) end = a.Length;
            host = a[start..end].ToLowerInvariant();
            var at = host.IndexOf('@');
            if (at >= 0) host = host[(at + 1)..];
            a = a[end..];
        }
        var mark = a.IndexOf('?');
        return new RedirectAddress(string.IsNullOrEmpty(host) ? null : host, Path(a), mark < 0 ? null : Query(a[mark..]));
    }

    public static string SiteScope(Guid site) => site == Guid.Empty ? AnySite : site.ToString("N");
    public static string HostScope(string host) => "@" + UrlUtil.WithoutPort(host.ToLowerInvariant());
    public static string Key(string scope, string path, string? query = null) => query == null ? scope + "|" + path : scope + "|" + path + "?" + query;

    /// <summary>
    /// The key of a redirect: of the site it names, else of the site its address's host is a domain of, else of that host
    /// alone, else of every site. A pattern's is <see cref="Pattern"/>.
    /// </summary>
    public static string KeyOf(string? name, RedirectMatch match, Guid site, Func<string, Guid?>? siteOfHost = null) {
        if (match != RedirectMatch.Exact) return Pattern;
        var address = Parse(name);
        var scope = site != Guid.Empty ? SiteScope(site)
            : address.Host == null ? AnySite
            : siteOfHost?.Invoke(address.Host) is { } found && found != Guid.Empty ? SiteScope(found)
            : HostScope(address.Host);
        return Key(scope, address.Path, address.Query);
    }

    /// <summary>The path of a key, with its query: what is after the scope.</summary>
    public static string AddressOf(string key) {
        var bar = key.IndexOf('|');
        return bar < 0 ? key : key[(bar + 1)..];
    }

    /// <summary>
    /// A wildcard pattern as a regular expression over an address as compared: * is one part of a path (no slash), **
    /// anything. A pattern with a "?" is compared with the path and the query, any other with the path alone.
    /// </summary>
    public static Regex Wildcard(string pattern, out bool withQuery) {
        var p = (pattern ?? "").Trim();
        var scheme = p.IndexOf("://", StringComparison.Ordinal);
        if (scheme >= 0) {
            var slash = p.IndexOf('/', scheme + 3);
            p = slash < 0 ? "/" : p[slash..];
        }
        p = p.ToLowerInvariant();
        if (!p.StartsWith('/')) p = "/" + p;
        withQuery = p.Contains('?');
        if (!withQuery && p.Length > 1 && p.EndsWith('/')) p = p[..^1];
        var made = new StringBuilder("^");
        for (var i = 0; i < p.Length; i++) {
            if (p[i] == '*') {
                if (i + 1 < p.Length && p[i + 1] == '*') {
                    made.Append("(.*)");
                    i++;
                } else made.Append("([^/?&]*)");
            } else made.Append(Regex.Escape(p[i].ToString()));
        }
        made.Append('$');
        return new Regex(made.ToString(), RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);
    }

    /// <summary>A regular expression of a redirect, compared without case; null with why when it is none.</summary>
    public static Regex? Expression(string pattern, out string? problem) {
        problem = null;
        try {
            return new Regex(pattern, RegexOptions.CultureInvariant | RegexOptions.IgnoreCase | RegexOptions.NonBacktracking);
        } catch (NotSupportedException) {
            // lookarounds and backreferences: matched the usual way, within a time
            try {
                return new Regex(pattern, RegexOptions.CultureInvariant | RegexOptions.IgnoreCase, TimeSpan.FromMilliseconds(50));
            } catch (ArgumentException e) {
                problem = e.Message;
                return null;
            }
        } catch (ArgumentException e) {
            problem = e.Message;
            return null;
        }
    }

    /// <summary>The part of a wildcard pattern before its first wildcard, which an address it matches starts with.</summary>
    public static string LiteralStart(string pattern) {
        var p = Parse(pattern.Replace('*', '\u0001')).Path;
        var star = p.IndexOf('\u0001');
        return star < 0 ? p : p[..star];
    }
}
