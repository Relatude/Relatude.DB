using System.Collections.Concurrent;
using System.Text;
using Relatude.DB.Common;
using Relatude.DB.Datamodels;
using Relatude.DB.Datamodels.Properties;
using Relatude.DB.Native.Models;
using Relatude.DB.Nodes;
using Relatude.DB.NodeServer;
using Relatude.DB.Query;
using Relatude.DB.Web.Html;
using Relatude.DB.Web.Models;

namespace Relatude.DB.Web;

/// <summary>A page as Markdown of a site's own making, in place of the one made of its fields. Registered as a service.</summary>
public interface IPageMarkdown {
    /// <summary>The page's Markdown; null to have it made of its fields.</summary>
    string? MarkdownOf(NodeStore db, IPage page);
}

/// <summary>
/// The site for AI: a page as Markdown, at its address with .md or for a request that asks for text/markdown, made of
/// its fields in the model's order (HTML converted, Markdown as it is, text as paragraphs, inner nodes the same way)
/// with its children as links; and /llms.txt, the site's name, summary and its menu's pages with their children,
/// 500 links at most. Read as the anonymous visitor, so only what anybody reads is said.
/// </summary>
public static class SiteMarkdown {
    public const int MaxLinks = 500;
    static readonly object pageKey = new();
    static readonly ConcurrentDictionary<(Guid Site, string Origin), (int Settings, int Pages, DateTime Made, string Text)> llms = new();

    /// <summary>The address of a page's Markdown: its own with .md; the start page's /index.md.</summary>
    public static string MarkdownAddressOf(string url) {
        var cut = url.IndexOfAny(['?', '#']);
        if (cut >= 0) url = url[..cut];
        if (url.EndsWith('/')) url = url.TrimEnd('/');
        if (Uri.TryCreate(url, UriKind.Absolute, out var absolute) && absolute.AbsolutePath is "" or "/") return url + "/index.md";
        return url.Length == 0 ? "/index.md" : url + ".md";
    }

    /// <summary>The Markdown of the page a .md address names, read as the anonymous visitor; null for none, a hidden one or one with nothing to read.</summary>
    public static string? PageOf(HttpContext http) {
        if (http.Items.TryGetValue(pageKey, out var known)) return known as string;
        string? made = null;
        try {
            var path = http.Request.Path.Value ?? "";
            if (path.EndsWith(".md", StringComparison.Ordinal)) {
                var pagePath = path == "/index.md" ? "/" : path[..^3];
                made = markdownAt(http, pagePath);
            }
        } catch { }
        http.Items[pageKey] = made;
        return made;
    }

    static string? markdownAt(HttpContext http, string pagePath) {
        var relatude = http.RequestServices.GetRequiredService<IRelatudeDB>();
        if (SiteIndexing.Of(http) is not { On: true } verdict) return null;
        var admin = relatude.AdminDB;
        var origin = SiteMetaFiles.OriginOf(http.Request);
        Guid page;
        string? culture = null;
        if (pagePath == "/") {
            if (verdict.Site == Guid.Empty) return null;
            var roots = SiteRoots.Of(admin);
            page = StartPages.Show(admin.Context.CultureFallbacks().Create(), roots, verdict.Site).Page ?? Guid.Empty;
        } else {
            if (!admin.TryParseUrl(origin + pagePath, out var keys, QueryContext.MasterAdmin.CultureFallbacks(true)) || keys.Target != UrlTarget.Node) return null;
            page = keys.NodeKey.HasGuid ? keys.NodeKey.Guid : admin.Datastore.GetGuid(keys.NodeKey.Int);
            culture = keys.CultureCode;
        }
        var visitor = relatude.AsAnonymous(culture).Context.CultureFallbacks(culture == null).Create();
        if (!visitor.TryGet<IPage>(page, out var node) || node.HideFromSearch) return null;
        return Of(http.RequestServices, visitor, node, verdict, origin, pagePath == "/");
    }

