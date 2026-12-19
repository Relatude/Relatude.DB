using Relatude.DB.Common;
using Relatude.DB.Query.Data;
using Relatude.DB.Query.Expressions;

namespace Relatude.DB.Query.Methods;

/// <summary>
/// The nodes with a published version, in any language, that links to a node (a reference, or a stored link to it, to
/// an inner node of it or to a file of it) or to a URL. Read from the link index
/// (IStoreNodeDataCollection.WhereLinksTo): no node is read.
/// </summary>
public class WhereLinksToMethod(IExpression input, Guid? nodeId, string? url) : IExpression {
    public object Evaluate(IVariables vars) {
        if (input.Evaluate(vars) is not IStoreNodeDataCollection nodes) throw new Exception("WhereLinksTo follows a query of nodes. ");
        return nodes.WhereLinksTo(nodeId, url);
    }
    public override string ToString() => nodeId is { } id ? input + ".WhereLinksTo(" + id.ToStringLiteral() + ")" : input + ".WhereLinksToUrl(" + (url ?? "").ToStringLiteral() + ")";
}
