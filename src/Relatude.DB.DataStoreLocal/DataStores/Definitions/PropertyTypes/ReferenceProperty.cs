using Relatude.DB.AI;
using Relatude.DB.Common;
using Relatude.DB.Datamodels;
using Relatude.DB.Datamodels.Properties;
using Relatude.DB.IO;

namespace Relatude.DB.DataStores.Definitions.PropertyTypes;

internal class ReferenceProperty : ValueProperty<Guid> {
    List<Guid> _nodeTypes;
    Dictionary<Guid, bool> _isTypeValidCache = new();
    IncludeTypeOptions _includeTypeOptions;
    public ReferenceProperty(ReferencePropertyModel pm, Definition def) : base(pm, def) {
        DefaultValue = pm.DefaultValue;
        _nodeTypes = pm.NodeTypes;
        _includeTypeOptions = pm.IncludeTypes;
    }
    protected override void WriteValue(Guid v, IAppendStream stream) => stream.WriteGuid(v);
    protected override Guid ReadValue(IReadStream stream) => stream.ReadGuid();
    public Guid DefaultValue;
    public override PropertyType PropertyType => PropertyType.Reference;
    public override void ValidateValue(object value, INodeData node) => ValidateValue(value, node, null);
    public override void ValidateValue(object value, INodeData node, INodeData? stored) {
        if (value is not Guid guid) throw new ArgumentException("Value must be a Guid.");
        if (guid == Guid.Empty) return;
        // validate type:
        Guid suggestedTypeId;
        if (node.Id == guid) {
            suggestedTypeId = node.NodeType;
        } else {
            if(Definition.Store.TryGetNodeType(guid, out var typeId)) {
                suggestedTypeId = typeId;
            } else {
                // the node may have been deleted since the reference was written
                if (stored != null && stored.TryGetValue(Id, out var held) && held is Guid heldGuid && heldGuid == guid) return;
                throw new ArgumentException($"Property '{CodeName}' expects a reference to a node of type '{string.Join(", ", _nodeTypes.Select(t => Definition.NodeTypes[t].CodeName))}', but the provided value is not a valid node.");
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
        throw new ArgumentException($"Property '{CodeName}' expects a reference to a node of type '{string.Join(", ", _nodeTypes.Select(t => Definition.NodeTypes[t].CodeName))}', but the provided value is of type '{Definition.NodeTypes[suggestedTypeId].CodeName}'.");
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
    public override bool SatisfyValueRequirement(object? value1, object? value2, ValueRequirement requirement) {
        var v1 = (Guid)value1!;
        var v2 = (Guid)value2!;
        return requirement switch {
            ValueRequirement.Equal => v1 == v2,
            ValueRequirement.NotEqual => v1 != v2,
            _ => throw new NotSupportedException(),
        };
    }
    public override bool AreValuesEqual(object v1, object v2) {
        if (v1 is Guid g1 && v2 is Guid g2) return g1 == g2;
        return false;
    }
}

