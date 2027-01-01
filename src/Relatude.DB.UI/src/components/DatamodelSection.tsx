import { useCallback, useEffect, useMemo, useRef, useState } from "react";
import {
  IconAlertCircle,
  IconAlertTriangle,
  IconArrowsExchange,
  IconBraces,
  IconBrandCSharp,
  IconCheck,
  IconChevronDown,
  IconCircleCheck,
  IconCube,
  IconDatabaseImport,
  IconDeviceFloppy,
  IconDots,
  IconFolders,
  IconHistory,
  IconInfoCircle,
  IconLayoutGrid,
  IconList,
  IconLock,
  IconMessage,
  IconMessageOff,
  IconRefreshAlert,
  IconRocket,
  IconSearch,
  IconSitemap,
  IconSparkles,
  IconStack2,
  IconTable,
  IconTopologyStar3,
  IconTrash,
  IconX,
} from "@tabler/icons-react";
import { runWithProgress, showConfirm, showError, showInfo } from "../dialogs";
import { subscribeResync } from "../server/channel";
import type { DatabaseInfo } from "../server/serverInfo";
import {
  activateDraft,
  cloneModel,
  deleteHistory,
  diffModels,
  discardDraft,
  exportModel,
  fetchDataOverrides,
  fetchDatamodel,
  fetchTypeCounts,
  fetchSchema,
  loadHistory,
  namespaceBase,
  newGuid,
  moveOverridesToSettings,
  overridesKey,
  type OverridePath,
  saveDraft,
  searchModel,
  sourceColors,
  validateDraft,
  type DatamodelPage,
  type FieldDef,
  type HistoryEntry,
  type Issue,
  type ModelJson,
  type NodeTypeJson,
  type RelationJson,
  type Schema,
  type SourceInfo,
  type SourceJson,
  type Validation,
} from "../server/datamodel";
import { formatTime } from "../format";
import { PropertyIcon, RelationIcon, SourceDot, SourceIcon, kindMeta, relationColor } from "./DatamodelIcons";
import { PropertyEditor, readOnlyNote, RelationEditor, SourceEditor, SourcePickerDialog, TypeEditor, type EditorContext, type Selection } from "./DatamodelEditors";
import { peekSearchTarget, takeDatamodelTarget, takeSearchTarget, useNavigationRequest, type DatamodelTarget } from "../navigate";
import { HistoryView, MatrixView, ModelsView, RelationsView, SourcesView } from "./DatamodelViews";
import { linkDatamodelEditor, notifyChangesMade, openChanges, useOnChangesMade } from "../changes";
import { mayRewrite } from "../projectFile";
import { setOverride } from "../server/overrides";
import { forgetNames, nodeOfId, ownName, useNodeNames, useUserGroups } from "../server/nodeNames";
import { IconAssignDialog } from "./IconAssignDialog";
import { ShareButton } from "./ShareButton";
import { DatamodelDiagram } from "./diagram/DatamodelDiagram";
import { DatamodelGraphView } from "./DatamodelGraphView";
import { modeKey, remember } from "./datamodelGraphModel";
import { Loading } from "./Loading";
import "../datamodel.css";
import { TypeGlyph, modelIcon } from "./TypeIcon";

type ViewId = "models" | "relations" | "diagram" | "graph" | "matrix" | "sources" | "history";

/** The views with a tab of their own. Matrix is not one: it is opened from the ⋯ menu. */
const views: { id: ViewId; label: string; icon: typeof IconList }[] = [
  { id: "models", label: "Models", icon: IconSitemap },
  { id: "relations", label: "Relations", icon: IconArrowsExchange },
  { id: "diagram", label: "Diagram", icon: IconLayoutGrid },
  { id: "graph", label: "Graph", icon: IconTopologyStar3 },
  { id: "sources", label: "Sources", icon: IconStack2 },
  { id: "history", label: "History", icon: IconHistory },
];

const matrixView = { id: "matrix" as ViewId, label: "Matrix", icon: IconTable };

/** One line of a filter menu: what it is called, how much of the model it accounts for, its colour. */
interface FilterItem {
  id: string;
  label: string;
  count: number;
  hint?: string;
  color?: string;
}

/**
 * A filter as a menu of checkboxes. The button carries how much of the whole is shown and lights up
 * while anything is hidden, so a filter left on in another view is never a mystery: a model that
 * looks like it has lost half its types always says so here.
 */
function FilterMenu({
  label,
  icon: Icon,
  title,
  items,
  hidden,
  onToggle,
  onShowAll,
  onHideAll,
  wide,
}: {
  wide?: boolean;
  label: string;
  icon: typeof IconList;
  title: string;
  items: FilterItem[];
  hidden: Set<string>;
  onToggle: (id: string) => void;
  onShowAll: () => void;
  onHideAll: () => void;
}) {
  const [open, setOpen] = useState(false);
  const shown = items.filter((i) => !hidden.has(i.id)).length;
  const filtering = shown !== items.length;
  return (
    <div className="dm-menu-wrap">
      <button className={"dm-filter" + (filtering ? " on" : "")} onClick={() => setOpen(!open)} title={title} aria-expanded={open} aria-haspopup="true">
        <Icon size={14} stroke={1.9} />
        <span>{label}</span>
        <span className="badge">{filtering ? shown + " of " + items.length : items.length}</span>
        <IconChevronDown size={13} stroke={2} />
      </button>
      {open && (
        <>
          <div className="dm-menu-backdrop" onClick={() => setOpen(false)} />
          <div className={"dm-menu dm-filter-menu" + (wide ? " is-wide" : "")}>
            <div className="dm-filter-actions">
              <button className="link-button" onClick={onShowAll} disabled={!filtering}>
                Show all
              </button>
              <button className="link-button" onClick={onHideAll} disabled={shown === 0}>
                Hide all
              </button>
            </div>
            <hr />
            {items.map((i) => {
              const on = !hidden.has(i.id);
              return (
                <label key={i.id} className={"dm-filter-row" + (on ? "" : " off")} title={i.hint}>
                  <input type="checkbox" checked={on} onChange={() => onToggle(i.id)} />
                  {i.color !== undefined && <SourceDot color={i.color} />}
                  <span className="dm-filter-name">{i.label}</span>
                  <span className="badge">{i.count}</span>
                </label>
              );
            })}
            {items.length === 0 && <div className="muted dm-filter-empty">Nothing to filter by.</div>}
          </div>
        </>
      )}
    </div>
  );
}

const sideWidthKey = "dmSideWidth";
const helpKey = "dmShowHelp";
const minSideWidth = 280; // narrower and a field's label and its control collide
const minMainWidth = 320; // wider and the view the editor was opened from stops being readable
const maxSideShare = 0.7;

function readSet(key: string): Set<string> {
  try {
    const raw = localStorage.getItem(key);
    return new Set(raw ? (JSON.parse(raw) as string[]) : []);
  } catch {
    return new Set();
  }
}
function writeSet(key: string, set: Set<string>) {
  try {
    localStorage.setItem(key, JSON.stringify([...set]));
  } catch {
    // not remembered, then
  }
}

/** The values a new object starts with: every default the schema knows that is not null. */
function defaultsOf(fields: FieldDef[]): Record<string, unknown> {
  const out: Record<string, unknown> = {};
  for (const f of fields) if (f.default !== null && f.default !== undefined) out[f.path] = f.default;
  return out;
}

function download(fileName: string, content: string, contentType: string) {
  const url = URL.createObjectURL(new Blob([content], { type: contentType }));
  const a = document.createElement("a");
  a.href = url;
  a.download = fileName;
  document.body.appendChild(a);
  a.click();
  a.remove();
  setTimeout(() => URL.revokeObjectURL(url), 1000);
}

/**
 * The data model of one database, and the editor for changing it.
 *
 * Nothing edited here touches the database directly. The page works on a draft - a copy of the
 * active model, or the draft saved earlier - and only "Activate" writes it back into the model
 * sources it came from (JSON files, C# files, or a compiled project's source folder), after the
 * server has validated it, compiled it, and shown what it is about to write. A model that has to be
 * compiled into the application is written but not active until the application is rebuilt; the
 * page says so until then. Every model that has been active is kept in a history that can be
 * loaded back as a draft.
 *
 * Color is the source a thing came from, shape is what kind of thing it is (see DatamodelIcons).
 * Sources can be switched off in the toolbar; a type of a switched off source that something
 * visible inherits from, relates to or refers to stays visible, grayed out.
 */
