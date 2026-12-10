using System.Diagnostics;
using Relatude.DB.Common;
using Relatude.DB.Datastores.Indexes.BTreeIndex;
using Relatude.DB.IO;

namespace Relatude.DB.DataStores.Indexes.KvStore;

/// <summary>How a native KV engine opens its file.</summary>
public sealed class NativeKvOpenOptions {
    /// <summary>Whether bulk write-outs may go through a memory-mapped view of the file. Off for a file on a
    /// network share, where the file server can keep a mapped file held after the process is gone.</summary>
    public bool MemoryMap { get; init; } = true;
    /// <summary>Said in the log when memory mapping is off: why.</summary>
    public string? MemoryMapNote { get; init; }
    /// <summary>
    /// How long to wait for a file another process holds before starting a new, empty file beside it, which the
    /// store fills from the log. For an opener that holds the database's log already: nothing that runs the
    /// database can be using the file then. Null waits as any file open does, and fails when the wait is over.
    /// </summary>
    public TimeSpan? ReplaceHeldFileAfter { get; init; }

    /// <summary>How long an opener that holds the log waits for a held file before it starts a new one.</summary>
    public static TimeSpan HeldFileWait { get; set; } = TimeSpan.FromSeconds(3);

    static readonly AsyncLocal<(MemoryMapMode Mode, bool HoldsLog)?> _ambient = new();
    /// <summary>
    /// What engines made until the answer is disposed open with when given no options of their own: a database
    /// sets it around the making of its engines, whoever makes them.
    /// </summary>
    public static IDisposable Within(MemoryMapMode mode, bool holdsLog) {
        var before = _ambient.Value;
        _ambient.Value = (mode, holdsLog);
        return new Scope(before);
    }
    sealed class Scope((MemoryMapMode, bool)? before) : IDisposable {
        public void Dispose() => _ambient.Value = before;
    }

    /// <summary>The options for a file in <paramref name="folderPath"/>, as the database being opened asks, else mapping by Auto and waiting for a held file.</summary>
    public static NativeKvOpenOptions For(string? folderPath) {
        var (mode, holdsLog) = _ambient.Value ?? (MemoryMapMode.Auto, false);
        return For(folderPath, mode, holdsLog);
    }
    public static NativeKvOpenOptions For(string? folderPath, MemoryMapMode mode, bool holdsLog) {
        var map = true;
        string? note = null;
        if (mode == MemoryMapMode.Off) {
            map = false;
            note = "memory mapping is turned off in the settings";
        } else if (mode == MemoryMapMode.Auto && folderPath != null && NetworkStorage.IsNetworkPath(folderPath, out var why)) {
            map = false;
            note = why + ", where a mapped file can stay held after its process is gone";
        }
        return new() { MemoryMap = map, MemoryMapNote = note, ReplaceHeldFileAfter = holdsLog ? HeldFileWait : null };
    }
}

/// <summary>
/// Opens a native KV file whose content is derived from the log. A file that cannot be read, or
/// one an index flagged with <see cref="MarkCorrupt"/>, is set aside and replaced by an empty one,
/// which the store then fills by replaying the log - instead of failing every open of the database.
/// A file another process holds is, when the opener asks for it, left where it is and a new generation
/// of it started beside it ("nativekv.2.db"); the highest generation is the one in use, and the older
/// ones are deleted by the first open that finds them let go of.
/// </summary>
internal static class NativeKvFileRecovery {
    public static BPlusTreeStorageEngine Open(string? filePath, BPlusTreeEngineOptions options, string engineName, out string? notice)
        => Open(filePath, options, engineName, null, out notice, out _);

