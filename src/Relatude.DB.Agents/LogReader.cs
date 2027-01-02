using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Relatude.DB.Common;
using Relatude.DB.DataStores;
using Relatude.DB.Logging;
using Relatude.DB.Logging.Statistics;
using Relatude.DB.NodeServer.Operations;

namespace Relatude.DB.Agents;

/// <summary>
/// A database's logs as a tool answers them: those it keeps about itself (system, query, transaction, action, task,
/// taskbatch, metrics) and the custom ones. Options are read from the tool's arguments; what does not fit is an
/// <see cref="OperationRefusedException"/>.
/// </summary>
public static partial class LogReader {
    public const int DefaultTake = 100, MaxTake = 1000;
    /// <summary>What a text of an entry is cut to unless more is asked for.</summary>
    public const int DefaultChars = 2000, MaxChars = 100_000;
    /// <summary>What one call's entries may be together: what a script may read of a tool's answer.</summary>
    public const int MaxAnswerChars = 2_000_000;
    public const int MaxPoints = 1000;
    public const int DefaultTop = 20, MaxTop = 500;
    static readonly TimeSpan defaultRange = TimeSpan.FromHours(24);

    /// <summary>The members of an input schema that say a time range: last, from and to, each followed by a comma.</summary>
    public const string RangeSchema = """
        "last": { "description": "How far back from now: \"30m\", \"24h\", \"7d\", \"4w\", or milliseconds.", "anyOf": [{ "type": "string" }, { "type": "number" }] },
        "from": { "description": "The start, as ISO text or milliseconds since 1970.", "anyOf": [{ "type": "string" }, { "type": "number" }] },
        "to": { "description": "The end, as ISO text or milliseconds since 1970.", "anyOf": [{ "type": "string" }, { "type": "number" }] },
        """;

    /// <summary>Runs a read of the logs; what the logger refuses is a refusal the caller is told.</summary>
    public static async Task<object> ReadAsync(IStoreLogger logger, Func<IStoreLogger, object> work, CancellationToken cancellation) {
        try {
            return await Task.Run(() => work(logger), cancellation);
        } catch (LogBusyException e) {
            throw new OperationRefusedException(409, e.Message.Trim());
        } catch (Exception e) when (e is not (OperationCanceledException or OperationRefusedException)) {
            throw new OperationRefusedException(502, e.Message.Trim());
        }
    }

    // ---------------------------------------------------------------- which logs there are

    sealed record Source(ILogStore Store, LogSettings Setting, string Name, bool System, bool Entries, bool Statistics);

    static IEnumerable<Source> sources(IStoreLogger logger) {
        var custom = logger.CustomLogs;
        foreach (var s in custom.GetDefinitions()) yield return new(custom.LogStore, s, said(s.Name, s.Key), false, s.EnableLog, s.EnableStatistics);
        foreach (var (key, name) in logger.GetLogKeysAndNames()) {
            yield return new(logger.LogStore, logger.LogStore.GetSetting(key), said(name, key), true, logger.IsLogEnabled(key), logger.IsStatisticsEnabled(key));
        }
    }

    static Source source(IStoreLogger logger, string key) =>
        sources(logger).FirstOrDefault(s => same(s.Setting.Key, key.Trim())) ?? throw new OperationRefusedException(404, "There is no log \"" + key + "\". The logs are " + string.Join(", ", sources(logger).Select(s => s.Setting.Key)) + ".");