    /// <summary>The page as Markdown: a site's own (<see cref="IPageMarkdown"/>), else made of its fields.</summary>
    public static string Of(IServiceProvider services, NodeStore db, IPage page, IndexVerdict verdict, string origin, bool isStart) {
        foreach (var own in services.GetServices<IPageMarkdown>()) if (own.MarkdownOf(db, page) is { } given) return given;
        var meta = SiteMeta.Of(db)!;
        var head = PageHead.For(db, page, verdict with { Settings = verdict.Settings }, meta, origin, null, isStart);
        var md = new StringBuilder("---\n");
        void front(string key, string? value) {
            if (!string.IsNullOrWhiteSpace(value)) md.Append(key).Append(": ").Append(yaml(value)).Append('\n');
        }
        front("title", head.Title);
        front("url", head.Canonical);
        front("modified", PageHead.TimesOf(db, page.Id) is var (_, changed) && changed > DateTime.MinValue ? changed.ToString("yyyy-MM-ddTHH:mm:ssZ") : null);
        front("description", page.MetaDescription);
        md.Append("---\n\n# ").Append(NameOf(page)).Append("\n\n");
        if (db.Datastore.TryGet(page.Id, out var data, db.QueryContext)) prose(db, data, md, 0);
        var children = childrenOf(db, page.Id).Take(100).ToList();
        if (children.Count > 0) {
            md.Append("\n## Pages below\n\n");
            foreach (var child in children) md.Append(link(db, child, origin, meta.IsOn(verdict.Settings, SiteMetaPart.MarkdownPages))).Append('\n');
        }
        return md.ToString().TrimEnd() + "\n";
    }

    static string yaml(string value) {
        var one = value.Replace("\r", " ").Replace("\n", " ").Trim();
        return one.IndexOfAny([':', '#', '"', '\'', '[', ']', '{', '}', '&', '*', '!', '|', '>', '%', '@', '`']) >= 0 ? "\"" + one.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"" : one;
    }

    static readonly HashSet<string> notProse = [nameof(IPage.MetaTitle), nameof(IPage.MetaDescription), nameof(IName.Name)];

    // the node's text in the model's order, its inner nodes' the same way
    static void prose(NodeStore db, INodeData data, StringBuilder md, int depth) {
        if (depth > 6 || !db.Datamodel.NodeTypes.TryGetValue(data.NodeType, out var type)) return;
        foreach (var property in type.AllProperties.Values) {
            if (notProse.Contains(property.CodeName) || !data.TryGetValue(property.Id, out var value) || value == null) continue;
            switch (property) {
                case StringPropertyModel text when value is string s && !string.IsNullOrWhiteSpace(s):
                    var written = text.StringType switch {
                        StringValueType.HTML => HtmlMarkdown.Of(s),
                        StringValueType.Markdown => s.Trim(),
                        StringValueType.MultiLineText => s.Trim(),
                        StringValueType.AnyString when s.Length > 120 || s.Contains('\n') => s.Trim(),
                        _ => null,
                    };
                    if (!string.IsNullOrWhiteSpace(written)) md.Append(written.Replace("\r\n", "\n")).Append("\n\n");
                    break;
                case EmbeddedPropertyModel when value is IInnerNodeDataMap inner:
                    foreach (var node in inner) if (node != null) prose(db, node, md, depth + 1);
                    break;
            }
        }
    }

    static IEnumerable<IPage> childrenOf(NodeStore db, Guid page) {
        var tree = db.Mapper.GetRelationId<RTree>();
        foreach (var child in db.Datastore.GetAllRelatedNodeIdsFromRelationId(tree, page, false)) {
            if (db.TryGet<IPage>(child, out var node) && !node.HideFromSearch) yield return node;
        }
    }

    static string link(NodeStore db, IPage page, string origin, bool markdown) {
        string url;
        try { url = db.GetUrl(page, absolute: true); } catch { return "- " + NameOf(page); }
        if (url.StartsWith('/')) url = origin + url;
        if (markdown) url = MarkdownAddressOf(url);
        var line = "- [" + NameOf(page).Replace("[", "(").Replace("]", ")") + "](" + url + ")";
        return string.IsNullOrWhiteSpace(page.MetaDescription) ? line : line + ": " + page.MetaDescription.Replace('\n', ' ').Trim();
    }

