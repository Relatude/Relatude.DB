using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.Net.Http.Headers;
using Relatude.DB.Web.Html;

namespace Relatude.DB.Web;

/// <summary>Puts markup into an HTML page just before its last &lt;/body&gt;, as the HTML reader (HtmlReader) sees the page.</summary>
public static class HtmlInjector {
    /// <summary>
    /// The page with <paramref name="markup"/> before its last &lt;/body&gt;, or null when it has none.
    /// A &lt;/body&gt; in a script, a style or a comment is not one: the parser (<see cref="HtmlRewriter"/>)
    /// only offers real end tags.
    /// </summary>
    public static string? InsertBeforeLastBodyEnd(string html, string markup) {
        var count = new BodyEnds(-1, null);
        HtmlRewriter.Rewrite(html, count);
        if (count.Seen == 0) return null;
        return HtmlRewriter.Rewrite(html, new BodyEnds(count.Seen, markup));
    }

    // counts the end tags of body, and inserts before the one asked for; a class, so the count is read back
    sealed class BodyEnds(int insertAt, string? markup) : IHtmlRewriteHandler {
        public int Seen;
        public string? RewriteAttribute(ReadOnlySpan<char> tagName, ReadOnlySpan<char> attributeName, ReadOnlySpan<char> value) => null;
        public string? InsertBefore(ReadOnlySpan<char> tagName, bool isEndTag) {
            if (!isEndTag || !tagName.Equals("body", StringComparison.OrdinalIgnoreCase)) return null;
            Seen++;
            return Seen == insertAt ? markup : null;
        }
    }
}

/// <summary>
/// The response body while a page may get markup added before its last &lt;/body&gt;: the analytics bot check, the
/// preview's finder script. It decides at the first write, when the status and the headers are known: a 200 that is
/// HTML in UTF-8 and not compressed is held whole, up to <see cref="MaxBuffered"/>, and written out by
/// <see cref="CompleteAsync"/> with the markup before its last &lt;/body&gt; and a Content-Length to match. Anything
/// else - an image, JSON, a redirect, a compressed or a very large page - goes straight through untouched. The markup
/// is asked for when the page is written, so it can say what the request found out (the page's node); null adds none.
/// <paramref name="onHold"/> is told once a page is held, while its headers can still change. With
/// <paramref name="everyPage"/> a page of any status that shows one (a 404, an error) is held too, and one with no
/// &lt;/body&gt; gets the markup at its end, which HTML allows. <paramref name="rewrite"/> changes a page the markup
/// went into, after the markup was asked for (the request timer's links).
/// </summary>
public sealed class HtmlInjectionStream(Stream inner, HttpResponse response, Func<string?> markup, Action<HttpResponse>? onHold = null, bool everyPage = false,
    Func<string, string>? rewrite = null) : Stream {
    public HtmlInjectionStream(Stream inner, HttpResponse response, string markup) : this(inner, response, () => markup) { }

    /// <summary>The largest page held to add the markup to; a larger one goes through without it.</summary>
    public const int MaxBuffered = 16 * 1024 * 1024;

    MemoryStream? _held;
    bool _decided;

    /// <summary>Whether the markup went into the page, once it is written.</summary>
    public bool Injected { get; private set; }

    void decide() {
        if (_decided) return;
        _decided = true;
        // flushed before its first write, the response has gone with its headers: too late to change them
        if (response.HasStarted || !IsUncompressedUtf8Html(response, everyPage)) return;
        _held = new MemoryStream();
        response.Headers.ContentLength = null; // the page grows: set again when it is written
        onHold?.Invoke(response);
    }

    /// <summary>
    /// A 200 (or, with <paramref name="anyStatus"/>, any status that shows a page: a success with a body, a client's
    /// or the server's error) with an HTML body in UTF-8 (or with no charset said) that nothing has compressed.
    /// </summary>
    internal static bool IsUncompressedUtf8Html(HttpResponse response, bool anyStatus = false) {
        if (anyStatus ? !showsPage(response.StatusCode) : response.StatusCode != StatusCodes.Status200OK) return false;
        if (response.Headers.ContainsKey(HeaderNames.ContentEncoding)) return false;
        if (!MediaTypeHeaderValue.TryParse(response.ContentType, out var type)) return false;
        if (!type.MediaType.Equals("text/html", StringComparison.OrdinalIgnoreCase)) return false;
        return !type.Charset.HasValue || type.Charset.Equals("utf-8", StringComparison.OrdinalIgnoreCase) || type.Charset.Equals("utf8", StringComparison.OrdinalIgnoreCase);
    }

    // a redirect's body, and 204, 205 and 304, which have none, are never shown
    static bool showsPage(int status) => status is >= 200 and < 300 and not (204 or 205) || status is >= 400 and < 600;

    // a page past the limit is given up on: what was held goes out, and the rest after it
    async ValueTask giveUpIfTooLargeAsync(int adding, CancellationToken cancellationToken) {
        if (_held == null || _held.Length + adding <= MaxBuffered) return;
        var held = _held;
        _held = null;
        await inner.WriteAsync(held.GetBuffer().AsMemory(0, (int)held.Length), cancellationToken);
    }

    void giveUpIfTooLarge(int adding) {
        if (_held == null || _held.Length + adding <= MaxBuffered) return;
        var held = _held;
        _held = null;
        inner.Write(held.GetBuffer(), 0, (int)held.Length);
    }

    public override void Write(byte[] buffer, int offset, int count) => Write(buffer.AsSpan(offset, count));

    public override void Write(ReadOnlySpan<byte> buffer) {
        decide();
        giveUpIfTooLarge(buffer.Length);
        if (_held != null) _held.Write(buffer);
        else inner.Write(buffer);
    }

    public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
        WriteAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

    public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default) {
        decide();
        await giveUpIfTooLargeAsync(buffer.Length, cancellationToken);
        if (_held != null) _held.Write(buffer.Span);
        else await inner.WriteAsync(buffer, cancellationToken);
    }

    // A held page is not flushed: the headers would go before the length is known. A flush before the
    // first write decides as a write would - starting the response, as StartAsync does, flushes first -
    // since the status and the headers are what they will be by then.
    public override void Flush() {
        decide();
        if (_held == null) inner.Flush();
    }

    public override Task FlushAsync(CancellationToken cancellationToken) {
        decide();
        return _held == null ? inner.FlushAsync(cancellationToken) : Task.CompletedTask;
    }

    /// <summary>Writes out a held page, with the markup when there is any, it has a &lt;/body&gt; and is valid UTF-8, as it was otherwise.</summary>
    public async Task CompleteAsync(CancellationToken cancellationToken) {
        if (_held == null) return;
        var held = _held;
        _held = null;
        var bytes = held.GetBuffer().AsMemory(0, (int)held.Length);
        if (markup() is { Length: > 0 } added && System.Text.Unicode.Utf8.IsValid(bytes.Span)) {
            var html = Encoding.UTF8.GetString(bytes.Span);
            if ((HtmlInjector.InsertBeforeLastBodyEnd(html, added) ?? (everyPage ? html + added : null)) is { } page) {
                if (rewrite != null) page = rewrite(page);
                bytes = Encoding.UTF8.GetBytes(page);
                Injected = true;
            }
        }
        if (!response.HasStarted) response.ContentLength = bytes.Length;
        await inner.WriteAsync(bytes, cancellationToken);
    }

    public override bool CanRead => false;
    public override bool CanSeek => false;
    public override bool CanWrite => true;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
}
