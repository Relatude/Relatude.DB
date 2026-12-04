using System.Globalization;

namespace Relatude.DB.Web.Html;

/// <summary>
/// Decodes the HTML entities that turn up in real documents.
/// <para>
/// <c>WebUtility.HtmlDecode</c> would do this, but it lives in <c>System.Net</c> and allocates a
/// string per call whether or not anything needed decoding. This returns the input unchanged when
/// there is no <c>&amp;</c> in it, which is the overwhelmingly common case for a body of text.
/// </para>
/// <para>
/// The named set is the ones that actually appear: the five that must be escaped, plus the
/// typography an editor emits. Anything unrecognised is left exactly as written rather than
/// guessed at - <c>&amp;foo;</c> in a URL should survive being read.
/// </para>
/// </summary>
public static class HtmlEntities {
    /// <summary>
    /// Escapes text so it can be dropped into a document as <em>data</em> - the five characters
    /// that would otherwise start markup or end an attribute. Returns the input unchanged when
    /// none of them are present, which is the usual case.
    /// </summary>
    public static string Encode(string? text) {
        if (string.IsNullOrEmpty(text)) return text ?? string.Empty;
        if (text.AsSpan().IndexOfAny("<>&\"'") < 0) return text;

        var builder = new ValueStringBuilder(stackalloc char[256]);
        try {
            foreach (var c in text) {
                switch (c) {
                    case '<': builder.Append("&lt;"); break;
                    case '>': builder.Append("&gt;"); break;
                    case '&': builder.Append("&amp;"); break;
                    case '"': builder.Append("&quot;"); break;
                    case '\'': builder.Append("&#39;"); break;
                    default: builder.Append(c); break;
                }
            }
            return builder.ToString();
        } finally {
            builder.Dispose();
        }
    }

    public static string Decode(string? text) {
        if (string.IsNullOrEmpty(text)) return text ?? string.Empty;
        if (!text.Contains('&')) return text;

        var builder = new ValueStringBuilder(stackalloc char[256]);
        try {
            var span = text.AsSpan();
            var index = 0;
            while (index < span.Length) {
                var amp = span[index..].IndexOf('&');
                if (amp < 0) { builder.Append(span[index..]); break; }
                builder.Append(span.Slice(index, amp));
                index += amp;

                var semicolon = span[index..].IndexOf(';');
                // An entity is short; a stray '&' in prose is not the start of one.
                if (semicolon < 2 || semicolon > 10) { builder.Append('&'); index++; continue; }

                var entity = span.Slice(index + 1, semicolon - 1);
                if (TryDecode(entity, out var decoded)) {
                    builder.Append(decoded);
                    index += semicolon + 1;
                } else {
                    builder.Append('&');
                    index++;
                }
            }
            return builder.ToString();
        } finally {
            builder.Dispose();
        }
    }

    static bool TryDecode(ReadOnlySpan<char> entity, out ReadOnlySpan<char> decoded) {
        decoded = default;
        if (entity.Length == 0) return false;

        if (entity[0] == '#') return TryDecodeNumeric(entity[1..], out decoded);

        decoded = entity switch {
            "amp" => "&",
            "lt" => "<",
            "gt" => ">",
            "quot" => "\"",
            "apos" => "'",
            "nbsp" => " ",
            "ndash" => "–",
            "mdash" => "—",
            "hellip" => "…",
            "lsquo" => "‘",
            "rsquo" => "’",
            "ldquo" => "“",
            "rdquo" => "”",
            "copy" => "©",
            "reg" => "®",
            "trade" => "™",
            "eacute" => "é",
            "aring" => "å",
            "oslash" => "ø",
            "aelig" => "æ",
            "Aring" => "Å",
            "Oslash" => "Ø",
            "AElig" => "Æ",
            _ => default,
        };
        return decoded.Length > 0;
    }

    static bool TryDecodeNumeric(ReadOnlySpan<char> digits, out ReadOnlySpan<char> decoded) {
        decoded = default;
        if (digits.Length == 0) return false;

        var hex = digits[0] is 'x' or 'X';
        var body = hex ? digits[1..] : digits;
        if (body.Length == 0) return false;

        var style = hex ? NumberStyles.HexNumber : NumberStyles.Integer;
        if (!int.TryParse(body, style, CultureInfo.InvariantCulture, out var code)) return false;
        if (code < 0 || code > 0x10FFFF) return false;
        // Surrogate halves on their own are not characters, and Rune rejects them.
        if (code is >= 0xD800 and <= 0xDFFF) return false;

        decoded = char.ConvertFromUtf32(code).AsSpan();
        return true;
    }
}
