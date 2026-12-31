// The activity logs of one database: what is recorded, the entries themselves, and the statistics
// kept next to them. Every log describes its own columns and its own graphable series (UILogs.cs on
// the server), so nothing here names a log, a column or a statistic - adding one on the server adds
// it to the UI.

import { adminBase } from "./base";
import { send } from "./channel";

/** How a log value is stored, which is all the client needs to know to format it. */
export type LogDataType = "DateTime" | "TimeSpan" | "String" | "Integer" | "Double" | "Bytes" | "GeoCoordinate";

/**
 * How a statistic is drawn. Decided on the server from the statistic and the data type: "geo" is
 * the centre and spread of a column of positions, "heatmap" its counts per cell of a grid. "histogram"
 * is of the whole range (the summary's bars), its points the number of values in each interval.
 */
export type SeriesKind = "count" | "sum" | "avgminmax" | "full" | "median" | "histogram" | "groups" | "geo" | "heatmap";

/** The buckets a statistic is kept in; the range picker chooses one. */
export type IntervalType = "Second" | "Minute" | "Hour" | "Day" | "Week" | "Month";

export interface LogColumn {
  key: string;
  name: string;
  dataType: LogDataType;
}

/** One graph a log can draw. `property` is null for the log's own entry count. */
export interface LogSeries {
  property: string | null;
  statistic: string;
  kind: SeriesKind;
  label: string;
  dataType: LogDataType;
  /** What the numbers are in when it is not what the column holds: "meters" for distances from a column of positions. */
  unit?: string | null;
}

/**
 * What the server says about a log beside its figures, when there is something to say: busy for more than a
 * moment (with what, since when), or its entries not reaching its files, or entries it let go of.
 */
export interface LogCondition {
  busyWith: string | null;
  busySinceUtc: string | null;
  writeProblem: string | null;
  writeProblemSinceUtc: string | null;
  droppedEntries: number;
}

export interface LogInfo {
  key: string;
  name: string;
  enabledLog: boolean;
  enabledStatistics: boolean;
  /** What the settings file holds: what this log records again after a restart. */
  savedLog: boolean;
  savedStatistics: boolean;
  firstRecordUtc: string | null;
  lastRecordUtc: string | null;
  logBytes: number;
  statisticsBytes: number;
  totalBytes: number;
  /** The figures the log gave last: it was busy, and they were not waited for. */
  stale?: boolean;
  condition?: LogCondition | null;
  maxAgeInDays: number;
  maxSizeInMb: number;
  columns: LogColumn[];
  series: LogSeries[];
}

export interface LogsInfo {
  open: boolean;
  state: string;
  scansRecording: boolean;
  /** Queries faster than this are not recorded; 0 records every one of them. */
  minQueryDurationMs: number;
  savedMinQueryDurationMs: number;
  /** false when configuration decides the recording settings, so saving them here would not hold. */
  canSave: boolean;
  totalBytes: number;
  logs: LogInfo[];
}

export interface LogEntry {
  timestampUtc: string;
  values: Record<string, unknown>;
}

export interface LogPage {
  /** Entries in the range, or - when a search was made - entries in it that the search matched. */
  total: number;
  skip: number;
  take: number;
  /** true when a search narrowed the page, so `total` counts matches rather than entries. */
  searched: boolean;
  entries: LogEntry[];
}

export interface SeriesPoint {
  fromUtc: string;
  /** false for an interval nothing was recorded in: a gap, not a zero. */
  hasValue: boolean;
  value: number | null;
  min?: number | null;
  max?: number | null;
  sum?: number | null;
  count?: number | null;
  /** kind "groups" only: the count per value in this interval. */
  values?: Record<string, number>;
  /** kind "geo" only: where the centre of the interval's positions was, the axes of their spread, and how far the centre was from the centre of the whole range. */
  latitude?: number | null;
  longitude?: number | null;
  major?: number | null;
  minor?: number | null;
  bearing?: number | null;
  drift?: number | null;
}

/** A heatmap's cells as they travel: packed, the way the map's own points do (see server/query.ts). */
export interface HeatmapCells {
  count: number;
  /** int32 pairs, latitude then longitude, at ten million to the degree (base64) */
  centres: string;
  /** float64 counts (base64) */
  counts: string;
  /** one byte per cell: its level (base64) */
  levels: string;
}

