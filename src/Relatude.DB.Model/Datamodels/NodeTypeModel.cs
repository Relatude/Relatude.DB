using Relatude.DB.Datamodels.Properties;
using Relatude.DB.Native;
using System.Text.Json.Serialization;

namespace Relatude.DB.Datamodels;

public enum DataTypePublicId {
    Guid,
    String,
}
public enum ModelType {
    Interface,
    Class,
    Record,
    Struct,
}
public enum DataTypeInternalId {
    Int,
    Long,
    String,
}
public partial class NodeTypeModel { // with default values

    readonly public static string DefaultPublicIdPropertyName = "Id";
    readonly public static string DefaultInternalIdPropertyName = "Id";

    public Guid Id { get; set; }
    public Guid DatamodelSourceId { get; set; }
    /// <summary>
    /// When the type comes from a file-based datamodel source, the file it was defined in,
    /// relative to the source folder. Null for non-file sources.
    /// </summary>
    public string? DatamodelSourceFilename { get; set; }
    public bool IsInterface { get { return ModelType == ModelType.Interface; } }
    public bool CanInherit { get { return ModelType != ModelType.Struct; } }
    /// <summary>
    /// A node of the type only lives inside another node, in one of its embedded properties: inserting one as a node of
    /// its own, or changing a node to the type, fails, and listings of what can be queried (the admin UI, GraphQL) leave
    /// it out. The type's own, not inherited. [Node(InnerNode = true)] in code. What nodes may be made, not how they are
    /// stored, so the store's checksum reads it as false: changing it rebuilds nothing.
    /// </summary>
    public bool IsInnerNode { get; set; } = false;
    /// <summary>
    /// No node is ever of the type itself, only of the types inheriting from it: inserting one, as a node of its own or
    /// inside an embedded property, or changing a node to it, fails. Nodes stored before stay as they are. The type's
    /// own, not inherited. [Node(Abstract = true)] in code, and an abstract class is abstract without saying so. Left out
    /// of the store's checksum, so changing it rebuilds nothing, and out of the JSON when false.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool IsAbstract { get; set; } = false;

    public bool Hidden { get; set; } = false;

    /// <summary>
    /// The icon the type is shown with, in the admin UI and in applications built on the model such as a
    /// CMS: a named icon from the server's icon library, written "set:name" ("lucide:house",
    /// "fluent-color:calendar"), or the source of an SVG image ("&lt;svg ...&gt;...&lt;/svg&gt;"). Null takes
    /// the icon of the closest type it inherits from that has one (<see cref="Datamodel.GetIcon"/>). It only
    /// says how the type is shown, so the store's checksum leaves it out: changing it rebuilds nothing.
    /// Left out of the JSON when null, so a model without icons reads as it did before the member existed.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Icon { get; set; }

    /// <summary>
    /// What people call the type, where an interface built on the model names it, such as a CMS asking which kind of
    /// content to create: "Article page" for IArticlePage. Null leaves the interface to make one from the code name.
    /// The type's own, not inherited. Like <see cref="Icon"/> it only says how the type is shown, so the store's
    /// checksum leaves it out. Left out of the JSON when null.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Title { get; set; }

    /// <summary>
    /// A sentence or two on what the type is for, shown beside its <see cref="Title"/>, as when a CMS asks which kind of
    /// content to create. The type's own, not inherited. Only says how the type is shown, so the store's checksum
    /// leaves it out. Left out of the JSON when null.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Description { get; set; }

    /// <summary>
    /// Nodes of the type are not shown as pages of their own, such as an installation's settings: an interface built on
    /// the model, such as a CMS, offers no preview of one and no address for it. A type inheriting from one that says
    /// so has it too (<see cref="HasNoPreview"/>). [Node(NoPreview = true)] in code. It only says how the type is
    /// edited, so the store's checksum leaves it out. Left out of the JSON when false.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool NoPreview { get; set; } = false;
    /// <summary>
    /// Nodes of the type are written in no language, the same in every culture: an interface built on the model offers
    /// no language or site to choose and no language versions, and makes its nodes in no culture. Inherited as
    /// <see cref="NoPreview"/> is (<see cref="HasNoCultures"/>). [Node(NoCultures = true)] in code. The store itself
    /// refuses nothing by it. Out of the store's checksum, and of the JSON when false.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool NoCultures { get; set; } = false;
    /// <summary>
    /// Nodes of the type have no versions: no drafts, nothing to publish, what is saved is what there is. An interface
    /// built on the model offers no versions of one and makes its nodes without revisions. Inherited as
    /// <see cref="NoPreview"/> is (<see cref="HasNoRevisions"/>). [Node(NoRevisions = true)] in code. The store itself
    /// refuses nothing by it. Out of the store's checksum, and of the JSON when false.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool NoRevisions { get; set; } = false;
    /// <summary>
    /// The type is left out where an interface built on the model, such as a CMS, lists the types of content or offers
    /// what to create, until its user asks for every type. Not <see cref="Hidden"/>, which takes the type's nodes out
    /// of queries: this changes nothing in the store or the admin UI. Inherited as <see cref="NoPreview"/> is
    /// (<see cref="HasHiddenInCms"/>). [Node(HiddenInCms = true)] in code. Out of the store's checksum, and of the
    /// JSON when false.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool HiddenInCms { get; set; } = false;
    /// <summary>
    /// The type this one takes the place of where nodes are made: its id (a Guid as text) or its name, full or, where
    /// only one type has it, short. Every new node that would be of that type is of this one: an object made for it
    /// (Create), a node inserted, a node changed to it, a new inner node. This type must inherit from or implement
    /// the type it replaces, and a type is replaced by one type at most; a replacement that is itself replaced gives
    /// way to the last (<see cref="Datamodel.ReplacementOf"/>). Nodes stored before stay of the type they are. The
    /// type's own, not inherited. [Node(ReplaceType = "...")] in code. Out of the store's checksum, and of the JSON
    /// when null.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ReplaceType { get; set; }

