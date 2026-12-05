using System.Numerics;
using Relatude.DB.Datamodels;
using Relatude.DB.DataStores;
using Relatude.DB.Query.Expressions;

namespace Relatude.DB.Query.Data;

internal enum RowType { Null, Bool, Int, Long, Double, Float, Decimal, String, DateTime, DateTimeOffset, TimeSpan, Guid }

internal sealed class Row {
    public TypedValues Values = null!;
    public INodeDataExternal Node = null!;
    public bool Recording;
}

internal abstract class RowNode {
    public abstract RowType Type { get; }
    public abstract void Touch(Row row);
}
internal abstract class RowNode<T> : RowNode {
    static readonly RowType _type =
        typeof(T) == typeof(bool) ? RowType.Bool : typeof(T) == typeof(int) ? RowType.Int : typeof(T) == typeof(long) ? RowType.Long
        : typeof(T) == typeof(double) ? RowType.Double : typeof(T) == typeof(float) ? RowType.Float : typeof(T) == typeof(decimal) ? RowType.Decimal
        : typeof(T) == typeof(string) ? RowType.String : typeof(T) == typeof(DateTime) ? RowType.DateTime
        : typeof(T) == typeof(DateTimeOffset) ? RowType.DateTimeOffset : typeof(T) == typeof(TimeSpan) ? RowType.TimeSpan
        : typeof(T) == typeof(Guid) ? RowType.Guid : throw new NotSupportedException(typeof(T).Name);
    public override RowType Type => _type;
    public abstract T Get(Row row);
    public override void Touch(Row row) => Get(row);
}

/// <summary>
/// A lambda of a query as readers of the fields of typed node values: the interpreter's answer for a row without the
/// row wrapper, the lookups by name and the boxes. Made only of an expression it answers as the interpreter does, and
/// it takes only a row whose values are all in fields of the model's types: the interpreter answers the rest.
/// </summary>
internal sealed class RowEvaluator {
    sealed class Binding(int[] slots, object?[] missing, int[]? needed) {
        public readonly int[] Slots = slots;
        public readonly object?[] Missing = missing;
        public readonly int[]? Needed = needed;
    }
    readonly RowNode _root;
    readonly IRowField[] _fields;
    readonly Datamodel _datamodel;
    readonly IStoreLogger _logger;
    readonly Dictionary<ValueShape, Binding?> _bindings = [];
    ValueShape? _shape;
    bool _usable;
    int[]? _needed; // slots that must hold a value: what a node without one reads as is not what the field holds

    RowEvaluator(RowNode root, IRowField[] fields, DataStoreLocal db) {
        _root = root;
        _fields = fields;
        _datamodel = db._definition.Datamodel;
        _logger = db.Logger;
        Row.Recording = _logger.RecordingPropertyHits;
    }
    /// <summary>Null for a lambda the interpreter has to answer. rowType: the type whose property names the rows are read by.</summary>
    public static RowEvaluator? TryCreate(LambdaExpression lambda, DataStoreLocal db, NodeTypeModel rowType) {
        if (!db.UseRowEvaluators || lambda.Parameters == null || lambda.Parameters.Length != 1 || lambda.Body == null) return null;
        var compiler = new RowCompiler(lambda.Parameters[0], rowType, db._definition.Datamodel);
        var root = compiler.Compile(lambda.Body);
        return root == null ? null : new(root, [.. compiler.Fields], db);
    }
    public RowType Type => _root.Type;
    public RowNode<T>? As<T>() => _root as RowNode<T>;
    public readonly Row Row = new();
    public bool Test() => ((RowNode<bool>)_root).Get(Row);

