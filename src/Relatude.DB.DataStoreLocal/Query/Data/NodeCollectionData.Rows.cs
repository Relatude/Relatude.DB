using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using Relatude.DB.Datamodels;
using Relatude.DB.DataStores;
using Relatude.DB.DataStores.Sets;
using Relatude.DB.Query.Expressions;
namespace Relatude.DB.Query.Data;

// The row passes of a query through a RowEvaluator: a filter, the keys of an order, a sum.
internal partial class NodeCollectionData {
    readonly struct RowNodes(INodeDataExternal[]? outer, INodeDataInternal?[]? inner, OuterConverter converter) {
        public INodeDataExternal Get(int i, out TypedValues? values) {
            INodeDataExternal node;
            if (outer != null) {
                node = outer[i];
            } else if (inner![i] is NodeData plain) {
                values = plain.TypedValues;
                return plain;
            } else {
                node = converter.ToOuter(inner[i]!);
            }
            values = node.TypedValues;
            return node;
        }
    }
    // the nodes the collection holds, or else read without their includes: no value of a row comes from those
    RowNodes readRows(int[] ids) {
        if (_nodes != null) return new(_nodes, null, default);
        _metrics.NodeCount += ids.Length;
        _metrics.UniqueNodeCount += ids.Length;
        var converter = _db.GetOuterConverter(_ctx);
        using var read = _db._nodes.BeginRead(ids, throwIfMissing: true);
        return new(null, read.Complete(_ctx.CancellationToken, ref _metrics.DiskReads, ref _metrics.NodesReadFromDisk), converter);
    }
    NodeTypeModel rowType => _def.Datamodel.NodeTypes[_nodeType.Id];

    public bool TryFilterByRows(IVariables vars, LambdaExpression filter, [MaybeNullWhen(false)] out IStoreNodeDataCollection filtered) {
        filtered = null;
        var type = rowType;
        var evaluator = RowEvaluator.TryCreate(filter, _db, type);
        if (evaluator?.As<bool>() is not { } test) return false;
        var ids = _ids.Enumerate().ToArray();
        var rows = readRows(ids);
        var kept = new List<int>();
        var cancel = vars.Context.CancellationToken;
        var parameter = filter.Parameters[0];
        Variables? rowVars = null;
        var evaluated = 0;
        try {
            for (var i = 0; i < ids.Length; i++) {
                if ((i & 255) == 0) cancel.ThrowIfCancellationRequested();
                var node = rows.Get(i, out var values);
                bool keep;
                if (evaluator.TryBind(node, values)) {
                    evaluated++;
                    keep = test.Get(evaluator.Row);
                } else {
                    if (rowVars == null) {
                        rowVars = vars.CreateScope();
                        rowVars.Declare(parameter);
                    }
                    rowVars.Set(parameter, new NodeObjectData(_db, node, _def, type.AllPropertyIdsByName, _ctx));
                    keep = (bool)filter.Evaluate(rowVars)!;
                }
                if (keep) kept.Add(ids[i]);
            }
        } finally {
            evaluator.FlushHits();
            Interlocked.Add(ref _db.RowsReadByEvaluators, evaluated);
        }
        var newIds = _ordered ? IdSet.UncachableSet(kept) : IdSet.UncachableSetOfUnordered(kept);
        filtered = new NodeCollectionData(_db, _ctx, _metrics, newIds, _nodeType, _includeBranches, newIds.Count) { _ordered = _ordered };
        return true;
    }

