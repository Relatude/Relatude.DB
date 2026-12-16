using System.Buffers.Binary;
using Relatude.DB.DataStores.History;
using Relatude.DB.IO;

namespace Relatude.DB.DataStores.Stores;

/// <summary>
/// Copies a log file, changing its encryption on the way where the copy is to be kept otherwise than the source:
/// encrypted from a plain log, plain from an encrypted one, or under another key or file id (the file id is the
/// salt of an encrypted file's key). Every byte of the copy is where it was in the source, so the positions the
/// log's version chains and the node store hold stay true. A copy that changes nothing is a copy of the bytes.
/// </summary>
internal static class LogCopy {
    const int chunk = 1024 * 1024;

    /// <summary>What a copy is written as: its format version and its cipher, null for a plain one.</summary>
    public static (long version, LogCipher? cipher) TargetOf(long sourceVersion, LogCipher? sourceCipher, Guid destFileId, LogEncryption? target) {
        if (target == null) { // kept as the source is
            if (sourceCipher == null) return (sourceVersion, null);
            return (WALFile._logVersionNumberEncrypted, sourceCipher.FileId == destFileId ? sourceCipher : new LogCipher(sourceCipher.Key, destFileId));
        }
        if (!target.Encrypt) return (sourceCipher != null ? WALFile._logVersioNumber : sourceVersion, null);
        if (sourceVersion < WALFile._logVersioNumber)
            throw new NotSupportedException("A log file of format " + sourceVersion + " cannot be encrypted as it is: its transactions are laid out otherwise. "
                + "Truncate the log, which writes it in the format in use, and it is encrypted as it is written. ");
        var key = target.Keys.Key!;
        if (sourceCipher != null && sourceCipher.FileId == destFileId && sourceCipher.Key.AsSpan().SequenceEqual(key)) return (WALFile._logVersionNumberEncrypted, sourceCipher);
        return (WALFile._logVersionNumberEncrypted, new LogCipher(key, destFileId));
    }

    /// <summary>
    /// Copies the bytes [<paramref name="from"/>, <paramref name="to"/>) of a log file onto the end of
    /// <paramref name="dest"/>, which must hold exactly what comes before them. From 0 the header is written, with
    /// the version and file id given. <paramref name="to"/> must be the end of a transaction, or of the file.
    /// What does not read as a transaction - a torn tail, a damaged stretch - is copied as it is.
    /// </summary>
    public static void Convert(IHistoryLogFile source, long sourceVersion, LogCipher? sourceCipher, long from, long to,
        IAppendStream dest, long destVersion, Guid destFileId, LogCipher? destCipher, Action<long, long>? progress = null, CancellationToken cancel = default) {
        var same = ReferenceEquals(sourceCipher, destCipher);
        var reader = new Reader(source, to);
        var writer = new Writer(dest);
        var position = from;
        if (from == 0) {
            if (to < LogFileScan.HeaderLength) throw new IOException("A log file cannot be shorter than its header. ");
            if (dest.Length != 0) throw new IOException("The copy of a log file must start empty. ");
            Span<byte> header = stackalloc byte[(int)LogFileScan.HeaderLength];
            WALFile._logStartMarker.TryWriteBytes(header);
            BinaryPrimitives.WriteInt64LittleEndian(header[16..], destVersion);
            BinaryPrimitives.WriteInt64LittleEndian(header[24..], -destVersion);
            destFileId.TryWriteBytes(header[32..]);
            writer.Write(header);
            position = LogFileScan.HeaderLength;
        } else if (dest.Length != from) {
            throw new IOException("The copy of a log file is not where the copying goes on from. ");
        }
        var writerSize = WALFile.HasTransactionWriter(sourceVersion) ? WALFile.TransactionWriterHeaderSize : 0;
        var headSize = 16 + 8 + 8 + writerSize;
        var sinceProgress = 0L;
        byte[] action = [];
        while (position < to) {
            cancel.ThrowIfCancellationRequested();
            if (same) { // nothing to change: the bytes as they are
                var n = (int)Math.Min(chunk, to - position);
                writer.Write(reader.Get(position, n));
                position += n;
                progress?.Invoke(position, to);
                continue;
            }
            if (position + 16 > to) { raw(to); break; }
            var marker = new Guid(reader.Get(position, 16));
            if (marker == WALFile._completionMarker) { raw(Math.Min(to, position + LogFileScan.CompletionStampLength)); continue; }
            var end = marker == WALFile._transactionStartMarker ? endOfTransaction(reader, position, to, headSize) : -1;
            if (end < 0) { // not a transaction that reads: copied as it is, up to the next one
                raw(nextStart(reader, position + 1, to));
                continue;
            }
            var head = reader.Get(position, headSize);
            var timestamp = BinaryPrimitives.ReadInt64LittleEndian(head[16..]);
            var count = BinaryPrimitives.ReadInt32LittleEndian(head[24..]);
            writer.Write(head);
            var p = position + headSize;
            for (var i = 0; i < count; i++) {
                var frame = reader.Get(p, 24);
                var size = BinaryPrimitives.ReadInt32LittleEndian(frame[16..]);
                writer.Write(frame);
                var dataAt = p + 24;
                if (action.Length < size + 4) action = new byte[Math.Max(size + 4, action.Length * 2)];
                var bytes = action.AsSpan(0, size + 4);
                reader.Get(dataAt, size + 4).CopyTo(bytes);
                sourceCipher?.ApplyToAction(timestamp, dataAt, bytes[..size], bytes[size..]);
                destCipher?.ApplyToAction(timestamp, dataAt, bytes[..size], bytes[size..]);
                writer.Write(bytes);
                p = dataAt + size + 4;
            }
            writer.Write(reader.Get(p, 16)); // the end marker
            sinceProgress += end - position;
            position = end;
            if (sinceProgress >= chunk) {
                sinceProgress = 0;
                progress?.Invoke(position, to);
            }
        }
        writer.Flush();
        progress?.Invoke(to, to);
        void raw(long until) {
            while (position < until) {
                var n = (int)Math.Min(chunk, until - position);
                writer.Write(reader.Get(position, n));
                position += n;
            }
        }
    }
    // where the transaction starting at a position ends, by its framing alone; -1 when it does not read whole before the end
    static long endOfTransaction(Reader reader, long position, long to, int headSize) {
        if (position + headSize > to) return -1;
        var head = reader.Get(position, headSize);
        if (!verifiedInt(head[24..], out var count) || count < 0) return -1;
        var p = position + headSize;
        for (var i = 0; i < count; i++) {
            if (p + 24 > to) return -1;
            var frame = reader.Get(p, 24);
            if (new Guid(frame[..16]) != WALFile._actionMarker || !verifiedInt(frame[16..], out var size) || size < 0) return -1;
            p += 24 + (long)size + 4;
            if (p > to) return -1;
        }
        if (p + 16 > to || new Guid(reader.Get(p, 16)) != WALFile._transactionEndMarker) return -1;
        return p + 16;
    }
    static bool verifiedInt(ReadOnlySpan<byte> s, out int value) {
        value = BinaryPrimitives.ReadInt32LittleEndian(s);
        return value == -BinaryPrimitives.ReadInt32LittleEndian(s[4..]);
    }
    static readonly byte[] startMarker = WALFile._transactionStartMarker.ToByteArray();
    static long nextStart(Reader reader, long from, long to) {
        var p = from;
        while (true) {
            var n = (int)Math.Min(chunk, to - p);
            if (n < 16) return to;
            var i = reader.Get(p, n).IndexOf(startMarker);
            if (i >= 0) return p + i;
            p += n - 15; // a marker may straddle two chunks
        }
    }