    /// <summary>False for a row to give the interpreter. After true, the nodes of the lambda read this row.</summary>
    public bool TryBind(INodeDataExternal node) => TryBind(node, node.TypedValues);
    public bool TryBind(INodeDataExternal node, TypedValues? values) {
        if (values == null || values.HasValuesBeside) return false;
        var shape = values.Shape;
        if (!ReferenceEquals(shape, _shape)) bindTo(shape);
        if (!_usable) return false;
        if (_needed != null) foreach (var slot in _needed) if (!values.Has(slot)) return false;
        Row.Values = values;
        Row.Node = node;
        return true;
    }
    void bindTo(ValueShape shape) {
        _shape = shape;
        if (!_bindings.TryGetValue(shape, out var binding)) _bindings.Add(shape, binding = bind(shape));
        _usable = binding != null;
        if (binding == null) return;
        _needed = binding.Needed;
        for (var i = 0; i < _fields.Length; i++) _fields[i].Bind(binding.Slots[i], binding.Missing[i]);
    }
    Binding? bind(ValueShape shape) {
        if (!_datamodel.NodeTypes.TryGetValue(shape.NodeTypeId, out var nodeType)) return null;
        var slots = new int[_fields.Length];
        var missing = new object?[_fields.Length];
        List<int>? needed = null;
        for (var i = 0; i < _fields.Length; i++) {
            var field = _fields[i];
            var slot = shape.SlotOf(field.PropertyId);
            if (slot < 0 || shape.Kinds[slot] != field.Kind) return null;
            if (!_datamodel.Properties.TryGetValue(field.PropertyId, out var property)) return null;
            slots[i] = slot;
            // a value never stored reads as the default of the node's own type
            var value = nodeType.GetDefaultValue(property);
            if (field.Holds(value)) missing[i] = value;
            else (needed ??= []).Add(slot);
        }
        return new(slots, missing, needed?.ToArray());
    }
    /// <summary>The property hits of the rows read, to the log: kept here until then, as a pass may be given up.</summary>
    public void FlushHits() {
        if (!Row.Recording) return;
        foreach (var field in _fields) {
            var hits = field.TakeHits();
            if (hits > 0) _logger.RecordPropertyHits(field.PropertyId, hits);
        }
    }
    public void DropHits() {
        foreach (var field in _fields) field.TakeHits();
    }
}

internal interface IRowField {
    Guid PropertyId { get; }
    ValueKind Kind { get; }
    bool Holds(object? value);
    void Bind(int slot, object? missing);
    int TakeHits();
}
internal interface IRowRead<T> { static abstract T Read(TypedValues values, int slot); }
internal struct ReadBool : IRowRead<bool> { public static bool Read(TypedValues values, int slot) => values.GetBool(slot); }
internal struct ReadInt : IRowRead<int> { public static int Read(TypedValues values, int slot) => values.GetInt32(slot); }
internal struct ReadLong : IRowRead<long> { public static long Read(TypedValues values, int slot) => values.GetInt64(slot); }
internal struct ReadDouble : IRowRead<double> { public static double Read(TypedValues values, int slot) => values.GetDouble(slot); }
internal struct ReadFloat : IRowRead<float> { public static float Read(TypedValues values, int slot) => values.GetSingle(slot); }
internal struct ReadDecimal : IRowRead<decimal> { public static decimal Read(TypedValues values, int slot) => values.GetDecimal(slot); }
internal struct ReadGuid : IRowRead<Guid> { public static Guid Read(TypedValues values, int slot) => values.GetGuid(slot); }
internal struct ReadDateTime : IRowRead<DateTime> { public static DateTime Read(TypedValues values, int slot) => values.GetDateTime(slot); }
internal struct ReadDateTimeOffset : IRowRead<DateTimeOffset> { public static DateTimeOffset Read(TypedValues values, int slot) => values.GetDateTimeOffset(slot); }
internal struct ReadTimeSpan : IRowRead<TimeSpan> { public static TimeSpan Read(TypedValues values, int slot) => values.GetTimeSpan(slot); }
internal struct ReadText : IRowRead<string?> { public static string? Read(TypedValues values, int slot) => (string?)values.GetObject(slot); }

internal sealed class RowField<T, TRead>(Guid propertyId, ValueKind kind) : RowNode<T>, IRowField where TRead : struct, IRowRead<T> {
    int _slot;
    T _missing = default!;
    int _hits;
    public Guid PropertyId => propertyId;
    public ValueKind Kind => kind;
    public bool Holds(object? value) => value is T || (value == null && default(T) == null);
    public void Bind(int slot, object? missing) {
        _slot = slot;
        _missing = missing is T value ? value : default!;
    }
    public int TakeHits() {
        var hits = _hits;
        _hits = 0;
        return hits;
    }
    public override T Get(Row row) {
        var values = row.Values;
        if (!values.Has(_slot)) return _missing;
        if (row.Recording) _hits++;
        return TRead.Read(values, _slot);
    }
}
// on the node record, never among its values
internal sealed class RowDate(bool created) : RowNode<DateTime> {
    public override DateTime Get(Row row) => created ? row.Node.CreatedUtc : row.Node.ChangedUtc;
}
internal sealed class RowNull : RowNode {
    public override RowType Type => RowType.Null;
    public override void Touch(Row row) { }
}
internal sealed class RowConstant<T>(T value) : RowNode<T> {
    public readonly T Value = value;
    public override T Get(Row row) => Value;
}

