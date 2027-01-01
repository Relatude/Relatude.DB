using System.Globalization;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using Relatude.DB.Datamodels.Properties;

namespace Relatude.DB.Datamodels;

/// <summary>
/// How far an overridden attribute reaches. Every attribute that can be overridden is a member of
/// <see cref="NodeTypeOverride"/>, <see cref="PropertyOverride"/> or <see cref="RelationOverride"/> carrying one of these through
/// <see cref="OverrideScopeAttribute"/>; an attribute that is not there cannot be overridden: what the
/// compiled code depends on (an id, a name, the type of a property, what it inherits, the shape of its member,
/// the relation it is an end of, the node types a reference may point at, an enum).
/// </summary>
public enum OverrideScope {
    /// <summary>
    /// Set on a type, the value applies to that type and to every type inheriting from it, unless one of
    /// those sets its own. Node type switches like TextIndex are inherited this way, and so are the
    /// property attributes that may differ between the types that have a property, like its default
    /// value: a derived type can give an inherited property a default of its own.
    /// </summary>
    Inherited,
    /// <summary>A node type setting that applies to the type it is set on, and not to the types inheriting from it.</summary>
    ThisType,
    /// <summary>
    /// A setting of the property as a whole: the property has one index and one set of rules, shared by
    /// every type that has it. So it is overridden on the type that declares the property, and the new
    /// value applies wherever the property is used.
    /// </summary>
    WholeProperty,
    /// <summary>
    /// A setting of the property as a whole that any type having the property can ask for: whether it
    /// has a value index, and whether it is a facet. The property has one index and one set of facet
    /// counts, shared by every type that has it, so a type that inherits the property cannot have them
    /// to itself - it asks for the property's, and the property has them when its declaration says so or
    /// any type that has it asks (<see cref="OverrideScopeAttribute.Asks"/> is the value that asks). A
    /// type that says the opposite takes back only its own request (the one in its code, say); it cannot
    /// take the setting away from the declaration or the other types.
    /// </summary>
    AnyType,
    /// <summary>A setting of a relation as a whole, whichever end it is used from.</summary>
    WholeRelation,
}
/// <summary>Marks a member of <see cref="NodeTypeOverride"/>, <see cref="PropertyOverride"/> or <see cref="RelationOverride"/> with how far it reaches.</summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class OverrideScopeAttribute(OverrideScope scope) : Attribute {
    public OverrideScope Scope { get; } = scope;
    /// <summary>
    /// For <see cref="OverrideScope.AnyType"/>: the value with which a type asks for the setting - true
    /// for Indexed, false for NotFacet, which is an opt-out.
    /// </summary>
    public bool Asks { get; set; } = true;
}

