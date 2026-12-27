using System.Text;
using Microsoft.AspNetCore.Http.Features;

namespace Relatude.DB.Web;

/// <summary>
/// Writes the objects in the texts of a page (<see cref="IDynamicObject"/>) as the page is sent: added by
/// <c>AddRelatudeWeb()</c>, so a site and its templates need do nothing for them. Without an object added, no page is
/// looked through.
/// </summary>
public sealed class DynamicObjectMiddleware(RequestDelegate next, DynamicObjectOptions options) {
    public async Task InvokeAsync(HttpContext http) {
        if (!options.Any || !options.InPages || HttpMethods.IsHead(http.Request.Method) || http.Features.Get<IHttpResponseBodyFeature>() is not { } original) {
            await next(http);
            return;
        }
        var stream = new ObjectStream(original.Stream, http.Response, element => http.RequestServices.GetRequiredService<DynamicObjects>().RenderElementAsync(element, null, http.RequestAborted));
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

/// <summary>Puts <see cref="DynamicObjectMiddleware"/> around every page, inside what adds the video player's script and the head tags.</summary>
internal sealed class DynamicObjectStartupFilter : IStartupFilter {
    public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app => {
        app.UseMiddleware<DynamicObjectMiddleware>();
        next(app);
    };
}

/// <summary>
/// The body of an HTML page, its bytes scanned for <c>&lt;relatude-object</c> as they come: written through but for the
/// few that may begin one, and an object held from its first byte to its last and written as what it renders. Nothing is
/// decoded but the element, and a page without one leaves as it came, byte for byte. What is inside a script or a
/// comment is passed over. A page whose length is said in its headers is held whole, as its length changes.
/// </summary>
internal sealed class ObjectStream(Stream inner, HttpResponse response, Func<string, ValueTask<string>> render) : Stream {
    static readonly byte[] open = Encoding.ASCII.GetBytes("<" + DynamicObjects.Element), close = Encoding.ASCII.GetBytes("</" + DynamicObjects.Element + ">");
    static readonly byte[] script = "<script"u8.ToArray(), scriptEnd = "</script"u8.ToArray(), comment = "<!--"u8.ToArray(), commentEnd = "-->"u8.ToArray();
    /// <summary>An element larger than this is no object of ours.</summary>
    const int maxElement = 256 * 1024;

    enum In { Text, Script, Comment }

    bool _decided, _scanning, _whole;
    In _in;
    byte[] _held = [];
    int _from, _to; // what is held of _held
    int _looked; // how many of the held bytes are looked through already

    void decide() {
        if (_decided) return;
        _decided = true;
        if (response.HasStarted || !HtmlInjectionStream.IsUncompressedUtf8Html(response, anyStatus: true)) return;
        _scanning = true;
        _whole = response.ContentLength != null;
    }

    void hold(ReadOnlySpan<byte> bytes) {
        if (_to + bytes.Length > _held.Length) {
            var kept = _to - _from;
            var into = kept + bytes.Length > _held.Length ? new byte[Math.Max(4096, (kept + bytes.Length) * 2)] : _held;
            Buffer.BlockCopy(_held, _from, into, 0, kept);
            (_held, _from, _to) = (into, 0, kept);
        }
        bytes.CopyTo(_held.AsSpan(_to));
        _to += bytes.Length;
    }

    void drop(int count) {
        _from += count;
        _looked = Math.Max(0, _looked - count);
        if (_from == _to) _from = _to = 0;
    }

    static bool starts(ReadOnlySpan<byte> bytes, ReadOnlySpan<byte> with) => bytes.Length >= with.Length && Ascii.EqualsIgnoreCase(bytes[..with.Length], with);
    static bool may(ReadOnlySpan<byte> bytes, ReadOnlySpan<byte> begin) => bytes.Length < begin.Length && Ascii.EqualsIgnoreCase(bytes, begin[..bytes.Length]);
    static int find(ReadOnlySpan<byte> bytes, ReadOnlySpan<byte> what) {
        for (var at = 0; ;) {
            var next = bytes[at..].IndexOf(what[0]);
            if (next < 0) return -1;
            at += next;
            if (starts(bytes[at..], what)) return at;
            at++;
        }
    }

    // How many of the held bytes may go as they are, and then how long the object is that comes after them: 0 for none yet.
    (int Write, int Element) scan(bool last) {
        var held = _held.AsSpan(_from, _to - _from);
        for (var at = _looked; ;) {
            var rest = held[at..];
            if (_in != In.Text) {
                var end = _in == In.Script ? scriptEnd : commentEnd;
                var found = find(rest, end);
                if (found < 0) {
                    _looked = Math.Max(at, held.Length - end.Length + 1);
                    return (last ? held.Length : _looked, 0);
                }
                at += found + end.Length;
                _in = In.Text;
                continue;
            }
            var next = rest.IndexOf((byte)'<');
            if (next < 0) {
                _looked = held.Length;
                return (held.Length, 0);
            }
            at += next;
            rest = held[at..];
            if (starts(rest, open)) {
                var end = find(rest, close);
                if (end >= 0) return (at, end + close.Length);
                if (!last && rest.Length < maxElement) {
                    _looked = at;
                    return (at, 0);
                }
                at += open.Length; // never closed: left as it is
            } else if (starts(rest, script)) {
                _in = In.Script;
                at += script.Length;
            } else if (starts(rest, comment)) {
                _in = In.Comment;
                at += comment.Length;
            } else if (!last && (may(rest, open) || may(rest, script) || may(rest, comment))) {
                _looked = at;
                return (at, 0);
            } else at++;
        }
    }

    async ValueTask pumpAsync(Stream to, bool last, CancellationToken cancellation) {
        while (true) {
            var (write, element) = scan(last);
            if (write > 0) {
                await to.WriteAsync(_held.AsMemory(_from, write), cancellation);
                drop(write);
            }
            if (element == 0) return;
            var text = Encoding.UTF8.GetString(_held, _from, element);
            drop(element);
            _looked = 0;
            await to.WriteAsync(Encoding.UTF8.GetBytes(await render(text)), cancellation);
        }
    }

    public override void Write(byte[] buffer, int offset, int count) => Write(buffer.AsSpan(offset, count));

    // an object cannot be written without waiting for it: it is held, and what follows it, until a write that can
    public override void Write(ReadOnlySpan<byte> buffer) {
        decide();
        if (!_scanning) {
            inner.Write(buffer);
            return;
        }
        hold(buffer);
        if (_whole) return;
        var (write, _) = scan(false);
        if (write == 0) return;
        inner.Write(_held, _from, write);
        drop(write);
    }

    public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) => WriteAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

    public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default) {
        decide();
        if (!_scanning) return inner.WriteAsync(buffer, cancellationToken);
        hold(buffer.Span);
        return _whole ? ValueTask.CompletedTask : pumpAsync(inner, false, cancellationToken);
    }

    public override void Flush() {
        decide();
        if (!_whole || !_scanning) inner.Flush();
    }

    public override async Task FlushAsync(CancellationToken cancellationToken) {
        decide();
        if (_whole && _scanning) return;
        if (_scanning) await pumpAsync(inner, false, cancellationToken);
        await inner.FlushAsync(cancellationToken);
    }

    /// <summary>Writes out what is held.</summary>
    public async Task CompleteAsync(CancellationToken cancellationToken) {
        if (!_scanning) return;
        if (!_whole) {
            await pumpAsync(inner, true, cancellationToken);
            _scanning = false;
            return;
        }
        using var page = new MemoryStream(_to - _from);
        await pumpAsync(page, true, cancellationToken);
        _scanning = false;
        if (!response.HasStarted) response.ContentLength = page.Length;
        await inner.WriteAsync(page.GetBuffer().AsMemory(0, (int)page.Length), cancellationToken);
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
