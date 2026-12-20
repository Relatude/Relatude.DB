using Relatude.DB.Common;
using Relatude.DB.Datamodels.Properties;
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
    [RelationProperty(HideUpload = true)] // a parent is chosen, never made of a file
    RTree.Parent Parent { get; }
    RTree.Children Children { get; }
    Embedded<EmbeddedFile> PageFiles { get; }
    /// <summary>The picture the page is shared with; none: its first picture, else the site's (<see cref="ISiteMeta.SharingImage"/>).</summary>
    [FileProperty(Title = "Sharing image", ExcludeFromTextIndex = true, ImageCropModeAnalysis = BoolValue.False, FileTextIndexing = BoolValue.False)]
    FileValue SharingImage { get; set; }
    /// <summary>Kept out of search engines and AI: noindex, and out of the sitemap, llms.txt and the Markdown pages.</summary>
    [BooleanProperty(Title = "Hide from search engines and AI", Indexed = true)]
    bool HideFromSearch { get; set; }
    // What a page made below this one starts with: the group for each right, in its own meta. Guid.Empty gives none,
    // so the new page's type decides. Kept here only; whoever makes the page applies them (the CMS does).
    [GuidProperty(GuidType = GuidValueType.UserGroup, Title = "New children: read access")]
    Guid ChildrenReadAccess { get; set; }
    [GuidProperty(GuidType = GuidValueType.UserGroup, Title = "New children: edit view access")]
    Guid ChildrenEditViewAccess { get; set; }
    [GuidProperty(GuidType = GuidValueType.UserGroup, Title = "New children: edit access")]
    Guid ChildrenEditAccess { get; set; }
    [GuidProperty(GuidType = GuidValueType.UserGroup, Title = "New children: publish access")]
    Guid ChildrenPublishAccess { get; set; }
}
[Node(Id = "f3d2cf90-8b16-a3b9-20ae-ffaaed05f1c9")]
[FormerName("Relatude.DB.CMS.Models.EmbeddedFile")]
public class EmbeddedFile : IId {
    public FileValue FileValue { get; set; } = FileValue.Empty;
    public Guid Id { get; set; }
}
