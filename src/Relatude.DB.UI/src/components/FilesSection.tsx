import { useCallback, useEffect, useMemo, useRef, useState, type DragEvent, type MouseEvent as ReactMouseEvent } from "react";
import {
  IconAlertTriangle,
  IconArrowDown,
  IconArrowUp,
  IconChevronDown,
  IconChevronRight,
  IconDatabaseImport,
  IconDownload,
  IconEye,
  IconCopy,
  IconFile,
  IconFileExport,
  IconFileZip,
  IconFolder,
  IconFolderDown,
  IconFolderFilled,
  IconFolderOpen,
  IconFolderOpenFilled,
  IconFolderPlus,
  IconFolderUp,
  IconFolderX,
  IconHistory,
  IconLayoutGrid,
  IconList,
  IconLoader2,
  IconLockOpen,
  IconPencil,
  IconRefresh,
  IconSearch,
  IconSum,
  IconTrash,
  IconUpload,
  IconWorld,
} from "@tabler/icons-react";
import {
  breakLeases,
  createFolder,
  deleteFiles,
  deleteFolderWithProgress,
  downloadFolderToDirectory,
  downloadUrl,
  downloadZipToSink,
  fetchFilePurposes,
  fetchFolder,
  fetchFolderSize,
  fetchIoList,
  fetchLeases,
  fetchNameMap,
  folderNote,
  friendlyName,
  friendlyPath,
  itemsFromDrop,
  moveFiles,
  nameProblem as storageNameProblem,
  pickDirectory,
  renameFile,
  renameFolder,
  resolveDroppedItems,
  scanFolderRecursive,
  uploadEntries,
  zipFolderUrl,
  type DeepListing,
  type FileInfo,
  type FilePurposes,
  type FolderListing,
  type FolderSize,
  type IoInfo,
  type LeasedBlob,
  type MoveResult,
  type NameMap,
  type UploadEntry,
  type ZipSink,
} from "../server/files";
import type { DatabaseInfo } from "../server/serverInfo";
import { formatBytes, formatDateTime, formatTime } from "../format";
import { runWithProgress, showConfirm, showError, showInfo, showPrompt, type ProgressController } from "../dialogs";
import { adoptDbFile, type LogFileSource } from "../server/storage";
import { TimeTravelDialog } from "./TimeTravelDialog";
import { displayType } from "../code/language";
import { useVirtualWindow, windowPad } from "../virtualWindow";
import { FileTile } from "./FileTile";
import { FileViewer } from "./FileViewer";
import { usePhone } from "../media";
import { MoveFilesDialog, type MoveChoice } from "./MoveFilesDialog";

// Selection is one thing here: a click on a file row selects that file (ctrl toggles, shift takes a
// range, the checkbox toggles), and folders are ticked in the tree - once "Select folders" has put
// the boxes there. Exactly one selected file and no selected folder opens the viewer panel to the
// right; anything else gives the list the whole width.
//
// The list itself has two switches. "Include subfolders" replaces the open folder's files with
// every file below it as well, gathered folder by folder behind a progress dialog so a big tree can
// be watched and given up on; it starts off and goes off again with every folder opened, since it
// asks about one folder and nobody means to walk a tree by clicking through it. "Thumbnails" draws
// the same files as pictures instead of rows - a scaled down copy from the server for an image, a
// frame for a video, its type icon for everything else.
//
// Either way only what is on screen is built (see useVirtualWindow), with two fillers standing in
// for the rows above and below, and a tile only asks for its picture once it is there (see
// useInView), so a listing of tens of thousands of files costs a screenful of dom and a screenful
// of thumbnails rather than all of either.

type SortColumn = "name" | "type" | "size" | "modified";
interface SortState {
  column: SortColumn;
  ascending: boolean;
}

type ViewMode = "list" | "thumbnails";

// what a delete or a move of the selection takes (see selectionToActOn)
interface ActOn {
  fileKeys: string[];
  topFolders: string[];
  label: string; // "3 files and 2 folders"
  touchesPrimary: boolean; // some of it is the database's own data
}

