using Relatude.DB.Web.Models;
using Relatude.DB.Datamodels;
using Relatude.DB.Nodes;

namespace Relatude.DB.Web.Rendering;

/// <summary>
/// Which templates a node type may use (<see cref="Fits"/>), and what it gets when it names none
/// (<see cref="Choose"/>): the template or code default for the type itself, else for its nearest base
/// type, else a template listing no types. A template as close as a code default wins; anything else
/// equally close is ambiguous.
/// </summary>
public static class TemplateRules {
    /// <summary>The steps from a node type up to each of its base types, the type itself at 0.</summary>
    public static Dictionary<Guid, int> Distances(Datamodel dm, Guid typeId) {
        var steps = new Dictionary<Guid, int> { [typeId] = 0 };
        var queue = new Queue<Guid>([typeId]);
        while (queue.TryDequeue(out var id)) {
            if (!dm.NodeTypes.TryGetValue(id, out var type)) continue;
            foreach (var parent in directParents(dm, type)) {
                if (steps.TryAdd(parent, steps[id] + 1)) queue.Enqueue(parent);
            }
        }
        return steps;
    }

    // An interface's Parents hold every interface it inherits, the way reflection lists them, so leave out
    // those that are already a base type of another parent.
    static IEnumerable<Guid> directParents(Datamodel dm, NodeTypeModel type) =>
        type.Parents.Where(p => !type.Parents.Any(q => q != p && dm.NodeTypes.TryGetValue(q, out var other) && other.ThisAndAllInheritedTypes.ContainsKey(p)));

    /// <summary>Whether a node of the type may use the template: it lists the type or one of its base types, or lists none.</summary>
    public static bool Fits(Datamodel dm, Guid typeId, ITemplate template) =>
        distance(Distances(dm, typeId), template) != null;

    /// <summary>What content of the type gets when it sets no template. Pass no templates for content that cannot have one.</summary>
    public static TemplateChoice Choose(Datamodel dm, Guid typeId, IEnumerable<ITemplate> templates, ContentRenderingOptions options) {
        var steps = Distances(dm, typeId);
        var closest = nearest(templates, t => distance(steps, t), out var templateSteps);
        var defaults = nearest(options.Defaults.Keys, t => dm.NodeTypesByFullName.TryGetValue(t.FullName!, out var m) && steps.TryGetValue(m.Id, out var s) ? s : null, out var defaultSteps);
        if (closest.Count > 0 && templateSteps <= defaultSteps) return closest.Count == 1 ? new(closest[0]) : new(TiedTemplates: closest);
        if (defaults.Count > 0) return defaults.Count == 1 ? new(Default: defaults[0]) : new(TiedDefaults: defaults);
        return new();
    }

    static List<T> nearest<T>(IEnumerable<T> items, Func<T, int?> distanceOf, out int best) {
        best = int.MaxValue;
        var found = new List<T>();
        foreach (var item in items) {
            if (distanceOf(item) is not int d || d > best) continue;
            if (d < best) {
                best = d;
                found.Clear();
            }
            found.Add(item);
        }
        return found;
    }

    // null: the template is not for this type; int.MaxValue: it lists no type, so it is the last choice
    static int? distance(Dictionary<Guid, int> steps, ITemplate template) {
        if (template.NodeTypes is not { Length: > 0 } types) return int.MaxValue;
        int? best = null;
        foreach (var id in types) {
            if (steps.TryGetValue(id, out var s) && (best == null || s < best)) best = s;
        }
        return best;
    }

    public static string TypeName(Datamodel dm, Guid typeId) => dm.NodeTypes.TryGetValue(typeId, out var type) ? type.CodeName : typeId.ToString();

    /// <summary>The view named after a type: its name without a leading I, so IArticle gives Article.</summary>
    public static string ViewName(string typeName) {
        var name = typeName[(typeName.LastIndexOf('.') + 1)..];
        return name.Length > 1 && name[0] == 'I' && char.IsUpper(name[1]) ? name[1..] : name;
    }

    internal static string NotForType(Datamodel dm, string pageName, Guid typeId, ITemplate template) {
        var type = TypeName(dm, typeId);
        var forTypes = string.Join(", ", template.NodeTypes.Select(id => TypeName(dm, id)));
        return $"\"{pageName}\" is a {type} and uses the template \"{template.Name}\", which is for {forTypes} only. "
            + $"Give it a template made for {type}, or add {type} to the template's node types.";
    }

    public static string Ambiguous(Datamodel dm, Guid typeId, TemplateChoice choice) {
        var type = TypeName(dm, typeId);
        if (choice.TiedDefaults is { } defaults) {
            return $"A {type} matches the code defaults for {string.Join(" and ", defaults.Select(t => t.Name))} equally directly. "
                + $"Add a code default for {type} itself, or give it a template.";
        }
        var tied = choice.TiedTemplates!;
        var keys = string.Join(" and ", tied.Select(t => $"\"{t.Name}\""));
        return tied[0].NodeTypes is { Length: > 0 }
            ? $"A {type} without a template matches the templates {keys} equally directly. Set the page's template, or list {type} directly in only one of them."
            : $"A {type} without a template has only the templates {keys} to fall back on, and none of them lists node types. Give all but one of them node types.";
    }

    // Every template, kept until a template is written (TemplatePlugin calls Changed) or the datamodel changes.
    sealed record TemplateCache(Datamodel Model, int Version, ITemplate[] Templates);
    static TemplateCache? _cache;
    static int _version;

    /// <summary>Says the templates changed, so <see cref="All"/> reads them again: for code that writes templates in a store without <c>TemplatePlugin</c>.</summary>
    public static void Changed() => Interlocked.Increment(ref _version);
    public static int Version => Volatile.Read(ref _version);

    /// <summary>Every template in the store.</summary>
    public static IReadOnlyList<ITemplate> All(NodeStore db) {
        var model = db.Datastore.Datamodel;
        var version = Volatile.Read(ref _version);
        if (_cache is { } c && c.Model == model && c.Version == version) return c.Templates;
        var all = db.Query<ITemplate>().Execute().ToArray();
        _cache = new TemplateCache(model, version, all);
        return all;
    }
}

/// <summary>What <see cref="TemplateRules.Choose"/> found: a template, a code default by its type, a tie, or nothing.</summary>
public sealed record TemplateChoice(ITemplate? Template = null, Type? Default = null,
    IReadOnlyList<ITemplate>? TiedTemplates = null, IReadOnlyList<Type>? TiedDefaults = null) {
    public bool Tied => TiedTemplates != null || TiedDefaults != null;
}
