using Relatude.DB.Native;
using Relatude.DB.Web;
namespace Relatude.DB.DataStores;

public class SettingsLocal {

    public string? DefaultCultureCode { get; set; } = null;  // culture code if culture ID is Guid.Empty or Null
    public SystemGroupType DefaultReadAccess { get; set; } = SystemGroupType.Everyone;
    public SystemGroupType DefaultWriteAccess { get; set; } = SystemGroupType.Everyone;
    /// <summary>The file store new uploads go to when the code names none. Null means the implicit
    /// store: a MultiFile store on the database's own IO provider, created on demand.</summary>
    public Guid? DefaultFileStore { get; set; }
    public bool ThrowOnBadLogFile { get; set; } = false;
    public bool ThrowOnBadStateFile { get; set; } = false;

    public bool WriteSystemLogConsole { get; set; } = true;

    /// <summary>
    /// Which activity logs record, and which of them aggregate statistics. The logger starts with
    /// every log off, so this is what carries a log turned on in the admin UI across a restart.
    /// Written by the admin UI's Activity page ("Save and remember changes"); a log not listed stays off.
    /// </summary>
    public LogRecordingSettings[]? LogRecording { get; set; }
    /// <summary>Queries faster than this are left out of the query log. 0 records every query.</summary>
    public int MinQueryDurationMsBeforeLogging { get; set; } = 0;
    /// <summary>
    /// A query still running after this many seconds is stopped with a <see cref="TimeoutException"/>,
    /// at its next check - between batches of nodes read and rows evaluated. 0 sets no limit.
    /// </summary>
    public double MaxQueryDurationInSeconds { get; set; } = 0;
    /// <summary>
    /// A query that reads more nodes than this from the log file is noted in the system log as a warning,
    /// at most once a minute. 0 turns the warning off.
    /// </summary>
    public int WarnWhenQueryReadsNodesFromDisk { get; set; } = 100_000;

    public bool DoNotCacheMapperFile { get; set; } = false;
    public double NodeCacheSizeGb { get; set; } = 1;
    public double SetCacheSizeGb { get; set; } = 1;
    /// <summary>
    /// Where the per node state lives (guid/id map, node positions in the log, addresses, relations).
    /// Memory: resident collections, saved as one state file and rebuilt from the log when it is missing.
    /// Native: the built-in KV store on disk, committed with every transaction; memory use is
    /// <see cref="StateStoreMaxMemoryUsageInMb"/> instead of the node count. Changing it rebuilds the state from the log.
    /// </summary>
    public StateStoreEngine StateStore { get; set; } = StateStoreEngine.Memory;
    public int StateStoreMaxMemoryUsageInMb { get; set; } = 256;
    /// <summary>
    /// Whether the native index engine and state store write large batches through a memory-mapped view of
    /// their file. Auto maps on a local disk and not on a network share, where the file server can keep a
    /// mapped file held after the process is gone, so the next process cannot open it.
    /// </summary>
    public MemoryMapMode MemoryMapIndexFiles { get; set; } = MemoryMapMode.Auto;

    public bool FlushDiskOnEveryTransactionByDefault { get; set; } = false;
    public int ForceDiskFlushAfterActionCountLimit { get; set; } = 10000; // to reduce memory usage, but avoid flushing too often (latency)
    public bool DeepFlushDisk { get; set; } = false;
    public bool AutoFlushDiskInBackground { get; set; } = true;
    public double AutoFlushDiskIntervalInSeconds { get; set; } = 1;
    public bool DelayAutoDiskFlushIfBusy { get; set; } = true;
    public double MaxDelayAutoDiskFlushIfBusyInSeconds { get; set; } = 15;

    public int BusyThresholdActivitiesLast10Sec { get; set; } = 100;
    public int BusyThresholdQueriesLast10Sec { get; set; } = 1000;

    public bool AutoSaveIndexStates { get; set; } = true;
    public double AutoSaveIndexStatesIntervalInMinutes { get; set; } = 120;
    public int AutoSaveIndexStatesActionCountLowerLimit { get; set; } = 50000;
    public int AutoSaveIndexStatesActionCountUpperLimit { get; set; } = 200000;

