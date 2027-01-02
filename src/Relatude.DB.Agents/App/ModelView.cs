using Relatude.DB.Datamodels;
using Relatude.DB.Datamodels.Properties;
using Relatude.DB.NodeServer.Operations;

namespace Relatude.DB.Agents.App;

/// <summary>A datamodel as a model reads it: a line for each property, and what the database is running with, not what the code says.</summary>
static class ModelView {
    const int mostInFull = 40;

    /// <summary>The application's own types in full, where they are not too many; else their names. With names, those types and the members they inherit.</summary>
    public static object Describe(Datamodel dm, IReadOnlyCollection<string> names, bool native, bool ids) {
        if (names.Count > 0) {
            var types = names.Select(n => TypeOf(dm, n)).DistinctBy(t => t.Id).ToArray();
            var mine = types.SelectMany(t => t.ThisAndAllInheritedTypes.Keys).ToHashSet();
            return new { types = types.Select(t => full(dm, t, inherited: true, ids)), relations = relations(dm, r => r.SourceTypes.Concat(r.TargetTypes).Any(mine.Contains) && (native || !ModelDescription.IsNative(r)), ids) };
        }
        var all = dm.NodeTypes.Values.Where(t => native || !ModelDescription.IsNative(t)).OrderBy(t => t.Namespace, StringComparer.Ordinal).ThenBy(t => t.CodeName, StringComparer.Ordinal).ToArray();
        if (all.Length > mostInFull) {
            return new { types = all.Select(t => t.FullName), note = all.Length + " types: name those you want in full, as types. " };
        }
        var own = all.Where(t => native || !ModelDescription.IsLibrary(t)).ToArray();
        var mineAlone = own.Select(t => t.Id).ToHashSet();
        return new {
            types = own.Select(t => full(dm, t, inherited: false, ids)),
            libraryTypes = some(all.Where(t => !mineAlone.Contains(t.Id)).Select(t => t.FullName)),
            relations = relations(dm, r => native || !ModelDescription.IsNative(r) && (own.Length == all.Length || r.SourceTypes.Concat(r.TargetTypes).Any(mineAlone.Contains)), ids),
            note = own.Length == 0 ? "The application has no node types of its own yet: classes and interfaces in a namespace ending in Relatude.Models become node types as the application starts. " : null,
        };
    }

    static object full(Datamodel dm, NodeTypeModel t, bool inherited, bool ids) => new {
        name = t.FullName,
        id = ids ? t.Id : (Guid?)null,
        kind = t.ModelType.ToString().ToLowerInvariant(),
        inherits = some(t.Parents.Where(p => p != NodeConstants.BaseNodeTypeId).Select(p => dm.NodeTypes.TryGetValue(p, out var parent) ? parent.CodeName : p.ToString())),
        notes = some(ModelDescription.Notes(t, dm)),
        properties = lines(dm, t, t.Properties.Values, ids),
        inheritedProperties = inherited ? lines(dm, t, t.AllProperties.Values.Where(p => !t.Properties.ContainsKey(p.Id)), ids) : null,
    };

    static Dictionary<string, string>? lines(Datamodel dm, NodeTypeModel t, IEnumerable<PropertyModel> properties, bool ids) {
        var found = new Dictionary<string, string>();
        foreach (var p in properties.Where(p => !p.Internal).OrderBy(p => p.CodeName, StringComparer.Ordinal)) {
            var notes = ModelDescription.Notes(p, t, dm);
            found[p.CodeName] = ModelDescription.TypeOf(p, dm) + names(p) + (notes.Length > 0 ? " - " + string.Join(", ", notes) : "") + (ids ? " - " + p.Id : "");
        }
        return found.Count == 0 ? null : found;
    }

    // what an enum's values may be written as
    static string names(PropertyModel p) => p switch {
        IntegerPropertyModel { IsEnum: true, LegalValueNames: { Length: > 0 } n } => " (" + string.Join("|", n) + ")",
        EnumArrayPropertyModel { LegalValueNames: { Length: > 0 } n } => " (" + string.Join("|", n) + ")",
        _ => "",
    };

    static string[]? relations(Datamodel dm, Func<RelationModel, bool> which, bool ids) => some(dm.Relations.Values.Where(which).OrderBy(r => r.CodeName, StringComparer.Ordinal)
        .Select(r => r.CodeName + ": " + ModelDescription.Ends(r, dm) + (r.DisallowCircularReferences ? ", no cycles" : "") + (ids ? " - " + r.Id : "")));

    static string[]? some(IEnumerable<string> lines) => lines.ToArray() is { Length: > 0 } found ? found : null;

    /// <summary>The node type of a name, short or in full; refused with those there are where it is none's, or several types'.</summary>
    public static NodeTypeModel TypeOf(Datamodel dm, string? name) {
        name = name?.Trim() ?? "";
        if (dm.NodeTypesByFullName.TryGetValue(name, out var exact)) return exact;
        if (dm.NodeTypesByShortName.TryGetValue(name, out var types)) {
            if (types.Length == 1) return types[0];
            throw new OperationRefusedException(400, "Several types are named " + name + ": " + string.Join(", ", types.Select(t => t.FullName)) + ". Name one in full. ");
        }
        throw new OperationRefusedException(404, "\"" + name + "\" is not a node type of this datamodel. " + Known(dm));
    }

    public static string Known(Datamodel dm) {
        var names = dm.NodeTypes.Values.Where(t => !ModelDescription.IsNative(t)).Select(t => t.CodeName).Distinct().Order(StringComparer.Ordinal).ToArray();
        return names.Length == 0 ? "The application has none of its own yet. " : "The application's are " + string.Join(", ", names.Take(60)) + (names.Length > 60 ? " and " + (names.Length - 60) + " more" : "") + ". ";
    }
}
