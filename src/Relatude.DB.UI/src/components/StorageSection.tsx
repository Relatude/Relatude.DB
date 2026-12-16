import { useCallback, useEffect, useRef, useState } from "react";
import {
  IconChartHistogram,
  IconCircleCheck,
  IconCopy,
  IconDatabase,
  IconDatabaseExport,
  IconDatabaseImport,
  IconDatabasePlus,
  IconDeviceFloppy,
  IconFlask,
  IconFolder,
  IconDownload,
  IconFileSearch,
  IconFolderDown,
  IconFolderUp,
  IconGauge,
  IconHistory,
  IconPhotoCancel,
  IconReplace,
  IconTextRecognition,
  IconRefresh,
  IconRestore,
  IconTools,
  IconTrash,
} from "@tabler/icons-react";
import { runWithProgress, showChoice, showConfirm, showError, showInfo, showPrompt } from "../dialogs";
import { useProgressTask } from "./DialogHost";
import { deleteFiles, downloadUrl, fetchIoList, pickDirectory, uploadEntries, type IoInfo } from "../server/files";
import {
  compareWithStore,
  folderFromFileList,
  folderFromHandle,
  scanStoreFolder,
  storeLayoutExample,
  type LocalFolder,
  type StoreFolderScan,
} from "../server/fileStoreUpload";
import { fetchLatestBenchmark, runStorageBenchmark, type BenchmarkRun } from "../server/benchmark";
import { BenchmarkReportDialog, BenchmarkSetupDialog, BenchmarkSummary } from "./StorageBenchmark";
import { waitForSharedJob } from "../server/sharedTasks";
import { fetchHistoryInfo, rebuildHistory, type HistoryInfo } from "../server/history";
import { openInSettings } from "../navigate";
import {
  addDemoContent,
  backupNow,
  databaseDownloadUrl,
  fetchEncryptionInfo,
  isEncryptedDatabaseFile,
  keepDownloadOptions,
  logFileReadable,
  newEncryptionKey,
  deleteConvertedFiles,
  downloadFileStorage,
  fetchBackupList,
  fetchConvertedInfo,
  fetchDemoInfo,
  fetchDbFileInfo,
  fetchFileStorages,
  fetchFileStoreChoices,
  fetchMaintenanceInfo,
  rebuildTextIndex,
  revertToBackup,
  runFileScan,
  saveStateSnapshot,
  truncateDatabase,
  uploadDatabase,
  type BackupFile,
  type BackupList,
  type DbFileInfo,
  type DemoContentInfo,
  type DuplicateResult,
  type FileStorageInfo,
  type FileStoreChoice,
  type MaintenanceInfo,
  type TimeTravelResult,
  type UnreferencedResult,
} from "../server/storage";
import type { DatabaseInfo } from "../server/serverInfo";
import { TimeTravelDialog } from "./TimeTravelDialog";
import { NodeSizesDialog } from "./NodeSizesDialog";
import { describeFileStore, RewriteFilesDialog, type RewriteChoice } from "./RewriteFilesDialog";
import { FileAuditDialog, type FileAuditChoice } from "./FileAuditDialog";
import { useLive } from "../live";
import { formatBytes, formatCount, formatDuration, formatTime } from "../format";