internal interface IRowTest<T> { static abstract bool Test(T a, T b); }
internal struct Same<T> : IRowTest<T> where T : IEqualityOperators<T, T, bool> { public static bool Test(T a, T b) => a == b; }
internal struct Other<T> : IRowTest<T> where T : IEqualityOperators<T, T, bool> { public static bool Test(T a, T b) => a != b; }
internal struct Greater<T> : IRowTest<T> where T : IComparisonOperators<T, T, bool> { public static bool Test(T a, T b) => a > b; }
internal struct Smaller<T> : IRowTest<T> where T : IComparisonOperators<T, T, bool> { public static bool Test(T a, T b) => a < b; }
internal struct GreaterOrSame<T> : IRowTest<T> where T : IComparisonOperators<T, T, bool> { public static bool Test(T a, T b) => a >= b; }
internal struct SmallerOrSame<T> : IRowTest<T> where T : IComparisonOperators<T, T, bool> { public static bool Test(T a, T b) => a <= b; }
// dates and time spans, which have the operators but not their interfaces
internal struct SameTime<T> : IRowTest<T> where T : IComparable<T> { public static bool Test(T a, T b) => a.CompareTo(b) == 0; }
internal struct OtherTime<T> : IRowTest<T> where T : IComparable<T> { public static bool Test(T a, T b) => a.CompareTo(b) != 0; }
internal struct Later<T> : IRowTest<T> where T : IComparable<T> { public static bool Test(T a, T b) => a.CompareTo(b) > 0; }
internal struct Earlier<T> : IRowTest<T> where T : IComparable<T> { public static bool Test(T a, T b) => a.CompareTo(b) < 0; }
internal struct LaterOrSame<T> : IRowTest<T> where T : IComparable<T> { public static bool Test(T a, T b) => a.CompareTo(b) >= 0; }
internal struct EarlierOrSame<T> : IRowTest<T> where T : IComparable<T> { public static bool Test(T a, T b) => a.CompareTo(b) <= 0; }
internal struct SameBool : IRowTest<bool> { public static bool Test(bool a, bool b) => a == b; }
internal struct OtherBool : IRowTest<bool> { public static bool Test(bool a, bool b) => a != b; }
internal struct SameGuid : IRowTest<Guid> { public static bool Test(Guid a, Guid b) => a == b; }
internal struct OtherGuid : IRowTest<Guid> { public static bool Test(Guid a, Guid b) => a != b; }
// ordinal, and a null is the same as a null only: the interpreter's rules for a value that is not there
internal struct SameText : IRowTest<string?> { public static bool Test(string? a, string? b) => a == b; }
internal struct OtherText : IRowTest<string?> { public static bool Test(string? a, string? b) => a != b; }

internal sealed class RowTest<T, TTest>(RowNode<T> a, RowNode<T> b) : RowNode<bool> where TTest : struct, IRowTest<T> {
    public override bool Get(Row row) {
        var left = a.Get(row);
        return TTest.Test(left, b.Get(row));
    }
}
internal sealed class RowTestConstant<T, TTest>(RowNode<T> a, T b) : RowNode<bool> where TTest : struct, IRowTest<T> {
    public override bool Get(Row row) => TTest.Test(a.Get(row), b);
}

