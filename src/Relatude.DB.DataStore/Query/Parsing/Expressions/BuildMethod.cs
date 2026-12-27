using Relatude.DB.Common;
using Relatude.DB.Datamodels;
using Relatude.DB.Query.Expressions;
using Relatude.DB.Query.Methods;
using Relatude.DB.Query.Parsing.Tokens;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Relatude.DB.Query.Parsing.Expressions;

// ── Parameter abstraction ────────────────────────────────────────────────────

enum MethodParamKind { Constant, Lambda, Any }

class MethodParamDef(MethodParamKind kind, bool isOptional = false, bool allowNull = false) {
    public MethodParamKind Kind { get; } = kind;
    public bool IsOptional { get; } = isOptional;
    public bool AllowNull { get; } = allowNull;

    public static MethodParamDef Required(MethodParamKind kind) => new(kind);
    public static MethodParamDef Optional(MethodParamKind kind) => new(kind, isOptional: true);
    public static MethodParamDef Nullable(MethodParamKind kind) => new(kind, allowNull: true);

    public void Validate(TokenBase token, int index, string methodName) {
        if (!AllowNull && token == null)
            throw new ArgumentNullException($"Parameter {index} of '{methodName}' must not be null.");
        if (token == null) return;
        if (Kind == MethodParamKind.Constant && token is not ValueConstantToken)
            throw new Exception($"Parameter {index} of '{methodName}' must be a constant value.");
        if (Kind == MethodParamKind.Lambda && token is not LambdaToken)
            throw new Exception($"Parameter {index} of '{methodName}' must be a lambda expression.");
    }
}

// ── Method abstraction ───────────────────────────────────────────────────────

abstract class MethodDef {
    public abstract string[] Names { get; }
    /// <summary>Minimum number of arguments required.</summary>
    public abstract int MinArgs { get; }
    /// <summary>Maximum number of arguments allowed (-1 = unlimited).</summary>
    public virtual int MaxArgs => MinArgs;
    /// <summary>Parameter definitions (by position). May be shorter than MaxArgs for variadic methods.</summary>
    public virtual MethodParamDef[] Params => [];

    protected void ValidateArgs(MethodCallToken e) {
        if (e.Arguments.Count < MinArgs)
            throw new Exception($"'{Names[0]}' requires at least {MinArgs} argument(s).");
        if (MaxArgs >= 0 && e.Arguments.Count > MaxArgs)
            throw new Exception($"'{Names[0]}' accepts at most {MaxArgs} argument(s).");
        for (int i = 0; i < Math.Min(Params.Length, e.Arguments.Count); i++)
            if (!Params[i].IsOptional || i < e.Arguments.Count)
                Params[i].Validate(e.Arguments[i], i, Names[0]);
    }

    protected static IExpression BuildSource(MethodCallToken e, Datamodel dm) {
        if (e.Subject == null) throw new NullReferenceException($"Subject of '{e.Name}' must not be null.");
        return ExpressionTreeBuilder.Build(e.Subject, dm);
    }

    /// <summary>The "x.Name" the method is called on, for methods that only apply to a property.</summary>
    protected static string subjectPath(MethodCallToken e, string methodName) {
        if (e.Subject is not VariableReferenceToken subject)
            throw new Exception($"'{methodName}' is only supported directly on a property of the queried node, like x.Name.{methodName}(\"abc\").");
        return subject.Name;
    }

    protected static LambdaExpression BuildLambda(LambdaToken lambda, Datamodel dm, string methodName) {
        if (lambda.Paramaters == null || lambda.Paramaters.Length != 1)
            throw new Exception($"'{methodName}' only accepts a lambda with exactly one parameter.");
        return ExpressionTreeBuilder.BuildLambda(lambda, dm);
    }

    public IExpression Build(MethodCallToken e, Datamodel dm) {
        ValidateArgs(e);
        return Create(e, dm);
    }

    protected abstract IExpression Create(MethodCallToken e, Datamodel dm);
}

// ── Concrete method definitions ──────────────────────────────────────────────

sealed class SelectMethodDef : MethodDef {
    public override string[] Names => ["select"];
    public override int MinArgs => 1;
    public override MethodParamDef[] Params => [MethodParamDef.Required(MethodParamKind.Lambda)];
    protected override IExpression Create(MethodCallToken e, Datamodel dm)
        => new SelectMethod(BuildSource(e, dm), BuildLambda((LambdaToken)e.Arguments[0], dm, Names[0]));
}

sealed class SelectIdMethodDef : MethodDef {
    public override string[] Names => ["selectid"];
    public override int MinArgs => 0;
    protected override IExpression Create(MethodCallToken e, Datamodel dm) => new SelectIdMethod(BuildSource(e, dm));
}

sealed class WhereMethodDef : MethodDef {
    public override string[] Names => ["where"];
    public override int MinArgs => 1;
    public override int MaxArgs => 1;
    public override MethodParamDef[] Params => [MethodParamDef.Required(MethodParamKind.Lambda)];
    protected override IExpression Create(MethodCallToken e, Datamodel dm) {
        if (e.Arguments[0] is not LambdaToken lambda) throw new Exception("Where statement only accepts lambda expressions as argument.");
        return new WhereMethod(BuildSource(e, dm), BuildLambda(lambda, dm, Names[0]));
    }
}

sealed class WhereTypesMethodDef : MethodDef {
    public override string[] Names => ["wheretypes"];
    public override int MinArgs => 1;
    public override int MaxArgs => 2;
    public override MethodParamDef[] Params => [MethodParamDef.Required(MethodParamKind.Constant), MethodParamDef.Optional(MethodParamKind.Constant)];
    protected override IExpression Create(MethodCallToken e, Datamodel dm) {
        if (e.Arguments[0] is not ValueConstantToken arg1) throw new Exception("WhereTypes first argument must be a constant.");
        bool includeDescendants = e.Arguments.Count > 1 && e.Arguments[1] is ValueConstantToken arg2 ? arg2.GetBoolValue() : true;
        return new WhereTypesMethod(BuildSource(e, dm), arg1.GetNodeTypeGuids(dm), includeDescendants);
    }
}

sealed class OrderByMethodDef : MethodDef {
    public override string[] Names => ["orderby"];
    public override int MinArgs => 1;
    public override int MaxArgs => 2;
    public override MethodParamDef[] Params => [MethodParamDef.Required(MethodParamKind.Lambda), MethodParamDef.Optional(MethodParamKind.Any)];
    protected override IExpression Create(MethodCallToken e, Datamodel dm) {
        if (e.Arguments[0] is not LambdaToken lambda) throw new Exception("OrderBy statement only accepts lambda expressions as argument.");
        var descending = e.Arguments.Count > 1 && string.Equals(e.Arguments[1] + "", "true", StringComparison.OrdinalIgnoreCase);
        return new OrderByMethod(BuildSource(e, dm), BuildLambda(lambda, dm, Names[0]), descending);
    }
}

sealed class FacetsMethodDef : MethodDef {
    public override string[] Names => ["facets"];
    public override int MinArgs => 0;
    public override int MaxArgs => -1;
    protected override IExpression Create(MethodCallToken e, Datamodel dm) {
        foreach (var arg in e.Arguments) if (arg is not ValueConstantToken) throw new Exception("Only string arguments allowed in facets expression.");
        return new FacetMethod(BuildSource(e, dm), e.Arguments.Cast<ValueConstantToken>().Select(a => a.GetStringValue()), dm);
    }
}

