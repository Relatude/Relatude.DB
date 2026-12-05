using Relatude.DB.Common;
using Relatude.DB.Datamodels;
using Relatude.DB.Datamodels.Properties;
using Relatude.DB.Nodes;
using System.Text;

namespace Relatude.DB.CodeGeneration;

/// <summary>
/// Generates, for every node type, the class that holds the values of its nodes in typed fields
/// (<see cref="TypedValues"/>), and the list of them the store hands to the datamodel. From the datamodel alone:
/// the classes refer to no model type, so a store without the model assembly can generate them too.
/// </summary>
internal static class TypedValuesGen {
    internal const string Namespace = "Relatude.DB.Generated";
    internal const string ListFieldName = "All";
    /// <summary>The <see cref="TypeGuidAttribute"/> of the generated list of classes, which is no mapper.</summary>
    internal static readonly Guid ListId = new("5d1f6f5e-0b6c-4f2e-9a56-3c1a7e0b2d41");
    static readonly string _base = typeof(TypedValues).FullName!;
    static readonly string _shape = typeof(ValueShape).FullName!;
    static readonly string _kind = typeof(ValueKind).FullName!;

    public static List<(string className, string code)> Generate(Datamodel datamodel) {
        var types = datamodel.NodeTypes.Values.Where(t => t.Id != NodeConstants.BaseNodeTypeId).ToList();
        var code = types.Select(t => (className(t), classOf(t))).ToList();
        var sb = new StringBuilder();
        sb.AppendLine("namespace " + Namespace + ";");
        sb.AppendLine("[" + typeof(TypeGuidAttribute).FullName + "(Guid = \"" + ListId + "\")]");
        sb.AppendLine("public static class TypedValuesList {");
        var entry = "System.Collections.Generic.KeyValuePair<" + _shape + ", System.Func<" + _base + ">>";
        sb.AppendLine("public static readonly " + entry + "[] " + ListFieldName + " = new " + entry + "[] {");
        foreach (var t in types) sb.AppendLine("new " + entry + "(" + className(t) + ".S, () => new " + className(t) + "()),");
        sb.AppendLine("};");
        sb.AppendLine("}");
        code.Add(("TypedValuesList", sb.ToString()));
        return code;
    }
    static string className(NodeTypeModel type) => "Values_" + type.Id.ToString("N");
    internal static string FullClassName(NodeTypeModel type) => Namespace + "." + className(type);
    internal static List<(PropertyModel property, ValueKind kind, int slot)> Slots(NodeTypeModel type) =>
        type.AllProperties.Values.Select(p => (property: p, kind: ValueShape.KindOf(p)))
            .Where(s => s.kind != null).Select((s, slot) => (s.property, kind: s.kind!.Value, slot)).ToList();
    static string classOf(NodeTypeModel type) {
        var slots = Slots(type);
        var sb = new StringBuilder();
        sb.AppendLine("namespace " + Namespace + ";");
        sb.AppendLine("// " + type.FullName);
        sb.AppendLine("public sealed class " + className(type) + " : " + _base + " {");
        sb.AppendLine("public static readonly " + _shape + " S = new " + _shape + "(new System.Guid(\"" + type.Id + "\"),");
        sb.AppendLine("new System.Guid[] { " + string.Join(", ", slots.Select(s => "new System.Guid(\"" + s.property.Id + "\")")) + " },");
        sb.AppendLine("new " + _kind + "[] { " + string.Join(", ", slots.Select(s => _kind + "." + s.kind)) + " });");
        sb.AppendLine("public override " + _shape + " Shape => S;");
        foreach (var s in slots) sb.AppendLine("public " + FieldType(s.kind) + " " + CodeUtils.GuidName(s.property.Id) + "; // " + s.property.CodeName);
        foreach (var byType in slots.GroupBy(s => accessor(s.kind))) {
            var isObject = byType.Key == "Object";
            var valueType = isObject ? "object" : FieldType(byType.First().kind);
            sb.AppendLine("public override " + valueType + " Get" + byType.Key + "(int slot) {");
            sb.AppendLine("switch (slot) {");
            foreach (var s in byType) sb.AppendLine("case " + s.slot + ": return " + CodeUtils.GuidName(s.property.Id) + ";");
            sb.AppendLine("default: return base.Get" + byType.Key + "(slot);");
            sb.AppendLine("}}");
            sb.AppendLine("protected override void Put" + byType.Key + "(int slot, " + valueType + " value) {");
            sb.AppendLine("switch (slot) {");
            foreach (var s in byType) sb.AppendLine("case " + s.slot + ": " + CodeUtils.GuidName(s.property.Id) + " = " + (isObject ? "(" + FieldType(s.kind) + ")" : "") + "value; break;");
            sb.AppendLine("default: base.Put" + byType.Key + "(slot, value); break;");
            sb.AppendLine("}}");
        }
        var words = (slots.Count + 63) / 64;
        if (words > 1) {
            for (var word = 1; word < words; word++) sb.AppendLine("ulong _present" + word + ";");
            sb.AppendLine("protected override ref ulong PresentBeyond(int word) {");
            sb.AppendLine("switch (word) {");
            for (var word = 1; word < words; word++) sb.AppendLine("case " + word + ": return ref _present" + word + ";");
            sb.AppendLine("default: return ref base.PresentBeyond(word);");
            sb.AppendLine("}}");
        }
        sb.AppendLine("}");
        return sb.ToString();
    }
    // the Get and Put of TypedValues a kind goes through
    static string accessor(ValueKind kind) => kind < ValueKind.Utf8 ? kind.ToString() : "Object";
    internal static string FieldType(ValueKind kind) => kind switch {
        ValueKind.Bool => "bool",
        ValueKind.Int32 => "int",
        ValueKind.Int64 => "long",
        ValueKind.Double => "double",
        ValueKind.Single => "float",
        ValueKind.Decimal => "decimal",
        ValueKind.Guid => "System.Guid",
        ValueKind.DateTime => "System.DateTime",
        ValueKind.DateTimeOffset => "System.DateTimeOffset",
        ValueKind.TimeSpan => "System.TimeSpan",
        ValueKind.GeoCoordinate => typeof(GeoCoordinate).FullName!,
        ValueKind.Utf8 or ValueKind.ByteArray => "byte[]",
        ValueKind.String => "string",
        ValueKind.StringArray => "string[]",
        ValueKind.GuidArray => "System.Guid[]",
        ValueKind.Int32Array => "int[]",
        ValueKind.SingleArray => "float[]",
        ValueKind.File => typeof(FileValue).FullName!,
        ValueKind.Password => typeof(PasswordValue).FullName!,
        ValueKind.Embedded => typeof(IInnerNodeDataMap).FullName!,
        _ => throw new NotSupportedException("No field for " + kind),
    };
}
