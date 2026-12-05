using System.Linq.Expressions;
using System.Reflection;
using Relatude.DB.Query;
namespace Relatude.DB.Query.Linq;
/// <summary>
/// Class looks for evaluatable subtrees and evaluates them into constant values and registers them as query parameters. 
/// </summary>
internal sealed class LinqQueryVisitor(List<Parameter> _queryParams) : ExpressionVisitor {
    readonly List<ParameterExpression> _lambdaParams = [];

    protected override Expression VisitMember(MemberExpression node) {
        if (!canBeEvaluated(node)) return base.VisitMember(node);
        return evaluateAndRegister(node);
    }
    protected override Expression VisitMethodCall(MethodCallExpression node) {
        if (!canBeEvaluated(node)) return base.VisitMethodCall(node);
        return evaluateAndRegister(node);
    }
    protected override Expression VisitInvocation(InvocationExpression node) {
        if (!canBeEvaluated(node)) return base.VisitInvocation(node);
        return evaluateAndRegister(node);
    }
    protected override Expression VisitNew(NewExpression node) {
        if (!canBeEvaluated(node)) return base.VisitNew(node);
        return evaluateAndRegister(node); // e.g. new GeoCoordinate(59.9, 10.7) folds into one typed parameter
    }
    protected override Expression VisitBinary(BinaryExpression node) {
        if (!canBeEvaluated(node)) return base.VisitBinary(node);
        return evaluateAndRegister(node); // the query language has fewer operators than C#: 10.0 + i % 20 must arrive as one value
    }
    protected override Expression VisitUnary(UnaryExpression node) {
        if (node.Type.IsByRefLike || !canBeEvaluated(node)) return base.VisitUnary(node); // a span cannot be a parameter
        return evaluateAndRegister(node);
    }
    protected override Expression VisitConditional(ConditionalExpression node) {
        if (!canBeEvaluated(node)) return base.VisitConditional(node);
        return evaluateAndRegister(node);
    }
    protected override Expression VisitLambda<T>(Expression<T> node) {
        // collect lambda parameters so we don't evaluate expressions depending on them
        foreach (var param in node.Parameters) _lambdaParams.Add(param);
        var body = Visit(node.Body);
        return Expression.Lambda(body, node.Parameters);
    }
    protected override Expression VisitConstant(ConstantExpression node) {
        return evaluateAndRegister(node);
    }

    private bool canBeEvaluated(Expression? expr) {
        return expr switch {
            // Anything that depends on parameters should *not* be evaluated
            null => true,
            ParameterExpression p when _lambdaParams.Contains(p) => false,
            ConstantExpression => true,

            // static member or member of evaluatable subtree
            MemberExpression me => (me.Expression == null || canBeEvaluated(me.Expression)) &&
                                   me.Member is FieldInfo or PropertyInfo,

            // static or pure method call
            MethodCallExpression mc => (mc.Object == null || canBeEvaluated(mc.Object)) &&
                                       mc.Arguments.All(canBeEvaluated),

            InvocationExpression ie => canBeEvaluated(ie.Expression) && ie.Arguments.All(canBeEvaluated),

            // constructor call with evaluatable arguments, e.g. new GeoCoordinate(59.9, 10.7) or new DateTime(2020, 1, 1)
            NewExpression ne => ne.Arguments.All(canBeEvaluated),

            // unary / binary ops are evaluatable if all parts are
            UnaryExpression ue => canBeEvaluated(ue.Operand),
            BinaryExpression be => canBeEvaluated(be.Left) && canBeEvaluated(be.Right),
            ConditionalExpression ce => canBeEvaluated(ce.Test) && canBeEvaluated(ce.IfTrue) && canBeEvaluated(ce.IfFalse),

            _ => false
        };
    }

    private Expression evaluateAndRegister(Expression expr) {
        var value = evaluate(expr);
        var name = $"@P{_queryParams.Count}";
        _queryParams.Add(new(name, value));
        return Expression.Variable(expr.Type, name);
        //return Expression.Constant(value, expr.Type);
        //return Expression.Parameter(expr.Type, name);
    }
    private object? evaluate(Expression expr) {
        switch (expr) {
            case ConstantExpression c:
                return c.Value;
            case MemberExpression m:
                var target = m.Expression != null ? evaluate(m.Expression) : null;
                return m.Member switch {
                    FieldInfo fi => fi.GetValue(target),
                    PropertyInfo pi => pi.GetValue(target),
                    _ => throw new NotSupportedException($"Unsupported member: {m.Member.GetType().Name}")
                };
            case MethodCallExpression mc:
                var obj = mc.Object != null ? evaluate(mc.Object) : null;
                var args = mc.Arguments.Select(evaluate).ToArray();
                return mc.Method.Invoke(obj, args);
            case NewExpression ne:
                var ctorArgs = ne.Arguments.Select(evaluate).ToArray();
                return ne.Constructor != null ? ne.Constructor.Invoke(ctorArgs) : Activator.CreateInstance(ne.Type);
            case InvocationExpression ie:
                // Handle calling Func<T> or delegate references
                var lambda = evaluate(ie.Expression);
                var invokedArgs = ie.Arguments.Select(evaluate).ToArray();
                if (lambda is Delegate del)
                    return del.DynamicInvoke(invokedArgs);

                throw new NotSupportedException("Invocation target is not a delegate.");
            case UnaryExpression { NodeType: ExpressionType.Convert or ExpressionType.ConvertChecked } conversion:
                var operand = evaluate(conversion.Operand);
                if (conversion.Method == null && tryConvert(operand, conversion.Type, out var converted)) return converted;
                return run(conversion.Update(Expression.Constant(operand, conversion.Operand.Type)));
            case UnaryExpression or BinaryExpression or ConditionalExpression:
                return run(expr);
            default: throw new NotSupportedException($"Cannot evaluate {expr.NodeType}");
        }
    }
    // run whole, so && || ?? ?: keep their short circuit and a nullable operand its type; run once, so not worth compiling to IL
    static object? run(Expression expr)
        => Expression.Lambda<Func<object?>>(Expression.Convert(expr, typeof(object))).Compile(preferInterpretation: true)();
    // the conversions most queries have, as an enum compared to a variable: running them costs 2 µs, this next to nothing
    static bool tryConvert(object? value, Type type, out object? converted) {
        converted = value;
        var to = Nullable.GetUnderlyingType(type) ?? type;
        if (value == null) return to != type || !type.IsValueType;
        if (to.IsInstanceOfType(value)) return true;
        bool exact = value is Enum ? to == Enum.GetUnderlyingType(value.GetType())
            : value is int && (to == typeof(long) || to == typeof(double) || to == typeof(decimal));
        if (exact) converted = Convert.ChangeType(value, to, System.Globalization.CultureInfo.InvariantCulture);
        return exact;
    }
}
