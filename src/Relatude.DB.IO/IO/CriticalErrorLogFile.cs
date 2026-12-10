using System.Text;
namespace Relatude.DB.IO;

public static class CriticalErrorLogFile {
    public const string EntryStart = "#######START CRITICAL ERROR LOG########";
    public const string EntryEnd = "#######END CRITICAL ERROR LOG########";
    static readonly object _writeLock = new();

    public static void Append(IIOProvider io, DateTime utc, string description, string? details = null) => Append(io, utc, description, details, null);
    /// <param name="openWait">How long to wait for the file, or the storage, while it is held elsewhere; null for the storage's own wait.</param>
    public static void Append(IIOProvider io, DateTime utc, string description, string? details, TimeSpan? openWait) {
        var sb = new StringBuilder();
        sb.AppendLine();
        sb.AppendLine();
        sb.AppendLine(EntryStart);
        sb.AppendLine();
        sb.AppendLine(utc.ToString("o") + " ");
        sb.AppendLine(description);
        if (details != null) sb.AppendLine(details);
        sb.AppendLine();
        sb.AppendLine(EntryEnd);
        sb.AppendLine();
        sb.AppendLine();
        lock (_writeLock) {
            using var stream = openWait is TimeSpan wait ? io.OpenAppend(FileKeyUtility.CriticalErrorLogFileKey, wait) : io.OpenAppend(FileKeyUtility.CriticalErrorLogFileKey);
            stream.WriteUTF8StringNoLengthPrefix(sb.ToString());
        }
    }
}