/**
 * What the banner above the model says about the draft, if anything. A saved draft normally needs no
 * banner; these situations do:
 * - "awaiting": the draft was written into source code that is compiled into the application, which
 *   still runs the previous model. The server removes the draft once the database opens with the
 *   written model (DatamodelDrafts.RemoveIfActivated), so this shows until the rebuild.
 * - "rebuilt-differently": the database has opened since the write, but not with the draft's model,
 *   or the draft would be gone: the build failed, the written files were changed, or something else
 *   changed the model too.
 * - "same-as-active": the draft says the same as the active model, so there is nothing to activate.
 * - "active-changed": the model the draft was started from is no longer the active one, so activating
 *   replaces changes made since. Not said for a draft waiting for a rebuild: there the active model
 *   changing is the point.
 * Unsaved edits switch the two rebuild notices off: what is shown is then no longer what was written.
 */
type DraftNotice =
  | { kind: "awaiting"; since: string | null; files: string[] }
  | { kind: "rebuilt-differently"; since: string | null; openedAt: string; files: string[] }
  | { kind: "same-as-active" }
  | { kind: "active-changed"; startedFrom: string | null };

function draftNotice(page: DatamodelPage, dirty: boolean): DraftNotice | null {
  const draft = page.draft;
  if (!draft) return null;
  if (draft.awaitingRebuild && !dirty) {
    const since = draft.awaitingRebuildSinceUtc;
    const files = [...draft.filesWritten, ...draft.filesDeleted.map((f) => f + " (deleted)")];
    // the history is newest first, so the first "open" after the write is the latest one
    const opened = since ? page.history.find((h) => h.reason === "open" && Date.parse(h.savedUtc) > Date.parse(since)) : undefined;
    return opened ? { kind: "rebuilt-differently", since, openedAt: opened.savedUtc, files } : { kind: "awaiting", since, files };
  }
  if (!page.active) return null;
  if (!dirty && draft.checksum === page.active.checksum) return { kind: "same-as-active" };
  if (draft.baseChecksum && draft.baseChecksum !== page.active.checksum) {
    const base = page.history.find((h) => h.checksum === draft.baseChecksum);
    return { kind: "active-changed", startedFrom: base?.savedUtc ?? null };
  }
  return null;
}

function NoticeFiles({ files }: { files: string[] }) {
  if (files.length === 0) return null;
  const shown = files.slice(0, 6);
  return (
    <ul className="dm-notice-files">
      {shown.map((f) => (
        <li key={f} className="dm-mono">
          {f}
        </li>
      ))}
      {files.length > shown.length && <li>and {files.length - shown.length} more</li>}
    </ul>
  );
}