/// <summary>
/// Attribute values a database sets on top of what its datamodel sources say, so that a type compiled
/// into an assembly - one of your own, or one you cannot change - can be indexed, constrained or given
/// defaults differently without recompiling anything. The datamodel editor writes them, the server keeps
/// them with the database (see <see cref="Datamodel.Overrides"/>), and the store applies them when it
/// opens, exactly as if the attributes had been written that way in the source.
///
/// Keyed by node type id, then property id, and relations by theirs. The names next to the ids are only there for people reading
/// the file: an override follows its type and property through a rename, and one whose type or property
/// is gone is reported and skipped, never a reason for the database not to open.
/// </summary>
public sealed class DatamodelOverrides {
    public Dictionary<Guid, NodeTypeOverride> NodeTypes { get; set; } = new();
    /// <summary>Overrides of relations, by relation id. The rules of an end are the property's (<see cref="PropertyOverride.Rules"/>).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Dictionary<Guid, RelationOverride>? Relations { get; set; }
    /// <summary>True when nothing is overridden.</summary>
    [JsonIgnore]
    public bool IsEmpty => NodeTypes.Values.All(t => t.IsEmpty) && (Relations == null || Relations.Values.All(r => r.IsEmpty));
    /// <summary>The override for a node type, created when there is none yet.</summary>
    public NodeTypeOverride ForType(NodeTypeModel type) {
        if (!NodeTypes.TryGetValue(type.Id, out var o)) NodeTypes[type.Id] = o = new NodeTypeOverride();
        o.Name = type.FullName;
        return o;
    }
    /// <summary>The override for a property in the context of a node type, created when there is none yet.</summary>
    public PropertyOverride ForProperty(NodeTypeModel type, PropertyModel property) => ForType(type).ForProperty(property);
    /// <summary>The override for a relation, created when there is none yet.</summary>
    public RelationOverride ForRelation(RelationModel relation) {
        Relations ??= new();
        if (!Relations.TryGetValue(relation.Id, out var o)) Relations[relation.Id] = o = new RelationOverride();
        o.Name = relation.FullName();
        return o;
    }
    /// <summary>Drops the entries that override nothing - what is left of an override that was reset.</summary>
    public void RemoveEmpty() {
        foreach (var t in NodeTypes.Values) {
            if (t.Properties == null) continue;
            foreach (var key in t.Properties.Where(kv => kv.Value.IsEmpty).Select(kv => kv.Key).ToList()) t.Properties.Remove(key);
            if (t.Properties.Count == 0) t.Properties = null;
        }
        foreach (var key in NodeTypes.Where(kv => kv.Value.IsEmpty).Select(kv => kv.Key).ToList()) NodeTypes.Remove(key);
        if (Relations == null) return;
        foreach (var key in Relations.Where(kv => kv.Value.IsEmpty).Select(kv => kv.Key).ToList()) Relations.Remove(key);
        if (Relations.Count == 0) Relations = null;
    }
    /// <summary>
    /// Brings the names next to the ids up to date with the model, so a file read by a person says what
    /// the types and properties are called now. Entries the model does not know keep the name they had.
    /// </summary>
    public void UpdateNames(Datamodel model) {
        foreach (var (typeId, t) in NodeTypes) {
            if (!model.NodeTypes.TryGetValue(typeId, out var type)) continue;
            t.Name = type.FullName;
            if (t.Properties == null) continue;
            foreach (var (propertyId, p) in t.Properties) {
                var property = model.NodeTypes.Values.SelectMany(n => n.Properties.Values).FirstOrDefault(x => x.Id == propertyId);
                if (property != null) p.Name = property.CodeName;
            }
        }
        foreach (var (relationId, r) in Relations ?? []) if (model.Relations.TryGetValue(relationId, out var relation)) r.Name = relation.FullName();
    }

    /// <summary>The members that can be overridden, with their scope: <paramref name="overrideType"/> is NodeTypeOverride, PropertyOverride or RelationOverride.</summary>
    public static IReadOnlyDictionary<string, OverrideScope> Scopes(Type overrideType) => overrideType == typeof(NodeTypeOverride) ? nodeTypeScopes.Value
        : overrideType == typeof(RelationOverride) ? relationScopes.Value : propertyScopes.Value;
    static readonly Lazy<Dictionary<string, OverrideScope>> nodeTypeScopes = new(() => scopesOf(typeof(NodeTypeOverride)));
    static readonly Lazy<Dictionary<string, OverrideScope>> relationScopes = new(() => scopesOf(typeof(RelationOverride)));
    static readonly Lazy<Dictionary<string, OverrideScope>> propertyScopes = new(() => scopesOf(typeof(PropertyOverride)));
    static Dictionary<string, OverrideScope> scopesOf(Type type) => type.GetProperties(BindingFlags.Public | BindingFlags.Instance)
        .Select(p => (p.Name, attribute: p.GetCustomAttribute<OverrideScopeAttribute>()))
        .Where(x => x.attribute != null).ToDictionary(x => x.Name, x => x.attribute!.Scope, StringComparer.Ordinal);
    /// <summary>
    /// The <see cref="OverrideScope.AnyType"/> members of <see cref="PropertyOverride"/>, with the value
    /// each asks with (<see cref="OverrideScopeAttribute.Asks"/>), in declaration order.
    /// </summary>
    public static IReadOnlyList<(string name, bool asks)> Requests => requests.Value;
    static readonly Lazy<List<(string name, bool asks)>> requests = new(() => typeof(PropertyOverride).GetProperties(BindingFlags.Public | BindingFlags.Instance)
        .Select(p => (p.Name, attribute: p.GetCustomAttribute<OverrideScopeAttribute>()))
        .Where(x => x.attribute?.Scope == OverrideScope.AnyType).Select(x => (x.Name, x.attribute!.Asks)).ToList());
    /// <summary>The overridden members of an override, with the value each is given.</summary>
    internal static IEnumerable<(string name, OverrideScope scope, object value)> SetMembers(object o) {
        foreach (var (name, scope) in Scopes(o.GetType())) {
            var value = o.GetType().GetProperty(name)!.GetValue(o);
            if (value != null) yield return (name, scope, value);
        }
    }
}

