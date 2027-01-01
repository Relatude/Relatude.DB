using System.Text.Json.Serialization;

namespace Relatude.DB.Datamodels.Properties;
public enum RelationValueType {
    Collection,
    Enumerable,
    List,
    Array,
    Native
}
public class RelationPropertyModel : PropertyModel {
    public override bool ExcludeFromTextIndex { get; set; }
    /// <summary>The names of the related nodes (<see cref="NodeName"/>) are part of this node's text.</summary>
    public bool TextIndexRelatedName { get; set; }
    // saved before it was named TextIndexRelatedName
    [JsonInclude, JsonPropertyName("TextIndexRelatedDisplayName"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    bool formerTextIndexRelatedName { get => false; set { if (value) TextIndexRelatedName = true; } }
    public bool TextIndexRelatedContent { get; set; }
    public int TextIndexRecursiveLevelLimit { get; set; } = 1;
    public override string? GetDefaultDeclaration() {
        // a non-native single relation is a plain node-typed member: no initializer
        // (RelationValueType is only meaningful for many-relations and native properties)
        if (!IsMany && RelationValueType != RelationValueType.Native) return null;
        switch (RelationValueType) {
            case RelationValueType.Collection:
            case RelationValueType.Enumerable:
            case RelationValueType.List:
            case RelationValueType.Array:
                return "[]"; // Collection is represented as an empty array
            case RelationValueType.Native:
                throw new NotSupportedException("Default declaration for native relation value type is not supported. Must be evaluated in the context of NodeStore. ");
            default:
                throw new ArgumentOutOfRangeException(nameof(RelationValueType), RelationValueType, "Unknown relation value type.");
        }
    }
    public override PropertyType PropertyType { get => PropertyType.Relation; }
    public RelationValueType RelationValueType { get; set; }
    public Guid RelationId { get; set; } = Guid.Empty;
    public bool IsMany { get; set; }
    public bool IsNative { get; set; }
    public bool FromTargetToSource { get; set; } // the type this property belongs to will represent the outbound side of the relation and point to the inbound side, if this proeprty is true
    public Guid NodeTypeOfRelated { get; set; } = Guid.Empty;
    [JsonInclude]
    public bool AutoAssigned { get; internal set; }
    public bool Facet { get; set; } // opt-in: enables faceting on this relation property
    /// <summary>
    /// How an editing interface shows the related nodes. It only says how they are shown, so the store's
    /// checksum leaves it out, and it is left out of the JSON when List, so a model that does not use it
    /// reads as it did before the member existed.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public DisplayMode Display { get; set; }
    /// <summary>
    /// Whether an editing interface may show the related nodes as forms that open in place (<see cref="DisplayMode.Inline"/>),
    /// edited and saved with the node holding the relation. Off, as it is when nothing is said, each related node is
    /// edited in an editor of its own. Presentation only, as <see cref="Display"/> is.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool AllowInlineEditing { get; set; }
    /// <summary>
    /// Whether an editing interface leaves out its ways of putting files into the field (a CMS's Upload and From
    /// library buttons, and files dropped on it), where it would otherwise make a node of each file. Off when nothing
    /// is said. Presentation only, as <see cref="Display"/> is. Reference, references and embedded properties have it too.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool HideUpload { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int MaxCount { get; set; }
    /// <summary>
    /// Which nodes one of the type may be related to at this end, and which it is related to by itself, as text
    /// (<see cref="RelationRuleText"/>). A type inheriting the property may say its own. The database holds nobody to it:
    /// it is for the application, through <see cref="RelationModel.GetDefaultRelationsRules"/>. Changing it rebuilds nothing.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Rules { get; set; }

    public override object GetDefaultValue() => throw new NotSupportedException();
    public override string GetDefaultValueAsCode() => throw new NotSupportedException();

    internal string GetFullNameOfRelated(Datamodel m) {
        if (m.NodeTypes.TryGetValue(NodeTypeOfRelated, out var t)) return t.FullName;
        return base.GetFullName(m);
    }

}
