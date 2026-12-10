using System.Diagnostics.CodeAnalysis;

namespace Relatude.DB.IO;
// thread-safe interface for IO operations.
/// <summary>
/// Thread safe interface for IO operations. Implementations should ensure that multiple threads can read/write/delete files concurrently without causing data corruption or inconsistent states. This involves using locks and synchronization mechanisms as needed.
/// A file key is a string array: each element is a folder name and the last element is the file name.
/// Listings (<see cref="FileMeta.Key"/>) carry the same key joined with '/' for display and matching;
/// use <see cref="FileKeyExtensions.SplitKey"/> to turn one back into a path.
/// </summary>
public interface IIOProvider {
    IReadStream OpenRead(string[] path, long position);
    IAppendStream OpenAppend(string[] path);
    /// <summary>As <see cref="OpenRead(string[], long)"/>, waiting at most <paramref name="openWait"/> while another
    /// process or stream holds the file (zero: one attempt). For callers that would rather fail than wait, such as the
    /// logs, which open their files holding a lock others are waiting for.</summary>
    IReadStream OpenRead(string[] path, long position, TimeSpan openWait) => OpenRead(path, position);
    /// <summary>As <see cref="OpenAppend(string[])"/>, waiting at most <paramref name="openWait"/> while the file, or
    /// the storage, is held elsewhere (zero: one attempt).</summary>
    IAppendStream OpenAppend(string[] path, TimeSpan openWait) => OpenAppend(path);
    /// <summary>
    /// Writes a small text file in place of what was there, whatever lock another process holds on the storage:
    /// a note to that process, such as the request to hand the database over.
    /// </summary>
    void WriteNote(string[] path, string text) {
        DeleteFileIfItExists(path);
        using var stream = OpenAppend(path, TimeSpan.FromSeconds(1));
        stream.WriteUTF8StringNoLengthPrefix(text);
    }
    /// <summary>The note at the path, or null when there is none.</summary>
    string? ReadNote(string[] path) {
        var size = GetFileSizeOrZeroIfUnknown(path);
        if (size == 0 || size > 64 * 1024) return null;
        using var stream = OpenRead(path, 0, TimeSpan.Zero);
        return stream.ReadUTF8StringNoLengthPrefix((int)stream.Length);
    }
    bool Exists(string[] path);
    bool DoesNotExistOrIsEmpty(string[] path);
    void DeleteFileIfItExists(string[] path);
    FileMeta[] GetFiles();
    /// <summary>What <see cref="GetFiles()"/> lists, narrowed to the files at any depth below
    /// <paramref name="folder"/> (all of it for an empty path). Blob storage overrides it to list only that
    /// folder: there, <see cref="GetFiles()"/> is the whole container.</summary>
    FileMeta[] GetFiles(string[] folder) {
        if (folder.Length == 0) return GetFiles();
        var prefix = folder.AsKeyString() + FileKeyExtensions.KeyDelimiter;
        return [.. GetFiles().Where(f => f.Key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))];
    }
    /// <summary>As <see cref="GetFiles(string[])"/>, or only the files directly in the folder when not
    /// <paramref name="recursive"/>: on blob storage that leaves out everything below it unlisted.</summary>
    FileMeta[] GetFiles(string[] folder, bool recursive) {
        var files = GetFiles(folder);
        return recursive ? files : [.. files.Where(f => f.KeyOf().Length == folder.Length + 1)];
    }
    long GetFileSizeOrZeroIfUnknown(string[] path);
    bool CanRenameFile { get; }
    void RenameFile(string[] path, string[] newPath);
    /// <summary>Whether <see cref="RenameFolder"/> is supported. Providers that cannot move a whole
    /// folder in one operation (blob storage) return false and throw from RenameFolder.</summary>
    bool CanRenameFolder { get; }
    /// <summary>Moves the folder and everything below it to the new path. The new path must not
    /// exist yet and no file below the folder may have an open stream.</summary>
    void RenameFolder(string[] path, string[] newPath);
    /// <summary>Whether a folder exists on its own. Providers with virtual folders (memory, blob
    /// storage) only have a folder while it holds a file: <see cref="EnsureFolder"/> is a no-op
    /// there and an empty folder disappears from listings.</summary>
    bool SupportsEmptyFolders { get; }
    /// <summary>Whether <see cref="TruncateFile"/> is supported. Providers that cannot shorten a
    /// file in place (e.g. append-only blob storage) return false and throw from TruncateFile.</summary>
    bool CanTruncate { get; }
    /// <summary>Shortens the file to exactly <paramref name="newLength"/> bytes, discarding the
    /// rest. The file must exist, have no open streams, and be at least that long already.</summary>
    void TruncateFile(string[] path, long newLength);
    void CloseAllOpenStreams();
    bool TryGetLocalFilePath(string[] path, [MaybeNullWhen(false)] out string localFilePath);
    bool TryGetLocalFolderPath(string[] path, [MaybeNullWhen(false)] out string localFolderPath);
    bool TryMoveIfSameDrive(string fromLocalFilePath, string[] destination);
    /// <summary>Deletes the folder and EVERYTHING below it.</summary>
    void DeleteFolderIfItExists(string[] path);
    /// <summary>Deletes the folder only if nothing is in it, as one step with respect to this provider's
    /// other operations - so unlike the recursive <see cref="DeleteFolderIfItExists"/>, a file written
    /// into the folder since it was last listed is never lost. Returns whether the folder is gone
    /// afterwards (also when it did not exist); the storage root is never deleted. Providers with
    /// virtual folders (<see cref="SupportsEmptyFolders"/> false) delete nothing, as their folders go
    /// with their last file: they only report whether anything is left below it.</summary>
    bool DeleteFolderIfEmpty(string[] path);
    void EnsureFolder(string[] path);
    /// <summary>The folder at the given path (the storage root for an empty path): its files (when
    /// <paramref name="withFiles"/>) and its subfolders, one level deep unless <paramref name="recursive"/>.
    /// File keys are folder qualified, so they can be passed straight back to the file operations.</summary>
    Task<FolderMeta> GetFolderAsync(string[] path, bool recursive, bool withFiles);
    IOCounters Counters => default;
    Task<IOBenchmarkReport> BenchmarkPerformanceAsync(int testDurationInMs = 5000, IProgress<IOBenchmarkProgress>? progress = null, CancellationToken cancellationToken = default)
        => IOBenchmark.RunAsync(this, new IOBenchmarkOptions { Kind = GetType().Name }, testDurationInMs, progress, cancellationToken);
}
/// <summary>Helpers for the string array file keys and their joined ('/'-separated) listing form.</summary>
public static class FileKeyExtensions {
    public const char KeyDelimiter = '/';
    /// <summary>The listing/display form of a key: its segments joined with '/'.</summary>
    public static string AsKeyString(this string[] path) => string.Join(KeyDelimiter, path);
    /// <summary>Splits a joined listing key back into a path array.</summary>
    public static string[] SplitKey(this string key) => key.Split(KeyDelimiter, StringSplitOptions.RemoveEmptyEntries);
    /// <summary>The file name part of a key: its last segment.</summary>
    public static string FileName(this string[] path) => path[^1];
    public static bool IsSameKey(this string[]? path, string[]? other) {
        if (ReferenceEquals(path, other)) return true;
        if (path == null || other == null) return false;
        return path.AsSpan().SequenceEqual(other, StringComparer.OrdinalIgnoreCase);
    }
    /// <summary>Whether the key matches the pattern: same number of segments, each segment matching
    /// the corresponding pattern segment's wildcard.</summary>
    public static bool MatchesPattern(this string[] key, string[] pattern) {
        if (key.Length != pattern.Length) return false;
        for (int i = 0; i < key.Length; i++) {
            if (!key[i].MatchesWildcard(pattern[i])) return false;
        }
        return true;
    }
    public static string[] KeyOf(this FileMeta meta) => meta.Key.SplitKey();
}
public static class IIOProviderExtensions {
    public static async Task<FolderMeta[]> GetFoldersAsync(this IIOProvider io, string[] path, bool recursive, bool withFiles) {
        return (await io.GetFolderAsync(path, recursive, withFiles)).SubFolders;
    }
    /// <summary>The keys of all listed files matching the pattern, segment by segment (see
    /// <see cref="FileKeyExtensions.MatchesPattern"/>), ordered by their joined form.</summary>
    public static List<string[]> Search(this IIOProvider io, string[] wildcardPattern) => [.. io.SearchFiles(wildcardPattern).Select(f => f.KeyOf())];
    /// <summary>As <see cref="Search"/>, with what the listing says of each file: its size needs no request of its own.</summary>
    public static List<FileMeta> SearchFiles(this IIOProvider io, string[] wildcardPattern) {
        var folder = LiteralFolderOf(wildcardPattern);
        // a match has as many segments as the pattern, so with only the file name left to match it lies directly in the folder
        var recursive = folder.Length < wildcardPattern.Length - 1;
        return io.GetFiles(folder, recursive).Where(f => f.KeyOf().MatchesPattern(wildcardPattern)).OrderBy(f => f.KeyOf().AsKeyString()).ToList();
    }
    /// <summary>The leading folders of a pattern that hold no wildcard, which every match lies below.</summary>
    public static string[] LiteralFolderOf(string[] wildcardPattern) {
        var count = 0;
        // a trailing dot is a wildcard of its own to MatchesWildcard (Windows style)
        while (count < wildcardPattern.Length - 1 && wildcardPattern[count].IndexOfAny(['*', '?']) < 0 && !wildcardPattern[count].EndsWith('.')) count++;
        return wildcardPattern[..count];
    }
    public static string ReadString(this IIOProvider io, string[] path, string? fallback = null) {
        if (io.GetFileSizeOrZeroIfUnknown(path) == 0) return fallback ?? string.Empty;
        using var stream = io.OpenRead(path, 0);
        return stream.ReadString();
    }
    public static void WriteString(this IIOProvider io, string[] path, string content) {
        io.DeleteFileIfItExists(path);
        using var stream = io.OpenAppend(path);
        stream.WriteString(content);
    }
    public static byte[] ReadAllBytes(this IIOProvider io, string[] path) {
        using var stream = io.OpenRead(path, 0);
        return stream.Read((int)stream.Length);
    }
    public static void WriteAllBytes(this IIOProvider io, string[] path, byte[] content) {
        io.DeleteFileIfItExists(path);
        using var stream = io.OpenAppend(path);
        stream.Append(content);
    }
    public static string ReadAllTextUTF8(this IIOProvider io, string[] path) {
        using var stream = io.OpenRead(path, 0);
        return stream.ReadUTF8StringNoLengthPrefix((int)stream.Length);
    }
    public static void WriteAllTextUTF8(this IIOProvider io, string[] path, string content) {
        io.DeleteFileIfItExists(path);
        using var stream = io.OpenAppend(path);
        stream.WriteUTF8StringNoLengthPrefix(content);
    }
    public static bool DoesNotExistsOrIsEmpty(this IIOProvider io, string[] path) {
        return io.GetFileSizeOrZeroIfUnknown(path) == 0;
    }
    public static bool ExistsAndIsNotEmpty(this IIOProvider io, string[] path) {
        return io.GetFileSizeOrZeroIfUnknown(path) > 0;
    }
    public static void CopyIfItExistsAndOverwrite(this IIOProvider io, string[] pathSource, string[] pathDest) {
        if (io.DoesNotExistOrIsEmpty(pathSource)) return;
        io.DeleteFileIfItExists(pathDest);
        using var readStream = io.OpenRead(pathSource, 0);
        using var writeStream = io.OpenAppend(pathDest);
        if (readStream.Length > 1024 * 1024 * 100) { // max 100 mb this method
            throw new Exception("File too big to copy. ");
        }
        writeStream.Append(readStream.Read((int)readStream.Length));
    }
    public static string EnsureDirectorySeparatorChar(this string path1) {
        var delimiter = Path.DirectorySeparatorChar;
        var otherDelimiter = delimiter == '/' ? '\\' : '/';
        return path1.Replace(otherDelimiter, delimiter);
    }
    public static bool VerifyPathIsUnderThis(this string pathToVerify, string rootPath) {
        try {
            var fullRoot = Path.GetFullPath(rootPath);
            var fullPathToVerify = Path.GetFullPath(pathToVerify);
            return fullPathToVerify.StartsWith(fullRoot, StringComparison.InvariantCultureIgnoreCase);
        } catch { return false; }
    }
    public static string SuperPathCombine(this string path1, string? path2) {
        if (path2 == null) return path1;
        var delimiter = Path.DirectorySeparatorChar;
        var otherDelimiter = delimiter == '/' ? '\\' : '/';
        path1 = path1.Replace(otherDelimiter, delimiter);
        path2 = path2.Replace(otherDelimiter, delimiter);
        while (path1.EndsWith(delimiter)) path1 = path1.Substring(0, path1.Length - 1);
        while (path2.StartsWith(delimiter)) path2 = path2.Substring(1);
        if (path1.Length == 0) return path2;
        if (path2.Length == 0) return path1;
        return path1 + delimiter + path2;
    }
    public static void CopyFile(this IIOProvider io, string[] fromPath, string[] toPath) {
        if (!io.DoesNotExistsOrIsEmpty(toPath)) throw new Exception("File already exists");
        using var fromReader = io.OpenRead(fromPath, 0);
        using var toWriter = io.OpenAppend(toPath);
        using var readStream = ReadStreamWrapper.Wrap(fromReader);
        using var writeStream = new WriteStreamWrapper(toWriter);
        readStream.CopyTo(writeStream);
    }
    public static void CopyFile(this IIOProvider fromIo, IIOProvider toIo, string[] fromPath, string[] toPath) {
        if (!toIo.DoesNotExistsOrIsEmpty(toPath)) throw new Exception("File already exists");
        using var fromReader = fromIo.OpenRead(fromPath, 0);
        using var toWriter = toIo.OpenAppend(toPath);
        using var readStream = ReadStreamWrapper.Wrap(fromReader);
        using var writeStream = new WriteStreamWrapper(toWriter);
        readStream.CopyTo(writeStream);
    }
    public static void CopyFile(this IIOProvider fromIo, IIOProvider toIo, string[] fromPath, string[] toPath, Action<int> progress) {
        if (!toIo.DoesNotExistsOrIsEmpty(toPath)) throw new Exception("File already exists");
        using var fromReader = fromIo.OpenRead(fromPath, 0);
        using var toWriter = toIo.OpenAppend(toPath);
        using var readStream = ReadStreamWrapper.Wrap(fromReader);
        using var writeStream = new WriteStreamWrapper(toWriter);
        var totalLength = readStream.Length;
        var buffer = new byte[4 * 1024 * 1024]; // 4 MB buffer
        long totalBytesCopied = 0;
        int bytesRead;
        while ((bytesRead = readStream.Read(buffer, 0, buffer.Length)) > 0) {
            writeStream.Write(buffer, 0, bytesRead);
            totalBytesCopied += bytesRead;
            var progressPercent = (int)((totalBytesCopied * 100) / totalLength);
            progress(progressPercent);
        }
    }
}
