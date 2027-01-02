using Relatude.DB.Common;
using Relatude.DB.Datamodels;
using Relatude.DB.DataStores.Tracer;
using Relatude.DB.IO;
using Relatude.DB.Tasks;
using Relatude.DB.Transactions;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
namespace Relatude.DB.DataStores;

public sealed partial class DataStoreLocal : IDataStore {
    SimpleSystemLogTracer _tracer = new();
    public void LogInfo(string text, string? details = null, bool replace = false) => Log(SystemLogEntryType.Info, text, details, replace);
    public void LogWarning(string text, string? details = null) => Log(SystemLogEntryType.Warning, text, details);
    static object _consoleColorLock = new();
    public void Log(SystemLogEntryType type, string text, string? details = null, bool replace = false) {
        if (text != null && text.StartsWith("WARNING: ")) {
            type = SystemLogEntryType.Warning;
            text = text.Substring("WARNING: ".Length);
        }
        // Disabled on the console for now: moving the cursor up a line overwrites whatever another
        // thread wrote last, and the benefit is minimal. The trace keeps it (see SimpleSystemLogTracer),
        // where a progress line only ever replaces the progress line before it.
        var replaceConsoleLine = false;
        try {
            if (_settings.WriteSystemLogConsole) {
                lock (_consoleColorLock) {
                    var originalColor = Console.ForegroundColor;
                    if (replaceConsoleLine && Console.CursorTop > 0) {
                        Console.SetCursorPosition(0, Console.CursorTop - 1); // Move up one line
                        Console.Write(new string(' ', Console.WindowWidth)); // Clear the line
                        Console.SetCursorPosition(0, Console.CursorTop); // Move back to the start of the line
                    }
                    Console.ForegroundColor = ConsoleColor.DarkCyan;
                    Console.Write("relatude.db ");
                    var color = type switch {
                        SystemLogEntryType.Info => ConsoleColor.DarkGreen,
                        SystemLogEntryType.Warning => ConsoleColor.DarkYellow,
                        SystemLogEntryType.Error => ConsoleColor.DarkRed,
                        SystemLogEntryType.Backup => ConsoleColor.DarkMagenta,
                        _ => ConsoleColor.Gray
                    };
                    Console.ForegroundColor = color;
                    Console.Write(type.ToString().ToLower());
                    Console.ForegroundColor = originalColor;
                    Console.Write(": ");
                    Console.WriteLine(text + (string.IsNullOrEmpty(details) ? null : Environment.NewLine + details));
                }
            }
        } catch { }
        try {
            if (!string.IsNullOrWhiteSpace(text)) _tracer.Trace(type, text, details, replace);
        } catch { }
        try {
            if (Logger.LoggingSystem) {
                Logger.RecordSystem(type, text!, details);
            }
        } catch (Exception ex) {
            try {
                Console.WriteLine("Error in system file log: " + ex.Message);
            } catch { }
        }
    }
    void logLine___________________________() => Log(SystemLogEntryType.Info, "--------------------------------------");
    public void LogError(string description, Exception error) {
        var sb = new StringBuilder();
        buildErrorLog(sb, error);
        Log(SystemLogEntryType.Error, description, sb.ToString());
    }
    public event Action<string, Exception>? CriticalErrorWhileOpen;
    /// <summary>Raised when one of the database's activity logs lets go of entries or cannot write them, and when that is over.</summary>
    public event Action<string>? LogWarned;
    void sayOfLogs(string message) {
        LogInfo(message);
        if (message.StartsWith("WARNING: ")) LogWarned?.Invoke(message["WARNING: ".Length..]);
    }
    Exception createCriticalErrorAndSetDbToErrorState(string description, Exception error, TransactionData? transaction = null) {
        var wasOpen = _state == Common.DataStoreState.Open;
        try {
            logError(description, error, transaction, true);
        } catch { }
        _state = Common.DataStoreState.Error;
        if (wasOpen) raiseCriticalErrorWhileOpen(description, error);
        return new Exception("Critical error occurred. " + description, error);
    }
    void raiseCriticalErrorWhileOpen(string description, Exception error) {
        var handlers = CriticalErrorWhileOpen;
        if (handlers == null) return;
        ThreadPool.QueueUserWorkItem(_ => {
            try { handlers(description, error); } catch { }
        });
    }
    void logError(string description, Exception? error = null) {
        logError(description, error, null, false);
    }
    void logError(string description, Exception? error, TransactionData? transaction = null, bool isCritical = false) {
        var sb = new StringBuilder();
        try {
            if (error != null) {
                sb.AppendLine("--- Exception:");
                buildErrorLog(sb, error);
                sb.AppendLine("--- Callstack:");
                var callstack = new System.Diagnostics.StackTrace();
                sb.AppendLine(callstack.ToString());
            }
            if (transaction != null) {
                sb.AppendLine("--- Transaction:");
                var n = 0;
                foreach (var action in transaction.Actions) {
                    sb.AppendLine(action.ToString());
                    if (++n > 100) {
                        sb.AppendLine("... and " + (transaction.Actions.Count - n) + " other actions");
                        break;
                    }
                }
            }
        } catch { }
        if (isCritical) {
            try {
                writeCriticalSystemErrorTextFile(description, sb.ToString());
            } catch { }
        }
        Log(SystemLogEntryType.Error, description, sb.ToString());
    }
    void writeCriticalSystemErrorTextFile(string description, string? details = null) {
        var sb = new StringBuilder();
        if (details != null) sb.AppendLine(details);
        try {
            var metrics = DequeMetrics();
            sb.AppendLine();
            sb.AppendLine("Metrics: ");
            sb.Append(JsonSerializer.Serialize(metrics));
        } catch { }
        CriticalErrorLogFile.Append(_ioLog, DateTime.UtcNow, description, sb.ToString());
    }
    void buildErrorLog(StringBuilder sb, Exception error, int level = 0) {
        sb.AppendLine(error.GetType().FullName + ": " + error.Message);
        sb.AppendLine(error.StackTrace);
        if (error.InnerException != null) {
            for (int i = 0; i < level; i++) sb.Append(" --- Inner ");
            sb.AppendLine("exception:");
            buildErrorLog(sb, error.InnerException, level + 1);
        }
    }