sealed class AddFacetsOfTypeMethodDef : MethodDef { // addfacetsoftype(type[, includeDescendants[, maxDistinctValues]])
    public override string[] Names => ["addfacetsoftype"];
    public override int MinArgs => 1;
    public override int MaxArgs => 3;
    public override MethodParamDef[] Params => [MethodParamDef.Required(MethodParamKind.Constant), MethodParamDef.Optional(MethodParamKind.Constant), MethodParamDef.Optional(MethodParamKind.Constant)];
    protected override IExpression Create(MethodCallToken e, Datamodel dm) {
        if (BuildSource(e, dm) is not FacetMethod fc) throw new Exception("Expected facet expression.");
        var args = e.Arguments.Cast<ValueConstantToken>().ToArray();
        var name = args[0].GetStringValue();
        var typeId = Guid.TryParse(name, out var id) ? id
            : dm.NodeTypesByShortName.TryGetValue(name, out var types) && types.Length == 1 ? types[0].Id
            : throw new Exception("Unknown node type: " + name);
        fc.AddFacetsOfType(typeId, args.Length > 1 && args[1].GetBoolValue(), args.Length > 2 ? args[2].GetIntValue() : 0);
        return fc;
    }
}

sealed class AddFacetsOfResultMethodDef : MethodDef {
    public override string[] Names => ["addfacetsofresult"];
    public override int MinArgs => 0;
    public override int MaxArgs => 1;
    public override MethodParamDef[] Params => [MethodParamDef.Optional(MethodParamKind.Constant)];
    protected override IExpression Create(MethodCallToken e, Datamodel dm) {
        if (BuildSource(e, dm) is not FacetMethod fc) throw new Exception("Expected facet expression.");
        fc.AddFacetsOfResult(e.Arguments.Count > 0 ? ((ValueConstantToken)e.Arguments[0]).GetIntValue() : 0);
        return fc;
    }
}

sealed class OnlyNamedFacetsMethodDef : MethodDef {
    public override string[] Names => ["onlynamedfacets"];
    public override int MinArgs => 0;
    protected override IExpression Create(MethodCallToken e, Datamodel dm) {
        if (BuildSource(e, dm) is not FacetMethod fc) throw new Exception("Expected facet expression.");
        fc.OnlyNamedFacets();
        return fc;
    }
}

sealed class ExcludeFacetMethodDef : MethodDef {
    public override string[] Names => ["excludefacet"];
    public override int MinArgs => 1;
    public override MethodParamDef[] Params => [MethodParamDef.Required(MethodParamKind.Constant)];
    protected override IExpression Create(MethodCallToken e, Datamodel dm) {
        if (BuildSource(e, dm) is not FacetMethod fc) throw new Exception("Expected facet expression.");
        fc.ExcludeFacet(((ValueConstantToken)e.Arguments[0]).GetStringValue());
        return fc;
    }
}

sealed class AddFacetMethodDef : MethodDef {
    public override string[] Names => ["addfacet"];
    public override int MinArgs => 1;
    public override MethodParamDef[] Params => [MethodParamDef.Required(MethodParamKind.Constant)];
    protected override IExpression Create(MethodCallToken e, Datamodel dm) {
        if (BuildSource(e, dm) is not FacetMethod fc) throw new Exception("Expected facet expression.");
        if (e.Arguments[0] is not ValueConstantToken arg) throw new Exception("Only string arguments allowed in facet expression.");
        fc.AddFacet(arg.GetStringValue());
        return fc;
    }
}

sealed class AddValueFacetMethodDef : MethodDef {
    public override string[] Names => ["addvaluefacet"];
    public override int MinArgs => 1;
    public override int MaxArgs => 2;
    public override MethodParamDef[] Params => [MethodParamDef.Required(MethodParamKind.Constant), MethodParamDef.Optional(MethodParamKind.Constant)];
    protected override IExpression Create(MethodCallToken e, Datamodel dm) {
        if (BuildSource(e, dm) is not FacetMethod fc) throw new Exception("Expected facet expression.");
        if (e.Arguments[0] is not ValueConstantToken arg) throw new Exception("Only string arguments allowed in facet expression.");
        if (e.Arguments.Count == 1) { fc.AddValueFacet(arg.GetStringValue()); return fc; }
        if (e.Arguments[1] is not ValueConstantToken arg2) throw new Exception("Only string arguments allowed in facet expression.");
        fc.AddValueFacet(arg.GetStringValue(), arg2.GetRawStringValue());
        return fc;
    }
}

sealed class AddRangeFacetMethodDef : MethodDef {
    public override string[] Names => ["addrangefacet"];
    public override int MinArgs => 1;
    public override int MaxArgs => 3;
    public override MethodParamDef[] Params => [MethodParamDef.Required(MethodParamKind.Constant), MethodParamDef.Optional(MethodParamKind.Constant), MethodParamDef.Optional(MethodParamKind.Constant)];
    protected override IExpression Create(MethodCallToken e, Datamodel dm) {
        if (BuildSource(e, dm) is not FacetMethod fc) throw new Exception("Expected facet expression.");
        if (e.Arguments[0] is not ValueConstantToken arg) throw new Exception("Only string arguments allowed in facet expression.");
        if (e.Arguments.Count == 1) { fc.AddRangeFacet(arg.GetStringValue()); return fc; }
        if (e.Arguments[1] is not ValueConstantToken arg2) throw new Exception("Only string arguments allowed in facet expression.");
        if (e.Arguments[2] is not ValueConstantToken arg3) throw new Exception("Only string arguments allowed in facet expression.");
        fc.AddRangeFacet(arg.GetStringValue(), arg2.GetRawStringValue(), arg3.GetRawStringValue());
        return fc;
    }
}

sealed class SetFacetValueMethodDef : MethodDef {
    public override string[] Names => ["setfacetvalue"];
    public override int MinArgs => 2;
    public override MethodParamDef[] Params => [MethodParamDef.Required(MethodParamKind.Constant), MethodParamDef.Required(MethodParamKind.Constant)];
    protected override IExpression Create(MethodCallToken e, Datamodel dm) {
        if (BuildSource(e, dm) is not FacetMethod fc) throw new Exception("Expected facet expression.");
        fc.SetFacetValue(((ValueConstantToken)e.Arguments[0]).GetStringValue(), ((ValueConstantToken)e.Arguments[1]).GetRawStringValue());
        return fc;
    }
}

sealed class SetFacetRangeValueMethodDef : MethodDef {
    // setfacetrangevalue(property, from, to[, toInclusive])
    public override string[] Names => ["setfacetrangevalue"];
    public override int MinArgs => 3;
    public override int MaxArgs => 4;
    public override MethodParamDef[] Params => [MethodParamDef.Required(MethodParamKind.Constant), MethodParamDef.Required(MethodParamKind.Constant), MethodParamDef.Required(MethodParamKind.Constant), MethodParamDef.Optional(MethodParamKind.Constant)];
    protected override IExpression Create(MethodCallToken e, Datamodel dm) {
        if (BuildSource(e, dm) is not FacetMethod fc) throw new Exception("Expected facet expression.");
        fc.SetFacetRangeValue(((ValueConstantToken)e.Arguments[0]).GetStringValue(), ((ValueConstantToken)e.Arguments[1]).GetRawStringValue(), ((ValueConstantToken)e.Arguments[2]).GetRawStringValue(), e.Arguments.Count < 4 || PivotArgs.Bool(e, 3));
        return fc;
    }
}

