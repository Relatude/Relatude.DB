using Relatude.DB.Datamodels.Properties;
using Relatude.DB.Nodes;

namespace Relatude.DB.Web.Models;

/// <summary>
/// A way to render pages. A page uses the template it refers to (<see cref="IPage.Template"/>), or the template
/// that lists its node type most directly. The subtypes say themselves what renders them; a plain ITemplate is
/// rendered only by a selector.
/// </summary>
[Node(Id = "ef56b0c2-92b0-44d0-8f2b-93b1d0b86c53", HiddenInCms = true, Icon = "fluent-color:content-view-24", Abstract = true)]
[FormerName("Relatude.DB.CMS.Models.ITemplate")]
public interface ITemplate : IItem {
    /// <summary>The node types the template is for; a type's subtypes are included. Empty: every type, as the last choice.</summary>
    [GuidArrayProperty(GuidType = GuidValueType.NodeType)]
    Guid[] NodeTypes { get; set; }
    /// <summary>
    /// The sites the template is for. Empty: every site. Of templates equally close to a page's type, one that names
    /// the page's site is chosen before one that names none.
    /// </summary>
    References<ISite> Sites { get; set; }
}

/// <summary>Rendered by RelatudeContentController with this view and the page as its model.</summary>
[Node(Id = "78f7a97e-0044-6bdc-1bf2-39ed01e11abe")]
[FormerName("Relatude.DB.CMS.Models.IRazorViewTemplate")]
public interface IRazorViewTemplate : ITemplate {
    /// <summary>A view name found the MVC way, or a path such as ~/Views/Pages/Article.cshtml.</summary>
    string ViewName { get; set; }
}

/// <summary>Rendered by an action of a conventionally routed controller.</summary>
[Node(Id = "fd20bcbe-5082-f24a-a7ad-14857b0f8dfa")]
[FormerName("Relatude.DB.CMS.Models.IMvcControllerTemplate")]
public interface IMvcControllerTemplate : ITemplate {
    /// <summary>The controller name without the Controller suffix.</summary>
    string Controller { get; set; }
    /// <summary>Blank: Index.</summary>
    string Action { get; set; }
}

/// <summary>Rendered by a Razor Page.</summary>
[Node(Id = "ffe72257-5508-44c5-6462-f4da51720c1e")]
[FormerName("Relatude.DB.CMS.Models.IRazorPageTemplate")]
public interface IRazorPageTemplate : ITemplate {
    /// <summary>The page's path below the pages root, such as /Landing.</summary>
    string PagePath { get; set; }
}
