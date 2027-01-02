using Relatude.DB.IO;
using System.Collections.Concurrent;
using System.Globalization;
using System.Reflection;
using System.Text.RegularExpressions;

namespace Relatude.DB.Logging;
/// <summary>
/// The custom logs of one log folder; see <see cref="ICustomLogs"/>.
///
/// The definitions are one {key}.json per log in two folders (<see cref="LayeredDefinitionFolders"/>): on a
/// server, SETTINGS is logs/ in the database's folder in Relatude.Settings - in source control, deployed
/// with the application - and DATA is overrides/logs/ on the database's storage, where every change made
/// here is saved. A log's definition in DATA replaces the one in SETTINGS, and a marker there takes one
/// away; <see cref="MoveToSettings"/> and <see cref="DiscardData"/> deal with what DATA holds. The logs'
/// data is in the log folder of their storage, one folder per log. What is running is a
/// <see cref="Logging.LogStore"/> built from copies of the definitions, so a definition handed out can be
/// changed freely without changing a log that runs on it, and a change reaches the log only through
/// <see cref="Update"/>, which saves the file before the log is rebuilt on it.
///
/// Recording goes straight to the store, lock-free; defining, changing and deleting hold one lock,
/// so two of them never interleave. Thread-safe.
/// </summary>
public sealed class CustomLogs : ICustomLogs, IDisposable {
    // Letters, digits, '-' and '_': a key is part of every file name the log has, and a dot there
    // would separate parts of the name that the log's search patterns take apart again.
    static readonly Regex _keyPattern = new("^[A-Za-z0-9][A-Za-z0-9_-]{0,63}$", RegexOptions.Compiled);
    // how much of a log is read in one go while its entries are moved to another file layout: a few
    // files at a time rather than one, since every read lists the folder first
    const long moveChunkBytes = 32L * 1024 * 1024;
    const int moveChunkFiles = 500;

    readonly IIOProvider _io;
    readonly Action<string>? _report;
    readonly LayeredDefinitionFolders _folders;
    readonly HashSet<string> _reserved;
    readonly object _lock = new();
    volatile LogStore _store;
    // the definitions in force as they were saved, by key. Never handed out: callers get copies
    Dictionary<string, LogSettings> _definitions = new(StringComparer.OrdinalIgnoreCase);
    // what each folder has for every key, those taken away included
    Dictionary<string, LayeredDefinition> _layers = new(StringComparer.OrdinalIgnoreCase);
    List<CustomLogLoadError> _loadErrors = [];
    // the files behind the load errors, by the name they are listed under
    Dictionary<string, (IIOProvider Io, string[] Key)> _brokenFiles = new(StringComparer.OrdinalIgnoreCase);
    volatile bool _anyEnabled;
    bool _disposed;

    /// <param name="io">The provider the log folder is in.</param>
    /// <param name="reservedKeys">Keys a custom log may not take: those of the logs defined in code,
    /// which keep their files in the same folder.</param>
    /// <param name="definitions">Where the definitions are kept. Null keeps them in the log folder of
    /// <paramref name="io"/>, as logs/{key}.json, with no SETTINGS folder.</param>
    /// <param name="log">Told what a log moved out of the log folder of an older build when it was created,
    /// and what it could not move (see <see cref="LegacyLogFiles"/>), and when one lets go of entries or cannot write them.</param>
    public CustomLogs(IIOProvider io, IEnumerable<string>? reservedKeys = null, LayeredDefinitionFolders? definitions = null, Action<string>? log = null) {
        _io = io;
        _report = log;
        _folders = definitions ?? new LayeredDefinitionFolders(null, new DefinitionFolder(io, [FileKeyUtility.LogFolderName], FileKeyUtility.LogFolderName));
        _reserved = new(reservedKeys ?? [], StringComparer.OrdinalIgnoreCase);
        _store = new LogStore(io, load(), _report);
    }