    /// <param name="openedPath">The file opened: <paramref name="filePath"/>, or a later generation of it.</param>
    public static BPlusTreeStorageEngine Open(string? filePath, BPlusTreeEngineOptions options, string engineName, NativeKvOpenOptions? open,
        out string? notice, out string? openedPath) {
        notice = null;
        openedPath = filePath;
        if (filePath == null) return new BPlusTreeStorageEngine(null, options);
        if (open != null) options = with(options, memoryMap: open.MemoryMap);
        var folder = Path.GetDirectoryName(filePath)!;
        var baseName = Path.GetFileName(filePath);
        var generation = latestGeneration(folder, baseName);
        var path = Path.Combine(folder, FileKeyUtility.IndexEngine_GenerationFileKey(baseName, generation));
        openedPath = path;
        BPlusTreeStorageEngine engine;
        if (open?.ReplaceHeldFileAfter is { } wait) {
            engine = openOrReplaceHeld(path, options, engineName, wait, folder, baseName, generation, ref notice, ref openedPath);
        } else {
            engine = openOrDiscardCorrupt(path, options, engineName, ref notice);
        }
        deleteOlderGenerations(folder, baseName, FileKeyUtility.IndexEngine_GenerationOf(Path.GetFileName(openedPath), baseName));
        return engine;
    }

    static BPlusTreeStorageEngine openOrReplaceHeld(string path, BPlusTreeEngineOptions options, string engineName, TimeSpan wait,
        string folder, string baseName, int generation, ref string? notice, ref string? openedPath) {
        var oneAttempt = with(options, lockTimeout: TimeSpan.Zero);
        var sw = Stopwatch.StartNew();
        var metUtc = DateTime.UtcNow;
        var attempts = 0;
        string? holders = null;
        while (true) {
            attempts++;
            try {
                var engine = openOrDiscardCorrupt(path, oneAttempt, engineName, ref notice);
                if (attempts > 1) {
                    FileOpenRetry.Report(new FileLockEvent(path, metUtc, sw.Elapsed, attempts, true, holders, "The file is in use by another process."));
                }
                return engine;
            } catch (Exception e) when (FileOpenRetry.IsSharingViolation(e)) {
                if (attempts == 1) {
                    FileOpenRetry.ReleaseUnreachableHandles();
                    metUtc = DateTime.UtcNow;
                    holders = FileLockHolders.Describe(path);
                }
                if (sw.Elapsed < wait) {
                    Thread.Sleep(Retry.DelayAfter(attempts));
                    continue;
                }
                // the next generation that can be opened: one left by an open that got no further is taken over
                for (var next = generation + 1; ; next++) {
                    var nextPath = Path.Combine(folder, FileKeyUtility.IndexEngine_GenerationFileKey(baseName, next));
                    try {
                        var engine = new BPlusTreeStorageEngine(nextPath, oneAttempt);
                        openedPath = nextPath;
                        notice = engineName + " started a new file, " + Path.GetFileName(nextPath) + ", because \"" + path + "\" was held by another process: "
                            + "found held at " + metUtc.ToString("yyyy-MM-dd HH:mm:ss") + " UTC and still held " + sw.Elapsed.TotalSeconds.ToString("0.0")
                            + " s and " + attempts + " attempt(s) later. " + (holders ?? "Who holds it could not be told here. ")
                            + "This process holds the database log, so no running database can be using the file: it is held by a process that "
                            + "is stopping or has stopped, or by the file server on behalf of one. The engine starts empty and is rebuilt from the "
                            + "log, which makes this open slower; no data is lost. The held file is deleted by a later open, once it is let go of. "
                            + "The file system said: " + e.Message;
                        return engine;
                    } catch (Exception inner) when (FileOpenRetry.IsSharingViolation(inner) && next < generation + 20) {
                    }
                }
            }
        }
    }