export function DatamodelSection({ db }: { db: DatabaseInfo }) {
  const [page, setPage] = useState<DatamodelPage | null>(null);
  const [schema, setSchema] = useState<Schema | null>(null);
  const [model, setModel] = useState<ModelJson | null>(null);
  const [baseline, setBaseline] = useState("");
  const [error, setError] = useState<string | null>(null);
  const [view, setView] = useState<ViewId>(() => {
    const stored = localStorage.getItem("dmView");
    // 3D used to be a view of its own; it is a mode of the Graph view now, and a page left there comes back to it
    if (stored === "graph3d") {
      remember(modeKey, "3d");
      return "graph";
    }
    // the list and the inheritance tree used to be two views; they are the two arrangements of one
    if (stored === "list" || stored === "tree") return "models";
    return stored === matrixView.id || views.some((v) => v.id === stored) ? (stored as ViewId) : "models";
  });
  const [query, setQuery] = useState("");
  const [hitsOpen, setHitsOpen] = useState(false);
  const [hiddenSources, setHiddenSources] = useState<Set<string>>(() => readSet("dmHiddenSources:" + db.id));
  const [hiddenNamespaces, setHiddenNamespaces] = useState<Set<string>>(() => readSet("dmHiddenNamespaces:" + db.id));
  const [selection, setSelection] = useState<Selection | null>(null);
  const [validation, setValidation] = useState<Validation | null>(null);
  const [issuesOpen, setIssuesOpen] = useState(false);
  const [planOpen, setPlanOpen] = useState(false);
  const [iconsOpen, setIconsOpen] = useState(false);
  const [busy, setBusy] = useState<string | null>(null);
  const [menuOpen, setMenuOpen] = useState(false);
  // the open source picker: what is being added, where it could go, and what to do once one is picked
  const [sourcePick, setSourcePick] = useState<{ what: "type" | "relation"; sources: SourceJson[]; create: (source: SourceJson) => void } | null>(null);
  // the type just created here: the list opens it, so the properties added to it next are visible
  const [justAdded, setJustAdded] = useState<string | null>(null);
  // something another page asked to open here, held until the model is loaded and can be selected in
  const [pendingTarget, setPendingTarget] = useState<DatamodelTarget | null>(() => takeDatamodelTarget());
  const [showHelp, setShowHelp] = useState(() => localStorage.getItem(helpKey) !== "false");
  // the width of the editor panel, dragged and remembered; null leaves it to the stylesheet
  const [sideWidth, setSideWidth] = useState<number | null>(() => {
    const saved = Number(localStorage.getItem(sideWidthKey));
    return Number.isFinite(saved) && saved >= minSideWidth ? saved : null;
  });
  const [resizing, setResizing] = useState(false);
  const searchRef = useRef<HTMLInputElement>(null);
  const bodyRef = useRef<HTMLDivElement>(null);
  const sideRef = useRef<HTMLElement>(null);

  const load = useCallback(async () => {
    try {
      const [p, s] = await Promise.all([fetchDatamodel(db.id), fetchSchema()]);
      setPage(p);
      setSchema(s);
      const source = p.draft?.model ?? p.active?.model ?? null;
      const working = source ? cloneModel(source) : null;
      setModel(working);
      setBaseline(working ? JSON.stringify(working) : "");
      setError(null);
    } catch (e) {
      setError(e instanceof Error ? e.message : String(e));
    }
  }, [db.id]);

  useEffect(() => {
    load();
    return subscribeResync(load);
  }, [load]);
  // Counts the server could not take - a transaction held the database when the page loaded, and the
  // page is not kept waiting for one - are asked for again on their own, so the editor and its draft
  // are left alone, until every one is known.
  const countsIncomplete = page !== null && page.typeCountsComplete === false;
  useEffect(() => {
    if (!countsIncomplete) return;
    const timer = window.setInterval(() => {
      fetchTypeCounts(db.id)
        .then((c) => setPage((p) => (p ? { ...p, typeCounts: { ...p.typeCounts, ...c.typeCounts }, typeCountsComplete: c.typeCountsComplete } : p)))
        .catch(() => {}); // still busy, or gone: the next tick asks again
    }, 3000);
    return () => window.clearInterval(timer);
  }, [countsIncomplete, db.id]);
  useEffect(() => localStorage.setItem("dmView", view), [view]);
  useEffect(() => writeSet("dmHiddenSources:" + db.id, hiddenSources), [hiddenSources, db.id]);
  useEffect(() => writeSet("dmHiddenNamespaces:" + db.id, hiddenNamespaces), [hiddenNamespaces, db.id]);
  useEffect(() => localStorage.setItem(helpKey, String(showHelp)), [showHelp]);

  // How wide the editor may be pulled: never so wide that the view it was opened from is gone, and
  // never so narrow that a field cannot show its control. Measured rather than calculated, so the
  // gap and any scrollbar are already in the number.
  function clampWidth(width: number): number {
    const available = bodyRef.current?.getBoundingClientRect().width ?? 0;
    const max = Math.max(minSideWidth, Math.min(available - minMainWidth, available * maxSideShare));
    return Math.round(Math.min(Math.max(width, minSideWidth), max));
  }

  // the bar is dragged, so the pointer is captured for the duration: it leaves the few pixels of the
  // bar on the first move and the drag would otherwise end there. Written back once, on release.
  function startResize(e: React.PointerEvent<HTMLDivElement>) {
    if (e.button !== 0 || !sideRef.current) return;
    e.preventDefault();
    const startX = e.clientX;
    const startWidth = sideRef.current.getBoundingClientRect().width;
    let width = startWidth;
    e.currentTarget.setPointerCapture(e.pointerId);
    setResizing(true);
    const move = (ev: PointerEvent) => {
      width = clampWidth(startWidth - (ev.clientX - startX));
      setSideWidth(width);
    };
    const end = () => {
      window.removeEventListener("pointermove", move);
      window.removeEventListener("pointerup", end);
      window.removeEventListener("pointercancel", end);
      setResizing(false);
      localStorage.setItem(sideWidthKey, String(Math.round(width)));
    };
    window.addEventListener("pointermove", move);
    window.addEventListener("pointerup", end);
    window.addEventListener("pointercancel", end);
  }

  // the same bar from the keyboard, and a double click to hand the width back to the stylesheet
  function resizeByKey(e: React.KeyboardEvent) {
    if ((e.key !== "ArrowLeft" && e.key !== "ArrowRight") || !sideRef.current) return;
    e.preventDefault();
    const width = clampWidth(sideRef.current.getBoundingClientRect().width + (e.key === "ArrowLeft" ? 24 : -24));
    setSideWidth(width);
    localStorage.setItem(sideWidthKey, String(width));
  }

  function resetWidth() {
    setSideWidth(null);
    localStorage.removeItem(sideWidthKey);
  }

  // a window narrowing can leave a dragged width wider than what is now beside it; pull it back in
  // without writing it back, so the width someone chose is still theirs when the room returns
  useEffect(() => {
    if (sideWidth === null) return;
    const fit = () => setSideWidth((w) => (w === null ? w : clampWidth(w)));
    window.addEventListener("resize", fit);
    return () => window.removeEventListener("resize", fit);
  }, [sideWidth]);

  const dirty = model !== null && JSON.stringify(model) !== baseline;
  const hasDraft = dirty || page?.draft != null;
  const baseTypeId = page?.baseTypeId ?? "";
  const codeSourceId = page?.codeSourceId ?? "";

  // sources: what the server knows, plus what the draft added and the server has not seen yet
  const sourceInfos: SourceInfo[] = useMemo(() => {
    if (!model) return page?.sources ?? [];
    const known = page?.sources ?? [];
    return model.Sources.map((s) => {
      const info = known.find((k) => k.id === s.Id);
      const compiled = s.Type === "CompiledTypes";
      if (info) {
        // the draft may have changed what decides writability (the kind, or a compiled source's code
        // folder); the server's verdict only holds while the definition it judged is the one shown
        const sameDefinition =
          info.type === s.Type && (info.sourceCodePath ?? "") === (s.SourceCodePath ?? "") && info.generateModelFile === !!s.GenerateModelFile && (info.filepath ?? "") === (s.Filepath ?? "") && (info.fileIO ?? "") === (s.FileIO ?? "");
        if (sameDefinition) return { ...info, name: s.Name || info.name, enabled: s.Enabled, color: s.Color ?? null };
        const writable = s.Type !== "Code" && (!compiled || !!s.SourceCodePath);
        return {
          ...info,
          name: s.Name || info.name,
          enabled: s.Enabled,
          color: s.Color ?? null,
          type: s.Type,
          filepath: s.Filepath ?? null,
          fileIO: s.FileIO ?? null,
          sourceCodePath: s.SourceCodePath ?? null,
          generateModelFile: !!s.GenerateModelFile,
          writable,
          requiresRebuild: compiled,
          readOnlyReason: writable ? null : compiled ? "Set a source code folder on the source to write into it." : info.readOnlyReason,
          resolvedPath: null, // the server resolves it at the next validation
          pathExists: null,
        };
      }
      return {
        id: s.Id,
        name: s.Name || "New source",
        type: s.Type,
        enabled: s.Enabled,
        namespace: s.Namespace ?? null,
        filepath: s.Filepath ?? null,
        reference: s.Reference ?? null,
        fileIO: s.FileIO ?? null,
        sourceCodePath: s.SourceCodePath ?? null,
        generateModelFile: !!s.GenerateModelFile,
        color: s.Color ?? null,
        isCode: s.Type === "Code",
        inSettings: false,
        writable: s.Type !== "Code" && (!compiled || !!s.SourceCodePath),
        readOnlyReason: s.Type === "Code" ? "Types registered from application code." : compiled && !s.SourceCodePath ? "Set a source code folder on the source to write into it." : null,
        requiresRebuild: compiled,
        resolvedPath: null,
        pathExists: null,
        typeCount: 0,
        relationCount: 0,
        files: [],
      };
    });
  }, [model, page]);

  const colors = useMemo(
    () => sourceColors((model?.Sources ?? []).map((s) => ({ id: s.Id, type: s.Type, color: s.Color })), codeSourceId),
    [model, codeSourceId],
  );

  // what is shown: types of switched on sources and namespaces, plus what they point at among the
  // switched off - a type nothing shown points at simply goes, one that is pointed at stays as a ghost
  const { visibleTypes, ghostTypes } = useMemo(() => {
    const visible = new Set<string>();
    const ghost = new Set<string>();
    if (!model) return { visibleTypes: visible, ghostTypes: ghost };
    for (const t of Object.values(model.NodeTypes)) if (!hiddenSources.has(t.DatamodelSourceId) && !hiddenNamespaces.has(t.Namespace ?? "")) visible.add(t.Id);
    const pull = (id: string | undefined | null) => {
      if (id && model.NodeTypes[id] && !visible.has(id)) ghost.add(id);
    };
    for (const id of visible) {
      const t = model.NodeTypes[id];
      for (const p of t.Parents ?? []) pull(p);
      for (const p of Object.values(t.Properties)) {
        for (const x of p.NodeTypes ?? []) pull(x);
        for (const x of p.InnerNodeTypes ?? []) pull(x);
        pull(p.NodeTypeOfRelated);
      }
    }
    for (const r of Object.values(model.Relations)) {
      const touches = [...r.SourceTypes, ...r.TargetTypes].some((id) => visible.has(id));
      if (touches) for (const id of [...r.SourceTypes, ...r.TargetTypes]) pull(id);
    }
    return { visibleTypes: visible, ghostTypes: ghost };
  }, [model, hiddenSources, hiddenNamespaces]);

  // every namespace the model declares a type in, with how many are in it. The whole list, whatever
  // is filtered out at the moment, so the menu does not rearrange itself as it is used.
  const namespaces = useMemo<FilterItem[]>(() => {
    const counts = new Map<string, number>();
    for (const t of Object.values(model?.NodeTypes ?? {})) {
      if (t.Id === baseTypeId) continue;
      const ns = t.Namespace ?? "";
      counts.set(ns, (counts.get(ns) ?? 0) + 1);
    }
    return [...counts.entries()]
      .sort((a, b) => a[0].localeCompare(b[0]))
      .map(([ns, count]) => ({ id: ns, label: ns || "(no namespace)", count, hint: ns || "Types declared outside any namespace" }));
  }, [model, baseTypeId]);

  const sourceFilters = useMemo<FilterItem[]>(
    () =>
      (model?.Sources ?? []).map((s) => ({
        id: s.Id,
        label: s.Name || "?",
        count: Object.values(model?.NodeTypes ?? {}).filter((t) => t.DatamodelSourceId === s.Id && t.Id !== baseTypeId).length,
        hint: (s.Name || s.Id) + " · " + s.Type,
        color: colors.get(s.Id) ?? "#888",
      })),
    [model, colors, baseTypeId],
  );

  const navigation = useNavigationRequest();
  useEffect(() => {
    const target = takeDatamodelTarget();
    if (target) setPendingTarget(target);
    // words handed over from the global search box: they go in the page's own one
    if (peekSearchTarget()?.section === "datamodel") setQuery(takeSearchTarget()!.text);
  }, [navigation]);

  // Held until the model is there: selecting a property of a type the editor has not loaded yet
  // would open an empty panel and look like the link went nowhere.
  useEffect(() => {
    if (!pendingTarget || !model) return;
    const type = model.NodeTypes[pendingTarget.typeId];
    if (pendingTarget.relationId && model.Relations[pendingTarget.relationId]) setSelection({ kind: "relation", id: pendingTarget.relationId });
    else if (pendingTarget.propertyId && type?.Properties[pendingTarget.propertyId]) setSelection({ kind: "property", id: pendingTarget.propertyId, typeId: pendingTarget.typeId });
    else if (type) setSelection({ kind: "type", id: pendingTarget.typeId });
    if (type) setView((v) => (v === "sources" || v === "history" ? "models" : v));
    setPendingTarget(null);
  }, [pendingTarget, model]);

  const diff = useMemo(() => (model && page?.active ? diffModels(page.active.model, model, baseTypeId) : null), [model, page, baseTypeId]);

  const update = useCallback((mutate: (m: ModelJson) => void) => {
    setModel((prev) => {
      if (!prev) return prev;
      const next = cloneModel(prev);
      mutate(next);
      return next;
    });
  }, []);

  const writableSource = useCallback(
    (sourceId: string) => {
      const info = sourceInfos.find((s) => s.id === sourceId);
      return !!info && info.writable && info.enabled;
    },
    [sourceInfos],
  );
  const readOnlyReason = useCallback(
    (sourceId: string) => {
      const info = sourceInfos.find((s) => s.id === sourceId);
      if (!info) return "The source is not in the model.";
      if (!info.enabled) return "The source is turned off.";
      return info.readOnlyReason;
    },
    [sourceInfos],
  );

  // the two files the model changes are kept in, for the forms to say which one a value is in
  const overridesInfo = page?.overrides;
  const activeOverrides = page?.active?.model.Overrides ?? null;
  const overrides = useMemo(
    () => ({
      settings: overridesInfo?.settings ?? null,
      active: activeOverrides,
      settingsLocation: overridesInfo?.settingsLocation ?? "Relatude.Settings/datamodel.json",
      dataLocation: overridesInfo?.dataLocation ?? "overrides/datamodel.overrides.json",
      development: overridesInfo?.development ?? false,
    }),
    [overridesInfo, activeOverrides],
  );
  const settingsLocation = overrides.settingsLocation;
  const settingsHasComments = overridesInfo?.settingsHasComments;
  const toProject = useCallback(
    async (path: OverridePath) => {
      if (!(await mayRewrite(settingsLocation, settingsHasComments))) return;
      await moveOverridesToSettings(db.id, [path]);
      notifyChangesMade();
    },
    [db.id, settingsLocation, settingsHasComments],
  );
  // the names of what the model refers to by id, user groups first, while the database is open to ask
  const open = db.state === "Open"; // as it is now: the page read is from when it was opened
  const names = useNodeNames();
  useUserGroups(db.id, open);
  const nameOf = useCallback(
    (id: string) => {
      const node = open ? nodeOfId(db.id, id) : null;
      return node ? ownName(node.name) : null;
    },
    // names: a new function when names arrive, so what shows them is drawn again
    // eslint-disable-next-line react-hooks/exhaustive-deps
    [db.id, open, names],
  );
  useEffect(() => () => forgetNames(db.id), [db.id, open]);
  const ctx: EditorContext | null = useMemo(
    () =>
      model && schema
        ? { storeId: db.id, open, nameOf, model, draft: hasDraft ? model : null, schema, baseTypeId, codeSourceId, sources: sourceInfos, colors, typeCounts: page?.typeCounts ?? {}, writableSource, readOnlyReason, overrides, toProject, update, select: setSelection }
        : null,
    [db.id, open, nameOf, model, hasDraft, schema, baseTypeId, codeSourceId, sourceInfos, colors, page, writableSource, readOnlyReason, overrides, toProject, update],
  );

  // The changes dialog undoes this database's model changes in the draft, which only this editor holds: while
  // it is open, it says how. The draft is the latest one whenever the dialog asks, through the ref.
  const ctxRef = useRef(ctx);
  ctxRef.current = ctx;
  const draftDiffers = !!model && overridesKey(model.Overrides) !== overridesKey(page?.active?.model.Overrides);
  const hasCtx = ctx !== null;
  useEffect(() => {
    if (!hasCtx) return;
    return linkDatamodelEditor(db.id, {
      database: db.name,
      warning: draftDiffers
        ? `The draft of ${db.name} has model changes that are not activated yet, so they are not listed here. Activate the draft first.`
        : null,
      discard: async (paths) => {
        const editor = ctxRef.current;
        if (!editor) throw new Error("The data model editor is closed.");
        const view = await fetchDataOverrides(db.id);
        const wanted = new Set(paths.map((p) => p.typeId + "/" + (p.propertyId ?? "") + "/" + p.attribute));
        const picked = view.entries.filter((e) => wanted.has(e.typeId + "/" + (e.propertyId ?? "") + "/" + e.attribute));
        editor.update((m) => {
          for (const e of picked) setOverride(m, e.typeId, e.propertyId, e.attribute, e.inSettings ? e.settingsValue : undefined, e.ofRelation);
        });
        return picked.length;
      },
    });
  }, [db.id, db.name, hasCtx, draftDiffers]);
  // saving to the project changes the files, not what is in force: the draft being edited stays as it is
  useOnChangesMade(() => {
    fetchDataOverrides(db.id)
      .then((v) => setPage((p) => (p ? { ...p, overrides: v.files } : p)))
      .catch(() => {});
  });

  // a selection whose target has gone (deleted, or another draft loaded) is dropped
  useEffect(() => {
    if (!model || !selection) return;
    const alive =
      selection.kind === "type" ? !!model.NodeTypes[selection.id]
      : selection.kind === "property" ? !!model.NodeTypes[selection.typeId]?.Properties[selection.id] && (!selection.viaTypeId || !!model.NodeTypes[selection.viaTypeId])
      : selection.kind === "relation" ? !!model.Relations[selection.id]
      : model.Sources.some((s) => s.Id === selection.id);
    if (!alive) setSelection(null);
  }, [model, selection]);

  // ---- actions ----

  async function run<T>(what: string, action: () => Promise<T>): Promise<T | undefined> {
    setBusy(what);
    try {
      return await action();
    } catch (e) {
      await showError("Could not " + what.toLowerCase(), e instanceof Error ? e.message : String(e));
      return undefined;
    } finally {
      setBusy(null);
    }
  }

  async function save() {
    if (!model) return;
    const info = await run("Save the draft", () => saveDraft(db.id, model));
    if (!info) return;
    setBaseline(JSON.stringify(model));
    setPage((p) => (p ? { ...p, draft: { ...info, model } } : p));
  }

  async function validate() {
    if (!model) return;
    const v = await run("Validate the draft", () => validateDraft(db.id, model, true));
    if (!v) return;
    setValidation(v);
    setIssuesOpen(true);
  }

  async function activate() {
    if (!model) return;
    const v = await runWithProgress("Checking the draft", () => validateDraft(db.id, model, true));
    if (!v) return;
    setValidation(v);
    setIssuesOpen(true);
    const errors = v.issues.filter((i) => i.severity === "error").length;
    const warnings = v.issues.filter((i) => i.severity === "warning").length;
    if (v.hasErrors) {
      await showError("The draft has errors", `${errors} error${errors === 1 ? "" : "s"} must be fixed before the model can be activated. They are listed below the model.`);
      return;
    }
    const files = v.plan?.files.filter((f) => f.changed) ?? [];
    const writes = files.filter((f) => f.action === "write").length;
    const deletes = files.filter((f) => f.action === "delete").length;
    const lines: string[] = [];
    if (writes > 0) lines.push(`${writes} file${writes === 1 ? "" : "s"} will be written.`);
    if (deletes > 0) lines.push(`${deletes} file${deletes === 1 ? "" : "s"} will be deleted.`);
    // a generated folder is emptied first; anything in it that was not generated is gone for good
    const handWritten = files.filter((f) => f.handWritten);
    if (handWritten.length > 0) {
      const named = handWritten.slice(0, 8).map((f) => f.relativePath).join(", ") + (handWritten.length > 8 ? ` and ${handWritten.length - 8} more` : "");
      lines.push(`${handWritten.length} file${handWritten.length === 1 ? " was" : "s were"} NOT generated by Relatude.DB and ${handWritten.length === 1 ? "is" : "are"} deleted or overwritten with the generated folder: ${named}. This cannot be undone from here.`);
    }
    if (v.plan?.settingsChange) lines.push("The source list in the settings file changes.");
    if (v.plan?.overridesChange) {
      const removed = v.plan.files.some((f) => f.sourceId === page?.overrides.planId && f.action === "delete");
      const where = page?.overrides.dataLocation ?? "the database's storage";
      lines.push(
        removed
          ? `No model changes are left on this installation: their file, ${where}, is removed.`
          : `The model changes are saved on this installation, in ${where}.` + (page?.overrides.development ? " Save them to the project afterwards, from Changed here." : ""),
      );
    }
    if (v.textIndexOffTypes.length > 0) lines.push(`Text indexing is turned off for ${v.textIndexOffTypes.length} type${v.textIndexOffTypes.length === 1 ? "" : "s"}: ${v.textIndexOffTypes.length === 1 ? "its" : "their"} nodes' text is taken out of the text index.`);
    if (v.textReindexTypes.length > 0) lines.push(`What goes into the text index changes for ${v.textReindexTypes.length} type${v.textReindexTypes.length === 1 ? "" : "s"}: ${v.textReindexTypes.length === 1 ? "its" : "their"} nodes are queued for text indexing.`);
    if (v.requiresRebuild) lines.push("Some of the changes go into source code that is compiled into the application: they take effect after it is rebuilt and restarted. The draft is kept, marked as waiting for a rebuild, and removed by itself when the database opens with the written model.");
    else if (page?.open) lines.push("The database is reopened with the new model, which rebuilds its state and indexes when index settings changed.");
    else lines.push("The database is closed; it uses the new model when it opens.");
    if (warnings > 0) lines.push(`${warnings} warning${warnings === 1 ? "" : "s"} (listed below the model) will be accepted.`);
    if (files.length === 0 && !v.plan?.settingsChange && !v.plan?.overridesChange) lines.push("Nothing differs from the active model; activating only clears the draft.");
    const confirmed = await showConfirm(handWritten.length > 0 ? "Delete hand-written files and activate?" : "Activate this model?", lines.join(" "), { confirmLabel: handWritten.length > 0 ? "Delete them and write" : v.requiresRebuild ? "Write to source code" : "Activate", danger: warnings > 0 || deletes > 0 });
    if (!confirmed.ok) return;
    const result = await runWithProgress("Activating the model", () => activateDraft(db.id, model, true));
    if (!result) return;
    setValidation(result.validation);
    if (result.validation.hasErrors || (!result.activated && !result.awaitingRebuild)) {
      await showError("The model was not activated", result.message ?? "See the issues below the model.");
    } else {
      await showInfo(result.awaitingRebuild ? "Written to source code" : "Model activated", result.message ?? "", [...result.filesWritten.map((f) => "written: " + f), ...result.filesDeleted.map((f) => "deleted: " + f)]);
      // the plan it showed has been carried out; keeping it would describe writes already made
      if (result.activated) setValidation(null);
    }
    await load();
  }

  async function discard() {
    const confirmed = await showConfirm("Discard the draft?", "The draft is deleted and the page goes back to the active model. The active model itself is not touched.", { confirmLabel: "Discard", danger: true });
    if (!confirmed.ok) return;
    if (page?.draft) await run("Discard the draft", () => discardDraft(db.id));
    setValidation(null);
    await load();
  }

  async function loadFromHistory(entry: HistoryEntry) {
    if (hasDraft) {
      const confirmed = await showConfirm("Replace the current draft?", "The draft you have now is replaced by the model from " + formatTime(entry.savedUtc) + ". Nothing is activated until you activate it.", { confirmLabel: "Replace draft", danger: true });
      if (!confirmed.ok) return;
    }
    const loaded = await run("Load the model", () => loadHistory(db.id, entry.key));
    if (!loaded) return;
    await run("Save the draft", () => saveDraft(db.id, loaded.model, "Loaded from history " + formatTime(entry.savedUtc)));
    await load();
    setView("models");
  }

  async function removeHistory(entry: HistoryEntry) {
    const confirmed = await showConfirm("Delete this history entry?", "The model from " + formatTime(entry.savedUtc) + " is removed from the history.", { confirmLabel: "Delete", danger: true });
    if (!confirmed.ok) return;
    await run("Delete the history entry", () => deleteHistory(db.id, entry.key));
    await load();
  }

  async function doExport(format: "csharp" | "json") {
    setMenuOpen(false);
    const result = await run("Export the model", () => exportModel(db.id, model, format));
    if (result) download(result.fileName, result.content, result.contentType);
  }

  /**
   * The sources a new type or relation could be written into. One of them needs no question; with
   * several, the choice is the user's, because it decides which file (and, for a compiled source,
   * which rebuild) the new thing ends up in - so the picker below asks before anything is created.
   */
  function usableSources(): SourceJson[] {
    return (model?.Sources ?? []).filter((s) => s.Type !== "Code" && s.Enabled && writableSource(s.Id));
  }
  function pickSourceThen(what: "type" | "relation", create: (source: SourceJson) => void) {
    setMenuOpen(false);
    if (!model || !schema) return;
    const usable = usableSources();
    if (usable.length === 0) {
      showError("No writable source", `Every source is read only or turned off. Add a JSON or C# source, or set a source code folder on a compiled one, before adding ${what}s.`);
      return;
    }
    if (usable.length === 1) create(usable[0]);
    else setSourcePick({ what, sources: usable, create });
  }
  function uniqueName(base: string, taken: (name: string) => boolean): string {
    let name = base;
    let n = 2;
    while (taken(name)) name = base + n++;
    return name;
  }
  function addType() {
    pickSourceThen("type", createType);
  }

  function createType(source: SourceJson) {
    if (!model || !schema) return;
    const id = newGuid();
    const siblings = Object.values(model.NodeTypes).filter((t) => t.DatamodelSourceId === source.Id);
    const ns = namespaceBase(source.Namespace) || siblings[0]?.Namespace || "Models";
    update((m) => {
      const t: NodeTypeJson = {
        ...defaultsOf(schema.nodeType),
        Id: id,
        CodeName: uniqueName("NewType", (n) => Object.values(m.NodeTypes).some((x) => x.CodeName.toLowerCase() === n.toLowerCase() && (x.Namespace ?? "") === ns)),
        Namespace: ns,
        ModelType: "Class",
        Parents: [],
        Properties: {},
        DatamodelSourceId: source.Id,
      } as NodeTypeJson;
      m.NodeTypes[id] = t;
    });
    // the name is the first thing to change about a type called NewType, so the keyboard starts there
    setSelection({ kind: "type", id, focusField: "CodeName" });
    // and its property list starts open, so a property added next is on screen rather than behind a
    // chevron nobody thought to press
    setJustAdded(id);
    if (view === "sources" || view === "history") setView("models");
  }
  function addRelation() {
    pickSourceThen("relation", createRelation);
  }
  function createRelation(source: SourceJson) {
    if (!model || !schema) return;
    const id = newGuid();
    const selectedType = selection?.kind === "type" ? selection.id : selection?.kind === "property" ? selection.typeId : null;
    const ns = namespaceBase(source.Namespace) || (selectedType ? model.NodeTypes[selectedType]?.Namespace : null) || "Models";
    update((m) => {
      const r: RelationJson = {
        ...defaultsOf(schema.relation),
        Id: id,
        CodeName: uniqueName("NewRelation", (n) => Object.values(m.Relations).some((x) => x.CodeName.toLowerCase() === n.toLowerCase())),
        Namespace: ns,
        RelationType: "OneToMany",
        SourceTypes: selectedType ? [selectedType] : [],
        TargetTypes: [],
        DatamodelSourceId: source.Id,
      } as RelationJson;
      m.Relations[id] = r;
    });
    setSelection({ kind: "relation", id, focusField: "CodeName" });
    if (view === "sources" || view === "history") setView("models");
  }
  function addSource() {
    setMenuOpen(false);
    if (!model) return;
    const id = newGuid();
    update((m) => {
      // no Filepath: the source gets a folder of its own, named after it (defaultSourcePath)
      m.Sources.push({ Id: id, Name: uniqueName("New source", (n) => m.Sources.some((s) => (s.Name ?? "") === n)), Type: "RuntimeTypes", Enabled: true });
    });
    setSelection({ kind: "source", id });
    setView("sources");
  }
  async function deleteSelected() {
    if (!model || !selection) return;
    if (selection.kind === "type") {
      const t = model.NodeTypes[selection.id];
      const count = page?.typeCounts[t.Id];
      const children = Object.values(model.NodeTypes).filter((x) => (x.Parents ?? []).includes(t.Id)).length;
      const confirmed = await showConfirm(
        `Delete the type ${t.CodeName}?`,
        (count ? `${count} node${count === 1 ? "" : "s"} of this type lose their type when the draft is activated. ` : "") + (children ? `${children} type${children === 1 ? "" : "s"} inherit from it and stop doing so. ` : "") + "Relations and references that point at it are updated.",
        { confirmLabel: "Delete", danger: true },
      );
      if (!confirmed.ok) return;
      update((m) => {
        delete m.NodeTypes[t.Id];
        for (const x of Object.values(m.NodeTypes)) {
          x.Parents = (x.Parents ?? []).filter((p) => p !== t.Id);
          for (const p of Object.values(x.Properties)) {
            if (p.NodeTypes) p.NodeTypes = p.NodeTypes.filter((id) => id !== t.Id);
            if (p.InnerNodeTypes) p.InnerNodeTypes = p.InnerNodeTypes.filter((id) => id !== t.Id);
          }
        }
        for (const r of Object.values(m.Relations)) {
          r.SourceTypes = r.SourceTypes.filter((id) => id !== t.Id);
          r.TargetTypes = r.TargetTypes.filter((id) => id !== t.Id);
        }
      });
    } else if (selection.kind === "property") {
      const t = model.NodeTypes[selection.typeId];
      const p = t.Properties[selection.id];
      const confirmed = await showConfirm(`Delete ${t.CodeName}.${p.CodeName}?`, "Its values are dropped when the draft is activated.", { confirmLabel: "Delete", danger: true });
      if (!confirmed.ok) return;
      update((m) => {
        delete m.NodeTypes[t.Id].Properties[p.Id];
      });
      setSelection({ kind: "type", id: t.Id });
    } else if (selection.kind === "relation") {
      const r = model.Relations[selection.id];
      const members = Object.values(model.NodeTypes).flatMap((t) => Object.values(t.Properties).filter((p) => p.PropertyType === "Relation" && p.RelationId === r.Id));
      const confirmed = await showConfirm(`Delete the relation ${r.CodeName}?`, "Every link it holds is dropped when the draft is activated." + (members.length ? ` ${members.length} relation member${members.length === 1 ? "" : "s"} on the types are removed with it.` : ""), { confirmLabel: "Delete", danger: true });
      if (!confirmed.ok) return;
      update((m) => {
        delete m.Relations[r.Id];
        for (const t of Object.values(m.NodeTypes)) for (const p of Object.values(t.Properties)) if (p.PropertyType === "Relation" && p.RelationId === r.Id) delete t.Properties[p.Id];
      });
    } else {
      const s = model.Sources.find((x) => x.Id === selection.id);
      if (!s) return;
      const confirmed = await showConfirm(`Remove the source ${s.Name || s.Id}?`, "It leaves the settings when the draft is activated. Its files stay where they are.", { confirmLabel: "Remove", danger: true });
      if (!confirmed.ok) return;
      update((m) => {
        m.Sources = m.Sources.filter((x) => x.Id !== s.Id);
      });
    }
    setSelection(null);
  }

  function toggleNamespace(ns: string) {
    setHiddenNamespaces((prev) => {
      const next = new Set(prev);
      if (next.has(ns)) next.delete(ns);
      else next.add(ns);
      return next;
    });
  }

  function toggleSource(id: string) {
    setHiddenSources((prev) => {
      const next = new Set(prev);
      if (next.has(id)) next.delete(id);
      else next.add(id);
      return next;
    });
  }

  function goTo(issue: Issue) {
    // an issue about a property may name a type that inherits it: open the property as that type sees it
    const declaring = issue.propertyId && model ? Object.values(model.NodeTypes).find((t) => !!t.Properties[issue.propertyId!]) : undefined;
    if (issue.propertyId && issue.nodeTypeId && declaring && declaring.Id !== issue.nodeTypeId) setSelection({ kind: "property", id: issue.propertyId, typeId: declaring.Id, viaTypeId: issue.nodeTypeId });
    else if (issue.propertyId && issue.nodeTypeId) setSelection({ kind: "property", id: issue.propertyId, typeId: issue.nodeTypeId });
    else if (issue.nodeTypeId) setSelection({ kind: "type", id: issue.nodeTypeId });
    else if (issue.relationId) setSelection({ kind: "relation", id: issue.relationId });
    else if (issue.sourceId) setSelection({ kind: "source", id: issue.sourceId });
    if (view === "history") setView("models");
  }

  // ---- render ----

  if (error) {
    return (
      <div className="dm">
        <div className="dm-notice error">
          <IconAlertCircle size={16} stroke={2} /> {error}
        </div>
      </div>
    );
  }
  if (!page || !schema || !ctx) return <Loading label="Loading the data model…" />;
  if (!model) {
    return (
      <div className="dm">
        <div className="dm-notice error">
          <IconAlertCircle size={16} stroke={2} /> The model could not be loaded. {page.activeError}
        </div>
      </div>
    );
  }

  const hits = query.trim() ? searchModel(model, sourceInfos, query, baseTypeId) : [];
  const notice = draftNotice(page, dirty);
  const errorCount = validation?.issues.filter((i) => i.severity === "error").length ?? 0;
  const warningCount = validation?.issues.filter((i) => i.severity === "warning").length ?? 0;

  const status = page.draft?.awaitingRebuild && !dirty
    ? { cls: "rebuild", icon: <IconRefreshAlert size={14} stroke={2} />, text: notice?.kind === "rebuilt-differently" ? "Written, rebuild differs" : "Written, waiting for rebuild" }
    : hasDraft
      ? { cls: "draft", icon: <IconDeviceFloppy size={14} stroke={2} />, text: dirty ? "Draft · unsaved changes" : "Draft · saved " + (page.draft ? formatTime(page.draft.savedUtc) : "") }
      : { cls: "active", icon: <IconCircleCheck size={14} stroke={2} />, text: page.open ? "Active model" : "Model as configured (database closed)" };

  const viewProps = { ctx, visibleTypes, ghostTypes, query, selection, diff, justAdded };
  // a focus request is spent the moment the editor honors it; selecting the same thing again later
  // must not pull the keyboard out of wherever the user has put it
  const clearFocus = () => setSelection((s) => (s === null || s.focusField === undefined ? s : ({ ...s, focusField: undefined } as Selection)));
  // why the form below cannot be edited, said once in the panel head instead of in every editor
  const readOnly = selection ? readOnlyNote(selection, ctx, page.sourcesLocked) : null;
  const selectedEditor = (() => {
    if (!selection) return null;
    if (selection.kind === "type") {
      const t = model.NodeTypes[selection.id];
      return t ? <TypeEditor type={t} ctx={ctx} onDelete={deleteSelected} focusField={selection.focusField} onFocused={clearFocus} tab={selection.tab} /> : null;
    }
    if (selection.kind === "property") {
      const t = model.NodeTypes[selection.typeId];
      const p = t?.Properties[selection.id];
      const via = selection.viaTypeId ? model.NodeTypes[selection.viaTypeId] : undefined;
      return t && p ? <PropertyEditor type={t} property={p} view={via} ctx={ctx} onDelete={deleteSelected} focusField={selection.focusField} onFocused={clearFocus} /> : null;
    }
    if (selection.kind === "relation") {
      const r = model.Relations[selection.id];
      return r ? <RelationEditor relation={r} ctx={ctx} onDelete={deleteSelected} focusField={selection.focusField} onFocused={clearFocus} /> : null;
    }
    const s = model.Sources.find((x) => x.Id === selection.id);
    // sourceInfos, not page.sources: the editor's own header must follow what the draft just changed
    // (a code folder set, the generate switch flipped), the way the source cards do
    return s ? <SourceEditor source={s} info={sourceInfos.find((x) => x.id === s.Id)} ctx={ctx} locked={page.sourcesLocked} onDelete={deleteSelected} /> : null;
  })();

  return (
    <div className={"dm" + (showHelp ? "" : " no-help")}>
      <div className="dm-toolbar">
        {/* two rows on purpose rather than one that wraps where it happens to: the first is how
            the model is looked at and what can be done to it, the second is what of it is shown */}
        <div className="dm-toolbar-row">
          {/* the same segmented control the tasks module uses (module-switch, app.css); the
              per-view class stays, since the narrow layout hides one of them by it */}
          <div className="dm-tabs module-switch" role="tablist">
            {/* the matrix has no tab of its own until it is what is on screen: opened from the ⋯ menu,
                it still needs somewhere to show that it is up, and a way back off it */}
            {(view === matrixView.id ? [...views, matrixView] : views).map((v) => {
              const Icon = v.icon;
              return (
                <button key={v.id} role="tab" aria-selected={view === v.id} className={"dm-tab-" + v.id + (view === v.id ? " active" : "")} onClick={() => setView(v.id)} title={v.label}>
                  <Icon size={15} stroke={1.9} />
                  <span>{v.label}</span>
                </button>
              );
            })}
          </div>
          <div className="dm-actions">
            <div className="dm-menu-wrap">
              <button className="icon-button" onClick={() => setMenuOpen(!menuOpen)} title="More">
                <IconDots size={18} stroke={2} />
              </button>
              {menuOpen && (
                <>
                  <div className="dm-menu-backdrop" onClick={() => setMenuOpen(false)} />
                  {/* New relation lives on the toolbar beside New type, and a source is added from the
                      Sources view where the sources actually are; neither is repeated here */}
                  <div className="dm-menu">
                    {/* History gives up its tab when the toolbar runs short of room and is reached
                        from here instead; the stylesheet decides which of the two is on show */}
                    <button
                      className="dm-menu-history"
                      onClick={() => {
                        setView("history");
                        setMenuOpen(false);
                      }}
                    >
                      <IconHistory size={15} stroke={1.9} /> History
                    </button>
                    <button
                      onClick={() => {
                        setView(matrixView.id);
                        setMenuOpen(false);
                      }}
                    >
                      <IconTable size={15} stroke={1.9} /> Properties matrix
                    </button>
                    <button
                      onClick={() => {
                        setIconsOpen(true);
                        setMenuOpen(false);
                      }}
                      disabled={!ctx}
                    >
                      <IconSparkles size={15} stroke={1.9} /> Assign icons with AI…
                    </button>
                    <hr />
                    <button onClick={() => { setShowHelp(!showHelp); setMenuOpen(false); }}>
                      {showHelp ? <IconMessageOff size={15} stroke={1.9} /> : <IconMessage size={15} stroke={1.9} />}
                      {showHelp ? "Hide help text" : "Show help text"}
                    </button>
                    <hr />
                    <button onClick={() => doExport("csharp")}>
                      <IconBrandCSharp size={15} stroke={1.9} /> Export as C#
                    </button>
                    <button onClick={() => doExport("json")}>
                      <IconBraces size={15} stroke={1.9} /> Export as JSON
                    </button>
                    <hr />
                    <button
                      onClick={() => {
                        setMenuOpen(false);
                        discard();
                      }}
                      disabled={!hasDraft}
                      className="danger"
                    >
                      <IconTrash size={15} stroke={1.9} /> Discard draft
                    </button>
                  </div>
                </>
              )}
            </div>
            <div className="dm-button-group">
              {/* the icons carry the colours they have everywhere else: a class is blue, a relation red */}
              <button className="action-button dm-button" onClick={addType} disabled={busy !== null} title="Add a node type to the model">
                <IconCube size={15} stroke={2} color={kindMeta.Class.color} /> New model
              </button>
              <button className="action-button dm-button" onClick={addRelation} disabled={busy !== null} title="Add a relation to the model">
                <IconArrowsExchange size={15} stroke={2} color={relationColor} /> New relation
              </button>
            </div>
            <div className="dm-button-group">
              <button className="action-button dm-button" onClick={save} disabled={!dirty || busy !== null} title="Keep the draft on the server without activating it">
                <IconDeviceFloppy size={15} stroke={2} /> Save draft
              </button>
              <button className="action-button dm-button" onClick={validate} disabled={busy !== null} title="Check the draft, and show what activating it would write">
                <IconCheck size={15} stroke={2} /> Validate
              </button>
              <button className="action-button dm-button primary" onClick={activate} disabled={!hasDraft || busy !== null} title="Write the draft into its sources and make it the active model">
                <IconRocket size={15} stroke={2} /> Activate…
              </button>
            </div>
            {/* the top right of every module that saves on this installation: activating keeps the model changes there */}
            <ShareButton
              count={page.overrides.writable ? page.overrides.dataCount : 0}
              error={page.overrides.dataError}
              disabled={!page.overrides.writable}
              title={
                page.overrides.writable
                  ? `Model changes made here are kept on this installation, in ${page.overrides.dataLocation}, when the model is activated. See them, save them to the project or undo them.`
                  : "The database has no storage provider to keep model changes in."
              }
              onClick={() =>
                openChanges({
                  focus: (_, group) => group.kind === "datamodel" && group.storeId === db.id,
                  focusTitle: "Model changes of " + db.name,
                })
              }
            />
          </div>
        </div>
        <div className="dm-toolbar-row">
          <div className="dm-search">
            <IconSearch size={15} stroke={2} />
            <input
              ref={searchRef}
              className="dm-search-input"
              placeholder="Find types, properties, relations…"
              value={query}
              onChange={(e) => {
                setQuery(e.target.value);
                setHitsOpen(true);
              }}
              onFocus={() => setHitsOpen(true)}
              onBlur={() => setTimeout(() => setHitsOpen(false), 150)}
              onKeyDown={(e) => {
                if (e.key === "Escape") setQuery("");
                if (e.key === "Enter" && hits[0]) {
                  const h = hits[0];
                  if (h.kind === "property") setSelection({ kind: "property", id: h.id, typeId: h.typeId! });
                  else setSelection({ kind: h.kind, id: h.id } as Selection);
                  setHitsOpen(false);
                }
              }}
            />
            {query && (
              <button className="icon-button" onClick={() => setQuery("")} title="Clear">
                <IconX size={13} stroke={2} />
              </button>
            )}
            {hitsOpen && hits.length > 0 && (
              <div className="dm-hits">
                {hits.slice(0, 12).map((h) => (
                  <button
                    key={h.kind + h.id}
                    className="dm-hit"
                    onMouseDown={(e) => e.preventDefault()}
                    onClick={() => {
                      if (h.kind === "property") setSelection({ kind: "property", id: h.id, typeId: h.typeId! });
                      else setSelection({ kind: h.kind, id: h.id } as Selection);
                      if (h.kind === "source") setView("sources");
                      else if (view === "history" || view === "sources") setView("models");
                      setHitsOpen(false);
                    }}
                  >
                    {h.kind === "type" ? <TypeGlyph icon={modelIcon(model, h.id)} kind={model.NodeTypes[h.id].ModelType} size={14} /> : h.kind === "property" ? <PropertyIcon propertyType={model.NodeTypes[h.typeId!].Properties[h.id].PropertyType} /> : h.kind === "relation" ? <RelationIcon kind={model.Relations[h.id].RelationType} size={14} /> : <SourceIcon type={sourceInfos.find((s) => s.id === h.id)?.type ?? "Code"} size={14} color={colors.get(h.id)} />}
                    <span className="dm-hit-label">{h.label}</span>
                    <span className="muted">{h.detail}</span>
                  </button>
                ))}
              </div>
            )}
          </div>
          {/* what of the model is shown, as two menus rather than a row of chips that pushed
              everything else off the line as soon as a database had a few sources */}
          <div className="dm-filters">
            <FilterMenu
              label="Sources"
              icon={IconStack2}
              title="Which sources' types are shown"
              items={sourceFilters}
              hidden={hiddenSources}
              onToggle={toggleSource}
              onShowAll={() => setHiddenSources(new Set())}
              onHideAll={() => setHiddenSources(new Set(sourceFilters.map((s) => s.id)))}
            />
            <FilterMenu
              label="Namespaces"
              wide
              icon={IconFolders}
              title="Which namespaces' types are shown"
              items={namespaces}
              hidden={hiddenNamespaces}
              onToggle={toggleNamespace}
              onShowAll={() => setHiddenNamespaces(new Set())}
              onHideAll={() => setHiddenNamespaces(new Set(namespaces.map((n) => n.id)))}
            />
          </div>
          <span className={"dm-status " + status.cls} title={page.draft?.note ?? undefined}>
            {status.icon} {status.text}
          </span>
        </div>
      </div>

      {page.activeError && (
        <div className="dm-notice error">
          <IconAlertCircle size={16} stroke={2} /> The configured sources could not be loaded: {page.activeError}
        </div>
      )}
      {page.draftError && (
        <div className="dm-notice warn">
          <IconAlertTriangle size={16} stroke={2} /> {page.draftError}
        </div>
      )}
      {notice?.kind === "awaiting" && (
        <div className="dm-notice warn">
          <IconRefreshAlert size={16} stroke={2} />
          <div>
            <b>Waiting for a rebuild.</b> {notice.since ? "On " + formatTime(notice.since) + " this" : "This"} draft was written into source code that is compiled into the application, so the running
            application still uses the previous model. Rebuild and restart it; when the database opens with the written model, the draft is removed automatically.
            <NoticeFiles files={notice.files} />
          </div>
        </div>
      )}
      {notice?.kind === "rebuilt-differently" && (
        <div className="dm-notice warn">
          <IconAlertTriangle size={16} stroke={2} />
          <div>
            <b>The application was restarted, but not with this draft's model.</b> The draft was written into compiled source code{notice.since ? " on " + formatTime(notice.since) : ""}; the database has
            opened since, on {formatTime(notice.openedAt)}, with a model that differs from the draft. Check that the build succeeded and that the written files are still as written, then activate
            again. Or discard the draft if the active model is what you want.
            <NoticeFiles files={notice.files} />
          </div>
        </div>
      )}
      {notice?.kind === "same-as-active" && (
        <div className="dm-notice">
          <IconCircleCheck size={16} stroke={2} />
          <div>
            <b>This draft says the same as the active model.</b> There is nothing to activate; discard the draft, or keep editing it.
          </div>
        </div>
      )}
      {notice?.kind === "active-changed" && (
        <div className="dm-notice warn">
          <IconAlertTriangle size={16} stroke={2} />
          <div>
            <b>The active model has changed since this draft was started.</b> The draft was started from the model{notice.startedFrom ? " the database opened with on " + formatTime(notice.startedFrom) : " that was active then"};
            since then the database has opened with a different one, after a code change or another activation. Activating this draft replaces the current model with what the draft says, which undoes
            those changes unless the draft has them too. Compare the two under History first.
          </div>
        </div>
      )}
      {!page.open && !page.activeError && (
        <div className="dm-notice">
          <IconInfoCircle size={16} stroke={2} /> The database is closed. The model shown is what its sources say; node counts and the data impact of a change are only known while it is open.
        </div>
      )}

      <div
        className={"dm-body" + (selectedEditor ? " with-editor" : "") + (resizing ? " resizing" : "")}
        ref={bodyRef}
        style={sideWidth === null ? undefined : ({ "--dm-side-width": `min(${sideWidth}px, ${maxSideShare * 100}%)` } as React.CSSProperties)}
      >
        <div className="dm-main">
          {view === "models" && <ModelsView {...viewProps} />}
          {view === "relations" && <RelationsView {...viewProps} />}
          {view === "diagram" && <DatamodelDiagram ctx={ctx} visibleTypes={visibleTypes} ghostTypes={ghostTypes} selection={selection} query={query} storeId={db.id} />}
          {view === "graph" && <DatamodelGraphView ctx={ctx} visibleTypes={visibleTypes} selection={selection} query={query} storeId={db.id} />}
          {view === "matrix" && <MatrixView {...viewProps} />}
          {view === "sources" && (
            <SourcesView ctx={ctx} selection={selection} hiddenSources={hiddenSources} onToggleVisible={toggleSource} onAdd={addSource} locked={page.sourcesLocked} overridesFile={page.overrides} />
          )}
          {view === "history" && <HistoryView history={page.history} activeChecksum={page.active?.checksum ?? null} draftBaseChecksum={page.draft?.baseChecksum ?? null} onLoad={loadFromHistory} onDelete={removeHistory} />}
        </div>
        {selectedEditor && (
          <>
            {/* its own grid item in the editor's cell rather than a child of the panel: the panel
                clips its content to keep its rounded corners, and would clip the bar with it */}
            <div
              className="dm-splitter"
              role="separator"
              aria-orientation="vertical"
              aria-label="Width of the editor"
              title="Drag to resize · double-click to reset"
              tabIndex={0}
              onPointerDown={startResize}
              onDoubleClick={resetWidth}
              onKeyDown={resizeByKey}
            />
            <aside className="dm-side" ref={sideRef}>
            <div className="dm-side-head">
              <span className="page-kicker">{selection?.kind}</span>
              <div className="dm-side-head-right">
                {/* one badge for every form, rather than a banner each form pushes its fields down with */}
                {readOnly && (
                  <span className="badge dm-readonly-badge" title={readOnly}>
                    <IconLock size={11} stroke={2.2} /> Read only
                  </span>
                )}
                <button
                  className={"icon-button labelled" +(showHelp ? " active" : "")}
                  aria-pressed={showHelp}
                  onClick={() => setShowHelp(!showHelp)}
                  title={showHelp ? "Hide the help text under the fields" : "Show the help text under the fields"}
                >
                  {showHelp ? <IconMessage size={15} stroke={1.9} /> : <IconMessageOff size={15} stroke={1.9} />}
                  <span className="dm-help-toggle-label">Help text</span>
                </button>
                <button className="icon-button" onClick={() => setSelection(null)} title="Close">
                  <IconX size={16} stroke={2} />
                </button>
              </div>
            </div>
            <div className="dm-side-body">{selectedEditor}</div>
            </aside>
          </>
        )}
      </div>


      {iconsOpen && ctx && <IconAssignDialog ctx={ctx} hiddenSources={hiddenSources} onClose={() => setIconsOpen(false)} />}

      {sourcePick && (
        <SourcePickerDialog
          what={sourcePick.what}
          sources={sourcePick.sources}
          ctx={ctx}
          onPick={(s) => {
            setSourcePick(null);
            sourcePick.create(s);
          }}
          onClose={() => setSourcePick(null)}
        />
      )}

      {validation && (
        <div className={"dm-issues" + (issuesOpen ? " open" : "")}>
          {/* a row of controls, not one control: the head used to be a button with the file-changes
              link and the dismiss button inside it, which is invalid HTML and cost them their own
              keyboard reach. They are siblings now, and none of them needs to stop a click any more. */}
          <div className="dm-issues-head">
            <button className="dm-issues-toggle" onClick={() => setIssuesOpen(!issuesOpen)} aria-expanded={issuesOpen}>
              {issuesOpen ? <IconChevronDown size={14} stroke={2} /> : <IconChevronDown size={14} stroke={2} style={{ transform: "rotate(180deg)" }} />}
              <span>Validation</span>
              {errorCount > 0 && <span className="badge danger">{errorCount} error{errorCount === 1 ? "" : "s"}</span>}
              {warningCount > 0 && <span className="badge dm-badge-warn">{warningCount} warning{warningCount === 1 ? "" : "s"}</span>}
              {errorCount === 0 && warningCount === 0 && <span className="badge dm-badge-ok">no problems</span>}
              {validation.compiled && <span className="badge dm-badge-ok">compiled</span>}
              {validation.requiresRebuild && <span className="badge dm-badge-warn">needs rebuild</span>}
            </button>
            <span className="query-spacer" />
            {validation.plan && (
              <button
                className="link-button"
                onClick={() => {
                  setPlanOpen(!planOpen);
                  setIssuesOpen(true);
                }}
              >
                <IconDatabaseImport size={13} stroke={2} /> {validation.plan.files.filter((f) => f.changed).length} file change{validation.plan.files.filter((f) => f.changed).length === 1 ? "" : "s"}
              </button>
            )}
            <button className="icon-button" onClick={() => setValidation(null)} title="Dismiss">
              <IconX size={14} stroke={2} />
            </button>
          </div>
          {issuesOpen && (
            <div className="dm-issues-body">
              {validation.issues.length === 0 && <div className="muted dm-empty">Nothing to report: the draft is sound and compiles.</div>}
              {validation.issues.map((i, n) => (
                <button key={n} className={"dm-issue " + i.severity} onClick={() => goTo(i)} title={i.code}>
                  {i.severity === "error" ? <IconAlertCircle size={14} stroke={2} /> : i.severity === "warning" ? <IconAlertTriangle size={14} stroke={2} /> : <IconInfoCircle size={14} stroke={2} />}
                  <span>{i.message}</span>
                </button>
              ))}
              {planOpen && validation.plan && (
                <div className="dm-plan">
                  <div className="page-kicker">What activation writes</div>
                  {validation.plan.files.filter((f) => f.changed).length === 0 && <div className="muted">No file changes.</div>}
                  {validation.plan.files
                    .filter((f) => f.changed)
                    .map((f) =>
                      f.sourceId === page.overrides.planId ? (
                        <div key={f.path} className={"dm-plan-file " + f.action} title={f.path}>
                          <span className="dm-plan-action">{f.action === "delete" ? "delete" : f.exists ? "rewrite" : "create"}</span>
                          <span className="dm-mono">{page.overrides.dataLocation}</span>
                          <span className="muted">model changes of this installation</span>
                        </div>
                      ) : (
                        <div key={f.path} className={"dm-plan-file " + f.action} title={f.path}>
                          <span className="dm-plan-action">{f.action === "delete" ? "delete" : f.exists ? "rewrite" : "create"}</span>
                          <span className="dm-mono">{f.path}</span>
                          <span className="muted">
                            {f.nodeTypeIds.length} type{f.nodeTypeIds.length === 1 ? "" : "s"}
                            {f.relationIds.length ? `, ${f.relationIds.length} relation${f.relationIds.length === 1 ? "" : "s"}` : ""}
                          </span>
                        </div>
                      ),
                    )}
                  {validation.plan.settingsChange && <div className="dm-plan-file write"><span className="dm-plan-action">settings</span><span>The source list in the settings file changes.</span></div>}
                  {validation.plan.sources
                    .filter((s) => s.hasModelChanges || s.removed || s.added)
                    .map((s) => (
                      <div key={s.sourceId} className="dm-plan-source">
                        <SourceDot color={colors.get(s.sourceId) ?? "#888"} /> <strong>{s.name}</strong>
                        {s.added && <span className="badge dm-badge-new">new source</span>}
                        {s.removed && <span className="badge dm-badge-warn">removed</span>}
                        {s.requiresRebuild && s.hasModelChanges && <span className="badge dm-badge-warn">needs rebuild</span>}
                        {!s.writable && s.hasModelChanges && <span className="badge danger">read only</span>}
                        <span className="muted">
                          {" "}
                          {s.addedTypes.length ? `+${s.addedTypes.length} ` : ""}
                          {s.changedTypes.length ? `~${s.changedTypes.length} ` : ""}
                          {s.removedTypes.length ? `−${s.removedTypes.length} ` : ""}types
                          {s.addedRelations.length + s.changedRelations.length + s.removedRelations.length > 0 ? ` · ${s.addedRelations.length ? `+${s.addedRelations.length} ` : ""}${s.changedRelations.length ? `~${s.changedRelations.length} ` : ""}${s.removedRelations.length ? `−${s.removedRelations.length} ` : ""}relations` : ""}
                        </span>
                      </div>
                    ))}
                </div>
              )}
            </div>
          )}
        </div>
      )}
    </div>
  );
}
