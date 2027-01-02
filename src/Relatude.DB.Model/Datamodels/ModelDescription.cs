using Relatude.DB.Datamodels.Properties;

namespace Relatude.DB.Datamodels;

/// <summary>A datamodel in the words of its C# code: what a member's type is, and what its attributes come to.</summary>
public static class ModelDescription {
    const string nativeNamespace = "Relatude.DB.Native.Models";

    /// <summary>The engine's own types (users, groups, collections, cultures) and the base type: part of every database, and rarely what is asked about.</summary>
    public static bool IsNative(NodeTypeModel type) => type.Id == NodeConstants.BaseNodeTypeId || isNative(type.Namespace);
    public static bool IsNative(RelationModel relation) => isNative(relation.Namespace);
    static bool isNative(string? ns) => ns != null && (ns == nativeNamespace || ns.StartsWith(nativeNamespace + ".", StringComparison.Ordinal));

    /// <summary>Of Relatude.DB.Web, the CMS or another library of theirs, and not written by whoever makes the application.</summary>
    public static bool IsLibrary(NodeTypeModel type) => type.FullName.StartsWith("Relatude.DB.", StringComparison.Ordinal);

    /// <summary>What a relation links, as "Author 1 -> * Book".</summary>
    public static string Ends(RelationModel r, Datamodel dm) {
        var sources = string.Join(" | ", r.SourceTypes.Select(id => dm.NodeTypes.TryGetValue(id, out var t) ? t.CodeName : id.ToString()));
        var targets = string.Join(" | ", r.TargetTypes.Select(id => dm.NodeTypes.TryGetValue(id, out var t) ? t.CodeName : id.ToString()));
        var arrow = r.RelationType switch {
            RelationType.OneOne => "1 - 1",
            RelationType.OneToOne => "1 -> 1",
            RelationType.OneToMany => "1 -> *",
            RelationType.ManyMany => "* - *",
            RelationType.ManyToMany => "* -> *",
            _ => "?",
        };
        return (sources.Length == 0 ? "?" : sources) + " " + arrow + " " + (targets.Length == 0 ? "?" : targets);
    }

    /// <summary>The C# type a member of this property has, as it appears in the model code.</summary>
    public static string TypeOf(PropertyModel p, Datamodel dm) {
        switch (p) {
            case IntegerPropertyModel i when i.IsEnum:
                return shortName(i.FullEnumTypeName) ?? "int";
            case EnumArrayPropertyModel e:
                return (shortName(e.FullEnumTypeName) ?? "int") + "[]";
            case RelationPropertyModel r: {
                    var related = RelatedTypes(r, dm);
                    var name = related.Length == 0 ? "?" : string.Join(" | ", related.Select(t => t.CodeName));
                    return r.IsMany ? name + "[]" : name;
                }
            case ReferencesPropertyModel rs:
                return "References<" + referenceTarget(rs.NodeTypes, dm) + ">";
            case ReferencePropertyModel rf:
                return "Reference<" + referenceTarget(rf.NodeTypes, dm) + ">";
            case EmbeddedPropertyModel em: {
                    var inner = referenceTarget(em.InnerNodeTypes, dm);
                    if (em.EmbeddedValueType == EmbeddedValueType.InnerNodeMap) {
                        var key = em.KeyPropertyName ?? "key";
                        return "EmbeddedMap<" + key + ", " + inner + ">";
                    }
                    if (em.EmbeddedValueType == EmbeddedValueType.InnerNode) return "EmbeddedOne<" + inner + ">";
                    return "Embedded<" + inner + ">";
                }
        }
        return p.PropertyType switch {
            PropertyType.Boolean => "bool",
            PropertyType.Integer => "int",
            PropertyType.Long => "long",
            PropertyType.Double => "double",
            PropertyType.Float => "float",
            PropertyType.Decimal => "decimal",
            PropertyType.String => "string",
            PropertyType.StringArray => "string[]",
            PropertyType.Guid => "Guid",
            PropertyType.GuidArray => "Guid[]",
            PropertyType.DateTime => "DateTime",
            PropertyType.DateTimeOffset => "DateTimeOffset",
            PropertyType.TimeSpan => "TimeSpan",
            PropertyType.ByteArray => "byte[]",
            PropertyType.FloatArray => "float[]",
            PropertyType.GeoCoordinate => "GeoCoordinate",
            PropertyType.File => "FileValue",
            PropertyType.Password => "PasswordValue",
            _ => p.PropertyType.ToString(),
        };
    }
    /// <summary>What a relation property points at.</summary>
    public static NodeTypeModel[] RelatedTypes(RelationPropertyModel p, Datamodel dm)
        => dm.NodeTypes.TryGetValue(p.NodeTypeOfRelated, out var related) ? [related] : [];

    static string referenceTarget(List<Guid> ids, Datamodel dm) {
        if (ids.Count == 0) return "?";
        return string.Join(" | ", ids.Select(id => dm.NodeTypes.TryGetValue(id, out var t) ? t.CodeName : id.ToString()));
    }
    static string? shortName(string? fullName) {
        if (string.IsNullOrEmpty(fullName)) return null;
        var i = fullName.LastIndexOf('.');
        return i < 0 ? fullName : fullName[(i + 1)..];
    }