    public bool AutoBackUp { get; set; } = false;
    // Copies kept per generation: the first backup of each of the last N hours, days, weeks, months and years.
    // The automatic backup runs once per period of the finest generation above 0 - hourly by default; with
    // NoHourlyBackUps = 0 no hourly backups are taken at all, only daily ones (weekly when NoDailyBackUps is 0
    // too, and so on). With all five at 0 there is no automatic backup. See Scheduler.backupCadence.
    public int NoHourlyBackUps { get; set; } = 10;
    public int NoDailyBackUps { get; set; } = 10;
    public int NoWeeklyBackUps { get; set; } = 4;
    public int NoMonthlyBackUps { get; set; } = 12;
    public int NoYearlyBackUps { get; set; } = 10;
    public bool TruncateBackups { get; set; } = false;

    public bool SecondaryBackupLog { get; set; } = false;

    public bool AutoTruncate { get; set; } = false; //true;
    public double AutoTruncateIntervalInMinutes { get; set; } = 240;
    public int AutoTruncateActionCountLowerLimit { get; set; } = 100000;
    public double AutoTruncateRedundantPercentageLimit { get; set; } = 50; // the share of the log a truncation would drop; due at this or the count above, 0 = off
    public bool AutoTruncateDeleteOldFileOnSuccess { get; set; } = false; //true;

    /// <summary>
    /// The change history: a time index of the log that the history reader keeps in the background, of every
    /// change made, by whom and when (see <see cref="LogHistorySettings"/>). Off by default.
    /// </summary>
    public LogHistorySettings? History { get; set; } = new();

    public bool AutoPurgeCache { get; set; } = true;
    public double AutoPurgeCacheIntervalInMinutes { get; set; } = 5;
    public double AutoPurgeCacheLowerSizeLimitInMb { get; set; } = 1;

    /// <summary>
    /// The persisted engines this database may run its value indexes on. An entry is configuration
    /// only until something points at it: today that is <see cref="DefaultValueIndex"/>, so the
    /// engines the defaults name are the ones actually created. See <see cref="IndexEngineSettings"/>.
    /// </summary>
    public IndexEngineSettings[]? ValueIndexes { get; set; }
    /// <summary>The persisted engines for the full-text word indexes, see <see cref="ValueIndexes"/>.</summary>
    public IndexEngineSettings[]? TextIndexes { get; set; }
    /// <summary>The persisted engines for the semantic (vector) indexes, see <see cref="ValueIndexes"/>.
    /// Semantic indexes only exist on a database with an AI provider configured.</summary>
    public IndexEngineSettings[]? VectorIndexes { get; set; }
    /// <summary>
    /// The engine, by <see cref="IndexEngineSettings.Id"/>, behind every value index that does not say
    /// otherwise. <see cref="Guid.Empty"/> means the memory index: everything resident, saved with the
    /// state snapshot and otherwise rebuilt from the log at every open.
    /// </summary>
    public Guid DefaultValueIndex { get; set; }
    /// <summary>The same for the word indexes, see <see cref="DefaultValueIndex"/>.</summary>
    public Guid DefaultTextIndex { get; set; }
    /// <summary>The same for the semantic indexes, see <see cref="DefaultValueIndex"/>.</summary>
    public Guid DefaultVectorIndex { get; set; }
    public string? PersistedValueIndexFolderPath { get; set; }

    public bool EnableTextIndexByDefault { get; set; } = false;
    public bool EnableSemanticIndexByDefault { get; set; } = false;
    public bool EnableInstantTextIndexingByDefault { get; set; } = false;
    public bool EnableImageMetaAnalysisByDefault { get; set; } = false;
    public bool EnableImageCropModeAnalysisByDefault { get; set; } = false;
    public bool EnableFileTextIndexingByDefault { get; set; } = false;
    public bool EnableVideoAndAudioFileTextIndexingByDefault { get; set; } = false;
    /// <summary>
    /// Gives the search index a copy per culture, as a culture-sensitive property has, so a search in a culture
    /// finds the words of the version its readers read. Off, it holds one version's text per node: the one a reader
    /// of no culture reads. The semantic index stays one. Changing it makes the search indexes again at the next open.
    /// </summary>
    public bool CultureSensitiveTextIndex { get; set; } = false;
    /// <summary>
    /// Indexes what each published version links to, in its references and in its HTML and Markdown: the nodes and
    /// the URLs, which answers what links to a node or an address. Made by the text indexing task, off the write
    /// path. A change applies at once: turned on, every node that can hold a link is queued; turned off, nothing
    /// more is read, and what is indexed stays until cleared (the job clear-links).
    /// </summary>
    public bool EnableLinkIndex { get; set; } = true;

