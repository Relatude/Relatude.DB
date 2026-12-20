using System.Text;
using Microsoft.AspNetCore.Http.Features;
using Relatude.DB.NodeServer;
using Relatude.DB.Web.Rendering;

namespace Relatude.DB.Web;

/// <summary>
/// The part of <see cref="SiteMeta"/> that is around every request, put first in the pipeline by AddRelatudeWeb(): the
/// <c>X-Robots-Tag</c> of a site that is not indexed, and, for a page the content resolver rendered, the head tags it
/// lacks (<see cref="PageHead"/>) and the site's own HTML, added as the page is written (<see cref="MetaHeadStream"/>).
/// With Meta off in code it is not in the pipeline at all.
/// </summary>
public sealed class SiteMetaMiddleware(RequestDelegate next, SiteMetaOptions options) {
    public async Task InvokeAsync(HttpContext http) {
        var relatude = http.RequestServices.GetService<IRelatudeDB>();
        if (!options.Enabled || relatude is not { IsOpen: true }) {
            await next(http);
            return;
        }
        var readable = HttpMethods.IsGet(http.Request.Method) || HttpMethods.IsHead(http.Request.Method);
        if (readable && options.MarkdownPages && http.Request.Headers.Accept.Count > 0 && SiteMarkdown.AnswerAccept(http) is { } markdown) {
            await markdown.ExecuteAsync(http);
            return;
        }
        http.Response.OnStarting(() => {
            if (SiteIndexing.Of(http) is not { On: true } verdict || SiteMeta.Of(relatude.AdminDB) is not { } meta) return Task.CompletedTask;
            if (!verdict.Indexed && meta.IsOn(verdict.Settings, SiteMetaPart.RobotsHeader)) http.Response.Headers["X-Robots-Tag"] = "noindex, nofollow";
            // a page's own address answers Markdown to a request that asks for it
            if (meta.IsOn(verdict.Settings, SiteMetaPart.MarkdownPages) && http.RequestServices.GetService<ContentResolver>()?.RenderAsked(http) != null) http.Response.Headers.Append("Vary", "Accept");
            return Task.CompletedTask;
        });
        if (!HttpMethods.IsGet(http.Request.Method) || !(options.HeadTags || options.CustomHtml) || http.Features.Get<IHttpResponseBodyFeature>() is not { } original) {
            await next(http);
            return;
        }
        var stream = new MetaHeadStream(original.Stream, http);
        var feature = new StreamResponseBodyFeature(stream, original);
        http.Features.Set<IHttpResponseBodyFeature>(feature);
        try {
            await next(http);
            await feature.CompleteAsync();
            await stream.CompleteAsync(http.RequestAborted);
        } finally {
            http.Features.Set(original);
        }
    }
}

/// <summary>Puts <see cref="SiteMetaMiddleware"/> first in the pipeline.</summary>
internal sealed class SiteMetaStartupFilter(SiteMetaOptions options) : IStartupFilter {
    public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app => {
        if (options.Enabled) app.UseMiddleware<SiteMetaMiddleware>(options);
        next(app);
    };
}

/// <summary>
/// The body of a page while Meta may add to it. It decides at the first write: an HTML page in UTF-8, uncompressed, of a
/// site with Meta on, that the content resolver rendered (for the head tags) or that the site gives HTML of its own to.
/// The head tags: the page is held only up to its &lt;/head (64 KB at most; past that it goes through untouched), the
/// tags its head lacks are put before it, and the rest passes through as it comes. With body HTML of the site's own the
/// page is held whole (up to <see cref="HtmlInjectionStream.MaxBuffered"/>), as its end must be found. Anything else goes
/// straight through, byte for byte.
/// </summary>
public sealed class MetaHeadStream(Stream inner, HttpContext http) : Stream {
    const int maxHead = 64 * 1024;
    static readonly byte[] headEnd = "</head"u8.ToArray();

    enum Mode { Undecided, Through, Head, Whole }
    Mode _mode;
    MemoryStream? _held;
    PageHead? _head;
    string? _bodyStart, _bodyEnd;

    /// <summary>Whether anything went into the page, once it is written.</summary>
    public bool Injected { get; private set; }

    void decide() {
        if (_mode != Mode.Undecided) return;
        _mode = Mode.Through;
        var response = http.Response;
        if (response.HasStarted || !HtmlInjectionStream.IsUncompressedUtf8Html(response)) return;
        if (SiteIndexing.Of(http) is not { On: true } verdict) return;
        var meta = SiteMeta.Of(http.RequestServices.GetRequiredService<IRelatudeDB>().AdminDB);
        if (meta == null) return;
        var rendered = http.RequestServices.GetService<ContentResolver>()?.RenderAsked(http) != null && !RelatudeHead.Placed(http);
        var custom = meta.IsOn(verdict.Settings, SiteMetaPart.CustomHtml);
        var tags = rendered && meta.IsOn(verdict.Settings, SiteMetaPart.HeadTags);
        if (!tags && !custom) return;
        _head = tags ? PageHead.Of(http) : custom ? PageHead.Of(http) : null;
        if (_head == null) return;
        if (!tags) _head = new PageHead { CustomHead = _head.CustomHead };
        if (custom) {
            _bodyStart = string.IsNullOrWhiteSpace(verdict.Settings.BodyStartHtml) ? null : verdict.Settings.BodyStartHtml.Trim();
            _bodyEnd = string.IsNullOrWhiteSpace(verdict.Settings.BodyEndHtml) ? null : verdict.Settings.BodyEndHtml.Trim();
        }
        _mode = _bodyStart != null || _bodyEnd != null ? Mode.Whole : Mode.Head;
        _held = new MemoryStream();
        response.Headers.ContentLength = null;
    }

