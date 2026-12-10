using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using Relatude.DB.Common;
using Relatude.DB.DataStores;
using Relatude.DB.IO;
namespace Relatude.DB.NodeServer;

/// <summary>What a process that finds a database held asks of the process holding it.</summary>
public sealed record HandoverRequest(Guid Id, DateTime RequestedUtc, string By, string HeldFile) {
    public string Write() => "id: " + Id + "\nrequested: " + RequestedUtc.ToString("o", CultureInfo.InvariantCulture) + "\nby: " + By + "\nfile: " + HeldFile + "\n";
    public static HandoverRequest? Read(string? text) {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)) {
            var colon = line.IndexOf(": ", StringComparison.Ordinal);
            if (colon > 0) values[line[..colon]] = line[(colon + 2)..];
        }
        if (!values.TryGetValue("id", out var id) || !Guid.TryParse(id, out var guid)) return null;
        if (!values.TryGetValue("requested", out var requested)
            || !DateTime.TryParse(requested, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var utc)) return null;
        if (!values.TryGetValue("by", out var by)) return null;
        return new(guid, utc.ToUniversalTime(), by, values.GetValueOrDefault("file", ""));
    }
}

// The newest process is the one that has a database. A process that finds one held by another process leaves a
// request beside its log (FileKeyUtility.HandoverRequestFileKey), and the process holding the database, which looks
// for one every couple of seconds, flushes and closes it. For a host that starts the new process before it has
// stopped the old one: the old one would otherwise hold the files for as long as the host lets it live.
public partial class RelatudeDBServer {

    sealed class Handover {
        public DateTime? AskedUtc;      // during the open under way
        public DateTime LastAskedUtc;
        public DateTime OpenedUtc;
        public DateTime? TookOverUtc;
        public Guid LastRequestSeen;
    }

    /// <summary>How often a process looks for a request to hand over the databases it has open.</summary>
    public static TimeSpan HandoverPollInterval { get; set; } = TimeSpan.FromSeconds(2);
    // each look is a request to the storage service there
    const int _remoteStoragePollEvery = 3;
    /// <summary>For this long after taking a database over, a process refuses to hand it over in turn.</summary>
    public static TimeSpan HandoverRefusalPeriod { get; set; } = TimeSpan.FromMinutes(2);
    static readonly TimeSpan handoverRequestFreshFor = TimeSpan.FromMinutes(2);
    static readonly TimeSpan handoverAskEvery = TimeSpan.FromSeconds(10);

    readonly ConcurrentDictionary<Guid, Handover> _handovers = new();
    // who asks, and who is asked: this server of this process
    readonly string _handoverSelf = ProcessJournal.Self + ", server " + Guid.NewGuid().ToString("N")[..6];
    readonly object _handoverTimerLock = new();
    Timer? _handoverTimer;
    int _handoverPolling;
    long _handoverTicks;

    Handover handoverOf(NodeStoreContainer container) => _handovers.GetOrAdd(container.Settings.Id, _ => new());

    /// <summary>
    /// While the answer is not disposed, a file the opening thread finds held by another process makes this process
    /// ask for the database. Around every open of a container.
    /// </summary>
    internal IDisposable AskForHandoverWhileOpening(NodeStoreContainer container) {
        handoverOf(container).AskedUtc = null;
        return FileOpenRetry.Listen(e => {
            if (e.Waiting) askForHandover(container, e);
        });
    }

    /// <summary>How long an open waits for the process holding the log to answer a request, before it goes on to open as it would without one.</summary>
    public static TimeSpan HandoverAnswerWait { get; set; } = TimeSpan.FromSeconds(15);