    public bool AutoDequeTasks { get; set; } = true;
    /// <summary>
    /// How eagerly the task queues start background work, 0 to 100: the Speed slider on the Tasks page. Higher
    /// starts batches in longer rounds, with shorter pauses between them, and keeps going while the database
    /// is busier. It never stops or slows a batch that has started, and 0 does not stop the queues - turn
    /// <see cref="AutoDequeTasks"/> off for that. A change applies at once.
    /// </summary>
    public int TaskQueueSpeed { get; set; } = 90;
    public PersistedQueueStoreEngine PersistedQueueStoreEngine { get; set; } = PersistedQueueStoreEngine.Native;
    /// <summary>
    /// How many batches of a task type may run at the same time, for the types that should not run as
    /// many as their runner asks for (<see cref="Relatude.DB.Tasks.ITaskRunner.MaxConcurrency"/>). A type that is
    /// not listed runs as its runner says: semantic indexing four at once, text indexing and log
    /// rewrites one at a time, and a type application code adds one at a time unless it says otherwise.
    /// Read every time a batch is about to start, so a change applies to the next one.
    /// </summary>
    public TaskConcurrencySettings[]? TaskConcurrency { get; set; }

    /// <summary>
    /// The number of batches at once <see cref="TaskConcurrency"/> sets for a task type, or null when
    /// it leaves the type to its runner. An entry names the type by the full name of its task class or
    /// by the class name alone; the first entry naming it with a number set is the one that counts.
    /// </summary>
    public int? FindTaskConcurrency(string taskTypeId) {
        var entries = TaskConcurrency;
        if (entries == null || entries.Length == 0) return null;
        var dot = taskTypeId.LastIndexOf('.');
        var className = dot >= 0 ? taskTypeId[(dot + 1)..] : taskTypeId;
        foreach (var entry in entries) {
            if (entry?.MaxConcurrency is not int value) continue;
            var named = entry.TaskType?.Trim();
            if (string.IsNullOrEmpty(named)) continue;
            if (string.Equals(named, taskTypeId, StringComparison.OrdinalIgnoreCase)
                || string.Equals(named, className, StringComparison.OrdinalIgnoreCase)) return value;
        }
        return null;
    }
    /// <summary>
    /// The database's timetable: which job runs when (see <see cref="Relatude.DB.Tasks.ScheduleSettings"/>
    /// and <see cref="Relatude.DB.Tasks.Jobs"/>). Read at every tick of the scheduler, about once a
    /// second, so a schedule added or changed applies without a reopen. A run goes through the task
    /// queue, so nothing runs while <see cref="AutoDequeTasks"/> is off.
    /// </summary>
    public Relatude.DB.Tasks.ScheduleSettings[]? Schedules { get; set; }

    public DefaultUrlManagerOptions? UrlOptions { get; set; } = new();

    /// <summary>
    /// The keys and hash settings of the database's password properties (<see cref="PasswordSettings"/>). Null
    /// hashes with the default settings and has no key, so no password can be kept encrypted.
    /// </summary>
    public PasswordSettings? Passwords { get; set; }

    /// <summary>
    /// Encryption at rest: the database's key, and whether its log, its backups and its uploaded files are
    /// encrypted (<see cref="EncryptionSettings"/>). Null encrypts nothing.
    /// </summary>
    public EncryptionSettings? Encryption { get; set; }

    public ImageDefaultFormat ImageDefaultFormat { get; set; } = ImageDefaultFormat.Jpeg;
    public int ImageDefaultQuality { get; set; } = 85;

    /// <summary>
    /// Settings with one Native value engine and one Native text engine, the defaults pointing at
    /// them, and the text of every type indexed unless it says otherwise - what a database created by
    /// the server or the CLI starts with. A plain <c>new SettingsLocal()</c> has no engines, keeps every
    /// index in memory and indexes the text of the types that ask for it.
    /// </summary>
    public static SettingsLocal CreateWithNativeEngines() {
        var value = new IndexEngineSettings { Id = Guid.NewGuid(), TypeName = IndexEngineTypes.Native };
        var text = new IndexEngineSettings { Id = Guid.NewGuid(), TypeName = IndexEngineTypes.Native };
        return new SettingsLocal {
            ValueIndexes = [value],
            TextIndexes = [text],
            DefaultValueIndex = value.Id,
            DefaultTextIndex = text.Id,
            EnableTextIndexByDefault = true, // off, a search finds nothing in a type that does not ask, and says nothing of it
        };
    }