export function FilesSection({ db }: { db: DatabaseInfo }) {
  const [ios, setIos] = useState<IoInfo[]>([]);
  const [ioId, setIoId] = useState<string | null>(null);
  const [listings, setListings] = useState<Record<string, FolderListing>>({});
  const [expanded, setExpanded] = useState<Set<string>>(new Set([""]));
  const [path, setPath] = useState("");
  const [selected, setSelected] = useState<Set<string>>(new Set()); // file keys, within the open folder
  const [selectedFolders, setSelectedFolders] = useState<Set<string>>(new Set()); // folder paths, anywhere in the tree
  const selectionAnchor = useRef<string | null>(null); // the row a shift-click ranges from
  const [treeSizes, setTreeSizes] = useState<Record<string, FolderSize | "pending">>({});
  const [error, setError] = useState<string | null>(null);
  const [message, setMessage] = useState<string | null>(null);
  // the file the go-back-in-time dialog was opened on, when it is up
  const [timeTravel, setTimeTravel] = useState<LogFileSource | null>(null);
  // whether the viewer's editor holds unsaved changes (a ref: the guards below read it inside
  // async handlers)
  const viewerDirty = useRef(false);
  const onViewerDirty = useCallback((dirty: boolean) => {
    viewerDirty.current = dirty;
  }, []);
  const [treeWidth, setTreeWidth] = useState(() => Number(localStorage.getItem(treeWidthKey)) || 260);
  const [viewerWidth, setViewerWidth] = useState(() => Number(localStorage.getItem(viewerWidthKey)) || 520);
  const [resizing, setResizing] = useState<"tree" | "viewer" | null>(null);
  const bodyRef = useRef<HTMLDivElement>(null); // measured while dragging the viewer's divider
  const listRef = useRef<HTMLDivElement>(null); // the file list, which holds the keyboard once clicked
  const cursorFile = useRef<string | null>(null); // the row the keyboard walks from: the last one clicked or moved to
  const [sort, setSort] = useState<SortState>(() => readSort());
  // the name filter of the open folder's list: typed, kept while the folders are browsed, gone with the provider
  const [filter, setFilter] = useState("");
  // index files are named after the property they index, so most of the tree reads as guids until
  // this is on; the map comes from the database and the substitution is display only
  const [names, setNames] = useState<NameMap>({});
  const [purposes, setPurposes] = useState<FilePurposes>({});
  useEffect(() => {
    fetchFilePurposes().then(setPurposes, () => {}); // without them the types are shown alone
  }, []);
  const [friendly, setFriendly] = useState(() => localStorage.getItem(friendlyNamesKey) === "true");
  // the tick boxes on the folders, for gathering several into one delete: off until asked for, since
  // a box on every row of the tree is noise to everyone who is only browsing it
  const [folderChecks, setFolderChecks] = useState(() => localStorage.getItem(folderChecksKey) === "true");
  const show = useCallback((name: string) => (friendly ? friendlyName(name, names) : name), [friendly, names]);
  const showPath = useCallback((p: string) => (friendly ? friendlyPath(p, names) : p), [friendly, names]);
  // rows or pictures
  const [view, setView] = useState<ViewMode>(() => (localStorage.getItem(viewModeKey) === "thumbnails" ? "thumbnails" : "list"));
  // The list reaches into the subfolders as well; the walk that gathers them is below. Off to begin
  // with, and off again with every folder opened: it is a question asked of one folder ("what is
  // under here?"), and a walk of thousands of files is not what anyone means to arrive at by opening
  // a folder or by coming back to the section, so it is never remembered.
  const [recursive, setRecursive] = useState(false);
  const [findingLeases, setFindingLeases] = useState(false);
  // what that walk found, and the folder it was made from: a listing kept until something makes it
  // stale (another folder, another provider, a file written or deleted)
  const [deepFiles, setDeepFiles] = useState<({ ioId: string; path: string } & DeepListing) | null>(null);
  const scanning = useRef(false); // no second walk while one is running: only one progress dialog exists

  function toggleFriendly() {
    const next = !friendly;
    setFriendly(next);
    localStorage.setItem(friendlyNamesKey, String(next));
  }

  async function toggleFolderChecks() {
    const next = !folderChecks;
    // hiding the boxes lets go of the folders they ticked: a folder still counted in "Delete N
    // selected" with nothing on screen saying so is the one thing this must not leave behind
    if (!next && selectedFolders.size > 0 && !(await changeSelection(selected, new Set()))) return;
    setFolderChecks(next);
    localStorage.setItem(folderChecksKey, String(next));
  }

  function chooseView(next: ViewMode) {
    setView(next);
    localStorage.setItem(viewModeKey, next);
  }

  function toggleRecursive() {
    const next = !recursive;
    setRecursive(next);
    if (!next) setDeepFiles(null);
  }

  function resetView() {
    setListings({});
    setExpanded(new Set([""]));
    setPath("");
    setSelected(new Set());
    setSelectedFolders(new Set());
    selectionAnchor.current = null;
    setTreeSizes({});
    setFilter("");
    setRecursive(false);
    setDeepFiles(null);
    viewerDirty.current = false;
  }

  // Where the view was left in this database: the storage and the folder come back when it opens again,
  // after a visit to another page or a reload. Held here until the folder is open again,
  // and dropped as soon as the user opens something else.
  const restoring = useRef<FilesLocation | null>(null);
  // the providers of the active database; reset everything when the database changes
  useEffect(() => {
    setIos([]);
    setIoId(null);
    resetView();
    setError(null);
    setNames({});
    const remembered = readLocation(db.id);
    fetchIoList(db.id)
      .then((list) => {
        setIos(list);
        const back = remembered && list.some((candidate) => candidate.id === remembered.ioId) ? remembered : null;
        restoring.current = back;
        // else the storage the database's log file is on: where its own data is, so the obvious place to look
        setIoId(back?.ioId ?? (list.find((candidate) => candidate.roles?.includes("database")) ?? list[0])?.id ?? null);
      })
      .catch((e) => setError(e instanceof Error ? e.message : String(e)));
    // names are a nicety: a database that cannot answer just keeps showing guids
    fetchNameMap(db.id)
      .then(setNames)
      .catch(() => setNames({}));
  }, [db.id]);

  // The provider on screen, read when a listing comes back. The listings are kept by path alone, so a
  // listing of a provider that has been switched away from since it was asked for - by an upload
  // minimized into the top bar and finishing later, say - would be filed under the wrong tree.
  const shownIo = useRef<string | null>(null);
  useEffect(() => {
    shownIo.current = ioId; // before the effect below asks for the new provider's root
  }, [ioId]);
  // the folder on screen, for the same reason: a minimized move finishing reads it (see afterItemsLeft)
  const openPath = useRef(path);
  useEffect(() => {
    openPath.current = path;
  }, [path]);
  // the listings as they are now, for the same reason (see afterItemsArrived)
  const listingsNow = useRef(listings);
  useEffect(() => {
    listingsNow.current = listings;
  }, [listings]);
  const loadFolder = useCallback(
    (io: string, folderPath: string) => {
      fetchFolder(io, folderPath)
        .then((listing) => {
          if (shownIo.current !== io) return;
          setListings((prev) => ({ ...prev, [folderPath]: listing }));
          setError(null);
        })
        .catch((e) => {
          if (shownIo.current === io) setError(e instanceof Error ? e.message : String(e));
        });
    },
    [setListings],
  );

  // Opens the remembered folder once its storage is on screen. Its listing is asked for first, so a
  // folder that has gone since leaves the view at the root rather than at an error; the folders above
  // it are opened in the tree, so it shows where it is.
  const restoreFolder = useCallback(
    (io: string, target: string) => {
      fetchFolder(io, target)
        .then((listing) => {
          if (shownIo.current !== io || restoring.current?.path !== target) return; // the user moved on meanwhile
          restoring.current = null;
          const segments = target.split("/");
          const above = ["", ...segments.slice(0, -1).map((_, i) => segments.slice(0, i + 1).join("/"))];
          setListings((prev) => ({ ...prev, [target]: listing }));
          setExpanded(new Set(above));
          for (const folder of above) if (folder !== "") loadFolder(io, folder);
          setPath(target);
        })
        .catch(() => {
          if (restoring.current?.path !== target) return;
          restoring.current = null;
          writeLocation(db.id, { ioId: io, path: "" }); // gone: the root it is, next time too
        });
    },
    [db.id, loadFolder],
  );

  // load the root whenever the provider changes, and the remembered folder when it is the one coming back
  useEffect(() => {
    if (!ioId) return;
    resetView();
    loadFolder(ioId, "");
    const target = restoring.current;
    if (target && target.ioId === ioId && target.path) restoreFolder(ioId, target.path);
    else restoring.current = null;
  }, [ioId, loadFolder, restoreFolder]);

  // remembered as it changes, once a remembered folder is back (or given up on)
  useEffect(() => {
    if (!ioId || restoring.current) return;
    writeLocation(db.id, { ioId, path });
  }, [db.id, ioId, path]);

  const listing = listings[path];
  // the deep listing counts only while it is the one made for this provider and this folder; until
  // the walk below has caught up, the open folder's own files are what the list shows
  const deep = recursive && deepFiles?.ioId === ioId && deepFiles.path === path ? deepFiles : null;
  const files = deep ? deep.files : (listing?.files ?? []);
  const io = ios.find((candidate) => candidate.id === ioId) ?? null;
  // the app root or a system folder: not database storage, so the type column reads from the
  // extension and the notice is a different one
  const serverFolder = io?.kind === "folder";
  const rootName = serverFolder && io ? io.name : "the storage root";
  const typeOf = useCallback(
    (f: FileInfo) => {
      // outside the installation's own folders a server folder's files only look like the database's
      const ours = !serverFolder || /^relatude\.(settings|data)\//i.test(f.key);
      return ours && f.description && f.description !== "-" ? f.description : displayType(fileName(f.key));
    },
    [serverFolder],
  );
  const purposeOf = useCallback((f: FileInfo) => purposes[typeOf(f)] ?? "", [purposes, typeOf]);
  const about = (f: FileInfo) => [f.key, typeOf(f), purposeOf(f)].filter((line) => line !== "").join("\n");
  // What a file is called in the list: its name, or - once the list reaches into the subfolders -
  // the path it sits at below the open folder, so two files with the same name are told apart and
  // the filter can be pointed at a folder ("images/*.png").
  const rowName = useCallback((key: string) => (deep ? relativeKey(key, path) : fileName(key)), [deep, path]);
  // the list is the open folder's files, narrowed by the filter to the names it matches - the name
  // as it is shown as well as the real one, so a friendly name is found too while those are on
  const matcher = useMemo(() => nameMatcher(filter), [filter]);
  const shownFiles = useMemo(
    () => sortFiles(matcher ? files.filter((f) => matcher(rowName(f.key)) || matcher(show(rowName(f.key)))) : files, sort, typeOf, rowName),
    [files, matcher, rowName, show, sort, typeOf],
  );
  const listedSize = shownFiles.reduce((sum, f) => sum + f.size, 0);
  // A listing that reaches into the subfolders is often thousands of files and can be tens of
  // thousands: only the ones on screen are built, and two fillers stand in for the rest so the
  // scrollbar and the scroll position stay honest (see useVirtualWindow).
  // the viewer: exactly one file and no folder selected
  const viewFile = selected.size === 1 && selectedFolders.size === 0 ? (files.find((f) => selected.has(f.key)) ?? null) : null;
  // On a phone the tree, the list and the viewer cannot stand side by side: the tree goes over the
  // list, the list keeps only the name and the size, and a file opened from it covers the page
  // until its viewer is closed (app.css). The column widths dragged on a wider screen are left alone.
  const phone = usePhone();
  const compact = viewFile !== null || phone; // the viewer is open: the list keeps the name and the size
  // Rows of two lines, a file's type and what it is for: all of them or none, as the window counts on
  // every row being as high as the next.
  const hasPurposes = useMemo(() => shownFiles.some((f) => purposeOf(f) !== ""), [shownFiles, purposeOf]);
  const described = !compact && hasPurposes;
  const listWindow = useVirtualWindow({ count: shownFiles.length, item: "[data-file-row]", layout: view + (described ? " described" : "") });
  const builtFiles = shownFiles.slice(listWindow.first, listWindow.last);
  // Two things want the scroller, so they share one callback - and the same one every render: an
  // inline ref would be a new function each time, which react reads as a different ref and hands the
  // element to again.
  const attachList = useCallback(
    (el: HTMLDivElement | null) => {
      listRef.current = el; // the tiles observe it, and the keyboard lands on it
      listWindow.ref(el);
    },
    [listWindow.ref],
  );
  const allSelected = shownFiles.length > 0 && shownFiles.every((f) => selected.has(f.key));
  // the open folder belongs to the database's own storage: everything in it is the real data
  const primaryData = listing?.isPrimaryData === true;

  // Gathers the open folder and everything below it, behind the progress dialog. Giving up (or a
  // failure, which the dialog has already reported) turns the switch off rather than leaving the
  // list saying it reaches into the subfolders when it does not.
  const scanDeep = useCallback(async (io: string, folderPath: string, where: string) => {
    if (scanning.current) return;
    scanning.current = true;
    try {
      // runWithProgress reports what went wrong itself and answers undefined; it only throws when
      // another task holds the one progress dialog, and then there is nothing to say either
      const found = await runWithProgress(`List ${where} and everything below it`, (ctl) => scanFolderRecursive(ctl, io, folderPath, where));
      if (found) {
        setDeepFiles({ ioId: io, path: folderPath, ...found });
        return;
      }
    } catch {
      // the dialog was busy
    } finally {
      scanning.current = false;
    }
    setRecursive(false);
  }, []);

  // the walk runs whenever the switch is on and there is no listing for the open folder: it was just
  // switched on, another folder was opened, or something invalidated the one there was
  useEffect(() => {
    if (!recursive || !ioId || (deepFiles?.ioId === ioId && deepFiles.path === path)) return;
    void scanDeep(ioId, path, showPath(path) || rootName);
  }, [recursive, ioId, path, deepFiles, rootName, scanDeep, showPath]);

  // Reloads what the list shows after something changed it. The open folder is always reloaded (the
  // tree reads its listing too); a deep listing is dropped, and the walk above makes it again.
  const reloadList = useCallback(
    (io: string, folderPath: string) => {
      loadFolder(io, folderPath);
      setDeepFiles((prev) => (prev && prev.ioId === io && prev.path === folderPath ? null : prev));
    },
    [loadFolder],
  );

  // The selection follows the filter: a file the filter hides is no longer selected, so what the
  // buttons say they act on is what the list shows. The one exception is the file open in the viewer
  // while it holds unsaved changes - nothing takes that away without asking, and a filter being
  // typed is no place to ask.
  useEffect(() => {
    if (!matcher) return;
    const shown = new Set(shownFiles.map((f) => f.key));
    setSelected((prev) => {
      const kept = [...prev].filter((key) => shown.has(key) || (viewerDirty.current && viewFile?.key === key));
      return kept.length === prev.size ? prev : new Set(kept);
    });
  }, [matcher, shownFiles, viewFile]);

  // the editor may hold changes; nothing that would take its file away goes ahead without asking
  async function confirmDiscard(): Promise<boolean> {
    if (!viewerDirty.current) return true;
    const { ok } = await showConfirm("Discard unsaved changes?", "The file open in the viewer has changes that have not been saved.", {
      confirmLabel: "Discard",
      danger: true,
    });
    if (ok) viewerDirty.current = false;
    return ok;
  }

  // every change of selection goes through here, so the viewer's unsaved changes are never lost
  // without a word: the viewed file stays viewed only if it remains the single selection
  async function changeSelection(nextFiles: Set<string>, nextFolders: Set<string> = selectedFolders): Promise<boolean> {
    const nextView = nextFiles.size === 1 && nextFolders.size === 0 ? [...nextFiles][0] : null;
    if (viewFile && nextView !== viewFile.key && !(await confirmDiscard())) return false;
    setSelected(nextFiles);
    if (nextFolders !== selectedFolders) setSelectedFolders(nextFolders);
    return true;
  }

  // the folders the tree shows below folderPath, relative to it
  function visibleSubFolders(folderPath: string): string[] {
    const found: string[] = [];
    const walk = (at: string, relative: string) => {
      if (!expanded.has(at)) return;
      for (const sub of listings[at]?.subFolders ?? []) {
        const rel = relative === "" ? sub.name : `${relative}/${sub.name}`;
        found.push(rel);
        walk(at === "" ? sub.name : `${at}/${sub.name}`, rel);
      }
    };
    walk(folderPath, "");
    return found;
  }

  function computeTreeSize(folderPath: string) {
    if (!ioId) return;
    const subPaths = visibleSubFolders(folderPath);
    const absolute = (rel: string) => (folderPath === "" ? rel : `${folderPath}/${rel}`);
    setTreeSizes((prev) => ({ ...prev, [folderPath]: "pending" }));
    fetchFolderSize(ioId, folderPath, subPaths)
      .then(({ subFolders, ...size }) =>
        setTreeSizes((prev) => {
          const next = { ...prev, [folderPath]: size };
          for (const [rel, subSize] of Object.entries(subFolders ?? {})) next[absolute(rel)] = subSize;
          return next;
        }),
      )
      .catch(() => setTreeSizes((prev) => ({ ...prev, [folderPath]: { size: -1, fileCount: 0, folderCount: 0 } })));
  }

  // opens the folder (its files show in the list) without expanding its tree node; expanding and
  // collapsing is the chevron's job. Ticked folders stay ticked: they may be gathered for a delete
  async function openFolder(folderPath: string) {
    restoring.current = null; // a folder picked by hand outranks the one still coming back
    if (folderPath !== path) {
      if (!(await confirmDiscard())) return;
      setSelected(new Set());
      selectionAnchor.current = null;
      // the switch is the open folder's question, so the folder just opened is asked the plain one
      setRecursive(false);
      setDeepFiles(null);
    }
    setPath(folderPath);
    if (ioId) loadFolder(ioId, folderPath);
  }

  function toggleExpand(folderPath: string) {
    setExpanded((prev) => {
      const next = new Set(prev);
      if (next.has(folderPath)) {
        next.delete(folderPath);
      } else {
        next.add(folderPath);
        if (ioId && !listings[folderPath]) loadFolder(ioId, folderPath);
      }
      return next;
    });
  }

  function toggleFolderSelected(folderPath: string) {
    const next = new Set(selectedFolders);
    if (next.has(folderPath)) next.delete(folderPath);
    else next.add(folderPath);
    changeSelection(selected, next);
  }

  // Whether the file is one of the database's own: everything in the open folder is when that folder
  // is, and a listing that reaches into the subfolders can hold files from data folders further down
  // even when the folder standing open is nothing of the sort.
  function isPrimaryFile(key: string): boolean {
    if (primaryData) return true;
    return deep !== null && deep.primaryFolders.some((folder) => key.startsWith(folder + "/"));
  }

  // whether the folder is, or sits below, one of the database's own data folders: from its own
  // listing when loaded, from the walk that reached it, else from the stub in its parent's listing
  function isPrimaryFolder(folderPath: string): boolean {
    if (listings[folderPath]?.isPrimaryData) return true;
    // a folder the deep walk reached: its own listing said so, and nothing else here has seen it
    if (deep?.primaryFolders.includes(folderPath)) return true;
    const parent = parentOf(folderPath);
    const name = fileName(folderPath);
    return listings[parent]?.subFolders.some((sub) => sub.name === name && sub.isPrimaryData) === true;
  }

  // ---- file rows: click, ctrl-click, shift-click, checkbox ----

  function onRowClick(e: ReactMouseEvent, file: FileInfo) {
    cursorFile.current = file.key;
    if (e.shiftKey && selectionAnchor.current !== null) {
      const from = shownFiles.findIndex((f) => f.key === selectionAnchor.current);
      const to = shownFiles.findIndex((f) => f.key === file.key);
      if (from >= 0 && to >= 0) {
        const range = shownFiles.slice(Math.min(from, to), Math.max(from, to) + 1).map((f) => f.key);
        const next = e.ctrlKey || e.metaKey ? new Set(selected) : new Set<string>();
        for (const key of range) next.add(key);
        changeSelection(next);
        return;
      }
    }
    selectionAnchor.current = file.key;
    if (e.ctrlKey || e.metaKey) {
      toggleOne(file.key);
      return;
    }
    changeSelection(new Set([file.key]));
  }

  function toggleOne(key: string) {
    const next = new Set(selected);
    if (next.has(key)) next.delete(key);
    else next.add(key);
    selectionAnchor.current = key;
    changeSelection(next);
  }

  function toggleAll() {
    changeSelection(allSelected ? new Set() : new Set(shownFiles.map((f) => f.key)));
  }

  // The arrows walk the list the way they do in a file manager: down and up select the next or the
  // previous file - which opens it in the viewer, since one selected file is what the viewer shows -
  // shift extends the selection from where it started, home and end jump, page keys take ten rows.
  // In the thumbnail view a row is however many tiles fit across, so down and up move by that and
  // left and right by one; in the list a row is one file and the step is one either way. The list is
  // the one stop in the tab order; a click on a row lands the keyboard on it.
  function onListKeyDown(e: React.KeyboardEvent<HTMLDivElement>) {
    if (shownFiles.length === 0 || e.ctrlKey || e.metaKey || e.altKey) return;
    const keys = shownFiles.map((f) => f.key);
    const last = keys.length - 1;
    const current = cursorFile.current === null ? -1 : keys.indexOf(cursorFile.current);
    const perRow = listWindow.perRow; // one down a list, however many tiles fit across a grid
    let next: number;
    switch (e.key) {
      case "ArrowDown":
        next = current < 0 ? 0 : Math.min(last, current + perRow);
        break;
      case "ArrowUp":
        next = current < 0 ? last : Math.max(0, current - perRow);
        break;
      case "ArrowRight":
        if (perRow === 1) return; // in a list the horizontal arrows are the caret's, not the cursor's
        next = current < 0 ? 0 : Math.min(last, current + 1);
        break;
      case "ArrowLeft":
        if (perRow === 1) return;
        next = current < 0 ? last : Math.max(0, current - 1);
        break;
      case "PageDown":
        next = Math.min(last, Math.max(0, current) + 10 * perRow);
        break;
      case "PageUp":
        next = Math.max(0, Math.max(0, current) - 10 * perRow);
        break;
      case "Home":
        next = 0;
        break;
      case "End":
        next = last;
        break;
      default:
        return;
    }
    e.preventDefault(); // the scroller would scroll instead
    const key = keys[next];
    cursorFile.current = key;
    const anchor = selectionAnchor.current;
    if (e.shiftKey && anchor !== null && keys.includes(anchor)) {
      const from = keys.indexOf(anchor);
      void changeSelection(new Set(keys.slice(Math.min(from, next), Math.max(from, next) + 1)));
    } else {
      selectionAnchor.current = key;
      void changeSelection(new Set([key]));
    }
    // the row walked onto may not be built yet, so the scroller is moved by where the row would be
    // rather than by the element (see useVirtualWindow)
    listWindow.reveal(next);
  }

  function toggleSort(column: SortColumn) {
    setSort((prev) => {
      const next: SortState = prev.column === column ? { column, ascending: !prev.ascending } : { column, ascending: column === "name" || column === "type" };
      localStorage.setItem(sortKey, JSON.stringify(next));
      return next;
    });
  }

  // what a name may look like, as the server will judge it: database storage keeps to the file
  // key alphabet, a server folder takes any legal file system name
  function nameProblem(name: string): string | null {
    return storageNameProblem(name, serverFolder);
  }

  async function onRenameFile(file: FileInfo) {
    if (!ioId || !io?.canRenameFile) return;
    const current = fileName(file.key);
    const dot = current.lastIndexOf(".");
    const name = await showPrompt(`Rename ${current}`, "", {
      label: "New name",
      initial: current,
      confirmLabel: "Rename",
      selectEnd: dot > 0 ? dot : current.length,
      validate: nameProblem,
    });
    if (name === null || name.trim() === current) return;
    try {
      const result = await renameFile(ioId, file.key, name.trim());
      setSelected((prev) => {
        if (!prev.has(file.key)) return prev;
        const next = new Set(prev);
        next.delete(file.key);
        next.add(result.key);
        return next;
      });
      if (selectionAnchor.current === file.key) selectionAnchor.current = result.key;
      setMessage(`Renamed to ${fileName(result.key)}.`);
      reloadList(ioId, path);
    } catch (e) {
      showError("Rename failed", e instanceof Error ? e.message : String(e));
    }
  }

  async function onRenameFolder() {
    if (!ioId || path === "" || !io?.canRenameFolder) return;
    if (!(await confirmDiscard())) return;
    const current = fileName(path);
    const name = await showPrompt(`Rename folder ${current}`, "", { label: "New name", initial: current, confirmLabel: "Rename", validate: nameProblem });
    if (name === null || name.trim() === current) return;
    try {
      const result = await renameFolder(ioId, path, name.trim());
      const oldPath = path;
      const parent = parentOf(oldPath);
      const moved = (key: string) => (key === oldPath || key.startsWith(oldPath + "/") ? result.path + key.slice(oldPath.length) : key);
      // everything cached at or below the old path is stale; expansion and ticks follow the folder
      setListings((prev) => Object.fromEntries(Object.entries(prev).filter(([key]) => key !== oldPath && !key.startsWith(oldPath + "/"))));
      setExpanded((prev) => new Set([...prev].map(moved)));
      setSelectedFolders((prev) => new Set([...prev].map(moved)));
      setTreeSizes({});
      setSelected(new Set());
      setPath(result.path);
      loadFolder(ioId, parent);
      loadFolder(ioId, result.path);
      setMessage(`Renamed folder to ${name.trim()}.`);
    } catch (e) {
      showError("Rename failed", e instanceof Error ? e.message : String(e));
    }
  }

  async function onCreateFolder() {
    if (!ioId) return;
    const name = await showPrompt("New folder", `Created in ${showPath(path) || rootName}.`, {
      label: "Folder name",
      confirmLabel: "Create",
      validate: nameProblem,
    });
    if (name === null) return;
    try {
      const result = await createFolder(ioId, path, name.trim());
      if (result.persisted) {
        loadFolder(ioId, path);
        setExpanded((prev) => new Set(prev).add(path));
        setMessage(`Created ${name.trim()}.`);
      } else {
        // virtual folders: it exists once something is in it, so the open (empty) folder is where
        // the next upload should go
        setMessage(`${io?.type ?? "This"} storage keeps a folder only while it holds a file: upload something into ${name.trim()} to keep it.`);
      }
      openFolder(result.path);
    } catch (e) {
      showError("Could not create the folder", e instanceof Error ? e.message : String(e));
    }
  }

  // the dividers: the one between tree and list moves the tree's width, the one between list and
  // viewer moves the viewer's; the list takes what is left
  function startResize(e: ReactMouseEvent, which: "tree" | "viewer") {
    e.preventDefault();
    const startX = e.clientX;
    const startWidth = which === "tree" ? treeWidth : viewerWidth;
    setResizing(which);
    document.body.style.cursor = "col-resize";
    const move = (ev: MouseEvent) => {
      const delta = ev.clientX - startX;
      if (which === "tree") setTreeWidth(Math.max(160, Math.min(700, startWidth + delta)));
      else setViewerWidth(Math.max(320, Math.min(maxViewerWidth(), startWidth - delta)));
    };
    const up = () => {
      window.removeEventListener("mousemove", move);
      window.removeEventListener("mouseup", up);
      document.body.style.cursor = "";
      setResizing(null);
      if (which === "tree") {
        setTreeWidth((width) => {
          localStorage.setItem(treeWidthKey, String(width));
          return width;
        });
      } else {
        setViewerWidth((width) => {
          localStorage.setItem(viewerWidthKey, String(width));
          return width;
        });
      }
    };
    window.addEventListener("mousemove", move);
    window.addEventListener("mouseup", up);
  }

  // What a delete or a move of the selection acts on: the selected files of the open folder and the
  // ticked folders. A ticked folder inside another ticked folder goes with its parent, and so does a
  // selected file inside a ticked folder.
  function selectionToActOn(): ActOn {
    const folders = [...selectedFolders].filter((f) => f !== "").sort();
    const topFolders = folders.filter((f) => !folders.some((other) => other !== f && f.startsWith(other + "/")));
    const fileKeys = files.filter((f) => selected.has(f.key) && !topFolders.some((folder) => f.key.startsWith(folder + "/"))).map((f) => f.key);
    const parts: string[] = [];
    if (fileKeys.length > 0) parts.push(`${fileKeys.length} file${fileKeys.length === 1 ? "" : "s"}`);
    if (topFolders.length > 0) parts.push(`${topFolders.length} folder${topFolders.length === 1 ? "" : "s"}`);
    return { fileKeys, topFolders, label: parts.join(" and "), touchesPrimary: fileKeys.some(isPrimaryFile) || topFolders.some(isPrimaryFolder) };
  }

  // Whatever took files and folders away (a delete, a move) takes them out of the selection and the
  // caches, and if the open folder went with them, the page goes to its parent. Also after a cancel:
  // some of it may have gone. A move runs minimized while the storage is browsed, so this reads where
  // the page is now rather than where it was when the move began, and leaves alone a page that has
  // gone over to another provider.
  function afterItemsLeft(io: string, topFolders: string[], fileKeys: string[]) {
    if (shownIo.current !== io) return;
    const under = (key: string) => topFolders.some((f) => key === f || key.startsWith(f + "/"));
    const left = new Set(fileKeys);
    const stays = (key: string) => !left.has(key) && !under(key);
    setSelected((prev) => (([...prev].every(stays)) ? prev : new Set([...prev].filter(stays))));
    setSelectedFolders((prev) => ([...prev].some(under) ? new Set([...prev].filter((f) => !under(f))) : prev));
    if (selectionAnchor.current !== null && !stays(selectionAnchor.current)) selectionAnchor.current = null;
    setListings((prev) => Object.fromEntries(Object.entries(prev).filter(([key]) => !under(key))));
    setTreeSizes({});
    for (const folder of topFolders) loadFolder(io, parentOf(folder));
    setDeepFiles(null); // a deep listing held what just went, wherever it stood
    const open = openPath.current;
    const gone = topFolders.find((f) => open === f || open.startsWith(f + "/"));
    if (gone) {
      setPath(parentOf(gone));
      loadFolder(io, parentOf(gone));
    } else {
      loadFolder(io, open);
    }
  }

  // ---- move or copy: the same selection, into another folder of this storage or into another storage ----

  // the selection the move dialog is open on, and whether it was opened to move or to copy
  const [moving, setMoving] = useState<{ what: ActOn; mode: "move" | "copy" } | null>(null);

  function onMoveSelected(mode: "move" | "copy") {
    if (!ioId) return;
    const what = selectionToActOn();
    if (what.fileKeys.length + what.topFolders.length > 0) setMoving({ what, mode });
  }

  async function onMoveChosen(what: ActOn, choice: MoveChoice) {
    setMoving(null);
    if (!ioId) return;
    const from = ioId;
    const target = ios.find((candidate) => candidate.id === choice.toIoId);
    const same = choice.toIoId === from;
    const where = same
      ? choice.targetPath || `the root of ${target?.name ?? "this storage"}`
      : (target?.name ?? "the other storage") + (choice.targetPath ? ` / ${choice.targetPath}` : "");
    if (what.touchesPrimary && !choice.keepOriginals && !(await confirmPrimaryMove(what.label, where))) return;
    // the file in the viewer goes too: its unsaved changes would be saved into a file that is gone
    const takesViewed = viewFile !== null && !choice.keepOriginals && what.fileKeys.includes(viewFile.key);
    if (takesViewed) {
      if (!(await confirmDiscard())) return;
      viewerDirty.current = false;
    }
    const verb = choice.keepOriginals ? "Copy" : "Move";
    const result = await runWithProgress(
      `${verb} ${what.label} to ${where}`,
      (ctl) =>
        moveFiles(ctl, {
          fromIoId: from,
          toIoId: choice.toIoId,
          basePath: path,
          files: what.fileKeys,
          folders: what.topFolders,
          targetPath: choice.targetPath,
          overwrite: choice.overwrite,
          keepOriginals: choice.keepOriginals,
        }),
      { minimizable: true },
    );
    // a copy leaves everything where it was; a move, even a cancelled one, may have taken some of it
    if (!choice.keepOriginals) afterItemsLeft(from, what.topFolders, what.fileKeys);
    // within one storage the tree on screen is the target's as well: the folder it went into, and the
    // folders above it, have something new in them
    if (same) afterItemsArrived(from, choice.targetPath);
    if (!result) return;
    const summary = moveSummary(result, choice.keepOriginals ? "Copied" : "Moved", where);
    if (result.filesFailed > 0) {
      showError(`Not everything was ${choice.keepOriginals ? "copied" : "moved"}`, summary, [...result.errors, ...result.skipped.map((key) => `${key}: already there, left as it was`)]);
    } else if (result.filesSkipped > 0) {
      showInfo("Some files were already there", summary, result.skipped);
    } else {
      setMessage(summary);
    }
  }

  // What a move or copy within the storage on screen brought: the listings of the target folder and
  // of every folder above it that is loaded are asked for again, so new folders show in the tree.
  function afterItemsArrived(io: string, targetPath: string) {
    if (shownIo.current !== io) return;
    const segments = targetPath === "" ? [] : targetPath.split("/");
    const chain = ["", ...segments.map((_, i) => segments.slice(0, i + 1).join("/"))];
    setTreeSizes({});
    setDeepFiles(null);
    for (const folder of chain) if (listingsNow.current[folder] || folder === openPath.current) loadFolder(io, folder);
  }

  // ---- delete: the selected files of the open folder and the ticked folders, in one go ----

  async function deleteSelected() {
    if (!ioId) return;
    const io = ioId;
    const { fileKeys, topFolders, label, touchesPrimary } = selectionToActOn();
    const fileCount = fileKeys.length;
    const folderCount = topFolders.length;
    if (fileCount + folderCount === 0) return;
    if (touchesPrimary && !(await confirmPrimaryData(`Deleting ${label}.`))) return;
    const { ok } = await showConfirm(
      `Delete ${label}?`,
      (folderCount > 0 ? "Folders are deleted with every file in them and every folder below them. " : "") +
        `${label} ${fileCount + folderCount === 1 ? "is" : "are"} deleted from the storage. This cannot be undone.`,
      { confirmLabel: "Delete", danger: true },
    );
    if (!ok) return;
    viewerDirty.current = false;
    const failed = await runWithProgress(`Delete ${label}`, async (ctl: ProgressController) => {
      const failures: string[] = [];
      for (const folder of topFolders) {
        ctl.set({ label: showPath(folder), total: null, done: 0 });
        failures.push(...(await deleteFolderWithProgress(ctl, io, folder)));
      }
      if (fileKeys.length > 0) {
        ctl.set({ label: `${fileKeys.length} file${fileKeys.length === 1 ? "" : "s"}`, total: null });
        const result = await deleteFiles(io, fileKeys);
        failures.push(...result.errors);
      }
      return failures;
    });
    if (failed) {
      if (failed.length > 0) showError("Could not delete everything", `${failed.length} item${failed.length === 1 ? "" : "s"} could not be deleted.`, failed);
      else setMessage(`Deleted ${label}.`);
    }
    afterItemsLeft(io, topFolders, fileKeys);
  }

  const fileInput = useRef<HTMLInputElement>(null);
  const folderInput = useRef<HTMLInputElement>(null);

  async function onUploadPicked(list: FileList | null, useRelativePaths: boolean) {
    if (!list || list.length === 0 || !ioId) return;
    const entries: UploadEntry[] = [...list].map((f) => ({
      file: f,
      relativePath: useRelativePaths && f.webkitRelativePath ? f.webkitRelativePath : f.name,
    }));
    await uploadWithDialog(ioId, path, entries);
  }

  // Transfers are minimizable: the bytes go between the browser and the server while the database
  // carries on, so a big one can be put in the top bar and the storage browsed meanwhile. Whatever
  // runs after the await may therefore find another folder, or another provider, on screen.
  async function uploadWithDialog(io: string, target: string, entries: UploadEntry[]) {
    const failed = await runWithProgress(`Upload to ${showPath(target) || "storage root"}`, (ctl) => uploadEntries(ctl, io, target, entries), {
      minimizable: true,
    });
    if (failed) {
      if (failed.length > 0) {
        showError("Upload incomplete", `${entries.length - failed.length} of ${entries.length} files were uploaded.`, failed);
      } else {
        setMessage(`Uploaded ${entries.length} file${entries.length === 1 ? "" : "s"}.`);
      }
    }
    reloadList(io, target); // also after a cancel: some files may have landed
  }

  // drag and drop from the OS: any mix of files and folders, dropped anywhere in the section
  const [dropActive, setDropActive] = useState(false);
  const dragDepth = useRef(0);

  function dragHasFiles(e: DragEvent) {
    return ioId !== null && e.dataTransfer.types.includes("Files");
  }

  function onDragEnter(e: DragEvent) {
    if (!dragHasFiles(e)) return;
    e.preventDefault();
    dragDepth.current += 1;
    setDropActive(true);
  }

  function onDragOver(e: DragEvent) {
    if (!dragHasFiles(e)) return;
    e.preventDefault();
    e.dataTransfer.dropEffect = "copy";
  }

  function onDragLeave(e: DragEvent) {
    if (!dragHasFiles(e)) return;
    dragDepth.current = Math.max(0, dragDepth.current - 1);
    if (dragDepth.current === 0) setDropActive(false);
  }

  // drag a file row OUT to the desktop: Chromium's DownloadURL type makes the browser
  // download the file (cookie-authed) to wherever it is dropped; other browsers ignore it
  function onFileDragStart(e: DragEvent, file: FileInfo) {
    if (!ioId) return;
    const url = location.origin + downloadUrl(db.id, ioId, file.key);
    e.dataTransfer.setData("DownloadURL", `application/octet-stream:${fileName(file.key)}:${url}`);
    e.dataTransfer.effectAllowed = "copy";
  }

  // drag a FOLDER out to the desktop: it arrives as a zip (a drag-out can only carry one
  // file); the endpoint checks all files for locks before streaming a single byte
  function onFolderDragStart(e: DragEvent, folderPath: string) {
    if (!ioId) return;
    const name = (folderPath === "" ? "storage-root" : folderPath.split("/").pop()) + ".zip";
    const url = location.origin + zipFolderUrl(ioId, folderPath);
    e.dataTransfer.setData("DownloadURL", `application/zip:${name}:${url}`);
    e.dataTransfer.effectAllowed = "copy";
  }

  // downloads the selected files as one zip: lock check first (stops with the locked list),
  // then the stream goes to a picked file (Chromium) or through memory to a normal download
  async function onDownloadSelectionZip() {
    if (!ioId || selected.size === 0) return;
    const io = ioId;
    const target = path;
    const keys = shownFiles.filter((f) => selected.has(f.key)).map((f) => f.key);
    const zipName = (target === "" ? "storage-root" : target.split("/").pop()) + "-files.zip";
    let sink: ZipSink;
    let finish: (() => void) | null = null;
    if (window.showSaveFilePicker) {
      let writable: FileSystemWritableFileStream;
      try {
        const handle = await window.showSaveFilePicker({
          suggestedName: zipName,
          types: [{ description: "Zip archive", accept: { "application/zip": [".zip"] } }],
        });
        writable = await handle.createWritable();
      } catch {
        return; // picker dismissed
      }
      sink = { write: (chunk) => writable.write(chunk as Uint8Array<ArrayBuffer>), close: () => writable.close(), abort: () => writable.abort() };
    } else {
      const chunks: Uint8Array[] = [];
      sink = {
        write: async (chunk) => {
          chunks.push(chunk);
        },
        close: async () => {},
        abort: async () => {
          chunks.length = 0;
        },
      };
      finish = () => {
        const link = document.createElement("a");
        link.href = URL.createObjectURL(new Blob(chunks as BlobPart[], { type: "application/zip" }));
        link.download = zipName;
        link.click();
        setTimeout(() => URL.revokeObjectURL(link.href), 10_000);
      };
    }
    const result = await runWithProgress(`Zip ${keys.length} file${keys.length === 1 ? "" : "s"}`, (ctl) => downloadZipToSink(ctl, io, keys, target, sink), {
      minimizable: true,
    });
    if (!result) return; // cancelled or failed (the dialog showed it); the sink was aborted
    if ("locked" in result) {
      showError("Files are in use", "The zip was not created because some files are locked.", result.locked);
    } else {
      finish?.();
      setMessage(`Zip created (${formatBytes(result.bytes)}).`);
    }
  }

  async function onDrop(e: DragEvent) {
    dragDepth.current = 0;
    setDropActive(false);
    if (!dragHasFiles(e) || !ioId) return;
    e.preventDefault();
    const items = itemsFromDrop(e.dataTransfer); // must run synchronously in the drop handler
    if (items.length === 0) return;
    const io = ioId;
    const target = path;
    const entries = await runWithProgress("Reading dropped items", (ctl) => resolveDroppedItems(ctl, items));
    if (!entries) return; // cancelled or failed
    if (entries.length === 0) {
      setMessage("The dropped items contained no files.");
      return;
    }
    const totalBytes = entries.reduce((sum, entry) => sum + entry.file.size, 0);
    const { ok } = await showConfirm(
      "Upload dropped items",
      `Upload ${entries.length} file${entries.length === 1 ? "" : "s"} (${formatBytes(totalBytes)}) to ${showPath(target) || "the storage root"}? Existing files with the same names are overwritten.`,
      { confirmLabel: "Upload" },
    );
    if (!ok) return;
    await uploadWithDialog(io, target, entries);
  }

  /**
   * Blob storage only: which blobs below this folder are leased, and breaking the leases nobody is
   * going to let go of. This version leases one blob, the storage's lock, which ends within 15 seconds
   * of its process stopping; a lease on any other blob was left by an older version. This server's own
   * lock is never offered.
   */
  async function onLeases() {
    if (!ioId) return;
    const io = ioId;
    const where = showPath(path) || "this storage";
    if (path === "") {
      const look = await showConfirm(
        "Look through the whole storage?",
        "Finding the leases at the root lists every blob in this storage: the database's own files and every stored file. " +
          "On a large storage that is many requests and can take a while - to look in one part only, open its folder first. " +
          "Nothing is broken yet: the leases found are shown first, and you choose whether to break them.",
        { confirmLabel: "Look for leases" },
      );
      if (!look.ok) return;
    }
    let leases: LeasedBlob[];
    setFindingLeases(true);
    try {
      leases = (await fetchLeases(io, path)).leases;
    } catch (e) {
      showError("Could not list the leases", e instanceof Error ? e.message : String(e));
      return;
    } finally {
      setFindingLeases(false);
    }
    const others = leases.filter((l) => !l.heldHere);
    const own = leases.length - others.length;
    const ownLine = "This server holds the lock on this storage, and lets go of it when its databases close.";
    if (others.length === 0) {
      showInfo("No leases to break", own === 0 ? `Nothing in ${where} is leased.` : ownLine);
      return;
    }
    const forever = others.filter((l) => l.infinite).length;
    const { ok } = await showConfirm(
      `Break ${others.length} lease${others.length === 1 ? "" : "s"}?`,
      `${others.length === 1 ? "One blob" : others.length + " blobs"} in ${where} ${others.length === 1 ? "is" : "are"} leased by another process. ` +
        (forever === others.length
          ? `${others.length === 1 ? "Its lease never ends" : "None of these leases ends"} by itself: left by an older version of Relatude.DB, or taken by another tool. `
          : forever > 0
            ? `${forever} of them never end by themselves: left by an older version of Relatude.DB, or taken by another tool. `
            : "") +
        "The lock this version takes ends within 15 seconds of its process stopping, so one that is still held belongs to an instance that is running - " +
        "breaking it lets two processes write the same files. Break them only when no other instance uses this storage." +
        (own > 0 ? " " + ownLine : ""),
      {
        confirmLabel: "Break leases",
        danger: true,
        details: others.map((l) => showPath(l.key) + (l.infinite ? " · never ends" : l.state === "breaking" ? " · breaking" : "")),
      },
    );
    if (!ok) return;
    try {
      const result = await breakLeases(io, others.map((l) => l.key));
      const done = `${result.broken} lease${result.broken === 1 ? "" : "s"} broken.`;
      if (result.errors.length > 0) showError("Not every lease could be broken", done, result.errors);
      else setMessage(done);
    } catch (e) {
      showError("Could not break the leases", e instanceof Error ? e.message : String(e));
    }
  }

  async function onDeleteFolder() {
    if (!ioId || path === "") return;
    if (primaryData && !(await confirmPrimaryData(`Deleting ${showPath(path)} and everything below it.`))) return;
    const { ok } = await showConfirm(
      `Delete ${showPath(path)}?`,
      "The folder is deleted with every file in it and every folder below it. This cannot be undone.",
      { confirmLabel: "Delete", danger: true },
    );
    if (!ok) return;
    viewerDirty.current = false;
    const io = ioId;
    const folder = path;
    const parent = parentOf(folder);
    const failed = await runWithProgress(`Delete ${showPath(folder)}`, (ctl) => deleteFolderWithProgress(ctl, io, folder));
    if (failed) {
      if (failed.length > 0) {
        showError("Could not delete the folder", `${failed.length} file${failed.length === 1 ? "" : "s"} could not be deleted, so the folder was kept.`, failed);
      } else {
        setMessage(`Deleted ${showPath(folder)}.`);
      }
    }
    setSelectedFolders((prev) => new Set([...prev].filter((f) => f !== folder && !f.startsWith(folder + "/"))));
    setDeepFiles(null); // the folder that went may have been part of one
    openFolder(parent); // also after cancel or failures: shows what is left
  }

  /**
   * Makes the selected file the database: the server copies it onto the next database file key and
   * restarts the database on the copy. The file itself is only read, and so the database file in
   * use now is only left behind, one key back - which is what makes both this and going back in
   * time on the Storage page reversible, by adopting that file in turn.
   *
   * The server refuses anything that is not a readable database file, so this cannot leave the
   * database unable to open; what it can do is put a different database in front of an application
   * that was using this one, hence the confirmation.
   */
  async function onMakeDatabaseFile(file: FileInfo) {
    if (!ioId) return;
    const name = fileName(file.key);
    const choice = await showConfirm(
      `Make ${name} the database file?`,
      `It is copied onto the next database file key of ${db.name} and the database is restarted on the copy.`
        + ` ${name} itself is left where it is, and so is the database file in use now - it stays beside the new one,`
        + " so this can be undone by making that one the database file again.",
      { confirmLabel: "Make it the database", danger: true },
    );
    if (!choice.ok) return;
    const result = await runWithProgress(`Make ${name} the database file of ${db.name}`, (ctl) => adoptDbFile(ctl, db.id, ioId, file.key));
    if (!result) return;
    setMessage(`${name} is now the database, as ${result.newKey}.`);
    await showInfo(
      "The database file was replaced",
      `${db.name} now runs on ${result.newKey} (${formatBytes(result.size)}), a copy of ${name}.`
        + (result.firstChangeUtc ? ` Its first transaction is ${formatDateTime(result.firstChangeUtc)}.` : " It holds no transactions yet."),
    );
    reloadList(ioId, path); // the copy is a new file in the data folder
  }

  async function onDownloadFolder() {
    if (!ioId) return;
    const directory = await pickDirectory();
    if (directory === "unsupported") {
      setMessage("Folder download requires a Chromium based browser (File System Access API).");
      return;
    }
    if (!directory) return;
    const io = ioId;
    const failed = await runWithProgress(`Download ${showPath(path) || "storage root"}`, (ctl) => downloadFolderToDirectory(ctl, db.id, io, path, directory), {
      minimizable: true,
    });
    if (failed) {
      if (failed.length > 0) {
        showError("Download incomplete", `${failed.length} file${failed.length === 1 ? "" : "s"} could not be downloaded.`, failed);
      } else {
        setMessage("Folder downloaded.");
      }
    }
  }

  // a sortable column heading
  function sortHeader(column: SortColumn, label: string, numeric = false) {
    const active = sort.column === column;
    return (
      <button className={"file-sort" + (numeric ? " num" : "") + (active ? " active" : "")} onClick={() => toggleSort(column)} title={`Sort by ${label.toLowerCase()}`}>
        {label}
        {active && (sort.ascending ? <IconArrowUp size={11} stroke={2.2} /> : <IconArrowDown size={11} stroke={2.2} />)}
      </button>
    );
  }

  const deletable = files.filter((f) => selected.has(f.key)).length + [...selectedFolders].filter((f) => f !== "").length;
  // every storage, this one included: a move or a copy can go to another folder of the same storage
  const moveTargets = ios;
  // the viewer may take everything but the tree, the bars and a readable list: a stored width from
  // a wider window is cut down to that here, and the drag never grows it past it
  const listMinWidth = 340; // room for the compact columns (name, size, actions) without clipping
  const maxViewerWidth = () => Math.max(320, (bodyRef.current?.clientWidth ?? Infinity) - treeWidth - 2 * barSize - listMinWidth);
  const columns =
    `${treeWidth}px ${barSize}px minmax(0, 1fr)` +
    (viewFile ? ` ${barSize}px min(${viewerWidth}px, calc(100% - ${treeWidth + 2 * barSize + listMinWidth}px))` : "");

  return (
    <div className="files" onDragEnter={onDragEnter} onDragOver={onDragOver} onDragLeave={onDragLeave} onDrop={onDrop}>
      {dropActive && (
        <div className="drop-overlay">
          <IconFolderUp size={20} stroke={1.8} />
          <span>Drop to upload to {showPath(path) || "the storage root"}</span>
        </div>
      )}
      <div className="files-toolbar">
        <select
          className="select"
          value={ioId ?? ""}
          onChange={async (e) => {
            const next = e.target.value;
            if (!(await confirmDiscard())) return;
            restoring.current = null;
            setIoId(next);
          }}
          disabled={ios.length === 0}
        >
          {ios.length === 0 && <option value="">No IO providers</option>}
          {ios.map((candidate) => (
            <option key={candidate.id} value={candidate.id}>
              {candidate.kind === "folder" ? candidate.name : `${candidate.name} (${candidate.type})`}
            </option>
          ))}
        </select>
        <button className="icon-button" title="Refresh" onClick={() => ioId && reloadList(ioId, path)}>
          <IconRefresh size={16} stroke={1.8} />
        </button>
        {/* the colours are what each button does rather than what it is: green puts something into
            the storage, blue takes a copy out of it, amber renames and red deletes (see svg.tone-*).
            The refresh above and the view switch below carry none - they change what is shown, not
            what is there */}
        <button className="icon-button" title="Upload files to this folder" onClick={() => fileInput.current?.click()} disabled={!ioId}>
          <IconUpload size={16} stroke={1.8} className="tone-ok" />
        </button>
        <button className="icon-button" title="Upload a folder into this folder" onClick={() => folderInput.current?.click()} disabled={!ioId}>
          <IconFolderUp size={16} stroke={1.8} className="tone-ok" />
        </button>
        <button className="icon-button" title="Download this folder and everything in it to disk" onClick={onDownloadFolder} disabled={!ioId}>
          <IconFolderDown size={16} stroke={1.8} className="tone-accent" />
        </button>
        <button className="icon-button" title="Create a folder in this folder" onClick={onCreateFolder} disabled={!ioId}>
          <IconFolderPlus size={16} stroke={1.8} className="tone-ok" />
        </button>
        <button
          className="icon-button"
          title={
            !io?.canRenameFolder ? `${io?.type ?? "This"} storage cannot rename folders` : path === "" ? "The storage root cannot be renamed" : "Rename this folder"
          }
          onClick={onRenameFolder}
          disabled={!ioId || path === "" || !io?.canRenameFolder}
        >
          <IconPencil size={16} stroke={1.8} className="tone-data" />
        </button>
        <button
          className="icon-button danger"
          title={path === "" ? "The storage root cannot be deleted" : "Delete this folder and everything in it"}
          onClick={onDeleteFolder}
          disabled={!ioId || path === ""}
        >
          <IconFolderX size={16} stroke={1.8} className="tone-danger" />
        </button>
        {io?.type === "AzureBlobStorage" && (
          <button
            className="icon-button"
            title={findingLeases ? "Looking for leases…" : "Leases: which blobs below this folder another process holds a lease on, and breaking the leases nobody is going to let go of"}
            onClick={onLeases}
            disabled={findingLeases}
          >
            <IconLockOpen size={16} stroke={1.8} className="tone-data" />
          </button>
        )}
        <input
          ref={fileInput}
          type="file"
          multiple
          hidden
          onChange={(e) => {
            onUploadPicked(e.target.files, false);
            e.target.value = "";
          }}
        />
        <input
          ref={folderInput}
          type="file"
          hidden
          {...({ webkitdirectory: "" } as object)}
          onChange={(e) => {
            onUploadPicked(e.target.files, true);
            e.target.value = "";
          }}
        />
        <label
          className="files-filter"
          title="Only the files of the open folder whose name matches: * stands for anything, ? for one character, and a text without either matches every name that contains it"
        >
          <IconSearch size={14} stroke={1.8} />
          <input className="text-input" type="search" placeholder="Filter, e.g. *.log" value={filter} onChange={(e) => setFilter(e.target.value)} disabled={!ioId} />
        </label>
        <label className="files-friendly" title="Show what the guids in file and folder names stand for - index files are named after the property they index">
          <input type="checkbox" checked={friendly} onChange={toggleFriendly} />
          Friendly names
        </label>
        <label
          className="files-friendly"
          title="List the files of every folder below this one as well. The folders are walked one by one, so a big tree can be watched and given up on"
        >
          <input type="checkbox" checked={recursive} onChange={toggleRecursive} disabled={!ioId} />
          Include subfolders
        </label>
        <label className="files-friendly" title="Show a tick box on every folder in the tree, to select several folders at once - to delete them together, say">
          <input type="checkbox" checked={folderChecks} onChange={toggleFolderChecks} />
          Select folders
        </label>
        <div className="files-view">
          <button
            className={"icon-button" + (view === "list" ? " active" : "")}
            title="Show the files as a list"
            onClick={() => chooseView("list")}
          >
            <IconList size={16} stroke={1.8} />
          </button>
          <button
            className={"icon-button" + (view === "thumbnails" ? " active" : "")}
            title="Show the files as thumbnails: a picture for images and videos, the file type for everything else"
            onClick={() => chooseView("thumbnails")}
          >
            <IconLayoutGrid size={16} stroke={1.8} />
          </button>
        </div>
        <div className="header-spacer" />
        {message && <span className="muted files-message">{message}</span>}
        {selected.size > 0 && (
          <button className="action-button" onClick={onDownloadSelectionZip}>
            <IconFileZip size={14} stroke={1.8} className="tone-accent" /> Download {selected.size} as zip
          </button>
        )}
        {/* Only for one selected file, and only for the two extensions a database file can have: the
            offer would otherwise stand next to every picture and text file in the storage. The
            server checks what the file actually is; this only keeps the button out of the way. */}
        {viewFile && looksLikeDatabaseFile(viewFile.key) && (
          <button className="action-button" onClick={() => onMakeDatabaseFile(viewFile)}>
            <IconDatabaseImport size={14} stroke={1.8} className="tone-data" /> Make it the database
          </button>
        )}
        {/* The same file, taken back to a moment inside it rather than whole: the dialog opens on
            this file, and can read it and draw everything ever written to it before a moment is
            picked. It stands next to the button above because it is the same operation with one
            more question asked - and it is the one to reach for on a backup, where "all of it" is
            rarely the moment anybody wants. */}
        {viewFile && ioId && looksLikeDatabaseFile(viewFile.key) && (
          <button
            className="action-button"
            onClick={() => setTimeTravel({ ioId, key: viewFile.key })}
            title="Copy this file up to a moment inside it and open the database on the copy"
          >
            <IconHistory size={14} stroke={1.8} className="tone-data" /> Go back in time…
          </button>
        )}
        {/* to another folder of this storage or into another one: the dialog asks which */}
        {deletable > 0 && moveTargets.length > 0 && (
          <>
            <button
              className="action-button"
              onClick={() => onMoveSelected("copy")}
              title="Copy the selected files and folders to another folder or another storage, leaving them here as well"
            >
              <IconCopy size={14} stroke={1.8} className="tone-accent" /> Copy {deletable} selected…
            </button>
            <button className="action-button" onClick={() => onMoveSelected("move")} title="Move the selected files and folders to another folder or another storage">
              <IconFileExport size={14} stroke={1.8} className="tone-accent" /> Move {deletable} selected…
            </button>
          </>
        )}
        {deletable > 0 && (
          <button className="action-button danger" onClick={deleteSelected}>
            <IconTrash size={14} stroke={1.8} /> Delete {deletable} selected
          </button>
        )}
      </div>
      {error && <div className="login-error">{error}</div>}
      <div ref={bodyRef} className={"files-body" + (resizing ? " resizing" : "")} style={phone ? undefined : { gridTemplateColumns: columns }}>
        <section className="panel files-tree" style={{ minWidth: 0 }}>
          <FolderNode
            path=""
            name={io?.name ?? "Storage root"}
            hasSubFolders
            isPrimaryData={false}
            depth={0}
            listings={listings}
            expanded={expanded}
            currentPath={path}
            selectedFolders={selectedFolders}
            checks={folderChecks}
            sizes={treeSizes}
            onComputeSize={computeTreeSize}
            onOpen={openFolder}
            onToggle={toggleExpand}
            onToggleSelect={toggleFolderSelected}
            onDragOut={onFolderDragStart}
            show={show}
          />
        </section>
        <div
          className={"pg-bar pg-vbar" + (resizing === "tree" ? " active" : "")}
          onMouseDown={(e) => startResize(e, "tree")}
          title="Drag to resize the folder tree"
          role="separator"
          aria-orientation="vertical"
        />
        <section className="panel files-list">
          {primaryData && (
            <div className="files-notice">
              <IconAlertTriangle size={15} stroke={1.8} />
              <span>
                <b>{folderNote(listing) ?? "The database's own data"}.</b> This is the actual data, not a cache and not a copy: nothing here can be
                generated again. Deleting any of it loses data for good.
              </span>
            </div>
          )}
          {serverFolder && (
            <div className="files-notice project">
              <IconWorld size={15} stroke={1.8} />
              <span>
                <b>{io?.name}</b>
                {io?.localPath ? ` (${io.localPath})` : ""}: {io?.note ?? "a folder on the server, not database storage."}
              </span>
            </div>
          )}
          {view === "thumbnails" && (
            <div className="file-grid-head">
              <input type="checkbox" checked={allSelected} onChange={toggleAll} disabled={shownFiles.length === 0} title="Select every file listed" />
              <span className="muted">Sort by</span>
              {sortHeader("name", "Name")}
              {sortHeader("type", "Type")}
              {sortHeader("size", "Size")}
              {sortHeader("modified", "Modified")}
            </div>
          )}
          <div
            className={view === "thumbnails" ? "file-grid" : "file-table" + (compact ? " compact" : "") + (described ? " described" : "")}
            ref={attachList}
            tabIndex={0}
            onKeyDown={onListKeyDown}
          >
            {view === "list" && (
              <div className="file-row file-head">
                <input type="checkbox" checked={allSelected} onChange={toggleAll} disabled={shownFiles.length === 0} />
                {sortHeader("name", "Name")}
                {!compact && sortHeader("type", "Type")}
                {sortHeader("size", "Size", true)}
                {!compact && sortHeader("modified", "Modified")}
                <span />
              </div>
            )}
            <div {...windowPad} className="file-window-pad" style={{ height: listWindow.above }} />
            {view === "list" &&
              builtFiles.map((f) => (
                <div
                  key={f.key}
                  data-file-row=""
                  className={"file-row" + (selected.has(f.key) ? " selected" : "") + (viewFile?.key === f.key ? " viewing" : "")}
                  draggable={!!ioId}
                  onDragStart={(e) => onFileDragStart(e, f)}
                  onClick={(e) => onRowClick(e, f)}
                >
                  <input type="checkbox" checked={selected.has(f.key)} onChange={() => toggleOne(f.key)} onClick={(e) => e.stopPropagation()} />
                  <span className="file-name" title={about(f)}>
                    <IconFile size={14} stroke={1.6} />
                    {show(rowName(f.key))}
                    {(f.readers > 0 || f.writers > 0) && (
                      <span className="badge" title={`${f.readers} readers, ${f.writers} writers`}>
                        in use
                      </span>
                    )}
                  </span>
                  {!compact && (
                    <span className="file-type" title={[typeOf(f), purposeOf(f)].filter(Boolean).join("\n")}>
                      <span>{typeOf(f)}</span>
                      {purposeOf(f) && <span className="file-purpose">{purposeOf(f)}</span>}
                    </span>
                  )}
                  <span className="num">{formatBytes(f.size)}</span>
                  {!compact && <span className="muted">{formatTime(f.lastModifiedUtc)}</span>}
                  <span className="file-actions" onClick={(e) => e.stopPropagation()}>
                    {io?.canRenameFile && (
                      <button className="icon-button" title="Rename" onClick={() => onRenameFile(f)}>
                        <IconPencil size={15} stroke={1.8} />
                      </button>
                    )}
                    <a className="icon-button" href={ioId ? downloadUrl(db.id, ioId, f.key) : "#"} title="Download" download>
                      <IconDownload size={15} stroke={1.8} />
                    </a>
                  </span>
                </div>
              ))}
            {view === "thumbnails" &&
              ioId &&
              builtFiles.map((f) => (
                <FileTile
                  key={f.key}
                  ioId={ioId}
                  file={f}
                  name={show(rowName(f.key))}
                  about={about(f)}
                  scroller={listRef}
                  selected={selected.has(f.key)}
                  viewing={viewFile?.key === f.key}
                  onClick={(e) => onRowClick(e, f)}
                  onToggle={() => toggleOne(f.key)}
                  onDragStart={(e) => onFileDragStart(e, f)}
                />
              ))}
            <div {...windowPad} className="file-window-pad" style={{ height: listWindow.below }} />
            {listing && files.length === 0 && <div className="muted files-empty">No files in this folder{deep ? " or below it" : ""}.</div>}
            {listing && files.length > 0 && shownFiles.length === 0 && <div className="muted files-empty">No file name matches the filter.</div>}
          </div>
          <div className="files-footer muted">
            {matcher ? `${shownFiles.length} of ${files.length}` : files.length} files · {formatBytes(listedSize)}
            {deep ? " · including subfolders" : ""}
            {selected.size > 0 ? ` · ${selected.size} selected` : ""}
            {selectedFolders.size > 0 ? ` · ${selectedFolders.size} folder${selectedFolders.size === 1 ? "" : "s"} ticked` : ""}
            {!compact && files.length > 0 && (
              <span className="files-hint">
                <IconEye size={12} stroke={1.8} /> Click one file to view it; ctrl or shift for more
              </span>
            )}
          </div>
        </section>
        {viewFile && ioId && (
          <>
            <div
              className={"pg-bar pg-vbar" + (resizing === "viewer" ? " active" : "")}
              onMouseDown={(e) => startResize(e, "viewer")}
              title="Drag to resize the viewer"
              role="separator"
              aria-orientation="vertical"
            />
            <section className="panel files-viewer">
              <FileViewer
                key={ioId + "|" + viewFile.key}
                storeId={db.id}
                ioId={ioId}
                file={viewFile}
                name={show(fileName(viewFile.key))}
                onSaved={() => reloadList(ioId, path)}
                onDirtyChange={onViewerDirty}
                onClose={() => changeSelection(new Set())}
              />
            </section>
          </>
        )}
      </div>
      {moving && io && (
        <MoveFilesDialog
          mode={moving.mode}
          source={io}
          targets={moveTargets}
          what={moving.what.label}
          fromPath={path}
          allInOpenFolder={moving.what.fileKeys.every((key) => parentOf(key) === path) && moving.what.topFolders.every((folder) => parentOf(folder) === path)}
          touchesPrimary={moving.what.touchesPrimary}
          show={showPath}
          onCancel={() => setMoving(null)}
          onMove={(choice) => void onMoveChosen(moving.what, choice)}
        />
      )}
      {timeTravel && (
        <TimeTravelDialog
          db={db}
          initialFile={timeTravel}
          onCancel={() => setTimeTravel(null)}
          onDone={(result) => {
            setTimeTravel(null);
            setMessage(`${db.name} went back in time. New database file: ${result.newKey}.`);
            if (ioId) reloadList(ioId, path); // the copy is a new file in the data folder
          }}
        />
      )}
    </div>
  );
}