    /// <summary>The site's llms.txt, made again at most once a minute after its pages change.</summary>
    public static string LlmsTxt(HttpContext http, IndexVerdict verdict, SiteMeta meta) {
        var origin = SiteMetaFiles.OriginOf(http.Request);
        var key = (verdict.Site, origin);
        var now = DateTime.UtcNow;
        if (llms.TryGetValue(key, out var kept) && kept.Settings == meta.Version
            && (kept.Pages == meta.PagesVersion || now - kept.Made < TimeSpan.FromMinutes(1))) return kept.Text;
        var text = LlmsTxtOf(http.RequestServices.GetRequiredService<IRelatudeDB>().AsAnonymous().Context.CultureFallbacks().Create(), verdict, meta, origin);
        llms[key] = (meta.Version, meta.PagesVersion, now, text);
        return text;
    }

    /// <summary>The site's llms.txt as the anonymous visitor reads it, made now, with <paramref name="origin"/> before its addresses.</summary>
    /// <summary>What a page is called where it is listed: its name, else its meta title.</summary>
    public static string NameOf(IPage page) => !string.IsNullOrWhiteSpace(page.Name) ? page.Name : page.MetaTitle ?? "";

    public static string LlmsTxtOf(NodeStore db, IndexVerdict verdict, SiteMeta meta, string origin) {
        var s = verdict.Settings;
        var site = verdict.Site != Guid.Empty && db.TryGet<ISite>(verdict.Site, out var found) ? found : null;
        var md = new StringBuilder("# ").Append(site?.Name ?? "Site").Append("\n\n");
        var summary = !string.IsNullOrWhiteSpace(s.AiSummary) ? s.AiSummary.Trim() : site?.MetaDescription?.Trim();
        if (!string.IsNullOrEmpty(summary)) md.Append("> ").Append(summary.Replace("\r\n", "\n").Replace("\n", "\n> ")).Append("\n\n");
        if (site == null) return md.ToString();
        var markdown = meta.IsOn(s, SiteMetaPart.MarkdownPages);
        var links = 0;
        foreach (var top in childrenOf(db, site.Id).Where(p => p.ShowInMenu)) {
            if (links >= MaxLinks) break;
            md.Append("## ").Append(NameOf(top)).Append("\n\n").Append(link(db, top, origin, markdown)).Append('\n');
            links++;
            foreach (var child in childrenOf(db, top.Id)) {
                if (links >= MaxLinks) break;
                md.Append(link(db, child, origin, markdown)).Append('\n');
                links++;
            }
            md.Append('\n');
        }
        return md.ToString().TrimEnd() + "\n";
    }

    /// <summary>
    /// For a request at a page's own address that asks for text/markdown before text/html: the page as Markdown. Null
    /// leaves the request to render the page.
    /// </summary>
    public static IResult? AnswerAccept(HttpContext http) {
        var accept = http.Request.Headers.Accept.ToString();
        if (!accept.Contains("text/markdown", StringComparison.OrdinalIgnoreCase)) return null;
        var html = accept.IndexOf("text/html", StringComparison.OrdinalIgnoreCase);
        if (html >= 0 && html < accept.IndexOf("text/markdown", StringComparison.OrdinalIgnoreCase)) return null;
        if (SiteIndexing.Of(http) is not { On: true } verdict) return null;
        var relatude = http.RequestServices.GetRequiredService<IRelatudeDB>();
        if (SiteMeta.Of(relatude.AdminDB) is not { } meta || !meta.IsOn(verdict.Settings, SiteMetaPart.MarkdownPages)) return null;
        var path = http.Request.Path.Value is null or "" or "/" ? "/" : http.Request.Path.Value;
        var made = markdownAt(http, path);
        return made == null ? null : SiteMetaFiles.Text(http, made, "text/markdown; charset=utf-8", vary: true);
    }
}
