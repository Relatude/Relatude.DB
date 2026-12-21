using Relatude.DB.Common;
using Relatude.DB.Datamodels.Properties;
using Relatude.DB.Nodes;

namespace Relatude.DB.Web.Models;

/// <summary>
/// How a site is found by search engines and AI, one node per site (<see cref="SiteMeta"/>): whether it is indexed,
/// what its robots.txt, sitemap, llms.txt and icons say, the tags its pages' heads get, and HTML of its own for every
/// page. No page, language or versions: an editing interface shows it as a form. What needs a language is the site
/// page's own: its name, meta title and meta description.
/// </summary>
[Node(Id = "61a62a4a-a080-c34b-f26b-028eab6980b8", HiddenInCms = true, NoPreview = true, NoCultures = true, NoRevisions = true,
    TextIndex = BoolValue.False, SemanticIndex = BoolValue.False, Icon = "lucide:radar",
    Title = "Meta", Description = "How a site is found by search engines and AI",
    DefaultEditAccess = "FFFFFFFF-FFFF-FFFF-FFFF-FFFFFFFFFFFF")] // an administrator's; a node may name its site's administrators as its own edit group
public interface ISiteMeta : IItem {
    /// <summary>The site these are the settings of.</summary>
    [GuidProperty(Indexed = true)]
    Guid Site { get; set; }

    /// <summary>Off: none of it for the site, whatever the other switches say.</summary>
    [BooleanProperty(DefaultValue = true, Title = "On for this site")]
    bool Enabled { get; set; }
    [BooleanProperty(DefaultValue = true, Title = "Serve robots.txt")]
    bool RobotsTxt { get; set; }
    [BooleanProperty(DefaultValue = true, Title = "Serve the sitemap")]
    bool Sitemap { get; set; }
    /// <summary>The X-Robots-Tag header on every answer of a site that is not indexed.</summary>
    [BooleanProperty(DefaultValue = true, Title = "Say noindex in the headers when not indexed")]
    bool RobotsHeader { get; set; }
    /// <summary>Tags a page's head lacks (canonical, robots, Open Graph, structured data, icons) are added as it is written.</summary>
    [BooleanProperty(DefaultValue = true, Title = "Add head tags")]
    bool AddHeadTags { get; set; }
    [BooleanProperty(DefaultValue = true, Title = "Serve the icons and the manifest")]
    bool Icons { get; set; }
    [BooleanProperty(DefaultValue = true, Title = "Serve llms.txt")]
    bool LlmsTxt { get; set; }
    /// <summary>A page's text as Markdown, at its address with .md, or for a request asking for text/markdown.</summary>
    [BooleanProperty(DefaultValue = true, Title = "Pages as Markdown")]
    bool MarkdownPages { get; set; }

    /// <summary>Off: search engines are told not to index the site anywhere.</summary>
    [BooleanProperty(DefaultValue = true, Title = "Allow indexing")]
    bool AllowIndexing { get; set; }
    /// <summary>A page's title in its head: {page} is the page's, {site} the site's.</summary>
    [StringProperty(DefaultValue = "{page} | {site}", Title = "Title template", ExcludeFromTextIndex = true)]
    string TitleTemplate { get; set; }
    /// <summary>Lines added to robots.txt as they are.</summary>
    [StringProperty(StringType = StringValueType.MultiLineText, TextLines = 4, Title = "More in robots.txt", ExcludeFromTextIndex = true,
        WriteAccess = "FFFFFFFF-FFFF-FFFF-FFFF-FFFFFFFFFFFF")]
    string RobotsExtra { get; set; }
    /// <summary>The organization the site is of, in its structured data; empty for the site's name.</summary>
    [StringProperty(Title = "Organization", ExcludeFromTextIndex = true)]
    string OrganizationName { get; set; }
    [FileProperty(Title = "Organization logo", ExcludeFromTextIndex = true, ImageMetaAnalysis = BoolValue.False, ImageCropModeAnalysis = BoolValue.False, FileTextIndexing = BoolValue.False)]
    FileValue OrganizationLogo { get; set; }
    /// <summary>Addresses of the organization's profiles elsewhere, a line each.</summary>
    [StringArrayProperty(Title = "Profiles elsewhere", ExcludeFromTextIndex = true)]
    string[] SameAs { get; set; }

