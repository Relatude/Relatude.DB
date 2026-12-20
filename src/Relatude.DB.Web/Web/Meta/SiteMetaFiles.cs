using System.Security.Cryptography;
using System.Text;
using Relatude.DB.NodeServer;
using Relatude.DB.Web.Models;

namespace Relatude.DB.Web;

/// <summary>
/// The addresses <see cref="SiteMeta"/> answers, through the content endpoint and only once the address has turned out to
/// be no page, file or redirect, so a file in wwwroot or a host's own route always wins: /robots.txt, /sitemap.xml and
/// its files, /llms.txt, the icons, /manifest.webmanifest, /.well-known/security.txt, the IndexNow key, and a page's
/// address with .md. A part that is off claims nothing.
/// </summary>
public static class SiteMetaFiles {
    /// <summary>Crawlers that gather text to train AI models.</summary>
    public static readonly string[] AiTraining = ["GPTBot", "ClaudeBot", "Google-Extended", "CCBot", "Bytespider", "Meta-ExternalAgent", "Applebot-Extended"];
    /// <summary>Crawlers that fetch pages for AI answers and AI search.</summary>
    public static readonly string[] AiSearch = ["OAI-SearchBot", "PerplexityBot", "Claude-SearchBot"];

    /// <summary>The part an address is, or null for an address none answers. Cheap: no store is read.</summary>
    public static SiteMetaPart? PartOf(string? path) {
        if (string.IsNullOrEmpty(path) || path.Length < 4) return null;
        switch (path) {
            case "/robots.txt": return SiteMetaPart.RobotsTxt;
            case "/sitemap.xml": return SiteMetaPart.Sitemap;
            case "/llms.txt": return SiteMetaPart.LlmsTxt;
            case "/.well-known/security.txt": return SiteMetaPart.SecurityTxt;
        }
        if (SiteIcons.Paths.Contains(path)) return SiteMetaPart.Icons;
        if (path.StartsWith("/sitemap-", StringComparison.Ordinal) && path.EndsWith(".xml", StringComparison.Ordinal)) return SiteMetaPart.Sitemap;
        if (path.EndsWith(".md", StringComparison.Ordinal)) return SiteMetaPart.MarkdownPages;
        if (path.EndsWith(".txt", StringComparison.Ordinal) && IndexNow.IsKeyPath(path)) return SiteMetaPart.IndexNow;
        return null;
    }

    /// <summary>Whether the request is for an address Meta answers on its site, with the part on.</summary>
    public static bool Claims(HttpContext http) {
        var request = http.Request;
        if (!(HttpMethods.IsGet(request.Method) || HttpMethods.IsHead(request.Method))) return false;
        if (PartOf(request.Path.Value) is not { } part) return false;
        if (SiteIndexing.Of(http) is not { On: true } verdict) return false;
        var meta = SiteMeta.Of(http.RequestServices.GetRequiredService<IRelatudeDB>().AdminDB)!;
        return meta.IsOn(verdict.Settings, part) && (part != SiteMetaPart.MarkdownPages || SiteMarkdown.PageOf(http) != null);
    }

    /// <summary>The answer to a request <see cref="Claims"/> took; null when there is none after all.</summary>
    public static async Task<IResult?> AnswerAsync(HttpContext http) {
        if (!Claims(http)) return null;
        var verdict = SiteIndexing.Of(http)!;
        var db = http.RequestServices.GetRequiredService<IRelatudeDB>().AdminDB;
        var meta = SiteMeta.Of(db)!;
        var path = http.Request.Path.Value!;
        var origin = OriginOf(http.Request);
        switch (PartOf(path)) {
            case SiteMetaPart.RobotsTxt:
                return Text(http, RobotsTxt(verdict, meta, origin), "text/plain; charset=utf-8");
            case SiteMetaPart.SecurityTxt:
                return Text(http, verdict.Settings.SecurityTxt.Trim() + "\n", "text/plain; charset=utf-8");
            case SiteMetaPart.Sitemap: {
                if (Sitemaps.Of(db) is not { } sitemaps) return null;
                if (path == "/sitemap.xml") return Text(http, sitemaps.Index(verdict.Site, origin), "application/xml; charset=utf-8");
                if (!int.TryParse(path["/sitemap-".Length..^".xml".Length], out var n) || n < 0) return null;
                return sitemaps.File(verdict.Site, n, origin) is { } file ? Text(http, file, "application/xml; charset=utf-8") : null;
            }
            case SiteMetaPart.LlmsTxt:
                return Text(http, SiteMarkdown.LlmsTxt(http, verdict, meta), "text/plain; charset=utf-8");
            case SiteMetaPart.MarkdownPages:
                return SiteMarkdown.PageOf(http) is { } page ? Text(http, page, "text/markdown; charset=utf-8", vary: true) : null;
            case SiteMetaPart.Icons:
                return await SiteIcons.AnswerAsync(http, verdict, meta, path);
            case SiteMetaPart.IndexNow:
                return IndexNow.KeyOf(db) is { } key && path == "/" + key + ".txt" ? Text(http, key, "text/plain; charset=utf-8") : null;
        }
        return null;
    }

