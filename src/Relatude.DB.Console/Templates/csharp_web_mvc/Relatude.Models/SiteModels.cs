using Relatude.DB.Datamodels.Properties;
using Relatude.DB.Nodes;
using Relatude.DB.Web.Models;

namespace __NAMESPACE__.Relatude.Models;

/// <summary>The home page: the site itself, at the top of the page tree, answering at "/".</summary>
[Node(Title = "Site", Description = "The home page, with the site's pages below it.",
    TextIndex = BoolValue.True)] // a site is a collection too, and the text of those is not searched by default
public interface IHomePage : ISite {
    string Headline { get; set; }
    [StringProperty(StringType = StringValueType.MultiLineText)]
    string Intro { get; set; }
}

/// <summary>A page of text anywhere below the home page.</summary>
[Node(Title = "Page", Description = "A page with an intro and a body.")]
public interface ITextPage : IPage {
    [StringProperty(StringType = StringValueType.MultiLineText)]
    string Intro { get; set; }
    [StringProperty(StringType = StringValueType.HTML)]
    string Body { get; set; }
}
