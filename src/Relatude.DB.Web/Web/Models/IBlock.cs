using Relatude.DB.Nodes;
namespace Relatude.DB.Web.Models;

// abstract: blocks are of a type inheriting it. The id is the one its first name gave it
[Node(Id = "d6dadae0-47c8-f231-b5d0-59605f738faa", Abstract = true)]
[FormerName("Relatude.DB.CMS.Models.IBlocks")]
[FormerName("Relatude.DB.Web.Models.IBlocks")]
public interface IBlock : IItem {
}
