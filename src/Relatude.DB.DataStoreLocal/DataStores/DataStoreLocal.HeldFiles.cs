using System.Collections.Concurrent;
using System.Text;
using Relatude.DB.Common;
using Relatude.DB.IO;
namespace Relatude.DB.DataStores;

// What an open says, in the critical log, of files it found held by another process, and the lines
// this process leaves in the process journal for whoever opens the database next.
public sealed partial class DataStoreLocal {
    readonly List<FileLockEvent> _heldFiles = [];
    int _closeNoted;
    // an open that fails on a held file is tried again by its host, minute after minute: each file is told of once an hour
    static readonly ConcurrentDictionary<string, DateTime> _failuresToldUtc = new(StringComparer.OrdinalIgnoreCase);
    static readonly TimeSpan failureToldEvery = TimeSpan.FromHours(1);

    IDisposable listenForHeldFiles() => FileOpenRetry.Listen(e => {
        if (e.Waiting) return;
        lock (_heldFiles) _heldFiles.Add(e);
    });

    void reportHeldFiles(string when, bool failed) {
        try {
            FileLockEvent[] events;
            lock (_heldFiles) {
                if (_heldFiles.Count == 0) return;
                events = [.. _heldFiles];
                _heldFiles.Clear();
            }
            if (failed) {
                var now = DateTime.UtcNow;
                events = [.. events.Where(e => !_failuresToldUtc.TryGetValue(e.Path, out var told) || now - told >= failureToldEvery)];
                if (events.Length == 0) return;
                foreach (var e in events) _failuresToldUtc[e.Path] = now;
            } else {
                foreach (var e in events) _failuresToldUtc.TryRemove(e.Path, out _);
            }
            var waited = TimeSpan.FromTicks(events.Sum(e => e.Waited.Ticks));
            var description = when + ", " + (events.Length == 1 ? "a file was" : events.Length + " files were") + " held by another process. "
                + (failed
                    ? "The open failed after waiting " + waited.TotalSeconds.ToString("0.0") + " s. While this lasts it is said here once an hour for each file. "
                    : "It went on after waiting " + waited.TotalSeconds.ToString("0.0") + " s in all, and no data was lost. ");
            var details = new StringBuilder();
            foreach (var e in events) details.AppendLine(e.Describe());
            details.AppendLine();
            details.AppendLine("This process: " + ProcessJournal.Self + ".");
            details.Append(journalOfOthers());
            logCriticalNote(description, details.ToString());
        } catch { }
    }

    /// <summary>What other processes last noted of this database, for the details of a critical log entry.</summary>
    string journalOfOthers() {
        var lines = ProcessJournal.TailOfOthers(_ioLog, 12);
        if (lines.Length == 0) return "No other process has noted anything of this database in its process journal." + Environment.NewLine;
        var sb = new StringBuilder();
        sb.AppendLine("What other processes last noted of this database (" + FileKeyUtility.ProcessJournalFileKey.AsKeyString() + "):");
        foreach (var line in lines) sb.AppendLine("  " + line);
        return sb.ToString();
    }

    void logCriticalNote(string description, string? details) {
        // a short wait: when the open failed, the storage may be the thing that is held
        try {
            using (FileOpenRetry.Unheard()) CriticalErrorLogFile.Append(_ioLog, DateTime.UtcNow, description, details, TimeSpan.FromSeconds(2));
        } catch { }
        if (_logger != null) Log(SystemLogEntryType.Error, description, details);
    }

    void noteInJournal(string what) => ProcessJournal.Append(_ioLog, what);
    /// <summary>Adds a line to the journal the next process to open this database reads when it finds its files held.</summary>
    public void NoteInProcessJournal(string what) => noteInJournal(what);
    /// <summary>The storage the database's log is in: where a process that finds it held asks for it.</summary>
    public IIOProvider LogStorage => _io;
}