    public ILogStore LogStore => _store;
    public string? SettingsFolder => _folders.Settings?.Display;
    public string DataFolder => _folders.Data.Display;
    public string DefinitionFileOf(string logKey) {
        lock (_lock) {
            if (_layers.TryGetValue(logKey, out var layer)) {
                if (layer.DataKey != null) return _folders.Data.DisplayOf(layer.DataKey);
                if (layer.SettingsKey != null) return _folders.Settings!.DisplayOf(layer.SettingsKey);
            }
            return _folders.Data.DisplayOf(_folders.Data.FileKey(FileKeyUtility.Logger_DefinitionFileName(logKey)));
        }
    }
    public DefinitionSource? SourceOf(string logKey) {
        lock (_lock) return _layers.TryGetValue(logKey, out var layer) ? layer.Source : null;
    }
    public IReadOnlyList<CustomLogDataEntry> DataEntries {
        get {
            lock (_lock) {
                return [.. _layers.Values.Where(l => l.DataKey != null).OrderBy(l => l.Id, StringComparer.OrdinalIgnoreCase).Select(l => new CustomLogDataEntry(
                    l.Id, _definitions.TryGetValue(l.Id, out var d) ? d.Name : null, l.Change!.Value,
                    _folders.Data.DisplayOf(l.DataKey!), l.SettingsKey == null ? null : _folders.Settings!.DisplayOf(l.SettingsKey)))];
            }
        }
    }
    public IReadOnlyCollection<string> ReservedKeys => _reserved;
    public bool AnyEnabled => _anyEnabled;

    public IReadOnlyList<LogSettings> GetDefinitions() {
        lock (_lock) {
            return [.. _definitions.Values
                .OrderBy(s => string.IsNullOrWhiteSpace(s.Name) ? s.Key : s.Name, StringComparer.OrdinalIgnoreCase)
                .ThenBy(s => s.Key, StringComparer.OrdinalIgnoreCase)
                .Select(s => s.Clone())];
        }
    }
    public LogSettings? GetDefinition(string logKey) {
        lock (_lock) return _definitions.TryGetValue(logKey, out var s) ? s.Clone() : null;
    }
    public bool HasLog(string logKey) => _store.HasLog(logKey);
    public bool IsEnabled(string logKey) => _store.IsEnabled(logKey);
    public IReadOnlyList<CustomLogLoadError> LoadErrors {
        get { lock (_lock) return [.. _loadErrors]; }
    }

    public string? CheckNewKey(string logKey) {
        if (string.IsNullOrWhiteSpace(logKey)) return "A log needs a key.";
        if (!_keyPattern.IsMatch(logKey)) return "A key is letters, digits, '-' and '_', starts with a letter or a digit, and is at most 64 characters long.";
        if (_reserved.Contains(logKey)) return $"'{logKey}' is the key of one of the database's activity logs.";
        lock (_lock) {
            if (_definitions.ContainsKey(logKey)) return $"There is already a log with the key '{logKey}'.";
        }
        return null;
    }

    // ---- reading the definitions ----

    /// <summary>A definition is known by its key; a file without one by its name.</summary>
    public static string IdOf(string[] fileKey, System.Text.Json.Nodes.JsonObject json) {
        foreach (var (name, value) in json) {
            if (string.Equals(name, nameof(LogSettings.Key), StringComparison.OrdinalIgnoreCase) && value is System.Text.Json.Nodes.JsonValue v
                && v.TryGetValue<string>(out var key) && !string.IsNullOrWhiteSpace(key)) return key;
        }
        return Path.GetFileNameWithoutExtension(fileKey.FileName());
    }

