using Relatude.DB.Nodes;

namespace Relatude.DB.Web.Models;
/// <summary>
/// Settings of the whole installation, one node of it in a database: the site "/" shows when there are several and the
/// request's host is none of their domains (<see cref="StartPages"/>). No page of its own, in no language and with no
/// versions: an editing interface shows it as a plain form.
/// </summary>
[Node(Id = "649dc521-7079-d260-3245-5de276ccf69d", HiddenInCms = true, Icon = "lucide:server-cog", NoPreview = true, NoCultures = true, NoRevisions = true)]
public interface IInstallation : IItem {
    /// <summary>The site of a request for "/" whose host is no site's domain, when there are several sites.</summary>
    Reference<ISite> DefaultSite { get; set; }
}
