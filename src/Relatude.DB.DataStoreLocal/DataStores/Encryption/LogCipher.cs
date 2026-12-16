using System.Buffers;
using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Security.Cryptography;
using Relatude.DB.DataStores.Transactions;
using Relatude.DB.IO;

namespace Relatude.DB.DataStores.Stores;

/// <summary>A log file is encrypted with a key the database's settings do not have, or has none at all.</summary>
public sealed class LogKeyException(string message) : IOException(message);

/// <summary>
/// The cipher of one encrypted log file (format 1003): AES-256 in counter mode, with a key derived from the
/// database's key and the file's id, which is the salt.
/// <para>Format 1003 is format 1002 with every byte at the same place. Left as they are: the markers, each
/// transaction's timestamp, action count, writer and flags, each action's length, the first byte of an action
/// (what it is of) and, for a node action, its operation and the 20 byte version-chain header (22 bytes in all).
/// Encrypted: the rest of each action, and its checksum, which is still that of the plain bytes. So a node is read
/// by its position as before - the timestamp is in the chain header right before it - a copy that changes the
/// encryption changes no position, and a wrong key shows as a checksum that fails.</para>
/// <para>The counter block of a byte is the timestamp of its transaction (8 bytes) and the number of the 16 byte
/// block of the file it is in (8 bytes). A timestamp and a place are never used twice with one key: a file is only
/// appended to, and where a revert cuts it, what is written after is stamped later than everything cut away.
/// There is no authentication tag, as it would move every position: the log is protected against reading, not
/// against changes by someone who can write to the file.</para>
/// </summary>
internal sealed class LogCipher : IDisposable {
    /// <summary>The bytes of a node action left plain: what it is of, its operation and the version-chain header.</summary>
    public const int NodePlainPrefix = 2 + WALFile.VersionHeaderSize;
    const string label = "Relatude.DB log v1";
    const int blockSize = 16;
    readonly byte[] _fileKey;
    readonly ConcurrentBag<Aes> _pool = []; // an Aes is not safe to share between threads, and nodes are read on several
    /// <summary>The database key the file's key is derived from.</summary>
    public byte[] Key { get; }
    public Guid FileId { get; }
    public LogCipher(byte[] key, Guid fileId) {
        Key = key;
        FileId = fileId;
        _fileKey = StorageKeys.Derive(key, fileId.ToByteArray(), label);
    }
    /// <summary>How many bytes at the start of an action are left plain, by its first byte.</summary>
    public static int PlainPrefix(byte target) => target == (byte)PrimitiveActionTarget.Node ? NodePlainPrefix : 1;
    Aes rent() {
        if (_pool.TryTake(out var aes)) return aes;
        aes = Aes.Create();
        aes.Key = _fileKey;
        return aes;
    }
    /// <summary>
    /// Encrypts or decrypts, which is the same operation, <paramref name="data"/> lying at
    /// <paramref name="fileOffset"/> in the file, in a transaction stamped <paramref name="timestamp"/>.
    /// </summary>
    public void Apply(long timestamp, long fileOffset, Span<byte> data) {
        if (data.Length == 0) return;
        var aes = rent();
        var counters = ArrayPool<byte>.Shared.Rent(4096);
        var stream = ArrayPool<byte>.Shared.Rent(4096);
        try {
            var block = fileOffset / blockSize;
            var skip = (int)(fileOffset % blockSize); // the first byte may lie inside a block
            var done = 0;
            while (done < data.Length) {
                var blocks = Math.Min(4096 / blockSize, (skip + data.Length - done + blockSize - 1) / blockSize);
                var c = counters.AsSpan(0, blocks * blockSize);
                for (var i = 0; i < blocks; i++) {
                    BinaryPrimitives.WriteInt64LittleEndian(c[(i * blockSize)..], timestamp);
                    BinaryPrimitives.WriteInt64LittleEndian(c[(i * blockSize + 8)..], block + i);
                }
                var k = stream.AsSpan(0, blocks * blockSize);
                aes.EncryptEcb(c, k, PaddingMode.None);
                var n = Math.Min(data.Length - done, blocks * blockSize - skip);
                var target = data.Slice(done, n);
                var key = k.Slice(skip, n);
                for (var i = 0; i < n; i++) target[i] ^= key[i];
                done += n;
                block += blocks;
                skip = 0;
            }
        } finally {
            CryptographicOperations.ZeroMemory(stream.AsSpan(0, 4096));
            ArrayPool<byte>.Shared.Return(counters);
            ArrayPool<byte>.Shared.Return(stream);
            _pool.Add(aes);
        }
    }
    /// <summary>
    /// Encrypts or decrypts one action: <paramref name="data"/>, its bytes at <paramref name="dataAt"/> in the file,
    /// and <paramref name="checksum"/>, the four bytes after them. The plain prefix is left as it is.
    /// </summary>
    public void ApplyToAction(long timestamp, long dataAt, Span<byte> data, Span<byte> checksum) {
        if (data.Length > 0) {
            var prefix = Math.Min(PlainPrefix(data[0]), data.Length);
            Apply(timestamp, dataAt + prefix, data[prefix..]);
        }
        Apply(timestamp, dataAt + data.Length, checksum);
    }
    /// <summary>The same for a checksum held as a number, as the log's streams read and write it.</summary>
    public uint ApplyToAction(long timestamp, long dataAt, Span<byte> data, uint checksum) {
        Span<byte> bytes = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(bytes, checksum);
        ApplyToAction(timestamp, dataAt, data, bytes);
        return BinaryPrimitives.ReadUInt32LittleEndian(bytes);
    }
    /// <summary>
    /// Decrypts a node's bytes read with the version-chain header before them: <paramref name="headerAndNode"/> is
    /// what lies from 20 bytes before <paramref name="nodePosition"/>, and the header's timestamp is the transaction's.
    /// </summary>
    public void DecryptNode(long nodePosition, Span<byte> headerAndNode) {
        var timestamp = BinaryPrimitives.ReadInt64LittleEndian(headerAndNode);
        Apply(timestamp, nodePosition, headerAndNode[WALFile.VersionHeaderSize..]);
    }
    public void Dispose() {
        while (_pool.TryTake(out var aes)) aes.Dispose();
        CryptographicOperations.ZeroMemory(_fileKey);
    }

