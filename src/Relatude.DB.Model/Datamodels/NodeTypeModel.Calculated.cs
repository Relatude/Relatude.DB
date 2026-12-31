using System.Text;
using System.Text.Json.Serialization;
using Relatude.DB.Datamodels.Properties;
namespace Relatude.DB.Datamodels {
    public partial class NodeTypeModel {
        // Calculated and not part of Json serialization: ( by default only {get set} properties are serialized )
        public readonly Dictionary<Guid, PropertyModel> AllProperties = [];
        public readonly Dictionary<string, PropertyModel> AllPropertiesByName = new(StringComparer.OrdinalIgnoreCase);
        public readonly Dictionary<string, Guid> AllPropertyIdsByName = new(StringComparer.OrdinalIgnoreCase);
        public readonly Dictionary<Guid, NodeTypeModel> ThisAndAllInheritedTypes = [];
        public readonly Dictionary<Guid, NodeTypeModel> ThisAndDescendingTypes = [];
        // per type, so they honour what this type and its base types override (PropertyOverrides):
        public readonly List<PropertyModel> TextIndexProperties = [];
        internal readonly Dictionary<Guid, object?> DefaultValues = [];
        internal readonly Dictionary<Guid, int> IndexBoosts = [];
        /// <summary>
        /// The value a node of this type reads for the property while it has none stored, and starts with
        /// when it is created: the property's default, unless this type or one of its base types overrides
        /// it. Use this rather than <see cref="PropertyModel.GetDefaultValue"/> wherever the node's type is
        /// known. Valid once the model is initialized.
        /// </summary>
        public object? GetDefaultValue(PropertyModel property) => DefaultValues.TryGetValue(property.Id, out var value) ? value : property.GetDefaultValue();
        (PropertyModel property, object? shared)[]? _defaultsOfMissing;
        /// <summary>
        /// The non-null defaults a node read from storage gets where nothing is stored. shared is null where each
        /// node needs its own object from <see cref="GetDefaultValue"/>: an empty password can be changed in place.
        /// </summary>
        public (PropertyModel property, object? shared)[] GetDefaultsOfMissing() {
            if (_defaultsOfMissing != null) return _defaultsOfMissing;
            var defaults = new List<(PropertyModel, object?)>();
            foreach (var p in AllProperties.Values) {
                // the node's own dates are on the record, not among its values; a mirror's mark is held only by a mirror
                if (p.PropertyType == PropertyType.Relation || NodeConstants.IsNodeDateProperty(p.Id) || p.Id == NodeConstants.SystemMirrorOfPropertyId) continue;
                var value = GetDefaultValue(p);
                if (value == null) continue;
                var same = value is ValueType or string || ReferenceEquals(value, GetDefaultValue(p));
                defaults.Add((p, same ? value : null));
            }
            return _defaultsOfMissing = [.. defaults];
        }
        /// <summary>The default this type gives the property in place of the property's own, when it overrides it.</summary>
        public bool TryGetOverriddenDefaultValue(Guid propertyId, out object? value) => DefaultValues.TryGetValue(propertyId, out value);
        /// <summary>How many extra times the property's text goes into this type's text index: the property's boost, unless the type overrides it.</summary>
        public int GetIndexBoost(PropertyModel property) => IndexBoosts.TryGetValue(property.Id, out var boost) ? boost : property.IndexBoost;
        /// <summary>Whether nodes of the type have a name: it inherits IName (<see cref="NodeConstants.NamePropertyId"/>).</summary>
        public bool HasName => AllProperties.ContainsKey(NodeConstants.NamePropertyId);
        /// <summary>Whether the type, or one it inherits from, says <see cref="NoPreview"/>. Valid once the model is initialized.</summary>
        public bool HasNoPreview => ThisAndAllInheritedTypes.Values.Any(t => t.NoPreview);
        /// <summary>Whether the type, or one it inherits from, says <see cref="NoCultures"/>. Valid once the model is initialized.</summary>
        public bool HasNoCultures => ThisAndAllInheritedTypes.Values.Any(t => t.NoCultures);
        /// <summary>Whether the type, or one it inherits from, says <see cref="NoRevisions"/>. Valid once the model is initialized.</summary>
        public bool HasNoRevisions => ThisAndAllInheritedTypes.Values.Any(t => t.NoRevisions);
        /// <summary>Whether the type, or one it inherits from, says <see cref="HiddenInCms"/>. Valid once the model is initialized.</summary>
        public bool HasHiddenInCms => ThisAndAllInheritedTypes.Values.Any(t => t.HiddenInCms);
        /// <summary>
        /// The group that reads nodes of the type that name none themselves: <see cref="DefaultReadAccess"/>, else that of
        /// the closest type it inherits from that names one, else unspecified. Valid once the model is initialized.
        /// </summary>
        [JsonIgnore] public Guid EffectiveReadAccess => firstOf(DefaultReadAccess, InheritedReadAccess);
        /// <summary>As <see cref="EffectiveReadAccess"/>, for <see cref="DefaultEditViewAccess"/>.</summary>
        [JsonIgnore] public Guid EffectiveEditViewAccess => firstOf(DefaultEditViewAccess, InheritedEditViewAccess);
        /// <summary>As <see cref="EffectiveReadAccess"/>, for <see cref="DefaultEditAccess"/>.</summary>
        [JsonIgnore] public Guid EffectiveEditAccess => firstOf(DefaultEditAccess, InheritedEditAccess);
        /// <summary>As <see cref="EffectiveReadAccess"/>, for <see cref="DefaultPublishAccess"/>.</summary>
        [JsonIgnore] public Guid EffectivePublishAccess => firstOf(DefaultPublishAccess, InheritedPublishAccess);
        static Guid firstOf(Guid own, Guid inherited) => own != NodeConstants.UserGroupUnspecified ? own : inherited;
        internal Guid InheritedReadAccess, InheritedEditViewAccess, InheritedEditAccess, InheritedPublishAccess;
        /// <summary>The type this one replaces where nodes are made (<see cref="ReplaceType"/>, resolved), Guid.Empty for none. Valid once the model is initialized.</summary>
        public Guid ReplacesTypeId;
        /// <summary>The type new nodes of this type are made as (<see cref="Datamodel.ReplacementOf"/>), Guid.Empty when it is not replaced. Valid once the model is initialized.</summary>
        public Guid ReplacedByTypeId;
        /// <summary>What a node of this type stored under a former property is read as: this type's <see cref="FormerPropertyIds"/> and those of the types it inherits from.</summary>
        public readonly Dictionary<Guid, Guid> AllFormerPropertyIds = [];
        public override string ToString() {
            return (string.IsNullOrEmpty(Namespace) ? string.Empty : Namespace + ".") + CodeName;
        }
    }
}