    List<LogSettings> load() {
        var (found, errors) = LayeredDefinitions.Read(_folders, IdOf, StringComparer.OrdinalIgnoreCase);
        var definitions = new Dictionary<string, LogSettings>(StringComparer.OrdinalIgnoreCase);
        var layers = new Dictionary<string, LayeredDefinition>(StringComparer.OrdinalIgnoreCase);
        var loadErrors = new List<CustomLogLoadError>();
        var broken = new Dictionary<string, (IIOProvider, string[])>(StringComparer.OrdinalIgnoreCase);
        foreach (var error in errors) {
            loadErrors.Add(new(error.Display, error.Message));
            broken[error.Display] = (folderOf(error.Source).IO, error.Key);
        }
        foreach (var layer in found) {
            // the system logs are defined in code; settings saved for them here are theirs, not a
            // custom log with the same name
            if (_reserved.Contains(layer.Id)) continue;
            layers[layer.Id] = layer;
            if (!layer.InForce) continue;
            var (folder, key) = layer.DataKey != null ? (_folders.Data, layer.DataKey) : (_folders.Settings!, layer.SettingsKey!);
            try {
                definitions[layer.Id] = LogSettings.FromJson(layer.Text!);
            } catch (Exception error) {
                var display = folder.DisplayOf(key);
                loadErrors.Add(new(display, error.Message));
                broken[display] = (folder.IO, key);
            }
        }
        _definitions = definitions;
        _layers = layers;
        _loadErrors = loadErrors;
        _brokenFiles = broken;
        updateAnyEnabled();
        return [.. definitions.Values.Select(s => s.Clone())];
    }
    DefinitionFolder folderOf(DefinitionSource source) => source == DefinitionSource.Settings ? _folders.Settings! : _folders.Data;
    // what the folders have after a write: the definitions in force are kept by the caller, which knows
    // what it changed
    void rereadLayers() {
        var (found, _) = LayeredDefinitions.Read(_folders, IdOf, StringComparer.OrdinalIgnoreCase);
        _layers = found.Where(l => !_reserved.Contains(l.Id)).ToDictionary(l => l.Id, StringComparer.OrdinalIgnoreCase);
    }
    void updateAnyEnabled() => _anyEnabled = _definitions.Values.Any(s => s.IsEnabled());

    // Settings as the log will run on them: validated, normalized the way a file would read back,
    // and sharing nothing with what the caller holds.
    static LogSettings prepare(LogSettings settings) => LogSettings.FromJson(settings.ToJson());

    // to DATA, where everything changed here goes - unless it says what SETTINGS says, which it then comes from
    void save(LogSettings settings) {
        _layers.TryGetValue(settings.Key, out var layer);
        var fileName = FileKeyUtility.Logger_DefinitionFileName(settings.Key);
        // a DATA file named for another key (renamed by hand) is saved under the log's own name
        if (layer?.DataKey != null && layer.SettingsKey == null && !string.Equals(layer.DataKey.FileName(), fileName, StringComparison.OrdinalIgnoreCase)) {
            _folders.Data.IO.DeleteFileIfItExists(layer.DataKey);
            layer = null;
        }
        LayeredDefinitions.SaveData(_folders, layer, settings.ToJson(), fileName, text => LogSettings.FromJson(text).ToJson());
        rereadLayers();
    }
    void ensureOpen() {
        ObjectDisposedException.ThrowIf(_disposed, this);
    }
    LogSettings current(string logKey) {
        return _definitions.TryGetValue(logKey, out var s) ? s : throw new ArgumentException($"There is no log with the key '{logKey}'.");
    }

    // ---- defining ----

    public void Create(LogSettings settings) {
        var next = prepare(settings);
        lock (_lock) {
            ensureOpen();
            var problem = CheckNewKey(next.Key);
            if (problem != null) throw new ArgumentException(problem);
            save(next);
            _store.AddLog(next.Clone());
            _definitions[next.Key] = next;
            updateAnyEnabled();
        }
    }

    public CustomLogChanges PlanUpdate(LogSettings settings) {
        var next = prepare(settings);
        lock (_lock) {
            ensureOpen();
            return plan(current(next.Key), next);
        }
    }

    public CustomLogChanges Update(LogSettings settings, bool rebuildStatistics = false) {
        var next = prepare(settings);
        lock (_lock) {
            ensureOpen();
            var old = current(next.Key);
            var changes = plan(old, next);
            if (!changes.Changed) return changes;
            if (changes.MovesEntries) changes.EntriesMoved = moveEntries(old, next);
            else _store.ReplaceLog(next.Clone());
            // written once the log runs on it: a failure above leaves the file saying what the log
            // on disk still is
            save(next);
            _definitions[next.Key] = next;
            updateAnyEnabled();
            var hasEntries = _store.GetTimestampOfFirstRecord(next.Key) != null;
            if (changes.DiscardsStatistics) {
                // what the statistics hold was aggregated as another type, and would read as noise
                if (next.EnableStatistics && hasEntries) {
                    _store.RebuildStatistics(next.Key);
                    changes.StatisticsRebuilt = true;
                } else {
                    _store.DeleteStatistics(next.Key);
                }
            } else if (rebuildStatistics && next.EnableStatistics && hasEntries) {
                // turned on again, all of them lack what was recorded meanwhile
                var lacking = old.EnableStatistics ? newStatistics(old, next) : Log.StatisticsKeysOf(next);
                if (lacking.Count > 0) {
                    _store.RebuildStatistics(next.Key, lacking);
                    changes.StatisticsRebuilt = true;
                }
            }
            return changes;
        }
    }