sealed class SetFacetMissingValueMethodDef : MethodDef {
    public override string[] Names => ["setfacetmissingvalue"];
    public override int MinArgs => 1;
    public override MethodParamDef[] Params => [MethodParamDef.Required(MethodParamKind.Constant)];
    protected override IExpression Create(MethodCallToken e, Datamodel dm) {
        if (BuildSource(e, dm) is not FacetMethod fc) throw new Exception("Expected facet expression.");
        fc.SetFacetMissingValue(((ValueConstantToken)e.Arguments[0]).GetStringValue());
        return fc;
    }
}

sealed class SetFacetOptionsMethodDef : MethodDef {
    // setfacetoptions(property, maxValues, minCount, includeMissing, sortByCount[, rangeCount])
    public override string[] Names => ["setfacetoptions"];
    public override int MinArgs => 5;
    public override int MaxArgs => 6;
    public override MethodParamDef[] Params => [MethodParamDef.Required(MethodParamKind.Constant), MethodParamDef.Required(MethodParamKind.Constant), MethodParamDef.Required(MethodParamKind.Constant), MethodParamDef.Required(MethodParamKind.Constant), MethodParamDef.Required(MethodParamKind.Constant), MethodParamDef.Optional(MethodParamKind.Constant)];
    protected override IExpression Create(MethodCallToken e, Datamodel dm) {
        if (BuildSource(e, dm) is not FacetMethod fc) throw new Exception("Expected facet expression.");
        string arg(int i) => ((ValueConstantToken)e.Arguments[i]).GetRawStringValue();
        var rangeCount = e.Arguments.Count > 5 ? int.Parse(arg(5)) : 0;
        fc.SetFacetOptions(arg(0), int.Parse(arg(1)), int.Parse(arg(2)), bool.Parse(arg(3)), bool.Parse(arg(4)), rangeCount);
        return fc;
    }
}

sealed class SearchMethodDef : MethodDef {
    public override string[] Names => ["search", "wheresearch"];
    public override int MinArgs => 1;
    public override int MaxArgs => 6;
    public override MethodParamDef[] Params => [
        MethodParamDef.Required(MethodParamKind.Constant),
        MethodParamDef.Optional(MethodParamKind.Constant),
        MethodParamDef.Optional(MethodParamKind.Constant),
        MethodParamDef.Optional(MethodParamKind.Constant),
        MethodParamDef.Optional(MethodParamKind.Constant),
        MethodParamDef.Optional(MethodParamKind.Constant),
    ];
    protected override IExpression Create(MethodCallToken e, Datamodel dm) {
        foreach (var arg in e.Arguments) if (arg is not ValueConstantToken) throw new Exception("Only constant arguments allowed in search expression.");
        var source = BuildSource(e, dm);
        var args = e.Arguments.Cast<ValueConstantToken>().ToArray();
        var searchText = args[0].GetStringValue();
        double? semanticRatio = args.Length > 1 ? args[1].GetDoubleOrNullValue() : null;
        float? minVectorSimilarity = args.Length > 2 ? args[2].GetFloatOrNullValue() : null;
        bool? orSearch = args.Length > 3 ? args[3].GetBoolOrNullValue() : null;
        int? maxWordsEvaluated = args.Length > 4 ? args[4].GetIntOrNullValue() : null;
        int? maxHitsEvaluated = args.Length > 5 ? args[5].GetIntOrNullValue() : null;
        return string.Equals(e.Name, "wheresearch", StringComparison.OrdinalIgnoreCase)
            ? new WhereSearchMethod(source, searchText, semanticRatio, minVectorSimilarity, orSearch, maxWordsEvaluated)
            : new SearchMethod(source, searchText, semanticRatio, minVectorSimilarity, orSearch, maxWordsEvaluated, maxHitsEvaluated);
    }
}

sealed class PageMethodDef : MethodDef {
    public override string[] Names => ["page"];
    public override int MinArgs => 2;
    public override MethodParamDef[] Params => [MethodParamDef.Required(MethodParamKind.Constant), MethodParamDef.Required(MethodParamKind.Constant)];
    protected override IExpression Create(MethodCallToken e, Datamodel dm)
        => new PageMethod(BuildSource(e, dm), ((ValueConstantToken)e.Arguments[0]).GetIntValue(), ((ValueConstantToken)e.Arguments[1]).GetIntValue());
}

sealed class TakeMethodDef : MethodDef {
    public override string[] Names => ["take"];
    public override int MinArgs => 1;
    public override MethodParamDef[] Params => [MethodParamDef.Required(MethodParamKind.Constant)];
    protected override IExpression Create(MethodCallToken e, Datamodel dm)
        => new TakeMethod(BuildSource(e, dm), ((ValueConstantToken)e.Arguments[0]).GetIntValue());
}

sealed class SkipMethodDef : MethodDef {
    public override string[] Names => ["skip"];
    public override int MinArgs => 1;
    public override MethodParamDef[] Params => [MethodParamDef.Required(MethodParamKind.Constant)];
    protected override IExpression Create(MethodCallToken e, Datamodel dm)
        => new SkipMethod(BuildSource(e, dm), ((ValueConstantToken)e.Arguments[0]).GetIntValue());
}

sealed class CountMethodDef : MethodDef {
    public override string[] Names => ["count"];
    public override int MinArgs => 0;
    protected override IExpression Create(MethodCallToken e, Datamodel dm) => new CountMethod(BuildSource(e, dm));
}

sealed class SumMethodDef : MethodDef {
    public override string[] Names => ["sum"];
    public override int MinArgs => 0;
    public override int MaxArgs => 1;
    public override MethodParamDef[] Params => [MethodParamDef.Optional(MethodParamKind.Lambda)];
    protected override IExpression Create(MethodCallToken e, Datamodel dm) {
        var source = BuildSource(e, dm);
        LambdaExpression? lambdaEx = null;
        if (e.Arguments.Count > 0) {
            if (e.Arguments[0] is not LambdaToken lambda) throw new Exception("Sum statement only accepts a lambda expression as argument.");
            lambdaEx = BuildLambda(lambda, dm, Names[0]);
        }
        return new SumMethod(source, lambdaEx);
    }
}

sealed class RelationMethodDef : MethodDef {
    public override string[] Names => ["any", "is", "has"];
    public override int MinArgs => 1;
    public override MethodParamDef[] Params => [MethodParamDef.Required(MethodParamKind.Any)];
    protected override IExpression Create(MethodCallToken e, Datamodel dm) {
        if (e.Subject == null) throw new NullReferenceException();
        var path = (e.Subject as VariableReferenceToken)?.Name ?? throw new NullReferenceException();
        return new RelationExpression(path, e.Arguments[0].ToString(), e.Name.ToLower());
    }
}