    /// <summary>Crawlers that gather text to train AI models are disallowed in robots.txt.</summary>
    [BooleanProperty(Title = "Block AI training")]
    bool BlockAiTraining { get; set; }
    /// <summary>Crawlers that fetch pages for AI answers and AI search are disallowed in robots.txt.</summary>
    [BooleanProperty(Title = "Block AI search")]
    bool BlockAiSearch { get; set; }
    /// <summary>A Content-Signal line in robots.txt, saying the same as the two switches above.</summary>
    [BooleanProperty(Title = "Content-Signal in robots.txt")]
    bool ContentSignal { get; set; }
    /// <summary>What llms.txt says the site is; empty for the site's description.</summary>
    [StringProperty(StringType = StringValueType.MultiLineText, TextLines = 4, Title = "Summary for AI", ExcludeFromTextIndex = true)]
    string AiSummary { get; set; }

    /// <summary>The site's icon: an SVG, or a PNG of 512 pixels or more.</summary>
    [FileProperty(Title = "Icon", ExcludeFromTextIndex = true, ImageMetaAnalysis = BoolValue.False, ImageCropModeAnalysis = BoolValue.False, FileTextIndexing = BoolValue.False)]
    FileValue Icon { get; set; }
    /// <summary>The icon as a PNG, for an icon that is an SVG: the sizes are made of it. An editing interface makes it.</summary>
    [FileProperty(Title = "Icon as a PNG", ExcludeFromTextIndex = true, ImageMetaAnalysis = BoolValue.False, ImageCropModeAnalysis = BoolValue.False, FileTextIndexing = BoolValue.False)]
    FileValue IconPng { get; set; }
    [StringProperty(Title = "Theme colour", ExcludeFromTextIndex = true)]
    string ThemeColor { get; set; }
    [StringProperty(Title = "Theme colour, dark", ExcludeFromTextIndex = true)]
    string ThemeColorDark { get; set; }
    /// <summary>The name under the icon on a phone's home screen; empty for the site's name.</summary>
    [StringProperty(Title = "Short name", ExcludeFromTextIndex = true)]
    string ShortName { get; set; }
    /// <summary>The picture a page is shared with when it has none of its own.</summary>
    [FileProperty(Title = "Sharing image", ExcludeFromTextIndex = true, ImageCropModeAnalysis = BoolValue.False, FileTextIndexing = BoolValue.False)]
    FileValue SharingImage { get; set; }

    /// <summary>HTML added to every page's head.</summary>
    [StringProperty(StringType = StringValueType.Code, TextLines = 6, Title = "HTML in the head", ExcludeFromTextIndex = true,
        WriteAccess = "FFFFFFFF-FFFF-FFFF-FFFF-FFFFFFFFFFFF")]
    string HeadHtml { get; set; }
    /// <summary>HTML added at the start of every page's body.</summary>
    [StringProperty(StringType = StringValueType.Code, TextLines = 6, Title = "HTML at the start of the body", ExcludeFromTextIndex = true,
        WriteAccess = "FFFFFFFF-FFFF-FFFF-FFFF-FFFFFFFFFFFF")]
    string BodyStartHtml { get; set; }
    /// <summary>HTML added at the end of every page's body.</summary>
    [StringProperty(StringType = StringValueType.Code, TextLines = 6, Title = "HTML at the end of the body", ExcludeFromTextIndex = true,
        WriteAccess = "FFFFFFFF-FFFF-FFFF-FFFF-FFFFFFFFFFFF")]
    string BodyEndHtml { get; set; }
    /// <summary>/.well-known/security.txt as it is (RFC 9116); empty for none.</summary>
    [StringProperty(StringType = StringValueType.MultiLineText, TextLines = 6, Title = "security.txt", ExcludeFromTextIndex = true,
        WriteAccess = "FFFFFFFF-FFFF-FFFF-FFFF-FFFFFFFFFFFF")]
    string SecurityTxt { get; set; }
    /// <summary>Pages published, changed or taken down are told to IndexNow, which passes them on to Bing, Yandex and others.</summary>
    [BooleanProperty(Title = "Tell IndexNow of changes")]
    bool IndexNow { get; set; }
}
