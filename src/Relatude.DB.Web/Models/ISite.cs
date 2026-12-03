using Relatude.DB.Native.Models;
using Relatude.DB.Nodes;

namespace Relatude.DB.Web.Models;
/// <summary>
/// A site: a page at the top of the page tree (<see cref="RTree"/>) and a collection (<see cref="ISystemCollection"/>)
/// the content of its tree is in, which names the cultures it is in. An editing system may relate a site to its own
/// types from their side.
/// </summary>
// the id the engine derived from the full name, pinned so a rename or move keeps the data
[Node(Id = "e7967e8e-8f25-f248-8d38-1b3aa364bfd0")]
[FormerName("Relatude.DB.CMS.Models.ISite")]
public interface ISite : ISystemCollection, IPage {
}