const barSize = 14; // the same divider as the dashboard's panel grid (see PanelGrid)
// Where the view was left, per database (storage ids belong to one database): the storage and the
// open folder.
interface FilesLocation {
  ioId: string;
  path: string;
}
const locationKey = (dbId: string) => "filesLocation:" + dbId;
function readLocation(dbId: string): FilesLocation | null {
  try {
    const value = JSON.parse(localStorage.getItem(locationKey(dbId)) ?? "null") as Partial<FilesLocation> | null;
    if (value && typeof value.ioId === "string" && typeof value.path === "string") return { ioId: value.ioId, path: value.path };
  } catch {
    // unreadable or blocked: the default storage
  }
  return null;
}
function writeLocation(dbId: string, location: FilesLocation) {
  try {
    localStorage.setItem(locationKey(dbId), JSON.stringify(location));
  } catch {
    // blocked: the view opens on the default storage next time
  }
}

const treeWidthKey = "filesTreeWidth";
const viewerWidthKey = "filesViewerWidth";
const sortKey = "filesSort";
const viewModeKey = "filesViewMode";

function readSort(): SortState {
  try {
    const stored = JSON.parse(localStorage.getItem(sortKey) ?? "") as Partial<SortState>;
    if (stored && ["name", "type", "size", "modified"].includes(stored.column as string)) return { column: stored.column as SortColumn, ascending: stored.ascending !== false };
  } catch {
    // no or unreadable preference
  }
  return { column: "name", ascending: true };
}