sealed class WhereInMethodDef : MethodDef {
    public override string[] Names => ["wherein"];
    public override int MinArgs => 2;
    public override MethodParamDef[] Params => [MethodParamDef.Required(MethodParamKind.Constant), MethodParamDef.Required(MethodParamKind.Constant)];
    protected override IExpression Create(MethodCallToken e, Datamodel dm) {
        if (e.Arguments[0] is not ValueConstantToken prop) throw new Exception("Only string arguments allowed as property in WhereIn expression.");
        if (e.Arguments[1] is not ValueConstantToken id) throw new Exception("Only string arguments allowed as id in WhereIn expression.");
        var propId = prop.GetPropertyId(dm);
        return new WhereInMethod(BuildSource(e, dm), propId, id.GetPropertyValues(dm, propId));
    }
}

sealed class WhereInIdsMethodDef : MethodDef {
    public override string[] Names => ["whereinids"];
    public override int MinArgs => 1;
    public override MethodParamDef[] Params => [MethodParamDef.Required(MethodParamKind.Constant)];
    protected override IExpression Create(MethodCallToken e, Datamodel dm) {
        if (e.Arguments[0] is not ValueConstantToken id) throw new Exception("WhereInIds requires a constant argument.");
        return new WhereInIdsMethod(BuildSource(e, dm), id.GetGuids());
    }
}

sealed class RelatesAnyMethodDef : MethodDef {
    public override string[] Names => ["relatesany"];
    public override int MinArgs => 2;
    public override MethodParamDef[] Params => [MethodParamDef.Required(MethodParamKind.Constant), MethodParamDef.Required(MethodParamKind.Constant)];
    protected override IExpression Create(MethodCallToken e, Datamodel dm) {
        if (e.Arguments[0] is not ValueConstantToken prop) throw new Exception("Only string arguments allowed as property in RelatesAny expression.");
        if (e.Arguments[1] is not ValueConstantToken id) throw new Exception("Only string arguments allowed as id in RelatesAny expression.");
        return new RelatesAnyMethod(BuildSource(e, dm), dm, prop.GetStringValue(), id.GetStringValue());
    }
}

sealed class RelatesMethodDef : MethodDef {
    public override string[] Names => ["relates"];
    public override int MinArgs => 2;
    public override MethodParamDef[] Params => [MethodParamDef.Required(MethodParamKind.Constant), MethodParamDef.Required(MethodParamKind.Constant)];
    protected override IExpression Create(MethodCallToken e, Datamodel dm) {
        if (e.Arguments[0] is not ValueConstantToken prop) throw new Exception("Only string arguments allowed as property in Relates expression.");
        if (e.Arguments[1] is not ValueConstantToken id) throw new Exception("Only string arguments allowed as id in Relates expression.");
        return new RelatesMethod(BuildSource(e, dm), dm, prop.GetStringValue(), id.GetStringValue());
    }
}

sealed class RelatesNotMethodDef : MethodDef {
    public override string[] Names => ["relatesnot"];
    public override int MinArgs => 2;
    public override MethodParamDef[] Params => [MethodParamDef.Required(MethodParamKind.Constant), MethodParamDef.Required(MethodParamKind.Constant)];
    protected override IExpression Create(MethodCallToken e, Datamodel dm) {
        if (e.Arguments[0] is not ValueConstantToken prop) throw new Exception("Only string arguments allowed as property in RelatesNot expression.");
        if (e.Arguments[1] is not ValueConstantToken id) throw new Exception("Only string arguments allowed as id in RelatesNot expression.");
        return new RelatesNotMethod(BuildSource(e, dm), dm, prop.GetStringValue(), id.GetStringValue());
    }
}

sealed class TraverseMethodDef : MethodDef {
    // traverse(property, minLevel, maxLevel[, direction[, maxVisited]])
    public override string[] Names => ["traverse"];
    public override int MinArgs => 3;
    public override int MaxArgs => 5;
    public override MethodParamDef[] Params => [
        MethodParamDef.Required(MethodParamKind.Constant),
        MethodParamDef.Required(MethodParamKind.Constant),
        MethodParamDef.Required(MethodParamKind.Constant),
        MethodParamDef.Optional(MethodParamKind.Constant),
        MethodParamDef.Optional(MethodParamKind.Constant),
    ];
    protected override IExpression Create(MethodCallToken e, Datamodel dm) {
        foreach (var arg in e.Arguments) if (arg is not ValueConstantToken) throw new Exception("Only constant arguments allowed in Traverse expression.");
        var args = e.Arguments.Cast<ValueConstantToken>().ToArray();
        return new TraverseMethod(BuildSource(e, dm), dm,
            args[0].GetStringValue(),
            args[1].GetIntValue(),
            args[2].GetIntValue(),
            args.Length > 3 ? args[3].GetIntValue() : 0,
            args.Length > 4 ? args[4].GetIntOrNullValue() : null);
    }
}

sealed class ShortestPathMethodDef : MethodDef {
    // shortestpath(property, fromId, toId[, maxLevel[, direction[, maxVisited]]])
    public override string[] Names => ["shortestpath"];
    public override int MinArgs => 3;
    public override int MaxArgs => 6;
    public override MethodParamDef[] Params => [
        MethodParamDef.Required(MethodParamKind.Constant),
        MethodParamDef.Required(MethodParamKind.Constant),
        MethodParamDef.Required(MethodParamKind.Constant),
        MethodParamDef.Optional(MethodParamKind.Constant),
        MethodParamDef.Optional(MethodParamKind.Constant),
        MethodParamDef.Optional(MethodParamKind.Constant),
    ];
    protected override IExpression Create(MethodCallToken e, Datamodel dm) {
        foreach (var arg in e.Arguments) if (arg is not ValueConstantToken) throw new Exception("Only constant arguments allowed in ShortestPath expression.");
        var args = e.Arguments.Cast<ValueConstantToken>().ToArray();
        return new ShortestPathMethod(BuildSource(e, dm), dm,
            args[0].GetStringValue(),
            args[1].GetStringValue(),
            args[2].GetStringValue(),
            args.Length > 3 ? args[3].GetIntValue() : 1000,
            args.Length > 4 ? args[4].GetIntValue() : 0,
            args.Length > 5 ? args[5].GetIntOrNullValue() : null);
    }
}

sealed class IncludeMethodDef : MethodDef {
    // include(path[, filterLambda]) - the optional lambda filters the related nodes of the LAST segment of the path
    public override string[] Names => ["include"];
    public override int MinArgs => 1;
    public override int MaxArgs => 2;
    public override MethodParamDef[] Params => [MethodParamDef.Required(MethodParamKind.Constant), MethodParamDef.Optional(MethodParamKind.Lambda)];
    protected override IExpression Create(MethodCallToken e, Datamodel dm) {
        if (e.Arguments[0] is not ValueConstantToken prop) throw new Exception("Only string arguments allowed as property in include expression.");
        LambdaExpression? filter = null;
        if (e.Arguments.Count > 1) {
            if (e.Arguments[1] is not LambdaToken lambda) throw new Exception("Second argument of Include must be a lambda expression filtering the included nodes.");
            filter = BuildLambda(lambda, dm, Names[0]);
        }
        return new IncludeMethod(BuildSource(e, dm), dm, prop.GetStringValue(), filter);
    }
}