    public void SetEnabled(string logKey, bool? log, bool? statistics) {
        lock (_lock) {
            ensureOpen();
            var next = current(logKey).Clone();
            if (log is bool l) next.EnableLog = l;
            if (statistics is bool s) next.EnableStatistics = s;
            var old = _definitions[logKey];
            if (next.EnableLog == old.EnableLog && next.EnableStatistics == old.EnableStatistics) return;
            save(next);
            // rebuilt rather than switched in place: statistics turned on have to be read back from
            // their file, and statistics turned off have to be saved to it first
            _store.ReplaceLog(next.Clone());
            _definitions[logKey] = next;
            updateAnyEnabled();
        }
    }

    public void Delete(string logKey, bool deleteRecorded) {
        lock (_lock) {
            ensureOpen();
            var old = current(logKey);
            if (deleteRecorded) _store.DeleteLogAndStatistics(old.Key);
            _store.RemoveLog(old.Key);
            if (deleteRecorded) removeFolderIfEmpty(old.Key);
            // a log SETTINGS defines is taken away on this installation by a marker in DATA
            if (_layers.TryGetValue(old.Key, out var layer)) LayeredDefinitions.Remove(_folders, layer, nameof(LogSettings.Key));
            _definitions.Remove(old.Key);
            rereadLayers();
            updateAnyEnabled();
        }
    }

    // ---- what DATA holds ----

    public int MoveToSettings(IEnumerable<string> logKeys) {
        if (_folders.Settings == null) throw new InvalidOperationException("These logs have no folder in the project (Relatude.Settings) to save definitions to.");
        lock (_lock) {
            ensureOpen();
            var moved = 0;
            foreach (var key in logKeys.Distinct(StringComparer.OrdinalIgnoreCase)) {
                if (_layers.TryGetValue(key, out var layer) && LayeredDefinitions.MoveToSettings(_folders, layer)) moved++;
            }
            rereadLayers();
            return moved;
        }
    }

    public IReadOnlyList<string> DiscardData(IEnumerable<string> logKeys) {
        var discarded = new List<string>();
        lock (_lock) {
            ensureOpen();
            foreach (var key in logKeys.Distinct(StringComparer.OrdinalIgnoreCase)) {
                if (!_layers.TryGetValue(key, out var layer) || layer.DataKey == null) continue;
                if (layer.SettingsKey == null) {
                    // only this installation had it: the log goes, what it recorded stays for a log made later with the key
                    if (_definitions.Remove(key)) _store.RemoveLog(key);
                    LayeredDefinitions.DiscardData(_folders, layer);
                } else {
                    var settings = LogSettings.FromJson(layer.SettingsText!);
                    if (_definitions.TryGetValue(key, out var old)) {
                        // back to what SETTINGS says, the way an update gets there: entries moved, statistics kept right
                        var changes = plan(old, settings);
                        if (changes.MovesEntries) moveEntries(old, settings);
                        else if (changes.Changed) _store.ReplaceLog(settings.Clone());
                        if (changes.DiscardsStatistics) {
                            if (settings.EnableStatistics && _store.GetTimestampOfFirstRecord(key) != null) _store.RebuildStatistics(key);
                            else _store.DeleteStatistics(key);
                        }
                    } else {
                        _store.AddLog(settings.Clone()); // taken away here, back now
                    }
                    _definitions[key] = settings;
                    LayeredDefinitions.DiscardData(_folders, layer);
                }
                discarded.Add(key);
            }
            rereadLayers();
            updateAnyEnabled();
        }
        return discarded;
    }

