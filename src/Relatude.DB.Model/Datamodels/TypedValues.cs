using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using System.Runtime.InteropServices;
using Relatude.DB.Common;
using Relatude.DB.Datamodels.Properties;

namespace Relatude.DB.Datamodels;

/// <summary>What the field of a property in <see cref="TypedValues"/> is: those up to <see cref="Utf8"/> are read as a new object.</summary>
public enum ValueKind : byte {
    Bool, Int32, Int64, Double, Single, Decimal, Guid, DateTime, DateTimeOffset, TimeSpan, GeoCoordinate,
    /// <summary>A string held as its UTF-8 bytes, half the size of a string for most text: the text a node is indexed by.</summary>
    Utf8,
    String, StringArray, GuidArray, Int32Array, ByteArray, SingleArray, File, Password, Embedded,
}

public sealed class ValueShape {
    readonly int[] _table; // slot + 1 at the hash of its id, 0 where free
    readonly int _mask;
    public ValueShape(Guid nodeTypeId, Guid[] ids, ValueKind[] kinds) {
        if (ids.Length != kinds.Length) throw new ArgumentException("A kind for every property is needed. ");
        NodeTypeId = nodeTypeId;
        Ids = ids;
        Kinds = kinds;
        var size = 4;
        while (size < ids.Length * 2) size *= 2;
        _table = new int[size];
        _mask = size - 1;
        for (var slot = 0; slot < ids.Length; slot++) {
            var i = ids[slot].GetHashCode() & _mask;
            while (_table[i] != 0) {
                if (ids[_table[i] - 1] == ids[slot]) throw new ArgumentException("The property " + ids[slot] + " has two slots. ");
                i = (i + 1) & _mask;
            }
            _table[i] = slot + 1;
        }
        Embedded = [.. Enumerable.Range(0, kinds.Length).Where(slot => kinds[slot] == ValueKind.Embedded)];
        var fields = 40 + (kinds.Length - 1) / 64 * 8; // the object and what every instance holds, then the fields
        foreach (var kind in kinds) {
            fields += kind switch {
                ValueKind.Bool => 1,
                ValueKind.Int32 or ValueKind.Single => 4,
                ValueKind.Decimal or ValueKind.Guid or ValueKind.DateTimeOffset or ValueKind.GeoCoordinate => 16,
                _ => 8,
            };
        }
        FixedBytes = (fields + 7) / 8 * 8;
    }
    internal int FixedBytes { get; }
    public Guid NodeTypeId { get; }
    public Guid[] Ids { get; }
    public ValueKind[] Kinds { get; }
    public int Count => Ids.Length;
    internal int[] Embedded { get; }
    /// <summary>The slot of a property, -1 for one without a field.</summary>
    public int SlotOf(Guid propertyId) {
        var i = propertyId.GetHashCode() & _mask;
        while (true) {
            var slot = _table[i] - 1;
            if (slot < 0) return -1;
            if (Ids[slot] == propertyId) return slot;
            i = (i + 1) & _mask;
        }
    }
    /// <summary>How typed values hold a property; null for one they have no field for: a relation, one of the node's own dates, or a mirror's mark.</summary>
    public static ValueKind? KindOf(PropertyModel property) {
        if (NodeConstants.IsNodeDateProperty(property.Id) || property.Id == NodeConstants.SystemMirrorOfPropertyId) return null;
        return property.PropertyType switch {
            PropertyType.Boolean => ValueKind.Bool,
            PropertyType.Integer => ValueKind.Int32,
            PropertyType.Long => ValueKind.Int64,
            PropertyType.Double => ValueKind.Double,
            PropertyType.Float => ValueKind.Single,
            PropertyType.Decimal => ValueKind.Decimal,
            PropertyType.Guid or PropertyType.Reference => ValueKind.Guid,
            PropertyType.DateTime => ValueKind.DateTime,
            PropertyType.DateTimeOffset => ValueKind.DateTimeOffset,
            PropertyType.TimeSpan => ValueKind.TimeSpan,
            PropertyType.GeoCoordinate => ValueKind.GeoCoordinate,
            PropertyType.String => property.Id == NodeConstants.SystemTextIndexPropertyId ? ValueKind.Utf8 : ValueKind.String,
            PropertyType.StringArray => ValueKind.StringArray,
            PropertyType.GuidArray or PropertyType.References => ValueKind.GuidArray,
            PropertyType.EnumArray => ValueKind.Int32Array,
            PropertyType.ByteArray => ValueKind.ByteArray,
            PropertyType.FloatArray => ValueKind.SingleArray,
            PropertyType.File => ValueKind.File,
            PropertyType.Password => ValueKind.Password,
            PropertyType.Embedded => ValueKind.Embedded,
            _ => null,
        };
    }
}