    /// <summary>Copies a closed log file onto another key, as <see cref="LogFileScan.Copy"/> describes.</summary>
    public static void File(IIOProvider sourceIo, string[] sourceKey, IIOProvider destIo, string[] destKey, long length, Guid? newFileId,
        StorageKeys keys, LogEncryption? target, Action<long, long>? progress) {
        if (length < LogFileScan.HeaderLength) throw new IOException("A log file cannot be shorter than its header. ");
        var header = LogFileScan.ReadHeader(sourceIo, sourceKey);
        var sourceCipher = WALFile.IsEncrypted(header.FormatVersion) ? LogCipher.Find(keys, header.FileId, sourceIo, sourceKey) : null;
        var destFileId = newFileId ?? header.FileId;
        var (version, destCipher) = TargetOf(header.FormatVersion, sourceCipher, destFileId, target);
        destIo.DeleteFileIfItExists(destKey);
        try {
            using (var write = destIo.OpenAppend(destKey)) {
                var source = new ClosedLogFile(sourceIo, sourceKey);
                if (ReferenceEquals(sourceCipher, destCipher)) {
                    // the bytes as they are, but for the header: a plain copy may still get an id of its own
                    Convert(source, header.FormatVersion, null, 0, length, write, version, destFileId, null, progress);
                } else {
                    Convert(source, header.FormatVersion, sourceCipher, 0, length, write, version, destFileId, destCipher, progress);
                }
                write.Flush(true);
            }
        } catch {
            destIo.DeleteFileIfItExists(destKey); // half a log file must never be left where a whole one is expected
            throw;
        } finally {
            if (!ReferenceEquals(sourceCipher, destCipher)) destCipher?.Dispose();
            sourceCipher?.Dispose();
        }
    }

    sealed class Reader(IHistoryLogFile file, long end) {
        byte[] _buffer = new byte[chunk];
        long _start = -1;
        int _count;
        public ReadOnlySpan<byte> Get(long position, int count) {
            if (position < 0 || position + count > end) throw new IOException("The log file ended before what was to be copied of it. ");
            if (_start < 0 || position < _start || position + count > _start + _count) {
                var n = (int)Math.Min(Math.Max(count, chunk), end - position);
                if (_buffer.Length < n) _buffer = new byte[n];
                if (!file.Read(position, n, _buffer)) throw new IOException("The log file could not be read at " + position + ". ");
                _start = position;
                _count = n;
            }
            return _buffer.AsSpan((int)(position - _start), count);
        }
    }
    sealed class Writer(IAppendStream dest) {
        readonly byte[] _buffer = new byte[chunk];
        int _count;
        public void Write(ReadOnlySpan<byte> bytes) {
            while (bytes.Length > 0) {
                if (_count == _buffer.Length) Flush();
                var n = Math.Min(bytes.Length, _buffer.Length - _count);
                bytes[..n].CopyTo(_buffer.AsSpan(_count));
                _count += n;
                bytes = bytes[n..];
            }
        }
        public void Flush() {
            if (_count > 0) dest.Append(_buffer, _count);
            _count = 0;
        }
    }
}
