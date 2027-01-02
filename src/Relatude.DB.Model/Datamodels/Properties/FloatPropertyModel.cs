using System.Globalization;
namespace Relatude.DB.Datamodels.Properties;
public class FloatPropertyModel : PropertyModel, IScalarProperty {
    public override bool ExcludeFromTextIndex { get; set; } = false;
    public override PropertyType PropertyType { get => PropertyType.Float; }
    public float DefaultValue { get; set; }
    public float MinValue { get; set; } = float.MinValue;
    public float MaxValue { get; set; } = float.MaxValue;
    public double FacetRangePowerBase { get; set; }
    public int FacetRangeCount { get; set; }
    public override object GetDefaultValue() => DefaultValue;
    public static float ForceValueType(object? value, out bool changed) {
        if (value is float f) {
            changed = false;
            return f;
        }
        changed = true;
        if (value is null) return default;
        if (value is byte bt) return bt;
        if (value is int i) return i;
        if (value is long l) return l;
        if (value is decimal dec) return (float)dec;
        if (value is double d) return (float)d;
        if (value is string && float.TryParse((string)value, CultureInfo.InvariantCulture, out var v)) return v;
        return default;
    }
    public override string GetDefaultValueAsCode() => GetValueAsCode(DefaultValue);
    public override string GetValueAsCode(object? value) => CSharpLiteral.Float(value is float f ? f : 0);
    public override string? GetTextIndex(object value) => value.ToString();
}