    /// <summary>The request's scheme and host, as "https://www.example.com".</summary>
    public static string OriginOf(HttpRequest request) => request.Scheme + "://" + request.Host.Value;

    /// <summary>A text, answered 304 when the browser has it, by a hash of it.</summary>
    public static IResult Text(HttpContext http, string text, string contentType, bool vary = false) {
        var bytes = Encoding.UTF8.GetBytes(text);
        var etag = "\"" + Convert.ToHexString(SHA256.HashData(bytes).AsSpan(0, 8)) + "\"";
        var headers = http.Response.Headers;
        headers.ETag = etag;
        headers.CacheControl = "public, max-age=300";
        if (vary) headers.Vary = "Accept";
        if (http.Request.Headers.IfNoneMatch.ToString() == etag) return Results.StatusCode(StatusCodes.Status304NotModified);
        return Results.Bytes(bytes, contentType);
    }

    /// <summary>
    /// The site's robots.txt: everything disallowed when it is not indexed; else the admin UI's and the private paths,
    /// the AI crawlers the settings block, a Content-Signal line, the lines of the site's own and the sitemap.
    /// </summary>
    public static string RobotsTxt(IndexVerdict verdict, SiteMeta meta, string origin) {
        var s = verdict.Settings;
        var text = new StringBuilder();
        if (!verdict.Indexed) {
            text.Append("# Not indexed: ").Append(verdict.Reason).Append('\n');
            text.Append("User-agent: *\nDisallow: /\n");
            return text.ToString();
        }
        text.Append("User-agent: *\n");
        foreach (var path in PrivatePaths(meta.Options)) text.Append("Disallow: ").Append(path).Append('\n');
        if (meta.IsOn(s, SiteMetaPart.RobotsTxt) && s.ContentSignal) {
            text.Append("Content-Signal: search=yes, ai-input=").Append(s.BlockAiSearch ? "no" : "yes").Append(", ai-train=").Append(s.BlockAiTraining ? "no" : "yes").Append('\n');
        }
        void block(string[] agents) {
            text.Append('\n');
            foreach (var agent in agents) text.Append("User-agent: ").Append(agent).Append('\n');
            text.Append("Disallow: /\n");
        }
        if (s.BlockAiTraining) block(AiTraining);
        if (s.BlockAiSearch) block(AiSearch);
        if (!string.IsNullOrWhiteSpace(s.RobotsExtra)) text.Append('\n').Append(s.RobotsExtra.Trim().Replace("\r\n", "\n")).Append('\n');
        if (meta.IsOn(s, SiteMetaPart.Sitemap)) text.Append("\nSitemap: ").Append(origin).Append("/sitemap.xml\n");
        return text.ToString();
    }

    /// <summary>The paths robots.txt disallows for every crawler: the database's admin UI and the options' private paths.</summary>
    public static IEnumerable<string> PrivatePaths(SiteMetaOptions options) {
        string? admin = null;
        try { admin = RelatudeDBRuntime.Server.ApiUrlRoot; } catch { }
        var paths = new List<string>();
        if (!string.IsNullOrEmpty(admin)) paths.Add("/" + admin.Trim('/') + "/");
        foreach (var path in options.PrivatePaths) if (!paths.Contains(path, StringComparer.OrdinalIgnoreCase)) paths.Add(path);
        return paths;
    }
}