/// <summary>
/// The values of a node in the fields of a class generated for its node type, with a bit per field for whether the
/// node has a value there. A value with no field, or not of its field's type, is held beside the fields. Answers as
/// <see cref="GenericValues"/>, except that a property is held once, values are listed in field order, and a null
/// over a number or a date is stored as what the property's type makes of null.
/// </summary>
public abstract class TypedValues : NodeValues {
    static readonly object?[] _frozen = [];
    ulong _present;
    Properties<object>? _beside;
    // by slot, what a read boxed or decoded: a write reads its values many times. _frozen once cached, which holds none
    object?[]? _reads;

    public abstract ValueShape Shape { get; }
    /// <summary>The bits of slots 64 and up, 64 to a word: generated for a type with that many properties.</summary>
    protected virtual ref ulong PresentBeyond(int word) => throw noField(word << 6);
    ref ulong presentWord(int slot) {
        if (slot < 64) return ref _present;
        return ref PresentBeyond(slot >> 6);
    }
    public bool Has(int slot) => (presentWord(slot) >> (slot & 63) & 1) != 0;
    public bool HasValuesBeside => _beside != null && _beside.Count > 0;
    bool isFrozen => ReferenceEquals(_reads, _frozen);
    Exception noField(int slot) => new InvalidOperationException(GetType().Name + " has no field of that type at slot " + slot + ". ");

    // The fields by slot, generated: a read of a slot not set gives the default of its type.
    public virtual bool GetBool(int slot) => throw noField(slot);
    public virtual int GetInt32(int slot) => throw noField(slot);
    public virtual long GetInt64(int slot) => throw noField(slot);
    public virtual double GetDouble(int slot) => throw noField(slot);
    public virtual float GetSingle(int slot) => throw noField(slot);
    public virtual decimal GetDecimal(int slot) => throw noField(slot);
    public virtual Guid GetGuid(int slot) => throw noField(slot);
    public virtual DateTime GetDateTime(int slot) => throw noField(slot);
    public virtual DateTimeOffset GetDateTimeOffset(int slot) => throw noField(slot);
    public virtual TimeSpan GetTimeSpan(int slot) => throw noField(slot);
    public virtual GeoCoordinate GetGeoCoordinate(int slot) => throw noField(slot);
    /// <summary>A field that is a reference: a string, an array, a file, a password, embedded nodes, the UTF-8 bytes of <see cref="ValueKind.Utf8"/>.</summary>
    public virtual object? GetObject(int slot) => throw noField(slot);
    protected virtual void PutBool(int slot, bool value) => throw noField(slot);
    protected virtual void PutInt32(int slot, int value) => throw noField(slot);
    protected virtual void PutInt64(int slot, long value) => throw noField(slot);
    protected virtual void PutDouble(int slot, double value) => throw noField(slot);
    protected virtual void PutSingle(int slot, float value) => throw noField(slot);
    protected virtual void PutDecimal(int slot, decimal value) => throw noField(slot);
    protected virtual void PutGuid(int slot, Guid value) => throw noField(slot);
    protected virtual void PutDateTime(int slot, DateTime value) => throw noField(slot);
    protected virtual void PutDateTimeOffset(int slot, DateTimeOffset value) => throw noField(slot);
    protected virtual void PutTimeSpan(int slot, TimeSpan value) => throw noField(slot);
    protected virtual void PutGeoCoordinate(int slot, GeoCoordinate value) => throw noField(slot);
    protected virtual void PutObject(int slot, object? value) => throw noField(slot);