    public static object List(IStoreLogger logger) {
        logger.FlushToDiskWhenFree(); // the first and last entry are read off the files
        return sources(logger).Select(s => {
            var files = s.Store.GetFilesSummary(s.Setting.Key);
            return new {
                key = s.Setting.Key, name = s.Name, description = string.IsNullOrWhiteSpace(s.Setting.Description) ? null : s.Setting.Description,
                kind = s.System ? "system" : "custom", entries = s.Entries, statistics = s.Statistics,
                first = iso(files.FirstRecordUtc), last = iso(files.LastRecordUtc), bytes = files.TotalBytes, keepsDays = s.Setting.MaxAgeOfLogFilesInDays,
                columns = s.Setting.Properties.Select(p => new {
                    key = p.Key, name = said(p.Value.Name, p.Key), type = p.Value.DataType.ToString(),
                    statistics = kept(p.Value) is { Count: > 0 } stats ? stats.Select(x => new { name = x.StatisticsType.ToString(), kind = KindOf(x.StatisticsType, p.Value.DataType) }) : null,
                }),
            };
        }).ToArray();
    }

    // ---------------------------------------------------------------- entries

    public static object Entries(IStoreLogger logger, string key, JsonElement o, DateTime nowUtc) {
        var s = source(logger, key);
        var (from, to) = range(o, nowUtc);
        var skip = Math.Max(0, ToolJson.Number(o, "skip") ?? 0);
        var take = Math.Clamp(ToolJson.Number(o, "take") ?? DefaultTake, 1, MaxTake);
        var chars = Math.Clamp(ToolJson.Number(o, "chars") ?? DefaultChars, 20, MaxChars);
        var search = LogSearch.Parse(ToolJson.Text(o, "search"), ToolJson.Flag(o, "caseSensitive"));
        var newestFirst = !ToolJson.Flag(o, "oldestFirst");
        int total;
        var found = search.IsEmpty
            ? s.Store.ExtractLog(s.Setting.Key, from, to, skip, take, newestFirst, out total)
            : s.Store.SearchLog(s.Setting.Key, search, from, to, skip, take, newestFirst, out total);
        var entries = new List<object>();
        long size = 0;
        foreach (var entry in found) {
            var values = new Dictionary<string, object>();
            foreach (var (name, value) in entry.Values) {
                if (valueOf(value, chars, ref size) is { } shown) values[name] = shown;
            }
            entries.Add(new { time = iso(entry.Timestamp), values });
            if (size > MaxAnswerChars) break;
        }
        return new {
            log = s.Setting.Key, from = iso(from), to = iso(to), total, skip, entries, more = skip + entries.Count < total,
            note = s.Entries ? null : "This log records no entries now: what is here was recorded while it did.",
        };
    }

    // a value as JSON has it: a moment as ISO text, a duration as milliseconds, a position as { latitude, longitude }
    static object? valueOf(object? value, int chars, ref long size) {
        switch (value) {
            case null: return null;
            case string text:
                size += Math.Min(text.Length, chars);
                return text.Length > chars ? text[..(chars - 1)] + "…" : text;
            case DateTime moment: size += 28; return iso(moment);
            case TimeSpan duration: size += 8; return duration.TotalMilliseconds;
            case byte[] bytes: size += 16; return new { bytes = bytes.Length };
            case GeoCoordinate position: size += 48; return position.IsEmpty ? null : new { latitude = position.Latitude, longitude = position.Longitude };
            case double d: size += 8; return finite(d);
            default: size += 8; return value;
        }
    }

    // ---------------------------------------------------------------- statistics

    /// <summary>What a statistic answers; null where the log keeps none of that kind for the column's type (the log's own rules).</summary>
    public static string? KindOf(StatisticsType type, LogDataType dataType) {
        var numeric = dataType is LogDataType.Integer or LogDataType.Double;
        var geo = dataType is LogDataType.GeoCoordinate;
        return type switch {
            StatisticsType.Count => "count",
            StatisticsType.Sum when numeric => "sum",
            StatisticsType.AvgMinMax when numeric => "avgMinMax",
            StatisticsType.CountSumAvgMinMax when numeric => "full",
            StatisticsType.Median when numeric => "median",
            StatisticsType.Histogram when numeric => "histogram",
            StatisticsType.UniqueCountWithValues when dataType is not LogDataType.Bytes => "groups",
            StatisticsType.UniqueCountHashedValues or StatisticsType.UniqueCountEstimate when dataType is not LogDataType.Bytes => "unique",
            StatisticsType.GeoSpread when geo => "geo",
            StatisticsType.GeoHeatmap when geo => "heatmap",
            StatisticsType.GeoDistance when geo => "full",
            StatisticsType.GeoDistanceBands or StatisticsType.GeoZones when geo => "groups",
            StatisticsType.GeoCoverage when geo => "unique",
            _ => null,
        };
    }