const nameCollator = new Intl.Collator(undefined, { numeric: true, sensitivity: "base" });

/**
 * The test a filter stands for. `*` is any run of characters and `?` one character, the way a shell
 * matches file names; a filter with neither is a text the name has to contain, so "log" finds
 * server.log without anyone typing the stars. Case does not count. Nothing typed is no filter.
 */
function nameMatcher(filter: string): ((name: string) => boolean) | null {
  const text = filter.trim();
  if (text === "") return null;
  if (!/[*?]/.test(text)) {
    const needle = text.toLowerCase();
    return (name) => name.toLowerCase().includes(needle);
  }
  const pattern = text
    .split(/(\*+|\?)/)
    .map((part) => (part.startsWith("*") ? ".*" : part === "?" ? "." : part.replace(/[.*+?^${}()|[\]\\]/g, "\\$&")))
    .join("");
  const re = new RegExp("^" + pattern + "$", "i");
  return (name) => re.test(name);
}

function sortFiles(files: FileInfo[], sort: SortState, typeOf: (f: FileInfo) => string, nameOf: (key: string) => string): FileInfo[] {
  const direction = sort.ascending ? 1 : -1;
  // by the name as the list shows it, so a listing that reaches into the subfolders sorts by path
  // and the files of one folder stay together
  const byName = (a: FileInfo, b: FileInfo) => nameCollator.compare(nameOf(a.key), nameOf(b.key));
  return [...files].sort((a, b) => {
    let result = 0;
    switch (sort.column) {
      case "type":
        result = nameCollator.compare(typeOf(a), typeOf(b));
        break;
      case "size":
        result = a.size - b.size;
        break;
      case "modified":
        result = Date.parse(a.lastModifiedUtc) - Date.parse(b.lastModifiedUtc);
        break;
    }
    if (result === 0) result = byName(a, b); // the name settles ties, so the order is stable to the eye
    return result * direction;
  });
}