    public void SetBool(int slot, bool value) { writing(); PutBool(slot, value); wrote(slot); }
    public void SetInt32(int slot, int value) { writing(); PutInt32(slot, value); wrote(slot); }
    public void SetInt64(int slot, long value) { writing(); PutInt64(slot, value); wrote(slot); }
    public void SetDouble(int slot, double value) { writing(); PutDouble(slot, value); wrote(slot); }
    public void SetSingle(int slot, float value) { writing(); PutSingle(slot, value); wrote(slot); }
    public void SetDecimal(int slot, decimal value) { writing(); PutDecimal(slot, value); wrote(slot); }
    public void SetGuid(int slot, Guid value) { writing(); PutGuid(slot, value); wrote(slot); }
    public void SetDateTime(int slot, DateTime value) { writing(); PutDateTime(slot, value); wrote(slot); }
    public void SetDateTimeOffset(int slot, DateTimeOffset value) { writing(); PutDateTimeOffset(slot, value); wrote(slot); }
    public void SetTimeSpan(int slot, TimeSpan value) { writing(); PutTimeSpan(slot, value); wrote(slot); }
    public void SetGeoCoordinate(int slot, GeoCoordinate value) { writing(); PutGeoCoordinate(slot, value); wrote(slot); }
    public void SetUtf8(int slot, byte[] utf8) {
        writing();
        if (Shape.Kinds[slot] != ValueKind.Utf8) throw noField(slot);
        PutObject(slot, utf8);
        wrote(slot);
    }
    void writing() {
        if (isFrozen) throw new Exception("Node data is readonly. ");
    }
    void wrote(int slot) {
        presentWord(slot) |= 1UL << (slot & 63);
        if (_reads != null) _reads[slot] = null;
        if (_beside != null) _beside.RemoveIfPresent(Shape.Ids[slot]);
    }
    /// <summary>For generated code that has written the field of the slot itself.</summary>
    public void MarkSet(int slot) { writing(); wrote(slot); }
    /// <summary>The same for 64 slots at a time, on values just made: nothing is read of them or held beside them yet.</summary>
    public void MarkSet(int word, ulong slots) { writing(); presentWord(word << 6) |= slots; }
    public void Remove(int slot) {
        writing();
        if (Has(slot)) clear(slot, Shape.Kinds[slot]);
        _beside?.RemoveIfPresent(Shape.Ids[slot]);
    }
    /// <summary>The typed values of a node, or new ones holding its values when it holds them another way.</summary>
    public static T Of<T>(INodeData node) where T : TypedValues, new() {
        if (node.TypedValues is T typed) return typed;
        typed = new T();
        foreach (var v in node.Values) typed.Add(v.PropertyId, v.Value);
        return typed;
    }
    /// <summary>The fields and which of them are set, in new values that can be written: nothing held beside the fields, embedded nodes shared.</summary>
    public TypedValues CopyFields() {
        var copy = (TypedValues)MemberwiseClone();
        copy._reads = null;
        copy._beside = null;
        return copy;
    }

