using System.Buffers;
using System.Globalization;

namespace Relatude.DB.Web.Html;

/// <summary>
/// Where a handler writes a replacement attribute value.
/// <para>
/// It exists so a value assembled from pieces - a base URL, a path, a key, a token - does not have
/// to be concatenated into a string that is then copied into the output and discarded. Appending
/// the pieces is the whole saving.
/// </para>
/// <para>
/// The pieces land in a small stack buffer belonging to the rewriter, which copies them into the
/// document once the handler says it wants the change. An attribute value is tens of characters,
/// so that copy is far cheaper than the string it replaces; a value longer than the buffer moves
/// to the array pool rather than growing the stack.
/// </para>
/// <para>
/// Being a <c>ref struct</c> is what makes the borrowed buffer safe: it cannot be stored in a
/// field, captured by a lambda, boxed or held across an <c>await</c>, so it can never outlive the
/// write it was handed to.
/// </para>
/// </summary>
public ref struct HtmlValueWriter {
    Span<char> _buffer;
    char[]? _rented;
    int _length;
    char _quote;

    internal HtmlValueWriter(Span<char> initialBuffer) {
        _buffer = initialBuffer;
        _rented = null;
        _length = 0;
        _quote = '"';
    }

    /// <summary>
    /// Tells the writer how the value it is replacing was quoted, so it knows what would end it.
    /// </summary>
    internal void Begin(char quote) {
        _length = 0;
        _quote = quote;
    }

    /// <summary>What has been written so far.</summary>
    internal readonly ReadOnlySpan<char> Written => _buffer[.._length];

    /// <summary>Returns the pooled buffer, if the value outgrew the stack one.</summary>
    internal void Release() {
        var rented = _rented;
        _rented = null;
        if (rented != null) ArrayPool<char>.Shared.Return(rented);
    }

    /// <summary>
    /// Appends text to the value, escaping anything that would end the attribute early.
    /// <para>
    /// This is not optional and not the handler's job. A handler that builds a value out of
    /// anything a user supplied - a search term, a product name, a redirect target - would
    /// otherwise be able to write <c>" onmouseover="alert(1)</c> and break out of the attribute
    /// into a new one. The writer knows how the value was quoted and the handler does not, so the
    /// escaping belongs here, where it cannot be forgotten.
    /// </para>
    /// </summary>
    public void Append(scoped ReadOnlySpan<char> value) {
        // Bulk-copy up to each character that needs escaping. Almost no value contains one, so the
        // usual path is a single CopyTo rather than a per-character loop.
        while (!value.IsEmpty) {
            var safe = 0;
            while (safe < value.Length && !NeedsEscape(value[safe])) safe++;
            if (safe > 0) {
                AppendRaw(value[..safe]);
                value = value[safe..];
                if (value.IsEmpty) break;
            }
            AppendRaw(Escape(value[0]));
            value = value[1..];
        }
    }

    /// <summary>Appends one character, escaped if it would end the attribute. See <see cref="Append(ReadOnlySpan{char})"/>.</summary>
    public void Append(char value) {
        if (NeedsEscape(value)) {
            AppendRaw(Escape(value));
            return;
        }
        if (_length == _buffer.Length) Grow(1);
        _buffer[_length++] = value;
    }

    /// <summary>
    /// True for a character that would terminate the value in its quoting context. An unquoted
    /// value ends at whitespace, so it has far more of them - which is why an unquoted attribute
    /// is the dangerous one to rewrite.
    /// </summary>
    readonly bool NeedsEscape(char c) => _quote switch {
        '"' => c == '"',
        '\'' => c == '\'',
        // Unquoted: whitespace ends the value, and '>' ends the tag. The rest are escaped because
        // browsers have historically disagreed about what else terminates an unquoted value.
        _ => c is '"' or '\'' or '>' or '<' or '`' or '=' || char.IsWhiteSpace(c),
    };

    static string Escape(char c) => c switch {
        '"' => "&quot;",
        '\'' => "&#39;",
        '>' => "&gt;",
        '<' => "&lt;",
        '`' => "&#96;",
        '=' => "&#61;",
        ' ' => "&#32;",
        '\t' => "&#9;",
        '\n' => "&#10;",
        '\r' => "&#13;",
        '\f' => "&#12;",
        _ => "&#" + ((int)c).ToString(System.Globalization.CultureInfo.InvariantCulture) + ";",
    };

    void AppendRaw(scoped ReadOnlySpan<char> value) {
        if (value.Length > _buffer.Length - _length) Grow(value.Length);
        value.CopyTo(_buffer[_length..]);
        _length += value.Length;
    }

    /// <summary>Appends an integer without allocating - a link key or an ordinal usually is one.
    /// Digits never need escaping, so this writes them straight in.</summary>
    public void Append(int value) {
        if (!value.TryFormat(_buffer[_length..], out var written, provider: CultureInfo.InvariantCulture)) {
            Grow(11);
            value.TryFormat(_buffer[_length..], out written, provider: CultureInfo.InvariantCulture);
        }
        _length += written;
    }

    /// <summary>
    /// Appends a Guid in the given format without allocating. Delivery ids end up in tracking URLs,
    /// and formatting one the ordinary way costs a string per link.
    /// </summary>
    public void Append(Guid value, ReadOnlySpan<char> format = default) {
        if (!value.TryFormat(_buffer[_length..], out var written, format)) {
            Grow(68);       // longest Guid format, braces and hyphens included
            value.TryFormat(_buffer[_length..], out written, format);
        }
        _length += written;
    }

    void Grow(int additional) {
        var wanted = Math.Max(_length + additional, _buffer.Length * 2);
        var next = ArrayPool<char>.Shared.Rent(wanted);
        _buffer[.._length].CopyTo(next);
        var previous = _rented;
        _buffer = _rented = next;
        if (previous != null) ArrayPool<char>.Shared.Return(previous);
    }
}
