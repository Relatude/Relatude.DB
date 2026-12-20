using Relatude.DB.NodeServer;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Relatude.DB.Common;
using Relatude.DB.Datamodels;
using Relatude.DB.Datamodels.Properties;
using Relatude.DB.FileConversion;
using Relatude.DB.Nodes;
using Relatude.DB.Web.Html;
using Relatude.DB.Web.Models;

namespace Relatude.DB.Web;

/// <summary>The kinds of tag a page's head may hold, to say which a page has already and which are added.</summary>
[Flags]
public enum HeadTags {
    None = 0,
    Title = 1,
    Description = 2,
    Canonical = 4,
    Robots = 8,
    OpenGraph = 16,
    Twitter = 32,
    JsonLd = 64,
    Icons = 128,
    Manifest = 256,
    ThemeColor = 512,
    Alternates = 1024,
    Markdown = 2048,
    All = 4095,
}

/// <summary>A language version of a page: its language code and its address.</summary>
public sealed record HeadAlternate(string Language, string Url);

/// <summary>An icon a page's head links to.</summary>
public sealed record HeadIcon(string Rel, string Url, string Type, string? Sizes = null);

/// <summary>
/// What a page's head says, worked out once a request from what the request read already (<see cref="Of"/>): its title,
/// description, canonical address, robots, language versions, Open Graph, structured data, icons and manifest, and the
/// site's own head HTML. <see cref="Html"/> writes the tags a page lacks.
/// </summary>
public sealed class PageHead {
    public string? Title { get; init; }
    public string? Description { get; init; }
    public string? Canonical { get; init; }
    public string? Robots { get; init; }
    public IReadOnlyList<HeadAlternate> Alternates { get; init; } = [];
    public string? SiteName { get; init; }
    public string? Locale { get; init; }
    public string OpenGraphType { get; init; } = "website";
    public string? Image { get; init; }
    public int ImageWidth { get; init; }
    public int ImageHeight { get; init; }
    public string? ImageAlt { get; init; }
    public string? JsonLd { get; init; }
    public string? Markdown { get; init; }
    public IReadOnlyList<HeadIcon> Icons { get; init; } = [];
    public string? Manifest { get; init; }
    public string? ThemeColor { get; init; }
    public string? ThemeColorDark { get; init; }
    /// <summary>The site's own head HTML, always added.</summary>
    public string? CustomHead { get; init; }
    /// <summary>Whether the page is the site's start page.</summary>
    public bool IsStart { get; init; }

    static readonly object key = new(), placedKey = new();

    /// <summary>
    /// The head of the request's page, once a request; null when Meta is off for the site or the database is not open.
    /// <paramref name="placed"/>: for a layout that places the tags itself, which writes them whatever the site's
    /// <see cref="ISiteMeta.AddHeadTags"/> says.
    /// </summary>
    public static PageHead? Of(HttpContext http, bool placed = false) {
        var k = placed ? placedKey : key;
        if (http.Items.TryGetValue(k, out var known)) return known as PageHead;
        PageHead? head = null;
        try { head = work(http, placed); } catch { }
        http.Items[k] = head;
        return head;
    }

    static PageHead? work(HttpContext http, bool placed) {
        if (SiteIndexing.Of(http) is not { On: true } verdict) return null;
        var current = http.RequestServices.GetRequiredService<RelatudeRequest>();
        var meta = SiteMeta.Of(current.AdminDB)!;
        var origin = SiteMetaFiles.OriginOf(http.Request);
        var isStart = current.StartPage?.Page != null;
        return For(current.VisitorDB, current.Node as IPage, verdict, meta, origin, current.CultureCode, isStart, placed);
    }