    static List<StatisticsInfo> kept(LogProperty column) => [.. (column.Statistics ?? []).Where(x => x != null && KindOf(x.StatisticsType, column.DataType) != null)];

    public static object Statistics(IStoreLogger logger, string key, JsonElement o, DateTime nowUtc) {
        var s = source(logger, key);
        var (store, log) = (s.Store, s.Setting.Key);
        var (from, to) = range(o, nowUtc);
        string? property = null;
        var (kind, statistic, type, resolution) = ("count", StatisticsType.Count, LogDataType.Integer, Math.Max(1, s.Setting.ResolutionRowStats));
        if (ToolJson.Text(o, "property")?.Trim() is { Length: > 0 } named) {
            var column = s.Setting.Properties.FirstOrDefault(p => same(p.Key, named) || same(p.Value.Name, named));
            if (column.Value == null) throw new OperationRefusedException(400, "The log \"" + log + "\" has no column \"" + named + "\": it has " + string.Join(", ", s.Setting.Properties.Keys) + ".");
            var stats = kept(column.Value);
            if (stats.Count == 0) throw new OperationRefusedException(400, "The log \"" + log + "\" keeps no statistics of its column \"" + column.Key + "\": read its entries instead.");
            var info = stats[0];
            if (ToolJson.Text(o, "statistic")?.Trim() is { Length: > 0 } wanted) {
                info = stats.FirstOrDefault(x => same(x.StatisticsType.ToString(), wanted))
                    ?? throw new OperationRefusedException(400, "The column \"" + column.Key + "\" keeps no statistic \"" + wanted + "\": it keeps " + string.Join(", ", stats.Select(x => x.StatisticsType)) + ".");
            }
            (property, type, statistic, kind, resolution) = (column.Key, column.Value.DataType, info.StatisticsType, KindOf(info.StatisticsType, column.Value.DataType)!, Math.Max(1, info.Resolution));
        }
        var withPoints = !(o.ValueKind == JsonValueKind.Object && o.TryGetProperty("points", out var p) && p.ValueKind == JsonValueKind.False);
        var top = Math.Clamp(ToolJson.Number(o, "top") ?? DefaultTop, 1, MaxTop);
        var interval = intervalOf(o, to - from);
        // a statistic keeps so many intervals of each length, and no further back: asked beyond, there are only blanks
        var allowed = keptIntervals(interval, resolution);
        if (withPoints) allowed = Math.Min(allowed, MaxPoints);
        var oldest = IntervalUtils.Floor(to, interval, s.Setting.FirstDayOfWeek);
        for (var i = 0; i < allowed; i++) oldest = IntervalUtils.SubtractOne(oldest, interval);
        var clamped = from < oldest;
        if (clamped) from = oldest;

