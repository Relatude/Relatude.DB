using Relatude.DB.Datamodels;
using Relatude.DB.Native.Models;
using Relatude.DB.Nodes;

namespace Relatude.DB.Web.Models;
// the id the engine derived from its first full name, pinned so a rename or move keeps the data; its Name (IName) is what
// an editor shows at the top of a node's form and what lists show. Abstract: content is of a type inheriting it, never
// an item as such
[Node(Id = "6b01b54e-adfb-3eef-d505-d7b278443bba", Abstract = true)]
[FormerName("Relatude.DB.CMS.Models.IItem")]
public interface IItem : IId, IName {
}
