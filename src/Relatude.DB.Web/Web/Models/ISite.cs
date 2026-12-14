using Relatude.DB.Native.Models;
using Relatude.DB.Nodes;

namespace Relatude.DB.Web.Models;
/// <summary>
/// A site: a page at the top of the page tree (<see cref="RTree"/>) and a collection (<see cref="ISystemCollection"/>)
/// the content of its tree is in, which names the cultures it is in. An editing system may relate a site to its own
/// types from their side. Its domains and start page decide what a request for "/" shows (<see cref="StartPages"/>).
/// </summary>
// the id the engine derived from the full name, pinned so a rename or move keeps the data
[Node(Id = "e7967e8e-8f25-f248-8d38-1b3aa364bfd0")]
[FormerName("Relatude.DB.CMS.Models.ISite")]
public interface ISite : ISystemCollection, IPage {
    /// <summary>The page "/" shows on the site's domains. None: the site page itself.</summary>
    Reference<IPage> StartPage { get; set; }
    /// <summary>The domain the site is at. A request for "/" at one of its other domains is sent here.</summary>
    RSitePrimaryDomain.PrimaryDomain PrimaryDomain { get; set; }
    /// <summary>Other domains of the site, whose "/" is sent on to the primary domain.</summary>
    RSiteSecondaryDomains.SecondaryDomains SecondaryDomains { get; set; }
    /// <summary>The design file, by its path from the top of the design library, an HTML editor shows the site's content with.</summary>
    [StringProperty(Title = "HTML editor style sheet", ExcludeFromTextIndex = true)]
    string HtmlEditorStylesheet { get; set; }
    /// <summary>Language codes ("de", "fr") a video player offers subtitles in besides the site's own languages.</summary>
    [StringArrayProperty(Title = "Subtitle languages", ExcludeFromTextIndex = true)]
    string[] SubtitleLanguages { get; set; }
}
