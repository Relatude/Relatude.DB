using System.Text;
using Microsoft.Extensions.Logging;

namespace Relatude.DB.Agents.App;

/// <summary>The application's last warnings and errors, as it logged them, kept in memory. One logged again is counted, not kept twice.</summary>
[ProviderAlias("RelatudeAgents")]
public sealed class RecentErrors : ILoggerProvider, ISupportExternalScope {
    const int mostKept = 200, mostStackLines = 40;

    public sealed record Entry(DateTime FirstUtc, DateTime LastUtc, int Count, LogLevel Level, string Category, string Message, string? Exception, string? Request);

    readonly object _sync = new();
    readonly LinkedList<Entry> _entries = new(); // the last one first
    IExternalScopeProvider? _scopes;

    public void SetScopeProvider(IExternalScopeProvider scopeProvider) => _scopes = scopeProvider;
    public ILogger CreateLogger(string categoryName) => new Logger(this, categoryName);
    public void Dispose() { }

    public Entry[] Get(bool warnings = true) {
        lock (_sync) return [.. _entries.Where(e => warnings || e.Level >= LogLevel.Error)];
    }

    internal void Add(LogLevel level, string category, string message, Exception? exception) {
        var now = DateTime.UtcNow;
        var text = exception == null ? null : TextOf(exception);
        var request = requestOf();
        lock (_sync) {
            for (var at = _entries.First; at != null; at = at.Next) {
                var e = at.Value;
                if (e.Level != level || e.Category != category || e.Message != message || e.Exception != text || e.Request != request) continue;
                _entries.Remove(at);
                _entries.AddFirst(e with { LastUtc = now, Count = e.Count + 1 });
                return;
            }
            _entries.AddFirst(new Entry(now, now, 1, level, category, message, text, request));
            if (_entries.Count > mostKept) _entries.RemoveLast();
        }
    }

    // the host's own scope of a request holds its path
    string? requestOf() {
        string? path = null;
        _scopes?.ForEachScope((scope, _) => {
            if (scope is IEnumerable<KeyValuePair<string, object?>> values)
                foreach (var (key, value) in values) if (key == "RequestPath") path = value?.ToString();
        }, 0);
        return path;
    }

    /// <summary>An exception with those inside it, each with its type, its message and where it was thrown.</summary>
    public static string TextOf(Exception exception) {
        var text = new StringBuilder();
        for (var e = exception; e != null; e = e.InnerException) {
            if (text.Length > 0) text.Append("\nCaused by ");
            text.Append(e.GetType().FullName).Append(": ").Append(e.Message.Trim());
            var lines = (e.StackTrace ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            foreach (var line in lines.Take(mostStackLines)) text.Append("\n  ").Append(line);
            if (lines.Length > mostStackLines) text.Append("\n  … ").Append(lines.Length - mostStackLines).Append(" more");
        }
        return text.ToString();
    }

    sealed class Logger(RecentErrors errors, string category) : ILogger {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel level) => level is >= LogLevel.Warning and < LogLevel.None;
        public void Log<TState>(LogLevel level, EventId id, TState state, Exception? exception, Func<TState, Exception?, string> formatter) {
            if (IsEnabled(level)) errors.Add(level, category, formatter(state, exception).Trim(), exception);
        }
    }
}
