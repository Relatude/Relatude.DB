using System.Reflection;
using System.Text.Json.Serialization;
using Relatude.DB.Datamodels.Properties;
namespace Relatude.DB.Datamodels;
public partial class Datamodel {
    public Datamodel() {
        var baseModel = new NodeTypeModel() {
            Id = NodeConstants.BaseNodeTypeId,
            CodeName = "INode",
            ModelType = ModelType.Interface,
            Namespace = "Relatude.Datamodels",
        };
        foreach (var p in getBaseProperties()) baseModel.Properties.Add(p.Id, p);
        NodeTypes.Add(baseModel.Id, baseModel);
    }
    public Dictionary<Guid, NodeTypeModel> NodeTypes { get; set; } = new();
    public Dictionary<Guid, RelationModel> Relations { get; set; } = new();

    /// <summary>
    /// Metadata about the datamodel sources this model was combined from. Types and relations
    /// refer back to these through their DatamodelSourceId.
    /// </summary>
    public List<DatamodelSource> Sources { get; set; } = new();

    /// <summary>
    /// The source id assigned to types and relations as they are added. Set by the source loader
    /// while a configured source is loading; outside of that it is DatamodelSource.CodeSourceId,
    /// so types added directly from code (e.g. in the OnDatamodelInit event) are tagged as code.
    /// </summary>
    [JsonIgnore]
    public Guid CurrentSourceId { get; set; } = DatamodelSource.CodeSourceId;

    /// <summary>
    /// What the source loader has to say about the sources it read: a source that turned out to hold
    /// no model types, a file or folder that is not there. None of it stops the model from loading - a
    /// source with nothing in it is a source that has nothing in it yet - but it is worth a line in the
    /// log and a note in the editor, since it is also what a typo looks like. Not serialized: it
    /// describes one load of the sources, not the model.
    /// </summary>
    [JsonIgnore]
    public readonly List<string> SourceNotices = new();

    [JsonIgnore] // not serialized
    public readonly HashSet<Assembly> Assemblies = new();

    // Emitted images of in-memory compiled model assemblies (simple name -> raw bytes).
    // Needed as metadata references when compiling mappers, since these assemblies have no Location.
    [JsonIgnore]
    public readonly Dictionary<string, byte[]> AssemblyImages = new(StringComparer.OrdinalIgnoreCase);

    volatile IReadOnlyDictionary<Guid, TypedValuesFactory>? _valueFactories;
    /// <summary>
    /// Makes the typed values of each node type, once a store has generated their classes. A node read before, or
    /// of a type without one, holds <see cref="GenericValues"/>. Replaced as a whole: nodes are read on many threads.
    /// </summary>
    [JsonIgnore]
    public IReadOnlyDictionary<Guid, TypedValuesFactory>? ValueFactories { get => _valueFactories; set => _valueFactories = value; }

    /// <summary>
    /// Fills in the text search switches of every node type (TextIndex, SemanticIndex,
    /// InstantTextIndexing). A type that does not set one takes it from its base types - the most specific
    /// base that sets it, the way an overridden member is found in C# - and what is still unset after that
    /// is the database default given here. Also gives the properties a type asks a value index or a facet
    /// for (Indexed and NotFacet in its <see cref="NodeTypeModel.PropertyOverrides"/>) what it asks for.
    /// Changes the types and properties in place, which is why only the store calls it: a model written
    /// back into its sources must keep a switch it inherits unset, and a request with the type that
    /// makes it.
    /// </summary>
    public void SetIndexDefaults(bool enableTextIndexByDefault, bool enableSemanticIndexByDefault, bool enableInstantIndexing) {
        EnsureInitalization(); // the inheritance closures are needed
        var text = inheritedSwitches(t => t.TextIndex, nameof(NodeTypeModel.TextIndex));
        var semantic = inheritedSwitches(t => t.SemanticIndex, nameof(NodeTypeModel.SemanticIndex));
        var instant = inheritedSwitches(t => t.InstantTextIndexing, nameof(NodeTypeModel.InstantTextIndexing));
        foreach (var n in NodeTypes.Values) {
            if (!n.TextIndex.HasValue) n.TextIndexOrigin = text[n.Id].HasValue ? SwitchOrigin.Inherited : SwitchOrigin.Default;
            n.TextIndex = text[n.Id];
            n.SemanticIndex = semantic[n.Id];
            n.InstantTextIndexing = instant[n.Id];
            if (n.SemanticIndex == true) n.TextIndex = true; // as for a type that sets it itself (see EnsureInitalization)
        }
        foreach (var n in NodeTypes.Values) {
            if (!n.TextIndex.HasValue)
                n.TextIndex = enableTextIndexByDefault;
            if (!n.SemanticIndex.HasValue) {
                n.SemanticIndex = enableSemanticIndexByDefault;
                if (enableSemanticIndexByDefault)
                    n.TextIndex = true;
            }
            if(!n.InstantTextIndexing.HasValue)
                n.InstantTextIndexing = enableInstantIndexing;
        }
        keepRequests();
    }

    /// <summary>
    /// Resolves a switch every type may set or leave unset, such as <see cref="NodeTypeModel.History"/>: a type
    /// that sets it has its own, one that does not takes it from the most specific types it inherits from that
    /// set it (when they agree), and what is still unset is <paramref name="default"/>. Unlike
    /// <see cref="SetIndexDefaults"/> it changes nothing in the types. The model must be initialized.
    /// </summary>
    public Dictionary<Guid, bool> ResolveSwitch(Func<NodeTypeModel, bool?> get, string name, bool @default) {
        EnsureInitalization();
        var result = new Dictionary<Guid, bool>();
        foreach (var (id, value) in inheritedSwitches(get, name)) result[id] = value ?? @default;
        return result;
    }

    /// <summary>
    /// The icon a node type is shown with: its own <see cref="NodeTypeModel.Icon"/>, else that of the closest
    /// type it inherits from that has one - its direct base types first, in the order it lists them, then
    /// theirs. Null when no type in its line has one. Reads the declared icons, so it gives the same answer
    /// before and after the model is initialized.
    /// </summary>
    public string? GetIcon(NodeTypeModel type) {
        var seen = new HashSet<Guid> { type.Id };
        var level = new List<NodeTypeModel> { type };
        while (level.Count > 0) {
            foreach (var t in level) if (!string.IsNullOrWhiteSpace(t.Icon)) return t.Icon;
            var next = new List<NodeTypeModel>();
            foreach (var t in level) {
                foreach (var id in t.Parents) if (seen.Add(id) && NodeTypes.TryGetValue(id, out var parent)) next.Add(parent);
            }
            level = next;
        }
        return null;
    }

}