sealed class InRangeMethodDef : MethodDef {
    public override string[] Names => ["inrange"];
    public override int MinArgs => 2;
    public override MethodParamDef[] Params => [MethodParamDef.Required(MethodParamKind.Any), MethodParamDef.Required(MethodParamKind.Any)];
    protected override IExpression Create(MethodCallToken e, Datamodel dm) {
        if (e.Subject == null) throw new NullReferenceException();
        var path = (e.Subject as VariableReferenceToken)?.Name ?? throw new NullReferenceException();
        return new RangeExpression(path, boundValue(e.Arguments[0]), boundValue(e.Arguments[1]));
    }
    // keep the token's typed value (parameter-bound DateTime, ticks number string, string literal):
    // token.ToString() renders parameter values with the current culture, which cannot be parsed
    // back reliably and drops sub-second precision
    static object boundValue(TokenBase token) =>
        token is ValueConstantToken vc && vc.DirectValue != null ? vc.DirectValue : token.ToString();
}

sealed class ContainsMethodDef : MethodDef {
    // x.Tags.Contains("red") holds an element on an array property, an ordinal substring on a string
    // property. The optional second argument is a StringComparison, only accepted as Ordinal.
    public override string[] Names => ["contains"];
    public override int MinArgs => 1;
    public override int MaxArgs => 2;
    public override MethodParamDef[] Params => [MethodParamDef.Required(MethodParamKind.Constant), MethodParamDef.Optional(MethodParamKind.Constant)];
    protected override IExpression Create(MethodCallToken e, Datamodel dm) {
        var subject = subjectPath(e, "Contains");
        if (e.Arguments.Count > 1) StringMethodExpressionUtil.ValidateComparison(((ValueConstantToken)e.Arguments[1]).DirectValue, "Contains");
        return new ContainsExpression(subject, ((ValueConstantToken)e.Arguments[0]).DirectValue);
    }
}

sealed class StartsWithMethodDef : MethodDef {
    // x.Name.StartsWith("Hello") on a string property. The optional second argument is a
    // StringComparison, only accepted as Ordinal.
    public override string[] Names => ["startswith"];
    public override int MinArgs => 1;
    public override int MaxArgs => 2;
    public override MethodParamDef[] Params => [MethodParamDef.Required(MethodParamKind.Constant), MethodParamDef.Optional(MethodParamKind.Constant)];
    protected override IExpression Create(MethodCallToken e, Datamodel dm) {
        var subject = subjectPath(e, "StartsWith");
        if (e.Arguments.Count > 1) StringMethodExpressionUtil.ValidateComparison(((ValueConstantToken)e.Arguments[1]).DirectValue, "StartsWith");
        return new StartsWithExpression(subject, ((ValueConstantToken)e.Arguments[0]).DirectValue);
    }
}

sealed class MatchesSearchMethodDef : MethodDef {
    // x.Body.MatchesSearch("wool jacket"[, semanticRatio, minimumVectorSimilarity, orSearch, maxWordsEvaluated]):
    // the search of "search"/"wheresearch" narrowed to one property, and usable as a predicate
    public override string[] Names => ["matchessearch"];
    public override int MinArgs => 1;
    public override int MaxArgs => 5;
    public override MethodParamDef[] Params => [
        MethodParamDef.Required(MethodParamKind.Constant),
        MethodParamDef.Optional(MethodParamKind.Constant),
        MethodParamDef.Optional(MethodParamKind.Constant),
        MethodParamDef.Optional(MethodParamKind.Constant),
        MethodParamDef.Optional(MethodParamKind.Constant),
    ];
    protected override IExpression Create(MethodCallToken e, Datamodel dm) {
        var subject = subjectPath(e, "MatchesSearch");
        foreach (var arg in e.Arguments) if (arg is not ValueConstantToken) throw new Exception("Only constant arguments allowed in MatchesSearch expression.");
        var args = e.Arguments.Cast<ValueConstantToken>().ToArray();
        return new MatchesSearchExpression(subject, args[0].DirectValue,
            args.Length > 1 ? args[1].GetDoubleOrNullValue() : null,
            args.Length > 2 ? args[2].GetFloatOrNullValue() : null,
            args.Length > 3 ? args[3].GetBoolOrNullValue() : null,
            args.Length > 4 ? args[4].GetIntOrNullValue() : null);
    }
}

sealed class IsWithinMethodDef : MethodDef {
    public override string[] Names => ["iswithin"];
    public override int MinArgs => 2;
    public override MethodParamDef[] Params => [MethodParamDef.Required(MethodParamKind.Constant), MethodParamDef.Required(MethodParamKind.Constant)];
    protected override IExpression Create(MethodCallToken e, Datamodel dm) {
        if (e.Subject == null) throw new NullReferenceException();
        var path = (e.Subject as VariableReferenceToken)?.Name ?? throw new NullReferenceException();
        var center = ((ValueConstantToken)e.Arguments[0]).DirectValue;
        var meters = ((ValueConstantToken)e.Arguments[1]).DirectValue;
        return new GeoWithinExpression(path, center, meters);
    }
}

sealed class DistanceToMethodDef : MethodDef {
    public override string[] Names => ["distanceto"];
    public override int MinArgs => 1;
    public override MethodParamDef[] Params => [MethodParamDef.Required(MethodParamKind.Constant)];
    protected override IExpression Create(MethodCallToken e, Datamodel dm) {
        if (e.Subject == null) throw new NullReferenceException();
        var path = (e.Subject as VariableReferenceToken)?.Name ?? throw new NullReferenceException();
        var center = ((ValueConstantToken)e.Arguments[0]).DirectValue;
        return new GeoDistanceExpression(path, center);
    }
}

sealed class WhereCultureMethodDef : MethodDef {
    public override string[] Names => ["whereculture"];
    public override int MinArgs => 1;
    public override MethodParamDef[] Params => [MethodParamDef.Required(MethodParamKind.Any)];
    protected override IExpression Create(MethodCallToken e, Datamodel dm) => new WhereCultureMethod(BuildSource(e, dm), e.Arguments[0].ToString());
}

sealed class WhereCultureFallbackMethodDef : MethodDef {
    public override string[] Names => ["whereculturefallback"];
    public override int MinArgs => 1;
    public override MethodParamDef[] Params => [MethodParamDef.Required(MethodParamKind.Any)];
    protected override IExpression Create(MethodCallToken e, Datamodel dm) => new WhereCultureFallbackMethod(BuildSource(e, dm), e.Arguments[0].ToString());
}

/// <summary>WherePublishedIn(culture, has = true): a code, an id, or null or "" for no culture; then true or false.</summary>
sealed class WherePublishedInMethodDef : MethodDef {
    public override string[] Names => ["wherepublishedin"];
    public override int MinArgs => 1;
    public override int MaxArgs => 3;
    public override MethodParamDef[] Params => [MethodParamDef.Nullable(MethodParamKind.Constant), MethodParamDef.Optional(MethodParamKind.Constant), MethodParamDef.Optional(MethodParamKind.Constant)];
    protected override IExpression Create(MethodCallToken e, Datamodel dm) {
        var culture = e.Arguments[0] is ValueConstantToken c ? c.DirectValue switch {
            null => null,
            string s => s,
            Guid g => g.ToString(),
            var other => other.ToString(),
        } : throw new Exception("WherePublishedIn takes a culture's code or id, or null for none. ");
        var has = e.Arguments.Count < 2 || (e.Arguments[1] is ValueConstantToken h ? h.DirectValue switch {
            bool b => b,
            string s when bool.TryParse(s, out var b) => b,
            _ => throw new Exception("WherePublishedIn's second argument is true or false. "),
        } : throw new Exception("WherePublishedIn's second argument is true or false. "));
        return new WherePublishedInMethod(BuildSource(e, dm), culture, has, e.Arguments.Count > 2 && PivotArgs.Bool(e, 2));
    }
}