    /// <summary>
    /// The head of a page read as the visitor reads it; with no page, what every page of the site gets (robots, icons,
    /// the site's own HTML). <paramref name="origin"/> is put before addresses the store gives as paths.
    /// </summary>
    public static PageHead For(NodeStore visitor, IPage? page, IndexVerdict verdict, SiteMeta meta, string origin, string? culture, bool isStart, bool placed = false) {
        var s = verdict.Settings;
        string abs(string url) => url.StartsWith('/') ? origin + url : url;
        var site = verdict.Site != Guid.Empty && visitor.TryGet<ISite>(verdict.Site, out var found) ? found : null;
        var siteName = site?.Name ?? "";
        var heads = placed ? meta.Options.Allows(SiteMetaPart.HeadTags) && s.Enabled : meta.IsOn(s, SiteMetaPart.HeadTags);
        var icons = meta.IsOn(s, SiteMetaPart.Icons) ? SiteIcons.LinksOf(s) : [];
        var custom = meta.IsOn(s, SiteMetaPart.CustomHtml) && !string.IsNullOrWhiteSpace(s.HeadHtml) ? s.HeadHtml : null;
        var robots = !verdict.Indexed ? "noindex, nofollow" : page?.HideFromSearch == true ? "noindex" : null;
        if (page == null || !heads) {
            return new PageHead {
                Robots = robots, Icons = icons, CustomHead = custom, SiteName = siteName,
                Manifest = icons.Count > 0 ? "/manifest.webmanifest" : null,
                ThemeColor = nullIfEmpty(s.ThemeColor), ThemeColorDark = nullIfEmpty(s.ThemeColorDark),
            };
        }
        var own = nullIfEmpty(page.MetaTitle) ?? page.Name;
        var title = TitleOf(own, siteName, s.TitleTemplate, isStart);
        var description = nullIfEmpty(page.MetaDescription) ?? TextOf(visitor, page.Id, 155) ?? nullIfEmpty(site?.MetaDescription);
        string? canonical = null;
        try { canonical = isStart ? origin + "/" : abs(visitor.GetUrl(page, absolute: true)); } catch { }
        var alternates = new List<HeadAlternate>();
        if (Sitemaps.Of(visitor) is { } sitemaps) {
            var versions = sitemaps.VersionsOf(page.Id);
            if (versions.Count > 1) foreach (var v in versions) if (v.Culture != null) alternates.Add(new(v.Culture, abs(v.Url)));
        }
        var image = SharingImageOf(visitor, page, s);
        string? imageUrl = null;
        int width = 0, height = 0;
        if (image != null) {
            try {
                imageUrl = abs(visitor.GetUrl(image, new FileAdjustmentImage { Width = 1200, Height = 630, CropMode = ImageCropMode.Fill, RequestedFormat = FileFormat.Jpeg }, absolute: true));
                (width, height) = (1200, 630);
            } catch { }
        }
        var markdown = meta.IsOn(s, SiteMetaPart.MarkdownPages) && canonical != null && !isStart && page.HideFromSearch == false && verdict.Indexed
            ? SiteMarkdown.MarkdownAddressOf(canonical) : null;
        return new PageHead {
            Title = title, Description = description, Canonical = canonical, Robots = robots, Alternates = alternates,
            SiteName = siteName, Locale = culture?.Replace('-', '_'), OpenGraphType = isStart ? "website" : "article",
            Image = imageUrl, ImageWidth = width, ImageHeight = height, ImageAlt = image?.GetMeta()?.Description,
            JsonLd = jsonLd(visitor, page, site, s, canonical, title, description, origin, isStart, imageUrl),
            Markdown = markdown, Icons = icons, Manifest = icons.Count > 0 ? "/manifest.webmanifest" : null,
            ThemeColor = nullIfEmpty(s.ThemeColor), ThemeColorDark = nullIfEmpty(s.ThemeColorDark), CustomHead = custom, IsStart = isStart,
        };
    }

    /// <summary>The template a title goes through where a site says none.</summary>
    public const string DefaultTitleTemplate = "{page} | {site}";

    /// <summary>
    /// A page's title as search engines get it: its own through the site's template, but the start page's, a site
    /// with no name and a page named as its site keep their own.
    /// </summary>
    public static string TitleOf(string? own, string? siteName, string? template, bool isStart) {
        own ??= "";
        if (isStart || string.IsNullOrEmpty(siteName) || own == siteName) return own;
        return (nullIfEmpty(template) ?? DefaultTitleTemplate).Replace("{page}", own).Replace("{site}", siteName);
    }

    /// <summary>When the version the store reads of a node was made and last changed; null when it reads none.</summary>
    public static (DateTime Created, DateTime Changed)? TimesOf(NodeStore db, Guid node) =>
        db.Datastore.TryGet(node, out var data, db.QueryContext) ? (data.CreatedUtc, data.ChangedUtc) : null;

