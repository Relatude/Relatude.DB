using System.Buffers.Binary;
using System.Security.Cryptography;

namespace Relatude.DB.IO;

/// <summary>
/// The format of an encrypted stored file: a header, then the content in frames, each sealed on its own with
/// AES-256-GCM so any part of the file can be read without the rest, and a changed or cut file is refused.
/// <list type="bullet">
/// <item>Header, 44 bytes: the magic (8), the file's salt (32), the frame size (4).</item>
/// <item>Frames: <see cref="FrameSize"/> bytes of content each (the last what is left, an empty file one empty
/// frame), followed by a 16 byte tag. The nonce is the frame's number and whether it is the last, so frames cannot
/// be moved, and a file cut at a frame's end does not read as a whole one.</item>
/// </list>
/// The file's key is derived from the database's key and the salt. How long the stored file is follows from the
/// content's length alone (<see cref="StoredSize"/>).
/// </summary>
public static class FileCipher {
    public const int HeaderSize = 44;
    public const int FrameSize = 64 * 1024;
    public const int TagSize = 16;
    const int saltSize = 32;
    const int nonceSize = 12;
    const string label = "Relatude.DB file v1";
    static ReadOnlySpan<byte> magic => "RDBXFIL1"u8;

    /// <summary>The number of frames content of a length is stored in: never none.</summary>
    public static long Frames(long length) => length <= 0 ? 1 : (length + FrameSize - 1) / FrameSize;
    /// <summary>How many bytes content of a length takes stored.</summary>
    public static long StoredSize(long length) => HeaderSize + length + TagSize * Frames(length);
    /// <summary>The length of the content of a stored file of a size, in frames of <paramref name="frameSize"/>; -1 when no content is stored so.</summary>
    public static long ContentLength(long storedSize, int frameSize = FrameSize) {
        var body = storedSize - HeaderSize;
        if (body < TagSize) return -1;
        var frames = (body + frameSize + TagSize - 1) / (frameSize + TagSize);
        var length = body - frames * TagSize;
        if (length < 0 || (frames > 1 && length <= (frames - 1) * (long)frameSize)) return -1;
        return length;
    }
    static void nonceOf(Span<byte> nonce, long frame, bool last) {
        nonce.Clear();
        BinaryPrimitives.WriteInt64LittleEndian(nonce, frame);
        nonce[11] = last ? (byte)1 : (byte)0;
    }