    /// <summary>Everything about a property that changes how it behaves: indexes, constraints, markers; and how an editor shows it.</summary>
    public static string[] Notes(PropertyModel p, NodeTypeModel t, Datamodel dm) {
        var notes = new List<string>();
        if (p.Id == NodeConstants.NamePropertyId) notes.Add("name");
        if (p.CodeName == t.NameOfAddressProperty) notes.Add("address");
        if (p.CodeName == t.NameOfCreatedUtcProperty) notes.Add("created utc");
        if (p.CodeName == t.NameOfChangedUtcProperty) notes.Add("changed utc");
        if (p.Indexed) notes.Add("indexed");
        if (p.Indexed && !p.NotFacet && p is not RelationPropertyModel) notes.Add("facet");
        if (p is RelationPropertyModel rel && rel.Facet) notes.Add("facet");
        if (p.UniqueValues) notes.Add("unique");
        if (p.CultureSensitive) notes.Add("culture sensitive");
        if (p.IndexBoost != 0) notes.Add("boost " + p.IndexBoost);
        if (p.IndexType != IndexStorageType.Default) notes.Add(p.IndexType.ToString().ToLowerInvariant() + " index");
        switch (p) {
            case StringPropertyModel s:
                if (s.IndexedByWords) notes.Add("word index");
                if (s.IndexedBySemantic) notes.Add("semantic index");
                if (s.PrefixSearch) notes.Add("prefix search");
                if (s.InfixSearch) notes.Add("infix search");
                if (s.MaxLength != int.MaxValue) notes.Add("max length " + s.MaxLength);
                if (s.MinLength != 0) notes.Add("min length " + s.MinLength);
                if (!string.IsNullOrEmpty(s.RegularExpression)) notes.Add("pattern " + s.RegularExpression);
                if (s.LegalValues != null) notes.Add("legal values " + string.Join("/", s.LegalValues));
                if (!string.IsNullOrEmpty(s.LegalCharacters)) notes.Add("legal characters " + s.LegalCharacters);
                if (s.UniqueValues && s.CaseSensitive) notes.Add("case-sensitive");
                if (s.Trim) notes.Add("trimmed");
                if (s.CaseTransform != CaseTransform.NoTransform) notes.Add(s.CaseTransform == CaseTransform.ToLowerCase ? "lower case" : "upper case");
                if (!string.IsNullOrEmpty(s.DefaultValue)) notes.Add("default \"" + s.DefaultValue + "\"");
                break;
            case IntegerPropertyModel i:
                if (i.MinValue != int.MinValue) notes.Add("min " + i.MinValue);
                if (i.MaxValue != int.MaxValue) notes.Add("max " + i.MaxValue);
                // an enum's legal values are its members, which the type name already says
                if (i.LegalValues != null && !i.IsEnum) notes.Add("legal values " + string.Join("/", i.LegalValues));
                if (i.DefaultValue != 0) notes.Add("default " + i.DefaultValue);
                break;
            case RelationPropertyModel r:
                if (dm.Relations.TryGetValue(r.RelationId, out var relation)) notes.Add("relation " + relation.CodeName);
                if (r.FromTargetToSource) notes.Add("inbound side");
                if (r.TextIndexRelatedContent) notes.Add("indexes related content");
                else if (r.TextIndexRelatedName) notes.Add("indexes related names");
                var rules = relation?.GetDefaultRelationsRules().Of(t.Id, r.FromTargetToSource).Where(x => x.PropertyId == r.Id).ToList();
                if (rules?.Count > 0) notes.Add("rules " + RelationRuleText.Write(rules));
                break;
            case ReferencePropertyModel or ReferencesPropertyModel:
                notes.Add("reference, not a graph edge");
                break;
        }
        if (p.ExcludeFromTextIndex && p is StringPropertyModel) notes.Add("excluded from text index");
        // said only when it is not the kind's own: a list, or for embedded nodes forms in place
        var (display, unsaid) = p switch {
            RelationPropertyModel r => (r.Display, DisplayMode.List),
            ReferencePropertyModel r => (r.Display, DisplayMode.List),
            ReferencesPropertyModel r => (r.Display, DisplayMode.List),
            EmbeddedPropertyModel e => (e.Display, EmbeddedPropertyModel.DefaultDisplay),
            _ => (DisplayMode.List, DisplayMode.List),
        };
        if (display != unsaid) notes.Add("shown as " + display.ToString().ToLowerInvariant());
        return [.. notes];
    }
    /// <summary>What is particular to a type: its indexes, what it is for and what an editor leaves out.</summary>
    public static IEnumerable<string> Notes(NodeTypeModel t, Datamodel dm) {
        if (t.TextIndex == true) yield return "text index";
        if (t.TextIndex == false && !t.IsInnerNode && !t.IsAbstract) yield return "no text index, so no text search finds its nodes";
        if (t.SemanticIndex == true) yield return "semantic index";
        if (t.Hidden) yield return "hidden";
        if (t.IsAbstract) yield return "abstract";
        if (t.IsInnerNode) yield return "embedded only";
        if (t.HasNoPreview) yield return "no preview";
        if (t.HasNoCultures) yield return "no cultures";
        if (t.HasNoRevisions) yield return "no revisions";
        if (t.HasHiddenInCms) yield return "hidden in CMS";
        if (t.MinNoInstances != int.MinValue) yield return "min " + t.MinNoInstances + " instances";
        if (t.MaxNoInstances != int.MaxValue) yield return "max " + t.MaxNoInstances + " instances";
        foreach (var (id, o) in t.PropertyOverrides ?? []) // the inherited members themselves are not listed
            if (!string.IsNullOrWhiteSpace(o.Rules) && t.AllProperties.TryGetValue(id, out var p)) yield return p.CodeName + " rules " + o.Rules.Trim();
        var descendants = t.ThisAndDescendingTypes.Values.Count(d => d.Id != t.Id);
        if (descendants > 0) yield return descendants + " descendant type(s)";
    }
}