        var answer = new Dictionary<string, object?> {
            ["log"] = log, ["property"] = property, ["statistic"] = statistic.ToString(), ["kind"] = kind,
            ["interval"] = interval.ToString().ToLowerInvariant(), ["from"] = iso(from), ["to"] = iso(to),
        };
        if (clamped) answer["clamped"] = true;
        if (!s.Statistics) answer["note"] = "This log keeps no statistics now: what is here was kept while it did.";
        IEnumerable<object>? points = null;
        switch (kind) {
            case "count": {
                    if (property == null) {
                        if (withPoints) points = store.AnalyseRows(log, interval, from, to, false, true).Select(i => (object)new { from = iso(i.From), value = i.HasValue ? i.Value : 0 });
                        answer["total"] = valueOr(store.AnalyseCombinedRows(log, interval, from, to), 0);
                    } else {
                        if (withPoints) points = store.AnalyseCounts(log, property, interval, from, to, false, true).Select(i => (object)new { from = iso(i.From), value = i.HasValue ? i.Value : 0 });
                        answer["total"] = valueOr(store.AnalyseCombinedCounts(log, property, interval, from, to), 0);
                    }
                    break;
                }
            case "unique": {
                    // distinct values cannot be added up over intervals, so there is no total
                    var values = statistic == StatisticsType.UniqueCountHashedValues
                        ? store.AnalyseUniqueCounts(log, property!, interval, from, to, false, true)
                        : store.AnalyseEstimatedUniqueCounts(log, property!, interval, from, to, false, true, statistic: statistic);
                    points = values.Select(i => (object)new { from = iso(i.From), value = i.HasValue ? i.Value : 0 });
                    break;
                }
            case "sum": {
                    if (type == LogDataType.Integer) {
                        if (withPoints) points = store.AnalyseIntegerSums(log, property!, interval, from, to, false, true).Select(i => (object)new { from = iso(i.From), value = i.HasValue ? i.Value : 0 });
                        answer["total"] = valueOr(store.AnalyseCombinedIntegerSums(log, property!, interval, from, to), 0);
                    } else {
                        if (withPoints) points = store.AnalyseFloatSums(log, property!, interval, from, to, false, true).Select(i => (object)new { from = iso(i.From), value = i.HasValue ? finite(i.Value) : 0d });
                        answer["total"] = finite(valueOr(store.AnalyseCombinedFloatSums(log, property!, interval, from, to), 0d));
                    }
                    break;
                }
            case "avgMinMax": {
                    if (withPoints) {
                        points = store.AnalyseAvgMinMax(log, property!, interval, from, to, false, true).Select(i => (object)new {
                            from = iso(i.From), avg = i.HasValue ? finite(i.Value.Avg) : null, min = i.HasValue ? i.Value.Min : null, max = i.HasValue ? i.Value.Max : null,
                        });
                    }
                    var all = store.AnalyseCombinedAvgMinMax(log, property!, interval, from, to);
                    if (all.HasValue) (answer["avg"], answer["min"], answer["max"]) = (finite(all.Value.Avg), all.Value.Min, all.Value.Max);
                    break;
                }
            case "full": {
                    if (withPoints) {
                        points = store.AnalyseCountSumAvgMinMax(log, property!, interval, from, to, false, true, statistic: statistic).Select(i => (object)new {
                            from = iso(i.From), count = i.HasValue ? i.Value.Count : 0, sum = i.HasValue ? finite(i.Value.Sum) : 0d,
                            avg = i.HasValue ? finite(i.Value.Avg) : null, min = i.HasValue ? i.Value.Min : null, max = i.HasValue ? i.Value.Max : null,
                        });
                    }
                    var all = store.AnalyseCombinedCountSumAvgMinMax(log, property!, interval, from, to, statistic);
                    (answer["count"], answer["sum"]) = (all.HasValue ? all.Value.Count : 0, all.HasValue ? finite(all.Value.Sum) : 0d);
                    if (all.HasValue) (answer["avg"], answer["min"], answer["max"]) = (finite(all.Value.Avg), all.Value.Min, all.Value.Max);
                    break;
                }
            case "median":
            case "histogram": {
                    if (withPoints) {
                        points = store.AnalyseHistograms(log, property!, interval, from, to, false, true, statistic: statistic).Select(i => (object)new {
                            from = iso(i.From), count = i.HasValue ? i.Value.Count : 0, median = i.HasValue ? i.Value.Median : (double?)null, p95 = i.HasValue ? i.Value.Percentile(95) : (double?)null,
                        });
                    }
                    var all = store.AnalyseCombinedHistogram(log, property!, interval, from, to, statistic);
                    answer["count"] = all.HasValue ? all.Value.Count : 0;
                    if (all.HasValue) {
                        var h = all.Value;
                        (answer["median"], answer["p90"], answer["p95"], answer["p99"]) = (h.Median, h.Percentile(90), h.Percentile(95), h.Percentile(99));
                        (answer["min"], answer["max"]) = (h.Min, h.Max);
                        if (kind == "histogram") answer["bars"] = h.Bars(top).Select(b => new { from = b.From, to = b.To, count = b.Count });
                    }
                    break;
                }
            case "groups": {
                    var all = store.AnalyseCombinedGroupCounts(log, property!, interval, from, to, statistic);
                    var totals = all.HasValue ? all.Value : [];
                    var shown = totals.OrderByDescending(kv => kv.Value).ThenBy(kv => kv.Key, StringComparer.Ordinal).Take(top).ToList();
                    var total = totals.Sum(kv => (long)kv.Value);
                    answer["total"] = total;
                    answer["distinct"] = totals.Count;
                    answer["values"] = shown.Select(kv => new { value = kv.Key, count = kv.Value });
                    if (totals.Count > shown.Count) answer["other"] = total - shown.Sum(kv => (long)kv.Value);
                    if (withPoints) {
                        var names = shown.Select(kv => kv.Key).ToHashSet(StringComparer.Ordinal);
                        points = store.AnalyseGroupCounts(log, property!, interval, from, to, false, true, statistic: statistic).Select(i => {
                            var values = new Dictionary<string, int>(StringComparer.Ordinal);
                            long other = 0;
                            foreach (var kv in i.HasValue ? i.Value : []) {
                                if (names.Contains(kv.Key)) values[kv.Key] = kv.Value;
                                else other += kv.Value;
                            }
                            return (object)new { from = iso(i.From), values, other = other > 0 ? other : (long?)null };
                        });
                    }
                    break;
                }
            case "geo": {
                    if (withPoints) {
                        points = store.AnalyseGeoSpread(log, property!, interval, from, to, false, true).Select(i => {
                            var spread = i.HasValue ? i.Value : GeoSpread.None;
                            return (object)new {
                                from = iso(i.From), count = spread.Count, latitude = spread.HasCenter ? spread.Center.Latitude : (double?)null,
                                longitude = spread.HasCenter ? spread.Center.Longitude : (double?)null, standardDistanceMeters = finite(spread.StandardDistanceMeters),
                            };
                        });
                    }
                    var all = store.AnalyseCombinedGeoSpread(log, property!, interval, from, to);
                    var whole = all.HasValue ? all.Value : GeoSpread.None;
                    answer["count"] = whole.Count;
                    if (whole.HasCenter) {
                        (answer["latitude"], answer["longitude"], answer["standardDistanceMeters"]) = (whole.Center.Latitude, whole.Center.Longitude, finite(whole.StandardDistanceMeters));
                        (answer["south"], answer["north"], answer["west"], answer["east"]) = (finite(whole.South), finite(whole.North), finite(whole.West), finite(whole.East));
                    }
                    break;
                }
            case "heatmap": {
                    if (withPoints) points = store.AnalyseGeoHeatmap(log, property!, interval, from, to, false, true).Select(i => (object)new { from = iso(i.From), value = i.HasValue ? i.Value.Total : 0 });
                    var all = store.AnalyseCombinedGeoHeatmap(log, property!, interval, from, to);
                    answer["total"] = all.HasValue ? all.Value.Total : 0;
                    // the cells with the most in them: each a square of ground, by its middle
                    answer["cells"] = (all.HasValue ? all.Value.Cells : []).OrderByDescending(c => c.Count).Take(top)
                        .Select(c => new { latitude = c.Cell.CenterLatitude, longitude = c.Cell.CenterLongitude, count = c.Count });
                    break;
                }
        }
        if (points != null) answer["points"] = points.ToArray();
        // what has no value is left out, as in every other answer
        return answer.Where(kv => kv.Value != null).ToDictionary(kv => kv.Key, kv => kv.Value);
    }