internal interface IRowCalc<T> { static abstract T Calc(T a, T b); }
internal struct Plus<T> : IRowCalc<T> where T : IAdditionOperators<T, T, T> { public static T Calc(T a, T b) => unchecked(a + b); }
internal struct Minus<T> : IRowCalc<T> where T : ISubtractionOperators<T, T, T> { public static T Calc(T a, T b) => unchecked(a - b); }
internal struct Times<T> : IRowCalc<T> where T : IMultiplyOperators<T, T, T> { public static T Calc(T a, T b) => unchecked(a * b); }
internal struct Divided<T> : IRowCalc<T> where T : IDivisionOperators<T, T, T> { public static T Calc(T a, T b) => unchecked(a / b); }
internal struct PlusTimeSpan : IRowCalc<TimeSpan> { public static TimeSpan Calc(TimeSpan a, TimeSpan b) => a + b; }
internal struct MinusTimeSpan : IRowCalc<TimeSpan> { public static TimeSpan Calc(TimeSpan a, TimeSpan b) => a - b; }
internal sealed class RowCalc<T, TCalc>(RowNode<T> a, RowNode<T> b) : RowNode<T> where TCalc : struct, IRowCalc<T> {
    public override T Get(Row row) {
        var left = a.Get(row);
        return TCalc.Calc(left, b.Get(row));
    }
}
internal sealed class RowNegated<T>(RowNode<T> a) : RowNode<T> where T : IUnaryNegationOperators<T, T> {
    public override T Get(Row row) => unchecked(-a.Get(row));
}
internal sealed class RowConverted<TFrom, TTo>(RowNode<TFrom> from, Func<TFrom, TTo> convert) : RowNode<TTo> {
    public override TTo Get(Row row) => convert(from.Get(row));
}
internal sealed class RowAnd(RowNode<bool> a, RowNode<bool> b) : RowNode<bool> {
    public override bool Get(Row row) => a.Get(row) && b.Get(row);
}
internal sealed class RowOr(RowNode<bool> a, RowNode<bool> b) : RowNode<bool> {
    public override bool Get(Row row) => a.Get(row) || b.Get(row);
}
internal sealed class RowNot(RowNode<bool> a) : RowNode<bool> {
    public override bool Get(Row row) => !a.Get(row);
}
// a value compared with null: read, as the interpreter reads it, and never the same
internal sealed class RowThen(RowNode first, bool answer) : RowNode<bool> {
    public override bool Get(Row row) {
        first.Touch(row);
        return answer;
    }
}

/// <summary>
/// Builds the nodes of a lambda, null for what the interpreter has to answer: all it throws for, and what it answers
/// by the text of a value or by a conversion that is not one of the numbers.
/// </summary>
internal sealed class RowCompiler(string parameter, NodeTypeModel rowType, Datamodel datamodel) {
    public readonly List<IRowField> Fields = [];

