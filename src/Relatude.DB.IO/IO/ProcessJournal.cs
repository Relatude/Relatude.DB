using System.Diagnostics;
using Relatude.DB.Common;
namespace Relatude.DB.IO;

/// <summary>
/// A line per event in the life of a database in a process: opening, open, told to stop, closing, closed.
/// The next process reads it when it finds the database's files held, to say in the critical log what the
/// process before it was doing: whether it was told to stop, and whether it closed.
/// <para>Best effort throughout: a line that cannot be written is left out, never an error.</para>
/// </summary>
public static class ProcessJournal {
    const int trimAboveBytes = 256 * 1024;
    const int keepBytes = 64 * 1024;
    static readonly TimeSpan openWait = TimeSpan.FromSeconds(1);
    static readonly object _writeLock = new();

    /// <summary>This process as the journal names it.</summary>
    public static string Self { get; } = describeSelf();
    static string describeSelf() {
        var text = "pid " + Environment.ProcessId + " on " + Environment.MachineName;
        try {
            using var process = Process.GetCurrentProcess();
            text += ", started " + process.StartTime.ToUniversalTime().ToString("yyyy-MM-dd HH:mm:ss") + " UTC";
        } catch { }
        var instance = Environment.GetEnvironmentVariable("WEBSITE_INSTANCE_ID");
        if (!string.IsNullOrEmpty(instance)) text += ", instance " + (instance.Length > 8 ? instance[..8] : instance);
        return text;
    }

    public static void Append(IIOProvider io, string what) {
        using var unheard = FileOpenRetry.Unheard();
        try {
            var line = DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm:ss.fff") + " UTC | " + Self + " | " + what.ReplaceLineEndings(" ") + "\n";
            lock (_writeLock) {
                var key = FileKeyUtility.ProcessJournalFileKey;
                if (io.GetFileSizeOrZeroIfUnknown(key) > trimAboveBytes) trim(io, key);
                using var stream = io.OpenAppend(key, openWait);
                stream.WriteUTF8StringNoLengthPrefix(line);
            }
        } catch { }
    }
    static void trim(IIOProvider io, string[] key) {
        var kept = string.Join("\n", read(io, key, keepBytes)) + "\n";
        io.DeleteFileIfItExists(key);
        using var stream = io.OpenAppend(key, openWait);
        stream.WriteUTF8StringNoLengthPrefix(kept);
    }
    // whole lines of the last bytes of the file
    static string[] read(IIOProvider io, string[] key, int lastBytes) {
        var size = io.GetFileSizeOrZeroIfUnknown(key);
        if (size == 0) return [];
        var from = Math.Max(0, size - lastBytes);
        using var stream = io.OpenRead(key, from, openWait);
        var text = stream.ReadUTF8StringNoLengthPrefix((int)(stream.Length - from));
        var lines = text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return from > 0 && lines.Length > 0 ? lines[1..] : lines; // the first may be cut
    }

    /// <summary>The last lines other processes wrote, oldest first.</summary>
    public static string[] TailOfOthers(IIOProvider io, int lines) {
        using var unheard = FileOpenRetry.Unheard();
        try {
            var self = "| " + Self + " |";
            return [.. read(io, FileKeyUtility.ProcessJournalFileKey, keepBytes).Where(l => !l.Contains(self)).TakeLast(lines)];
        } catch {
            return [];
        }
    }
    /// <summary>The last lines of the journal, oldest first.</summary>
    public static string[] Tail(IIOProvider io, int lines) {
        using var unheard = FileOpenRetry.Unheard();
        try {
            return [.. read(io, FileKeyUtility.ProcessJournalFileKey, keepBytes).TakeLast(lines)];
        } catch {
            return [];
        }
    }
}
