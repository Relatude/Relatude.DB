using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using Relatude.DB.Common;
using Relatude.DB.Datamodels.Properties;

namespace Relatude.DB.Datamodels;

/// <summary>
/// The canonical JSON (de)serialization of a Datamodel, used by JsonFile datamodel sources
/// and anywhere a full round-trip of the model is needed.
/// </summary>
public static class DatamodelJson {
    /// <summary>Options for reading and writing datamodel JSON files.</summary>
    public static readonly JsonSerializerOptions Options = create(stripProvenance: false);
    /// <summary>
    /// Options identical to Options except that provenance (Sources, DatamodelSourceId,
    /// DatamodelSourceFilename) is stripped: what a JSON source file holds, and the base of the
    /// checksums below, so moving a type between sources or renaming a source changes neither.
    /// </summary>
    public static readonly JsonSerializerOptions ChecksumOptions = create(stripProvenance: true);
    /// <summary>
    /// Options for deciding whether two models say the same thing: <see cref="ChecksumOptions"/> with
    /// the derived name fields left out as well (NodeTypesNames, InnerNodeTypesNames, KeyPropertyName).
    /// Those are resolved from the ids they stand next to and differ between a model read from
    /// attributes and one read from JSON or generated code, without meaning anything different.
    /// </summary>
    public static readonly JsonSerializerOptions CompareOptions = create(stripProvenance: true, stripDerived: true);
    /// <summary>
    /// Options for the store's checksum (<see cref="SerializeForChecksum"/>): <see cref="ChecksumOptions"/>
    /// with what only says how a type or a property is shown left out as well (<see cref="NodeTypeModel.Icon"/>,
    /// <see cref="NodeTypeModel.Title"/>, <see cref="NodeTypeModel.Description"/>,
    /// the <see cref="RelationPropertyModel.Display"/>, <see cref="RelationPropertyModel.AllowInlineEditing"/> and <see cref="RelationPropertyModel.HideUpload"/> of the
    /// properties holding other nodes, every property's <see cref="PropertyModel.TitleLayout"/>, <see cref="PropertyModel.Unit"/>,
    /// <see cref="PropertyModel.Height"/>, <see cref="PropertyModel.Width"/> and <see cref="PropertyModel.Title"/>, a string's
    /// <see cref="StringPropertyModel.TextLines"/> and <see cref="StringPropertyModel.EditorStylesheet"/>, a Guid's or Guid[]'s <see cref="GuidPropertyModel.GuidType"/>, a string array's
    /// <see cref="StringArrayPropertyModel.ControlType"/>, and their
    /// overrides), so choosing an icon, a title, a display mode, a title layout, a unit, a size, a number
    /// of lines, what ids are ids of or a list's control does not rebuild the state and every index. A string's <see cref="StringPropertyModel.StringType"/> is written as AnyString when it is
    /// <see cref="StringValueType.SingleLineText"/>, <see cref="StringValueType.MultiLineText"/> or
    /// <see cref="StringValueType.Code"/>, which the store keeps and indexes as it does AnyString: moving between the four
    /// says how the text is edited, not what is stored. The
    /// file analysis switches of a file property are left out too: they decide background work, not what is indexed.
    /// So are the most nodes a property may hold (MaxCount), a rule for writes only, and the rules of a relation's end
    /// (<see cref="RelationPropertyModel.Rules"/>), which are for the application.
    /// So is what nodes may be made of a type (<see cref="NodeTypeModel.IsAbstract"/>, and <see cref="NodeTypeModel.IsInnerNode"/>,
    /// written as false, as every state file before it held it), how an interface edits a type's nodes
    /// (<see cref="NodeTypeModel.NoPreview"/>, <see cref="NodeTypeModel.NoCultures"/>, <see cref="NodeTypeModel.NoRevisions"/>, <see cref="NodeTypeModel.HiddenInCms"/>),
    /// and their overrides.
    /// The editor's checksum (<see cref="Checksum"/>) keeps them: to the editor they are changes of the model.
    /// </summary>
    public static readonly JsonSerializerOptions StateOptions = create(stripProvenance: true, stripPresentation: true);
    static JsonSerializerOptions create(bool stripProvenance, bool stripDerived = false, bool stripPresentation = false) {
        var options = new JsonSerializerOptions {
            PropertyNameCaseInsensitive = true, // accepts files saved with camelCase policies
            ReadCommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true,
            WriteIndented = true,
        };
        options.Converters.Add(new JsonStringEnumConverter());
        options.Converters.Add(new PropertyModelJsonConverter());
        options.Converters.Add(new BrowserSafeInt64Converter());
        options.Converters.Add(new BrowserSafeDecimalConverter());
        var resolver = new DefaultJsonTypeInfoResolver();
        resolver.Modifiers.Add(writeDisplayWhenSaid);
        if (stripProvenance) resolver.Modifiers.Add(stripProvenanceProperties);
        if (stripDerived) resolver.Modifiers.Add(stripDerivedProperties);
        if (stripPresentation) resolver.Modifiers.Add(stripPresentationProperties);
        options.TypeInfoResolver = resolver;
        return options;
    }
    // An embedded property's Display is Inline when nothing is said, which is not the enum's own default (List), so
    // "left out while it is the default" cannot be said with an attribute: left out while Inline, written otherwise,
    // List too. A model that says nothing then writes what it wrote before Inline was the default, and reads as Inline.
    static void writeDisplayWhenSaid(JsonTypeInfo typeInfo) {
        if (typeInfo.Type != typeof(EmbeddedPropertyModel)) return;
        foreach (var p in typeInfo.Properties) {
            if (!p.Name.Equals(nameof(EmbeddedPropertyModel.Display), StringComparison.OrdinalIgnoreCase)) continue;
            p.ShouldSerialize = (_, value) => value is DisplayMode display && display != EmbeddedPropertyModel.DefaultDisplay;
        }
    }
    static void stripPresentationProperties(JsonTypeInfo typeInfo) {
        // every kind of property: where an editor puts its title, the unit beside its control and the control's height
        if (typeof(PropertyModel).IsAssignableFrom(typeInfo.Type)) {
            removeProperty(typeInfo, nameof(PropertyModel.TitleLayout));
            removeProperty(typeInfo, nameof(PropertyModel.Unit));
            removeProperty(typeInfo, nameof(PropertyModel.Height));
            removeProperty(typeInfo, nameof(PropertyModel.Width));
            removeProperty(typeInfo, nameof(PropertyModel.Title));
        }
        if (typeInfo.Type == typeof(GuidPropertyModel) || typeInfo.Type == typeof(GuidArrayPropertyModel)) {
            removeProperty(typeInfo, nameof(GuidPropertyModel.GuidType));
        } else if (typeInfo.Type == typeof(StringArrayPropertyModel)) {
            removeProperty(typeInfo, nameof(StringArrayPropertyModel.ControlType));
        } else if (typeInfo.Type == typeof(StringPropertyModel)) {
            // how many lines a text area shows; and one line or several of plain text is stored as any text is
            removeProperty(typeInfo, nameof(StringPropertyModel.TextLines));
            removeProperty(typeInfo, nameof(StringPropertyModel.EditorStylesheet));
            foreach (var p in typeInfo.Properties) {
                if (p.Get == null || !p.Name.Equals(nameof(StringPropertyModel.StringType), StringComparison.OrdinalIgnoreCase)) continue;
                var get = p.Get;
                p.Get = model => get(model) is StringValueType.SingleLineText or StringValueType.MultiLineText or StringValueType.Code ? StringValueType.AnyString : get(model);
            }
        } else if (typeInfo.Type == typeof(NodeTypeModel)) {
            removeProperty(typeInfo, nameof(NodeTypeModel.Icon));
            removeProperty(typeInfo, nameof(NodeTypeModel.Title));
            removeProperty(typeInfo, nameof(NodeTypeModel.Description));
            removeProperty(typeInfo, nameof(NodeTypeModel.History)); // what the history reader records, which no index holds
            removeProperty(typeInfo, nameof(NodeTypeModel.FormerNames)); // names it answers to, which no index holds
            // what nodes may be made, not how they are stored: IsAbstract is new and left out, and IsInnerNode, which
            // every state file has held as false, is written as false, so a model that sets either rebuilds nothing
            removeProperty(typeInfo, nameof(NodeTypeModel.IsAbstract));
            // how an interface edits the type's nodes
            removeProperty(typeInfo, nameof(NodeTypeModel.NoPreview));
            removeProperty(typeInfo, nameof(NodeTypeModel.NoCultures));
            removeProperty(typeInfo, nameof(NodeTypeModel.NoRevisions));
            removeProperty(typeInfo, nameof(NodeTypeModel.HiddenInCms));
            removeProperty(typeInfo, nameof(NodeTypeModel.ReplaceType)); // what new nodes are made as, not how any is stored
            foreach (var p in typeInfo.Properties) {
                if (p.Get != null && p.Name.Equals(nameof(NodeTypeModel.IsInnerNode), StringComparison.OrdinalIgnoreCase)) p.Get = _ => false;
                if (p.Get != null && p.Name.Equals(nameof(NodeTypeModel.PropertyOverrides), StringComparison.OrdinalIgnoreCase)) {
                    var get = p.Get;
                    p.Get = model => withoutRules(get(model) as Dictionary<Guid, PropertyOverride>);
                }
            }
        } else if (typeInfo.Type == typeof(RelationPropertyModel) || typeInfo.Type == typeof(ReferencePropertyModel)
            || typeInfo.Type == typeof(ReferencesPropertyModel) || typeInfo.Type == typeof(EmbeddedPropertyModel)) {
            removeProperty(typeInfo, nameof(RelationPropertyModel.Display));
            removeProperty(typeInfo, nameof(RelationPropertyModel.AllowInlineEditing));
            removeProperty(typeInfo, nameof(RelationPropertyModel.HideUpload));
            removeProperty(typeInfo, nameof(RelationPropertyModel.MaxCount));
            removeProperty(typeInfo, nameof(RelationPropertyModel.Rules)); // where nodes may go, for the application
        } else if (typeInfo.Type == typeof(RelationModel)) {
            removeProperty(typeInfo, nameof(RelationModel.WriteAccess)); // who may link, not how links are stored
            // nor are the limits, but every state file has held them, as the code says them
            foreach (var p in typeInfo.Properties) {
                if (p.Get is not { } get) continue;
                if (p.Name.Equals(nameof(RelationModel.MaxCountTo), StringComparison.OrdinalIgnoreCase)) p.Get = r => ((RelationModel)r).LimitsInSource?.MaxCountTo ?? get(r);
                else if (p.Name.Equals(nameof(RelationModel.MaxCountFrom), StringComparison.OrdinalIgnoreCase)) p.Get = r => ((RelationModel)r).LimitsInSource?.MaxCountFrom ?? get(r);
                else if (p.Name.Equals(nameof(RelationModel.DisallowCircularReferences), StringComparison.OrdinalIgnoreCase)) p.Get = r => ((RelationModel)r).LimitsInSource?.DisallowCircularReferences ?? get(r);
            }
        } else if (typeInfo.Type == typeof(FilePropertyModel)) {
            removeProperty(typeInfo, nameof(FilePropertyModel.ImageMetaAnalysis));
            removeProperty(typeInfo, nameof(FilePropertyModel.ImageCropModeAnalysis));
            removeProperty(typeInfo, nameof(FilePropertyModel.FileTextIndexing));
            removeProperty(typeInfo, nameof(FilePropertyModel.VideoAndAudioFileTextIndexing));
        } else if (typeInfo.Type == typeof(Datamodel)) {
            // an override of nothing but an icon or a display mode would still leave its entry (and its name) behind
            foreach (var p in typeInfo.Properties) {
                if (p.Get == null || !p.Name.Equals(nameof(Datamodel.Overrides), StringComparison.OrdinalIgnoreCase)) continue;
                var get = p.Get;
                p.Get = model => withoutPresentation(get(model) as DatamodelOverrides);
            }
        }
    }
    // what types override on properties they inherit, as if no rules of a relation were among it
    static Dictionary<Guid, PropertyOverride>? withoutRules(Dictionary<Guid, PropertyOverride>? overrides) {
        if (overrides == null || overrides.Values.All(o => o.Rules == null)) return overrides;
        var copy = new Dictionary<Guid, PropertyOverride>();
        foreach (var (id, o) in overrides) {
            var c = JsonSerializer.Deserialize<PropertyOverride>(JsonSerializer.Serialize(o, Options), Options)!;
            c.Rules = null;
            if (!c.IsEmpty) copy[id] = c;
        }
        return copy.Count == 0 ? null : copy;
    }
    // the overrides as if no icon, title, description, display mode or other presentation were
    // overridden: the types and properties with nothing else overridden are left out. A string kind of plain text is
    // left out too: the property itself says what is stored, with one line or several read as any text
    static bool hasPresentation(PropertyOverride p) => p.Display != null || p.AllowInlineEditing != null || p.HideUpload != null || p.MaxCount != null || p.Rules != null || p.TitleLayout != null || p.Unit != null
        || p.Height != null || p.Width != null || p.Title != null || p.TextLines != null || p.EditorStylesheet != null || p.GuidType != null || p.ControlType != null || p.StringType is StringValueType.SingleLineText or StringValueType.MultiLineText or StringValueType.Code;
    static DatamodelOverrides? withoutPresentation(DatamodelOverrides? overrides) {
        if (overrides == null || overrides.Relations == null && !overrides.NodeTypes.Values.Any(t => t.Icon != null || t.Title != null || t.Description != null || t.History != null
            || t.IsAbstract != null || t.IsInnerNode != null || t.NoPreview != null || t.NoCultures != null || t.NoRevisions != null || t.HiddenInCms != null || t.ReplaceType != null || t.Properties?.Values.Any(hasPresentation) == true)) return overrides;
        var copy = new DatamodelOverrides();
        foreach (var (id, t) in overrides.NodeTypes) {
            var c = JsonSerializer.Deserialize<NodeTypeOverride>(JsonSerializer.Serialize(t, Options), Options)!;
            c.Icon = null;
            c.Title = null;
            c.Description = null;
            c.History = null; // what the history reader records
            c.IsAbstract = null; // what may be made, which the state does not hold
            c.IsInnerNode = null;
            c.NoPreview = null; c.NoCultures = null; c.NoRevisions = null; c.HiddenInCms = null; // how the type's nodes are edited
            c.ReplaceType = null; // what new nodes are made as
            if (c.Properties != null) foreach (var p in c.Properties.Values) {
                    p.Display = null; p.AllowInlineEditing = null; p.HideUpload = null; p.MaxCount = null; p.Rules = null; p.TitleLayout = null; p.Unit = null; p.Height = null; p.Width = null; p.Title = null; p.TextLines = null; p.EditorStylesheet = null; p.GuidType = null; p.ControlType = null;
                    if (p.StringType is StringValueType.SingleLineText or StringValueType.MultiLineText or StringValueType.Code) p.StringType = null;
                }
            copy.NodeTypes[id] = c;
        }
        // nothing of a relation is copied: all that is overridden there is about links to come, which the state does not hold
        copy.RemoveEmpty();
        return copy.NodeTypes.Count == 0 ? null : copy;
    }
    // The model travels through the admin UI, whose JavaScript numbers are doubles: long.MinValue (the
    // default MinValue of every long property) comes back as -9223372036854776000 and decimal.MaxValue as
    // 7.922816251426434E+28, each just outside the type's range, and a draft holding a long or a decimal
    // property could not be read back at all. A number past the range is read as the limit it stands for;
    // anything else reads as before. Written values are untouched.
    sealed class BrowserSafeInt64Converter : JsonConverter<long> {
        public override long Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) {
            if (reader.TokenType == JsonTokenType.String) return long.Parse(reader.GetString()!, System.Globalization.CultureInfo.InvariantCulture);
            if (reader.TryGetInt64(out var value)) return value;
            var d = reader.GetDouble();
            if (d <= long.MinValue) return long.MinValue;
            if (d >= long.MaxValue) return long.MaxValue;
            return (long)Math.Round(d);
        }
        public override void Write(Utf8JsonWriter writer, long value, JsonSerializerOptions options) => writer.WriteNumberValue(value);
    }
    sealed class BrowserSafeDecimalConverter : JsonConverter<decimal> {
        public override decimal Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) {
            if (reader.TokenType == JsonTokenType.String) return decimal.Parse(reader.GetString()!, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture);
            if (reader.TryGetDecimal(out var value)) return value;
            var d = reader.GetDouble();
            if (d <= (double)decimal.MinValue) return decimal.MinValue;
            if (d >= (double)decimal.MaxValue) return decimal.MaxValue;
            return (decimal)d;
        }
        public override void Write(Utf8JsonWriter writer, decimal value, JsonSerializerOptions options) => writer.WriteNumberValue(value);
    }
    static void stripDerivedProperties(JsonTypeInfo typeInfo) {
        if (typeInfo.Type == typeof(ReferencePropertyModel) || typeInfo.Type == typeof(ReferencesPropertyModel)) {
            removeProperty(typeInfo, "NodeTypesNames");
        } else if (typeInfo.Type == typeof(EmbeddedPropertyModel)) {
            removeProperty(typeInfo, nameof(EmbeddedPropertyModel.InnerNodeTypesNames));
            removeProperty(typeInfo, nameof(EmbeddedPropertyModel.KeyPropertyName));
        } else if (typeInfo.Type == typeof(NodeTypeOverride) || typeInfo.Type == typeof(PropertyOverride) || typeInfo.Type == typeof(RelationOverride)) {
            // the names next to the ids are for people reading the file, and follow the model when written
            removeProperty(typeInfo, nameof(NodeTypeOverride.Name));
        }
    }
    static void stripProvenanceProperties(JsonTypeInfo typeInfo) {
        if (typeInfo.Type == typeof(Datamodel)) {
            removeProperty(typeInfo, nameof(Datamodel.Sources));
        } else if (typeInfo.Type == typeof(NodeTypeModel)) {
            removeProperty(typeInfo, nameof(NodeTypeModel.DatamodelSourceId));
            removeProperty(typeInfo, nameof(NodeTypeModel.DatamodelSourceFilename));
        } else if (typeInfo.Type == typeof(RelationModel)) {
            removeProperty(typeInfo, nameof(RelationModel.DatamodelSourceId));
            removeProperty(typeInfo, nameof(RelationModel.DatamodelSourceFilename));
        }
    }
    static void removeProperty(JsonTypeInfo typeInfo, string name) {
        for (var i = typeInfo.Properties.Count - 1; i >= 0; i--)
            if (typeInfo.Properties[i].Name.Equals(name, StringComparison.OrdinalIgnoreCase))
                typeInfo.Properties.RemoveAt(i);
    }
    public static string Serialize(Datamodel datamodel) => JsonSerializer.Serialize(datamodel, Options);
    public static string SerializeForChecksum(Datamodel datamodel) => JsonSerializer.Serialize(datamodel, StateOptions);
    /// <summary>
    /// A stable identity of what the model says, ignoring where it came from and the derived name
    /// fields (<see cref="CompareOptions"/>). Two models with the same checksum define the same types,
    /// relations and properties with the same settings, whatever order they were added in: the JSON
    /// is put in canonical form first (<see cref="CanonicalJson"/>). This is the datamodel editor's
    /// checksum; the store's state file uses <see cref="SerializeForChecksum"/> directly.
    /// </summary>
    public static Guid Checksum(Datamodel datamodel) => CanonicalJson(datamodel, CompareOptions).GenerateHashGuid();
    /// <summary>
    /// The value serialized with the given options and rewritten so that two values that say the same
    /// give the same text: the members of every object are sorted by name, lists of type ids are
    /// sorted, and there is no whitespace. Needed because the model's dictionaries (NodeTypes,
    /// Relations, Properties) serialize in insertion order, and that order depends on who built the
    /// model: the editor appends a new type at the end of the list, the loader places it after the
    /// other types of its source. The same model must still compare equal, or a draft written into
    /// compiled source code is never recognized as active once the application is rebuilt.
    /// </summary>
    public static string CanonicalJson<T>(T value, JsonSerializerOptions options) {
        var node = JsonSerializer.SerializeToNode(value, options);
        return canonical(node, null, false)?.ToJsonString() ?? "null";
    }
    /// <summary>
    /// The members holding overrides (<see cref="Datamodel.Overrides"/>, <see cref="NodeTypeModel.PropertyOverrides"/>).
    /// Inside them an object that is empty overrides nothing - what is left of an override that was reset -
    /// so it is left out of the canonical form, and no overrides, null and empty ones all read the same.
    /// </summary>
    static readonly HashSet<string> overrideMembers = new(StringComparer.OrdinalIgnoreCase) { nameof(Datamodel.Overrides), nameof(NodeTypeModel.PropertyOverrides) };
    /// <summary>
    /// The lists of type ids in the model classes. They are sets - the types a type inherits, the
    /// types a relation or a reference property points to - so their order carries no meaning, and
    /// the loaders do not agree on it (reflection lists the base class first, the editor keeps the
    /// order the user picked). Only lists are sorted: <c>NodeTypes</c> is also the name of the model's
    /// dictionary of types, which is an object and is left alone.
    /// </summary>
    static readonly HashSet<string> idSetLists = new(StringComparer.OrdinalIgnoreCase) {
        nameof(NodeTypeModel.Parents), nameof(RelationModel.SourceTypes), nameof(RelationModel.TargetTypes),
        nameof(ReferencePropertyModel.NodeTypes), nameof(EmbeddedPropertyModel.InnerNodeTypes),
    };
    static JsonNode? canonical(JsonNode? node, string? name, bool inOverrides) {
        switch (node) {
            case JsonObject obj: {
                    var sorted = new JsonObject();
                    foreach (var member in obj.OrderBy(m => m.Key, StringComparer.Ordinal)) {
                        var overrides = inOverrides || overrideMembers.Contains(member.Key);
                        var value = canonical(member.Value, member.Key, overrides);
                        if (overrides && value is null or JsonObject { Count: 0 }) continue;
                        sorted[member.Key] = value;
                    }
                    return sorted;
                }
            case JsonArray array: {
                    var items = array.Select(item => canonical(item, null, inOverrides)).ToList();
                    if (name != null && idSetLists.Contains(name) && items.All(i => i is JsonValue v && v.GetValueKind() == JsonValueKind.String))
                        items.Sort((a, b) => string.CompareOrdinal(a!.GetValue<string>(), b!.GetValue<string>()));
                    return new JsonArray(items.ToArray());
                }
            default:
                return node?.DeepClone(); // a value; nodes cannot be shared between parents, hence the copy
        }
    }
    /// <summary>
    /// The content of one JSON datamodel source file holding the given node types and relations:
    /// only those, without the built in base type, without the source list and without provenance
    /// (the loader stamps the source and file name back on when it reads the file). This is what the
    /// datamodel editor writes when it saves a model back into a JsonFile source.
    /// </summary>
    public static string SerializeForSourceFile(Datamodel datamodel, IEnumerable<Guid> nodeTypeIds, IEnumerable<Guid> relationIds) {
        var part = new Datamodel();
        part.NodeTypes.Clear(); // the base type is implied
        foreach (var id in nodeTypeIds) {
            if (id == NodeConstants.BaseNodeTypeId) continue;
            part.NodeTypes.Add(id, datamodel.NodeTypes[id]);
        }
        foreach (var id in relationIds) part.Relations.Add(id, datamodel.Relations[id]);
        return JsonSerializer.Serialize(part, ChecksumOptions);
    }
    public static Datamodel Deserialize(string json) {
        var datamodel = JsonSerializer.Deserialize<Datamodel>(json, Options);
        if (datamodel == null) throw new Exception("The datamodel JSON is empty or contains only null. ");
        normalizeIds(datamodel);
        return datamodel;
    }
    // Node types, relations and properties sit in dictionaries keyed by their id, so hand-written
    // files do not have to repeat the id inside each object: an omitted Id adopts the key, and a
    // disagreeing Id is an error.
    static void normalizeIds(Datamodel datamodel) {
        foreach (var (key, nodeType) in datamodel.NodeTypes) {
            if (nodeType.Id == Guid.Empty) nodeType.Id = key;
            else if (nodeType.Id != key) throw new Exception("The node type " + nodeType.FullName
                + " is keyed as " + key + " but declares the id " + nodeType.Id + ". Remove the Id or make it match the key. ");
            foreach (var (propertyKey, property) in nodeType.Properties) {
                if (property.Id == Guid.Empty) property.Id = propertyKey;
                else if (property.Id != propertyKey) throw new Exception("The property " + nodeType.CodeName + "." + property.CodeName
                    + " is keyed as " + propertyKey + " but declares the id " + property.Id + ". Remove the Id or make it match the key. ");
            }
        }
        foreach (var (key, relation) in datamodel.Relations) {
            if (relation.Id == Guid.Empty) relation.Id = key;
            else if (relation.Id != key) throw new Exception("The relation " + relation.CodeName
                + " is keyed as " + key + " but declares the id " + relation.Id + ". Remove the Id or make it match the key. ");
        }
    }
}
