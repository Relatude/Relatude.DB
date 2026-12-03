namespace Relatude.DB.Web.Html;

/// <summary>
/// What a caller wants changed. Implement it as a <c>struct</c> and the generic call in
/// <see cref="HtmlRewriter"/> resolves every member statically - no virtual dispatch, no delegate
/// allocation, and nothing captured.
/// </summary>
public interface IHtmlRewriteHandler {
    /// <summary>
    /// The replacement for one attribute's value, or null to leave it exactly as it is.
    /// <para>
    /// Returning null is the fast path and costs nothing: the original bytes are copied through.
    /// </para>
    /// </summary>
    /// <param name="tagName">Tag name as authored, so compare case-insensitively.</param>
    /// <param name="attributeName">Attribute name as authored, likewise.</param>
    /// <param name="value">The current value, without quotes and still entity-encoded.</param>
    string? RewriteAttribute(ReadOnlySpan<char> tagName, ReadOnlySpan<char> attributeName, ReadOnlySpan<char> value);

    /// <summary>
    /// The same decision, but writing the replacement straight into the output instead of
    /// returning a string. Return false to leave the value alone; write nothing in that case.
    /// <para>
    /// Override this instead of <see cref="RewriteAttribute"/> when a replacement is assembled
    /// from pieces - a base URL, a key, a token - and would otherwise be concatenated into a
    /// string only to be copied and thrown away. The default implementation simply adapts
    /// <see cref="RewriteAttribute"/>, so a handler that does not care can ignore it.
    /// </para>
    /// </summary>
    bool TryWriteAttribute(ReadOnlySpan<char> tagName, ReadOnlySpan<char> attributeName,
                           ReadOnlySpan<char> value, ref HtmlValueWriter writer) {
        var replacement = RewriteAttribute(tagName, attributeName, value);
        if (replacement == null) return false;
        writer.Append(replacement);
        return true;
    }

    /// <summary>
    /// Markup to insert immediately before a tag, or null for nothing. Called for start and end
    /// tags; <paramref name="isEndTag"/> tells them apart, so inserting before <c>&lt;/body&gt;</c>
    /// is a name and a flag rather than a search through the string.
    /// </summary>
    string? InsertBefore(ReadOnlySpan<char> tagName, bool isEndTag);

    /// <summary>
    /// Character data, as it appears between tags and still entity-encoded. Does nothing unless a
    /// handler overrides it, which most do not - it is here for the callers that need to read the
    /// text as well as rewrite the markup, such as collecting the visible text of a link.
    /// <para>
    /// Not called for the body of <c>&lt;script&gt;</c> or <c>&lt;style&gt;</c>: that is code, not
    /// text, and a caller reading it as prose is almost certainly a bug.
    /// </para>
    /// </summary>
    void OnText(ReadOnlySpan<char> text) { }

    /// <summary>
    /// Replacement for a run of character data, or null to leave it as it is.
    /// <para>
    /// **This is markup, not data, and it is written exactly as given.** That is deliberate - it is
    /// how a token like an unsubscribe placeholder expands into a real link - but it means a
    /// handler substituting anything a user supplied has to escape it first
    /// (<see cref="HtmlEntities.Encode"/>). Contrast <see cref="TryWriteAttribute"/>, where the
    /// writer escapes for you because it knows the quoting and you do not.
    /// </para>
    /// <para>
    /// Like <see cref="OnText"/>, not called inside <c>&lt;script&gt;</c> or <c>&lt;style&gt;</c>:
    /// there is no safe escaping for arbitrary script context, so the parser does not offer the
    /// chance to get it wrong.
    /// </para>
    /// </summary>
    string? RewriteText(ReadOnlySpan<char> text) => null;
}

/// <summary>
/// Rewrites HTML by copying it through and splicing in only what changed.
/// <para>
/// This is deliberately not a DOM. A document that goes in comes out byte for byte apart from the
/// replacements, which matters for email: templates are hand-tuned markup full of conditional
/// wrappers, odd casing and VML that a re-serializing parser would quietly normalise.
/// </para>
/// <para>
/// Both Outlook conditional forms work, and they work for opposite reasons:
/// </para>
/// <list type="bullet">
/// <item><description>
/// <c>&lt;!--[if mso]&gt; ... &lt;![endif]--&gt;</c> puts real markup <em>inside</em> a comment.
/// Set <see cref="HtmlRewriteOptions.RewriteInsideConditionalComments"/> and the content is parsed
/// and rewritten in place, with the wrapper left alone. Outlook renders that content, so skipping
/// it - which a spec-compliant parser must do - silently leaves those links untracked.
/// </description></item>
/// <item><description>
/// <c>&lt;!--[if !mso]&gt;&lt;!--&gt; ... &lt;!--&lt;![endif]--&gt;</c> opens a comment and closes
/// it again immediately, so the content is ordinary markup between two complete comments. It needs
/// no special case at all - only a comment scanner that stops at the first <c>--&gt;</c>.
/// </description></item>
/// </list>
/// </summary>
public static class HtmlRewriter {
    /// <summary>Stack buffer for small documents; anything larger moves to the array pool.</summary>
    const int StackBufferChars = 512;

