using Relatude.DB.Logging;
using Relatude.DB.Logging.Statistics;
using Relatude.DB.Query;
using Relatude.DB.Tasks;
using System.Text.Json.Serialization;
namespace Relatude.DB.DataStores;
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum SystemLogEntryType {
    Info,
    Warning,
    Error,
    Backup,
}
public class TraceEntry(DateTime timestamp, SystemLogEntryType type, string text, string? details = null) {
    public DateTime Timestamp { get; } = timestamp;
    public SystemLogEntryType Type { get; } = type;
    public string Text { get; } = text;
    public string? Details { get; } = details;
}
/// <summary>
/// A cheap snapshot of what the store has been doing, for a screen that asks every couple of
/// seconds: no locks, no file access, and nothing reset,
/// which empties the counters it reads and belongs to the metrics log alone.
///
/// The counts are cumulative since the caches were last cleared, which the store does on its own
/// schedule. A reader turning them into rates therefore has to treat a drop as a reset rather than
/// as negative traffic.
/// </summary>
public class StoreCounters {
    public int NodeCount { get; set; }
    public long RevisionCount { get; set; }
    public long EmbeddedNodeCount { get; set; }
    public int MarkedDeletedNodeCount { get; set; }
    public int RelationCount { get; set; }
    public long Queries { get; set; }
    public long Transactions { get; set; }
    public long Actions { get; set; }
    public long NodeReads { get; set; }
    public int NodeCacheCount { get; set; }
    public long NodeCacheSize { get; set; }
    public int SetCacheCount { get; set; }
    public long SetCacheSize { get; set; }
    public int TasksQueued { get; set; }
    public int TasksQueuedPersisted { get; set; }
    public long NodeCacheHits { get; set; }
    public long NodeCacheMisses { get; set; }
    public long NodeCacheOverflows { get; set; }
    public long SetCacheHits { get; set; }
    public long SetCacheMisses { get; set; }
    public long SetCacheOverflows { get; set; }
    public int AggregateCacheCount { get; set; }
    public long AggregateCacheHits { get; set; }
    public long AggregateCacheMisses { get; set; }
    public long AggregateCacheOverflows { get; set; }
}
public class StoreMetrics {
    public long MemUsage { get; set; }
    public double CpuUsage { get; set; }
    public long QueryCount { get; set; }
    public long ActionCount { get; set; }
    public long TransactionCount { get; set; }
    public int NodeCount { get; set; }
    public int RelationCount { get; set; }
    public int NodeCacheCount { get; set; }
    public long NodeCacheSize { get; set; }
    public int SetCacheCount { get; set; }
    public long SetCacheSize { get; set; }
    public int TasksQueued { get; set; }
    public int TasksPersistedQueued { get; set; }
}
/// <summary>
/// Whether one log records, remembered across restarts. The logger builds itself with every log off,
/// so without this a log turned on in the admin UI stops recording the moment the database closes.
/// Keyed by log key, which is what the logger names its logs by.
/// </summary>
public class LogRecordingSettings {
    public string Key { get; set; } = string.Empty;
    public bool Log { get; set; }
    public bool Statistics { get; set; }
}
public interface IStoreLogger {
    bool LoggingActions { get; }
    bool LoggingAny { get; }
    bool LoggingMetrics { get; }
    bool LoggingQueries { get; }
    bool LoggingSystem { get; }
    bool LoggingTask { get; }
    bool LoggingTaskBatch { get; }
    bool LoggingTransactions { get; }
    bool LoggingTransactionsOrActions { get; }
    int MinDurationMsBeforeLogging { get; set; }
    bool RecordingPropertyHits { get; set; }
    public ILogStore LogStore { get; }
    /// <summary>
    /// The logs defined while the application runs rather than in code - in the admin UI, or as
    /// settings files in the log folder - and what an application records into them. They share the
    /// log folder with the system logs above, whose keys they may not take.
    /// </summary>
    ICustomLogs CustomLogs { get; }
    Interval<int>[] AnalyseActionCount(IntervalType intervalType, DateTime from, DateTime to);
    Interval<Dictionary<string, int>> AnalyseActionOperations(IntervalType intervalType, DateTime from, DateTime to);
    Interval<int>[] AnalyseQueryCount(IntervalType intervalType, DateTime from, DateTime to);
    Interval<CountSumAvgMinMax<double>>[] AnalyseQueryDuration(IntervalType intervalType, DateTime from, DateTime to);
    Interval<int>[] AnalyseSystemLogCount(IntervalType intervalType, DateTime from, DateTime to);
    Interval<Dictionary<string, int>> AnalyseSystemLogCountByType(IntervalType intervalType, DateTime from, DateTime to);
    Interval<CountSumAvgMinMax<double>>[] AnalyseTransactionAction(IntervalType intervalType, DateTime from, DateTime to);
    Interval<int>[] AnalyseTransactionCount(IntervalType intervalType, DateTime from, DateTime to);
    Interval<CountSumAvgMinMax<double>>[] AnalyseTransactionDuration(IntervalType intervalType, DateTime from, DateTime to);
    KeyValuePair<string, int>[] AnalyzePropertyHits();
    void ClearLog(string logKey);
    void ClearStatistics(string logKey);
    void Dispose();
    void EnableLog(string logKey, bool enable);
    void EnableStatistics(string logKey, bool enable);
    /// <summary>Turns the given logs on or off in one pass, rebuilding the log store once rather
    /// than once per switch. Logs the settings do not mention are left as they are.</summary>
    void ApplyRecordingSettings(IEnumerable<LogRecordingSettings> logs);
    /// <summary>What every log is recording right now: what a caller saves to get it back.</summary>
    LogRecordingSettings[] GetRecordingSettings();
    LogEntry[] ExtractLog(string logKey, DateTime from, DateTime to, int skip, int take, bool orderByDescendingDates, out int total);
    /// <summary>The entries of a range that a text search matches, and how many matched in the whole
    /// of it. Nothing is indexed: the range is read and every record in it tested.</summary>
    LogEntry[] SearchLog(string logKey, LogSearch search, DateTime from, DateTime to, int skip, int take, bool orderByDescendingDates, out int total);
    void FlushToDiskNow();
    /// <summary>Writes every log to disk now if it is free, or has whoever holds it do so as it lets go. Never waits.</summary>
    void FlushToDiskWhenFree();
    /// <summary>
    /// The way past a log that is stuck: writes out and closes the files of every log - the built-in ones and the
    /// custom ones - that can be had within <paramref name="wait"/>, and replaces each one that cannot by a fresh
    /// log on the same files (see <see cref="ILogStore.ReleaseFiles"/>).
    /// </summary>
    LogReleaseResult ReleaseLogs(TimeSpan wait);
    KeyValuePair<string, string>[] GetLogKeysAndNames();
    bool IsLogEnabled(string logKey);
    bool IsStatisticsEnabled(string logKey);
    void RecordAction(long transactionId, string operation, string details);
    void RecordPropertyHit(Guid propertyId);
    void RecordPropertyHits(Guid propertyId, int count) {
        for (var i = 0; i < count; i++) RecordPropertyHit(propertyId);
    }
    void RecordQuery(string query, TimeSpan duration, int resultCount, Metrics metrics);
    void RecordMetrics(StoreMetrics storeMetrics);
    void RecordSystem(SystemLogEntryType type, string text, string? details = null);
    void RecordTask(string taskTypeName, bool success, Guid batchId, string taskId, string details);
    void RecordTaskBatch(Guid id, BatchTaskResult batchResult);
    void RecordTransaction(long transactionId, TimeSpan duration, int actionCount, int primitiveActionCount, bool diskFlush);
    void SaveStatsAndDeleteExpiredData();
    long GetTotalFileSize();
}