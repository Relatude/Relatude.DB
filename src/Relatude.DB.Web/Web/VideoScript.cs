using System.Text;
using Microsoft.AspNetCore.Http.Features;

namespace Relatude.DB.Web;

/// <summary>
/// Adds the video player's script (<see cref="VideoPlayer"/>) to an HTML page that holds a player, as the page is written:
/// added by <c>AddRelatudeWeb()</c> before everything else (<see cref="VideoScriptStartupFilter"/>), for GET requests
/// while <see cref="VideoPlayerSettings.AddScript"/> is on.
/// </summary>
public sealed class VideoScriptMiddleware(RequestDelegate next, VideoPlayerSettings? settings = null) {
    readonly VideoPlayerSettings _settings = settings ?? new();

    public async Task InvokeAsync(HttpContext http) {
        if (!_settings.AddScript || !HttpMethods.IsGet(http.Request.Method) || http.Features.Get<IHttpResponseBodyFeature>() is not { } original) {
            await next(http);
            return;
        }
        var scanning = new VideoScriptStream(original.Stream, http.Response, VideoPlayer.ScriptTag(_settings.Path).Value!);
        var feature = new StreamResponseBodyFeature(scanning, original);
        http.Features.Set<IHttpResponseBodyFeature>(feature);
        try {
            await next(http);
            await feature.CompleteAsync();
            await scanning.CompleteAsync(http.RequestAborted);
        } finally {
            http.Features.Set(original);
        }
    }
}

/// <summary>Puts <see cref="VideoScriptMiddleware"/> first in the pipeline, around every page.</summary>
internal sealed class VideoScriptStartupFilter : IStartupFilter {
    public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app => {
        app.UseMiddleware<VideoScriptMiddleware>();
        next(app);
    };
}

/// <summary>
/// The body of an HTML page while it may get the player's script: written through as it comes, its bytes scanned for
/// <c>&lt;relatude-video</c> and the last <c>&lt;/body</c>, never decoded. What follows the last <c>&lt;/body</c> seen so far (and
/// the few bytes that may start one) is held back, so the script can go before it at the end; a page with no player
/// leaves as it came, byte for byte. A page whose length is said in its headers is held whole (up to
/// <see cref="HtmlInjectionStream.MaxBuffered"/>), as its length changes with the script. Anything else (not HTML, compressed)
/// goes straight through. A <c>&lt;/body</c> inside a script or a comment after the real one is taken for it.
/// </summary>
public sealed class VideoScriptStream(Stream inner, HttpResponse response, string script) : Stream {
    static readonly byte[] bodyEnd = "</body"u8.ToArray();
    static readonly int keep = Math.Max(VideoPlayer.Marker.Length, bodyEnd.Length) - 1;

    bool _decided, _scanning, _whole, _found;
    int _scanned; // the held bytes looked through for the marker already
    MemoryStream? _tail; // not written yet: from the last </body, else the last few bytes, else (whole) everything

    /// <summary>Whether the script went into the page, once it is written.</summary>
    public bool Injected { get; private set; }

    void decide() {
        if (_decided) return;
        _decided = true;
        if (response.HasStarted || !HtmlInjectionStream.IsUncompressedUtf8Html(response, anyStatus: true)) return;
        _scanning = true;
        _whole = response.ContentLength != null;
        _tail = new MemoryStream();
    }

    // what of the held bytes may go now: up to the last </body, else all but the bytes that may start one or the marker
    int writable() {
        var held = _tail!.GetBuffer().AsSpan(0, (int)_tail.Length);
        if (!_found && held[Math.Max(0, _scanned - VideoPlayer.Marker.Length + 1)..].IndexOf(VideoPlayer.Marker) >= 0) _found = true;
        _scanned = held.Length;
        if (_whole) return 0;
        var end = lastBodyEnd(held);
        return end >= 0 ? end : Math.Max(0, held.Length - keep);
    }

    static int lastBodyEnd(ReadOnlySpan<byte> bytes) {
        for (var at = bytes.LastIndexOf("</"u8); at >= 0; at = at == 0 ? -1 : bytes[..at].LastIndexOf("</"u8)) {
            if (bytes.Length - at < bodyEnd.Length) continue;
            var name = bytes.Slice(at + 2, 4);
            if ((name[0] | 0x20) == 'b' && (name[1] | 0x20) == 'o' && (name[2] | 0x20) == 'd' && (name[3] | 0x20) == 'y') return at;
        }
        return -1;
    }

    // the held bytes after a write: what may go is taken off the front, the rest kept
    ReadOnlyMemory<byte> takeWritable() {
        var count = writable();
        if (count == 0) {
            if (_whole && _tail!.Length > HtmlInjectionStream.MaxBuffered) return giveUp();
            return ReadOnlyMemory<byte>.Empty;
        }
        var held = _tail!.ToArray();
        _tail.SetLength(0);
        _tail.Write(held, count, held.Length - count);
        _scanned = Math.Max(0, _scanned - count);
        if (_tail.Length > HtmlInjectionStream.MaxBuffered) {
            _tail.SetLength(0);
            _scanning = false;
            return held; // past </body more than a page holds: given up on
        }
        return held.AsMemory(0, count);
    }

    ReadOnlyMemory<byte> giveUp() {
        var held = _tail!.ToArray();
        _tail.SetLength(0);
        _scanning = false;
        return held;
    }

    public override void Write(byte[] buffer, int offset, int count) => Write(buffer.AsSpan(offset, count));

    public override void Write(ReadOnlySpan<byte> buffer) {
        decide();
        if (!_scanning) {
            inner.Write(buffer);
            return;
        }
        _tail!.Write(buffer);
        var now = takeWritable();
        if (!now.IsEmpty) inner.Write(now.Span);
    }

    public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
        WriteAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

    public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default) {
        decide();
        if (!_scanning) {
            await inner.WriteAsync(buffer, cancellationToken);
            return;
        }
        _tail!.Write(buffer.Span);
        var now = takeWritable();
        if (!now.IsEmpty) await inner.WriteAsync(now, cancellationToken);
    }

    // a page held whole is not flushed, as its length is set when it is written
    public override void Flush() {
        decide();
        if (!_whole || !_scanning) inner.Flush();
    }

    public override Task FlushAsync(CancellationToken cancellationToken) {
        decide();
        return !_whole || !_scanning ? inner.FlushAsync(cancellationToken) : Task.CompletedTask;
    }

    /// <summary>Writes out what is held, with the script before its last &lt;/body (at its end when it has none) when the page holds a player.</summary>
    public async Task CompleteAsync(CancellationToken cancellationToken) {
        if (!_scanning || _tail == null) return;
        _scanning = false;
        var held = _tail.ToArray();
        _tail = null;
        if (!_found && held.AsSpan().IndexOf(VideoPlayer.Marker) >= 0) _found = true;
        byte[] bytes = held;
        if (_found) {
            var added = Encoding.UTF8.GetBytes(script);
            var at = lastBodyEnd(held);
            if (at < 0) at = held.Length;
            bytes = [.. held.AsSpan(0, at), .. added, .. held.AsSpan(at)];
            Injected = true;
        }
        if (_whole && !response.HasStarted) response.ContentLength = bytes.Length;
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