    static uint checksumOf(ReadOnlySpan<byte> bytes) {
        uint sum = 0;
        foreach (var b in bytes) sum += b;
        return sum;
    }
    static int verifiedInt(ReadOnlySpan<byte> s) {
        var v1 = BinaryPrimitives.ReadInt32LittleEndian(s);
        var v2 = BinaryPrimitives.ReadInt32LittleEndian(s[4..]);
        if (v1 != -v2) throw new InvalidDataException("Verification failed. ");
        return v1;
    }
    /// <summary>
    /// The cipher of an encrypted log file: the one of the keys given that its first actions decrypt with, their
    /// checksums telling. A file with no action yet takes the key in use. Throws <see cref="LogKeyException"/> when
    /// no key fits. <paramref name="read"/> reads bytes of the file from a position; false when it does not reach that far.
    /// </summary>
    public static LogCipher Find(StorageKeys keys, Guid fileId, long length, Func<long, int, byte[], bool> read, string? fileName = null) {
        var name = fileName == null ? "The log file" : "The log file " + fileName;
        if (keys.All.Count == 0)
            throw new LogKeyException(name + " is encrypted, and the database has no encryption key (Encryption.Key in its settings). ");
        var candidates = keys.All.Select(k => new LogCipher(k, fileId)).ToList();
        var tested = 0;
        const int enough = 4; // actions that must pass: one checksum alone is a chance of one in four billion already
        try {
            var position = LogFileScan.HeaderLength;
            var head = new byte[16 + 8 + 8 + WALFile.TransactionWriterHeaderSize];
            var frame = new byte[24];
            while (tested < enough && candidates.Count > 0 && position + head.Length <= length) {
                if (!read(position, 16, head)) break;
                var marker = new Guid(head.AsSpan(0, 16));
                if (marker == WALFile._completionMarker) { position += LogFileScan.CompletionStampLength; continue; }
                if (marker != WALFile._transactionStartMarker || !read(position, head.Length, head)) break;
                var timestamp = BinaryPrimitives.ReadInt64LittleEndian(head.AsSpan(16));
                var count = verifiedInt(head.AsSpan(24));
                position += head.Length;
                for (var i = 0; i < count && tested < enough && candidates.Count > 0; i++) {
                    if (position + 24 > length || !read(position, 24, frame) || new Guid(frame.AsSpan(0, 16)) != WALFile._actionMarker) return pick();
                    var size = verifiedInt(frame.AsSpan(16));
                    var dataAt = position + 24;
                    if (size < 0 || dataAt + size + 4 > length) return pick();
                    var stored = new byte[size + 4];
                    if (!read(dataAt, stored.Length, stored)) return pick();
                    var copy = new byte[stored.Length];
                    for (var c = candidates.Count - 1; c >= 0; c--) {
                        stored.CopyTo(copy, 0);
                        candidates[c].ApplyToAction(timestamp, dataAt, copy.AsSpan(0, size), copy.AsSpan(size, 4));
                        if (BinaryPrimitives.ReadUInt32LittleEndian(copy.AsSpan(size)) == checksumOf(copy.AsSpan(0, size))) continue;
                        candidates[c].Dispose();
                        candidates.RemoveAt(c);
                    }
                    tested++;
                    position = dataAt + size + 4;
                }
                if (tested >= enough || candidates.Count == 0) break;
                position += 16; // the transaction's end marker
            }
            return pick();
        } catch (InvalidDataException) {
            return pick(); // a file whose start does not parse is judged by what could be read of it
        }
        LogCipher pick() {
            if (candidates.Count == 0)
                throw new LogKeyException(name + " is encrypted with a key this database does not have (Encryption.Key or OldKeys in its settings). ");
            var chosen = candidates[0]; // the key in use comes first
            foreach (var other in candidates.Skip(1)) other.Dispose();
            candidates.Clear();
            return chosen;
        }
    }
    public static LogCipher Find(StorageKeys keys, Guid fileId, IAppendStream stream, string? fileName = null)
        => Find(keys, fileId, stream.Length, (position, count, buffer) => {
            if (position + count > stream.Length) return false;
            stream.Get(position, count, buffer);
            return true;
        }, fileName);
    public static LogCipher Find(StorageKeys keys, Guid fileId, IIOProvider io, string[] fileKey) {
        var length = io.GetFileSizeOrZeroIfUnknown(fileKey);
        return Find(keys, fileId, length, (position, count, buffer) => {
            if (position + count > length) return false;
            using var stream = io.OpenRead(fileKey, position);
            var done = 0;
            while (done < count) {
                var n = stream.ReadInto(buffer.AsSpan(done, count - done));
                if (n <= 0) return false;
                done += n;
            }
            return true;
        }, fileKey.FileName());
    }
}