export interface Hotspot {
  latitude: number;
  longitude: number;
  count: number;
  share: number;
  level: number;
  heightMeters: number;
  perSquareKilometre: number;
}

export interface SeriesSummary {
  total?: number;
  avg?: number;
  min?: number | null;
  max?: number | null;
  sum?: number;
  count?: number;
  groups?: { name: string; count: number }[];
  // kinds "median" and "histogram"; the bars are the histogram's, each up to where the next begins
  median?: number;
  p90?: number;
  p95?: number;
  p99?: number;
  bars?: { from: number; to: number; count: number }[];
  // kind "geo": the centre and spread of the whole range (see GeoSpread on the server)
  latitude?: number | null;
  longitude?: number | null;
  standardDistance?: number | null;
  major?: number | null;
  minor?: number | null;
  bearing?: number | null;
  concentration?: number;
  south?: number | null;
  north?: number | null;
  west?: number | null;
  east?: number | null;
  // kind "heatmap": the whole range in one grid
  level?: number;
  cells?: HeatmapCells;
  hotspots?: Hotspot[];
  halfWithinSquareMeters?: number;
  nineTenthsWithinSquareMeters?: number;
}

export interface SeriesData {
  logKey: string;
  property: string | null;
  statistic: string;
  kind: SeriesKind;
  interval: IntervalType;
  fromUtc: string;
  toUtc: string;
  /** true when the range asked for reaches further back than the statistic keeps. */
  clamped: boolean;
  enabledStatistics: boolean;
  groups: string[];
  summary: SeriesSummary | null;
  points: SeriesPoint[];
}

export interface TraceEntry {
  timestampUtc: string;
  type: "Info" | "Warning" | "Error" | "Backup";
  text: string;
  details: string | null;
}

export interface StartupError {
  timeUtc: string | null;
  message: string;
  details: string | null;
}

export interface TraceInfo {
  /** the lines come from a database that is open or opening, and more will follow */
  open: boolean;
  /**
   * Set when the database is not running and the lines are what it said last, before it was closed
   * or failed to open: when that was. Unset from an older server, which sends no lines then.
   */
  keptUtc?: string | null;
  entries: TraceEntry[];
  startupError: StartupError | null;
}

export interface ScanInfo {
  recording: boolean;
  open: boolean;
  hits: { name: string; count: number }[];
}

export function fetchLogsInfo(storeId: string): Promise<LogsInfo> {
  return send<LogsInfo>("logs.info", { storeId });
}

/** What a search may say, as the page shows it under the search box. */
export const searchHelp = [
  ["timeout", "an entry with this anywhere in it"],
  ["get*nodes", "* is any run of characters, ? exactly one"],
  ['"could not open"', "a phrase, since a space is otherwise two terms"],
  ["error -shutdown", "both hold: one anywhere, the other nowhere"],
  ["type:error", "one column, by its name or its key"],
  ["position:59.91,10.75~2km", "a position within that distance of a place (m or km)"],
] as const;

/**
 * Whether a value holds what was typed into a search or a filter field.
 *
 * The same rule the server searches by, so the filter row under the column headings and the
 * search box above the table agree: the text is looked for anywhere in the value, and `*` (any
 * run of characters) and `?` (exactly one) stand for what is not being typed out. Both sides are
 * lower-cased by the caller when case is not being told apart.
 */
export function matchesTerm(text: string, term: string): boolean {
  if (term.length === 0) return true;
  if (!/[*?]/.test(term)) return text.includes(term);
  // the pattern covers the whole of the text, so it is padded to mean "anywhere in it"
  return matchesWildcard(text, "*" + term + "*");
}

function matchesWildcard(text: string, pattern: string): boolean {
  let t = 0;
  let p = 0;
  let starP = -1; // the last * met, to come back to when the run after it does not fit
  let starT = 0;
  while (t < text.length) {
    if (p < pattern.length && (pattern[p] === "?" || pattern[p] === text[t])) {
      t++;
      p++;
    } else if (p < pattern.length && pattern[p] === "*") {
      starP = p++;
      starT = t;
    } else if (starP >= 0) {
      p = starP + 1;
      t = ++starT;
    } else {
      return false;
    }
  }
  while (p < pattern.length && pattern[p] === "*") p++;
  return p === pattern.length;
}

