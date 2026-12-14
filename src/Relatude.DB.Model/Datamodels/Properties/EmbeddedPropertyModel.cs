using Relatude.DB.Common;
using System.Text.Json.Serialization;
namespace Relatude.DB.Datamodels.Properties;

public enum EmbeddedValueType {
    //Array,
    //List,
    InnerNodeList,
    InnerNodeMap,
    InnerNode,
}
public enum IncludeTypeOptions {
    ThisTypeAndDescending,
    ThisTypeOnly,
    DescendingTypesOnly
}

public class EmbeddedPropertyModel : PropertyModel {
    public override bool ExcludeFromTextIndex { get; set; } = false;
    public EmbeddedValueType EmbeddedValueType { get; set; }
    public List<Guid> InnerNodeTypes { get; set; } = [];
    public List<string>? InnerNodeTypesNames { get; set; }
    public IncludeTypeOptions IncludeTypes { get; set; } = IncludeTypeOptions.ThisTypeAndDescending;
    /// <summary>
    /// How an editing interface shows the inner nodes; see <see cref="RelationPropertyModel.Display"/>. Inline when
    /// nothing is said, unlike the properties that hold nodes kept elsewhere: inner nodes are the node's own values,
    /// edited where they are. The model's JSON holds it only when it is not Inline (<see cref="DatamodelJson"/>), so
    /// a model that says nothing reads and compares as before.
    /// </summary>
    public DisplayMode Display { get; set; } = DefaultDisplay;
    /// <summary>What <see cref="Display"/> is when nothing is said.</summary>
    public const DisplayMode DefaultDisplay = DisplayMode.Inline;
    /// <summary>Whether an editing interface leaves out uploading files into the field; see <see cref="RelationPropertyModel.HideUpload"/>.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool HideUpload { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int MaxCount { get; set; }

    public Guid KeyProperty { get; set; } = Guid.Empty;
    public string? KeyPropertyName { get; set; }
    [JsonIgnore]
    public Type? _keyTypeInCodeModelForLaterChecks;


    public bool PrependOnAdd { get; set; } = false;
    public override PropertyType PropertyType { get => PropertyType.Embedded; }

    public override string? GetDefaultDeclaration() => EmbeddedValueType == EmbeddedValueType.InnerNode ? "new()" : "[]";
    public override object? GetDefaultValue() => null;
    public static IInnerNodeDataMap ForceValueType(object value, out bool changed) {
        if (value is IInnerNodeDataMap ndm) {
            changed = false;
            return ndm;
        }
        changed = true;
        return null!;
    }
    public override string GetDefaultValueAsCode() => typeof(FileValue).FullName + ".Empty";
    public override string? GetTextIndex(object value) => "";

    public IInnerNodeDataMap CreateInnerNodeDataMap(PropertyPath path, ICollection<NodeData> nodes) {
        if (_cachedKeyPropType == null) throw new Exception("Key property type is not calculated. ");
        return _cachedKeyPropType switch {
            PropertyType.Boolean => new InnerNodeDataMap<bool>(path, KeyProperty, nodes),
            PropertyType.Integer => new InnerNodeDataMap<int>(path, KeyProperty, nodes),
            PropertyType.String => new InnerNodeDataMap<string>(path, KeyProperty, nodes),
            PropertyType.Double => new InnerNodeDataMap<double>(path, KeyProperty, nodes),
            PropertyType.Float => new InnerNodeDataMap<float>(path, KeyProperty, nodes),
            PropertyType.Decimal => new InnerNodeDataMap<decimal>(path, KeyProperty, nodes),
            PropertyType.DateTime => new InnerNodeDataMap<DateTime>(path, KeyProperty, nodes),
            PropertyType.TimeSpan => new InnerNodeDataMap<TimeSpan>(path, KeyProperty, nodes),
            PropertyType.Guid => new InnerNodeDataMap<Guid>(path, KeyProperty, nodes),
            PropertyType.Long => new InnerNodeDataMap<long>(path, KeyProperty, nodes),
            PropertyType.DateTimeOffset => new InnerNodeDataMap<DateTimeOffset>(path, KeyProperty, nodes),
            _ => throw new Exception("Key property " + KeyProperty + " for inner nodes property " + CodeName + " has unsupported type " + _cachedKeyPropType)
        };
    }
    PropertyType? _cachedKeyPropType;
    public Type GetKeyTypeOfPropertyIfPossible(Datamodel dm) {
        if (KeyProperty == InnerNodeDataMap<object>.PropertyIdNodeGuidId) {
            _cachedKeyPropType = PropertyType.Guid;
            return typeof(Guid);
        } else if (KeyProperty == InnerNodeDataMap<object>.PropertyIdNodeIntId) {
            _cachedKeyPropType = PropertyType.Integer;
            return typeof(int);
        } else {
            var bestCommonBase = dm.FindFirstCommonBase(InnerNodeTypes);
            if (!bestCommonBase.AllProperties.TryGetValue(KeyProperty, out var keyPropDef))
                throw new Exception("Embedded property " + GetFullNameBaseType(dm) + " refers to a key property that is not found in the common base type of the inner node types: " + KeyProperty);
            var keyType = keyPropDef.PropertyType;
            _cachedKeyPropType = keyType;
            return keyType switch {
                PropertyType.Boolean => typeof(bool),
                PropertyType.Integer => typeof(int),
                PropertyType.String => typeof(string),
                PropertyType.Double => typeof(double),
                PropertyType.Float => typeof(float),
                PropertyType.Decimal => typeof(decimal),
                PropertyType.DateTime => typeof(DateTime),
                PropertyType.TimeSpan => typeof(TimeSpan),
                PropertyType.Guid => typeof(Guid),
                PropertyType.Long => typeof(long),
                PropertyType.DateTimeOffset => typeof(DateTimeOffset),
                _ => throw new Exception("Key property " + KeyProperty + " for inner nodes property " + GetFullNameBaseType(dm) + " has unsupported type " + keyType)
            };
        }
    }

}