/// <summary>
/// The attributes of one node type that are overridden, and the overrides of the properties seen from
/// that type. A null member is not overridden.
/// </summary>
public sealed class NodeTypeOverride {
    /// <summary>The full name of the type when the override was written; for people reading the file.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Name { get; set; }
    [OverrideScope(OverrideScope.Inherited), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? TextIndex { get; set; }
    [OverrideScope(OverrideScope.Inherited), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? SemanticIndex { get; set; }
    [OverrideScope(OverrideScope.Inherited), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? InstantTextIndexing { get; set; }
    /// <summary>Whether changes to nodes of the type are in the database's change history (<see cref="NodeTypeModel.History"/>), which the types inheriting from it without one of their own follow.</summary>
    [OverrideScope(OverrideScope.Inherited), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? History { get; set; }
    [OverrideScope(OverrideScope.ThisType), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? Hidden { get; set; }
    /// <summary>Whether no node is ever of the type itself, only of the types inheriting from it (<see cref="NodeTypeModel.IsAbstract"/>): this type's alone.</summary>
    [OverrideScope(OverrideScope.ThisType), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? IsAbstract { get; set; }
    /// <summary>Whether a node of the type only lives inside another node's embedded property (<see cref="NodeTypeModel.IsInnerNode"/>): this type's alone.</summary>
    [OverrideScope(OverrideScope.ThisType), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? IsInnerNode { get; set; }
    /// <summary>Whether nodes of the type are not shown as pages of their own (<see cref="NodeTypeModel.NoPreview"/>), which the types inheriting from it follow.</summary>
    [OverrideScope(OverrideScope.Inherited), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? NoPreview { get; set; }
    /// <summary>Whether nodes of the type are written in no language (<see cref="NodeTypeModel.NoCultures"/>), which the types inheriting from it follow.</summary>
    [OverrideScope(OverrideScope.Inherited), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? NoCultures { get; set; }
    /// <summary>Whether nodes of the type have no versions (<see cref="NodeTypeModel.NoRevisions"/>), which the types inheriting from it follow.</summary>
    [OverrideScope(OverrideScope.Inherited), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? NoRevisions { get; set; }
    /// <summary>Whether the type is left out where a CMS lists types or offers what to create, until every type is asked for (<see cref="NodeTypeModel.HiddenInCms"/>), which the types inheriting from it follow.</summary>
    [OverrideScope(OverrideScope.Inherited), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? HiddenInCms { get; set; }
    /// <summary>The type this one takes the place of where nodes are made (<see cref="NodeTypeModel.ReplaceType"/>), by id or name: this type's alone. Empty text for none, over what the code says.</summary>
    [OverrideScope(OverrideScope.ThisType), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ReplaceType { get; set; }
    /// <summary>The icon the type is shown with (<see cref="NodeTypeModel.Icon"/>), which the types inheriting from it without one of their own show too.</summary>
    [OverrideScope(OverrideScope.Inherited), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Icon { get; set; }
    /// <summary>What people call the type (<see cref="NodeTypeModel.Title"/>): this type's alone.</summary>
    [OverrideScope(OverrideScope.ThisType), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Title { get; set; }
    /// <summary>What the type is for (<see cref="NodeTypeModel.Description"/>): this type's alone.</summary>
    [OverrideScope(OverrideScope.ThisType), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Description { get; set; }
    /// <summary>Who reads nodes of the type that name no group themselves (<see cref="NodeTypeModel.DefaultReadAccess"/>), which the types inheriting from it without one of their own follow, as the three below.</summary>
    [OverrideScope(OverrideScope.Inherited), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Guid? DefaultReadAccess { get; set; }
    [OverrideScope(OverrideScope.Inherited), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Guid? DefaultEditViewAccess { get; set; }
    [OverrideScope(OverrideScope.Inherited), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Guid? DefaultEditAccess { get; set; }
    [OverrideScope(OverrideScope.Inherited), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Guid? DefaultPublishAccess { get; set; }
    /// <summary>How text search weights hits on nodes of this type (<see cref="NodeTypeModel.TextIndexBoost"/>).</summary>
    [OverrideScope(OverrideScope.ThisType), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? TextIndexBoost { get; set; }
    /// <summary>How few nodes of the type there may be (<see cref="NodeTypeModel.MinNoInstances"/>).</summary>
    [OverrideScope(OverrideScope.ThisType), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? MinNoInstances { get; set; }
    /// <summary>How many nodes of the type there may be (<see cref="NodeTypeModel.MaxNoInstances"/>).</summary>
    [OverrideScope(OverrideScope.ThisType), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? MaxNoInstances { get; set; }
    /// <summary>
    /// Overrides of properties, by property id: the type's own properties, and the ones it inherits. An
    /// inherited property only takes the attributes that may differ between types
    /// (<see cref="OverrideScope.Inherited"/>); the others belong to the type that declares it.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Dictionary<Guid, PropertyOverride>? Properties { get; set; }
    /// <summary>Members the file holds that are not overridable attributes - a typo, or an attribute that cannot be overridden. Reported, kept when the file is written again.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Unknown { get; set; }
    [JsonIgnore]
    public bool IsEmpty => !DatamodelOverrides.SetMembers(this).Any() && (Properties == null || Properties.Values.All(p => p.IsEmpty)) && (Unknown == null || Unknown.Count == 0);
    /// <summary>The override of a property, created when there is none yet.</summary>
    public PropertyOverride ForProperty(PropertyModel property) {
        Properties ??= new();
        if (!Properties.TryGetValue(property.Id, out var o)) Properties[property.Id] = o = new PropertyOverride();
        o.Name = property.CodeName;
        return o;
    }
}

/// <summary>The attributes of one relation that are overridden. A null member is not.</summary>
public sealed class RelationOverride {
    /// <summary>The full name of the relation when the override was written; for people reading the file.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Name { get; set; }
    /// <summary>The group it takes to link through the relation (<see cref="RelationModel.WriteAccess"/>). The empty id for none, over what the code says.</summary>
    [OverrideScope(OverrideScope.WholeRelation), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Guid? WriteAccess { get; set; }
    /// <summary>How many targets one source may be linked to (<see cref="RelationModel.MaxCountTo"/>). Links there are stay, as for the two below.</summary>
    [OverrideScope(OverrideScope.WholeRelation), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? MaxCountTo { get; set; }
    /// <summary>How many sources one target may be linked to (<see cref="RelationModel.MaxCountFrom"/>).</summary>
    [OverrideScope(OverrideScope.WholeRelation), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? MaxCountFrom { get; set; }
    /// <summary>Whether a link may make a node reach itself (<see cref="RelationModel.DisallowCircularReferences"/>).</summary>
    [OverrideScope(OverrideScope.WholeRelation), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? DisallowCircularReferences { get; set; }
    /// <summary>Members the file holds that are not overridable attributes. Reported, kept when the file is written again.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Unknown { get; set; }
    [JsonIgnore]
    public bool IsEmpty => !DatamodelOverrides.SetMembers(this).Any() && (Unknown == null || Unknown.Count == 0);
}

/// <summary>
/// Overridden attributes of a property. The names are the property model's own (and the property
/// attributes', except that the text index boost is <see cref="IndexBoost"/> here, as in the model).
/// Values are of the property's type; in a JSON file a decimal, date or duration may also be given as
/// a string in the invariant culture, the way the property attributes take them. A null member is not
/// overridden.
///
/// Used in two places: in <see cref="NodeTypeOverride.Properties"/>, the database's runtime overrides,
/// and in <see cref="NodeTypeModel.PropertyOverrides"/>, where a type overrides attributes of a property
/// it inherits in its own definition ([PropertyOverride] in code). There only the
/// <see cref="OverrideScope.Inherited"/> attributes apply, and <see cref="Indexed"/> and
/// <see cref="NotFacet"/> (<see cref="OverrideScope.AnyType"/>), with which the type asks for the
/// property's index and for it to be a facet.
/// </summary>
public sealed class PropertyOverride {
    /// <summary>The name of the property when the override was written; for people reading the file.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Name { get; set; }

    // may differ between the types that have the property:
    /// <summary>The value a node of this type reads while it has none stored, and starts with when created.</summary>
    [OverrideScope(OverrideScope.Inherited), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public object? DefaultValue { get; set; }
    [OverrideScope(OverrideScope.Inherited), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? ExcludeFromTextIndex { get; set; }
    [OverrideScope(OverrideScope.Inherited), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? IndexBoost { get; set; }
    /// <summary>Which nodes one of this type may be related to at a relation's end, and by itself (<see cref="RelationPropertyModel.Rules"/>).</summary>
    [OverrideScope(OverrideScope.Inherited), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Rules { get; set; }

    // the property as a whole, but any type that has it can ask for them:
    /// <summary>
    /// Whether the property has a value index. On the type that declares the property it is what the
    /// declaration says; on a type that inherits it, true asks for the property's index - there is one,
    /// shared by every type that has the property - and false takes back the type's own request.
    /// </summary>
    [OverrideScope(OverrideScope.AnyType, Asks = true), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? Indexed { get; set; }
    /// <summary>
    /// Whether the property is kept out of the facets. On the type that declares the property it is what
    /// the declaration says; on a type that inherits it, false asks for the property to be a facet - its
    /// facet counts are one, shared by every type that has the property - and true takes back the type's
    /// own request. A facet needs the value index, so a property without one is no facet either way.
    /// </summary>
    [OverrideScope(OverrideScope.AnyType, Asks = false), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? NotFacet { get; set; }

    // the property as a whole (one index, one set of rules):
    [OverrideScope(OverrideScope.WholeProperty), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IndexStorageType? IndexType { get; set; }
    [OverrideScope(OverrideScope.WholeProperty), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? IndexedByWords { get; set; }
    [OverrideScope(OverrideScope.WholeProperty), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IndexStorageType? TextIndexType { get; set; }
    [OverrideScope(OverrideScope.WholeProperty), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? MinLength { get; set; }
    [OverrideScope(OverrideScope.WholeProperty), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? MaxLength { get; set; }
    [OverrideScope(OverrideScope.WholeProperty), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? RegularExpression { get; set; }
    [OverrideScope(OverrideScope.WholeProperty), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? RegularExpressionMessage { get; set; }
    [OverrideScope(OverrideScope.WholeProperty), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? LegalCharacters { get; set; }
    [OverrideScope(OverrideScope.WholeProperty), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? Trim { get; set; }
    [OverrideScope(OverrideScope.WholeProperty), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public CaseTransform? CaseTransform { get; set; }
    [OverrideScope(OverrideScope.WholeProperty), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public object? MinValue { get; set; }
    [OverrideScope(OverrideScope.WholeProperty), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public object? MaxValue { get; set; }
    [OverrideScope(OverrideScope.WholeProperty), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? FacetRangePowerBase { get; set; }
    [OverrideScope(OverrideScope.WholeProperty), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? FacetRangeCount { get; set; }
    [OverrideScope(OverrideScope.WholeProperty), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? Facet { get; set; }
    [OverrideScope(OverrideScope.WholeProperty), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? TextIndexRelatedName { get; set; }
    // saved before it was named TextIndexRelatedName
    [JsonInclude, JsonPropertyName("TextIndexRelatedDisplayName"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    bool? formerTextIndexRelatedName { get => null; set => TextIndexRelatedName ??= value; }
    [OverrideScope(OverrideScope.WholeProperty), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? TextIndexRelatedContent { get; set; }
    /// <summary>Whether the property has an index per culture rather than one for all of them (<see cref="PropertyModel.CultureSensitive"/>).</summary>
    [OverrideScope(OverrideScope.WholeProperty), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? CultureSensitive { get; set; }
    /// <summary>How an editing interface shows a relation, reference, references or embedded property (<see cref="RelationPropertyModel.Display"/>).</summary>
    [OverrideScope(OverrideScope.WholeProperty), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DisplayMode? Display { get; set; }
    /// <summary>Where an editing interface puts the property's title beside its control (<see cref="PropertyModel.TitleLayout"/>).</summary>
    [OverrideScope(OverrideScope.WholeProperty), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public TitleLayout? TitleLayout { get; set; }
    /// <summary>The unit an editing interface shows to the right of the property's control (<see cref="PropertyModel.Unit"/>).</summary>
    [OverrideScope(OverrideScope.WholeProperty), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Unit { get; set; }
    /// <summary>How tall an editing interface makes the property's control (<see cref="PropertyModel.Height"/>).</summary>
    [OverrideScope(OverrideScope.WholeProperty), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Height { get; set; }
    /// <summary>How many lines a text area shows before it is resized (<see cref="StringPropertyModel.TextLines"/>).</summary>
    [OverrideScope(OverrideScope.WholeProperty), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? TextLines { get; set; }
    /// <summary>The style sheet an editing interface shows an HTML property with (<see cref="StringPropertyModel.EditorStylesheet"/>).</summary>
    [OverrideScope(OverrideScope.WholeProperty), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? EditorStylesheet { get; set; }
    /// <summary>What a Guid or Guid[] property's ids are ids of, for an editing interface (<see cref="GuidPropertyModel.GuidType"/>).</summary>
    [OverrideScope(OverrideScope.WholeProperty), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public GuidValueType? GuidType { get; set; }
    /// <summary>The control an editing interface gives a string array property (<see cref="StringArrayPropertyModel.ControlType"/>).</summary>
    [OverrideScope(OverrideScope.WholeProperty), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public StringArrayControlType? ControlType { get; set; }
    /// <summary>Whether no two nodes may hold the same value (<see cref="PropertyModel.UniqueValues"/>). Checked as values are written: values held already are left as they are.</summary>
    [OverrideScope(OverrideScope.WholeProperty), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? UniqueValues { get; set; }
    [OverrideScope(OverrideScope.WholeProperty), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Guid? ReadAccess { get; set; }
    [OverrideScope(OverrideScope.WholeProperty), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Guid? WriteAccess { get; set; }
    /// <summary>What kind of text a string holds (<see cref="StringPropertyModel.StringType"/>), which decides its editor.</summary>
    [OverrideScope(OverrideScope.WholeProperty), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public StringValueType? StringType { get; set; }
    [OverrideScope(OverrideScope.WholeProperty), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? PrefixSearch { get; set; }
    [OverrideScope(OverrideScope.WholeProperty), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? InfixSearch { get; set; }
    [OverrideScope(OverrideScope.WholeProperty), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? IndexedBySemantic { get; set; }
    [OverrideScope(OverrideScope.WholeProperty), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Guid? PropertyIdForEmbeddings { get; set; }
    [OverrideScope(OverrideScope.WholeProperty), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? MinWordLength { get; set; }
    [OverrideScope(OverrideScope.WholeProperty), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? MaxWordLength { get; set; }
    [OverrideScope(OverrideScope.WholeProperty), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? IgnoreDuplicateEmptyValues { get; set; }
    [OverrideScope(OverrideScope.WholeProperty), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? CaseSensitive { get; set; }
    /// <summary>The values allowed: text for a string property, integers for an integer or an enum list.</summary>
    [OverrideScope(OverrideScope.WholeProperty), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public object? LegalValues { get; set; }
    [OverrideScope(OverrideScope.WholeProperty), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string[]? LegalValueNames { get; set; }
    [OverrideScope(OverrideScope.WholeProperty), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Guid? FileStorageProviderId { get; set; }
    [OverrideScope(OverrideScope.WholeProperty), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? ImageMetaAnalysis { get; set; }
    [OverrideScope(OverrideScope.WholeProperty), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? ImageCropModeAnalysis { get; set; }
    [OverrideScope(OverrideScope.WholeProperty), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? FileTextIndexing { get; set; }
    [OverrideScope(OverrideScope.WholeProperty), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? VideoAndAudioFileTextIndexing { get; set; }
    [OverrideScope(OverrideScope.WholeProperty), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? AllowHashed { get; set; }
    [OverrideScope(OverrideScope.WholeProperty), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? AllowEncrypted { get; set; }
    [OverrideScope(OverrideScope.WholeProperty), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? AllowPlainText { get; set; }
    [OverrideScope(OverrideScope.WholeProperty), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? RequireUppercase { get; set; }
    [OverrideScope(OverrideScope.WholeProperty), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? RequireLowercase { get; set; }
    [OverrideScope(OverrideScope.WholeProperty), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? RequireDigit { get; set; }
    [OverrideScope(OverrideScope.WholeProperty), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? RequireSymbol { get; set; }
    /// <summary>Whether a reference or an embedded property takes the types it names alone or those inheriting them too.</summary>
    [OverrideScope(OverrideScope.WholeProperty), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IncludeTypeOptions? IncludeTypes { get; set; }
    [OverrideScope(OverrideScope.WholeProperty), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? PrependOnAdd { get; set; }
    [OverrideScope(OverrideScope.WholeProperty), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? MaxCount { get; set; }
    [OverrideScope(OverrideScope.WholeProperty), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? TextIndexRecursiveLevelLimit { get; set; }
    /// <summary>Whether an editing interface may show the nodes a relation, reference or references property holds as forms in place (<see cref="RelationPropertyModel.AllowInlineEditing"/>).</summary>
    [OverrideScope(OverrideScope.WholeProperty), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? AllowInlineEditing { get; set; }
    /// <summary>Whether an editing interface leaves out uploading files into a relation, reference, references or embedded property's field (<see cref="RelationPropertyModel.HideUpload"/>).</summary>
    [OverrideScope(OverrideScope.WholeProperty), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? HideUpload { get; set; }
    /// <summary>How wide an editing interface makes the property's field (<see cref="PropertyModel.Width"/>).</summary>
    [OverrideScope(OverrideScope.WholeProperty), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Width { get; set; }
    /// <summary>What an editing interface labels the property's field (<see cref="PropertyModel.Title"/>).</summary>
    [OverrideScope(OverrideScope.WholeProperty), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Title { get; set; }

    /// <summary>Members the file holds that are not overridable attributes. Reported, kept when the file is written again.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Unknown { get; set; }
    [JsonIgnore]
    public bool IsEmpty => !DatamodelOverrides.SetMembers(this).Any() && (Unknown == null || Unknown.Count == 0);
}

/// <summary>
/// Turns an override value into the type of the model member it overrides. The value comes from a JSON
/// file (a <see cref="JsonElement"/>), from code, or from an attribute, where decimals, dates, durations
/// and guids are strings because C# attributes cannot hold them.
/// </summary>
public static class OverrideValues {
    public static bool TryConvert(object? raw, Type target, out object? value, out string? error) {
        value = null;
        error = null;
        var type = Nullable.GetUnderlyingType(target) ?? target;
        try {
            if (raw is JsonElement element) {
                if (element.ValueKind == JsonValueKind.Null) return accept(target, out error);
                if (type == typeof(string)) {
                    value = element.ValueKind == JsonValueKind.String ? element.GetString() : element.GetRawText();
                    return true;
                }
                if (element.ValueKind == JsonValueKind.String) return TryConvert(element.GetString(), target, out value, out error);
                value = element.Deserialize(type, DatamodelJson.Options);
                return true;
            }
            if (raw == null) return accept(target, out error);
            if (type.IsInstanceOfType(raw)) {
                value = raw;
                return true;
            }
            if (raw is string s) return parse(s, type, out value, out error);
            if (type.IsEnum) {
                value = Enum.ToObject(type, raw);
                return true;
            }
            if (raw is Enum e && type == typeof(int)) {
                value = Convert.ToInt32(e, CultureInfo.InvariantCulture);
                return true;
            }
            if (raw is IConvertible && (type.IsPrimitive || type == typeof(decimal))) {
                value = Convert.ChangeType(raw, type, CultureInfo.InvariantCulture);
                return true;
            }
        } catch (Exception ex) when (ex is FormatException or InvalidCastException or OverflowException or JsonException or ArgumentException) {
            error = describe(raw) + " is not a valid " + typeName(type) + ": " + ex.Message;
            return false;
        }
        error = describe(raw) + " is not a valid " + typeName(type) + ".";
        return false;
    }
    static bool accept(Type target, out string? error) {
        if (!target.IsValueType || Nullable.GetUnderlyingType(target) != null) {
            error = null;
            return true;
        }
        error = "null is not a valid " + typeName(target) + ".";
        return false;
    }
    static bool parse(string s, Type type, out object? value, out string? error) {
        var ok = false;
        value = null;
        var inv = CultureInfo.InvariantCulture;
        if (type == typeof(bool)) { ok = bool.TryParse(s, out var v); value = v; }
        else if (type == typeof(int)) { ok = int.TryParse(s, NumberStyles.Integer, inv, out var v); value = v; }
        else if (type == typeof(long)) { ok = long.TryParse(s, NumberStyles.Integer, inv, out var v); value = v; }
        else if (type == typeof(double)) { ok = double.TryParse(s, NumberStyles.Float, inv, out var v); value = v; }
        else if (type == typeof(float)) { ok = float.TryParse(s, NumberStyles.Float, inv, out var v); value = v; }
        else if (type == typeof(decimal)) { ok = decimal.TryParse(s, NumberStyles.Float, inv, out var v); value = v; }
        else if (type == typeof(Guid)) { ok = Guid.TryParse(s, out var v); value = v; }
        else if (type == typeof(TimeSpan)) { ok = TimeSpan.TryParse(s, inv, out var v); value = v; }
        else if (type == typeof(DateTime)) { ok = DateTime.TryParse(s, inv, DateTimeStyles.RoundtripKind, out var v); value = v; }
        else if (type == typeof(DateTimeOffset)) { ok = DateTimeOffset.TryParse(s, inv, DateTimeStyles.RoundtripKind, out var v); value = v; }
        else if (type.IsEnum) { ok = Enum.TryParse(type, s, ignoreCase: true, out var v); value = v; }
        error = ok ? null : "\"" + s + "\" is not a valid " + typeName(type) + ".";
        if (!ok) value = null;
        return ok;
    }
    static string describe(object? raw) => raw switch {
        null => "null",
        string s => "\"" + s + "\"",
        JsonElement e => e.GetRawText(),
        IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
        _ => raw.ToString() ?? "",
    };
    static string typeName(Type type) => type == typeof(int) ? "integer" : type == typeof(long) ? "long integer" : type == typeof(bool) ? "true/false value"
        : type == typeof(double) || type == typeof(float) || type == typeof(decimal) ? "number" : type.Name;
}