    /// <summary>
    /// What a new definition does to what the log has recorded. Every consequence that is not simply
    /// "the next entry is recorded the new way" is written out, because each one of them is either
    /// work (entries moved, statistics rebuilt) or something that is lost (statistics dropped,
    /// entries past a tighter limit) - which is what a confirmation has to be able to say.
    /// </summary>
    CustomLogChanges plan(LogSettings old, LogSettings next) {
        var changes = new CustomLogChanges { Changed = old.ToJson() != next.ToJson() };
        if (!changes.Changed) return changes;
        var key = next.Key;
        var first = _store.GetTimestampOfFirstRecord(key);
        var hasEntries = first != null;
        var logBytes = _store.GetLogFileSize(key);
        var notes = changes.Notes;

        if (old.FileInterval != next.FileInterval && hasEntries) {
            changes.MovesEntries = true;
            notes.Add($"The log keeps one file per {intervalName(next.FileInterval)} instead of one per {intervalName(old.FileInterval)}. "
                + $"The entries recorded so far ({bytes(logBytes)}) are moved into files of the new size, which reads and writes every one of them.");
        }

        // The level of statistical detail is how far back the statistics reach. The admin UI sets it
        // for every statistic at once (the entry count's is the log's), so a change of level is said
        // once, and only a statistic that went to some other level is named on its own.
        var levelChanged = old.ResolutionRowStats != next.ResolutionRowStats;
        if (levelChanged) {
            notes.Add($"The level of statistical detail changes from {old.ResolutionRowStats} to {next.ResolutionRowStats}: the statistics start over, and from now on reach "
                + (next.ResolutionRowStats > old.ResolutionRowStats ? "further back." : "less far back."));
        }
        foreach (var (column, before) in old.Properties) {
            var label = columnLabel(column, before);
            if (!next.Properties.TryGetValue(column, out var after)) {
                notes.Add(before.Statistics.Count > 0
                    ? $"{label} is no longer a column, and its statistics are dropped. The values already recorded for it stay in their entries."
                    : $"{label} is no longer a column. The values already recorded for it stay in their entries.");
                continue;
            }
            if (after.DataType != before.DataType) {
                notes.Add($"{label} changes from {typeName(before.DataType)} to {typeName(after.DataType)}. Values recorded so far are read as {typeName(after.DataType)} where they can be, and shown as they were stored where they cannot.");
                if (before.Statistics.Count > 0 && after.Statistics.Count > 0) changes.DiscardsStatistics = true;
            }
            var had = statisticsOf(before);
            var has = statisticsOf(after);
            foreach (var (type, (resolution, parameters)) in had) {
                if (!has.TryGetValue(type, out var now)) {
                    // a median and a histogram are kept as one, which stays for as long as either is there
                    var other = type == StatisticsType.Median ? StatisticsType.Histogram : type == StatisticsType.Histogram ? StatisticsType.Median : type;
                    var stays = has.TryGetValue(other, out var left) && left.Resolution == resolution;
                    notes.Add($"{label} no longer keeps {statisticName(type)} statistics" + (stays ? "." : "; what they hold is dropped."));
                    continue;
                }
                if (now.Parameters != parameters) {
                    // measured from another point, by other bands or zones, in cells of another size:
                    // another statistic, which starts empty (its state is kept under another key)
                    notes.Add($"{label} keeps its {statisticName(type)} statistics {parameterChange(type)}. They start over.");
                } else if (now.Resolution != resolution) {
                    if (levelChanged && now.Resolution == next.ResolutionRowStats) continue; // said with the level
                    notes.Add($"{label} keeps its {statisticName(type)} statistics at level {now.Resolution} instead of {resolution}. They start over at the new level.");
                }
            }
        }
        foreach (var (column, added) in next.Properties) {
            if (old.Properties.ContainsKey(column)) continue;
            // what an entry carried for the key before the log declared it is kept in the entry, and is
            // read as the column from now on - an application recording ahead of the definition loses nothing
            notes.Add($"{columnLabel(column, added)} is a new column: the entries recorded so far have no value for it, unless they were recorded with one under its key before it was declared - those values are read as the new column.");
        }
        if (old.FirstDayOfWeek != next.FirstDayOfWeek) {
            notes.Add($"Weeks start on {next.FirstDayOfWeek} instead of {old.FirstDayOfWeek}, which every statistic is kept by: they all start over.");
        }
        if (changes.DiscardsStatistics) {
            notes.Add(next.EnableStatistics
                ? "A column with statistics changed type, and what they hold was aggregated as the old one: the statistics are rebuilt from the entries."
                : "A column with statistics changed type, and what they hold was aggregated as the old one: the statistics are deleted. Turn them on and rebuild them from the entries to get them back.");
        } else if (hasEntries && next.EnableStatistics && newStatistics(old, next).Count > 0) {
            changes.CanRebuildStatistics = true;
            notes.Add("New statistics start empty and cover only what is recorded from now on, unless they are rebuilt from the entries already recorded.");
        }

        if (old.EnableLog && !next.EnableLog) notes.Add("Entries are no longer recorded. Those recorded so far are kept until the log's limits remove them.");
        if (old.EnableStatistics && !next.EnableStatistics) notes.Add("Statistics are no longer kept. What they hold stays on disk, and is read again when they are turned back on.");
        if (!old.EnableStatistics && next.EnableStatistics && hasEntries) notes.Add("Statistics are kept again, from what they held when they were turned off. What was recorded in between is only counted if they are rebuilt.");
        if (next.MaxAgeOfLogFilesInDays > 0 && first is DateTime oldest && oldest < DateTime.UtcNow.AddDays(-next.MaxAgeOfLogFilesInDays)
            && (old.MaxAgeOfLogFilesInDays <= 0 || next.MaxAgeOfLogFilesInDays < old.MaxAgeOfLogFilesInDays)) {
            notes.Add($"Entries older than {next.MaxAgeOfLogFilesInDays} days are deleted at the next clean-up, within a minute or so. The oldest is from {oldest.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}.");
        }
        var limit = (long)next.MaxTotalSizeOfLogFilesInMb * 1024 * 1024;
        if (next.MaxTotalSizeOfLogFilesInMb > 0 && logBytes > limit
            && (old.MaxTotalSizeOfLogFilesInMb <= 0 || next.MaxTotalSizeOfLogFilesInMb < old.MaxTotalSizeOfLogFilesInMb)) {
            notes.Add($"The entries take {bytes(logBytes)}, more than the new limit of {next.MaxTotalSizeOfLogFilesInMb} MB: the oldest files are deleted at the next clean-up.");
        }
        return changes;
    }
    // those that start empty: added, or kept another way than before
    static HashSet<string> newStatistics(LogSettings old, LogSettings next) {
        var keys = Log.StatisticsKeysOf(next);
        keys.ExceptWith(Log.StatisticsKeysOf(old));
        return keys;
    }
    static Dictionary<StatisticsType, (int Resolution, string Parameters)> statisticsOf(LogProperty property) {
        var result = new Dictionary<StatisticsType, (int, string)>();
        foreach (var s in property.Statistics) result.TryAdd(s.StatisticsType, (s.Resolution, s.ParameterSignature()));
        return result;
    }
    static string parameterChange(StatisticsType type) => type switch {
        StatisticsType.GeoDistance => "measured from another point",
        StatisticsType.GeoDistanceBands => "with other bands, or from another point",
        StatisticsType.GeoZones => "by other zones",
        StatisticsType.GeoCoverage or StatisticsType.GeoHeatmap => "in cells of another size",
        _ => "with other settings",
    };
    static string columnLabel(string key, LogProperty property) => string.IsNullOrWhiteSpace(property.Name) || property.Name == key ? $"'{key}'" : $"'{property.Name}' ({key})";
    static string intervalName(FileInterval interval) => interval.ToString().ToLowerInvariant();
    static string typeName(LogDataType type) => type switch {
        LogDataType.DateTime => "a date and time",
        LogDataType.TimeSpan => "a duration",
        LogDataType.String => "text",
        LogDataType.Integer => "a whole number",
        LogDataType.Double => "a decimal number",
        LogDataType.Bytes => "bytes",
        LogDataType.GeoCoordinate => "a position",
        _ => type.ToString(),
    };
    static string statisticName(StatisticsType type) => type switch {
        StatisticsType.Count => "count",
        StatisticsType.Sum => "total",
        StatisticsType.AvgMinMax => "average, min and max",
        StatisticsType.CountSumAvgMinMax => "count, total, average, min and max",
        StatisticsType.UniqueCountWithValues => "count per value",
        StatisticsType.UniqueCountHashedValues => "unique count",
        StatisticsType.UniqueCountEstimate => "estimated unique count",
        StatisticsType.GeoSpread => "centre and spread",
        StatisticsType.GeoDistance => "distance",
        StatisticsType.GeoDistanceBands => "distance band",
        StatisticsType.GeoZones => "zone",
        StatisticsType.GeoCoverage => "areas covered",
        StatisticsType.GeoHeatmap => "heatmap",
        StatisticsType.Median => "median",
        StatisticsType.Histogram => "histogram",
        _ => type.ToString(),
    };
    static string bytes(long value) {
        string[] units = ["B", "KB", "MB", "GB", "TB"];
        double size = value;
        var unit = 0;
        while (size >= 1024 && unit < units.Length - 1) {
            size /= 1024;
            unit++;
        }
        return (unit == 0 || size >= 100 ? Math.Round(size).ToString(CultureInfo.InvariantCulture) : size.ToString("0.0", CultureInfo.InvariantCulture)) + " " + units[unit];
    }

