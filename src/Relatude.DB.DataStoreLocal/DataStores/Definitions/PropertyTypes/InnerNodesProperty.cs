using Relatude.DB.AI;
using Relatude.DB.Common;
using Relatude.DB.Datamodels;
using Relatude.DB.Datamodels.Properties;
using Relatude.DB.IO;


namespace Relatude.DB.DataStores.Definitions.PropertyTypes;

internal class EmbeddedProperty : Property, ICountLimitedProperty {
    readonly EmbeddedPropertyModel _model;
    public EmbeddedProperty(PropertyModel pm, Definition def) : base(pm, def) {
        _model = (EmbeddedPropertyModel)pm;
        MaxCount = _model.EmbeddedValueType == EmbeddedValueType.InnerNode && (_model.MaxCount <= 0 || _model.MaxCount > 1) ? 1 : _model.MaxCount;
    }
    public int MaxCount { get; }
    public int CountOf(object? value) => value is IInnerNodeDataMap map ? map.Count : 0;
    public override PropertyType PropertyType => PropertyType.Embedded;
    public override object ForceValueType(object value, out bool changed) {
        if (value is IInnerNodeDataMap ndm) {
            changed = false;
            return ndm;
        }
        changed = true;
        return null!;
    }
    public override void ValidateValue(object value, INodeData node) {
    }
    bool _anyAbstract;
    HashSet<Guid> _innerTypes = [];
    Dictionary<Guid, Guid[]> _embeddedByType = [];
    internal override void Initalize(DataStoreLocal store, Definition def, SettingsLocal config, IIOProvider io, AIEngine? ai) {
        _anyAbstract = def.NodeTypes.Values.Any(t => t.Model.IsAbstract);
        _embeddedByType = def.NodeTypeIndex.EmbeddedPropertiesByType;
        _innerTypes = [.. def.NodeTypes.Values.Select(t => t.Model).Where(t => _model.IncludeTypes switch {
            IncludeTypeOptions.ThisTypeOnly => _model.InnerNodeTypes.Contains(t.Id),
            IncludeTypeOptions.DescendingTypesOnly => !_model.InnerNodeTypes.Contains(t.Id) && _model.InnerNodeTypes.Any(t.ThisAndAllInheritedTypes.ContainsKey),
            _ => _model.InnerNodeTypes.Any(t.ThisAndAllInheritedTypes.ContainsKey),
        }).Select(t => t.Id)];
    }
    /// <summary>Whether the property takes inner nodes of the type, as its model says (its types, and IncludeTypes).</summary>
    public bool Takes(Guid nodeTypeId) => _innerTypes.Contains(nodeTypeId);
    /// <summary>
    /// The inner nodes written from outside, as a transaction brings them.
    /// None of them, at any depth, may be made of an abstract type (<see cref="NodeTypeModel.IsAbstract"/>). One the
    /// node holds already, by its id, is kept as it is, so a type marked abstract after its inner nodes were made does
    /// not stop the node they are in from being saved.
    /// And a mirror stays a mirror (see <see cref="keepMirrors"/>).
    /// </summary>
    public override object TransformFromOuterToInnerValue(object value, INodeData? oldNodeData, QueryContext ctx) {
        if (value is not IInnerNodeDataMap map) return value;
        IInnerNodeDataMap? oldMap = oldNodeData != null && oldNodeData.TryGetValue(Id, out var old) ? old as IInnerNodeDataMap : null;
        // one walk of what is written, for both
        HashSet<Guid>? held = null;
        if (_anyAbstract && oldMap != null) collectIds(oldMap, held = []);
        var holdsMirror = false;
        check(map, held, ref holdsMirror);
        // nothing more where neither what is written nor what is stored holds a mirror
        var storedHolds = oldMap != null && Definition.NodeTypeIndex.Mirrors.Any && Definition.NodeTypeIndex.Mirrors.TryGetMirrored(oldNodeData!.__Id, out _);
        if (!storedHolds && !holdsMirror) return value;
        return keepMirrors(map, storedHolds ? oldMap : null, ctx);
    }
    static void collectIds(IInnerNodeDataMap map, HashSet<Guid> ids) {
        foreach (var inner in map) {
            if (inner == null) continue;
            if (inner.Id != Guid.Empty) ids.Add(inner.Id);
            foreach (var v in inner.Values) if (v.Value is IInnerNodeDataMap nested) collectIds(nested, ids);
        }
    }
    // refuses a new inner node of an abstract type, and says whether any inner node is a mirror
    void check(IInnerNodeDataMap map, HashSet<Guid>? held, ref bool holdsMirror) {
        foreach (var inner in map) {
            if (inner == null) continue;
            if (_anyAbstract) {
                var isNew = inner.Id == Guid.Empty || held == null || !held.Contains(inner.Id);
                if (isNew && Definition.NodeTypes.TryGetValue(inner.NodeType, out var type) && type.Model.IsAbstract) {
                    throw new ValueConstraintException(type.Model.FullName + " is abstract, so no node is of the type itself: " + CodeName
                        + " can hold inner nodes of the types inheriting from it, not of " + type.Model.CodeName + ". ", Id);
                }
            }
            foreach (var v in inner.Values) {
                if (v.Value is IInnerNodeDataMap nested) check(nested, held, ref holdsMirror);
                else if (v.PropertyId == NodeConstants.SystemMirrorOfPropertyId) holdsMirror = true;
            }
        }
    }
    /// <summary>
    /// A mirror stays a mirror, whatever a write sends in its place: a reader is handed the content a mirror shows,
    /// and no writer can be trusted to send the mark back. For each inner node written, at any depth:
    /// one that carries the mark is stored as the mark alone; one that carries none, where the stored list holds a
    /// mirror of its id, is that mirror; any other is an inner node as ever. And a stored mirror that what is written
    /// lacks is kept, where it was among those that stayed, when the writer was not handed it (the node it names is
    /// there, but shows this writer nothing: see <see cref="MirrorRead.Shown"/>) and the list has room for it. So a
    /// mirror is made by writing the mark, removed by leaving the item out, and made content again by writing the
    /// content under another id. The same list is returned when nothing in it needed changing.
    /// </summary>
    IInnerNodeDataMap keepMirrors(IInnerNodeDataMap written, IInnerNodeDataMap? stored, QueryContext ctx) {
        List<NodeData>? items = null; // made at the first item that differs
        var at = 0;
        HashSet<Guid>? writtenIds = null;
        foreach (var inner in written) {
            var item = inner;
            NodeData? was = null;
            stored?.TryGetById(inner.Id, out was);
            if (inner.MirrorMark is { } mark) {
                refuseBadMark(mark);
                if (inner.ValueCount != 1) item = NodeData.Mirror(inner.Id, inner.NodeType, mark);
            } else if (was?.MirrorMark != null) {
                item = was;
            } else if (_embeddedByType.TryGetValue(inner.NodeType, out var nestedIds)) {
                foreach (var nestedId in nestedIds) {
                    if (!inner.TryGetValue(nestedId, out var v) || v is not IInnerNodeDataMap nested) continue;
                    IInnerNodeDataMap? nestedStored = was != null && was.TryGetValue(nestedId, out var s) ? s as IInnerNodeDataMap : null;
                    if (Definition.Properties[nestedId] is not EmbeddedProperty nestedList) continue;
                    var kept = nestedList.keepMirrors(nested, nestedStored, ctx);
                    if (ReferenceEquals(kept, nested)) continue;
                    if (ReferenceEquals(item, inner)) item = inner.CopySharing();
                    item.AddOrUpdate(nestedId, kept);
                }
            }
            if (stored != null) (writtenIds ??= []).Add(inner.Id);
            if (items == null && !ReferenceEquals(item, inner)) {
                items = new(written.Count + 1);
                foreach (var before in written) {
                    if (items.Count == at) break;
                    items.Add(before);
                }
            }
            items?.Add(item);
            at++;
        }
        if (stored != null) {
            // the stored mirrors left out: after the stored item before it that is still there, else first
            Guid? after = null;
            foreach (var was in stored) {
                if (writtenIds != null && writtenIds.Contains(was.Id)) {
                    after = was.Id;
                    continue;
                }
                if (was.MirrorMark is not { } mark) continue;
                var count = items?.Count ?? at;
                if (MaxCount > 0 && count >= MaxCount) continue; // no room: what was written has the place
                if (Definition.Store.IsMirrorShown(mark, this, ctx, out var gone) || gone) continue; // left out by the writer, or nothing left to show
                items ??= [.. written];
                var index = after is { } id ? items.FindIndex(i => i.Id == id) + 1 : 0;
                items.Insert(index, was);
                after = was.Id;
            }
        }
        return items == null ? written : _model.CreateInnerNodeDataMap(written.PropertyPath!, items);
    }
    // from the datamodel alone: nothing is read to check a mirror
    void refuseBadMark(Guid[] mark) {
        if (mark.Length != 2 || mark[0] == Guid.Empty || !Definition.Properties.TryGetValue(mark[1], out var named) || named is not EmbeddedProperty) {
            throw new ValueConstraintException("A mirror in " + CodeName + " does not say what it shows: its mark is the id of a node and the id of an embedded property of that node, "
                + "whose content it shows. Add one with AddMirror, which takes the embedded property itself. ", Id);
        }
        if (_model.KeyProperty != InnerNodeDataMap<Guid>.PropertyIdNodeGuidId) {
            throw new ValueConstraintException(CodeName + " is keyed by a property of its inner nodes, so it cannot hold a mirror: two mirrors of one node would have the same key. "
                + "A mirror goes in a list keyed by the inner node's id, as Embedded<T> is. ", Id);
        }
    }
    /// <summary>
    /// Whether what is written (<paramref name="v1"/>) is what is stored (<paramref name="v2"/>). A stored mirror and
    /// an item written under its id, with no mark or the same one, are the same: the item is what a reader was handed
    /// in the mirror's place, and it is stored as that mirror again.
    /// </summary>
    public override bool AreValuesEqual(object v1, object v2) {
        IInnerNodeDataMap? ndm1 = v1 as IInnerNodeDataMap;
        IInnerNodeDataMap? ndm2 = v2 as IInnerNodeDataMap;
        if (ndm1 == null && ndm2 == null) return true;
        if (ndm1 == null || ndm2 == null) return false;
        if (ndm1.Count != ndm2.Count) return false;
        var values1 = ndm1.ToList();
        var values2 = ndm2.ToList();
        for (var i = 0; i < values1.Count; i++) {
            var node1 = values1[i];
            var node2 = values2[i];
            if (node2.MirrorMark is { } stored) {
                if (node1.Id != node2.Id || (node1.MirrorMark is { } written && !written.AsSpan().SequenceEqual(stored))) return false;
                continue;
            }
            // a mark written where none is stored is a value the stored one lacks: told apart below
            var props1 = node1.Values.ToArray();
            var props2 = node2.Values.ToArray();
            if (props1.Length != props2.Length) return false;
            for (var j = 0; j < props1.Length; j++) {
                var p1 = props1[j];
                var p2 = props2[j];
                if (p1.PropertyId != p2.PropertyId) return false;
                var propDef = Definition.Properties[p1.PropertyId];
                if (!propDef.AreValuesEqual(p1.Value, p2.Value)) return false;
            }
        }
        return true;
    }
}