/// <summary>WhereLinksTo(nodeId) and WhereLinksToUrl(url): the nodes whose published versions link to the node or the URL.</summary>
sealed class WhereLinksToMethodDef(bool url) : MethodDef {
    public override string[] Names => [url ? "wherelinkstourl" : "wherelinksto"];
    public override int MinArgs => 1;
    public override MethodParamDef[] Params => [MethodParamDef.Required(MethodParamKind.Constant)];
    protected override IExpression Create(MethodCallToken e, Datamodel dm) {
        var value = e.Arguments[0] is ValueConstantToken c ? c.DirectValue : null;
        if (url) return new WhereLinksToMethod(BuildSource(e, dm), null, value?.ToString() ?? throw new Exception("WhereLinksToUrl takes a URL. "));
        var id = value switch {
            Guid g => g,
            string s when Guid.TryParse(s, out var g) => g,
            _ => throw new Exception("WhereLinksTo takes the id of a node. "),
        };
        return new WhereLinksToMethod(BuildSource(e, dm), id, null);
    }
}

sealed class WhereHiddenMethodDef : MethodDef {
    public override string[] Names => ["wherehidden"];
    public override int MinArgs => 1;
    public override MethodParamDef[] Params => [MethodParamDef.Required(MethodParamKind.Any)];
    protected override IExpression Create(MethodCallToken e, Datamodel dm) => new WhereHiddenMethod(BuildSource(e, dm), e.Arguments[0].ToString());
}

// ── Pivot ────────────────────────────────────────────────────────────────────
// The pivot clauses mirror the facet clauses: every method chains onto the PivotMethod opened by
// pivot() and mutates its spec. Property arguments arrive as "guid|CodeName" strings, values as raw
// token text typed later by the property (same as facet values), enums by name.

static class PivotArgs {
    public static PivotMethod Source(MethodCallToken e, Datamodel dm) {
        if (e.Subject == null) throw new NullReferenceException($"Subject of '{e.Name}' must not be null.");
        return ExpressionTreeBuilder.Build(e.Subject, dm) as PivotMethod ?? throw new Exception($"'{e.Name}' can only follow Pivot().");
    }
    public static ValueConstantToken Const(MethodCallToken e, int i) =>
        e.Arguments[i] as ValueConstantToken ?? throw new Exception($"Parameter {i} of '{e.Name}' must be a constant value.");
    public static string Str(MethodCallToken e, int i) => Const(e, i).GetRawStringValue();
    public static string? StrOrNull(MethodCallToken e, int i) => e.Arguments.Count > i && Const(e, i).DirectValue != null ? Const(e, i).GetRawStringValue() : null;
    public static int Int(MethodCallToken e, int i) => int.Parse(Str(e, i), System.Globalization.CultureInfo.InvariantCulture);
    public static bool Bool(MethodCallToken e, int i) => bool.Parse(Str(e, i));
    public static TEnum EnumValue<TEnum>(MethodCallToken e, int i) where TEnum : struct, System.Enum {
        var text = Str(e, i);
        if (System.Enum.TryParse<TEnum>(text, true, out var value)) return value;
        throw new Exception($"'{text}' is not a valid {typeof(TEnum).Name}. Expected one of: {string.Join(", ", System.Enum.GetNames<TEnum>())}.");
    }
}

sealed class PivotMethodDef : MethodDef {
    public override string[] Names => ["pivot"];
    public override int MinArgs => 0;
    protected override IExpression Create(MethodCallToken e, Datamodel dm) => new PivotMethod(BuildSource(e, dm), dm);
}

/// <summary>
/// groupby(property, ...): a pivot with one axis in its GroupBy spelling. Every argument is a value
/// level (one group per distinct value, with a group for the nodes without a value, as SQL groups
/// nulls); further levels, measures and options chain on with the pivot clauses. Row totals only,
/// and the cell limit throws rather than truncating - a GroupBy must not lose groups silently.
/// </summary>
sealed class GroupByMethodDef : MethodDef {
    public override string[] Names => ["groupby"];
    public override int MinArgs => 0;
    public override int MaxArgs => -1;
    protected override IExpression Create(MethodCallToken e, Datamodel dm) {
        var pivot = new PivotMethod(BuildSource(e, dm), dm);
        pivot.SetTotals(rows: true, columns: false, subTotals: false);
        pivot.SetLimits(PivotSpec.DefaultMaxCells, throwWhenExceeded: true);
        for (var i = 0; i < e.Arguments.Count; i++) {
            var property = PivotArgs.Str(e, i);
            pivot.AddGroup(true, property, isRange: false, DateInterval.None, 0);
            pivot.SetOptions(true, property, 0, 0, includeMissing: true, null, true, false);
        }
        return pivot;
    }
}

/// <summary>addrow(property[, interval]) / addrowvalues(property) / addrowranges(property[, bucketCount]) and the addcolumn* twins</summary>
sealed class PivotGroupMethodDef(string name, bool rows, bool? isRange) : MethodDef {
    public override string[] Names => [name];
    public override int MinArgs => 1;
    public override int MaxArgs => 2;
    public override MethodParamDef[] Params => [MethodParamDef.Required(MethodParamKind.Constant), MethodParamDef.Optional(MethodParamKind.Constant)];
    protected override IExpression Create(MethodCallToken e, Datamodel dm) {
        var pivot = PivotArgs.Source(e, dm);
        var interval = DateInterval.None;
        var bucketCount = 0;
        if (e.Arguments.Count > 1) {
            if (isRange == null) interval = PivotArgs.EnumValue<DateInterval>(e, 1);
            else if (isRange == true) bucketCount = PivotArgs.Int(e, 1);
            else throw new Exception($"'{name}' accepts at most 1 argument.");
        }
        pivot.AddGroup(rows, PivotArgs.Str(e, 0), isRange, interval, bucketCount);
        return pivot;
    }
}

/// <summary>addrowrange(property, from, to[, displayName]) / addcolumnrange(...)</summary>
sealed class PivotRangeMethodDef(string name, bool rows) : MethodDef {
    public override string[] Names => [name];
    public override int MinArgs => 3;
    public override int MaxArgs => 4;
    public override MethodParamDef[] Params => [MethodParamDef.Required(MethodParamKind.Constant), MethodParamDef.Required(MethodParamKind.Constant), MethodParamDef.Required(MethodParamKind.Constant), MethodParamDef.Optional(MethodParamKind.Constant)];
    protected override IExpression Create(MethodCallToken e, Datamodel dm) {
        var pivot = PivotArgs.Source(e, dm);
        pivot.AddRange(rows, PivotArgs.Str(e, 0), PivotArgs.Str(e, 1), PivotArgs.Str(e, 2), PivotArgs.StrOrNull(e, 3));
        return pivot;
    }
}