    /// <summary>Writes a slot: to its field when the value is of the field's type, else beside the fields.</summary>
    public void Set(int slot, object value) {
        writing();
        var shape = Shape;
        var kind = shape.Kinds[slot];
        if (tryPut(slot, kind, value)) {
            wrote(slot);
            if (_reads != null && kind <= ValueKind.Utf8) _reads[slot] = value;
        } else {
            if (Has(slot)) clear(slot, kind);
            (_beside ??= new(1))[shape.Ids[slot]] = value;
        }
    }
    public void Add(int slot, object value) {
        if (!Has(slot) && (_beside == null || !_beside.ContainsKey(Shape.Ids[slot]))) Set(slot, value);
    }
    bool tryPut(int slot, ValueKind kind, object value) {
        switch (kind) {
            case ValueKind.Bool: if (value is bool b) { PutBool(slot, b); return true; } return false;
            case ValueKind.Int32: if (value is int i) { PutInt32(slot, i); return true; } return false;
            case ValueKind.Int64: if (value is long l) { PutInt64(slot, l); return true; } return false;
            case ValueKind.Double: if (value is double d) { PutDouble(slot, d); return true; } return false;
            case ValueKind.Single: if (value is float f) { PutSingle(slot, f); return true; } return false;
            case ValueKind.Decimal: if (value is decimal m) { PutDecimal(slot, m); return true; } return false;
            case ValueKind.Guid: if (value is Guid g) { PutGuid(slot, g); return true; } return false;
            case ValueKind.DateTime: if (value is DateTime dt) { PutDateTime(slot, dt); return true; } return false;
            case ValueKind.DateTimeOffset: if (value is DateTimeOffset dto) { PutDateTimeOffset(slot, dto); return true; } return false;
            case ValueKind.TimeSpan: if (value is TimeSpan ts) { PutTimeSpan(slot, ts); return true; } return false;
            case ValueKind.GeoCoordinate: if (value is GeoCoordinate geo) { PutGeoCoordinate(slot, geo); return true; } return false;
            case ValueKind.Utf8: if (value is string text) { PutObject(slot, RelatudeDBGlobals.Encoding.GetBytes(text)); return true; } return false;
        }
        var fits = kind switch {
            ValueKind.String => value is string,
            ValueKind.StringArray => value is string[],
            ValueKind.GuidArray => value is Guid[],
            ValueKind.Int32Array => value.GetType() == typeof(int[]), // an array of an enum is an int[] to "is", and is forced to a true one
            ValueKind.ByteArray => value is byte[],
            ValueKind.SingleArray => value is float[],
            ValueKind.File => value is FileValue,
            ValueKind.Password => value is PasswordValue,
            ValueKind.Embedded => value is IInnerNodeDataMap,
            _ => false,
        };
        if (fits) PutObject(slot, value);
        return fits;
    }
    void clear(int slot, ValueKind kind) {
        switch (kind) {
            case ValueKind.Bool: PutBool(slot, default); break;
            case ValueKind.Int32: PutInt32(slot, default); break;
            case ValueKind.Int64: PutInt64(slot, default); break;
            case ValueKind.Double: PutDouble(slot, default); break;
            case ValueKind.Single: PutSingle(slot, default); break;
            case ValueKind.Decimal: PutDecimal(slot, default); break;
            case ValueKind.Guid: PutGuid(slot, default); break;
            case ValueKind.DateTime: PutDateTime(slot, default); break;
            case ValueKind.DateTimeOffset: PutDateTimeOffset(slot, default); break;
            case ValueKind.TimeSpan: PutTimeSpan(slot, default); break;
            case ValueKind.GeoCoordinate: PutGeoCoordinate(slot, default); break;
            default: PutObject(slot, null); break;
        }
        presentWord(slot) &= ~(1UL << (slot & 63));
        if (_reads != null && !isFrozen) _reads[slot] = null;
    }
    object? read(int slot, ValueShape shape) {
        var reads = _reads;
        if (reads != null && reads.Length > 0 && reads[slot] is { } held) return held;
        object value;
        switch (shape.Kinds[slot]) {
            case ValueKind.Bool: return Boxed(GetBool(slot));
            case ValueKind.Int32: value = GetInt32(slot); break;
            case ValueKind.Int64: value = GetInt64(slot); break;
            case ValueKind.Double: value = GetDouble(slot); break;
            case ValueKind.Single: value = GetSingle(slot); break;
            case ValueKind.Decimal: value = GetDecimal(slot); break;
            case ValueKind.Guid: value = GetGuid(slot); break;
            case ValueKind.DateTime: value = GetDateTime(slot); break;
            case ValueKind.DateTimeOffset: value = GetDateTimeOffset(slot); break;
            case ValueKind.TimeSpan: value = GetTimeSpan(slot); break;
            case ValueKind.GeoCoordinate: value = GetGeoCoordinate(slot); break;
            case ValueKind.Utf8:
                if (GetObject(slot) is not byte[] utf8) return null;
                value = RelatudeDBGlobals.Encoding.GetString(utf8);
                break;
            default: return GetObject(slot);
        }
        if (!ReferenceEquals(reads, _frozen)) (reads ?? (_reads = new object?[shape.Count]))[slot] = value;
        return value;
    }
    // what the type of a property held in the field itself makes of null
    static object nullAs(ValueKind kind) => kind switch {
        ValueKind.Bool => Boxed(BooleanPropertyModel.ForceValueType(null, out _)),
        ValueKind.Int32 => IntegerPropertyModel.ForceValueType(null, out _),
        ValueKind.Int64 => LongPropertyModel.ForceValueType(null, out _),
        ValueKind.Double => DoublePropertyModel.ForceValueType(null, out _),
        ValueKind.Single => FloatPropertyModel.ForceValueType(null, out _),
        ValueKind.Decimal => DecimalPropertyModel.ForceValueType(null, out _),
        ValueKind.Guid => GuidPropertyModel.ForceValueType(null, out _),
        ValueKind.DateTime => DateTimePropertyModel.ForceValueType(null, out _),
        ValueKind.DateTimeOffset => DateTimeOffsetPropertyModel.ForceValueType(null, out _),
        ValueKind.TimeSpan => TimeSpanPropertyModel.ForceValueType(null, out _),
        ValueKind.GeoCoordinate => GeoCoordinatePropertyModel.ForceValueType(null, out _),
        _ => throw new NotSupportedException(),
    };