    // The group a node of the type takes for a right it names none for itself. Unspecified takes it from the closest type
    // it inherits from that names one: EffectiveReadAccess and the three beside it are what holds.
    public Guid DefaultReadAccess { get; set; } = NodeConstants.UserGroupUnspecified;
    public Guid DefaultEditAccess { get; set; } = NodeConstants.UserGroupUnspecified;
    public Guid DefaultEditViewAccess { get; set; } = NodeConstants.UserGroupUnspecified;
    public Guid DefaultPublishAccess { get; set; } = NodeConstants.UserGroupUnspecified;

    public ModelType ModelType { get; set; }

    public string? NameOfPublicIdProperty { get; set; }
    public string? NameOfInternalIdProperty { get; set; }
    public DataTypePublicId? DataTypeOfPublicId { get; set; }
    public DataTypeInternalId? DataTypeOfInternalId { get; set; }

    public string? NameOfMetaProperty { get; set; }

    public string? NameOfCreatedUtcProperty { get; set; }
    public string? NameOfChangedUtcProperty { get; set; }

    public string? NameOfAddressProperty { get; set; }

    public List<Guid> Parents { get; set; } = new();
    public int MinNoInstances { get; set; } = int.MinValue;
    public int MaxNoInstances { get; set; } = int.MaxValue;
    public string? Namespace { get; set; } = string.Empty;
    public string CodeName { get; set; } = string.Empty;
    public bool? InstantTextIndexing { get; set; }
    /// <summary>
    /// Whether changes to nodes of the type are in the database's change history (the time index the history
    /// reader keeps of the log). Unset takes it from the closest type it inherits from that sets it, else the
    /// database's default (<c>History.TypesByDefault</c>, on). Read through <see cref="Datamodel.ResolveSwitch"/>;
    /// it rebuilds nothing when changed.
    /// </summary>
    public bool? History { get; set; }
    public bool? TextIndex { get; set; }
    /// <summary>Where <see cref="TextIndex"/> is from, once a store has settled it. A field, as get-set properties are serialized.</summary>
    public SwitchOrigin TextIndexOrigin;
    public double TextIndexBoost { get; set; } = 0;
    public bool? SemanticIndex { get; set; }
    // get-only: System.Text.Json must populate the existing dictionary on deserialization
    [JsonObjectCreationHandling(JsonObjectCreationHandling.Populate)]
    public Dictionary<Guid, PropertyModel> Properties { get; } = new();
    /// <summary>
    /// Attributes this type gives properties it inherits, by property id: what [PropertyOverride] says in
    /// code, or the same in a JSON model file. Only the attributes that may differ between the types that
    /// have a property count here (<see cref="OverrideScope.Inherited"/>: the default value, whether the
    /// value is in the text index and with what boost, and a relation's rules). They apply
    /// to this type and the types inheriting from it, unless one of those sets its own; what the engine
    /// then reads for each type is resolved when the model initializes (see <see cref="GetDefaultValue"/>,
    /// <see cref="TextIndexProperties"/>). Besides those, Indexed asks for the property's value index and
    /// NotFacet = false for it to be a facet (<see cref="OverrideScope.AnyType"/>), which the store grants
    /// when any type asks. Null when the type overrides nothing.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Dictionary<Guid, PropertyOverride>? PropertyOverrides { get; set; }
    /// <summary>
    /// Values nodes of this type stored under a property they no longer have, now read as one they have: from the
    /// old property's id to the new one's (<c>[FormerProperty]</c> in code). A node read from storage holds such a
    /// value under the new id, unless it has one there already, and is written so, so a property renamed or merged
    /// into another keeps what was stored. The types inheriting from this one read their nodes so too. Null for none.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Dictionary<Guid, Guid>? FormerPropertyIds { get; set; }
    /// <summary>
    /// Full names the type had, which it still answers to (<c>[FormerName]</c> in code): it is found by them, and by their
    /// short names, wherever a type is named, unless another type of the model has the name now. Names only, out of the
    /// store's checksum. Null for none.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<string>? FormerNames { get; set; }
    public string FullName => String.IsNullOrEmpty(Namespace) ? CodeName : $"{Namespace}.{CodeName}";
}