    /// <summary>
    /// Moves a log's entries into files of another interval: the file name carries the interval, so
    /// a log reading files per hour does not see the files it wrote per day.
    ///
    /// The old files are read through a log of their own with statistics off, so it never touches
    /// the statistics file the new log opens - the statistics are kept by time, not by file, and stay
    /// valid as they are. The entries are written with statistics off for the same reason: they are
    /// already counted. The old files are deleted only once every entry is in the new ones.
    /// </summary>
    int moveEntries(LogSettings old, LogSettings next) {
        var key = next.Key;
        _store.RemoveLog(key); // statistics saved, files closed
        var readerSettings = old.Clone();
        readerSettings.EnableStatistics = false;
        var reader = new LogStore(_io, [readerSettings]);
        var moved = 0;
        try {
            _store.AddLog(next.Clone());
            var files = FileKeyUtility.Logger_FileDatesBin(_io, key, old.FileInterval);
            var i = 0;
            while (i < files.Count) {
                // a chunk of whole files, read in one go
                var from = files[i];
                long size = 0;
                var j = i;
                while (j < files.Count && (j == i || (size < moveChunkBytes && j - i < moveChunkFiles))) {
                    size += _io.GetFileSizeOrZeroIfUnknown(FileKeyUtility.Logger_FileNameBin(key, old.FileInterval, files[j]));
                    j++;
                }
                var until = files[j - 1].AddInterval(old.FileInterval);
                foreach (var entry in reader.ExtractLog(key, from, until, 0, int.MaxValue, false, out _)) {
                    _store.RecordWaiting(key, entry, forceLogging: true, forceStatistics: false); // the old files are deleted after this
                    moved++;
                }
                i = j;
            }
            _store.FlushToDiskNow(key);
            reader.DeleteLog(key);
        } finally {
            reader.Dispose();
        }
        return moved;
    }