/// <summary>addcount([name]) / addcountdistinct|addsum|addaverage|addmin|addmax(property[, name]) / addmeasure(function, property[, name])</summary>
sealed class PivotMeasureMethodDef(string name, PivotFunction? function) : MethodDef {
    public override string[] Names => [name];
    public override int MinArgs => function == PivotFunction.Count ? 0 : function == null ? 2 : 1;
    public override int MaxArgs => MinArgs + 1;
    protected override IExpression Create(MethodCallToken e, Datamodel dm) {
        var pivot = PivotArgs.Source(e, dm);
        if (function == PivotFunction.Count) pivot.AddMeasure(PivotFunction.Count, null, PivotArgs.StrOrNull(e, 0));
        else if (function == null) pivot.AddMeasure(PivotArgs.EnumValue<PivotFunction>(e, 0), PivotArgs.Str(e, 1), PivotArgs.StrOrNull(e, 2));
        else pivot.AddMeasure(function.Value, PivotArgs.Str(e, 0), PivotArgs.StrOrNull(e, 1));
        return pivot;
    }
}

/// <summary>setrowoptions(property, maxGroups, minCount, includeMissing, sortByMeasure, descending, otherGroup) / setcolumnoptions(...)</summary>
sealed class PivotOptionsMethodDef(string name, bool rows) : MethodDef {
    public override string[] Names => [name];
    public override int MinArgs => 7;
    protected override IExpression Create(MethodCallToken e, Datamodel dm) {
        var pivot = PivotArgs.Source(e, dm);
        pivot.SetOptions(rows, PivotArgs.Str(e, 0), PivotArgs.Int(e, 1), PivotArgs.Int(e, 2), PivotArgs.Bool(e, 3), PivotArgs.StrOrNull(e, 4), PivotArgs.Bool(e, 5), PivotArgs.Bool(e, 6));
        return pivot;
    }
}

sealed class PivotTotalsMethodDef : MethodDef {
    public override string[] Names => ["settotals"];
    public override int MinArgs => 3;
    protected override IExpression Create(MethodCallToken e, Datamodel dm) {
        var pivot = PivotArgs.Source(e, dm);
        pivot.SetTotals(PivotArgs.Bool(e, 0), PivotArgs.Bool(e, 1), PivotArgs.Bool(e, 2));
        return pivot;
    }
}

sealed class PivotLimitsMethodDef : MethodDef {
    public override string[] Names => ["setlimits"];
    public override int MinArgs => 2;
    protected override IExpression Create(MethodCallToken e, Datamodel dm) {
        var pivot = PivotArgs.Source(e, dm);
        pivot.SetLimits(PivotArgs.Int(e, 0), PivotArgs.Bool(e, 1));
        return pivot;
    }
}

sealed class PivotRowPagingMethodDef : MethodDef {
    public override string[] Names => ["setrowpaging"];
    public override int MinArgs => 2;
    protected override IExpression Create(MethodCallToken e, Datamodel dm) {
        var pivot = PivotArgs.Source(e, dm);
        pivot.SetRowPaging(PivotArgs.Int(e, 0), PivotArgs.Int(e, 1));
        return pivot;
    }
}

// ── Id terminals ─────────────────────────────────────────────────────────────
// Buckets(), Coordinates() and Words() answer from the ids of a result and its indexes, never from
// a node - what a picture of a whole result needs. Their clauses chain the way the pivot's do:
// AddBucket / AddValueBucket / AddRangeBucket / AddBucketRange and SetBucketOptions onto Buckets() or Coordinates(),
// SortBy onto Buckets(), IgnoreWords and ExcludeNumbers onto Words(). Property arguments are "guid|CodeName" or
// "TypeName.PropertyName" strings, as for the pivot.

static class TerminalArgs {
    public static T Source<T>(MethodCallToken e, Datamodel dm, string after) where T : class {
        if (e.Subject == null) throw new NullReferenceException($"Subject of '{e.Name}' must not be null.");
        return ExpressionTreeBuilder.Build(e.Subject, dm) as T ?? throw new Exception($"'{e.Name}' can only follow {after}.");
    }
    public static int? IntOrNull(MethodCallToken e, int i) => e.Arguments.Count > i && PivotArgs.Const(e, i).DirectValue != null ? PivotArgs.Int(e, i) : null;
    public static long? LongOrNull(MethodCallToken e, int i) => e.Arguments.Count > i && PivotArgs.Const(e, i).DirectValue != null ? long.Parse(PivotArgs.Str(e, i), System.Globalization.CultureInfo.InvariantCulture) : null;
}

sealed class BucketsMethodDef : MethodDef {
    public override string[] Names => ["buckets"];
    public override int MinArgs => 0;
    public override int MaxArgs => -1;
    protected override IExpression Create(MethodCallToken e, Datamodel dm) {
        var properties = new List<string>();
        for (var i = 0; i < e.Arguments.Count; i++) properties.Add(PivotArgs.Str(e, i));
        return new BucketsMethod(BuildSource(e, dm), dm, properties);
    }
}

/// <summary>addbucket(property[, interval]) / addvaluebucket(property) / addrangebucket(property[, bucketCount])</summary>
sealed class AddBucketMethodDef(string name, bool? isRange) : MethodDef {
    public override string[] Names => [name];
    public override int MinArgs => 1;
    public override int MaxArgs => 2;
    public override MethodParamDef[] Params => [MethodParamDef.Required(MethodParamKind.Constant), MethodParamDef.Optional(MethodParamKind.Constant)];
    protected override IExpression Create(MethodCallToken e, Datamodel dm) {
        var source = TerminalArgs.Source<IBucketBuilder>(e, dm, "Buckets() or Coordinates()");
        var interval = DateInterval.None;
        var bucketCount = 0;
        if (e.Arguments.Count > 1) {
            if (isRange == null) interval = PivotArgs.EnumValue<DateInterval>(e, 1);
            else if (isRange == true) bucketCount = PivotArgs.Int(e, 1);
            else throw new Exception($"'{name}' accepts at most 1 argument.");
        }
        source.AddBucket(PivotArgs.Str(e, 0), isRange, interval, bucketCount);
        return (IExpression)source;
    }
}

/// <summary>addbucketrange(property, from, to[, displayName])</summary>
sealed class AddBucketRangeMethodDef : MethodDef {
    public override string[] Names => ["addbucketrange"];
    public override int MinArgs => 3;
    public override int MaxArgs => 4;
    public override MethodParamDef[] Params => [MethodParamDef.Required(MethodParamKind.Constant), MethodParamDef.Required(MethodParamKind.Constant), MethodParamDef.Required(MethodParamKind.Constant), MethodParamDef.Optional(MethodParamKind.Constant)];
    protected override IExpression Create(MethodCallToken e, Datamodel dm) {
        var source = TerminalArgs.Source<IBucketBuilder>(e, dm, "Buckets() or Coordinates()");
        source.AddBucketRange(PivotArgs.Str(e, 0), PivotArgs.Str(e, 1), PivotArgs.Str(e, 2), PivotArgs.StrOrNull(e, 3));
        return (IExpression)source;
    }
}

sealed class SetBucketOptionsMethodDef : MethodDef {
    // setbucketoptions(maxBuckets, includeMissing)
    public override string[] Names => ["setbucketoptions"];
    public override int MinArgs => 2;
    public override MethodParamDef[] Params => [MethodParamDef.Required(MethodParamKind.Constant), MethodParamDef.Required(MethodParamKind.Constant)];
    protected override IExpression Create(MethodCallToken e, Datamodel dm) {
        var source = TerminalArgs.Source<IBucketBuilder>(e, dm, "Buckets() or Coordinates()");
        source.SetBucketOptions(PivotArgs.Int(e, 0), PivotArgs.Bool(e, 1));
        return (IExpression)source;
    }
}

