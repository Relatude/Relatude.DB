// The landing page of one database. Two calls, because they cost very different amounts (see
// UIDashboard.cs): the full picture once, and a cheap sample every couple of seconds that the page
// turns into rates.

import { send } from "./channel";
import type { ModelKind, SourceType } from "./datamodel";

/**
 * One node type and how much of the database is it, counted both ways: `count` is the nodes whose
 * own type this is, `countAll` those plus every node of a type below it. A parent and its children
 * both count the same nodes in `countAll`, so the two are never mixed in one picture - that is what
 * the content panel's "include inherited" switch chooses between.
 */
export interface TypeCount {
  id: string;
  name: string;
  full: string;
  count: number;
  countAll: number;
  kind: ModelKind;
  /** the icon the type is shown with, its own or the closest base type's: a name of the icon library or SVG source; null for none */
  icon?: string | null;
  isInterface: boolean;
  sourceId: string;
  /** the types this one is directly under, base type excluded; empty means it is outermost */
  parents: string[];
}

export interface FileSizes {
  database: number;
  state: number;
  logs: number;
  backups: number;
  secondary: number;
}

export interface ScheduledRecovery {
  dueUtc: string | null;
  step: "RestartDatabase" | "RestartServer" | "RestartProcess";
  incident: number;
  incidents: number;
  /** the regular steps are used up and the database is opened again until another process lets go of its files */
  waitingForRelease?: boolean;
}

export interface DashboardInfo {
  open: boolean;
  state: string;
  name: string;
  storeId: string;
  startupError: {
    timeUtc: string | null;
    message: string;
    /** what held it: a lease on its blob storage (which can be broken here), a file, or neither */
    heldBy?: "lease" | "file" | null;
  } | null;
  recovery?: ScheduledRecovery | null;
  files: FileSizes;
  engines: { textIndex: string; valueIndex: string; queue: string; semanticIndex?: string | null };
  uptimeMs?: number;
  startUpMs?: number;
  openedUtc?: string | null;
  firstChangeUtc?: string | null;
  lastChangeUtc?: string | null;
  datamodel?: { nodeTypes: number; properties: number; relations: number; indexes: number };
  types?: TypeCount[];
  /** the model sources, in load order: the colour set on one, or its position, decides its colour (see sourceColors) */
  sources?: { id: string; name: string; type: SourceType; color: string | null }[];
  maintenance?: {
    actionsNotInState: number;
    truncatableActions: number;
    indexesOutOfSync: number;
    runningRewrite: string | null;
  };
  cache?: {
    nodeCacheSizePercentage: number;
    nodeCacheHits: number;
    nodeCacheMisses: number;
    nodeCacheOverflows: number;
    setCacheSizePercentage: number;
    setCacheHits: number;
    setCacheMisses: number;
    setCacheOverflows: number;
    aggregateCacheCount: number;
    aggregateCacheHits: number;
    aggregateCacheMisses: number;
    /** unset when the server is older than this page: it started being sent with the memory detail */
    aggregateCacheOverflows?: number;
  };
  ai?: { provider: string | null; embeddingModel: string | null } | null;
  relationTypes?: number;
}

/** Cumulative since the provider was created: reads and writes made through it, and the bytes they moved. */
export interface IoCounters {
  reads: number;
  writes: number;
  bytesRead: number;
  bytesWritten: number;
}

export interface IoProviderCounters extends IoCounters {
  id: string;
  name: string;
  type: string;
}

/** Every storage provider of the server summed, and each of them on its own. */
export interface IoActivity extends IoCounters {
  providers: IoProviderCounters[];
}

/** The caches' own counts, cumulative since they were last cleared: a drop means they were cleared. */
export interface LiveCacheCounters {
  nodeCacheHits: number;
  nodeCacheMisses: number;
  nodeCacheOverflows: number;
  setCacheHits: number;
  setCacheMisses: number;
  setCacheOverflows: number;
  aggregateCacheCount: number;
  aggregateCacheHits: number;
  aggregateCacheMisses: number;
  aggregateCacheOverflows: number;
}