    /// <summary>Scratch for one rewritten attribute value. A URL is comfortably under this; a
    /// longer one moves to the array pool rather than growing the stack.</summary>
    const int ValueScratchChars = 256;

    public static string Rewrite<THandler>(string? html, THandler handler, HtmlRewriteOptions? options = null)
        where THandler : IHtmlRewriteHandler {
        if (string.IsNullOrEmpty(html)) return html ?? string.Empty;
        var builder = new ValueStringBuilder(stackalloc char[StackBufferChars]);
        try {
            RewriteInto(ref builder, html.AsSpan(), handler, options ?? HtmlRewriteOptions.Default, 0);
            return builder.ToString();
        } finally {
            builder.Dispose();
        }
    }

    static void RewriteInto<THandler>(ref ValueStringBuilder output, ReadOnlySpan<char> html,
                                      THandler handler, HtmlRewriteOptions options, int depth)
        where THandler : IHtmlRewriteHandler {

        var reader = new HtmlReader(html);
        var rawTextDepth = 0;
        while (reader.Read()) {
            switch (reader.Kind) {
                case HtmlTokenKind.StartTag:
                case HtmlTokenKind.EndTag:
                    var isEnd = reader.Kind == HtmlTokenKind.EndTag;
                    if (HtmlReader.IsRawTextElement(reader.Name)) {
                        if (isEnd) { if (rawTextDepth > 0) rawTextDepth--; } else if (!reader.IsSelfClosing) rawTextDepth++;
                    }
                    var insert = handler.InsertBefore(reader.Name, isEnd);
                    if (insert != null) output.Append(insert);
                    if (isEnd) output.Append(reader.Raw);
                    else WriteStartTag(ref output, ref reader, handler);
                    break;

                case HtmlTokenKind.Comment when options.RewriteInsideConditionalComments && depth < options.MaxConditionalDepth:
                    WriteComment(ref output, ref reader, handler, options, depth);
                    break;

                case HtmlTokenKind.Text:
                    if (rawTextDepth > 0) {
                        output.Append(reader.Raw);      // script or style: code, left alone
                        break;
                    }
                    handler.OnText(reader.Raw);
                    // Null is the fast path: the original span is copied, nothing is allocated.
                    var replacement = handler.RewriteText(reader.Raw);
                    if (replacement != null) output.Append(replacement);
                    else output.Append(reader.Raw);
                    break;

                default:
                    output.Append(reader.Raw);
                    break;
            }
        }
    }

    static void WriteStartTag<THandler>(ref ValueStringBuilder output, ref HtmlReader reader, THandler handler)
        where THandler : IHtmlRewriteHandler {

        var raw = reader.Raw;
        var tagStart = reader.Start;
        var copiedTo = 0;                       // how much of raw has been written, relative to the tag

        // One scratch buffer for the whole tag, reset between attributes. Allocating it per
        // attribute would grow the stack for every attribute of every tag in the document.
        Span<char> scratch = stackalloc char[ValueScratchChars];
        var writer = new HtmlValueWriter(scratch);
        try {
            foreach (var attribute in reader.Attributes) {
                if (!attribute.HasValue) continue;
                writer.Begin(attribute.Quote);
                if (!handler.TryWriteAttribute(reader.Name, attribute.Name, attribute.Value, ref writer)) continue;

                var valueOffset = attribute.ValueStart - tagStart;
                output.Append(raw[copiedTo..valueOffset]);
                output.Append(writer.Written);
                copiedTo = valueOffset + attribute.ValueLength;
            }
        } finally {
            writer.Release();
        }
        output.Append(raw[copiedTo..]);
    }