    static T valueOr<T>(Interval<T> interval, T otherwise) => interval.HasValue ? interval.Value : otherwise;

    // how many intervals of a length a statistic of a resolution keeps (LogSettings.ResolutionRowStats)
    static int keptIntervals(IntervalType type, int resolution) => resolution * type switch {
        IntervalType.Hour => 48,
        IntervalType.Week => 52,
        _ => 60,
    };

    static IntervalType intervalOf(JsonElement o, TimeSpan range) {
        if (ToolJson.Text(o, "interval")?.Trim() is { Length: > 0 } named) {
            return Enum.TryParse<IntervalType>(named, true, out var given) && Enum.IsDefined(given) ? given
                : throw new OperationRefusedException(400, "interval is \"minute\", \"hour\", \"day\", \"week\" or \"month\", not \"" + named + "\".");
        }
        return range <= TimeSpan.FromHours(3) ? IntervalType.Minute : range <= TimeSpan.FromDays(4) ? IntervalType.Hour
            : range <= TimeSpan.FromDays(180) ? IntervalType.Day : range <= TimeSpan.FromDays(3 * 365) ? IntervalType.Week : IntervalType.Month;
    }

    // ---------------------------------------------------------------- time and options

    // last (so long, ending now), else from and to, each left out for the last 24 hours ending at to, and now
    static (DateTime From, DateTime To) range(JsonElement o, DateTime nowUtc) {
        if (span(o, "last") is TimeSpan last) return (nowUtc - last, nowUtc);
        var to = time(o, "to") ?? nowUtc;
        var from = time(o, "from") ?? to - defaultRange;
        if (from >= to) throw new OperationRefusedException(400, "The time range is empty: from is not before to.");
        return (from, to);
    }