    public RowNode? Compile(IExpression expression) {
        if (expression is OperatorExpression operation) return chain(operation);
        if (expression.GetType() == typeof(ConstantExpression)) return constant(((ConstantExpression)expression).Value);
        if (expression.GetType() == typeof(PropertyReferenceExpression)) return property((PropertyReferenceExpression)expression);
        if (expression.GetType() == typeof(NotPrefixExpression)) return Compile(((NotPrefixExpression)expression).Subject) is RowNode<bool> subject ? new RowNot(subject) : null;
        if (expression.GetType() == typeof(MinusPrefixExpression)) {
            return Compile(((MinusPrefixExpression)expression).Subject) switch {
                RowNode<int> i => new RowNegated<int>(i),
                RowNode<double> d => new RowNegated<double>(d),
                RowNode<decimal> m => new RowNegated<decimal>(m),
                RowNode<float> f => new RowNegated<float>(f),
                _ => null,
            };
        }
        return null;
    }
    static RowNode? constant(object? value) => value switch {
        null => new RowNull(),
        bool v => new RowConstant<bool>(v),
        int v => new RowConstant<int>(v),
        long v => new RowConstant<long>(v),
        double v => new RowConstant<double>(v),
        float v => new RowConstant<float>(v),
        decimal v => new RowConstant<decimal>(v),
        string v => new RowConstant<string?>(v),
        DateTime v => new RowConstant<DateTime>(v),
        DateTimeOffset v => new RowConstant<DateTimeOffset>(v),
        TimeSpan v => new RowConstant<TimeSpan>(v),
        Guid v => new RowConstant<Guid>(v),
        _ => null,
    };
    RowNode? property(PropertyReferenceExpression reference) {
        if (reference.SourceObject.Name != parameter) return null;
        if (!rowType.AllPropertyIdsByName.TryGetValue(reference.PropertyName, out var id)) return null;
        if (NodeConstants.IsNodeDateProperty(id)) return new RowDate(id == NodeConstants.SystemCreatedUtcPropertyId);
        if (!datamodel.Properties.TryGetValue(id, out var model)) return null;
        RowNode? field = ValueShape.KindOf(model) switch {
            ValueKind.Bool => new RowField<bool, ReadBool>(id, ValueKind.Bool),
            ValueKind.Int32 => new RowField<int, ReadInt>(id, ValueKind.Int32),
            ValueKind.Int64 => new RowField<long, ReadLong>(id, ValueKind.Int64),
            ValueKind.Double => new RowField<double, ReadDouble>(id, ValueKind.Double),
            ValueKind.Single => new RowField<float, ReadFloat>(id, ValueKind.Single),
            ValueKind.Decimal => new RowField<decimal, ReadDecimal>(id, ValueKind.Decimal),
            ValueKind.Guid => new RowField<Guid, ReadGuid>(id, ValueKind.Guid),
            ValueKind.DateTime => new RowField<DateTime, ReadDateTime>(id, ValueKind.DateTime),
            ValueKind.DateTimeOffset => new RowField<DateTimeOffset, ReadDateTimeOffset>(id, ValueKind.DateTimeOffset),
            ValueKind.TimeSpan => new RowField<TimeSpan, ReadTimeSpan>(id, ValueKind.TimeSpan),
            ValueKind.String => new RowField<string?, ReadText>(id, ValueKind.String),
            _ => null,
        };
        if (field != null) Fields.Add((IRowField)field);
        return field;
    }
    // left to right as the interpreter goes, which leaves the rest of an && or an || unread once it is settled
    RowNode? chain(OperatorExpression operation) {
        if (operation.Expressions.Count != operation.Operators.Count + 1) return null;
        var result = Compile(operation.Expressions[0]);
        for (var i = 0; result != null && i < operation.Operators.Count; i++) {
            var next = Compile(operation.Expressions[i + 1]);
            result = next == null ? null : binary(result, operation.Operators[i], next);
        }
        return result;
    }
    static RowNode? binary(RowNode a, Operator op, RowNode b) {
        if (op is Operator.And or Operator.Or) {
            if (a is not RowNode<bool> x || b is not RowNode<bool> y) return null;
            return op == Operator.And ? new RowAnd(x, y) : new RowOr(x, y);
        }
        if (a.Type == RowType.Null || b.Type == RowType.Null) return withNull(a, op, b);
        if (a.Type != b.Type && !toCommonType(ref a, ref b)) return null;
        return a.Type switch {
            RowType.Int => number<int>(a, op, b),
            RowType.Long => number<long>(a, op, b),
            RowType.Double => number<double>(a, op, b),
            RowType.Float => number<float>(a, op, b),
            RowType.Decimal => number<decimal>(a, op, b),
            RowType.DateTime => time<DateTime>(a, op, b),
            RowType.DateTimeOffset => time<DateTimeOffset>(a, op, b),
            RowType.TimeSpan => op switch {
                Operator.Plus => new RowCalc<TimeSpan, PlusTimeSpan>((RowNode<TimeSpan>)a, (RowNode<TimeSpan>)b),
                Operator.Minus => new RowCalc<TimeSpan, MinusTimeSpan>((RowNode<TimeSpan>)a, (RowNode<TimeSpan>)b),
                _ => time<TimeSpan>(a, op, b),
            },
            RowType.String => same<string?, SameText, OtherText>(a, op, b),
            RowType.Guid => same<Guid, SameGuid, OtherGuid>(a, op, b),
            RowType.Bool => same<bool, SameBool, OtherBool>(a, op, b),
            _ => null,
        };
    }
    static RowNode? withNull(RowNode a, Operator op, RowNode b) {
        if (op is not (Operator.Equal or Operator.NotEqual)) return null;
        var equal = op == Operator.Equal;
        if (a.Type == RowType.Null && b.Type == RowType.Null) return new RowConstant<bool>(equal);
        var value = a.Type == RowType.Null ? b : a;
        if (value is RowNode<string?> text) return equal ? new RowTestConstant<string?, SameText>(text, null) : new RowTestConstant<string?, OtherText>(text, null);
        return new RowThen(value, !equal);
    }
    // OperatorUtil.CastToBestCommonTypeForComparison, for the pairs of numbers and of a date or a time span with its ticks
    static bool toCommonType(ref RowNode a, ref RowNode b) {
        RowType x = a.Type, y = b.Type, to;
        if (x == RowType.String || y == RowType.String) return false;
        if (x == RowType.Double || y == RowType.Double) to = RowType.Double;
        else if (x == RowType.Decimal || y == RowType.Decimal) to = RowType.Decimal;
        else if (x == RowType.Float || y == RowType.Float) to = RowType.Double;
        else if (x == RowType.DateTime || y == RowType.DateTime) to = RowType.DateTime;
        else if (x == RowType.DateTimeOffset || y == RowType.DateTimeOffset) to = RowType.DateTimeOffset;
        else if (x == RowType.TimeSpan || y == RowType.TimeSpan) to = RowType.TimeSpan;
        else if (x == RowType.Long || y == RowType.Long) to = RowType.Long;
        else return false;
        var left = convert(a, to);
        var right = convert(b, to);
        if (left == null || right == null) return false;
        a = left;
        b = right;
        return true;
    }
    static RowNode? convert(RowNode node, RowType to) {
        if (node.Type == to) return node;
        return (node, to) switch {
            (RowNode<int> n, RowType.Long) => converted(n, v => (long)v),
            (RowNode<int> n, RowType.Double) => converted(n, v => (double)v),
            (RowNode<long> n, RowType.Double) => converted(n, v => (double)v),
            (RowNode<float> n, RowType.Double) => converted(n, v => (double)v),
            (RowNode<decimal> n, RowType.Double) => converted(n, v => (double)v),
            (RowNode<int> n, RowType.Decimal) => converted(n, v => (decimal)v),
            (RowNode<long> n, RowType.Decimal) => converted(n, v => (decimal)v),
            (RowNode<float> n, RowType.Decimal) => converted(n, v => (decimal)v),
            (RowNode<long> n, RowType.DateTime) => converted(n, v => new DateTime(v, DateTimeKind.Utc)),
            (RowNode<long> n, RowType.DateTimeOffset) => converted(n, v => new DateTimeOffset(v, TimeSpan.Zero)),
            (RowNode<int> n, RowType.DateTimeOffset) => converted(n, v => new DateTimeOffset(v, TimeSpan.Zero)),
            (RowNode<long> n, RowType.TimeSpan) => converted(n, v => new TimeSpan(v)),
            (RowNode<int> n, RowType.TimeSpan) => converted(n, v => new TimeSpan(v)),
            _ => null,
        };
    }
    static RowNode? converted<TFrom, TTo>(RowNode<TFrom> from, Func<TFrom, TTo> convert) {
        if (from is not RowConstant<TFrom> constant) return new RowConverted<TFrom, TTo>(from, convert);
        try {
            return new RowConstant<TTo>(convert(constant.Value));
        } catch (Exception) {
            return null; // the interpreter throws it for the row it meets it at
        }
    }
    static RowNode<bool> test<T, TTest>(RowNode<T> a, RowNode<T> b) where TTest : struct, IRowTest<T>
        => b is RowConstant<T> constant ? new RowTestConstant<T, TTest>(a, constant.Value) : new RowTest<T, TTest>(a, b);
    static RowNode? same<T, TSame, TOther>(RowNode a, Operator op, RowNode b) where TSame : struct, IRowTest<T> where TOther : struct, IRowTest<T> => op switch {
        Operator.Equal => test<T, TSame>((RowNode<T>)a, (RowNode<T>)b),
        Operator.NotEqual => test<T, TOther>((RowNode<T>)a, (RowNode<T>)b),
        _ => null,
    };
    static RowNode? ordered<T>(RowNode a, Operator op, RowNode b) where T : IComparisonOperators<T, T, bool> {
        var (x, y) = ((RowNode<T>)a, (RowNode<T>)b);
        return op switch {
            Operator.Equal => test<T, Same<T>>(x, y),
            Operator.NotEqual => test<T, Other<T>>(x, y),
            Operator.Greater => test<T, Greater<T>>(x, y),
            Operator.Smaller => test<T, Smaller<T>>(x, y),
            Operator.GreaterOrEqual => test<T, GreaterOrSame<T>>(x, y),
            Operator.SmallerOrEqual => test<T, SmallerOrSame<T>>(x, y),
            _ => null,
        };
    }
    static RowNode? time<T>(RowNode a, Operator op, RowNode b) where T : IComparable<T> {
        var (x, y) = ((RowNode<T>)a, (RowNode<T>)b);
        return op switch {
            Operator.Equal => test<T, SameTime<T>>(x, y),
            Operator.NotEqual => test<T, OtherTime<T>>(x, y),
            Operator.Greater => test<T, Later<T>>(x, y),
            Operator.Smaller => test<T, Earlier<T>>(x, y),
            Operator.GreaterOrEqual => test<T, LaterOrSame<T>>(x, y),
            Operator.SmallerOrEqual => test<T, EarlierOrSame<T>>(x, y),
            _ => null,
        };
    }
    static RowNode? number<T>(RowNode a, Operator op, RowNode b) where T : INumber<T> {
        var (x, y) = ((RowNode<T>)a, (RowNode<T>)b);
        return op switch {
            Operator.Plus => new RowCalc<T, Plus<T>>(x, y),
            Operator.Minus => new RowCalc<T, Minus<T>>(x, y),
            Operator.Multiply => new RowCalc<T, Times<T>>(x, y),
            Operator.Divide => new RowCalc<T, Divided<T>>(x, y),
            _ => ordered<T>(a, op, b),
        };
    }
}