    /// <summary>
    /// Before anything of the database is opened: when another process holds its log, asks for the database and
    /// waits a while for the log to be let go of, so the open that follows finds every file free.
    /// </summary>
    internal void TakeOverIfHeld(NodeStoreContainer container) {
        try {
            if (!Settings.HandOverToNewerProcess || IsShuttingDown) return;
            var io = GetOrNullIO(container.Settings.IoDatabase);
            if (io == null || io is IOProviderMemory) return;
            var key = FileKeyUtility.WAL_GetLatestFileKey(io);
            if (!io.Exists(key)) return;
            var path = io.TryGetLocalFilePath(key, out var local) ? local : key.AsKeyString();
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var pause = io is IOProviderDisk ? 100 : 500;
            using var unheard = FileOpenRetry.Unheard();
            while (!IsShuttingDown) {
                try {
                    using (io.OpenAppend(key, TimeSpan.Zero)) { }
                    return;
                } catch (Exception err) when (FileOpenRetry.IsSharingViolation(err)) {
                    if (sw.Elapsed > HandoverAnswerWait) {
                        Log("The process holding \"" + nameOf(container) + "\" did not hand it over within " + seconds(sw.Elapsed) + ", opening it as it is.");
                        return;
                    }
                    askForHandover(container, new FileLockEvent(path, DateTime.UtcNow, TimeSpan.Zero, 1, false, FileLockHolders.Describe(path), err.Message, Waiting: true));
                }
                Thread.Sleep(pause);
            }
        } catch (Exception err) {
            Log("Could not see whether \"" + nameOf(container) + "\" is held by another process: " + err.Message);
        }
    }

    void askForHandover(NodeStoreContainer container, FileLockEvent held) {
        try {
            if (!Settings.HandOverToNewerProcess || IsShuttingDown) return;
            var io = GetOrNullIO(container.Settings.IoDatabase);
            if (io == null) return;
            var state = handoverOf(container);
            var now = DateTime.UtcNow;
            if (now - state.LastAskedUtc < handoverAskEvery) return;
            state.LastAskedUtc = now;
            var request = new HandoverRequest(Guid.NewGuid(), now, _handoverSelf, held.Path);
            using (FileOpenRetry.Unheard()) io.WriteNote(FileKeyUtility.HandoverRequestFileKey, request.Write());
            state.AskedUtc ??= now;
            Log("\"" + nameOf(container) + "\" is held by another process (\"" + held.Path + "\"): asked it to hand the database over. " + held.Holders);
            if (tryGetLogIO(container, out var ioLog)) ProcessJournal.Append(ioLog, "asked the process holding the database to hand it over");
        } catch (Exception err) {
            Log("Could not ask the process holding \"" + nameOf(container) + "\" to hand it over: " + err.Message);
        }
    }

    /// <summary>The container has opened: requests from before are not for this process, and it starts looking for new ones.</summary>
    internal void OnOpenedForHandover(NodeStoreContainer container) {
        try {
            var state = handoverOf(container);
            var io = GetOrNullIO(container.Settings.IoDatabase);
            try { io?.DeleteFileIfItExists(FileKeyUtility.HandoverRequestFileKey); } catch { }
            var now = DateTime.UtcNow;
            state.OpenedUtc = now;
            if (state.AskedUtc is DateTime asked) {
                state.TookOverUtc = now;
                state.AskedUtc = null;
                writeRecoveryLog([container.Settings.Id], "\"" + nameOf(container) + "\" was held by another process when this process opened it. "
                    + "This process asked for it, and had it open " + seconds(now - asked) + " later.",
                    "This process: " + _handoverSelf + "." + Environment.NewLine + journalOfOthers(container)
                    + "A host that starts a new process before it has stopped the old one causes this at every restart; on Azure App Service the "
                    + "application setting WEBSITE_DISABLE_OVERLAPPED_RECYCLING=1 makes it stop the old one first. For the next "
                    + seconds(HandoverRefusalPeriod) + " this process refuses to hand the database over in turn.");
            }
            startHandoverTimer();
        } catch (Exception err) {
            Log("Handover: " + err.Message);
        }
    }

    string journalOfOthers(NodeStoreContainer container) {
        if (!tryGetLogIO(container, out var ioLog)) return "";
        var lines = ProcessJournal.TailOfOthers(ioLog, 12);
        if (lines.Length == 0) return "No other process has noted anything of this database in its process journal." + Environment.NewLine;
        var sb = new StringBuilder();
        sb.AppendLine("What other processes last noted of this database (" + FileKeyUtility.ProcessJournalFileKey.AsKeyString() + "):");
        foreach (var line in lines) sb.AppendLine("  " + line);
        return sb.ToString();
    }

