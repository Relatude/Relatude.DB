using Relatude.DB.Nodes;
namespace Relatude.DB.Web.Models;

// abstract: blocks are of a type inheriting it
[Node(Id = "d6dadae0-47c8-f231-b5d0-59605f738faa", Abstract = true)]
[FormerName("Relatude.DB.CMS.Models.IBlocks")]
public interface IBlocks : IItem {
}
