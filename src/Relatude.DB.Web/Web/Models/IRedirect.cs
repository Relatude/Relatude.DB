using Relatude.DB.Common;
using Relatude.DB.Nodes;

namespace Relatude.DB.Web.Models;

/// <summary>How a redirect's address (<see cref="IName.Name"/>) is compared with a request's.</summary>
public enum RedirectMatch {
    /// <summary>The address itself: a path, with a query when it names one, compared without case.</summary>
    Exact = 0,
    /// <summary>A pattern: * is one part of a path, ** the rest of it, as in "/news/*/archive/**".</summary>
    Wildcard = 1,
    /// <summary>A regular expression over the path, and the query after a "?" when the request has one.</summary>
    Regex = 2,
}

/// <summary>What a redirect answers with.</summary>
public enum RedirectStatus {
    /// <summary>301, moved for good.</summary>
    Permanent = 301,
    /// <summary>302, moved for now.</summary>
    Found = 302,
    /// <summary>307, moved for now, the request's method kept.</summary>
    Temporary = 307,
    /// <summary>308, moved for good, the request's method kept.</summary>
    PermanentKeepMethod = 308,
    /// <summary>410, gone: no address to go to.</summary>
    Gone = 410,
}

/// <summary>Who made a redirect.</summary>
public enum RedirectOrigin {
    /// <summary>Made by hand.</summary>
    Manual = 0,
    /// <summary>Made by the site when a page's address changed (<see cref="RedirectOptions.Capture"/>).</summary>
    Auto = 1,
    /// <summary>Made by an import of many.</summary>
    Import = 2,
}

/// <summary>
/// An address that is no page's any more and where a request for it is sent (<see cref="Redirects"/>). Its
/// <see cref="IName.Name"/> is the address as written: a path ("/old/page"), a path with a query
/// ("/page.aspx?id=3"), an address with its host ("https://old.example.com/page"), or a pattern
/// (<see cref="Match"/>). It goes to a node (<see cref="ToNode"/>), whose address it follows from then on, or to an
/// address (<see cref="ToUrl"/>). A request is redirected only when its address is no page's, unless <see cref="Forced"/>.
/// </summary>
[Node(Id = "a6c916a5-02e6-251e-c13f-a3684d4f5bd3", HiddenInCms = true, NoPreview = true, NoCultures = true, NoRevisions = true,
    History = BoolValue.False, TextIndex = BoolValue.False, SemanticIndex = BoolValue.False, Icon = "lucide:corner-up-right",
    Title = "Redirect", Description = "An old address and where a request for it is sent",
    DefaultEditAccess = "FFFFFFFF-FFFF-FFFF-FFFF-FFFFFFFFFFFF")] // written by the site itself, and by whoever an editing system lets, as the server
public interface IRedirect : IItem {
    /// <summary>
    /// What a request is looked up by, made from the name, the site and the match when the redirect is written
    /// (<see cref="RedirectKeys"/>): never set by hand.
    /// </summary>
    [StringProperty(Indexed = true, NotFacet = true, ExcludeFromTextIndex = true)]
    string Key { get; set; }
    [IntegerProperty(Indexed = true)]
    RedirectMatch Match { get; set; }
    /// <summary>The site whose addresses it is one of; none for every site's. An address written with a host that is a site's domain is that site's.</summary>
    [GuidProperty(Indexed = true)]
    Guid Site { get; set; }
    /// <summary>The node to go to, at whatever address it has when asked for.</summary>
    [GuidProperty(Indexed = true)]
    Guid ToNode { get; set; }
    /// <summary>The language of the node's address, as a culture code; empty for the node's own.</summary>
    [StringProperty(ExcludeFromTextIndex = true)]
    string ToCulture { get; set; }
    /// <summary>
    /// The address to go to, when it goes to no node: a path of the site or a whole address. In a pattern's, $1, $2…
    /// are what its wildcards or groups matched.
    /// </summary>
    [StringProperty(ExcludeFromTextIndex = true)]
    string ToUrl { get; set; }
    [IntegerProperty(DefaultValue = (int)RedirectStatus.Permanent, Indexed = true)]
    RedirectStatus Status { get; set; }
    /// <summary>
    /// Addresses below it go below where it goes: with "/old" going to a page at "/new", "/old/a/b" goes to
    /// "/new/a/b" when that is a page. What makes one redirect enough for a section that moved.
    /// </summary>
    bool IncludeBelow { get; set; }
    /// <summary>Whether the request's query string goes with it.</summary>
    [BooleanProperty(DefaultValue = true)]
    bool KeepQuery { get; set; }
    /// <summary>Redirects even when the address is a page's or a file's.</summary>
    [BooleanProperty(Indexed = true)]
    bool Forced { get; set; }
    [BooleanProperty(Indexed = true)]
    bool Disabled { get; set; }
    [IntegerProperty(Indexed = true)]
    RedirectOrigin Origin { get; set; }
    /// <summary>The import it came with.</summary>
    [StringProperty(Indexed = true, ExcludeFromTextIndex = true)]
    string Batch { get; set; }
    /// <summary>Among patterns that match, the highest goes first.</summary>
    int Priority { get; set; }
    [StringProperty(StringType = Relatude.DB.Datamodels.Properties.StringValueType.MultiLineText, TextLines = 2, ExcludeFromTextIndex = true)]
    string Note { get; set; }
}
