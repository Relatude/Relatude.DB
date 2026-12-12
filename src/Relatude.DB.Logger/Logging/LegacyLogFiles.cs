using Relatude.DB.IO;

namespace Relatude.DB.Logging;
/// <summary>
/// The builds from 23 August to 6 October 2026 kept the files of every log - entries, text copies,
/// statistics and their backup - directly in a folder named "log" (log/log.{key}....). Today every log has
/// a folder of its own below "logs", named after its key lowercased (<see cref="FileKeyUtility.Logger_FolderKey"/>),
/// and reads nothing else, so without a move a log would start over with empty statistics and no history.
/// A log moves its own files when it is created, before it reads any of them (see <see cref="Log"/>): only a
/// log knows which files are its own, and a log of a key no longer defined has nothing to read them.
/// </summary>
public static class LegacyLogFiles {
    /// <summary>
    /// Moves the files of the log <paramref name="logKey"/> from the old log folder (log/) into the folder of
    /// the log (logs/{key}/), each under the name the log opens it by: the statistics, whose name carries the key,
    /// get the spelling of <paramref name="logKey"/>, so storage that tells case apart finds them even when the
    /// definition spelled the key otherwise when they were written. A file is renamed where the provider can and
    /// otherwise copied, checked and deleted. Where the new place is taken by a file of the same size, an earlier
    /// move was interrupted between copy and delete, and the old file is deleted. One of another size is left
    /// where it is and said so: a log's history is never overwritten, and a file that cannot be moved never
    /// stops a log from starting. The old folder is deleted once nothing is left in it.
    /// </summary>
    /// <param name="io">The provider the log folders are in.</param>
    /// <param name="logKey">The key of the log, spelled as the log has it.</param>
    /// <param name="report">Told what was moved, and what could not be.</param>
    /// <returns>The number of files moved.</returns>
    public static int MoveIntoFolderOfLog(IIOProvider io, string logKey, Action<string>? report = null) {
        string[][] legacy;
        try {
            legacy = FileKeyUtility.Legacy_GetLogFolderLoggerFileKeys(io, logKey);
        } catch (Exception error) {
            report?.Invoke($"Could not look for files of the log \"{logKey}\" in the old log folder {FileKeyUtility.LegacyLogFolderName}/: {error.Message}");
            return 0;
        }
        if (legacy.Length == 0) return 0;
        var folder = FileKeyUtility.Logger_FolderKey(logKey);
        var moved = 0;
        foreach (var from in legacy) {
            if (move(io, from, [.. folder, fileNameFor(from.FileName(), logKey)], report)) moved++;
        }
        if (moved > 0) report?.Invoke($"Moved {moved} {(moved == 1 ? "file" : "files")} of the log \"{logKey}\" from {FileKeyUtility.LegacyLogFolderName}/ into {folder.AsKeyString()}/.");
        try {
            if (io.DeleteFolderIfEmpty([FileKeyUtility.LegacyLogFolderName]) && io.SupportsEmptyFolders) {
                report?.Invoke($"Deleted the old log folder {FileKeyUtility.LegacyLogFolderName}/, empty once its files were moved.");
            }
        } catch { } // a folder left behind is harmless
        return moved;
    }
    // The name the log opens the file by. The statistics and their backup carry the key as the log spells it, and
    // a definition may spell it otherwise today; the entries and text copies have their whole name lowercased, by
    // the older builds as by this one, and keep it.
    static string fileNameFor(string legacyFileName, string logKey) {
        string[] spelledAsTheLogDoes = [FileKeyUtility.Logger_GetStatistics(logKey).FileName(), FileKeyUtility.Logger_GetStatisticsBackUp(logKey).FileName()];
        foreach (var name in spelledAsTheLogDoes) {
            if (string.Equals(legacyFileName, name, StringComparison.OrdinalIgnoreCase)) return name;
        }
        return legacyFileName;
    }
    // One file to its new place; true when it was moved.
    static bool move(IIOProvider io, string[] from, string[] to, Action<string>? report) {
        try {
            if (io.Exists(to)) {
                if (io.GetFileSizeOrZeroIfUnknown(to) == io.GetFileSizeOrZeroIfUnknown(from)) {
                    // an earlier move copied it and stopped before it deleted the old one; finish it
                    io.DeleteFileIfItExists(from);
                    report?.Invoke($"Deleted {from.AsKeyString()}: already moved to {to.AsKeyString()}.");
                } else {
                    report?.Invoke($"Left {from.AsKeyString()} where it is: {to.AsKeyString()} already exists with another size. Move or delete one of them by hand.");
                }
                return false;
            }
            io.EnsureFolder(to[..^1]);
            if (io.CanRenameFile) {
                io.RenameFile(from, to);
            } else {
                io.CopyFile(io, from, to);
                if (io.GetFileSizeOrZeroIfUnknown(to) != io.GetFileSizeOrZeroIfUnknown(from))
                    throw new Exception("the copy does not have the size of the original");
                io.DeleteFileIfItExists(from);
            }
            return true;
        } catch (Exception error) {
            report?.Invoke($"Could not move {from.AsKeyString()} to {to.AsKeyString()}: {error.Message}");
            return false;
        }
    }
}