    /// <summary>
    /// Copies a comment through, except that the body of a conditional comment is itself rewritten.
    /// The <c>[if ...]&gt;</c> opener and the <c>&lt;![endif]</c> closer are copied untouched -
    /// mangling either changes which mail client sees the content.
    /// </summary>
    static void WriteComment<THandler>(ref ValueStringBuilder output, ref HtmlReader reader,
                                       THandler handler, HtmlRewriteOptions options, int depth)
        where THandler : IHtmlRewriteHandler {

        var raw = reader.Raw;
        var data = reader.CommentData;
        if (!TrySplitConditional(data, out var contentStart, out var contentLength)) {
            output.Append(raw);
            return;
        }

        // CommentData starts 4 characters into raw, past "<!--".
        var absoluteStart = 4 + contentStart;
        output.Append(raw[..absoluteStart]);
        RewriteInto(ref output, data.Slice(contentStart, contentLength), handler, options, depth + 1);
        output.Append(raw[(absoluteStart + contentLength)..]);
    }

    /// <summary>
    /// Finds the markup inside a downlevel-hidden conditional comment - the part between
    /// <c>[if ...]&gt;</c> and <c>&lt;![endif]</c>. Returns false for an ordinary comment, whose
    /// contents must be left exactly alone: a commented-out link is not a link, and rewriting it
    /// would resurrect dead markup.
    /// </summary>
    internal static bool TrySplitConditional(ReadOnlySpan<char> data, out int contentStart, out int contentLength) {
        contentStart = contentLength = 0;
        var lead = 0;
        while (lead < data.Length && char.IsWhiteSpace(data[lead])) lead++;
        if (!data[lead..].StartsWith("[if", StringComparison.OrdinalIgnoreCase)) return false;

        var openerEnd = data.IndexOf('>');
        if (openerEnd < 1 || data[openerEnd - 1] != ']') return false;

        var endif = data.LastIndexOf("<![endif]", StringComparison.OrdinalIgnoreCase);
        if (endif <= openerEnd) return false;

        contentStart = openerEnd + 1;
        contentLength = endif - contentStart;
        return contentLength > 0;
    }

    /// <summary>
    /// The visible text of a document, with tags removed, entities decoded and runs of whitespace
    /// collapsed. Script and style bodies are dropped rather than included, which is what makes
    /// this usable for a plain-text alternative or a search index.
    /// </summary>
    public static string ToText(string? html) {
        if (string.IsNullOrEmpty(html)) return string.Empty;
        var builder = new ValueStringBuilder(stackalloc char[StackBufferChars]);
        try {
            var reader = new HtmlReader(html.AsSpan());
            var skipDepth = 0;
            var pendingSpace = false;
            while (reader.Read()) {
                switch (reader.Kind) {
                    case HtmlTokenKind.StartTag:
                        if (HtmlReader.IsRawTextElement(reader.Name) && !reader.IsSelfClosing) skipDepth++;
                        pendingSpace = true;
                        break;
                    case HtmlTokenKind.EndTag:
                        if (HtmlReader.IsRawTextElement(reader.Name) && skipDepth > 0) skipDepth--;
                        pendingSpace = true;
                        break;
                    case HtmlTokenKind.Text:
                        if (skipDepth > 0) break;
                        AppendCollapsed(ref builder, reader.Raw, ref pendingSpace);
                        break;
                }
            }
            return HtmlEntities.Decode(builder.ToString().Trim());
        } finally {
            builder.Dispose();
        }
    }

    static void AppendCollapsed(ref ValueStringBuilder output, ReadOnlySpan<char> text, ref bool pendingSpace) {
        foreach (var c in text) {
            if (char.IsWhiteSpace(c)) { pendingSpace = true; continue; }
            if (pendingSpace && output.Length > 0) output.Append(' ');
            pendingSpace = false;
            output.Append(c);
        }
    }
}

/// <summary>Knobs for <see cref="HtmlRewriter"/>.</summary>
public class HtmlRewriteOptions {
    public static readonly HtmlRewriteOptions Default = new();

    /// <summary>
    /// Parse and rewrite the markup inside <c>&lt;!--[if ...]&gt; ... &lt;![endif]--&gt;</c>.
    /// On by default, because for email it is nearly always what you want: Outlook renders that
    /// content, so leaving it alone means leaving its links untracked and still relative.
    /// Turn it off to treat every comment as opaque.
    /// </summary>
    public bool RewriteInsideConditionalComments { get; init; } = true;

    /// <summary>How far nested conditional comments are followed, as a guard against pathological
    /// input.</summary>
    public int MaxConditionalDepth { get; init; } = 4;
}