    static BPlusTreeStorageEngine openOrDiscardCorrupt(string filePath, BPlusTreeEngineOptions options, string engineName, ref string? notice) {
        var flagPath = flagPathFor(filePath);
        string cause;
        if (File.Exists(flagPath)) {
            cause = "an index found it inconsistent: " + readFlag(flagPath);
        } else {
            BPlusTreeStorageEngine? engine = null;
            try {
                engine = new BPlusTreeStorageEngine(filePath, options);
                engine.VerifyRoots();
                return engine;
            } catch (Exception e) {
                engine?.Dispose(); // whatever failed: an engine left open holds the file for the next open in this process
                if (!IsCorruption(e)) throw;
                cause = "it could not be read: " + e.GetType().Name + ": " + e.Message;
            }
        }
        var copyPath = Path.Combine(Path.GetDirectoryName(filePath)!, FileKeyUtility.IndexEngine_CorruptCopyFileKey(Path.GetFileName(filePath)));
        if (File.Exists(filePath)) FileOpenRetry.Replace(filePath, copyPath);
        if (File.Exists(flagPath)) File.Delete(flagPath);
        notice = engineName + " discarded its file because " + cause + " The file is kept as " + Path.GetFileName(copyPath)
            + "; the engine starts empty and is rebuilt from the log.";
        return new BPlusTreeStorageEngine(filePath, options);
    }

    static BPlusTreeEngineOptions with(BPlusTreeEngineOptions o, bool? memoryMap = null, TimeSpan? lockTimeout = null) => new() {
        PageCacheBytes = o.PageCacheBytes,
        ValueCacheEntries = o.ValueCacheEntries,
        PendingWriteBytes = o.PendingWriteBytes,
        FileLockTimeout = lockTimeout ?? o.FileLockTimeout,
        MemoryMap = memoryMap ?? o.MemoryMap,
    };

    static int latestGeneration(string folder, string baseName) {
        var latest = 1;
        try {
            foreach (var file in Directory.EnumerateFiles(folder)) {
                var generation = FileKeyUtility.IndexEngine_GenerationOf(Path.GetFileName(file), baseName);
                if (generation > latest) latest = generation;
            }
        } catch (DirectoryNotFoundException) { }
        return latest;
    }

    // best effort: one still held stays for the next open
    static void deleteOlderGenerations(string folder, string baseName, int current) {
        if (current <= 1) return;
        try {
            foreach (var file in Directory.EnumerateFiles(folder)) {
                var name = Path.GetFileName(file);
                var engineFile = name;
                foreach (var suffix in new[] { FileKeyUtility.IndexEngine_RebuildFlagFileKey(""), FileKeyUtility.IndexEngine_CorruptCopyFileKey("") }) {
                    if (name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)) engineFile = name[..^suffix.Length];
                }
                var generation = FileKeyUtility.IndexEngine_GenerationOf(engineFile, baseName);
                if (generation == 0 || generation >= current) continue;
                try { File.Delete(file); } catch { }
            }
        } catch { }
    }

    public static void MarkCorrupt(string? filePath, string reason) {
        if (filePath == null) return;
        try {
            File.WriteAllText(flagPathFor(filePath), DateTime.UtcNow.ToString("o") + " " + reason);
        } catch { } // best effort: the error that reported the corruption is thrown anyway
    }

    public static void ClearCorruptFlag(string? filePath) {
        if (filePath == null) return;
        try {
            var flagPath = flagPathFor(filePath);
            if (File.Exists(flagPath)) File.Delete(flagPath);
        } catch { }
    }

    static string flagPathFor(string filePath) => Path.Combine(Path.GetDirectoryName(filePath)!, FileKeyUtility.IndexEngine_RebuildFlagFileKey(Path.GetFileName(filePath)));

    static string readFlag(string flagPath) {
        try { return File.ReadAllText(flagPath).Trim(); } catch { return "(the reason could not be read)"; }
    }

    // a lock or an unreachable disk is not corruption: a rebuild would only hide it (see FileOpenRetry)
    internal static bool IsCorruption(Exception e) => e is InvalidDataException or ArgumentException or IndexOutOfRangeException or OverflowException or EndOfStreamException;
}