function fileName(key: string): string {
  const i = key.lastIndexOf("/");
  return i < 0 ? key : key.slice(i + 1);
}

/** The two extensions a database file arrives under: the log files themselves and their backups. */
function looksLikeDatabaseFile(key: string): boolean {
  const name = fileName(key).toLowerCase();
  return name.endsWith(".bin") || name.endsWith(".bkup");
}

// the key as it reads below the open folder; the key itself for anything not under it
function relativeKey(key: string, basePath: string): string {
  if (basePath === "") return key;
  return key.startsWith(basePath + "/") ? key.slice(basePath.length + 1) : key;
}

function parentOf(folderPath: string): string {
  const i = folderPath.lastIndexOf("/");
  return i < 0 ? "" : folderPath.slice(0, i);
}

interface FolderNodeProps {
  path: string;
  name: string;
  hasSubFolders: boolean;
  isPrimaryData: boolean;
  note?: string | null; // from the stub in the parent's listing, until this folder's own is loaded
  depth: number;
  listings: Record<string, FolderListing>;
  expanded: Set<string>;
  currentPath: string;
  selectedFolders: Set<string>;
  checks: boolean; // whether the rows carry their tick boxes
  sizes: Record<string, FolderSize | "pending">;
  onComputeSize: (path: string) => void;
  onOpen: (path: string) => void;
  onToggle: (path: string) => void;
  onToggleSelect: (path: string) => void;
  onDragOut: (e: DragEvent, path: string) => void;
  show: (name: string) => string; // the folder name as the user has asked to see it
}