sealed class SortByMethodDef : MethodDef {
    // sortby(property[, descending])
    public override string[] Names => ["sortby"];
    public override int MinArgs => 1;
    public override int MaxArgs => 2;
    public override MethodParamDef[] Params => [MethodParamDef.Required(MethodParamKind.Constant), MethodParamDef.Optional(MethodParamKind.Constant)];
    protected override IExpression Create(MethodCallToken e, Datamodel dm) {
        var buckets = TerminalArgs.Source<BucketsMethod>(e, dm, "Buckets()");
        buckets.SortBy(PivotArgs.Str(e, 0), e.Arguments.Count > 1 && PivotArgs.Bool(e, 1));
        return buckets;
    }
}

sealed class CoordinatesMethodDef : MethodDef {
    public override string[] Names => ["coordinates"];
    public override int MinArgs => 1;
    public override MethodParamDef[] Params => [MethodParamDef.Required(MethodParamKind.Constant)];
    protected override IExpression Create(MethodCallToken e, Datamodel dm) => new CoordinatesMethod(BuildSource(e, dm), dm, PivotArgs.Str(e, 0));
}

sealed class WordsMethodDef : MethodDef {
    // words(property[, maxWords[, minDocuments[, minWordLength[, maxPostingsEvaluated]]]])
    public override string[] Names => ["words"];
    public override int MinArgs => 1;
    public override int MaxArgs => 5;
    public override MethodParamDef[] Params => [MethodParamDef.Required(MethodParamKind.Constant), MethodParamDef.Optional(MethodParamKind.Constant), MethodParamDef.Optional(MethodParamKind.Constant), MethodParamDef.Optional(MethodParamKind.Constant), MethodParamDef.Optional(MethodParamKind.Constant)];
    protected override IExpression Create(MethodCallToken e, Datamodel dm)
        => new WordsMethod(BuildSource(e, dm), dm, PivotArgs.Str(e, 0), TerminalArgs.IntOrNull(e, 1), TerminalArgs.IntOrNull(e, 2), TerminalArgs.IntOrNull(e, 3), TerminalArgs.LongOrNull(e, 4));
}

sealed class IgnoreWordsMethodDef : MethodDef {
    public override string[] Names => ["ignorewords"];
    public override int MinArgs => 1;
    public override int MaxArgs => -1;
    protected override IExpression Create(MethodCallToken e, Datamodel dm) {
        var words = TerminalArgs.Source<WordsMethod>(e, dm, "Words()");
        var ignore = new List<string>();
        for (var i = 0; i < e.Arguments.Count; i++) ignore.Add(PivotArgs.Str(e, i));
        words.IgnoreWords(ignore);
        return words;
    }
}

sealed class ExcludeNumbersMethodDef : MethodDef {
    public override string[] Names => ["excludenumbers"];
    public override int MinArgs => 0;
    public override int MaxArgs => 0;
    protected override IExpression Create(MethodCallToken e, Datamodel dm) {
        var words = TerminalArgs.Source<WordsMethod>(e, dm, "Words()");
        words.ExcludeNumbers();
        return words;
    }
}

// ── Dispatcher ───────────────────────────────────────────────────────────────

internal class BuildMethod {

    private static readonly Dictionary<string, MethodDef> _registry = BuildRegistry(
        new SelectMethodDef(), new SelectIdMethodDef(), new WhereMethodDef(), new WhereTypesMethodDef(),
        new OrderByMethodDef(), new FacetsMethodDef(), new AddFacetsOfTypeMethodDef(), new AddFacetsOfResultMethodDef(), new OnlyNamedFacetsMethodDef(), new ExcludeFacetMethodDef(), new AddFacetMethodDef(), new AddValueFacetMethodDef(),
        new AddRangeFacetMethodDef(), new SetFacetValueMethodDef(), new SetFacetRangeValueMethodDef(),
        new SetFacetMissingValueMethodDef(), new SetFacetOptionsMethodDef(),
        new SearchMethodDef(), new PageMethodDef(), new TakeMethodDef(), new SkipMethodDef(),
        new CountMethodDef(), new SumMethodDef(), new RelationMethodDef(), new WhereInMethodDef(),
        new WhereInIdsMethodDef(), new RelatesAnyMethodDef(), new RelatesMethodDef(), new RelatesNotMethodDef(),
        new TraverseMethodDef(), new ShortestPathMethodDef(),
        new IncludeMethodDef(), new InRangeMethodDef(), new ContainsMethodDef(), new StartsWithMethodDef(),
        new MatchesSearchMethodDef(), new IsWithinMethodDef(), new DistanceToMethodDef(),
        new WhereCultureMethodDef(), new WhereCultureFallbackMethodDef(), new WhereHiddenMethodDef(), new WherePublishedInMethodDef(),
        new WhereLinksToMethodDef(false), new WhereLinksToMethodDef(true),
        new PivotMethodDef(), new GroupByMethodDef(),
        new PivotGroupMethodDef("addrow", true, null), new PivotGroupMethodDef("addrowvalues", true, false), new PivotGroupMethodDef("addrowranges", true, true), new PivotRangeMethodDef("addrowrange", true),
        new PivotGroupMethodDef("addcolumn", false, null), new PivotGroupMethodDef("addcolumnvalues", false, false), new PivotGroupMethodDef("addcolumnranges", false, true), new PivotRangeMethodDef("addcolumnrange", false),
        new PivotMeasureMethodDef("addcount", PivotFunction.Count), new PivotMeasureMethodDef("addcountdistinct", PivotFunction.CountDistinct),
        new PivotMeasureMethodDef("addsum", PivotFunction.Sum), new PivotMeasureMethodDef("addaverage", PivotFunction.Average),
        new PivotMeasureMethodDef("addmin", PivotFunction.Min), new PivotMeasureMethodDef("addmax", PivotFunction.Max), new PivotMeasureMethodDef("addmeasure", null),
        new PivotOptionsMethodDef("setrowoptions", true), new PivotOptionsMethodDef("setcolumnoptions", false),
        new PivotTotalsMethodDef(), new PivotLimitsMethodDef(), new PivotRowPagingMethodDef(),
        new BucketsMethodDef(), new AddBucketMethodDef("addbucket", null), new AddBucketMethodDef("addvaluebucket", false), new AddBucketMethodDef("addrangebucket", true), new AddBucketRangeMethodDef(),
        new SetBucketOptionsMethodDef(), new SortByMethodDef(), new CoordinatesMethodDef(), new WordsMethodDef(), new IgnoreWordsMethodDef(), new ExcludeNumbersMethodDef()
    );

    private static Dictionary<string, MethodDef> BuildRegistry(params MethodDef[] defs)
        => defs.SelectMany(d => d.Names.Select(n => (n, d))).ToDictionary(x => x.n, x => x.d, StringComparer.OrdinalIgnoreCase);

    public static IExpression BuildMethodCall(MethodCallToken e, Datamodel dm)
        => _registry.TryGetValue(e.Name, out var def)
            ? def.Build(e, dm)
            : throw new NotSupportedException($"The method \"{e}\" is not supported.");
}