    // a log deleted with what it recorded leaves no empty folder behind (blob storage has no empty folders)
    void removeFolderIfEmpty(string logKey) {
        var folder = FileKeyUtility.Logger_FolderKey(logKey);
        try {
            if (_io.SupportsEmptyFolders && !_io.Search([.. folder, "*"]).Any()) _io.DeleteFolderIfItExists(folder);
        } catch {
            // an empty folder left behind is harmless
        }
    }

    public IReadOnlyList<CustomLogFile> GetFiles(string logKey) {
        LogSettings settings;
        lock (_lock) settings = current(logKey);
        // reading the size writes what is buffered and lets go of the file being appended to, so the
        // sizes are current and a download of today's file is not refused as in use
        _store.GetLogFileSize(settings.Key);
        // the log's own folder; the definition is not in it (see DefinitionFileOf)
        var entriesPrefix = FileKeyUtility.Logger_NamePrefix(settings.Key, settings.FileInterval);
        var files = new List<CustomLogFile>();
        foreach (var key in _io.Search([.. FileKeyUtility.Logger_FolderKey(settings.Key), "*"])) {
            var name = key.FileName();
            var kind = name.EndsWith(".statistics.bin", StringComparison.OrdinalIgnoreCase) ? "statistics"
                : name.EndsWith(".statistics.bin.bkup", StringComparison.OrdinalIgnoreCase) ? "statistics-backup"
                : !name.StartsWith(entriesPrefix, StringComparison.OrdinalIgnoreCase) ? "left-over"
                : name.EndsWith(".bin", StringComparison.OrdinalIgnoreCase) ? "entries"
                : name.EndsWith(".txt", StringComparison.OrdinalIgnoreCase) ? "text"
                : "left-over";
            files.Add(new(key.AsKeyString(), kind, _io.GetFileSizeOrZeroIfUnknown(key)));
        }
        return files;
    }

    // ---- settings files that did not read ----

