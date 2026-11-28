import { send } from "./channel";
import type { IoActivity } from "./dashboard";

export interface OverviewContainer {
  id: string;
  name: string;
  state: string;
  nodeCount?: number | null;
  provider?: string | null;
}

/** One drive the server has folders on, and what puts it there. */
export interface DriveInfo {
  name: string;
  label?: string | null;
  format?: string | null;
  totalBytes: number;
  freeBytes: number;
  /** what of the server lives on it: "website", "temp", or a database name */
  uses: string[];
}

export interface ServerOverview {
  serverName?: string | null;
  version: string;
  upTimeMs: number;
  machine: string;
  os: string;
  runtime: string;
  processorCount: number;
  processMemoryBytes: number;
  managedMemoryBytes: number;
  adminPath: string;
  settingsFile: string;
  defaultDatabase?: string | null;
  restart: { canSoftRestart: boolean; canStopHost: boolean };
  /** the process itself: what it is, since when, and how the runtime is set up */
  processId: number;
  processName: string;
  processStartedUtc?: string | null;
  threadCount?: number | null;
  processArchitecture: string;
  osArchitecture: string;
  serverGC: boolean;
  gcMode: string;
  /** what the runtime believes it may grow to; a container limit shows up here and nowhere else */
  memoryLimitBytes: number;
  environment?: string | null;
  workingFolder: string;
  tempFolder?: string | null;
  utcOffsetMinutes: number;
  timeZone: string;
  serverTimeUtc: string;
  disks: DriveInfo[];
  containers: OverviewContainer[];
  serverLog: { timeUtc: string; message: string }[];
  startupExceptions: { container: string; message: string; timeUtc?: string | null }[];
  criticalErrorLogs?: CriticalErrorLog[];
}

export interface CriticalErrorLog {
  storeId: string;
  databases: string[];
  fileKey: string;
  storage?: string | null;
  sizeBytes: number;
  entries: number;
  complete: boolean;
  latestUtc?: string | null;
}

export interface CriticalErrorLogContent {
  log: CriticalErrorLog;
  shownBytes: number;
  text: string;
}

export function fetchServerOverview(): Promise<ServerOverview> {
  return send<ServerOverview>("server.overview");
}

export function readCriticalErrorLog(storeId: string): Promise<CriticalErrorLogContent> {
  return send<CriticalErrorLogContent>("criticalErrors.read", { storeId });
}

export function clearCriticalErrorLog(storeId: string): Promise<{ cleared: boolean }> {
  return send<{ cleared: boolean }>("criticalErrors.clear", { storeId });
}

/** One reading of the process: what the overview's memory and cpu graph is drawn from. */
export interface ServerLive {
  sampledUtc: string;
  managedMemory: number;
  processMemory: number;
  /** cumulative ms of cpu time, all cores together */
  processorTimeMs: number;
  processorCount: number;
  /** the drive the databases are written to; 0 when the server has no local folder to report on */
  diskTotalBytes: number;
  diskFreeBytes: number;
  diskName?: string | null;
  /** every storage provider summed, cumulative; unset from an older server */
  io?: IoActivity;
}

export interface ProcessActionResult {
  started: boolean;
  message: string;
}

export function collectGarbage(): Promise<ProcessActionResult> {
  return send<ProcessActionResult>("memory.collectGarbage");
}

export function softRestart(): Promise<ProcessActionResult> {
  return send<ProcessActionResult>("server.softRestart");
}

export function stopHost(): Promise<ProcessActionResult> {
  return send<ProcessActionResult>("server.stopHost");
}