export function StorageSection({ db }: { db: DatabaseInfo }) {
  const [backups, setBackups] = useState<BackupList | null>(null);
  const [dbFile, setDbFile] = useState<DbFileInfo | null>(null);
  const [maintenance, setMaintenance] = useState<MaintenanceInfo | null>(null);
  const [fileStorages, setFileStorages] = useState<FileStorageInfo[]>([]);
  const [demo, setDemo] = useState<DemoContentInfo | null>(null);
  const [demoCount, setDemoCount] = useState("1000");
  const [demoWikipedia, setDemoWikipedia] = useState(false);
  const [demoMessage, setDemoMessage] = useState<string | null>(null);
  const [truncate, setTruncate] = useState(false);
  const [keepForever, setKeepForever] = useState(false);
  // whether the go-back-in-time dialog is up; it finds the files and moments it offers itself
  const [timeTravel, setTimeTravel] = useState(false);
  // whether the node size dialog is up; it measures the database itself when it opens
  const [nodeSizes, setNodeSizes] = useState(false);
  // the file stores the rewrite dialog offers, while it is up
  const [rewriteStores, setRewriteStores] = useState<FileStoreChoice[] | null>(null);
  const [auditOptions, setAuditOptions] = useState(false);
  const [benchmarkStorages, setBenchmarkStorages] = useState<IoInfo[] | null>(null);
  const [benchmark, setBenchmark] = useState<BenchmarkRun | null>(null);
  const [benchmarkOpen, setBenchmarkOpen] = useState(false);
  const [benchmarkMessage, setBenchmarkMessage] = useState<string | null>(null);
  const shown = useRef(true);
  const [message, setMessage] = useState<string | null>(null); // the backups panel
  const [dbFileMessage, setDbFileMessage] = useState<string | null>(null); // the database file panel
  const [maintenanceMessage, setMaintenanceMessage] = useState<string | null>(null);
  const [history, setHistory] = useState<HistoryInfo | null>(null);
  const [filesMessage, setFilesMessage] = useState<string | null>(null);
  const [error, setError] = useState<string | null>(null);
  const uploadInput = useRef<HTMLInputElement>(null);
  const storeFolderInput = useRef<HTMLInputElement>(null);
  // The long jobs here can be put away in the top bar and go on running, so their buttons read the
  // task store rather than a local flag: leaving this page and coming back must not offer to start a
  // second copy of a job that is still going. What stays modal is what closes or replaces the
  // database under the UI (reverting to a backup), where there is nothing to carry on with meanwhile.
  const demoKey = `demo:${db.id}`;
  const truncateKey = `truncate:${db.id}`;
  const backupKey = `backup:${db.id}`;
  const stateKey = `state:${db.id}`;
  const reindexKey = `reindex:${db.id}`;
  const auditKey = `audit:${db.id}`;
  const duplicatesKey = `duplicates:${db.id}`;
  const rewriteKey = `rewrite:${db.id}`;
  const convertedKey = `converted:${db.id}`;
  const storageDownloadKey = `storage-download:${db.id}`;
  const storageUploadKey = `storage-upload:${db.id}`;
  const uploadKey = `db-upload:${db.id}`;
  const dbDownloadKey = `db-download:${db.id}`;
  const benchmarkKey = `benchmark:${db.id}`;
  const demoTask = useProgressTask(demoKey);
  const truncateTask = useProgressTask(truncateKey);
  const backupTask = useProgressTask(backupKey);
  const stateTask = useProgressTask(stateKey);
  const reindexTask = useProgressTask(reindexKey);
  const auditTask = useProgressTask(auditKey);
  const duplicatesTask = useProgressTask(duplicatesKey);
  const rewriteTask = useProgressTask(rewriteKey);
  const convertedTask = useProgressTask(convertedKey);
  const storageDownloadTask = useProgressTask(storageDownloadKey);
  const storageUploadTask = useProgressTask(storageUploadKey);
  const uploadTask = useProgressTask(uploadKey);
  const dbDownloadTask = useProgressTask(dbDownloadKey);
  const benchmarkTask = useProgressTask(benchmarkKey);
  const demoRunning = demoTask?.status === "running";
  const truncateRunning = truncateTask?.status === "running";
  const backupRunning = backupTask?.status === "running";
  const stateRunning = stateTask?.status === "running";
  const reindexRunning = reindexTask?.status === "running";
  const auditRunning = auditTask?.status === "running";
  const duplicatesRunning = duplicatesTask?.status === "running";
  const rewriteRunning = rewriteTask?.status === "running";
  const convertedRunning = convertedTask?.status === "running";
  const storageDownloadRunning = storageDownloadTask?.status === "running";
  const storageUploadRunning = storageUploadTask?.status === "running";
  const storeUploadTarget = fileStorages.find((s) => s.isDefault && s.folder != null) ?? null;
  const uploadRunning = uploadTask?.status === "running";
  const dbDownloadRunning = dbDownloadTask?.status === "running";
  const benchmarkRunning = benchmarkTask?.status === "running";

  useEffect(() => {
    shown.current = true;
    return () => {
      shown.current = false;
    };
  }, []);

  const load = useCallback(() => {
    fetchBackupList(db.id)
      .then((list) => {
        setBackups(list);
        setError(null);
      })
      .catch((e) => setError(e instanceof Error ? e.message : String(e)));
    fetchDbFileInfo(db.id)
      .then(setDbFile)
      .catch(() => {});
    fetchMaintenanceInfo(db.id)
      .then(setMaintenance)
      .catch(() => {});
    fetchHistoryInfo(db.id)
      .then(setHistory)
      .catch(() => setHistory(null));
    fetchFileStorages(db.id)
      .then(setFileStorages)
      .catch(() => {});
    fetchDemoInfo(db.id)
      .then(setDemo)
      .catch(() => {});
    fetchLatestBenchmark(db.id)
      .then(setBenchmark)
      .catch(() => {});
  }, [db.id]);
  useEffect(load, [load]);
  // a queued rebuild drains over minutes: while tasks are outstanding the server keeps the panel
  // posted, and stops the moment the queues are empty
  useLive<MaintenanceInfo>("store.maintenanceInfo", { storeId: db.id }, setMaintenance, { enabled: !!maintenance?.tasksQueued });

  async function onBackupNow() {
    // the backup is written by the server while the database stays open, so it can be put in the
    // top bar: what is being waited for is the server finishing, not the UI staying still. It is
    // queued as a task there and followed through the queue (see waitForSharedJob), so it goes on
    // counting in every session's top bar - this one after a reload too. Nothing stops it once queued.
    const done = await runWithProgress(
      `Backup ${db.name}`,
      async (ctl) => {
        ctl.set({ label: "Requesting backup…" });
        await backupNow(db.id, truncate, keepForever, ctl.taskId);
        await waitForSharedJob(ctl);
        return true;
      },
      { minimizable: true, key: backupKey, cancellable: false },
    );
    if (done) setMessage("Backup created.");
    load();
  }

  async function onDeleteBackup(backup: BackupFile) {
    if (!backups) return;
    const { ok } = await showConfirm(
      "Delete backup",
      `Delete "${backup.name}" (${formatBytes(backup.size)})? The database itself is untouched, but this copy of it is gone for good.`,
      { confirmLabel: "Delete", danger: true },
    );
    if (!ok) return;
    const result = await deleteFiles(backups.ioId, [backup.key]);
    if (result.errors.length > 0) showError("Could not delete the backup", result.errors[0]);
    load();
  }

  async function onRevertBackup(backup: BackupFile) {
    const choice = await showConfirm(
      "Revert to backup",
      `Replace the current database with "${backup.name}"? The backup is copied into place as the new current database file; the old one is kept as an older version.`,
      { confirmLabel: "Revert", danger: true },
    );
    if (!choice.ok) return;
    // an encrypted backup the database has no key for: the key is asked for before the database is closed
    const fileKey = await keyFor(null, backup.key, backup.name);
    if (fileKey === undefined) return;
    const newKey = await runWithProgress(`Revert to ${backup.name}`, (ctl) => revertToBackup(ctl, db.id, backup.key, fileKey));
    if (newKey) setMessage(`Reverted. New database file: ${newKey}.`);
    load();
  }

  /**
   * Re-extracts the search text of every text indexed node. The work itself is background tasks,
   * so what takes time here is only queueing them - on a large database that is still a wait worth
   * showing, and the count it comes back with is what says the queueing actually covered anything.
   */
  async function onRebuildTextIndex() {
    const choice = await showConfirm(
      "Rebuild the text index",
      "Every text indexed node has its search text extracted again and written back, one background task per node."
        + " Searching keeps working while it runs, on the index as it is now.",
      { confirmLabel: "Rebuild" },
    );
    if (!choice.ok) return;
    const result = await runWithProgress(
      `Rebuild the text index of ${db.name}`,
      async (ctl) => {
        ctl.set({ label: "Queueing every indexed node…" });
        return await rebuildTextIndex(db.id, ctl.taskId);
      },
      { minimizable: true, key: reindexKey, cancellable: false },
    );
    if (!result) return;
    setMaintenanceMessage(
      result.queued === 0
        ? "No node type has text indexing turned on, so there was nothing to queue."
        : `Queued ${formatCount(result.queued)} node${result.queued === 1 ? "" : "s"}. The tasks run in the background.`,
    );
    load();
  }

  async function onRebuildHistory() {
    const choice = await showConfirm(
      "Rebuild the history index",
      "The history index is thrown away and read again from the log files the database keeps, in the background at the build speed set (Settings › History)."
        + " The log itself is not touched. History shows what is built so far meanwhile.",
      { confirmLabel: "Rebuild" },
    );
    if (!choice.ok) return;
    try {
      await rebuildHistory(db.id);
      setMaintenanceMessage(null);
      setHistory(await fetchHistoryInfo(db.id));
    } catch (e) {
      showError("Could not rebuild the history index", e instanceof Error ? e.message : String(e));
    }
  }
  // while it builds, how far it has got
  useEffect(() => {
    if (!history?.status?.building) return;
    const timer = window.setInterval(() => fetchHistoryInfo(db.id).then(setHistory, () => {}), 3000);
    return () => window.clearInterval(timer);
  }, [db.id, history?.status?.building]);

  async function onTruncate() {
    const choice = await showConfirm(
      "Truncate database",
      "Rewrites the database file so it only contains the current state, dropping history. This can take a while on a large database.",
      { confirmLabel: "Truncate", option: { label: "Keep the old database file", checked: true } },
    );
    if (!choice.ok) return;
    // the rewrite runs on the server and the database answers queries throughout, so this one is
    // minimizable: what is being waited for is the server finishing, not the UI staying still. The
    // rewrite is a queued task there, followed until its batch is gone - which is also what keeps it
    // in every session's top bar, this one after a reload included. Nothing stops it once queued.
    const done = await runWithProgress(
      `Truncate ${db.name}`,
      async (ctl) => {
        ctl.set({ label: "Truncating… (runs on the server)" });
        await truncateDatabase(db.id, choice.option, ctl.taskId);
        const job = await waitForSharedJob(ctl);
        return job?.message ?? (choice.option ? "Truncated. The old file is kept." : "Truncated.");
      },
      { minimizable: true, key: truncateKey, cancellable: false },
    );
    if (done) setMaintenanceMessage(done);
    load();
  }

  async function onSaveState() {
    const done = await runWithProgress(
      `Update state snapshot`,
      async (ctl) => {
        ctl.set({ label: "Writing the state snapshot…" });
        await saveStateSnapshot(db.id, ctl.taskId);
        return true;
      },
      { minimizable: true, key: stateKey, cancellable: false },
    );
    if (done) setMaintenanceMessage("State snapshot updated.");
    load();
  }

  /**
   * Both checks in one pass: files the database expects that storage lacks, and files in storage the
   * database does not use. Counted first, never deleted here: deleting is its own answer afterwards,
   * behind its own confirmation. With the history included the log files are read too, and the files
   * only older node versions use are counted apart, so they can be kept.
   */
  async function auditFiles(choice: FileAuditChoice) {
    setAuditOptions(false);
    const { includeRecent, includeHistory } = choice;
    const title = `Missing and redundant files in ${db.name}`;
    // the scans run on the server while the database stays open: minimizable, and what they found
    // is reported in dialogs of its own, wherever in the UI the user is by then
    const found = await runWithProgress(
      title,
      async (ctl) => {
        const missing = (await runFileScan(ctl, db.id, "missing", false, "Missing files")).missing;
        const redundant = (await runFileScan(ctl, db.id, "unreferenced", true, "Redundant files", undefined, includeRecent, includeHistory)).unreferenced;
        return { missing, redundant };
      },
      { minimizable: true, key: auditKey },
    );
    if (!found) return;
    const { missing, redundant } = found;
    const files = (n: number, bytes: number) => `${formatCount(n)} file${n === 1 ? "" : "s"} (${formatBytes(bytes)})`;
    const missingCount = missing?.missingCount ?? 0;
    const unusedCount = redundant?.totalFilesDeleted ?? 0;
    const unusedBytes = redundant?.totalBytesDeleted ?? 0;
    const historyCount = redundant?.historyFiles ?? 0;
    const historyBytes = redundant?.historyBytes ?? 0;
    const withHistory = redundant?.historyExamined ?? false;

    const summary = [`${formatCount(missingCount)} missing`];
    if (withHistory) summary.push(`${files(historyCount, historyBytes)} only used by history`, `${files(unusedCount, unusedBytes)} not used at all`);
    else summary.push(`${files(unusedCount, unusedBytes)} redundant`);
    setFilesMessage(`Checked: ${summary.join(", ")}.`);

    if (missing && missingCount > 0) {
      const shown = missing.missing.slice(0, maxListedMissing);
      const details = shown.map((m) => `${m.nodeType.split(".").pop()}.${m.property} — ${m.fileName} (${formatBytes(m.size)}) — ${m.reason}`);
      if (missing.missing.length > shown.length) details.push(`…and ${formatCount(missing.missing.length - shown.length)} more`);
      else if (missing.listTruncated) details.push("…the list is cut short here; the count above is complete");
      await showError(
        "Missing files",
        `${files(missingCount, missing.missingBytes)} ${missingCount === 1 ? "is" : "are"} missing: the database expects ${missingCount === 1 ? "it" : "them"}, but ${missingCount === 1 ? "it is" : "they are"} not in storage. Nothing here can bring ${missingCount === 1 ? "it" : "them"} back; restore ${missingCount === 1 ? "it" : "them"} from a backup, or upload ${missingCount === 1 ? "it" : "them"} again.`,
        details,
      );
    }
    if (!redundant) return;

    const breakdown = [`In use: ${files(redundant.activeFiles, redundant.activeBytes)}. The current content uses these; they are never deleted.`];
    if (withHistory) {
      breakdown.push(`History only: ${files(historyCount, historyBytes)}. Only older versions of nodes use these.`);
      breakdown.push(`Not used at all: ${files(unusedCount, unusedBytes)}. Nothing in the database uses these.`);
    } else {
      breakdown.push(`Redundant: ${files(unusedCount, unusedBytes)}. The current content does not use these. Files that only older versions of nodes use are counted here too.`);
    }
    if (redundant.recentFiles > 0) breakdown.push(`Too new to judge: ${files(redundant.recentFiles, redundant.recentBytes)}. Uploaded in the last 15 minutes and not linked to a node, so left alone.`);
    const checkedMissing = missing ? `${formatCount(missing.filesChecked)} file${missing.filesChecked === 1 ? "" : "s"} the database expects ${missing.filesChecked === 1 ? "was" : "were"} looked up in storage${missingCount === 0 ? ", and none is missing" : ""}. ` : "";

    if (unusedCount === 0 && historyCount === 0) {
      await showInfo(missingCount === 0 ? "Nothing missing or redundant" : "No redundant files", `${checkedMissing}Every file in storage is in use, so there is nothing to delete.`, breakdown);
      return;
    }
    const strayNote = " Any other file found in the file storage folders counts as unused too, whatever put it there.";
    if (!withHistory) {
      const answer = await showConfirm(
        "Delete redundant files",
        `${checkedMissing}${files(unusedCount, unusedBytes)} in storage ${unusedCount === 1 ? "is" : "are"} not used by the current content. Delete ${unusedCount === 1 ? "it" : "them"}? Files that only older versions of nodes use are deleted as well: those versions stay in the history, but their files can no longer be opened or restored. To keep them, cancel and run the check again with "Include files in node history".${strayNote} This cannot be undone.`,
        { confirmLabel: "Delete", danger: true, details: breakdown },
      );
      if (answer.ok) await deleteUnreferenced(includeRecent, false);
      return;
    }
    const options: { label: string; hint: string; history: boolean }[] = [];
    if (unusedCount > 0) options.push({ label: "Delete the files not used at all", hint: `${files(unusedCount, unusedBytes)}. Node history keeps working as before.`, history: false });
    if (historyCount > 0)
      options.push({
        label: unusedCount > 0 ? "Delete those and the history files too" : "Delete the history files",
        hint: `${files(unusedCount + historyCount, unusedBytes + historyBytes)}. Older versions of nodes stay in the history, but their files can no longer be opened or restored.`,
        history: true,
      });
    const picked = await showChoice("Redundant files", `${checkedMissing}This is how the files in storage are used. Choose what to delete, or cancel to keep everything.`, options, breakdown);
    if (picked === null) return;
    const deleteHistory = options[picked].history;
    const count = deleteHistory ? unusedCount + historyCount : unusedCount;
    const bytes = deleteHistory ? unusedBytes + historyBytes : unusedBytes;
    const answer = await showConfirm(
      deleteHistory ? "Delete unused and history files" : "Delete unused files",
      `Delete ${files(count, bytes)} from storage? ` +
        (deleteHistory
          ? "This includes the files that only older versions of nodes use: those versions stay in the history, but their files can no longer be opened or restored."
          : "The files that older versions of nodes use are kept, so node history keeps working. To know which those are, the log files are read once more, which takes about as long as the check did.") +
        `${strayNote} This cannot be undone.`,
      { confirmLabel: "Delete", danger: true },
    );
    if (answer.ok) await deleteUnreferenced(includeRecent, !deleteHistory);
  }

  // How much of the file stores holds the same content more than once, as the number to decide on
  // "Same hash, same file" with. Read from the hash and size every file value carries, so no file is
  // read and nothing is changed: a report, not a clean-up.
  async function onFindDuplicates() {
    const progress = await runWithProgress(`Duplicate files in ${db.name}`, (ctl) => runFileScan(ctl, db.id, "duplicates", false), {
      minimizable: true,
      key: duplicatesKey,
    });
    const result: DuplicateResult | null | undefined = progress?.duplicates;
    if (!result) return;
    const plural = (n: number, word: string) => `${formatCount(n)} ${word}${n === 1 ? "" : "s"}`;
    const checked = `${plural(result.storedFiles, "stored file")} (${formatBytes(result.storedBytes)}) behind ${plural(result.valuesChecked, "file value")}`;
    const shared =
      result.sharedValues > 0
        ? ` ${plural(result.sharedValues, "value")} already share a stored file with another value, so ${formatBytes(result.sharedBytes)} is not stored twice.`
        : "";
    const unhashed = result.valuesWithoutHash > 0 ? ` ${plural(result.valuesWithoutHash, "value")} carry no hash and could not be compared.` : "";
    if (result.duplicateFiles === 0) {
      setFilesMessage(`${checked}, no duplicates.`);
      showInfo("No duplicate files", `${checked}: every content is stored once.${shared}${unhashed}`);
      return;
    }
    setFilesMessage(`${checked}, ${plural(result.duplicateFiles, "duplicate")} (${formatBytes(result.duplicateBytes)}).`);
    const shown = result.groups.slice(0, maxListedDuplicates);
    const details = shown.map(
      (g) => `${formatCount(g.copies)} copies of ${formatBytes(g.size)} (${formatBytes(g.duplicateBytes)} extra) — ${g.examples.join(", ")}${g.copies > g.examples.length ? ", …" : ""}`,
    );
    if (result.groups.length > shown.length) details.push(`…and ${formatCount(result.groups.length - shown.length)} more`);
    else if (result.listTruncated) details.push("…the list was capped by the server; the counts above are complete");
    showInfo(
      "Duplicate files",
      `${checked}. ${plural(result.duplicateFiles, "file")} ${result.duplicateFiles === 1 ? "holds" : "hold"} content another stored file of the same store already has: ${formatBytes(result.duplicateBytes)} that keeping one copy per content would save.${shared}${unhashed} "Same hash, same file" on a file store shares the content of new uploads; files already stored are not changed.`,
      details,
    );
  }

  // The stores are asked for when the dialog opens rather than kept with the panel: a store added in
  // Settings a moment ago is the one most likely to be written to.
  async function onRewriteFiles() {
    try {
      const stores = await fetchFileStoreChoices(db.id);
      if (stores.length === 0) {
        showError("Rewrite files", "This database has no file store.");
        return;
      }
      setRewriteStores(stores);
    } catch (e) {
      showError("Rewrite files", e instanceof Error ? e.message : String(e));
    }
  }

  /**
   * Writes the files that belong in one store into it, the way it writes files now, on the server and
   * while the database stays in use - so it can be put in the top bar like the scans. What it did is
   * reported in a dialog of its own, with the values it had to leave as they were listed.
   */
  async function rewriteFiles(choice: RewriteChoice, stores: FileStoreChoice[]) {
    setRewriteStores(null);
    const store = stores.find((s) => s.id === choice.toStore);
    // the target as it writes now: with the hash and one copy per content the dialog chose
    const target = store
      ? describeFileStore({ ...store, hashAlgorithm: choice.hashAlgorithm ?? store.hashAlgorithm, sameHashSameFile: choice.sameHashSameFile ?? store.sameHashSameFile })
      : choice.toStore;
    const progress = await runWithProgress(`Rewrite files in ${db.name}`, (ctl) => runFileScan(ctl, db.id, "rewrite", false, undefined, choice), {
      minimizable: true,
      key: rewriteKey,
    });
    const result = progress?.rewrite;
    if (!result) return;
    const plural = (n: number, word: string) => `${formatCount(n)} ${word}${n === 1 ? "" : "s"}`;
    const upToDate = result.valuesUpToDate > 0 ? ` ${plural(result.valuesUpToDate, "value")} already had ${result.valuesUpToDate === 1 ? "its" : "their"} file written that way.` : "";
    if (result.valuesFound === 0) {
      setFilesMessage(`No files belong in ${target}.`);
      showInfo("Nothing to rewrite", `No file value belongs in ${target}, so there was nothing to write again.`);
      return;
    }
    if (result.valuesRewritten === 0 && result.failedCount === 0) {
      setFilesMessage(`Nothing to rewrite.${upToDate}`);
      showInfo("Nothing to rewrite", `Every file that belongs in ${target} is already there, written the way it writes files now.${upToDate}`);
      return;
    }
    const summary =
      `Rewrote ${plural(result.valuesRewritten, "file value")}: ${plural(result.filesCopied, "file")} (${formatBytes(result.bytesCopied)}) written into ${target}.` +
      (result.failedCount > 0 ? ` ${plural(result.failedCount, "value")} could not be rewritten.` : "");
    setFilesMessage(summary);
    const cleanup = ` The old copies are still where they were: "Missing and redundant files" removes them.`;
    if (result.failedCount > 0) {
      const shown = result.failures.slice(0, maxListedMissing);
      const details = shown.map((f) => `${f.nodeType.split(".").pop()}.${f.property} — ${f.fileName} (${formatBytes(f.size)}) — ${f.reason}`);
      if (result.failures.length > shown.length) details.push(`…and ${formatCount(result.failures.length - shown.length)} more`);
      else if (result.listTruncated) details.push("…the list was capped by the server; the counts above are complete");
      await showError(
        "Some files were not rewritten",
        `${summary}${upToDate} The values listed below still point at their old copies, which are left as they were; running the rewrite again tries them once more.${cleanup}`,
        details,
      );
      return;
    }
    showInfo("Files rewritten", `${summary}${upToDate}${cleanup}`);
  }

  async function deleteUnreferenced(includeRecent: boolean, keepHistory: boolean) {
    // under the audit's key: it is the second half of the same job, and the audit button stays off until it is done
    const progress = await runWithProgress(
      `Delete redundant files in ${db.name}`,
      (ctl) => runFileScan(ctl, db.id, "unreferenced", false, undefined, undefined, includeRecent, keepHistory),
      { minimizable: true, key: auditKey },
    );
    const result: UnreferencedResult | null | undefined = progress?.unreferenced;
    if (!result) return;
    const summary =
      `Deleted ${formatCount(result.totalFilesDeleted)} file${result.totalFilesDeleted === 1 ? "" : "s"} and ${formatCount(result.totalFoldersDeleted)} empty folder${result.totalFoldersDeleted === 1 ? "" : "s"}, freeing ${formatBytes(result.totalBytesDeleted)}.` +
      (result.historyExamined ? ` Kept ${formatCount(result.historyFiles)} history file${result.historyFiles === 1 ? "" : "s"} (${formatBytes(result.historyBytes)}).` : "");
    setFilesMessage(summary);
    showInfo("Redundant files deleted", summary);
  }


  // Empties the converted file cache. Measured first, so the confirmation names a number and an
  // empty cache costs nothing but the measurement.
  async function onDeleteConverted() {
    const info = await runWithProgress(
      `Converted files in ${db.name}`,
      async (ctl) => {
        ctl.set({ label: "Measuring the converted file cache…" });
        return await fetchConvertedInfo(db.id, ctl.taskId);
      },
      { minimizable: true, key: convertedKey, cancellable: false },
    );
    if (!info) return;
    if (info.files === 0) {
      setFilesMessage("No converted files.");
      showInfo("Converted files", "The converted file cache is empty. Nothing to delete.");
      return;
    }
    const choice = await showConfirm(
      "Delete converted files",
      `Delete ${formatCount(info.files)} converted file${info.files === 1 ? "" : "s"} (${formatBytes(info.bytes)})? These are the resized images and converted media derived from the stored files; each one is created again the next time it is requested.`,
      { confirmLabel: "Delete", danger: true },
    );
    if (!choice.ok) return;
    const result = await runWithProgress(
      `Delete converted files in ${db.name}`,
      async (ctl) => {
        ctl.set({ label: "Deleting…" });
        return await deleteConvertedFiles(db.id, ctl.taskId);
      },
      { minimizable: true, key: convertedKey, cancellable: false },
    );
    if (!result) return;
    const summary = `Deleted ${formatCount(result.deleted)} converted file${result.deleted === 1 ? "" : "s"}, freed ${formatBytes(result.freed)}.`;
    setFilesMessage(summary);
    if (result.remaining > 0) {
      showError("Converted files left behind", `${summary} ${formatCount(result.remaining)} could not be deleted — they are most likely in use right now.`);
    }
  }

  // Downloads a whole file storage to disk, the same way the files section downloads a storage
  // folder. Which storage is only a question when the database has more than one.
  async function onDownloadFileStorage() {
    // freshly listed rather than taken from the panel: a single file store's file keys are a
    // snapshot, and the one the download reads must be the one that is there now
    const storages = await fetchFileStorages(db.id).catch(() => fileStorages);
    setFileStorages(storages);
    if (storages.length === 0) {
      showError("No file storage", "This database has no file storage to download.");
      return;
    }
    let storage = storages[0];
    if (storages.length > 1) {
      const picked = await showChoice(
        "Download file storage",
        "This database has more than one file storage. Pick the one to download.",
        storages.map((s) => ({ label: s.name, hint: storageHint(s) + (s.isDefault ? " · default" : "") })),
      );
      if (picked == null) return;
      storage = storages[picked];
    }
    const directory = await pickDirectory();
    if (directory === "unsupported") {
      setFilesMessage("Downloading a file storage requires a Chromium based browser (File System Access API).");
      return;
    }
    if (!directory) return;
    // the files go straight into the picked folder from the browser, so the rest of the UI can be
    // used meanwhile
    const failed = await runWithProgress(`Download file storage ${storage.name}`, (ctl) => downloadFileStorage(ctl, db.id, storage, directory), {
      minimizable: true,
      key: storageDownloadKey,
    });
    if (failed) {
      if (failed.length > 0) {
        showError("Download incomplete", `${failed.length} file${failed.length === 1 ? "" : "s"} could not be downloaded.`, failed);
      } else {
        setFilesMessage("File storage downloaded.");
      }
    }
  }

  async function onUploadFileStorage() {
    if (!window.showDirectoryPicker) {
      storeFolderInput.current?.click();
      return;
    }
    let handle: FileSystemDirectoryHandle;
    try {
      handle = await window.showDirectoryPicker({ id: "file-storage-upload", mode: "read" });
    } catch {
      return;
    }
    await uploadFileStorage(folderFromHandle(handle));
  }

  async function uploadFileStorage(picked: LocalFolder) {
    const storages = await fetchFileStorages(db.id).catch(() => fileStorages);
    setFileStorages(storages);
    const storage = storages.find((s) => s.isDefault && s.folder != null);
    if (!storage?.folder) {
      showError("No file storage to upload to", "The default file storage of this database keeps its files in a single file, so a folder cannot be uploaded into it.");
      return;
    }
    const storeFolder = storage.folder;
    const depth = storage.folderDepth ?? null;
    const title = `Upload file storage to ${storage.name}`;
    const found = await runWithProgress(
      title,
      async (ctl) => {
        const scan = await scanStoreFolder(ctl, picked, depth);
        const plan = scan.problem ? null : await compareWithStore(ctl, storage.ioId, storeFolder, storage.name, scan.files);
        return { scan, plan };
      },
      { minimizable: true, key: storageUploadKey },
    );
    if (!found) return;
    const { scan, plan } = found;
    const source = scan.innerFolder ? `${scan.name}/${scan.innerFolder}` : scan.name;
    if (!plan) {
      showError(
        "Not a file store folder",
        `${source} does not look like a file store: ${scan.problem}. A file store keeps every file ${depth ?? 2} folders down, in folders named by two hex characters, under a name that ends in the rest of its id, such as ${storeLayoutExample(depth ?? 2)}. Pick a folder a file storage was downloaded into, or the files folder of a database.`,
        scan.leftOut.length > 0 ? leftOutLines(scan, 20) : capped(scan.topLevel, 20),
      );
      return;
    }
    const details = [
      ...(plan.fresh.length > 0 ? [`New: ${countAndBytes(plan.fresh.length, plan.freshBytes)}`] : []),
      ...(plan.differ.length > 0 ? [`In ${storage.name} with another size: ${countAndBytes(plan.differ.length, plan.differBytes)}`] : []),
      ...(plan.same > 0 ? [`In ${storage.name} with the same size, skipped: ${countAndBytes(plan.same, plan.sameBytes)}`] : []),
      ...(scan.leftOut.length > 0 ? [`Left out: ${countAndBytes(scan.leftOut.length, scan.leftOutBytes)}`, ...leftOutLines(scan, 5)] : []),
      ...(scan.otherFolders.length > 0 ? [`Folders not looked into: ${capped(scan.otherFolders, 5).join(", ")}`] : []),
    ];
    if (plan.fresh.length + plan.differ.length === 0) {
      showInfo("Nothing to upload", `Every file store file in ${source} is in ${storage.name} already, with the same size.`, details);
      return;
    }
    const choice = await showConfirm(
      title,
      `${source} looks like a file store: ${countAndBytes(scan.files.length, scan.bytes)} named the way ${storage.name} names its files. ` +
        `They go into its ${storeFolder} folder, each at the place it has in ${source}. A file no node in this database points at counts as redundant to the file audit.`,
      {
        confirmLabel: "Upload",
        details,
        danger: plan.differ.length > 0,
        option:
          plan.differ.length > 0
            ? {
                label: `Replace the ${countAndBytes(plan.differ.length, plan.differBytes)} in ${storage.name} that ${plan.differ.length === 1 ? "has" : "have"} another size`,
                checked: true,
              }
            : undefined,
      },
    );
    if (!choice.ok) return;
    const entries = choice.option ? [...plan.fresh, ...plan.differ] : plan.fresh;
    const leftAlone = plan.same + (choice.option ? 0 : plan.differ.length);
    if (entries.length === 0) {
      setFilesMessage(`Nothing uploaded: ${formatCount(leftAlone)} files left as they are in ${storage.name}.`);
      return;
    }
    const started = performance.now();
    const failed = await runWithProgress(
      title,
      (ctl) =>
        uploadEntries(ctl, storage.ioId, storeFolder, entries, { note: leftAlone > 0 ? `${formatCount(leftAlone)} skipped` : undefined, speedGraph: true }),
      { minimizable: true, key: storageUploadKey },
    );
    if (!failed) return;
    const elapsedMs = performance.now() - started;
    const bytes = entries.reduce((sum, e) => sum + e.file.size, 0);
    const summary =
      `Uploaded ${formatCount(entries.length - failed.length)} of ${countAndBytes(entries.length, bytes)} to ${storage.name} ` +
      `in ${elapsedMs < 60000 ? (elapsedMs / 1000).toFixed(1) + " s" : formatDuration(elapsedMs)} (${formatBytes((bytes / Math.max(elapsedMs, 1)) * 1000)}/s).` +
      (leftAlone > 0 ? ` ${countAndBytes(leftAlone, plan.sameBytes + (choice.option ? 0 : plan.differBytes))} already there were skipped.` : "");
    setFilesMessage(summary);
    if (failed.length > 0) showError("Upload incomplete", `${summary} ${formatCount(failed.length)} could not be uploaded.`, failed);
    else showInfo("File storage uploaded", summary);
  }

  /**
   * Fills the database with generated demo articles - what makes an empty installation searchable
   * enough to try the query page on. The count is how many to add on top of what is already there:
   * the generator continues where the last run stopped, so a second run does not repeat the first.
   */
  async function onAddDemoContent() {
    const count = Math.floor(Number(demoCount));
    if (!Number.isFinite(count) || count < 1) {
      showError("Demo content", "Enter how many articles to create.");
      return;
    }
    setDemoMessage(null); // a cancelled or failed run must not leave the last run's line standing
    // inserting a million articles is a long job the database stays open through, so it can be put
    // in the top bar and left to run while the rest of the UI is used
    const progress = await runWithProgress(
      `Add demo content to ${db.name}`,
      (ctl) => addDemoContent(ctl, db.id, count, demoWikipedia && !!demo?.wikipedia),
      { minimizable: true, key: demoKey },
    );
    const result = progress?.result;
    if (result) {
      const seconds = result.elapsedMs / 1000;
      const perSecond = seconds > 0 ? Math.round(result.created / seconds) : result.created;
      setDemoMessage(
        `Created ${formatCount(result.created)} article${result.created === 1 ? "" : "s"} in ${seconds.toFixed(1)} s`
          + ` (${formatCount(perSecond)}/s). Indexing them runs as background tasks.`,
      );
    }
    // a cancelled or failed run keeps what it managed to insert, so the stored count is read back either way
    load();
  }

  /**
   * The key an encrypted log file is to be read with when the database's own keys do not read it:
   * null when none is needed, undefined when the question was closed. Asked until a key fits.
   */
  async function keyFor(ioId: string | null, key: string, name: string): Promise<string | null | undefined> {
    try {
      let state = await logFileReadable(db.id, ioId, key);
      let fileKey: string | null = null;
      let said = `"${name}" is encrypted with a key this database does not have. Give the key it was encrypted with. It is used for this once and kept nowhere.`;
      while (!state.readable) {
        fileKey = await showPrompt("Encryption key", said, { label: "Key", confirmLabel: "Use key" });
        if (fileKey === null) return undefined;
        state = await logFileReadable(db.id, ioId, key, fileKey);
        said = `That key does not read "${name}". Give the key it was encrypted with.`;
      }
      return fileKey;
    } catch (e) {
      showError("Could not read the file", e instanceof Error ? e.message : String(e));
      return undefined;
    }
  }

  /**
   * Whether a download is encrypted, and with which key. The first choice is what the database's own
   * settings say; a database with no key is asked for one, made here and shown to be copied.
   * Answers the id the download's address names the choice by, or undefined when closed.
   */
  async function askDownloadEncryption(): Promise<string | null | undefined> {
    const info = await fetchEncryptionInfo(db.id);
    const encrypted = { label: info.hasKey ? "Encrypted, with the database's key" : "Encrypted", hint: "Opens only with the key" };
    const other = { label: "Encrypted, with another key", hint: "A key for this file alone" };
    const plain = { label: "Not encrypted", hint: info.encryptLog ? "Readable by anyone who gets the file" : "As the database is" };
    const options = info.encryptLog ? [encrypted, other, plain] : info.hasKey ? [plain, encrypted, other] : [plain, encrypted];
    const picked = await showChoice(
      "Encrypt the download?",
      info.encryptLog
        ? "This database keeps its log encrypted. A download that is not encrypted holds everything in the clear."
        : "This database does not encrypt its log. The download can be encrypted all the same.",
      options,
    );
    if (picked === null) return undefined;
    const choice = options[picked];
    if (choice === plain) return keepDownloadOptions(db.id, false, null);
    if (choice === encrypted && info.hasKey) return keepDownloadOptions(db.id, true, null);
    const key = await showPrompt(
      "Encryption key",
      "The download is encrypted with this key, and cannot be opened without it. Copy it and keep it somewhere safe before you go on: it is kept nowhere else. A new key is filled in; any text of your own works too.",
      { label: "Key", initial: newEncryptionKey(), confirmLabel: "Encrypt and download" },
    );
    if (key === null) return undefined;
    return keepDownloadOptions(db.id, true, key);
  }

  async function onDownloadDatabase() {
    const choice = await showConfirm(
      "Download database",
      "The complete copy is the current database file including its history. The truncated version contains only the current state, is smaller, and is prepared on the server first.",
      { confirmLabel: "Download", option: { label: "Truncated version (current state only)", checked: false } },
    );
    if (!choice.ok) return;
    let options: string | null | undefined;
    try {
      options = await askDownloadEncryption();
    } catch (e) {
      showError("Download database", e instanceof Error ? e.message : String(e));
      return;
    }
    if (options === undefined) return;
    if (!choice.option) {
      startDownload(databaseDownloadUrl(db.id, false, null, options));
      return;
    }
    // The truncated copy is a rewrite on the server, sent while it is being written: the browser's
    // own download starts with the first bytes, and this dialog follows the rewrite and then the
    // transfer on the task board until the last byte has gone out. Nothing stops the rewrite once it
    // has started; the download itself can be stopped in the browser, which the dialog then says.
    const done = await runWithProgress(
      `Download ${db.name} (truncated)`,
      async (ctl) => {
        ctl.set({ label: "Starting the rewrite…" });
        startDownload(databaseDownloadUrl(db.id, true, ctl.taskId, options));
        // the request may not have reached the server by the first look: give it a while to
        const job = await waitForSharedJob(ctl, 1000, 30_000);
        return job?.message ?? "Downloaded.";
      },
      { minimizable: true, key: dbDownloadKey, cancellable: false },
    );
    if (done) setDbFileMessage(done);
  }

  async function onUploadDatabase(list: FileList | null) {
    if (!list || list.length === 0 || !dbFile) return;
    const file = list[0];
    const info = dbFile;
    // an encrypted file: read with the database's own key, or one given for it, and kept as the database keeps its log
    let fileKey: string | null = null;
    if (await isEncryptedDatabaseFile(file)) {
      const picked = await showChoice("The file is encrypted", `"${file.name}" is an encrypted database file. Which key was it encrypted with?`, [
        { label: "This database's key", hint: "The key in its settings, or one of its old keys" },
        { label: "Another key", hint: "Typed here, used for this once and kept nowhere" },
      ]);
      if (picked === null) return;
      if (picked === 1) {
        fileKey = await showPrompt("Encryption key", `The key "${file.name}" was encrypted with.`, { label: "Key", confirmLabel: "Use key" });
        if (fileKey === null) return;
      }
    }
    // most of this is the upload, with the database still running; it is only closed for the swap
    // at the end, so a big file need not hold the UI still while it goes up
    const result = await runWithProgress(`Upload database to ${db.name}`, (ctl) => uploadDatabase(ctl, db.id, info, file, fileKey), {
      minimizable: true,
      key: uploadKey,
    });
    if (result) setDbFileMessage(`Uploaded as ${result.newKey}. The database was reopened on it.`);
    load();
  }

  async function onBenchmark() {
    try {
      setBenchmarkStorages(await fetchIoList(db.id));
    } catch (e) {
      showError("Benchmark storage", e instanceof Error ? e.message : String(e));
    }
  }

  async function runBenchmark(ioIds: string[], durationMs: number) {
    setBenchmarkStorages(null);
    setBenchmarkMessage(null);
    const finished: { run: BenchmarkRun | null } = { run: null };
    const title = ioIds.length === 1 ? "Benchmark storage" : `Benchmark ${ioIds.length} storages`;
    const result = await runWithProgress(title, (ctl) => runStorageBenchmark(ctl, db.id, ioIds, durationMs, (run) => (finished.run = run)), {
      minimizable: true,
      key: benchmarkKey,
    });
    const run = result ?? finished.run;
    if (!run) return;
    setBenchmark(run);
    if (run.cancelled) setBenchmarkMessage("Stopped before the end - the report has what was measured until then.");
    if (shown.current) setBenchmarkOpen(true);
  }

  /**
   * The database as it was at a moment in time, once the dialog has been through with it. The
   * dialog does the work - which file is copied and up to when are both its questions, so the
   * reporting of what came of it belongs with them; what is left here is the panel behind it, which
   * is about the file that was just replaced.
   */
  function onWentBackInTime(result: TimeTravelResult) {
    setTimeTravel(false);
    setDbFileMessage(`Went back in time. New database file: ${result.newKey}.`);
    load();
  }

  return (
    <div className="storage">
      {error && <div className="login-error">{error}</div>}
      {/* Five things live on this page and they are not alike: copies of the database, the file it
          is, the maintenance of that file, the files it points to, and content to test with. Each is
          a group with a name and a line saying what it is about, and its one panel carries no
          heading of its own - the group's name is the panel's name, said once. The headings are the
          settings page's section headings: an orange icon, the name beside it, and nothing drawn
          around either (see .storage-group-head). */}
      <div className="storage-group">
        <div className="storage-group-head">
          <IconDeviceFloppy size={18} stroke={1.7} />
          <h2>Backups</h2>
          {backups && <span className="storage-group-count">{backups.files.length}</span>}
          <span className="muted">copies of the database file, kept beside it - the way back when something has gone wrong</span>
          <button className="icon-button storage-refresh" title="Refresh" onClick={load}>
            <IconRefresh size={14} stroke={1.8} />
          </button>
        </div>
        <section className="panel">
          {/* making one and having them is the same subject: the button that adds to the list sits
              above the list it adds to, rather than in a panel of its own beside it */}
          <div className="storage-make-backup">
            <button className="action-button" onClick={onBackupNow} disabled={db.state !== "Open" || backupRunning}>
              <IconDeviceFloppy size={14} stroke={1.8} /> Backup now
            </button>
            <label className="login-remember">
              <input type="checkbox" checked={truncate} onChange={(e) => setTruncate(e.target.checked)} />
              Truncate the log first (smaller backup)
            </label>
            <label className="login-remember">
              <input type="checkbox" checked={keepForever} onChange={(e) => setKeepForever(e.target.checked)} />
              Keep forever (never expires)
            </label>
            {/* while the backup is minimized its line follows it here too, like the demo content's */}
            <span className="muted">
              {db.state !== "Open" ? "the database must be open" : backupRunning ? (backupTask?.label || "backing up…") : (message ?? "")}
            </span>
          </div>
          {/* the list grows with every backup taken: it scrolls rather than pushing the rest of
              the page down, with the column names staying put above it */}
          <div className="db-table backup-list">
            <div className="backup-row db-table-head">
              <span>Name</span>
              <span className="num">Size</span>
              <span>Created</span>
              <span />
              <span />
              <span />
            </div>
            {(backups?.files ?? []).map((b) => (
              <div key={b.key} className="backup-row">
                <span className="file-name" title={b.key}>
                  {b.name}
                  {b.keepForever && <span className="badge">keep forever</span>}
                  {b.encrypted && (
                    <span className="badge" title="The backup's content is encrypted: it is restored with the database's key, or one given for it">
                      encrypted
                    </span>
                  )}
                  {b.verifiedComplete && (
                    <span className="badge backup-verified" title="The backup was written to the end: it carries the stamp added once all of it was on disk">
                      <IconCircleCheck size={11} stroke={2} />
                      verified complete
                    </span>
                  )}
                </span>
                <span className="num">{formatBytes(b.size)}</span>
                <span className="muted">{formatTime(b.timeUtc)}</span>
                <button className="icon-button" title="Revert the database to this backup" onClick={() => onRevertBackup(b)}>
                  <IconRestore size={15} stroke={1.8} />
                </button>
                <a className="icon-button" href={backups ? downloadUrl(db.id, backups.ioId, b.key) : "#"} title="Download" download>
                  <IconDownload size={15} stroke={1.8} />
                </a>
                <button className="icon-button danger" title="Delete this backup" onClick={() => onDeleteBackup(b)}>
                  <IconTrash size={15} stroke={1.8} />
                </button>
              </div>
            ))}
            {backups && backups.files.length === 0 && <div className="muted files-empty">No backups yet.</div>}
          </div>
        </section>
      </div>

      <div className="overview-columns even">
      <div className="storage-group">
        <div className="storage-group-head">
          <IconDatabase size={18} stroke={1.7} />
          <h2>Database file</h2>
          <span className="muted">the transaction log the database lives in</span>
        </div>
      <section className="panel">
        {dbFile && (
          <>
            <div className="facts-grid storage-facts">
              <div className="fact">
                <div className="fact-k">Current file</div>
                <div className="fact-v" title={dbFile.currentKey}>
                  {dbFile.currentKey}
                </div>
              </div>
              <div className="fact">
                <div className="fact-k">Size</div>
                <div className="fact-v">{formatBytes(dbFile.size)}</div>
              </div>
              <div className="fact">
                <div className="fact-k">State</div>
                <div className="fact-v">{dbFile.state}</div>
              </div>
            </div>
            <div className="process-action">
              <button className="action-button" onClick={onDownloadDatabase} disabled={dbDownloadRunning}>
                <IconDatabaseExport size={14} stroke={1.8} /> Download database
              </button>
              <span className="muted">
                {dbDownloadRunning
                  ? `${dbDownloadTask?.label || "downloading"}${dbDownloadTask?.meta ? " · " + dbDownloadTask.meta : ""}`
                  : "a complete copy with history, or a truncated version"}
              </span>
            </div>
            <div className="process-action">
              <button className="action-button" onClick={() => uploadInput.current?.click()} disabled={uploadRunning}>
                <IconDatabaseImport size={14} stroke={1.8} /> Upload database
              </button>
              <span className="muted">
                {uploadRunning
                  ? `${uploadTask?.label || "uploading"}${uploadTask?.meta ? " · " + uploadTask.meta : ""}`
                  : "uploads with the database running, then closes it, puts the file in place as the next database file, and reopens on it"}
              </span>
            </div>
            <input
              ref={uploadInput}
              type="file"
              hidden
              onChange={(e) => {
                onUploadDatabase(e.target.files);
                e.target.value = "";
              }}
            />
            {/* Going back in time is the third thing that can be done to the file, after taking a
                copy out and putting one in - and it is the same operation as those two: a database
                file is written next to the current one and the database opens on it. Which moment
                is a question of its own, so it is asked in a dialog. */}
            <div className="process-action">
              <button className="action-button" onClick={() => setTimeTravel(true)}>
                <IconHistory size={14} stroke={1.8} /> Go back in time…
              </button>
              <span className="muted">copies a database file up to a moment you pick and opens it on the copy; the current file is kept</span>
            </div>
            {/* what the file is made of: every node's size, from where its bytes are in the log */}
            <div className="process-action">
              <button className="action-button" onClick={() => setNodeSizes(true)} disabled={db.state !== "Open"}>
                <IconChartHistogram size={14} stroke={1.8} /> Node sizes…
              </button>
              <span className="muted">
                {db.state !== "Open"
                  ? "the database must be open"
                  : "how big every node is in the file, by type, and which are the largest - measured from each node's segment in the log"}
              </span>
            </div>
            {dbFileMessage && (
              <div className="process-action">
                <span className="muted">{dbFileMessage}</span>
              </div>
            )}
          </>
        )}
      </section>
      </div>
      <div className="storage-group">
        <div className="storage-group-head">
          <IconTools size={18} stroke={1.7} />
          <h2>Maintenance</h2>
          <span className="muted">what keeps that file small and quick to open</span>
        </div>
      <section className="panel">
        {maintenance && (
          <>
            <div className="facts-grid storage-facts">
              <div className="fact">
                <div className="fact-k">Actions in database file</div>
                <div className="fact-v">{maintenance.open && maintenance.totalActions != null ? formatCount(maintenance.totalActions) : "—"}</div>
              </div>
              <div className="fact">
                <div className="fact-k">Truncatable actions</div>
                <div className="fact-v">{maintenance.open ? formatCount(maintenance.truncatableActions ?? 0) : "—"}</div>
              </div>
              <div
                className="fact"
                title="How much of the file a truncation drops: each truncatable action takes the one that added what it removes along with it. Automatic truncation is due at the redundant share set under Settings › Log truncation."
              >
                <div className="fact-k">Redundant share</div>
                <div className="fact-v">{maintenance.open ? redundantShare(maintenance) : "—"}</div>
              </div>
              <div className="fact">
                <div className="fact-k">Actions not in state snapshot</div>
                <div className="fact-v">{maintenance.open ? formatCount(maintenance.actionsNotInState ?? 0) : "—"}</div>
              </div>
              <div className="fact">
                <div className="fact-k">State snapshot size</div>
                <div className="fact-v">{maintenance.open ? formatBytes(maintenance.stateFileSize ?? 0) : "—"}</div>
              </div>
            </div>
            <div className="process-action">
              <button className="action-button" onClick={onSaveState} disabled={!maintenance.open || stateRunning}>
                Update state snapshot
              </button>
              <span className="muted">{stateRunning ? (stateTask?.label || "writing…") : "writes the current state so the next open replays fewer actions"}</span>
            </div>
            <div className="process-action">
              <button className="action-button" onClick={onTruncate} disabled={!maintenance.open || truncateRunning}>
                Truncate database
              </button>
              <span className="muted">
                {truncateRunning ? (truncateTask?.label ?? "running…") : "rewrites the database file to only the current state"}
              </span>
            </div>
            <div className="process-action">
              <button className="action-button" onClick={onRebuildTextIndex} disabled={!maintenance.open || reindexRunning}>
                <IconTextRecognition size={14} stroke={1.8} /> Rebuild text index
              </button>
              <span className="muted">
                {(reindexRunning ? reindexTask?.label || "queueing…" : null) ??
                  maintenanceMessage ??
                  (maintenance.tasksQueued
                    ? `${formatCount(maintenance.tasksQueued)} background task${maintenance.tasksQueued === 1 ? "" : "s"} still to run`
                    : "extracts the searchable text of every indexed node again and rewrites the search index")}
              </span>
            </div>
            <div className="process-action">
              <button className="action-button" onClick={onRebuildHistory} disabled={!maintenance.open || !history?.settings.enabled}>
                <IconHistory size={14} stroke={1.8} /> Rebuild history index
              </button>
              <span className="muted">
                {!history?.settings.enabled ? (
                  <>
                    change history is off ·{" "}
                    <button
                      className="link-button"
                      onClick={() => openInSettings({ scope: "database", storeId: db.id, sectionId: "maintenance", groupId: "history", path: "LocalSettings.History.Enabled" })}
                    >
                      Settings › History
                    </button>
                  </>
                ) : history.status?.building ? (
                  `building from the log, ${history.status.percent}%`
                ) : (
                  "reads the log files again into the time index of who changed what, in the background"
                )}
              </span>
            </div>
            {history?.settings.enabled && history.status && (
              <div className="facts-grid storage-facts history-facts">
                <div className="fact">
                  <div className="fact-k">History index</div>
                  <div className="fact-v">{formatBytes(history.status.indexBytes)}</div>
                </div>
                <div className="fact">
                  <div className="fact-k">Changes</div>
                  <div className="fact-v">{formatCount(history.status.changes)}</div>
                </div>
                <div className="fact">
                  <div className="fact-k">Reaches back to</div>
                  <div className="fact-v">{history.status.reachesBackToUtc ? new Date(history.status.reachesBackToUtc).toLocaleDateString() : "—"}</div>
                </div>
                <div className="fact" title="Bytes of the log the reader has not read yet">
                  <div className="fact-k">Behind the log</div>
                  <div className="fact-v">{formatBytes(history.status.bytesBehind)}</div>
                </div>
              </div>
            )}
          </>
        )}
      </section>
      </div>
      </div>

      <div className="overview-columns even">
      <div className="storage-group">
        <div className="storage-group-head">
          <IconFolder size={18} stroke={1.7} />
          <h2>File storage</h2>
          <span className="muted">the files behind the file properties</span>
        </div>
      <section className="panel">
        <div className="process-action">
          <button className="action-button" onClick={() => setAuditOptions(true)} disabled={db.state !== "Open" || auditRunning}>
            <IconFileSearch size={14} stroke={1.8} /> Missing and redundant files
          </button>
          <span className="muted">
            {db.state !== "Open"
              ? "the database must be open"
              : auditRunning
                ? auditTask?.label || "scanning…"
                : "finds files the database expects but storage lacks, and files in storage the database no longer uses"}
          </span>
        </div>
        <div className="process-action">
          <button className="action-button" onClick={onFindDuplicates} disabled={db.state !== "Open" || duplicatesRunning}>
            <IconCopy size={14} stroke={1.8} /> Duplicate files
          </button>
          <span className="muted">
            {db.state !== "Open"
              ? "the database must be open"
              : duplicatesRunning
                ? duplicatesTask?.label || "scanning…"
                : "counts the files stored more than once, by the hash and size of every file value, and the bytes that costs"}
          </span>
        </div>
        <div className="process-action">
          <button className="action-button" onClick={onRewriteFiles} disabled={db.state !== "Open" || rewriteRunning}>
            <IconReplace size={14} stroke={1.8} /> Rewrite files…
          </button>
          <span className="muted">
            {db.state !== "Open"
              ? "the database must be open"
              : rewriteRunning
                ? `${rewriteTask?.label || "rewriting…"}`
                : "writes the files into one file store again, with its hash and one copy per content, and points the file values at the copies"}
          </span>
        </div>
        <div className="process-action">
          <button className="action-button" onClick={onDeleteConverted} disabled={db.state !== "Open" || convertedRunning}>
            <IconPhotoCancel size={14} stroke={1.8} /> Reset converted file cache
          </button>
          <span className="muted">
            {convertedRunning ? convertedTask?.label || "working…" : "empties the cache of resized images and converted media; they are recreated on demand"}
          </span>
        </div>
        <div className="process-action">
          <button className="action-button" onClick={onDownloadFileStorage} disabled={fileStorages.length === 0 || storageDownloadRunning}>
            <IconFolderDown size={14} stroke={1.8} /> Download file storage
          </button>
          <span className="muted">
            {storageDownloadRunning
              ? `${storageDownloadTask?.label || "downloading"}${storageDownloadTask?.meta ? " · " + storageDownloadTask.meta : ""}`
              : fileStorages.length === 0
                ? "no file storage configured"
                : fileStorages.length === 1
                  ? `copies ${fileStorages[0].name} (${storageHint(fileStorages[0])}) to a folder on disk`
                  : `copies one of the ${fileStorages.length} file storages to a folder on disk`}
          </span>
        </div>
        <div className="process-action">
          <button className="action-button" onClick={onUploadFileStorage} disabled={!storeUploadTarget || storageUploadRunning}>
            <IconFolderUp size={14} stroke={1.8} /> Upload file storage…
          </button>
          <span className="muted">
            {storageUploadRunning
              ? `${storageUploadTask?.label || "uploading"}${storageUploadTask?.meta ? " · " + storageUploadTask.meta : ""}`
              : !storeUploadTarget
                ? fileStorages.some((s) => s.isDefault)
                  ? "the default file storage keeps its files in a single file, which a folder cannot be uploaded into"
                  : "no file storage configured"
                : `copies a downloaded file storage from a folder on disk into ${storeUploadTarget.name} (${storageHint(storeUploadTarget)}), skipping the files already there with the same size`}
          </span>
          <input
            ref={storeFolderInput}
            type="file"
            hidden
            {...({ webkitdirectory: "" } as object)}
            onChange={(e) => {
              const picked = e.target.files ? folderFromFileList(e.target.files) : null;
              e.target.value = "";
              if (picked) void uploadFileStorage(picked);
            }}
          />
        </div>
        {filesMessage && (
          <div className="process-action">
            <span className="muted">{filesMessage}</span>
          </div>
        )}
      </section>
      </div>
      <div className="storage-group">
        <div className="storage-group-head">
          <IconFlask size={18} stroke={1.7} />
          <h2>Demo content</h2>
          <span className="muted">generated nodes to try things out with</span>
        </div>
      <section className="panel">
        {demo && (
          <>
            <div className="facts-grid storage-facts">
              <div className="fact">
                <div className="fact-k">Node type</div>
                <div className="fact-v" title={demo.nodeType}>
                  {demo.available ? demo.nodeType : "not in this datamodel"}
                </div>
              </div>
              <div className="fact">
                <div className="fact-k">Demo articles stored</div>
                <div className="fact-v">{demo.available ? formatCount(demo.existing) : "—"}</div>
              </div>
            </div>
            <label className="login-remember">
              Articles to add
              <input
                className="text-input demo-count"
                type="number"
                min={1}
                step={1000}
                value={demoCount}
                disabled={!demo.available}
                onChange={(e) => setDemoCount(e.target.value)}
              />
            </label>
            {demo.wikipedia && (
              <label className="login-remember">
                <input type="checkbox" checked={demoWikipedia} onChange={(e) => setDemoWikipedia(e.target.checked)} disabled={!demo.available} />
                Use real articles from {demo.wikipediaPath}
              </label>
            )}
            <div className="process-action">
              <button className="action-button" onClick={onAddDemoContent} disabled={!demo.available || demoRunning}>
                <IconDatabasePlus size={14} stroke={1.8} /> Add demo content
              </button>
              {/* while the run is minimized the line follows it here too, so the panel it was started
                  from is not the one place in the UI that has forgotten about it */}
              <span className="muted">
                {demoRunning
                  ? `${demoTask?.label || "generating"}${demoTask?.meta ? " · " + demoTask.meta : ""}`
                  : (demoMessage ??
                    (!demo.open
                      ? "the database must be open"
                      : !demo.available
                        ? `this datamodel has no ${demo.nodeType} node type to fill in`
                        : "inserts generated articles, continuing from the ones already stored"))}
              </span>
            </div>
          </>
        )}
      </section>
      </div>
      </div>
      <div className="storage-group">
        <div className="storage-group-head">
          <IconGauge size={18} stroke={1.7} />
          <h2>Performance</h2>
          <span className="muted">how fast the storages write and read, measured from this server</span>
        </div>
        <section className="panel">
          <div className="process-action">
            <button className="action-button" onClick={onBenchmark} disabled={benchmarkRunning}>
              <IconGauge size={14} stroke={1.8} /> Benchmark storage…
            </button>
            <span className="muted">
              {benchmarkRunning
                ? `${benchmarkTask?.label || "measuring…"}${benchmarkTask?.meta ? " · " + benchmarkTask.meta : ""}`
                : (benchmarkMessage ??
                  (benchmark
                    ? `last run ${formatTime(benchmark.finishedUtc)}, ${benchmark.storages.length} storage${benchmark.storages.length === 1 ? "" : "s"} - the report compares them`
                    : "writes and reads test files on the storages you pick - small and large pieces, in order and at random - and compares them in a report"))}
            </span>
            {benchmark && (
              <button className="action-button" onClick={() => setBenchmarkOpen(true)}>
                Open report
              </button>
            )}
          </div>
          {benchmark && <BenchmarkSummary run={benchmark} />}
        </section>
      </div>
      {timeTravel && <TimeTravelDialog db={db} onCancel={() => setTimeTravel(false)} onDone={onWentBackInTime} />}
      {nodeSizes && <NodeSizesDialog db={db} onClose={() => setNodeSizes(false)} />}
      {benchmarkStorages && (
        <BenchmarkSetupDialog dbId={db.id} storages={benchmarkStorages} onCancel={() => setBenchmarkStorages(null)} onRun={runBenchmark} />
      )}
      {benchmarkOpen && benchmark && <BenchmarkReportDialog run={benchmark} dbName={db.name} onClose={() => setBenchmarkOpen(false)} />}
      {auditOptions && <FileAuditDialog dbName={db.name} onCancel={() => setAuditOptions(false)} onStart={auditFiles} />}
      {rewriteStores && (
        <RewriteFilesDialog stores={rewriteStores} onCancel={() => setRewriteStores(null)} onRewrite={(choice) => rewriteFiles(choice, rewriteStores)} />
      )}
    </div>
  );
}

