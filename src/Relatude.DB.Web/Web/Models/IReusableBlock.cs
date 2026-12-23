using Relatude.DB.Datamodels.Properties;
using Relatude.DB.Nodes;
namespace Relatude.DB.Web.Models;

/// <summary>
/// A reusable block: content kept once and shown in any list of inner nodes that holds a mirror of it. Its Content holds
/// one inner node, of any type, and a list shows it with list.AddMirror(block.Content). A site needs no type of its own
/// for it; one inheriting IReusableBlock adds fields beside the content.
/// </summary>
// the id is the one its first name gave it, and its property ids follow it. Content takes the base node type, so any
// inner node: which reusable blocks a list can show is told by their content's type, not by the block's
[Node(Id = "d6dadae0-47c8-f231-b5d0-59605f738faa", Icon = "fluent-color:puzzle-piece-24", Title = "Reusable block", Description = "Content kept once and shown on any page that uses it.")]
[FormerName("Relatude.DB.CMS.Models.IBlocks")]
[FormerName("Relatude.DB.Web.Models.IBlocks")]
[FormerName("Relatude.DB.Web.Models.IBlock")]
public interface IReusableBlock : IItem {
    [EmbeddedProperty(InnerTypeIds = ["ac6515ae-3ca5-43fa-8045-7a5a1bb11830"], HideUpload = true)]
    EmbeddedOne<object> Content { get; }
}
