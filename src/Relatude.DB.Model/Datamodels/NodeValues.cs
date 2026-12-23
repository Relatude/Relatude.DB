using System.Diagnostics.CodeAnalysis;

namespace Relatude.DB.Datamodels;

public abstract class NodeValues {
    static readonly object _true = true, _false = false;
    /// <summary>One object for each of the two values, where a new one would be made for every value read.</summary>
    public static object Boxed(bool value) => value ? _true : _false;
    public abstract int Count { get; }
    public abstract IEnumerable<PropertyEntry<object>> Items { get; }
    public abstract bool Contains(Guid propertyId);
    public abstract bool TryGet(Guid propertyId, [MaybeNullWhen(false)] out object value);
    public abstract void Add(Guid propertyId, object? value);
    public abstract void Set(Guid propertyId, object? value);
    public abstract void Remove(Guid propertyId);
    public abstract NodeValues Copy();
    /// <summary>New values holding the same objects: embedded lists are shared, not copied as <see cref="Copy"/> copies them.</summary>
    public abstract NodeValues CopyShallow();
    public abstract void Freeze();
}

public sealed class GenericValues(Properties<object> properties) : NodeValues {
    readonly Properties<object> _properties = properties;
    public override int Count => _properties.Count;
    public override IEnumerable<PropertyEntry<object>> Items => _properties.Items;
    public override bool Contains(Guid propertyId) => _properties.ContainsKey(propertyId);
    public override bool TryGet(Guid propertyId, [MaybeNullWhen(false)] out object value) => _properties.TryGetValue(propertyId, out value);
    public override void Add(Guid propertyId, object? value) => _properties.Add(propertyId, value);
    public override void Set(Guid propertyId, object? value) => _properties[propertyId] = value!;
    public override void Remove(Guid propertyId) => _properties.RemoveIfPresent(propertyId);
    public override NodeValues Copy() => new GenericValues(new Properties<object>(_properties));
    public override NodeValues CopyShallow() => new GenericValues(new Properties<object>(_properties));
    public override void Freeze() {
        foreach (var v in _properties.Items) if (v.Value is IInnerNodeDataMap map) map.MakeReadOnly();
    }
}
