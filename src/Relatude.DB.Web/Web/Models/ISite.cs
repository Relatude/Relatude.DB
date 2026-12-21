using Relatude.DB.Datamodels.Properties;
using Relatude.DB.Native.Models;
using Relatude.DB.Nodes;

namespace Relatude.DB.Web.Models;
/// <summary>
/// A site: a page at the top of the page tree (<see cref="RTree"/>) and a collection (<see cref="ISystemCollection"/>)
/// the content of its tree is in, which names the cultures it is in. An editing system may relate a site to its own
/// types from their side. Its domains and start page decide what a request for "/" shows (<see cref="StartPages"/>).
/// The page itself is content, its editors' to change; the settings below are written by administrators alone (their
/// write access), which an editing system does for a site's own administrators once it has checked who asks.
/// </summary>
// the id the engine derived from the full name, pinned so a rename or move keeps the data
[Node(Id = "e7967e8e-8f25-f248-8d38-1b3aa364bfd0")]
[FormerName("Relatude.DB.CMS.Models.ISite")]
public interface ISite : ISystemCollection, IPage {
    /// <summary>The page "/" shows on the site's domains. None: the site page itself.</summary>
    [ReferenceProperty(WriteAccess = "FFFFFFFF-FFFF-FFFF-FFFF-FFFFFFFFFFFF")]
    Reference<IPage> StartPage { get; set; }
    /// <summary>The domain the site is at. A request for "/" at one of its other domains is sent here.</summary>
    RSitePrimaryDomain.PrimaryDomain PrimaryDomain { get; set; }
    /// <summary>Other domains of the site, whose "/" is sent on to the primary domain.</summary>
    RSiteSecondaryDomains.SecondaryDomains SecondaryDomains { get; set; }
    /// <summary>The design file, by its path from the top of the design library, an HTML editor shows the site's content with.</summary>
    [StringProperty(Title = "HTML editor style sheet", ExcludeFromTextIndex = true, WriteAccess = "FFFFFFFF-FFFF-FFFF-FFFF-FFFFFFFFFFFF")]
    string HtmlEditorStylesheet { get; set; }
    /// <summary>
    /// A folder of the design library, by its path from the library's top ("sites/norway"), holding the design files
    /// that are the site's own. A system that renders with design files, Relatude.CMS's templates, looks there first
    /// for a file a template names, and then from the library's top, so a site replaces one file and shares the rest.
    /// </summary>
    [StringProperty(Title = "Design folder", ExcludeFromTextIndex = true, WriteAccess = "FFFFFFFF-FFFF-FFFF-FFFF-FFFFFFFFFFFF")]
    string DesignFolder { get; set; }
    /// <summary>Language codes ("de", "fr") a video player offers subtitles in besides the site's own languages.</summary>
    [StringArrayProperty(Title = "Subtitle languages", ExcludeFromTextIndex = true)]
    string[] SubtitleLanguages { get; set; }
    /// <summary>
    /// The user group that administers the site: its settings, and who is in its two groups. None: the installation's
    /// administrators alone. Web only keeps it; an editing system, such as Relatude.CMS, goes by it.
    /// </summary>
    [GuidProperty(GuidType = GuidValueType.UserGroup, Title = "Administrators", WriteAccess = "FFFFFFFF-FFFF-FFFF-FFFF-FFFFFFFFFFFF")]
    Guid Administrators { get; set; }
    /// <summary>
    /// The user group that works in the site's content. None: everyone the installation lets. What the group may do is
    /// what the site, as a collection, names it for (<see cref="ISystemCollection.DefaultEditAccess"/> and the three beside it).
    /// </summary>
    [GuidProperty(GuidType = GuidValueType.UserGroup, Title = "Editors", WriteAccess = "FFFFFFFF-FFFF-FFFF-FFFF-FFFFFFFFFFFF")]
    Guid Editors { get; set; }
}
