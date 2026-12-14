namespace Relatude.DB.Datamodels.Properties;

/// <summary>
/// An ordered, duplicate-preserving series of references to other nodes, stored as a Guid[] on the
/// node. Inherits the Guid[] value handling (binary format, coercion, indexing defaults) from
/// <see cref="GuidArrayPropertyModel"/> and adds the target-type metadata of
/// <see cref="ReferencePropertyModel"/>.
/// </summary>
public class ReferencesPropertyModel : GuidArrayPropertyModel {
    public override PropertyType PropertyType { get => PropertyType.References; }

    public List<Guid> NodeTypes { get; set; } = [];
    public List<string>? NodeTypesNames { get; set; }
    public IncludeTypeOptions IncludeTypes { get; set; } = IncludeTypeOptions.ThisTypeAndDescending;
    public ReferenceValueType ReferenceValueType { get; set; } = ReferenceValueType.Wrapper;
    /// <summary>How an editing interface shows the nodes referred to; see <see cref="RelationPropertyModel.Display"/>.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public DisplayMode Display { get; set; }
    /// <summary>Whether an editing interface may show the nodes referred to as forms that open in place; see <see cref="ReferencePropertyModel.AllowInlineEditing"/>.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool AllowInlineEditing { get; set; }
    /// <summary>Whether an editing interface leaves out uploading files into the field; see <see cref="RelationPropertyModel.HideUpload"/>.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool HideUpload { get; set; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public int MaxCount { get; set; }

    // wrapper needs an initialized instance (the mapper calls Initialize on it); plain
    // collection shapes must stay null until preloaded: null means "leave stored value
    // unchanged" on save, while an empty collection clears the stored references
    public override string? GetDefaultDeclaration() => ReferenceValueType == ReferenceValueType.Wrapper ? "new()" : null;
}