    /// <summary>The value of a slot that has one, as <see cref="Items"/> lists it.</summary>
    public object? ValueAt(int slot) => read(slot, Shape);
    /// <summary>Whether a slot has a value that is null: a string or an array set to null.</summary>
    public bool HoldsNullAt(int slot) => Has(slot) && Shape.Kinds[slot] >= ValueKind.Utf8 && GetObject(slot) == null;
    /// <summary>
    /// Whether a slot holds the same here as in other values of the same shape: no value in both, or the same value
    /// bit for bit. Text and arrays of text, ids and numbers are compared by content; a file, a password and embedded
    /// nodes are the same only as the same object.
    /// </summary>
    public bool SameAt(int slot, TypedValues other) {
        var has = Has(slot);
        if (has != other.Has(slot)) return false;
        if (!has) return true;
        switch (Shape.Kinds[slot]) {
            case ValueKind.Bool: return GetBool(slot) == other.GetBool(slot);
            case ValueKind.Int32: return GetInt32(slot) == other.GetInt32(slot);
            case ValueKind.Int64: return GetInt64(slot) == other.GetInt64(slot);
            case ValueKind.Double: return BitConverter.DoubleToInt64Bits(GetDouble(slot)) == BitConverter.DoubleToInt64Bits(other.GetDouble(slot));
            case ValueKind.Single: return BitConverter.SingleToInt32Bits(GetSingle(slot)) == BitConverter.SingleToInt32Bits(other.GetSingle(slot));
            case ValueKind.Decimal: {
                    var (a, b) = (GetDecimal(slot), other.GetDecimal(slot));
                    return a == b && a.Scale == b.Scale;
                }
            case ValueKind.Guid: return GetGuid(slot) == other.GetGuid(slot);
            case ValueKind.DateTime: return GetDateTime(slot).ToBinary() == other.GetDateTime(slot).ToBinary();
            case ValueKind.DateTimeOffset: return GetDateTimeOffset(slot).EqualsExact(other.GetDateTimeOffset(slot));
            case ValueKind.TimeSpan: return GetTimeSpan(slot) == other.GetTimeSpan(slot);
            case ValueKind.GeoCoordinate: return GetGeoCoordinate(slot).Equals(other.GetGeoCoordinate(slot));
        }
        var (x, y) = (GetObject(slot), other.GetObject(slot));
        if (ReferenceEquals(x, y)) return true;
        return (x, y) switch {
            (string a, string b) => string.Equals(a, b),
            (byte[] a, byte[] b) => a.AsSpan().SequenceEqual(b),
            (string[] a, string[] b) => a.AsSpan().SequenceEqual(b),
            (Guid[] a, Guid[] b) => a.AsSpan().SequenceEqual(b),
            (int[] a, int[] b) => a.AsSpan().SequenceEqual(b),
            (float[] a, float[] b) => MemoryMarshal.AsBytes(a.AsSpan()).SequenceEqual(MemoryMarshal.AsBytes(b.AsSpan())),
            _ => false,
        };
    }
    public bool TryGetUtf8(int slot, [MaybeNullWhen(false)] out byte[] utf8) {
        utf8 = Has(slot) && Shape.Kinds[slot] == ValueKind.Utf8 ? (byte[]?)GetObject(slot) : null;
        return utf8 != null;
    }
    /// <summary>About what the values take on the heap: what a cache counts them as.</summary>
    public int EstimateBytes() {
        var shape = Shape;
        long bytes = shape.FixedBytes + (_beside == null ? 0 : 64 + _beside.Count * 64);
        for (var slot = 0; slot < shape.Count; slot++) {
            if (shape.Kinds[slot] < ValueKind.Utf8 || !Has(slot)) continue;
            bytes += GetObject(slot) switch {
                string s => 24 + s.Length * 2L,
                byte[] b => 24 + b.Length,
                string[] a => 24 + a.Sum(s => 32 + (s?.Length ?? 0) * 2L),
                Guid[] g => 24 + g.Length * 16L,
                int[] i => 24 + i.Length * 4L,
                float[] f => 24 + f.Length * 4L,
                IInnerNodeDataMap map => 120 + map.Sum(inner => inner.TryEstimateBytes(out var n) ? 40L + n : 1000),
                _ => 200, // a file, a password
            };
        }
        return (int)Math.Min(bytes, int.MaxValue);
    }
    /// <summary>Keeps the objects values are given as, for the reads of the write the values are part of.</summary>
    internal void KeepReads() {
        if (_reads == null && Shape.Count > 0) _reads = new object?[Shape.Count];
    }

