namespace Relatude.DB.Web.Html;

/// <summary>What a token is. There is no element tree - this is a scanner, not a DOM.</summary>
public enum HtmlTokenKind {
    /// <summary>Character data between tags, and the contents of script and style.</summary>
    Text,
    /// <summary><c>&lt;div class="x"&gt;</c> or <c>&lt;br/&gt;</c>.</summary>
    StartTag,
    /// <summary><c>&lt;/div&gt;</c>.</summary>
    EndTag,
    /// <summary><c>&lt;!-- ... --&gt;</c>, including conditional comments.</summary>
    Comment,
    /// <summary><c>&lt;!DOCTYPE html&gt;</c>, and any other bogus <c>&lt;!...&gt;</c>.</summary>
    Doctype,
    /// <summary><c>&lt;![CDATA[ ... ]]&gt;</c>, which turns up in VML inside email.</summary>
    CData,
    /// <summary><c>&lt;?xml ... ?&gt;</c>, which Word-generated email puts at the top.</summary>
    ProcessingInstruction,
}

/// <summary>
/// A forward-only, allocation-free HTML scanner.
/// <para>
/// It is built for rewriting rather than for building a document: every token exposes the exact
/// source text it came from, so a caller can copy the input through unchanged and splice only the
/// parts it cares about. Nothing is normalised, nothing is inferred, and no element is implied -
/// which is precisely what email HTML needs, because an email template is hand-tuned markup that
/// must come out the way it went in.
/// </para>
/// <para>
/// It handles the things that actually break naive scanners: raw text inside <c>&lt;script&gt;</c>
/// and <c>&lt;style&gt;</c> (where a <c>&lt;</c> is not a tag), single, double and unquoted
/// attribute values, attribute names in any case, conditional comments in both their forms, CDATA,
/// and unterminated tags at end of input.
/// </para>
/// </summary>
public ref struct HtmlReader {
    readonly ReadOnlySpan<char> _html;
    int _position;
    int _tokenStart;
    int _rawTextEnd;            // while inside script/style: where the raw text stops

    public HtmlReader(ReadOnlySpan<char> html) {
        _html = html;
        _position = 0;
        _tokenStart = 0;
        _rawTextEnd = -1;
        Kind = HtmlTokenKind.Text;
        Name = default;
        IsSelfClosing = false;
        _attributesStart = -1;
        _attributesEnd = -1;
    }

    int _attributesStart;
    int _attributesEnd;

    /// <summary>The kind of the token just read.</summary>
    public HtmlTokenKind Kind { get; private set; }

    /// <summary>
    /// The tag name, without the angle brackets or the slash, exactly as it was written -
    /// so it may be any case. Empty for anything that is not a tag.
    /// </summary>
    public ReadOnlySpan<char> Name { get; private set; }

    /// <summary>True for <c>&lt;br/&gt;</c>. Note that HTML does not require it on void elements,
    /// so it says what the author wrote, not whether the element has children.</summary>
    public bool IsSelfClosing { get; private set; }

    /// <summary>The exact source text of this token, angle brackets included.</summary>
    public readonly ReadOnlySpan<char> Raw => _html[_tokenStart.._position];

    /// <summary>Where this token starts in the source. With <see cref="Raw"/>'s length, this is
    /// what lets a rewriter splice rather than rebuild.</summary>
    public readonly int Start => _tokenStart;

    /// <summary>Where this token ends in the source, exclusive.</summary>
    public readonly int End => _position;

    /// <summary>
    /// The comment's own text, without <c>&lt;!--</c> and <c>--&gt;</c>. Empty unless
    /// <see cref="Kind"/> is <see cref="HtmlTokenKind.Comment"/>.
    /// </summary>
    public readonly ReadOnlySpan<char> CommentData {
        get {
            if (Kind != HtmlTokenKind.Comment) return default;
            var raw = Raw;
            if (raw.Length < 7) return default;                 // "<!--" + "-->" with nothing between
            var inner = raw[4..];
            if (inner.EndsWith("-->")) return inner[..^3];
            if (inner.EndsWith("--!>")) return inner[..^4];      // HTML5 also closes on --!>
            return inner;                                        // unterminated at end of input
        }
    }

    /// <summary>The attributes of a start tag, in source order. Empty for every other token.</summary>
    public readonly HtmlAttributeReader Attributes =>
        _attributesStart < 0 ? new HtmlAttributeReader(default, 0) : new HtmlAttributeReader(_html[_attributesStart.._attributesEnd], _attributesStart);

    /// <summary>
    /// Reads the next token. Returns false at end of input.
    /// </summary>
    public bool Read() {
        if (_position >= _html.Length) return false;
        _tokenStart = _position;
        Name = default;
        IsSelfClosing = false;
        _attributesStart = _attributesEnd = -1;

        // Inside <script> or <style> a '<' is data, not markup, so the whole body is one text
        // token. Getting this wrong is how a scanner ends up rewriting a URL inside a script.
        if (_rawTextEnd >= 0) {
            Kind = HtmlTokenKind.Text;
            _position = _rawTextEnd;
            _rawTextEnd = -1;
            return true;
        }

        if (_html[_position] != '<') return ReadText();

        var next = _position + 1 < _html.Length ? _html[_position + 1] : '\0';
        if (next == '!') return ReadBang();
        if (next == '?') return ReadUntilGreaterThan(HtmlTokenKind.ProcessingInstruction);
        if (next == '/') return ReadEndTag();
        if (char.IsAsciiLetter(next)) return ReadStartTag();

        // A bare '<' that starts nothing - "a < b". Data, not a tag.
        return ReadText();
    }

    bool ReadText() {
        var rest = _html[(_position + (_html[_position] == '<' ? 1 : 0))..];
        var relative = rest.IndexOf('<');
        _position = relative < 0 ? _html.Length : _position + relative + (_html[_position] == '<' ? 1 : 0);
        Kind = HtmlTokenKind.Text;
        return true;
    }

    bool ReadBang() {
        var rest = _html[_position..];
        if (rest.StartsWith("<!--")) return ReadComment();
        if (rest.StartsWith("<![CDATA[", StringComparison.Ordinal)) {
            var close = rest.IndexOf("]]>", StringComparison.Ordinal);
            _position = close < 0 ? _html.Length : _position + close + 3;
            Kind = HtmlTokenKind.CData;
            return true;
        }
        return ReadUntilGreaterThan(HtmlTokenKind.Doctype);
    }

    bool ReadComment() {
        var rest = _html[(_position + 4)..];
        var consumed = FindCommentEnd(rest);
        _position = consumed < 0 ? _html.Length : _position + 4 + consumed;
        Kind = HtmlTokenKind.Comment;
        return true;
    }

    /// <summary>
    /// How much of <paramref name="rest"/> (everything after <c>&lt;!--</c>) the comment covers,
    /// delimiter included, or -1 when it is unterminated.
    /// <para>
    /// Ordinary comments end at the first <c>--&gt;</c>, as the spec says - which is also what
    /// makes the downlevel-revealed opener <c>&lt;!--[if !mso]&gt;&lt;!--&gt;</c> come out as one
    /// complete comment, so the markup after it is read as markup.
    /// </para>
    /// <para>
    /// The exception is a <em>downlevel-hidden</em> block that contains another one. HTML comments
    /// do not nest, but Outlook's conditional processing does, and
    /// <c>&lt;!--[if mso]&gt;&lt;!--[if lte mso 11]&gt; ... &lt;![endif]--&gt;&lt;![endif]--&gt;</c>
    /// is written in real templates. Stopping at the first <c>--&gt;</c> would cut such a block in
    /// half and leave a stray <c>&lt;![endif]--&gt;</c> as text, so when the first segment opens a
    /// nested block the scan continues until the <c>&lt;![endif]</c>s balance.
    /// </para>
    /// </summary>
    static int FindCommentEnd(ReadOnlySpan<char> rest) {
        var searched = 0;
        while (true) {
            var segment = rest[searched..];
            var close = segment.IndexOf("-->", StringComparison.Ordinal);
            var closeBang = segment.IndexOf("--!>", StringComparison.Ordinal);   // HTML5 closes on this too
            int end, width;
            if (closeBang >= 0 && (close < 0 || closeBang < close)) { end = searched + closeBang; width = 4; }
            else if (close >= 0) { end = searched + close; width = 3; }
            else return -1;

            var data = rest[..end];
            // One closer is owed for this comment's own opener, plus one per nested opener.
            var openers = Count(data, "<!--[if");
            if (openers == 0 || Count(data, "<![endif]") > openers) return end + width;
            searched = end + width;
            if (searched >= rest.Length) return -1;
        }
    }

    static int Count(ReadOnlySpan<char> haystack, ReadOnlySpan<char> needle) {
        var count = 0;
        var index = 0;
        while (index < haystack.Length) {
            var found = haystack[index..].IndexOf(needle, StringComparison.OrdinalIgnoreCase);
            if (found < 0) break;
            count++;
            index += found + needle.Length;
        }
        return count;
    }

    bool ReadUntilGreaterThan(HtmlTokenKind kind) {
        var relative = _html[_position..].IndexOf('>');
        _position = relative < 0 ? _html.Length : _position + relative + 1;
        Kind = kind;
        return true;
    }

    bool ReadEndTag() {
        var nameStart = _position + 2;
        var index = nameStart;
        while (index < _html.Length && IsNameChar(_html[index])) index++;
        Name = _html[nameStart..index];
        var relative = _html[index..].IndexOf('>');
        _position = relative < 0 ? _html.Length : index + relative + 1;
        Kind = HtmlTokenKind.EndTag;
        return true;
    }

    bool ReadStartTag() {
        var nameStart = _position + 1;
        var index = nameStart;
        while (index < _html.Length && IsNameChar(_html[index])) index++;
        Name = _html[nameStart..index];

        _attributesStart = index;
        // Walk to the tag's '>', stepping over quoted attribute values so that a '>' inside one
        // does not end the tag early. href="a>b" is legal and does happen.
        while (index < _html.Length) {
            var c = _html[index];
            if (c == '>') break;
            if (c == '"' || c == '\'') {
                var closing = _html[(index + 1)..].IndexOf(c);
                index = closing < 0 ? _html.Length : index + 1 + closing + 1;
                continue;
            }
            index++;
        }
        _attributesEnd = index;
        IsSelfClosing = index > _attributesStart && _html[index - 1] == '/';
        if (IsSelfClosing) _attributesEnd = index - 1;

        _position = index < _html.Length ? index + 1 : _html.Length;
        Kind = HtmlTokenKind.StartTag;

        // Everything up to the matching close tag is raw text for these, never markup.
        if (!IsSelfClosing && IsRawTextElement(Name)) {
            var closeIndex = IndexOfCloseTag(_html, Name, _position);
            _rawTextEnd = closeIndex < 0 ? _html.Length : closeIndex;
            if (_rawTextEnd <= _position) _rawTextEnd = -1;     // empty body, nothing to emit
        }
        return true;
    }

    /// <summary>
    /// Elements whose content is character data rather than markup. <c>title</c> and
    /// <c>textarea</c> are "escapable raw text" in the spec - close enough for a rewriter, since
    /// neither should have its contents treated as tags either.
    /// </summary>
    internal static bool IsRawTextElement(ReadOnlySpan<char> name)
        => name.Equals("script", StringComparison.OrdinalIgnoreCase)
        || name.Equals("style", StringComparison.OrdinalIgnoreCase)
        || name.Equals("textarea", StringComparison.OrdinalIgnoreCase)
        || name.Equals("title", StringComparison.OrdinalIgnoreCase);

    static int IndexOfCloseTag(ReadOnlySpan<char> html, ReadOnlySpan<char> name, int from) {
        var index = from;
        while (index < html.Length) {
            var relative = html[index..].IndexOf("</", StringComparison.Ordinal);
            if (relative < 0) return -1;
            var candidate = index + relative;
            var after = candidate + 2;
            if (after + name.Length <= html.Length
                && html.Slice(after, name.Length).Equals(name, StringComparison.OrdinalIgnoreCase)
                && (after + name.Length == html.Length || !IsNameChar(html[after + name.Length]))) {
                return candidate;
            }
            index = candidate + 2;
        }
        return -1;
    }

    static bool IsNameChar(char c)
        => char.IsAsciiLetterOrDigit(c) || c == '-' || c == '_' || c == ':' || c == '.';
}

