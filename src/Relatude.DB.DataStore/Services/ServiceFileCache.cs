using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;
using System.Text;

namespace Relatude.DB.Common;

/// <summary>
/// The files a service made, such as a text read aloud, kept on this machine by what was asked: the bytes, and the
/// rest of the answer in words. They are too large for an <see cref="IServiceAnswerCache"/>, so there is a limit to
/// what is kept, and those least lately used go first.
/// <para>A cache is only a copy, and never fails a call: what cannot be kept or read is asked for again. It must be
/// safe to call from several threads at once.</para>
/// </summary>
public interface IServiceFileCache : IDisposable {
    bool TryGet(string key, [MaybeNullWhen(false)] out byte[] bytes, [MaybeNullWhen(false)] out string info);
    void Set(string key, byte[] bytes, string info);
    void ClearAll();
}

/// <summary>
/// Kept as a file each in a folder of their own, named by the SHA-256 of the key. No file is held open and each is moved
/// into place whole, so processes may share the folder.
/// </summary>
public sealed class FolderServiceFileCache(string folder, long maxBytes, TimeSpan? maxAge = null) : IServiceFileCache {
    const int _version = 0x31464352; // "RCF1"
    const int _headerBytes = 4 + 8 + 4; // version, written (ticks), the length of the info
    const string _extension = ".cached";
    const string _partExtension = ".part";
    static readonly TimeSpan _markEvery = TimeSpan.FromHours(1);

    readonly string _folder = folder ?? throw new ArgumentNullException(nameof(folder));
    readonly TimeSpan _maxAge = maxAge ?? ServiceAnswerCacheDefaults.MaxAge;
    readonly object _writeLock = new();

    public bool TryGet(string key, [MaybeNullWhen(false)] out byte[] bytes, [MaybeNullWhen(false)] out string info) {
        bytes = null;
        info = null;
        var path = pathOf(key);
        try {
            if (!File.Exists(path)) return false;
            using (var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)) {
                using var reader = new BinaryReader(file, Encoding.UTF8);
                if (file.Length < _headerBytes || reader.ReadInt32() != _version) return false;
                if (DateTime.UtcNow.Ticks - reader.ReadInt64() > _maxAge.Ticks) return false;
                var infoLength = reader.ReadInt32();
                if (infoLength < 0 || infoLength > file.Length - _headerBytes) return false;
                info = Encoding.UTF8.GetString(reader.ReadBytes(infoLength));
                bytes = reader.ReadBytes((int)(file.Length - file.Position));
            }
            // when it was last used, which decides what goes first
            var now = DateTime.UtcNow;
            if (now - File.GetLastWriteTimeUtc(path) > _markEvery) File.SetLastWriteTimeUtc(path, now);
        } catch (Exception e) when (e is IOException or UnauthorizedAccessException) {
            // gone or held meanwhile; what was read whole before that is still good
        }
        return bytes != null && info != null;
    }

    public void Set(string key, byte[] bytes, string info) {
        ArgumentNullException.ThrowIfNull(bytes);
        ArgumentNullException.ThrowIfNull(info);
        var infoBytes = Encoding.UTF8.GetBytes(info);
        if (_headerBytes + infoBytes.LongLength + bytes.LongLength > maxBytes) return;
        lock (_writeLock) {
            var part = Path.Combine(_folder, Guid.NewGuid().ToString("N") + _partExtension);
            try {
                Directory.CreateDirectory(_folder);
                using (var writer = new BinaryWriter(new FileStream(part, FileMode.CreateNew, FileAccess.Write))) {
                    writer.Write(_version);
                    writer.Write(DateTime.UtcNow.Ticks);
                    writer.Write(infoBytes.Length);
                    writer.Write(infoBytes);
                    writer.Write(bytes);
                }
                File.Move(part, pathOf(key), overwrite: true);
            } catch (Exception e) when (e is IOException or UnauthorizedAccessException) {
                tryDelete(part);
                return;
            }
            trim();
        }
    }

    public void ClearAll() {
        lock (_writeLock) foreach (var file in files()) tryDelete(file.FullName);
    }

    public void Dispose() { }

    // looked up afresh each time, as another process may share the folder; there is one for every paid call only
    void trim() {
        var now = DateTime.UtcNow;
        long total = 0;
        foreach (var file in files().OrderByDescending(f => f.LastWriteTimeUtc)) {
            var unused = now - file.LastWriteTimeUtc;
            // a part a day old is what a process that ended in the middle left
            if (file.Extension == _partExtension ? unused > TimeSpan.FromDays(1) : unused > _maxAge || (total += file.Length) > maxBytes) tryDelete(file.FullName);
        }
    }

    FileInfo[] files() {
        try {
            return Directory.Exists(_folder) ? [.. new DirectoryInfo(_folder).GetFiles().Where(f => f.Extension is _extension or _partExtension)] : [];
        } catch (Exception e) when (e is IOException or UnauthorizedAccessException) {
            return [];
        }
    }

    string pathOf(string key) {
        ArgumentNullException.ThrowIfNull(key);
        return Path.Combine(_folder, Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(key))) + _extension);
    }

    static void tryDelete(string path) {
        try { File.Delete(path); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}

/// <summary>Kept in memory only, for as long as the process runs: the most recently used, up to <c>maxBytes</c> of them.</summary>
public sealed class MemoryServiceFileCache(long maxBytes = 64L * 1024 * 1024) : IServiceFileCache {
    readonly object _lock = new();
    readonly Cache<string, (byte[] Bytes, string Info)> _files = new(maxBytes);

    public bool TryGet(string key, [MaybeNullWhen(false)] out byte[] bytes, [MaybeNullWhen(false)] out string info) {
        bool found;
        lock (_lock) {
            found = _files.TryGet(key, out var file);
            (bytes, info) = found ? file : default;
        }
        return found;
    }

    public void Set(string key, byte[] bytes, string info) {
        ArgumentNullException.ThrowIfNull(bytes);
        ArgumentNullException.ThrowIfNull(info);
        if (bytes.LongLength > maxBytes) return;
        lock (_lock) _files.Set(key, (bytes, info), bytes.Length + (key.Length + info.Length) * 2 + 64);
    }

    public void ClearAll() {
        lock (_lock) _files.ClearAll_NotSize0();
    }

    public void Dispose() => ClearAll();
}