    public override int Count {
        get {
            var count = BitOperations.PopCount(_present);
            for (var word = 1; word << 6 < Shape.Count; word++) count += BitOperations.PopCount(PresentBeyond(word));
            return count + (_beside?.Count ?? 0);
        }
    }
    public override IEnumerable<PropertyEntry<object>> Items {
        get {
            var shape = Shape;
            for (var slot = 0; slot < shape.Count; slot++) {
                if (Has(slot)) yield return new(shape.Ids[slot], read(slot, shape)!);
            }
            if (_beside != null) foreach (var entry in _beside.Items) yield return entry;
        }
    }
    public override bool Contains(Guid propertyId) {
        var slot = Shape.SlotOf(propertyId);
        return (slot >= 0 && Has(slot)) || (_beside != null && _beside.ContainsKey(propertyId));
    }
    public override bool TryGet(Guid propertyId, [MaybeNullWhen(false)] out object value) {
        var shape = Shape;
        var slot = shape.SlotOf(propertyId);
        if (slot >= 0 && Has(slot)) {
            value = read(slot, shape)!;
            return true;
        }
        if (_beside != null) return _beside.TryGetValue(propertyId, out value);
        value = null;
        return false;
    }
    public override void Add(Guid propertyId, object? value) {
        if (value != null && !Contains(propertyId)) Set(propertyId, value);
    }
    public override void Set(Guid propertyId, object? value) {
        var slot = Shape.SlotOf(propertyId);
        if (slot < 0) {
            writing();
            if (_beside == null) {
                if (value == null) return;
                _beside = new(1);
            }
            _beside[propertyId] = value!;
            return;
        }
        if (value == null) {
            if (!Contains(propertyId)) return;
            var kind = Shape.Kinds[slot];
            if (kind >= ValueKind.Utf8) { // a field that is a reference holds the null, as the generic values do
                writing();
                PutObject(slot, null);
                wrote(slot);
                return;
            }
            value = nullAs(kind);
        }
        Set(slot, value);
    }
    public override void Remove(Guid propertyId) {
        writing();
        var shape = Shape;
        var slot = shape.SlotOf(propertyId);
        if (slot >= 0 && Has(slot)) clear(slot, shape.Kinds[slot]);
        _beside?.RemoveIfPresent(propertyId);
    }
    public override NodeValues Copy() {
        var copy = (TypedValues)MemberwiseClone();
        copy._reads = null;
        if (_beside != null) copy._beside = new Properties<object>(_beside);
        foreach (var slot in Shape.Embedded) {
            if (GetObject(slot) is IInnerNodeDataMap map) copy.PutObject(slot, map.Copy());
        }
        return copy;
    }
    public override NodeValues CopyShallow() {
        var copy = (TypedValues)MemberwiseClone();
        copy._reads = null;
        if (_beside != null) copy._beside = new Properties<object>(_beside);
        return copy;
    }
    public override void Freeze() {
        _reads = _frozen;
        foreach (var slot in Shape.Embedded) (GetObject(slot) as IInnerNodeDataMap)?.MakeReadOnly();
        if (_beside != null) foreach (var v in _beside.Items) if (v.Value is IInnerNodeDataMap map) map.MakeReadOnly();
    }
}