/**
 * The database's own data folders head the list, the rest stay in the order the server sent them
 * (by name). They are what someone opening this tree is usually after, and what they most need to
 * have seen before deleting anything - "data" and "files" sorting into the middle of the copies and
 * the rebuildable folders is exactly where a marking does the least good. The sort is stable, so
 * nothing else moves, and below the top level it does nothing: everything under a data folder is
 * data itself.
 */
function dataFoldersFirst(folders: FolderListing[]): FolderListing[] {
  if (!folders.some((f) => f.isPrimaryData === true)) return folders;
  return [...folders].sort((a, b) => Number(b.isPrimaryData === true) - Number(a.isPrimaryData === true));
}

function FolderNode(p: FolderNodeProps) {
  const isExpanded = p.expanded.has(p.path);
  const listing = p.listings[p.path];
  const children = dataFoldersFirst(listing?.subFolders ?? []);
  const size = p.sizes[p.path];
  const note = folderNote(listing) ?? p.note;
  const name = p.show(p.name);
  const ticked = p.selectedFolders.has(p.path);
  return (
    <>
      <div
        className={"tree-row" + (p.currentPath === p.path ? " active" : "") + (ticked ? " ticked" : "")}
        style={{ paddingLeft: 4 + p.depth * 14 }}
        draggable
        onDragStart={(e) => p.onDragOut(e, p.path)}
      >
        <button
          className="tree-chevron"
          onClick={() => p.onToggle(p.path)}
          style={{ visibility: p.hasSubFolders ? "visible" : "hidden" }}
        >
          {isExpanded ? <IconChevronDown size={13} stroke={2} /> : <IconChevronRight size={13} stroke={2} />}
        </button>
        {p.checks && p.path !== "" && (
          <input
            type="checkbox"
            className="tree-check"
            checked={ticked}
            onChange={() => p.onToggleSelect(p.path)}
            onClick={(e) => e.stopPropagation()}
            title="Select this folder, e.g. to delete several at once"
          />
        )}
        <button
          className="tree-label"
          onClick={() => p.onOpen(p.path)}
          title={p.isPrimaryData ? `${p.name} — ${note ?? "the database's own data"}. ${primaryDataTip}` : note ? `${p.name} — ${note}` : p.name}
        >
          {/* the database's own data is a solid folder in a colour of its own, among outlines: a shape
              as well as a colour, so a colour-blind reader and a greyscale screenshot have it too */}
          {p.isPrimaryData ? (
            p.currentPath === p.path ? (
              <IconFolderOpenFilled size={15} className="folder-data" />
            ) : (
              <IconFolderFilled size={15} className="folder-data" />
            )
          ) : p.currentPath === p.path ? (
            <IconFolderOpen size={15} stroke={1.7} />
          ) : (
            <IconFolder size={15} stroke={1.7} />
          )}
          <span>{name}</span>
        </button>
        {size === undefined || size === "pending" ? (
          <button
            className="tree-size"
            onClick={() => p.onComputeSize(p.path)}
            title={size === "pending" ? "Adding up the size of this folder and everything in it…" : "Compute the size of this folder and everything in it"}
            disabled={size === "pending"}
          >
            {size === "pending" ? <IconLoader2 size={12} stroke={2} className="spinning" /> : <IconSum size={12} stroke={1.8} />}
          </button>
        ) : (
          <button
            className="tree-size computed"
            onClick={() => p.onComputeSize(p.path)}
            data-tip={size.size < 0 ? "Failed, click to retry" : `${size.fileCount} ${size.fileCount === 1 ? "file" : "files"} · ${size.folderCount} ${size.folderCount === 1 ? "folder" : "folders"}`}
          >
            {size.size < 0 ? "?" : formatBytes(size.size)}
          </button>
        )}
      </div>
      {isExpanded &&
        children.map((sub) => (
          <FolderNode
            key={sub.name}
            path={p.path === "" ? sub.name : `${p.path}/${sub.name}`}
            name={sub.name}
            hasSubFolders={sub.hasSubFolders}
            isPrimaryData={sub.isPrimaryData === true}
            note={folderNote(sub)}
            depth={p.depth + 1}
            listings={p.listings}
            expanded={p.expanded}
            currentPath={p.currentPath}
            selectedFolders={p.selectedFolders}
            checks={p.checks}
            sizes={p.sizes}
            onComputeSize={p.onComputeSize}
            onOpen={p.onOpen}
            onToggle={p.onToggle}
            onToggleSelect={p.onToggleSelect}
            onDragOut={p.onDragOut}
            show={p.show}
          />
        ))}
    </>
  );
}

