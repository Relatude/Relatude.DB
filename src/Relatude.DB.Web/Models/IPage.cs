using Relatude.DB.Common;
using Relatude.DB.Native.Models;
using Relatude.DB.Nodes;
namespace Relatude.DB.Web.Models;

// abstract: a page is of a type inheriting it, which says what kind of page it is
[Node(Id = "3d3c10ca-0b05-9da2-2faa-ae821647f5b5", Icon = "fluent-color:document-text-24", Abstract = true)]
[FormerName("Relatude.DB.CMS.Models.IPage")]
public interface IPage : IItem {
    string MetaTitle { get; set; }
    string MetaDescription { get; set; }
    //string MetaKeywords { get; set; }
    [BooleanProperty(DefaultValue = true, Indexed = true)]
    bool ShowInMenu { get; set; }
    [BooleanProperty(DefaultValue = true, Indexed = true)]
    bool ShowInTree { get; set; }
    Reference<ITemplate> Template { get; set; }
    RTree.Parent Parent { get; }
    RTree.Children Children { get; }
    Embedded<EmbeddedFile> PageFiles { get; }
}
// pinned to the id its name in Relatude.DB.CMS gave it (4 Nov 2026), which pages' files are stored with
[Node(Id = "f3d2cf90-8b16-a3b9-20ae-ffaaed05f1c9")]
[FormerName("Relatude.DB.CMS.Models.EmbeddedFile")]
public class EmbeddedFile : IId {
    public FileValue FileValue { get; set; } = FileValue.Empty;
    public Guid Id { get; set; }
}