// the server caps its own list at 1000; the dialog shows the first of those and counts the rest
const maxListedMissing = 200;
const maxListedDuplicates = 50;

// what a file storage holds, in one line: the folder it is, or the file it appends to
/** Hands a url to the browser to download, the way a click on a download link does. */
function startDownload(url: string) {
  const link = document.createElement("a");
  link.href = url;
  link.download = "";
  document.body.appendChild(link);
  link.click();
  link.remove();
}

function storageHint(storage: FileStorageInfo): string {
  const where = storage.folder ?? storage.files.map((f) => f.key).join(", ");
  return storage.type + (where ? " · " + where : "");
}

function countAndBytes(count: number, bytes: number): string {
  return `${formatCount(count)} file${count === 1 ? "" : "s"} (${formatBytes(bytes)})`;
}

function capped(items: string[], max: number): string[] {
  return items.length <= max ? items : [...items.slice(0, max), `…and ${formatCount(items.length - max)} more`];
}

function leftOutLines(scan: StoreFolderScan, max: number): string[] {
  return capped(
    scan.leftOut.map((f) => `${f.path} — ${f.reason}`),
    max,
  );
}

/** The share of the database file a truncation drops, as automatic truncation measures it: a truncatable action is a
 * remove, and the add before it goes too. A dash from a server older than this page, which does not send the total. */
function redundantShare(m: MaintenanceInfo): string {
  if (m.totalActions == null) return "—";
  if (m.totalActions === 0) return "0%";
  return Math.min(100, Math.round((200 * (m.truncatableActions ?? 0)) / m.totalActions)) + "%";
}