public sealed class TypedValuesFactory {
    readonly Func<TypedValues> _create;
    readonly NodeTypeModel _nodeType;
    readonly (int slot, PropertyModel property, object? shared)[] _defaults;
    public TypedValuesFactory(NodeTypeModel nodeType, ValueShape shape, Func<TypedValues> create) {
        Shape = shape;
        _create = create;
        _nodeType = nodeType;
        Properties = new PropertyModel[shape.Count];
        for (var slot = 0; slot < shape.Count; slot++) {
            if (shape.NodeTypeId != nodeType.Id || !nodeType.AllProperties.TryGetValue(shape.Ids[slot], out var property) || ValueShape.KindOf(property) != shape.Kinds[slot])
                throw new Exception("The typed values generated for " + nodeType + " are not those of the datamodel. ");
            Properties[slot] = property;
        }
        _defaults = [.. nodeType.GetDefaultsOfMissing().Select(d => (shape.SlotOf(d.property.Id), d.property, d.shared))];
    }
    public ValueShape Shape { get; }
    public PropertyModel[] Properties { get; }
    public TypedValues Create() => _create();
    /// <summary>What a node read from storage holds where it has nothing stored: the defaults that are not null.</summary>
    public void AddDefaults(TypedValues values) {
        foreach (var (slot, property, shared) in _defaults) {
            if (slot < 0) values.Add(property.Id, shared ?? _nodeType.GetDefaultValue(property));
            else if (!values.Has(slot)) values.Add(slot, shared ?? _nodeType.GetDefaultValue(property)!);
        }
    }
}