    readonly ConcurrentDictionary<Guid, bool> _neverSearched = new(); // warned of since the store was opened
    /// <summary>Says once why every search of a type comes back empty, when neither it nor a type below it has a text index.</summary>
    internal void WarnWhenNeverSearched(NodeTypeModel searched) {
        if (TextSearchReach.FindsAny(searched) || !_neverSearched.TryAdd(searched.Id, true)) return;
        LogWarning("A text search of " + searched.CodeName + " finds nothing. " + TextSearchReach.Why([searched]));
    }

    public TraceEntry[] GetSystemTrace(int skip, int take) => _tracer.GetEntries(skip, take);
    public DateTime GetLatestSystemTraceTimestamp() => _tracer.GetLatest();
    CpuMonitor _cpuMonitorMetrics = new();
    public StoreCounters PeekCounters() {
        // deliberately not DequeMetrics: that one resets what it reads, and the metrics log is the
        // only thing allowed to do that. Everything here is a field read or a count already kept.
        if (_state != DataStoreState.Open) return new();
        var counters = new StoreCounters {
            NodeCount = _nodes.Count,
            RevisionCount = _definition.NodeTypeIndex.RevisionCount,
            EmbeddedNodeCount = _definition.NodeTypeIndex.EmbeddedNodeCount,
            MarkedDeletedNodeCount = _definition.NodeTypeIndex.MarkedDeletedNodeCount,
            RelationCount = _relations.TotalCount(),
            Queries = _noQueriesSinceClearCache,
            Transactions = _noTransactionsSinceClearCache,
            Actions = _noPrimitiveActionsSinceClearCache,
            NodeReads = _noNodeGetsSinceClearCache,
            NodeCacheCount = _nodes.CacheCount,
            NodeCacheSize = _nodes.CacheSize,
            SetCacheCount = _sets.CacheCount,
            SetCacheSize = _sets.CacheSize,
            TasksQueued = TaskQueue.Count([BatchState.Pending, BatchState.Running]),
            TasksQueuedPersisted = TaskQueuePersisted?.Count([BatchState.Pending, BatchState.Running]) ?? 0,
        };
        _nodes.AddCacheCounters(counters);
        _sets.AddCacheCounters(counters);
        return counters;
    }
    public StoreMetrics DequeMetrics() {
        var metrics = new StoreMetrics() {
            MemUsage = Environment.WorkingSet, // not Process.WorkingSet64, which lists every process on the machine on Windows, every second per store
            CpuUsage = _cpuMonitorMetrics.DequeCpuUsage(),
            QueryCount = _noQueriesSinceLastMetric,
            ActionCount = _noActionsSinceLastMetric,
            TransactionCount = _noTransactionsSinceLastMetric,
            NodeCount = _nodes.Count,
            RelationCount = _relations.TotalCount(),
            NodeCacheCount = _nodes.CacheCount,
            NodeCacheSize = _nodes.CacheSize,
            SetCacheCount = _sets.CacheCount,
            SetCacheSize = _sets.CacheSize,
            TasksQueued = TaskQueue.Count([BatchState.Pending, BatchState.Running]),
            TasksPersistedQueued = TaskQueuePersisted.Count([BatchState.Pending, BatchState.Running]),
        };
        _noQueriesSinceLastMetric = 0;
        _noActionsSinceLastMetric = 0;
        _noTransactionsSinceLastMetric = 0;
        return metrics;
    }

}