const friendlyNamesKey = "filesFriendlyNames";
const folderChecksKey = "filesFolderChecks";

/** One line on how a move went: what went where, how much, and how long it took. */
function moveSummary(result: MoveResult, verb: "Moved" | "Copied", where: string): string {
  const parts = [`${verb} ${result.filesMoved} of ${result.filesTotal} file${result.filesTotal === 1 ? "" : "s"} (${formatBytes(result.bytesMoved)}) to ${where}`];
  if (result.elapsedMs >= 1000) parts.push(`in ${formatTook(result.elapsedMs)}`);
  let line = parts.join(" ") + ".";
  if (result.filesSkipped > 0) line += ` ${result.filesSkipped} ${result.filesSkipped === 1 ? "was" : "were"} already there and stayed where ${result.filesSkipped === 1 ? "it was" : "they were"}.`;
  if (result.filesFailed > 0) line += ` ${result.filesFailed} could not be ${verb.toLowerCase()} and ${result.filesFailed === 1 ? "is" : "are"} still here.`;
  if (result.foldersRemoved > 0) line += ` ${result.foldersRemoved} emptied folder${result.foldersRemoved === 1 ? " was" : "s were"} removed.`;
  return line;
}

// "8.4 s", "3 min 12 s", "1 h 5 min"
function formatTook(ms: number): string {
  const seconds = ms / 1000;
  if (seconds < 60) return `${seconds < 10 ? seconds.toFixed(1) : Math.floor(seconds)} s`;
  const minutes = Math.floor(seconds / 60);
  if (minutes < 60) return `${minutes} min ${Math.floor(seconds % 60)} s`;
  return `${Math.floor(minutes / 60)} h ${minutes % 60} min`;
}

