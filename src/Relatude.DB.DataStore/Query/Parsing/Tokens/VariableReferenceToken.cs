namespace Relatude.DB.Query.Parsing.Tokens;
public class VariableReferenceToken : TokenBase {
    public VariableReferenceToken(string name, string code, int pos1, int pos2) : base(code, pos1, pos2) {
        Name = name;
    }
    public string Name { get; }
    static public TokenBase Parse(string code, int pos, out int newPos, IEnumerable<Parameter> parameters) {
        var startPos = SkipWhiteSpace(code, pos);
        pos = SkipUntilAfterReferenceIncludingGenerics(code, pos);
        newPos = pos;
        pos = SkipWhiteSpace(code, pos);
        var name = code.AsSpan(startPos, pos - startPos).Trim();
        if (pos < code.Length) {
            var nextChar = code[pos];
            if (nextChar == '(') {
                // last part of name is method, so remove method name
                var lastDot = name.LastIndexOf('.');
                if (lastDot == -1) throw new SyntaxException("No object reference is found for method call. ", code, pos);
                name = name[..lastDot];
                newPos = startPos + name.Length + 1; // subtract length of method and moving past last dot
            }
        }
        if (parameters != null) {
            // check if this is a parameter
            if (parameters is IList<Parameter> list) {
                for (var i = 0; i < list.Count; i++) {
                    if (name.SequenceEqual(list[i].Name)) return new ValueConstantToken(list[i].Value, ParsedTypes.FromParameter, code, startPos, newPos);
                }
            } else {
                foreach (var p in parameters) {
                    if (name.SequenceEqual(p.Name)) return new ValueConstantToken(p.Value, ParsedTypes.FromParameter, code, startPos, newPos);
                }
            }
        }
        return new VariableReferenceToken(name.ToString(), code, startPos, newPos);
    }
    public override TokenTypes TokenType => TokenTypes.Variable;
    public string MemberName => Name.Split('.').Last();
    public override string ToString() {
        return base.ToString() + Name;
    }
}