    static string? nullIfEmpty(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    /// <summary>The picture a page is shared with: its own sharing image, else its first picture, else the site's. An SVG is passed over.</summary>
    public static FileValue? SharingImageOf(NodeStore db, IPage page, ISiteMeta settings) {
        static bool usable(FileValue? f) => f is { IsEmpty: false } && f.FileType == FileType.Image && f.Format != FileFormat.Svg;
        if (usable(page.SharingImage)) return page.SharingImage;
        if (db.Datastore.TryGet(page.Id, out var data, db.QueryContext) && db.Datamodel.NodeTypes.TryGetValue(data.NodeType, out var type)) {
            foreach (var property in type.AllProperties.Values) {
                if (property is not FilePropertyModel || !data.TryGetValue(property.Id, out var value) || value is not FileValue file || !usable(file)) continue;
                if (property.CodeName == nameof(IPage.SharingImage)) continue;
                return db.Get<IPage>(page.Id) is { } typed ? fileOf(db, typed, property) ?? file : file;
            }
        }
        return usable(settings.SharingImage) ? settings.SharingImage : null;
    }

    // a file value read through the typed node, so it carries the path the store gives its address by
    static FileValue? fileOf(NodeStore db, object node, PropertyModel property) =>
        node.GetType().GetProperty(property.CodeName)?.GetValue(node) as FileValue;

    /// <summary>The first prose of a page as text, cut at a word near <paramref name="max"/> characters: what a description falls back to.</summary>
    public static string? TextOf(NodeStore db, Guid page, int max) {
        if (!db.Datastore.TryGet(page, out var data, db.QueryContext) || !db.Datamodel.NodeTypes.TryGetValue(data.NodeType, out var type)) return null;
        foreach (var property in type.AllProperties.Values) {
            if (property is not StringPropertyModel text || property.CodeName is nameof(IPage.MetaTitle) or nameof(IPage.MetaDescription)) continue;
            if (text.StringType is not (StringValueType.HTML or StringValueType.Markdown or StringValueType.MultiLineText)) continue;
            if (!data.TryGetValue(property.Id, out var value) || value is not string s || string.IsNullOrWhiteSpace(s)) continue;
            var plain = text.StringType == StringValueType.HTML ? HtmlRewriter.ToText(s.Length > max * 20 ? s[..(max * 20)] : s) : s.Trim();
            plain = string.Join(' ', plain.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
            if (plain.Length == 0) continue;
            return Cut(plain, max);
        }
        return null;
    }

    /// <summary>Text cut at the last word before <paramref name="max"/> characters, with an ellipsis.</summary>
    public static string Cut(string text, int max) {
        if (text.Length <= max) return text;
        var at = text.LastIndexOf(' ', max - 1);
        return text[..(at > max / 2 ? at : max - 1)].TrimEnd(',', ';', ':', ' ') + "…";
    }

    static string? jsonLd(NodeStore db, IPage page, ISite? site, ISiteMeta s, string? canonical, string? title, string? description, string origin, bool isStart, string? image) {
        var graph = new JsonArray();
        var siteName = site?.Name ?? "";
        var orgName = nullIfEmpty(s.OrganizationName) ?? siteName;
        var websiteId = origin + "/#website";
        var orgId = origin + "/#organization";
        if (isStart) {
            graph.Add(new JsonObject {
                ["@type"] = "WebSite", ["@id"] = websiteId, ["url"] = origin + "/", ["name"] = siteName,
                ["publisher"] = new JsonObject { ["@id"] = orgId },
            });
            var org = new JsonObject { ["@type"] = "Organization", ["@id"] = orgId, ["name"] = orgName, ["url"] = origin + "/" };
            var logo = s.OrganizationLogo is { IsEmpty: false } l ? l : s.Icon is { IsEmpty: false } i && i.Format != FileFormat.Svg ? i : s.IconPng;
            if (logo is { IsEmpty: false }) {
                try {
                    var url = db.GetUrl(logo, absolute: true);
                    org["logo"] = url.StartsWith('/') ? origin + url : url;
                } catch { }
            }
            var sameAs = (s.SameAs ?? []).Where(a => Uri.TryCreate(a, UriKind.Absolute, out var u) && u.Scheme is "http" or "https").ToArray();
            if (sameAs.Length > 0) org["sameAs"] = new JsonArray([.. sameAs.Select(a => (JsonNode)a)]);
            graph.Add(org);
        }
        var webPage = new JsonObject {
            ["@type"] = "WebPage", ["@id"] = (canonical ?? origin + "/") + "#webpage", ["url"] = canonical, ["name"] = title,
            ["isPartOf"] = new JsonObject { ["@id"] = websiteId },
        };
        if (description != null) webPage["description"] = description;
        if (image != null) webPage["primaryImageOfPage"] = image;
        if (TimesOf(db, page.Id) is var (created, changed)) {
            if (created > DateTime.MinValue) webPage["datePublished"] = created.ToString("yyyy-MM-ddTHH:mm:ssZ");
            if (changed > DateTime.MinValue) webPage["dateModified"] = changed.ToString("yyyy-MM-ddTHH:mm:ssZ");
        }
        graph.Add(webPage);
        if (!isStart && site != null && breadcrumbs(db, page, site, origin) is { Count: > 1 } crumbs) {
            var items = new JsonArray();
            for (var i = 0; i < crumbs.Count; i++) items.Add(new JsonObject { ["@type"] = "ListItem", ["position"] = i + 1, ["name"] = crumbs[i].Name, ["item"] = crumbs[i].Url });
            graph.Add(new JsonObject { ["@type"] = "BreadcrumbList", ["itemListElement"] = items });
        }
        var doc = new JsonObject { ["@context"] = "https://schema.org", ["@graph"] = graph };
        // escaped, so a value can never end the script it is in
        return doc.ToJsonString(new JsonSerializerOptions { WriteIndented = false }).Replace("</", "<\\/");
    }

    static List<(string Name, string Url)> breadcrumbs(NodeStore db, IPage page, ISite site, string origin) {
        var tree = db.Mapper.GetRelationId<RTree>();
        var path = new List<(string, string)>();
        var current = page.Id;
        for (var depth = 0; depth < 32 && current != Guid.Empty; depth++) {
            if (!db.TryGet<IPage>(current, out var node)) break;
            string url;
            if (current == site.Id) url = origin + "/";
            else {
                try { url = db.GetUrl(node, absolute: true); } catch { break; }
                if (url.StartsWith('/')) url = origin + url;
            }
            path.Add((node.Name, url));
            if (current == site.Id) break;
            current = db.Datastore.GetAllRelatedNodeIdsFromRelationId(tree, current, true).FirstOrDefault();
        }
        path.Reverse();
        return path;
    }

    /// <summary>The head's tags as HTML, leaving out the kinds <paramref name="present"/> says the page has, and the site's own head HTML last.</summary>
    public string Html(HeadTags present = HeadTags.None) {
        var html = new StringBuilder();
        static string e(string? v) => HtmlEntities.Encode(v ?? "");
        bool add(HeadTags tag) => !present.HasFlag(tag);
        if (Title != null && add(HeadTags.Title)) html.Append("<title>").Append(e(Title)).Append("</title>\n");
        if (Description != null && add(HeadTags.Description)) html.Append("<meta name=\"description\" content=\"").Append(e(Description)).Append("\">\n");
        if (Canonical != null && add(HeadTags.Canonical)) html.Append("<link rel=\"canonical\" href=\"").Append(e(Canonical)).Append("\">\n");
        if (Robots != null && add(HeadTags.Robots)) html.Append("<meta name=\"robots\" content=\"").Append(e(Robots)).Append("\">\n");
        if (Alternates.Count > 0 && add(HeadTags.Alternates)) {
            foreach (var a in Alternates) html.Append("<link rel=\"alternate\" hreflang=\"").Append(e(a.Language)).Append("\" href=\"").Append(e(a.Url)).Append("\">\n");
        }
        if (Title != null && add(HeadTags.OpenGraph)) {
            void og(string property, string? value) {
                if (!string.IsNullOrEmpty(value)) html.Append("<meta property=\"").Append(property).Append("\" content=\"").Append(e(value)).Append("\">\n");
            }
            og("og:type", OpenGraphType);
            og("og:title", Title);
            og("og:description", Description);
            og("og:url", Canonical);
            og("og:site_name", SiteName);
            og("og:locale", Locale);
            og("og:image", Image);
            if (Image != null) {
                og("og:image:width", ImageWidth.ToString());
                og("og:image:height", ImageHeight.ToString());
                og("og:image:alt", ImageAlt);
            }
        }
        if (Title != null && add(HeadTags.Twitter)) html.Append("<meta name=\"twitter:card\" content=\"").Append(Image != null ? "summary_large_image" : "summary").Append("\">\n");
        if (JsonLd != null && add(HeadTags.JsonLd)) html.Append("<script type=\"application/ld+json\">").Append(JsonLd).Append("</script>\n");
        if (Markdown != null && add(HeadTags.Markdown)) html.Append("<link rel=\"alternate\" type=\"text/markdown\" href=\"").Append(e(Markdown)).Append("\">\n");
        if (Icons.Count > 0 && add(HeadTags.Icons)) {
            foreach (var i in Icons) {
                html.Append("<link rel=\"").Append(i.Rel).Append("\" href=\"").Append(e(i.Url)).Append("\" type=\"").Append(i.Type).Append('"');
                if (i.Sizes != null) html.Append(" sizes=\"").Append(i.Sizes).Append('"');
                html.Append(">\n");
            }
        }
        if (Manifest != null && add(HeadTags.Manifest)) html.Append("<link rel=\"manifest\" href=\"").Append(e(Manifest)).Append("\">\n");
        if (ThemeColor != null && add(HeadTags.ThemeColor)) {
            if (ThemeColorDark != null) {
                html.Append("<meta name=\"theme-color\" content=\"").Append(e(ThemeColor)).Append("\" media=\"(prefers-color-scheme: light)\">\n");
                html.Append("<meta name=\"theme-color\" content=\"").Append(e(ThemeColorDark)).Append("\" media=\"(prefers-color-scheme: dark)\">\n");
            } else html.Append("<meta name=\"theme-color\" content=\"").Append(e(ThemeColor)).Append("\">\n");
        }
        if (CustomHead != null) html.Append(CustomHead.Trim()).Append('\n');
        return html.ToString();
    }

    /// <summary>The kinds of tag a head already holds, read from its HTML (from &lt;head&gt; to &lt;/head&gt;, or as much of it as there is).</summary>
    public static HeadTags Present(ReadOnlySpan<char> head) {
        var found = HeadTags.None;
        var reader = new HtmlReader(head);
        while (reader.Read()) {
            if (reader.Kind != HtmlTokenKind.StartTag) continue;
            var name = reader.Name;
            if (name.Equals("title", StringComparison.OrdinalIgnoreCase)) { found |= HeadTags.Title; continue; }
            string? rel = null, metaName = null, property = null, type = null, hreflang = null;
            foreach (var a in reader.Attributes) {
                if (a.Name.Equals("rel", StringComparison.OrdinalIgnoreCase)) rel = a.Value.ToString().ToLowerInvariant();
                else if (a.Name.Equals("name", StringComparison.OrdinalIgnoreCase)) metaName = a.Value.ToString().ToLowerInvariant();
                else if (a.Name.Equals("property", StringComparison.OrdinalIgnoreCase)) property = a.Value.ToString().ToLowerInvariant();
                else if (a.Name.Equals("type", StringComparison.OrdinalIgnoreCase)) type = a.Value.ToString().ToLowerInvariant();
                else if (a.Name.Equals("hreflang", StringComparison.OrdinalIgnoreCase)) hreflang = a.Value.ToString();
            }
            if (name.Equals("meta", StringComparison.OrdinalIgnoreCase)) {
                if (metaName == "description") found |= HeadTags.Description;
                else if (metaName == "robots") found |= HeadTags.Robots;
                else if (metaName == "theme-color") found |= HeadTags.ThemeColor;
                else if (metaName?.StartsWith("twitter:") == true) found |= HeadTags.Twitter;
                if (property?.StartsWith("og:") == true) found |= HeadTags.OpenGraph;
            } else if (name.Equals("link", StringComparison.OrdinalIgnoreCase) && rel != null) {
                if (rel == "canonical") found |= HeadTags.Canonical;
                else if (rel == "manifest") found |= HeadTags.Manifest;
                else if (rel.Contains("icon")) found |= HeadTags.Icons;
                else if (rel == "alternate" && hreflang != null) found |= HeadTags.Alternates;
                else if (rel == "alternate" && type == "text/markdown") found |= HeadTags.Markdown;
            } else if (name.Equals("script", StringComparison.OrdinalIgnoreCase) && type == "application/ld+json") found |= HeadTags.JsonLd;
        }
        return found;
    }
}