/**
 * The extra dialog in front of moving anything out of the database's own data folders. Nothing is
 * lost - the files arrive whole in the other storage - but the database looks for them here, so to
 * the database they are gone until they are moved back: the same ticked acknowledgement as a delete.
 */
async function confirmPrimaryMove(what: string, where: string): Promise<boolean> {
  const { ok } = await showConfirm(
    "This is the actual data",
    `Moving ${what} to ${where} takes it out of the database's own storage. Everything moved arrives whole, but the database looks for it here,`
      + " and until it is moved back the database will miss it: content goes missing, or the database fails to open at all.",
    {
      confirmLabel: "Continue",
      danger: true,
      option: { label: "I understand the database will miss these files", required: true },
    },
  );
  return ok;
}

const primaryDataTip = "Nothing can generate it again, so deleting anything here loses data for good.";

/**
 * The extra dialog in front of deleting anything inside the database's own data folders - the log
 * files and the file store. Everything else below the storage root is a copy (backups) or rebuilt
 * on demand (state, indexes, converted files, logs); these two are the data itself, so this asks
 * before the normal delete confirmation does, and its acknowledgement has to be ticked: the point
 * is that it cannot be clicked through the way a second confirmation can.
 */
async function confirmPrimaryData(what: string): Promise<boolean> {
  const { ok } = await showConfirm(
    "This is the actual data",
    `${what} These files are the database's own storage - not a cache and not a copy. ${primaryDataTip} The database may end up missing content, or fail to open at all.`,
    {
      confirmLabel: "Continue",
      danger: true,
      option: { label: "I understand this data cannot be recovered", required: true },
    },
  );
  return ok;
}