    (IIOProvider Io, string[] Key) broken(string fileKey) {
        lock (_lock) {
            if (!_brokenFiles.TryGetValue(fileKey, out var file)) throw new ArgumentException("That is not a settings file that failed to read.");
            return file;
        }
    }
    void forgetBroken(string fileKey) {
        _brokenFiles.Remove(fileKey);
        _loadErrors.RemoveAll(e => e.FileKey == fileKey);
    }
    public string ReadBrokenDefinition(string fileKey) {
        var (io, key) = broken(fileKey);
        return io.ExistsAndIsNotEmpty(key) ? io.ReadAllTextUTF8(key) : string.Empty;
    }
    public void RepairBrokenDefinition(string fileKey, string json) {
        var (io, key) = broken(fileKey);
        var settings = LogSettings.FromJson(json); // throws with what is still wrong, before anything changes
        lock (_lock) {
            ensureOpen();
            if (_reserved.Contains(settings.Key)) throw new ArgumentException($"'{settings.Key}' is the key of one of the database's activity logs.");
            if (_definitions.ContainsKey(settings.Key)) throw new ArgumentException($"There is already a log with the key '{settings.Key}'.");
            // mended where it is: the file is the one that did not read, in whichever folder it is
            io.WriteAllTextUTF8(key, settings.ToJson());
            _store.AddLog(settings.Clone());
            _definitions[settings.Key] = settings;
            forgetBroken(fileKey);
            rereadLayers();
            updateAnyEnabled();
        }
    }
    public void DeleteBrokenDefinition(string fileKey) {
        var (io, key) = broken(fileKey);
        lock (_lock) {
            io.DeleteFileIfItExists(key);
            forgetBroken(fileKey);
        }
    }

    public void Reload() {
        lock (_lock) {
            ensureOpen();
            // closed first, so its statistics are on disk for the new store to read back
            _store.Dispose();
            _store = new LogStore(_io, load(), _report);
        }
    }

    // ---- recording ----

    public bool Record(string logKey, LogEntry entry, bool flushToDisk = false) => _store.Record(logKey, entry, flushToDisk);
    public bool Record(string logKey, params (string Property, object? Value)[] values) {
        var entry = new LogEntry();
        foreach (var (property, value) in values) {
            if (value != null) entry.Values[property] = value;
        }
        return _store.Record(logKey, entry);
    }
    public bool Record(string logKey, IEnumerable<KeyValuePair<string, object?>> values, DateTime? timestampUtc = null) {
        var entry = new LogEntry { Timestamp = timestampUtc ?? DateTime.UtcNow };
        foreach (var (property, value) in values) {
            if (value != null) entry.Values[property] = value;
        }
        return _store.Record(logKey, entry);
    }
    public bool RecordObject(string logKey, object values, DateTime? timestampUtc = null) {
        ArgumentNullException.ThrowIfNull(values);
        // a log that is off, or not there, costs no reflection
        if (!_store.IsEnabled(logKey)) return _store.HasLog(logKey);
        if (values is IEnumerable<KeyValuePair<string, object?>> pairs) return Record(logKey, pairs, timestampUtc);
        var entry = new LogEntry { Timestamp = timestampUtc ?? DateTime.UtcNow };
        foreach (var (name, get) in readersOf(values.GetType())) {
            if (get(values) is object value) entry.Values[name] = value;
        }
        return _store.Record(logKey, entry);
    }
    static readonly ConcurrentDictionary<Type, (string Name, Func<object, object?> Get)[]> _readers = new();
    static (string Name, Func<object, object?> Get)[] readersOf(Type type) => _readers.GetOrAdd(type, t => [..
        t.GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(p => p.CanRead && p.GetIndexParameters().Length == 0)
            .Select(p => (p.Name, (Func<object, object?>)p.GetValue))]);

    // ---- keeping ----

    public void FlushToDiskNow() => _store.FlushToDiskNow();
    public void SaveStatsAndDeleteExpiredData() => _store.SaveStatsAndDeleteExpiredData();
    public long GetTotalFileSize() {
        long total = 0;
        foreach (var settings in _store.GetSettings()) total += _store.GetFileSize(settings.Key);
        return total;
    }
    public void Dispose() {
        lock (_lock) {
            if (_disposed) return;
            _disposed = true;
            _store.Dispose();
        }
    }
}