/// <summary>One attribute, as it appeared in the source.</summary>
public readonly ref struct HtmlAttribute {
    public HtmlAttribute(ReadOnlySpan<char> name, ReadOnlySpan<char> value, int valueStart, int valueLength,
                         bool hasValue, char quote = '\0') {
        Name = name;
        Value = value;
        ValueStart = valueStart;
        ValueLength = valueLength;
        HasValue = hasValue;
        Quote = quote;
    }

    /// <summary>
    /// The quote the value was written with: <c>"</c>, <c>'</c>, or <c>\0</c> when it was
    /// unquoted. A rewriter needs this to know what would terminate the value early.
    /// </summary>
    public char Quote { get; }

    /// <summary>The name exactly as written, so it may be any case. Compare with
    /// <see cref="StringComparison.OrdinalIgnoreCase"/> - HTML attribute names are case-insensitive.</summary>
    public ReadOnlySpan<char> Name { get; }

    /// <summary>The value with any surrounding quotes removed, and still entity-encoded.</summary>
    public ReadOnlySpan<char> Value { get; }

    /// <summary>Where the value starts in the original document, inside the quotes.</summary>
    public int ValueStart { get; }

    /// <summary>How long the value is in the original document, inside the quotes.</summary>
    public int ValueLength { get; }

    /// <summary>False for a valueless attribute such as <c>disabled</c>.</summary>
    public bool HasValue { get; }
}

