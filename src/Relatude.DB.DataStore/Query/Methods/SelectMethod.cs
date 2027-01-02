using Relatude.DB.Query.Data;
using Relatude.DB.Query.Expressions;
namespace Relatude.DB.Query.Methods;
public class SelectMethod(IExpression input, LambdaExpression lamda) : IExpression {
    public virtual object? Evaluate(IVariables vars) => Helper.EvaluateLambdaOnCollection(vars, (ICollectionData)input.Evaluate(vars)!, lamda);
    /// <summary>A page, or another part, of what is selected: taken of the rows first, so only those are read.</summary>
    internal object EvaluatePart(IVariables vars, Func<ICollectionData, ICollectionData> part) {
        var rows = part((ICollectionData)input.Evaluate(vars)!);
        var selected = Helper.EvaluateLambdaOnCollection(vars, rows, lamda);
        return selected is ObjectCollection objects ? objects.AsMadeOf(rows) : selected;
    }
    public override string ToString() => input + ".Select(" + lamda + ")";
}