    /// <summary>The value engine <see cref="DefaultValueIndex"/> names, or null when it is the memory index.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public IndexEngineSettings? DefaultValueEngine => FindIndexEngine(ValueIndexes, DefaultValueIndex);
    /// <summary>The text engine <see cref="DefaultTextIndex"/> names, or null when it is the memory index.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public IndexEngineSettings? DefaultTextEngine => FindIndexEngine(TextIndexes, DefaultTextIndex);
    /// <summary>The vector engine <see cref="DefaultVectorIndex"/> names, or null when it is the memory index.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public IndexEngineSettings? DefaultVectorEngine => FindIndexEngine(VectorIndexes, DefaultVectorIndex);

    public static IndexEngineSettings? FindIndexEngine(IndexEngineSettings[]? engines, Guid id) {
        if (id == Guid.Empty || engines == null) return null;
        foreach (var e in engines) if (e.Id == id) return e;
        return null;
    }

    /// <summary>
    /// Throws when the engine configuration cannot be run: an engine without an id, an id used twice
    /// (across all three lists, since an id names a folder), a negative memory budget, or a default
    /// naming an engine its list does not have. Whether a type name resolves is checked where the
    /// engines are created. Called when a data store is constructed, so a bad file fails at open
    /// with the setting named rather than deep inside index creation.
    /// </summary>
    public void ValidateIndexEngines() {
        var seen = new HashSet<Guid>();
        check(ValueIndexes, nameof(ValueIndexes));
        check(TextIndexes, nameof(TextIndexes));
        check(VectorIndexes, nameof(VectorIndexes));
        requireDefault(DefaultValueIndex, ValueIndexes, nameof(DefaultValueIndex), nameof(ValueIndexes));
        requireDefault(DefaultTextIndex, TextIndexes, nameof(DefaultTextIndex), nameof(TextIndexes));
        requireDefault(DefaultVectorIndex, VectorIndexes, nameof(DefaultVectorIndex), nameof(VectorIndexes));
        void check(IndexEngineSettings[]? engines, string list) {
            if (engines == null) return;
            foreach (var e in engines) {
                if (e == null) throw new Exception(list + " holds an empty entry. ");
                if (e.Id == Guid.Empty) throw new Exception(list + " holds an engine without an Id (" + e + "). Every engine needs its own id. ");
                if (!seen.Add(e.Id)) throw new Exception("The index engine id " + e.Id + " is used more than once. An id names the engine's folder, so each engine needs its own. ");
                if (string.IsNullOrWhiteSpace(e.TypeName)) throw new Exception(list + " holds an engine without a TypeName (" + e.Id + "). ");
                if (e.MaxMemoryUsageInMb < 0) throw new Exception(list + ": " + e + " has a negative MaxMemoryUsageInMb. 0 is the smallest budget. ");
            }
        }
        static void requireDefault(Guid id, IndexEngineSettings[]? engines, string setting, string list) {
            if (id == Guid.Empty || FindIndexEngine(engines, id) != null) return;
            var known = engines == null || engines.Length == 0 ? "the list is empty"
                : "configured: " + string.Join(", ", engines.Select(e => e.Id + " (" + e + ")"));
            throw new Exception(setting + " is " + id + ", which is not in " + list + " - " + known + ". Use Guid.Empty for the memory index. ");
        }
    }

}

/// <summary>
/// One persisted index engine a database may run indexes on, listed in <see cref="SettingsLocal.ValueIndexes"/>,
/// <see cref="SettingsLocal.TextIndexes"/> or <see cref="SettingsLocal.VectorIndexes"/> and referred to by
/// <see cref="Id"/>. The memory index is not an engine and has no entry: it is what a default of
/// <see cref="Guid.Empty"/> means.
/// </summary>
public class IndexEngineSettings {
    /// <summary>What the defaults (and later, individual properties) refer to. Also names the engine's
    /// folder below the index folder, so it must stay the same for as long as the engine's files should.</summary>
    public Guid Id { get; set; }
    /// <summary>
    /// Which engine. The built-in ones are known by short name - see <see cref="IndexEngineTypes"/>:
    /// value and text engines <c>Native</c>, vector engines <c>IVS</c> and <c>HNSW</c>. Anything else is taken as the full type
    /// name of a custom engine, constructed with the engine's folder path as its only argument.
    /// </summary>
    public string? TypeName { get; set; }
    /// <summary>
    /// How much memory the engine may spend on caches and buffers, in megabytes. It is a budget the
    /// engine works within, not an allocation: 0 makes it use as little as it can, and an engine with a
    /// hard floor (the HNSW graph is always resident) exceeds a budget below that floor with a warning.
    /// Changing it never invalidates the engine's files.
    /// </summary>
    public int MaxMemoryUsageInMb { get; set; } = 256;
    [System.Text.Json.Serialization.JsonIgnore]
    public long MaxMemoryUsageInBytes => Math.Max(0, MaxMemoryUsageInMb) * 1024L * 1024L;
    public override string ToString() => (TypeName ?? "?") + ", " + MaxMemoryUsageInMb + " MB";
}