/** Turns recording, statistics, or both on or off. Omitted switches are left alone. */
export function enableLog(storeId: string, logKey: string, change: { log?: boolean; statistics?: boolean }): Promise<{ log: boolean; statistics: boolean }> {
  return send<{ log: boolean; statistics: boolean }>("logs.enable", {
    storeId,
    logKey,
    log: change.log ?? null,
    statistics: change.statistics ?? null,
  });
}

/** Deletes recorded entries, statistics, or both; a null logKey covers every log. */
export function clearLog(storeId: string, logKey: string | null, what: { log: boolean; statistics: boolean }): Promise<{ cleared: boolean }> {
  return send<{ cleared: boolean }>("logs.clear", { storeId, logKey, log: what.log, statistics: what.statistics });
}

/** Re-aggregates the statistics from the log files, covering entries recorded while they were off. */
export function rebuildStatistics(storeId: string, logKey: string): Promise<{ rebuilt: boolean }> {
  return send<{ rebuilt: boolean }>("logs.rebuildStatistics", { storeId, logKey });
}

/**
 * The way past a log that is stuck: every log of the database that is free within a moment writes out and
 * closes its files, and each that stays busy is replaced by a fresh one on the same files.
 */
export function releaseLogs(storeId: string): Promise<{ released: string[]; replaced: string[] }> {
  return send<{ released: string[]; replaced: string[] }>("logs.release", { storeId });
}

/** Leaves queries faster than this out of the query log; 0 records every one of them. */
export function setMinQueryDuration(storeId: string, ms: number): Promise<{ ms: number }> {
  return send<{ ms: number }>("logs.minDuration", { storeId, ms });
}

/**
 * Writes what every log is recording right now into the settings file, so a restart brings it back.
 * The database is not reopened: the switches are already live, this only makes them survive.
 */
export function saveLogSettings(storeId: string): Promise<{ saved: boolean; logs: number; recording: number }> {
  return send<{ saved: boolean; logs: number; recording: number }>("logs.save", { storeId });
}

/** Puts every switch back to what the settings file holds - the other half of saving. */
export function restoreLogSettings(storeId: string): Promise<{ restored: boolean; recording: number }> {
  return send<{ restored: boolean; recording: number }>("logs.restore", { storeId });
}

/**
 * Downloads a log as tab separated text: the range between the two bounds, or - with both left
 * null - the whole log. A search narrows the file to the entries matching it, the same ones the
 * table is showing. This is not a command but a file, so it goes to a route of its own and comes
 * back as an attachment the browser saves.
 */
export async function downloadLogTsv(
  storeId: string,
  logKey: string,
  fromUtc: string | null,
  toUtc: string | null,
  search?: string,
  caseSensitive?: boolean,
): Promise<void> {
  const response = await fetch(`${adminBase}/ui/log-tsv`, {
    method: "POST",
    headers: { "content-type": "application/json" },
    body: JSON.stringify({ storeId, logKey, fromUtc, toUtc, search: search ?? null, caseSensitive: caseSensitive ?? false }),
  });
  if (!response.ok) {
    let message = `The download failed (HTTP ${response.status}).`;
    try {
      const body = await response.json();
      if (typeof body?.error === "string") message = body.error;
    } catch {
      // not json, keep the default message
    }
    throw new Error(message);
  }
  const blob = await response.blob();
  const url = URL.createObjectURL(blob);
  try {
    const link = document.createElement("a");
    link.href = url;
    link.download = filenameOf(response.headers.get("content-disposition")) ?? `${logKey}-log.tsv`;
    link.click();
  } finally {
    URL.revokeObjectURL(url);
  }
}

function filenameOf(contentDisposition: string | null): string | null {
  const match = contentDisposition?.match(/filename="([^"]+)"/);
  return match ? match[1] : null;
}

export function recordScans(storeId: string, enable: boolean): Promise<{ recording: boolean }> {
  return send<{ recording: boolean }>("logs.scansRecord", { storeId, enable });
}