    static DateTime? time(JsonElement o, string name) {
        if (ToolJson.Given(o, name) is not { } v) return null;
        if (v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out var ms)) return DateTime.UnixEpoch.AddMilliseconds(ms);
        if (v.ValueKind == JsonValueKind.String && DateTime.TryParse(v.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var at)) return at;
        throw new OperationRefusedException(400, name + " is a time as ISO text, or milliseconds since 1970.");
    }

    static TimeSpan? span(JsonElement o, string name) {
        if (ToolJson.Given(o, name) is not { } v) return null;
        double? ms = null;
        if (v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out var number)) ms = number;
        else if (v.ValueKind == JsonValueKind.String && Span().Match(v.GetString()!) is { Success: true } m) {
            ms = double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) * m.Groups[2].Value.ToLowerInvariant() switch { "s" => 1000d, "m" => 60_000d, "h" => 3_600_000d, "d" => 86_400_000d, _ => 7 * 86_400_000d };
        }
        if (ms is not > 0 || ms > TimeSpan.FromDays(36500).TotalMilliseconds) throw new OperationRefusedException(400, name + " is how far back from now: \"30m\", \"24h\", \"7d\", \"4w\", or a number of milliseconds.");
        return TimeSpan.FromMilliseconds(ms.Value);
    }

    static bool same(string? a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
    static string said(string? name, string key) => string.IsNullOrWhiteSpace(name) ? key : name;
    static double? finite(double value) => double.IsFinite(value) ? value : null;
    static string? iso(DateTime? value) => value is DateTime v ? DateTime.SpecifyKind(v, DateTimeKind.Utc).ToString("o") : null;

    [GeneratedRegex(@"^\s*(\d+(?:\.\d+)?)\s*(s|m|h|d|w)\s*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Span();
}
