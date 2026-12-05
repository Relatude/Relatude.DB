using System.Text;
namespace Relatude.DB.Query.Parsing.Tokens;
public class PreFixToken : TokenBase {
    public PreFixToken(string prefix, TokenBase value, string code, int pos1)
        : base(code, pos1, pos1) {
        Value = value;
        Prefix = prefix;
    }
    public static bool IsOperatorChar(char c) {
        return c == '!' || c == '-';
    }
    public TokenBase Value { get; }
    public string Prefix { get; } // + - * /
    public bool HasEvaluatedOperatorOrder;
    static public PreFixToken Parse(string code, int pos, out int newPos, IEnumerable<Parameter> parameters) {
        var startPosOp = pos;
        while (pos < code.Length && IsOperatorChar(code[pos])) pos++;
        // an operator that is no prefix, as the + of "> +5": parsing on from the same place would never end
        if (pos == startPosOp) throw new SyntaxException("An operator cannot stand here. ", code, pos);
        var prefix = code[startPosOp..pos];
        pos = SkipWhiteSpace(code, pos);
        var nextUnit = ParseToken(code, pos, out newPos, null, parameters);
        if (nextUnit == null) throw new SyntaxException("No value after prefix operator. ", code, pos);
        var opEx = new PreFixToken(prefix, nextUnit, code, pos);
        opEx.Pos2 = newPos;
        return opEx;
    }
    public override string ToString() {
        var sb = new StringBuilder();
        sb.Append(Prefix);
        sb.Append(Value);
        return sb.ToString();
    }
    public override TokenTypes TokenType => TokenTypes.PreFixOperatorExpression;
}
