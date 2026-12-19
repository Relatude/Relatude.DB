using System.IO.Pipelines;
using Microsoft.AspNetCore.Http.Features;

namespace Relatude.DB.NodeServer.Usage;

/// <summary>
/// The response body as the rest of the pipeline sees it, counting the bytes written through it on their way to the
/// server's own, by the stream, the pipe writer and SendFileAsync alike.
/// What a compressing middleware writes is counted compressed, as it sits inside.
/// </summary>
sealed class CountingResponseBody(IHttpResponseBodyFeature inner) : IHttpResponseBodyFeature {
    long _bytes;
    Stream? _stream;
    PipeWriter? _writer;

    public long Bytes => Interlocked.Read(ref _bytes);
    internal void Count(long bytes) { if (bytes > 0) Interlocked.Add(ref _bytes, bytes); }

    public Stream Stream => _stream ??= new CountingStream(inner.Stream, this);
    public PipeWriter Writer => _writer ??= new CountingWriter(inner.Writer, this);
    public void DisableBuffering() => inner.DisableBuffering();
    public Task StartAsync(CancellationToken cancellationToken = default) => inner.StartAsync(cancellationToken);
    public Task CompleteAsync() => inner.CompleteAsync();

    public Task SendFileAsync(string path, long offset, long? count, CancellationToken cancellationToken = default) {
        try {
            Count(count ?? Math.Max(0, new FileInfo(path).Length - offset));
        } catch { } // a file that cannot be measured is still sent
        return inner.SendFileAsync(path, offset, count, cancellationToken);
    }

    sealed class CountingStream(Stream inner, CountingResponseBody body) : Stream {
        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => inner.CanWrite;
        public override long Length => inner.Length;
        public override long Position { get => inner.Position; set => inner.Position = value; }
        public override void Flush() => inner.Flush();
        public override Task FlushAsync(CancellationToken cancellationToken) => inner.FlushAsync(cancellationToken);
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => inner.SetLength(value);
        public override void Write(byte[] buffer, int offset, int count) { body.Count(count); inner.Write(buffer, offset, count); }
        public override void Write(ReadOnlySpan<byte> buffer) { body.Count(buffer.Length); inner.Write(buffer); }
        public override void WriteByte(byte value) { body.Count(1); inner.WriteByte(value); }
        public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) {
            body.Count(count);
            return inner.WriteAsync(buffer, offset, count, cancellationToken);
        }
        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default) {
            body.Count(buffer.Length);
            return inner.WriteAsync(buffer, cancellationToken);
        }
    }

    sealed class CountingWriter(PipeWriter inner, CountingResponseBody body) : PipeWriter {
        public override void Advance(int bytes) { body.Count(bytes); inner.Advance(bytes); }
        public override Memory<byte> GetMemory(int sizeHint = 0) => inner.GetMemory(sizeHint);
        public override Span<byte> GetSpan(int sizeHint = 0) => inner.GetSpan(sizeHint);
        public override void CancelPendingFlush() => inner.CancelPendingFlush();
        public override void Complete(Exception? exception = null) => inner.Complete(exception);
        public override ValueTask CompleteAsync(Exception? exception = null) => inner.CompleteAsync(exception);
        public override ValueTask<FlushResult> FlushAsync(CancellationToken cancellationToken = default) => inner.FlushAsync(cancellationToken);
        public override bool CanGetUnflushedBytes => inner.CanGetUnflushedBytes;
        public override long UnflushedBytes => inner.UnflushedBytes;
        public override ValueTask<FlushResult> WriteAsync(ReadOnlyMemory<byte> source, CancellationToken cancellationToken = default) {
            body.Count(source.Length);
            return inner.WriteAsync(source, cancellationToken);
        }
    }
}