    void startHandoverTimer() {
        lock (_handoverTimerLock) {
            if (IsShuttingDown) return;
            _handoverTimer ??= new Timer(_ => pollHandoverRequests(), null, HandoverPollInterval, HandoverPollInterval);
        }
    }
    void stopHandoverTimer() {
        lock (_handoverTimerLock) {
            _handoverTimer?.Dispose();
            _handoverTimer = null;
        }
    }

    void pollHandoverRequests() {
        if (Interlocked.Exchange(ref _handoverPolling, 1) == 1) return; // the look before this one is still under way
        try {
            if (IsShuttingDown || !Settings.HandOverToNewerProcess) return;
            var tick = Interlocked.Increment(ref _handoverTicks);
            foreach (var container in GetContainers()) {
                try {
                    if (!container.IsOpen()) continue;
                    var io = GetOrNullIO(container.Settings.IoDatabase);
                    if (io == null) continue;
                    if (io is not IOProviderDisk and not IOProviderMemory && tick % _remoteStoragePollEvery != 0) continue;
                    HandoverRequest? request;
                    using (FileOpenRetry.Unheard()) request = HandoverRequest.Read(io.ReadNote(FileKeyUtility.HandoverRequestFileKey));
                    if (request != null) answerHandoverRequest(container, request);
                } catch { } // a request half written, or a storage that did not answer: the next look reads it
            }
        } finally {
            Volatile.Write(ref _handoverPolling, 0);
        }
    }

    void answerHandoverRequest(NodeStoreContainer container, HandoverRequest request) {
        var state = handoverOf(container);
        if (request.Id == state.LastRequestSeen) return;
        if (request.By == _handoverSelf) return;
        var now = DateTime.UtcNow;
        // one from before this process had the database open was for the process before it
        if (request.RequestedUtc <= state.OpenedUtc || now - request.RequestedUtc > handoverRequestFreshFor) {
            state.LastRequestSeen = request.Id;
            return;
        }
        var id = container.Settings.Id;
        var name = nameOf(container);
        var details = "Asked by: " + request.By + Environment.NewLine + "Asked at: " + timeOfDay(request.RequestedUtc) + Environment.NewLine
            + "The file it found held: " + request.HeldFile + Environment.NewLine + "This process: " + _handoverSelf + ".";
        if (state.TookOverUtc is DateTime tookOver && now - tookOver < HandoverRefusalPeriod) {
            state.LastRequestSeen = request.Id;
            writeRecoveryLog([id], "Another process asked this one to hand over \"" + name + "\", and was refused: this process took the database over "
                + seconds(now - tookOver) + " ago. Two instances of the application are running on the same database files, and only one of them "
                + "can have the database open. Run one instance, or give each its own storage.", details);
            return;
        }
        state.LastRequestSeen = request.Id;
        var reason = "\"" + name + "\" is handed over to a newer process, " + request.By + ", which found it held by this process and asked for it. "
            + "It is flushed and closed here and stays closed: this process no longer serves it.";
        // said before the close: what is written to the storage after it would take the storage's lock again
        writeRecoveryLog([id], reason,
            details + Environment.NewLine + "A host that starts a new process before it has stopped the old one causes this at every restart, and this "
            + "process is then the old one. Two instances of the application on the same database files cause it too: only one can have the "
            + "database open. Turn the server setting \"Hand over to a newer process\" off to have the newer process wait for this one to stop.");
        if (tryGetLogIO(container, out var ioLog)) ProcessJournal.Append(ioLog, "asked to hand the database over by " + request.By + ", closing it");
        var sw = System.Diagnostics.Stopwatch.StartNew();
        try {
            container.CloseIfOpen();
            Log("\"" + name + "\" handed over to " + request.By + ": flushed and closed in " + seconds(sw.Elapsed) + ".");
        } catch (Exception err) {
            Log("\"" + name + "\" could not be closed for " + request.By + ": " + err.Message);
        }
        container.StartUpException = new Exception(reason);
        container.StartUpExceptionDateTimeUTC = DateTime.UtcNow;
    }
}
