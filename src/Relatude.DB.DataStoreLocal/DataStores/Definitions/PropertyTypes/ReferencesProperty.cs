using Relatude.DB.Common;
using Relatude.DB.Datamodels;
using Relatude.DB.Datamodels.Properties;
namespace Relatude.DB.DataStores.Definitions.PropertyTypes;

/// <summary>
/// An ordered multi-reference stored as a Guid[] on the node. Inherits the guid-array index and
/// facet machinery from <see cref="GuidArrayProperty"/> and adds the reference semantics of
/// <see cref="ReferenceProperty"/>: per-element target-type validation and facet buckets decorated
/// with the referenced node's display name.
/// </summary>
internal class ReferencesProperty : GuidArrayProperty, ICountLimitedProperty {
    List<Guid> _nodeTypes;
    Dictionary<Guid, bool> _isTypeValidCache = new(); // pure memo; mutated only under the store's write lock
    IncludeTypeOptions _includeTypeOptions;
    public ReferencesProperty(ReferencesPropertyModel pm, Definition def) : base(pm, def) {
        _nodeTypes = pm.NodeTypes;
        _includeTypeOptions = pm.IncludeTypes;
        MaxCount = pm.MaxCount;
    }
    public int MaxCount { get; }
    public int CountOf(object? value) => value is Guid[] guids ? guids.Count(g => g != Guid.Empty) : 0;
    public override PropertyType PropertyType => PropertyType.References;
    public override void ValidateValue(object value, INodeData node) => ValidateValue(value, node, null);
    public override void ValidateValue(object value, INodeData node, INodeData? stored) {
        if (value is not Guid[] guids) throw new ArgumentException("Value must be a Guid array.");
        foreach (var guid in guids) {
            if (guid == Guid.Empty) continue; // tolerated, like the scalar reference's unset value
            validateElement(guid, node, stored);
        }
    }
    void validateElement(Guid guid, INodeData node, INodeData? stored) {
        Guid suggestedTypeId;
        if (node.Id == guid) {
            suggestedTypeId = node.NodeType; // self-reference: node not yet in store
        } else {
            if (Definition.Store.TryGetNodeType(guid, out var typeId)) {
                suggestedTypeId = typeId;
            } else {
                // the node may have been deleted since the reference was written
                if (stored != null && stored.TryGetValue(Id, out var held) && held is Guid[] heldGuids && Array.IndexOf(heldGuids, guid) >= 0) return;
                throw new ArgumentException($"Property '{CodeName}' expects references to nodes of type '{string.Join(", ", _nodeTypes.Select(t => Definition.NodeTypes[t].CodeName))}', but the value '{guid}' is not a valid node.");
            }
        }
        if (_isTypeValidCache.TryGetValue(suggestedTypeId, out var isValid)) {
            if (isValid) return;
        } else {
            var suggestedType = Definition.NodeTypes[suggestedTypeId];
            foreach (var allowedTypeId in _nodeTypes) {
                switch (_includeTypeOptions) {
                    case IncludeTypeOptions.ThisTypeAndDescending:
                        if (suggestedType.Model.ThisAndAllInheritedTypes.ContainsKey(allowedTypeId)) {
                            _isTypeValidCache[suggestedTypeId] = true;
                            return;
                        }
                        break;
                    case IncludeTypeOptions.ThisTypeOnly:
                        if (allowedTypeId == suggestedTypeId) {
                            _isTypeValidCache[suggestedTypeId] = true;
                            return;
                        }
                        break;
                    case IncludeTypeOptions.DescendingTypesOnly:
                        if (allowedTypeId != suggestedTypeId && suggestedType.Model.ThisAndAllInheritedTypes.ContainsKey(allowedTypeId)) {
                            _isTypeValidCache[suggestedTypeId] = true;
                            return;
                        }
                        break;
                    default:
                        break;
                };
            }
            _isTypeValidCache[suggestedTypeId] = false;
        }
        throw new ArgumentException($"Property '{CodeName}' expects references to nodes of type '{string.Join(", ", _nodeTypes.Select(t => Definition.NodeTypes[t].CodeName))}', but the value '{guid}' is of type '{Definition.NodeTypes[suggestedTypeId].CodeName}'.");
    }
    public override Facets GetDefaultFacets(Facets? given, QueryContext ctx) {
        var facets = base.GetDefaultFacets(given, ctx); // buckets are the referenced node guids
        var converter = Definition.Store.GetOuterConverter(ctx); // the context resolved once for every bucket
        foreach (var v in facets.Values) {
            if (v.ExplicitDisplayName != null) continue;
            if (v.Value is Guid guid) v.DisplayName = nameOfNode(guid, converter);
            else if (v.Value is string s && Guid.TryParse(s, out var parsed)) v.DisplayName = nameOfNode(parsed, converter); // given buckets may arrive as guid strings
        }
        return facets;
    }
    // the referenced node's name in the version the context reads
    string nameOfNode(Guid guid, OuterConverter converter) {
        if (guid == Guid.Empty) return "(none)";
        var db = Definition.Store;
        if (db._guids.TryGetId(guid, out var id) && db._nodes.TryGet(id, out var node, out _)
            && converter.TryToReadable(node, out var outer) && NodeName.Of(outer) is { } name) return name;
        return guid.ToString(); // referenced node gone (stale index value), unread, not the reader's to read or unnamed: the raw guid
    }
}