    /// <summary>
    /// Writes a file frame by frame as its content comes, in parts of any size. One frame is held back, as only the
    /// end says which frame is the last. Not thread safe: one part at a time.
    /// </summary>
    public sealed class Writer : IDisposable {
        readonly AesGcm _aes;
        readonly byte[] _salt = RandomNumberGenerator.GetBytes(saltSize);
        readonly byte[] _frame = new byte[FrameSize];
        readonly byte[] _sealed = new byte[FrameSize + TagSize];
        int _held;
        long _frames;
        bool _headerWritten;
        bool _finished;
        /// <summary>The length of the content given so far.</summary>
        public long Length { get; private set; }
        public Writer(byte[] key) {
            var fileKey = StorageKeys.Derive(key, _salt, label);
            _aes = new AesGcm(fileKey, TagSize);
            CryptographicOperations.ZeroMemory(fileKey);
        }
        async Task headerAsync(Func<byte[], int, Task> append) {
            if (_headerWritten) return;
            var header = new byte[HeaderSize];
            magic.CopyTo(header);
            _salt.CopyTo(header.AsSpan(8));
            BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(8 + saltSize), FrameSize);
            await append(header, header.Length);
            _headerWritten = true;
        }
        async Task sealAsync(bool last, Func<byte[], int, Task> append) {
            seal(last);
            await append(_sealed, _held + TagSize);
            _frames++;
            _held = 0;
        }
        void seal(bool last) {
            Span<byte> nonce = stackalloc byte[nonceSize];
            nonceOf(nonce, _frames, last);
            _aes.Encrypt(nonce, _frame.AsSpan(0, _held), _sealed.AsSpan(0, _held), _sealed.AsSpan(_held, TagSize));
        }
        /// <summary>Takes the next part of the content; what is ready is handed to <paramref name="append"/>.</summary>
        public async Task WriteAsync(byte[] buffer, int count, Func<byte[], int, Task> append) {
            if (_finished) throw new InvalidOperationException("The file is finished. ");
            await headerAsync(append);
            var offset = 0;
            while (offset < count) {
                if (_held == FrameSize) await sealAsync(false, append); // more follows, so the held frame is not the last
                var n = Math.Min(FrameSize - _held, count - offset);
                Buffer.BlockCopy(buffer, offset, _frame, _held, n);
                _held += n;
                offset += n;
                Length += n;
            }
        }
        /// <summary>Writes the last frame. An empty file is its header and one empty frame.</summary>
        public async Task FinishAsync(Func<byte[], int, Task> append) {
            if (_finished) return;
            await headerAsync(append);
            await sealAsync(true, append);
            _finished = true;
        }
        public void Dispose() {
            CryptographicOperations.ZeroMemory(_frame);
            _aes.Dispose();
        }
    }

    /// <summary>
    /// An encrypted stored file read as its content: a stream that seeks, decrypting the frame it reads from, so a
    /// part of a file costs that part. Throws <see cref="CryptographicException"/> for a file that is changed, cut
    /// or encrypted with a key not among those given.
    /// </summary>
    public sealed class Reader : Stream {
        readonly IReadStream _inner;
        readonly AesGcm _aes;
        readonly int _frameSize;
        readonly long _frames;
        readonly long _length;
        readonly byte[] _sealed;
        readonly byte[] _frame;
        long _frameHeld = -1;
        int _frameHeldLength;
        long _position;
        public Reader(IReadStream inner, IReadOnlyList<byte[]> keys) {
            _inner = inner;
            try {
                if (inner.Length < HeaderSize + TagSize) throw new CryptographicException("The stored file is too short to be an encrypted file. ");
                inner.Position = 0;
                var header = readExactly(HeaderSize);
                if (!header.AsSpan(0, 8).SequenceEqual(magic)) throw new CryptographicException("The stored file is not an encrypted file. ");
                _frameSize = BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(8 + saltSize));
                if (_frameSize < 1024 || _frameSize > 16 * 1024 * 1024) throw new CryptographicException("The stored file has an unreadable header. ");
                _length = ContentLength(inner.Length, _frameSize);
                if (_length < 0) throw new CryptographicException("The stored file is cut short. ");
                _frames = _length == 0 ? 1 : (_length + _frameSize - 1) / _frameSize;
                _sealed = new byte[_frameSize + TagSize];
                _frame = new byte[_frameSize];
                if (keys.Count == 0) throw new CryptographicException("The stored file is encrypted, and the database has no encryption key (Encryption.Key in its settings). ");
                // the key that opens the first frame is the file's
                AesGcm? found = null;
                foreach (var key in keys) {
                    var fileKey = StorageKeys.Derive(key, header.AsSpan(8, saltSize), label);
                    var aes = new AesGcm(fileKey, TagSize);
                    CryptographicOperations.ZeroMemory(fileKey);
                    _aes = aes;
                    try {
                        load(0);
                        found = aes;
                        break;
                    } catch (CryptographicException) {
                        aes.Dispose();
                    }
                }
                _aes = found ?? throw new CryptographicException("The stored file is encrypted with a key the database's settings do not have (Encryption.Key or OldKeys), or it has been changed. ");
            } catch {
                inner.Dispose();
                throw;
            }
        }
        byte[] readExactly(int count) {
            var buffer = new byte[count];
            readExactly(buffer, count);
            return buffer;
        }
        void readExactly(byte[] buffer, int count) {
            var read = 0;
            while (read < count) {
                var n = _inner.ReadInto(buffer.AsSpan(read, count - read));
                if (n <= 0) throw new CryptographicException("The stored file is cut short. ");
                read += n;
            }
        }
        void load(long frame) {
            if (frame == _frameHeld) return;
            var last = frame == _frames - 1;
            var length = last ? (int)(_length - frame * _frameSize) : _frameSize;
            _inner.Position = HeaderSize + frame * (_frameSize + (long)TagSize);
            readExactly(_sealed, length + TagSize);
            Span<byte> nonce = stackalloc byte[nonceSize];
            nonceOf(nonce, frame, last);
            _frameHeld = -1;
            _aes.Decrypt(nonce, _sealed.AsSpan(0, length), _sealed.AsSpan(length, TagSize), _frame.AsSpan(0, length));
            _frameHeld = frame;
            _frameHeldLength = length;
        }
        public override bool CanRead => true;
        public override bool CanSeek => true;
        public override bool CanWrite => false;
        public override long Length => _length;
        public override long Position {
            get => _position;
            set {
                ArgumentOutOfRangeException.ThrowIfNegative(value);
                _position = value;
            }
        }
        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));
        public override int Read(Span<byte> buffer) {
            var total = 0;
            while (buffer.Length > 0 && _position < _length) {
                var frame = _position / _frameSize;
                try {
                    load(frame);
                } catch (CryptographicException e) {
                    throw new IOException("The stored file could not be decrypted: it has been changed or cut. ", e);
                }
                var at = (int)(_position - frame * _frameSize);
                var n = Math.Min(buffer.Length, _frameHeldLength - at);
                if (n <= 0) break;
                _frame.AsSpan(at, n).CopyTo(buffer);
                buffer = buffer[n..];
                _position += n;
                total += n;
            }
            return total;
        }
        public override long Seek(long offset, SeekOrigin origin) {
            Position = origin switch {
                SeekOrigin.Begin => offset,
                SeekOrigin.Current => _position + offset,
                _ => _length + offset,
            };
            return _position;
        }
        public override void Flush() { }
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        protected override void Dispose(bool disposing) {
            if (disposing) {
                CryptographicOperations.ZeroMemory(_frame);
                _aes?.Dispose();
                _inner.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