    public bool TryOrderByRows(IVariables vars, LambdaExpression key, bool descending) {
        if (_ids.Count == 0) return false;
        var evaluator = RowEvaluator.TryCreate(key, _db, rowType);
        if (evaluator == null) return false;
        return evaluator.Type switch {
            RowType.Int => orderBy<int, NaturalOrder<int>>(evaluator, vars, descending),
            RowType.Float => orderBy<float, NaturalOrder<float>>(evaluator, vars, descending),
            RowType.String => orderBy<string?, OrdinalOrder>(evaluator, vars, descending),
            RowType.Double => orderBy<double, NaturalOrder<double>>(evaluator, vars, descending),
            RowType.Decimal => orderBy<decimal, NaturalOrder<decimal>>(evaluator, vars, descending),
            RowType.Long => orderBy<long, NaturalOrder<long>>(evaluator, vars, descending),
            RowType.DateTime => orderBy<DateTime, NaturalOrder<DateTime>>(evaluator, vars, descending),
            RowType.DateTimeOffset => orderBy<DateTimeOffset, NaturalOrder<DateTimeOffset>>(evaluator, vars, descending),
            RowType.TimeSpan => orderBy<TimeSpan, NaturalOrder<TimeSpan>>(evaluator, vars, descending),
            RowType.Bool => orderBy<bool, NaturalOrder<bool>>(evaluator, vars, descending),
            RowType.Guid => orderBy<Guid, NaturalOrder<Guid>>(evaluator, vars, descending),
            _ => false,
        };
    }
    interface IKeyOrder<T> { static abstract int Compare(T a, T b); }
    struct NaturalOrder<T> : IKeyOrder<T> where T : IComparable<T> { public static int Compare(T a, T b) => a.CompareTo(b); }
    struct OrdinalOrder : IKeyOrder<string?> { public static int Compare(string? a, string? b) => string.CompareOrdinal(a, b); }
    readonly struct KeyAt<T>(T key, int index) {
        public readonly T Key = key;
        public readonly int Index = index;
    }
    // rows with the same key stay in the order they had, also when descending
    readonly struct KeyOrder<T, TOrder>(bool descending) : IComparer<KeyAt<T>> where TOrder : struct, IKeyOrder<T> {
        public int Compare(KeyAt<T> a, KeyAt<T> b) {
            var c = TOrder.Compare(a.Key, b.Key);
            if (c == 0) return a.Index.CompareTo(b.Index);
            return descending == c > 0 ? -1 : 1;
        }
    }
    bool orderBy<T, TOrder>(RowEvaluator evaluator, IVariables vars, bool descending) where TOrder : struct, IKeyOrder<T> {
        var key = evaluator.As<T>()!;
        // the nodes as the interpreter reads them: the collection keeps them for what follows
        var nodes = _nodes ??= IncludeUtil.GetNodesWithIncludes(_metrics, _ids, _db, _includeBranches, _ctx);
        var keys = new KeyAt<T>[nodes.Length];
        var cancel = vars.Context.CancellationToken;
        var forInterpreter = false;
        var evaluated = 0;
        try {
            for (var i = 0; i < nodes.Length; i++) {
                if ((i & 255) == 0) cancel.ThrowIfCancellationRequested();
                if (!evaluator.TryBind(nodes[i])) {
                    forInterpreter = true;
                    break;
                }
                evaluated++;
                keys[i] = new(key.Get(evaluator.Row), i);
            }
        } finally {
            if (forInterpreter) {
                evaluator.DropHits();
            } else {
                evaluator.FlushHits();
                Interlocked.Add(ref _db.RowsReadByEvaluators, evaluated);
            }
        }
        if (forInterpreter) return false;
        if (keys[0].Key == null) return true; // a first key of null leaves the order as it is
        keys.AsSpan().Sort(new KeyOrder<T, TOrder>(descending));
        var order = new int[keys.Length];
        for (var i = 0; i < keys.Length; i++) order[i] = keys[i].Index;
        ReOrder(order);
        return true;
    }

    public bool TrySumByRows(IVariables vars, LambdaExpression value, [MaybeNullWhen(false)] out object sum) {
        sum = null;
        if (_ids.Count == 0) return false;
        var evaluator = RowEvaluator.TryCreate(value, _db, rowType);
        if (evaluator == null) return false;
        return evaluator.Type switch {
            RowType.Int => sumOf<int>(evaluator, vars, out sum),
            RowType.Double => sumOf<double>(evaluator, vars, out sum),
            RowType.Float => sumOf<float>(evaluator, vars, out sum),
            RowType.Decimal => sumOf<decimal>(evaluator, vars, out sum),
            RowType.Long => sumOf<long>(evaluator, vars, out sum),
            _ => false,
        };
    }
    bool sumOf<T>(RowEvaluator evaluator, IVariables vars, [MaybeNullWhen(false)] out object sum) where T : INumber<T> {
        sum = null;
        var value = evaluator.As<T>()!;
        var ids = _ids.Enumerate().ToArray();
        var rows = readRows(ids);
        var cancel = vars.Context.CancellationToken;
        var total = T.Zero;
        var forInterpreter = false;
        var evaluated = 0;
        try {
            for (var i = 0; i < ids.Length; i++) {
                if ((i & 255) == 0) cancel.ThrowIfCancellationRequested();
                var node = rows.Get(i, out var values);
                if (!evaluator.TryBind(node, values)) {
                    forInterpreter = true;
                    break;
                }
                evaluated++;
                if (i == 0) value.Get(evaluator.Row); // the interpreter reads the first row once more, for the type of the sum
                total = unchecked(total + value.Get(evaluator.Row));
            }
        } finally {
            if (forInterpreter) {
                evaluator.DropHits();
            } else {
                evaluator.FlushHits();
                Interlocked.Add(ref _db.RowsReadByEvaluators, evaluated);
            }
        }
        if (forInterpreter) return false;
        sum = total;
        return true;
    }
}