export interface DashboardLive {
  open: boolean;
  state: string;
  /** When the counters were read, which is what the rates are measured against. */
  sampledUtc: string;
  nodeCount?: number;
  /** Every stored revision, a node without revisions counting as one. Unset when the server is older than this page. */
  revisionCount?: number;
  /** The inner nodes of embedded properties, in every revision, nested ones included. */
  embeddedNodeCount?: number;
  /** Nodes marked deleted in their meta, still stored until they are deleted for good. */
  markedDeletedNodeCount?: number;
  relationCount?: number;
  /** Cumulative since the caches were last cleared: a drop means a reset, not negative traffic. */
  queries?: number;
  transactions?: number;
  actions?: number;
  nodeReads?: number;
  /**
   * The server process, not this database: one heap serves every database on it. A level rather
   * than a counter, so the graph plots the samples themselves instead of their difference.
   */
  managedMemory?: number;
  processMemory?: number;
  /**
   * CPU time the server process has used so far, in ms, summed over its cores - cumulative, so two
   * readings a known time apart give a share of the machine. `processorCount` is what to divide by.
   */
  processorTimeMs?: number;
  processorCount?: number;
  nodeCacheCount?: number;
  nodeCacheSize?: number;
  setCacheCount?: number;
  setCacheSize?: number;
  tasksQueued?: number;
  /** Set only while the database is opening: how far it has come. */
  opening?: OpeningProgress | null;
  conversions?: { running: number; queued: number; failed: number };
  activities?: { id?: number; parentId?: number; depth?: number; category: string; description: string | null; percentageProgress: number | null }[];
  /** The server's storage providers, all of them: cumulative like the counters; unset from an older server. */
  io?: IoActivity;
  /** The caches' hits and misses on the live cadence; unset from an older server. */
  cache?: LiveCacheCounters;
}

/**
 * An open in progress. The first part of an open happens before the store exists - the model is
 * loaded and the mappers are built - and only says what it is doing (`step`); the percentage and the
 * estimate arrive once the store starts reading its state, and are 0 until then.
 */
export interface OpeningProgress {
  progressPercentage: number;
  /** what is left of the store's estimate, counted down on the server; 0 when there is none */
  timeRemainingMs: number;
  timeElapsedMs: number;
  /** when the open began, for a clock that moves between samples; unset from an older server */
  sinceUtc?: string | null;
  /** what the open is busy with, one line; unset from an older server */
  step?: string | null;
}

export function fetchDashboard(storeId: string): Promise<DashboardInfo> {
  return send<DashboardInfo>("dashboard.read", { storeId });
}

export interface ClearCacheResult {
  /** What the node and result set caches held when they were emptied. */
  entriesCleared: number;
  freedBytes: number;
  managedBytes: number;
  elapsedMs: number;
}

/**
 * Empties this database's node, result set and index caches, and collects what they held. The
 * counters above start over, so the rate graph shows a gap rather than a drop, and the indexes
 * warm again in the background.
 */
export function clearCaches(storeId: string): Promise<ClearCacheResult> {
  return send<ClearCacheResult>("dashboard.clearCache", { storeId });
}

/** A blob on one of the database's storages that someone holds a lease on. */
export interface DatabaseLease {
  ioId: string;
  storage: string;
  key: string;
  state: string; // leased | breaking
  /** never ends by itself: left by an older version, or taken by another tool */
  infinite: boolean;
  /** held by this server for a file it has open */
  heldHere: boolean;
}

/** The leased blobs on every blob storage of the database, and the one its last open waited for. */
export function fetchDatabaseLeases(storeId: string): Promise<{ open: boolean; blockedBy: string | null; leases: DatabaseLease[] }> {
  return send<{ open: boolean; blockedBy: string | null; leases: DatabaseLease[] }>("dashboard.leases", { storeId });
}

/** Breaks these leases (never the server's own) and, with open, starts the database again. */
export function breakDatabaseLeases(
  storeId: string,
  leases: { ioId: string; key: string }[],
  open: boolean,
): Promise<{ broken: number; skipped: number; errors: string[]; opening: boolean }> {
  return send<{ broken: number; skipped: number; errors: string[]; opening: boolean }>("dashboard.breakLeases", { storeId, leases, open });
}