    static int indexOf(ReadOnlySpan<byte> bytes, ReadOnlySpan<byte> what) {
        for (var at = 0; at <= bytes.Length - what.Length; at++) {
            var found = true;
            for (var i = 0; i < what.Length && found; i++) found = (bytes[at + i] | 0x20) == (what[i] | 0x20) || bytes[at + i] == what[i];
            if (found) return at;
        }
        return -1;
    }

    // the held bytes with the head's tags before </head, or null while it has not come
    byte[]? headDone(bool final) {
        var held = _held!.GetBuffer().AsSpan(0, (int)_held.Length);
        var at = indexOf(held, headEnd);
        if (at < 0) return final || held.Length > maxHead ? held.ToArray() : null;
        var head = Encoding.UTF8.GetString(held[..at]);
        var present = PageHead.Present(head.AsSpan(Math.Max(0, head.IndexOf("<head", StringComparison.OrdinalIgnoreCase))));
        var added = _head!.Html(present);
        if (added.Length == 0) return held.ToArray();
        Injected = true;
        return [.. held[..at], .. Encoding.UTF8.GetBytes(added), .. held[at..]];
    }

    public override void Write(byte[] buffer, int offset, int count) => Write(buffer.AsSpan(offset, count));

    public override void Write(ReadOnlySpan<byte> buffer) {
        decide();
        if (_mode == Mode.Through) {
            inner.Write(buffer);
            return;
        }
        _held!.Write(buffer);
        if (_mode == Mode.Head && headDone(false) is { } ready) {
            _mode = Mode.Through;
            _held = null;
            inner.Write(ready);
        } else if (_mode == Mode.Whole && _held.Length > HtmlInjectionStream.MaxBuffered) {
            var held = _held.ToArray();
            _mode = Mode.Through;
            _held = null;
            inner.Write(held);
        }
    }

    public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
        WriteAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

    public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default) {
        decide();
        if (_mode == Mode.Through) {
            await inner.WriteAsync(buffer, cancellationToken);
            return;
        }
        _held!.Write(buffer.Span);
        if (_mode == Mode.Head && headDone(false) is { } ready) {
            _mode = Mode.Through;
            _held = null;
            await inner.WriteAsync(ready, cancellationToken);
        } else if (_mode == Mode.Whole && _held.Length > HtmlInjectionStream.MaxBuffered) {
            var held = _held.ToArray();
            _mode = Mode.Through;
            _held = null;
            await inner.WriteAsync(held, cancellationToken);
        }
    }

    public override void Flush() {
        decide();
        if (_mode == Mode.Through) inner.Flush();
    }

    public override Task FlushAsync(CancellationToken cancellationToken) {
        decide();
        return _mode == Mode.Through ? inner.FlushAsync(cancellationToken) : Task.CompletedTask;
    }

    /// <summary>Writes out what is held: for a page held whole, with the head's tags, the body's start HTML and its end HTML put in.</summary>
    public async Task CompleteAsync(CancellationToken cancellationToken) {
        if (_held == null) return;
        var mode = _mode;
        _mode = Mode.Through;
        if (mode == Mode.Head) {
            var ready = headDone(true)!;
            _held = null;
            await inner.WriteAsync(ready, cancellationToken);
            return;
        }
        var page = Encoding.UTF8.GetString(_held.GetBuffer(), 0, (int)_held.Length);
        _held = null;
        await inner.WriteAsync(Encoding.UTF8.GetBytes(inject(page)), cancellationToken);
    }

    string inject(string page) {
        var headAt = page.IndexOf("</head", StringComparison.OrdinalIgnoreCase);
        if (headAt >= 0) {
            var start = page.IndexOf("<head", StringComparison.OrdinalIgnoreCase);
            var added = _head!.Html(PageHead.Present(page.AsSpan(Math.Max(0, start), headAt - Math.Max(0, start))));
            if (added.Length > 0) {
                page = page.Insert(headAt, added);
                Injected = true;
            }
        }
        if (_bodyStart != null) {
            var body = page.IndexOf("<body", StringComparison.OrdinalIgnoreCase);
            var end = body >= 0 ? page.IndexOf('>', body) : -1;
            if (end >= 0) {
                page = page.Insert(end + 1, "\n" + _bodyStart + "\n");
                Injected = true;
            }
        }
        if (_bodyEnd != null) {
            var close = page.LastIndexOf("</body", StringComparison.OrdinalIgnoreCase);
            page = close >= 0 ? page.Insert(close, _bodyEnd + "\n") : page + _bodyEnd;
            Injected = true;
        }
        return page;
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