/// <summary>The short <see cref="IndexEngineSettings.TypeName"/>s of the built-in engines.</summary>
public static class IndexEngineTypes {
    /// <summary>The built-in disk engine: the KV store for value indexes, the LSM text index for word indexes.</summary>
    public const string Native = "Native";
    /// <summary>The disk-based IVF vector index.</summary>
    public const string IVS = "IVS";
    /// <summary>The disk-based HNSW graph vector index.</summary>
    public const string HNSW = "HNSW";
    public static readonly string[] ValueEngines = [Native];
    public static readonly string[] TextEngines = [Native];
    public static readonly string[] VectorEngines = [IVS, HNSW];
    public static bool Is(string? typeName, string known) => string.Equals(typeName, known, StringComparison.OrdinalIgnoreCase);
}
/// <summary>One entry of <see cref="SettingsLocal.TaskConcurrency"/>: how many batches of one task type may run at once.</summary>
public class TaskConcurrencySettings {
    /// <summary>Identifies the entry in the settings file, so the admin UI can edit and remove it. Nothing else refers to it.</summary>
    public Guid Id { get; set; }
    /// <summary>The task type, by the full name of its task class - "Relatude.DB.Tasks.TextIndexing.SemanticIndexTask" -
    /// or by the class name alone.</summary>
    public string? TaskType { get; set; }
    /// <summary>
    /// How many batches of the type may run at the same time. Empty leaves it to the type's runner. The
    /// number is kept within what the runner allows: a log rewrite runs one at a time whatever is set
    /// here, and no type runs more than <see cref="Relatude.DB.Tasks.TaskQueue.MaxSupportedConcurrency"/> at once.
    /// </summary>
    public int? MaxConcurrency { get; set; }
    public override string ToString() => (TaskType ?? "?") + ": " + (MaxConcurrency?.ToString() ?? "default");
}
public enum PersistedQueueStoreEngine {
    Memory = 0,
    Native = 1,
}
public enum StateStoreEngine {
    Memory = 0,
    Native = 1,
}
public enum MemoryMapMode {
    /// <summary>On a local disk, not on a network share.</summary>
    Auto = 0,
    On = 1,
    Off = 2,
}
public enum FileStoreEngine {
    SingleFile = 0,
    MultiFile = 1,
}

/// <summary>How fast the history reader reads the log while it builds the history index from what the log holds.</summary>
public enum LogHistoryBuildSpeed {
    /// <summary>A quarter of one core and of the disk's reads: slow, and barely felt.</summary>
    Low = 0,
    /// <summary>Half of one core.</summary>
    Medium = 1,
    /// <summary>As fast as one core reads.</summary>
    High = 2,
}

/// <summary>
/// The change history (<see cref="SettingsLocal.History"/>): the history reader follows the log a few seconds
/// behind, in the background, and keeps a time index of it in <c>indexes/history</c> on the index storage - where
/// each change is and what sort it was, never a value. Read live: turning it on starts the first build at the next
/// run of the reader, off stops it and holds nothing in memory (the index stays on disk).
/// </summary>
public class LogHistorySettings {
    /// <summary>Records the change history. Off by default.</summary>
    public bool Enabled { get; set; } = false;
    /// <summary>Whether a type that neither its code, the types it inherits from nor an override says anything about is in history.</summary>
    public bool TypesByDefault { get; set; } = true;
    /// <summary>How fast the history index is built from the log files that are there when it is switched on or rebuilt.</summary>
    public LogHistoryBuildSpeed BuildSpeed { get; set; } = LogHistoryBuildSpeed.Low;
}
