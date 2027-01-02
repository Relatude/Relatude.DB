using System.Globalization;
namespace Relatude.DB.Datamodels.Properties;
public class DoublePropertyModel : PropertyModel, IScalarProperty {
    public override bool ExcludeFromTextIndex { get; set; } = false;
    public override PropertyType PropertyType { get => PropertyType.Double; }
    public double DefaultValue { get; set; }
    public double MinValue { get; set; } = double.MinValue;
    public double MaxValue { get; set; } = double.MaxValue;
    public double FacetRangePowerBase { get; set; }
    public int FacetRangeCount { get; set; }
    public override object GetDefaultValue() => DefaultValue;
    public static double ForceValueType(object? value, out bool changed) {
        if (value is double d) {
            changed = false;
            return d;
        }
        changed = true;
        if (value is null) return default;
        if (value is byte bt) return bt;
        if (value is int i) return i;
        if (value is long l) return l;
        if (value is decimal dec) return (double)dec;
        if (value is float f) return f;
        if (value is string && double.TryParse((string)value, CultureInfo.InvariantCulture, out var v)) return v;
        return default;
    }
    public override string GetDefaultValueAsCode() => GetValueAsCode(DefaultValue);
    public override string GetValueAsCode(object? value) => CSharpLiteral.Double(value is double d ? d : 0);
    public override string? GetTextIndex(object value) => value.ToString();
}