/// <summary>Walks the attributes of one start tag. Allocation-free.</summary>
public ref struct HtmlAttributeReader {
    readonly ReadOnlySpan<char> _span;
    readonly int _offset;
    int _position;

    internal HtmlAttributeReader(ReadOnlySpan<char> span, int offset) {
        _span = span;
        _offset = offset;
        _position = 0;
        Current = default;
    }

    public HtmlAttribute Current { get; private set; }

    public readonly HtmlAttributeReader GetEnumerator() => this;

    public bool MoveNext() {
        ReadOnlySpan<char> name;
        // A loop, not recursion. Skipping a stray character by calling MoveNext again meant one
        // stack frame per stray character, so a tag like <a //////...> overflowed the stack - and
        // a StackOverflowException cannot be caught, so that was a document that killed the
        // process rather than an exception a caller could handle.
        while (true) {
            while (_position < _span.Length && IsWhiteSpace(_span[_position])) _position++;
            if (_position >= _span.Length) return false;

            var nameStart = _position;
            while (_position < _span.Length && !IsWhiteSpace(_span[_position]) && _span[_position] != '=' && _span[_position] != '/') _position++;
            if (_position == nameStart) { _position++; continue; }        // stray '/' or '=' - skip it
            name = _span[nameStart.._position];
            break;
        }

        var save = _position;
        while (_position < _span.Length && IsWhiteSpace(_span[_position])) _position++;
        if (_position >= _span.Length || _span[_position] != '=') {
            _position = save;                                             // valueless attribute
            Current = new HtmlAttribute(name, default, 0, 0, hasValue: false);
            return true;
        }

        _position++;                                                      // past '='
        while (_position < _span.Length && IsWhiteSpace(_span[_position])) _position++;
        if (_position >= _span.Length) {
            Current = new HtmlAttribute(name, default, 0, 0, hasValue: false);
            return true;
        }

        var quote = _span[_position];
        var quoted = quote is '"' or '\'';
        int valueStart, valueEnd;
        if (quoted) {
            valueStart = _position + 1;
            var closing = _span[valueStart..].IndexOf(quote);
            valueEnd = closing < 0 ? _span.Length : valueStart + closing;
            _position = closing < 0 ? _span.Length : valueEnd + 1;
        } else {
            valueStart = _position;
            while (_position < _span.Length && !IsWhiteSpace(_span[_position])) _position++;
            valueEnd = _position;
        }

        Current = new HtmlAttribute(name, _span[valueStart..valueEnd], _offset + valueStart, valueEnd - valueStart,
                                    hasValue: true, quote: quoted ? quote : '\0');
        return true;
    }

    static bool IsWhiteSpace(char c) => c is ' ' or '\t' or '\r' or '\n' or '\f';
}
