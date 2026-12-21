// The query section's half of the admin API (server side: NodeServer/UI/UIQuery.cs).
//
// Facet values travel as opaque strings: whatever the server sent as `value` is what a selection
// posts back, unchanged. They are round-trip tokens, not display text (dates are ticks, numbers are
// invariant), because the server matches a selection against the bucket it came from - so never
// build one in the browser, and never show one; that is what `display` is for.

import { send } from "./channel";
import { adminBase } from "./base";
import type { ModelKind, SourceType } from "./datamodel";

export interface NodeTypeInfo {
  id: string;
  name: string;
  fullName: string;
  isInterface: boolean;
  hidden: boolean;
  isBase: boolean;
  /** Class | Interface | Record | Struct - the icon shape in the type picker. */
  kind: ModelKind;
  /** the icon the type is shown with, its own or the closest base type's: a name of the icon library or SVG source; null for none */
  icon?: string | null;
  /** which model source defines the type; the picker colours it the way the model editor does */
  sourceId: string;
  /** whether a node of this type can be made here: not the base type, and an assembly implements it */
  canCreate: boolean;
  /** null when a transaction held the database while the page loaded: not known yet, and asked for again */
  count: number | null;
}

export interface QueryModel {
  storeId: string;
  types: NodeTypeInfo[];
  /** the model sources, in load order: the colour set on one, or its position, decides its colour (see sourceColors) */
  sources: { id: string; name: string; type: SourceType; color: string | null }[];
  baseTypeId: string;
  hasAi: boolean;
  hasSemanticIndex: boolean;
  defaultSemanticRatio: number;
  defaultMinimumSimilarity: number;
}

export interface FacetValue {
  value: string | null; // null is the "no value" bucket
  value2: string | null; // set on a range bucket
  display: string;
  count: number;
  selected: boolean;
}

export interface Facet {
  propertyId: string;
  codeName: string;
  displayName: string;
  valueType: string;
  isRange: boolean;
  truncated: boolean;
  totalValues: number;
  values: FacetValue[];
}

export interface HitSummaryValue {
  codeName: string;
  value: string;
}

/** One run of a sampled text; `isMatch` is a word the search matched (FragmentSample on the server). */
export interface TextFragment {
  text: string;
  isMatch: boolean;
}

/** A text sampled around what the search matched (TextSample on the server), for rendering with the
 *  matches marked. The fragments join with nothing between them; the cut flags are the ellipses. */
export interface TextSample {
  fragments: TextFragment[];
  cutAtStart: boolean;
  cutAtEnd: boolean;
}

/** The value that says why a hit is in the result: which property held the searched words, and the
 *  text around them. Null when nothing literal matched - a semantic hit, or a match in the name. */
export interface HitSnippet {
  codeName: string;
  /** the sampled text as one string, ellipses and all */
  value: string;
  sample: TextSample;
}

export interface Hit {
  id: string;
  intId: number;
  typeId: string;
  typeName: string;
  name: string;
  /** the name with the searched words marked; null when the search did not match it */
  nameSample: TextSample | null;
  snippet: HitSnippet | null;
  address: string | null;
  createdUtc: string;
  changedUtc: string;
  summary: HitSummaryValue[];
  /** One value per column of the table view, in column order. Null unless the table was asked for. */
  cells: string[] | null;
  /** the values behind `cells`, keyed by column key; only sent when the request asked to edit */
  values?: Record<string, unknown> | null;
  /**
   * Never sent by the server: set on a row the page put at the head of the list because the search
   * text named the node by its id (see idLookup.ts), rather than because the search found it.
   */
  idMatch?: boolean;
}

/** A column of the table view. `key` is a property id, or a "__"-prefixed name for a node's own fields. */
export interface Column {
  key: string;
  name: string;
  type: string;
  /** Whether the result can be ordered by it: a list, a document or an array has no single key to sort on. */
  sortable: boolean;
  /**
   * What a cell of it is edited with in the table's edit mode, or null when it is not a cell anyone
   * types into - a list, a coordinate, a file, a relation, a reference, an embedded document. Those
   * are edited in the form beside the table, where each has a control of its own.
   */
  editor: EditorKind | null;
  /** the members of an enum column, for the cell's select */
  options: { value: number; label: string }[] | null;
  /** the legal values of a text column, for the cell's select (an empty value is always allowed) */
  choices?: string[] | null;
}

export interface SearchResult {
  typeId: string;
  typeName: string;
  total: number;
  sourceCount: number;
  page: number;
  pageSize: number;
  durationMs: number;
  query: string;
  facets: Facet[];
  columns: Column[] | null;
  hits: Hit[];
  /**
   * False when a sort was asked for and the result could not be given in that order. Filtering by a
   * facet is a set intersection and the set that comes out of one is in id order, so a selection and
   * a sort cannot both hold - the selection wins and the table says the order is not in force.
   */
  sortApplied: boolean;
}

/** A facet selection as it is posted back: the tokens of the buckets that are on. */
export interface FacetSelection {
  propertyId: string;
  values: { value: string | null; value2: string | null }[];
}

/**
 * How the words in the search box are matched. `wildcard` is what the box has always done: every
 * word is read as a prefix, so a half typed word still finds something ("cor" finds "cork").
 * `fuzzy` lets a word be misspelled by an edit or two, and `exact` wants the word as written.
 * A word somebody marks themselves - "cork*", "cork~" - is left alone whatever this says.
 */
export type SearchMatch = "wildcard" | "fuzzy" | "exact";
export type PropertyScope = "type" | "subtypes";

/**
 * What every view of a query searches for, and how: the text with its two options, the semantic
 * knobs and the facet selection. The list, the table, the summaries, the picture, the map and the
 * cloud are all the same search shown differently, so they send the same fields and this is where
 * those fields are said once.
 */
export interface SearchTerms {
  text: string;
  semanticRatio: number | null;
  minimumSimilarity: number | null;
  /** How each word is matched; see SearchMatch. */
  match: SearchMatch;
  /** true finds the nodes holding ANY of the words; false wants every one of them (the default). */
  anyWord: boolean;
  selections: FacetSelection[];
}

export interface SearchRequest extends SearchTerms {
  /** ask for the values behind the cells as well, so the table can be typed into */
  edit?: boolean;
  storeId: string;
  typeId: string | null;
  expanded: string[];
  page: number;
  pageSize: number;
  /** Asks for a value per column on every hit. Costs a read per cell, so only the table view sets it. */
  table: boolean;
  /**
   * Asks for the facet buckets. Counting them is the expensive half of the query, so the rail says
   * whether anyone is going to read them. A selection still filters when this is false.
   */
  facets: boolean;
  /** Which properties the query sees: the selected type's own, or (the default) its subtypes' too. */
  propertyScope?: PropertyScope;
  /**
   * The key of the column the hits are sorted by - a property id, or "__created" / "__changed" for
   * the node's own dates - or null for the store's own order.
   */
  sortBy: string | null;
  sortDescending: boolean;
  /** The columns wanted, by key and in order; null is the type's own set of them. Read only with `table`. */
  columns: string[] | null;
  /** The csv export only: how many rows the file is to hold, from `page`; 0 or unset for as many as there are. */
  csvRows?: number;
  /**
   * Set by the views that draw the result rather than list it - the pivot, the groups, the visual
   * pivot, the map, the word cloud. They read the total and the facets and no hit, so the server
   * leaves the page unread: a page is a node read per row, and one set to "All" is a hundred
   * thousand of them, read into the node cache for rows nothing is going to draw.
   */
  summary?: boolean;
}

/** A column the table view can be told to show: a node field or a property of the type. */
export interface SelectColumn extends Column {
  /** The type that declares it when inherited; null for the type's own properties and the node fields. */
  declaredBy: string | null;
}

export function fetchColumns(storeId: string, typeId: string | null): Promise<{ typeId: string; typeName: string; columns: SelectColumn[] }> {
  return send("query.columns", { storeId, typeId });
}

/** How many rows the csv export covers before it stops; the server's own cap, repeated for the UI. */
export const csvRowLimit = 1_000_000;

/**
 * The largest page of hits the server will build, and so what "all rows" on the page size list asks
 * for. A result bigger than this is still reachable - it is paged, in pages of this size.
 */
export const maxPageRows = 100_000;

export type EditorKind =
  | "text"
  | "code"
  | "integer"
  | "number"
  | "bool"
  | "enum"
  | "enumList"
  | "stringList"
  | "guid"
  | "guidList"
  | "datetime"
  | "datetimeoffset"
  | "timespan"
  | "geo"
  | "file"
  | "password"
  | "reference"
  | "references"
  | "relation"
  | "embedded"
  | "binary"
  | "vector"
  | "unsupported";

export interface NodeRef {
  id: string;
  name: string;
  typeName: string | null;
}

export interface TypeRef {
  id: string;
  name: string;
}

export type FileKind = "Unknown" | "Document" | "Image" | "Video" | "Audio" | "Meta";

export interface FileValueView {
  name: string;
  size: number;
  contentType: string;
  width: number;
  height: number;
  fileId: string;
  storageId: string;
  /** What the file is, which is what decides whether it can be shown at all. */
  fileType: FileKind;
  /** The detailed format ("Png", "Mp4", "Svg", ...), as the store reads it off the file name. */
  format: string;
  /** The property path the file sits at: the token the media route reads the bytes back from. */
  path: string;
  /** The file's own hash, short. Only in the url, so replacing a file cannot show the old one. */
  version: string;
}

export interface GeoValue {
  latitude: number;
  longitude: number;
}

/** What a password property shows: whether there is a password and how it is kept, never the password. */
export interface PasswordView {
  isSet: boolean;
  storage: string | null;
}

/** What the form posts for a password property: a new password and how to keep it, or its removal. */
export type PasswordChange = { set: string; storage: string } | { clear: true };

export interface InnerNodeView {
  id: string;
  typeId: string;
  typeName: string;
  /** `file` is set on the values that are files, and is what a preview of one is built from. */
  values: { codeName: string; value: string; file: FileValueView | null }[];
  /** the same fields the node form is built from, for the inner node's own editable properties */
  fields: PropertyView[];
}

export interface PropertyView {
  id: string;
  name: string;
  type: string; // PropertyType
  declaredBy: string | null;
  /** the type that declares the property: what the link beside a field opens in the model editor */
  ownerTypeId: string;
  notes: string[];
  editor: EditorKind;
  readOnly: boolean;
  value: unknown;
  options: { value: number; label: string }[] | null;
  /** the legal values of a text property, edited with a select (an empty value is always allowed) */
  choices?: string[] | null;
  targets: NodeRef[] | null;
  targetTypes: TypeRef[] | null;
  /** the most inner nodes an embedded property may hold; 1 for a single embedded node */
  maxCount?: number | null;
  isMany: boolean | null;
  multiline: boolean | null;
  language: string | null;
  maxLength: number | null;
  min: number | null;
  max: number | null;
  pattern: string | null;
  info: string | null;
  /** the index marks, shown as icons wherever a property is listed */
  indexed: boolean;
  wordIndex: boolean;
  semanticIndex: boolean;
  unique: boolean;
}

export interface NodeView {
  id: string;
  intId: number;
  typeId: string;
  typeName: string;
  fullName: string;
  name: string;
  address: string | null;
  createdUtc: string;
  changedUtc: string;
  /** the revision the form reads and writes; null for a node without revisions */
  revisionId: string | null;
  revisionType: string | null;
  cultureCode: string | null;
  properties: PropertyView[];
}

// ---- revisions and cultures ----

export type RevisionType =
  | "Published"
  | "PublishOverride"
  | "Archived"
  | "Binned"
  | "Preliminary"
  | "AwaitingPublicationApproval"
  | "AwaitingArchiveApproval"
  | "AwaitingDeleteApproval";

export interface RevisionView {
  /** null for the one version of a node without revisions */
  revisionId: string | null;
  type: RevisionType;
  cultureId: string | null;
  cultureCode: string | null;
  cultureName: string | null;
  name: string;
  changedUtc: string;
  releaseUtc: string | null;
  expireUtc: string | null;
  /** published, released and not expired: what readers of its culture read */
  live: boolean;
}

export interface CultureView {
  id: string;
  code: string;
  name: string;
  nativeName: string | null;
}

export interface RevisionsView {
  enabled: boolean;
  /** users, groups, collections and cultures are one version always */
  mayHaveRevisions: boolean;
  /** the type's hints for an editing interface (NoRevisions, NoCultures); the store refuses nothing by them */
  noRevisions: boolean;
  noCultures: boolean;
  /** whether the data model has the culture type (ISystemCulture), without which a database has no cultures */
  culturesAvailable: boolean;
  /** the revision a read that names none gets */
  picked: string | null;
  revisions: RevisionView[];
  cultures: CultureView[];
}

export function fetchRevisions(storeId: string, id: string): Promise<RevisionsView> {
  return send<RevisionsView>("query.revisions", { storeId, id });
}

export type RevisionAction = "enable" | "disable" | "create" | "publish" | "type" | "culture" | "nodeCulture" | "delete";

/** One change to a node's revisions. cultureCode: null keeps the source's culture (create), "" is none. Answers the revision to have open after. */
export function revisionAction(
  storeId: string,
  id: string,
  action: RevisionAction,
  options: { revisionId?: string | null; type?: RevisionType; cultureCode?: string | null } = {},
): Promise<{ revisionId: string | null }> {
  return send("query.revisionAction", { storeId, id, action, ...options });
}

export function addCulture(storeId: string, code: string): Promise<CultureView> {
  return send<CultureView>("query.addCulture", { storeId, code });
}

// ---- the node's meta and history (the other two tabs of the editor) ----

/** A guid with what it stands for, when that can be found: a group, a user, a culture, a collection. */
export interface IdView {
  value: string | null;
  name: string | null;
}

/**
 * An access guid as stored, plus what actually applies: the node's own value, else the type's
 * default, else the database's - the same order the query filter resolves it in.
 */
export interface AccessView extends IdView {
  effective: string | null;
  effectiveName: string | null;
  effectiveSource: "node" | "type" | "collection" | "database" | "none";
}

export interface NodeMetaView {
  id: string;
  intId: number;
  typeName: string | null;
  name: string;
  address: string | null;
  autoAddress: boolean;
  createdUtc: string;
  changedUtc: string;
  /** False when the node carries no meta at all (every value at its default), which is the common case. */
  stored: boolean;
  hasRevisions: boolean;
  revisionId: string | null;
  revisionType: string;
  revisionKey: number;
  culture: IdView;
  collection: IdView;
  readAccess: AccessView;
  editViewAccess: AccessView;
  editAccess: AccessView;
  publishAccess: AccessView;
  deleted: boolean;
  createdBy: IdView;
  changedBy: IdView;
  releaseUtc: string | null;
  expireUtc: string | null;
}

/** The meta values that can be written here; the names are the store's own. */
export type MetaKey = "CollectionId" | "ReadAccess" | "EditAccess" | "EditViewAccess" | "PublishAccess" | "Deleted" | "ReleaseUtc" | "ExpireUtc";

export function fetchNodeMeta(storeId: string, id: string, revisionId?: string | null): Promise<NodeMetaView> {
  return send<NodeMetaView>("query.nodeMeta", { storeId, id, revisionId });
}

/** Writes the meta values that changed: guids as text (empty or null = unspecified), dates as ISO text in UTC (null = none). */
export function saveNodeMeta(storeId: string, id: string, values: Partial<Record<MetaKey, string | boolean | null>>, revisionId?: string | null): Promise<{ changed: number }> {
  return send<{ changed: number }>("query.saveMeta", { storeId, id, values, revisionId });
}

export interface VersionValue {
  name: string;
  type: string | null;
  value: string;
  /** The property it is, when the model still has one; null for a property the model has dropped. */
  propertyId: string | null;
  /** The file this version held on the property, when it held one - the old file, downloadable. */
  file: { name: string; size: number; contentType: string } | null;
}

export interface VersionChange {
  name: string;
  from: string;
  to: string;
}

/**
 * One version of a node. The first row is the current version; `changes` is what differs from the
 * next older row, and is null on the oldest reachable version, which has nothing to compare with.
 */
export interface VersionRow {
  current: boolean;
  timestamp: string | null;
  utc: string;
  /** The log file the version was read from; null on the current version. */
  source: string | null;
  typeName: string;
  name: string;
  values: VersionValue[];
  changes: VersionChange[] | null;
}

export interface NodeHistory {
  rows: VersionRow[];
  /** Older versions found (the rows less the current one). */
  count: number;
  /** As many were found as were asked for, so there may be more behind them. */
  mayHaveMore: boolean;
}

export function fetchNodeVersions(storeId: string, id: string, maxCount = 50, revisionId?: string | null): Promise<NodeHistory> {
  return send<NodeHistory>("query.nodeVersions", { storeId, id, maxCount, revisionId });
}

/**
 * Writes an older version's values back onto the node, as a new version. An ordinary write, not a
 * rewind: the restore appears in the history above what it replaced, so it can itself be undone.
 * `timestamp` is the row's own, as text - it is UTC ticks, past what a javascript number holds.
 */
export function restoreNodeVersion(storeId: string, id: string, timestamp: string, maxCount = 50, revisionId?: string | null): Promise<{ changed: number }> {
  return send<{ changed: number }>("query.restoreVersion", { storeId, id, timestamp, maxCount, revisionId });
}

/**
 * Where the file an older version held is served, as a download. Usually still there: replacing a
 * file leaves the old one in the store, and only removing one deletes it - a file that has gone
 * answers 404 with what happened rather than saving something broken.
 */
export function versionFileUrl(storeId: string, id: string, timestamp: string, propertyId: string, maxCount = 50, revisionId?: string | null): string {
  const query = new URLSearchParams({ storeId, id, t: timestamp, p: propertyId, max: String(maxCount) });
  if (revisionId) query.set("r", revisionId);
  return `${adminBase}/ui/version-file?${query}`;
}

// ---- putting a file on a file property ----

/** Where an upload for a file property is staged, and what a broken transfer costs there. */
export interface FileUploadTarget {
  /** the storage the slices are appended to; see uploadStaged in server/files.ts */
  ioId: string;
  /**
   * Whether a slice lost mid-flight is repaired in place and the transfer carries on. Where it is
   * false (append-only blob storage) the upload still slices and still reports progress, but a
   * broken connection costs the whole file rather than one slice.
   */
  resumable: boolean;
}

export function fileUploadTarget(storeId: string, propertyId: string): Promise<FileUploadTarget> {
  return send<FileUploadTarget>("query.fileTarget", { storeId, propertyId });
}

/**
 * Hands a staged upload to the file store and puts it on the property. This is a write of its own,
 * not part of the form's Save: the bytes have to reach the store before there is a value to save.
 * Answers the new file as the form shows it.
 */
export function commitNodeFile(
  storeId: string,
  id: string,
  propertyId: string,
  uploadId: string,
  fileName: string,
  size: number,
  revisionId?: string | null,
): Promise<FileValueView> {
  return send<FileValueView>("query.fileCommit", { storeId, id, propertyId, uploadId, fileName, size, revisionId });
}

/**
 * Takes the file off the property and deletes it from the file store. Unlike replacing one - which
 * leaves the old file for the storage page's redundant-file sweep - this deletes the bytes, so the
 * form asks before calling it.
 */
export function clearNodeFile(storeId: string, id: string, propertyId: string, revisionId?: string | null): Promise<{ cleared: boolean }> {
  return send<{ cleared: boolean }>("query.fileClear", { storeId, id, propertyId, revisionId });
}

// ---- the pivot view: the same search, summarized as groups x measures ----

/** A property of the queried type as the pivot builder sees it: what it can be used for. */
export interface PivotProperty {
  id: string;
  name: string;
  type: string; // PropertyType
  /** Can be a row or column grouping (indexed and facetable; relations that opted in). */
  groupable: boolean;
  /** Can carry a distinct count (an indexed scalar). */
  aggregatable: boolean;
  /** Can be summed and averaged. */
  numeric: boolean;
  /** A date: the grouping can be by calendar interval. */
  isDate: boolean;
  /** A position (GeoCoordinate): what the map view places the nodes by. It can neither group nor aggregate. */
  geo: boolean;
  /** Text whose words this database can count: what the word cloud reads. Not every text index can. */
  words: boolean;
  /** About how long counting those words would take, in ms, leaning towards slow - what decides whether the cloud counts unasked or waits for a click. 0 when it cannot count. */
  wordsCostMs: number;
  /** The type that declares it, when inherited. */
  declaredBy: string | null;
}

export interface PivotModel {
  typeId: string;
  typeName: string;
  properties: PivotProperty[];
}

export type PivotFunction = "Count" | "CountDistinct" | "Sum" | "Average" | "Min" | "Max";

/** One grouping level. `mode` is auto | values | ranges, or a calendar interval (year … hour) on a date. */
export interface PivotLevelSpec {
  propertyId: string;
  mode: string;
}

export interface PivotMeasureSpec {
  function: PivotFunction;
  /** Null for Count, which needs no property. */
  propertyId: string | null;
}

/** Options applied to every level of one axis. */
export interface PivotAxisOptions {
  /** Keep the first N groups (after sorting); 0 = all. */
  maxGroups: number;
  /** A measure name, or "Count"; null keeps the natural bucket order. */
  sortByMeasure: string | null;
  descending: boolean;
  /** Collect the trimmed groups into one "(other)" group. */
  otherGroup: boolean;
  /** A "(none)" group for the nodes without a value. */
  includeMissing: boolean;
}

export interface PivotRequest extends SearchTerms {
  storeId: string;
  typeId: string | null;
  rows: PivotLevelSpec[];
  columns: PivotLevelSpec[];
  measures: PivotMeasureSpec[];
  rowOptions: PivotAxisOptions;
  columnOptions: PivotAxisOptions;
  subTotals: boolean;
  rowPage: number;
  rowPageSize: number;
}

export interface PivotLevel {
  propertyId: string;
  codeName: string;
  valueType: string;
  isRange: boolean;
  interval: string;
}

/**
 * A group on an axis: one label per level. `values`/`values2` are the facet selection tokens of the
 * buckets (see the note at the top of this file), so a cell can be turned into the search that
 * shows the nodes behind it. Null in `values` is the "(none)" bucket - or the "(other)" group, which
 * `isOther` marks and which no selection can express.
 */
export interface PivotGroup {
  labels: string[];
  values: (string | null)[];
  values2: (string | null)[];
  count: number;
  isOther: boolean;
  depth: number;
}

export interface PivotAxis {
  levels: PivotLevel[];
  groups: PivotGroup[];
  totalGroupCount: number;
  pageIndex: number;
  pageSize: number;
}

/** The aggregates of one cell; `values` is aligned with the result's measures, null = undefined. */
export interface PivotCell {
  row: number;
  column: number;
  count: number;
  values: (number | null)[];
}

export interface PivotMeasure {
  name: string;
  function: PivotFunction;
  propertyName: string | null;
}

export interface PivotSubTotal {
  group: PivotGroup;
  /** Aligned with the other axis' groups; null = empty. */
  cells: (PivotCell | null)[];
  total: PivotCell;
}

export interface PivotResult {
  typeId: string;
  typeName: string;
  query: string;
  durationMs: number;
  sourceCount: number;
  /** The cell limit was hit and the row axis cut short. */
  capped: boolean;
  measures: PivotMeasure[];
  rows: PivotAxis;
  columns: PivotAxis;
  /** Sparse: a row/column pair with no nodes has no cell. */
  cells: PivotCell[];
  rowTotals: PivotCell[];
  columnTotals: PivotCell[];
  grandTotal: PivotCell;
  rowSubTotals: PivotSubTotal[];
  columnSubTotals: PivotSubTotal[];
}

// ---- the group-by view: the same search, one row per group ----

export interface GroupByRequest extends SearchTerms {
  storeId: string;
  typeId: string | null;
  /** The key properties, in order; `mode` is values | ranges, or a calendar interval on a date. */
  keys: PivotLevelSpec[];
  /** The aggregates beyond the count, which every row has. */
  measures: PivotMeasureSpec[];
  /** A group for the nodes without a value for a key (the SQL null group). */
  includeMissing: boolean;
  /** "Count", a measure name, or null for the keys' natural order. */
  sortBy: string | null;
  descending: boolean;
  page: number;
  pageSize: number;
}

export interface GroupByKey {
  propertyId: string;
  codeName: string;
  valueType: string;
  isRange: boolean;
  interval: string;
}

/** One group: a label and a selection token per key (see PivotGroup for the token rules), its count and its measures. */
export interface GroupByRow {
  labels: string[];
  values: (string | null)[];
  values2: (string | null)[];
  count: number;
  isMissing: boolean;
  measures: (number | null)[];
}

export interface GroupByResult {
  typeId: string;
  typeName: string;
  query: string;
  durationMs: number;
  sourceCount: number;
  keys: GroupByKey[];
  measures: PivotMeasure[];
  rows: GroupByRow[];
  totalRows: number;
  page: number;
  pageSize: number;
}

export function runGroupBy(request: GroupByRequest, signal?: AbortSignal): Promise<GroupByResult> {
  return send<GroupByResult>("query.groupBy", request, signal);
}

// ---- the visual pivot: every node of the result as a card, grouped by its values ----

export interface VisualRequest extends SearchTerms {
  storeId: string;
  typeId: string | null;
  /** The properties the picture is grouped by (colour, bars); `mode` is auto | values | ranges. */
  properties: PivotLevelSpec[];
  /** How many cards at most; 0 is the server's own ceiling. */
  maxCards?: number;
  /** The property the cards are laid out in the order of; null keeps the result's own order. */
  sortBy?: string | null;
  sortDescending?: boolean;
}

/** One value (or range) of a grouping property; `value`/`value2` are selection tokens (see the top of this file). */
export interface VisualGroup {
  label: string;
  value: string | null;
  value2: string | null;
  count: number;
}

/** The groups of one property, and which of them each card is in. */
export interface VisualProperty {
  propertyId: string;
  name: string;
  valueType: string;
  isRange: boolean;
  groups: VisualGroup[];
  /** One uint16 per card, little-endian, base64: the index into `groups`, or 0xFFFF for a card in none of them. */
  assignment: string;
  /** How many cards are in none of the groups sent (the property had more values than groups are kept). */
  unassigned: number;
}

export interface VisualResult {
  typeId: string;
  typeName: string;
  /** How many nodes the search found. */
  total: number;
  /** How many of them are in the picture: the first `count` of the result, all of them unless it is capped. */
  count: number;
  durationMs: number;
  query: string;
  /** One int32 per card, little-endian, base64: the node's int id, in result order. */
  ids: string;
  /**
   * The cards in the order of the sort property, as int32 positions into `ids`, base64; null when
   * no sort was asked for or the property cannot be sorted on (then the result's order stands).
   */
  order: string | null;
  properties: VisualProperty[];
}

export function runVisual(request: VisualRequest, signal?: AbortSignal): Promise<VisualResult> {
  return send<VisualResult>("query.visual", request, signal);
}

// ---- the map view: the nodes of the result as points on the world ----

export interface MapRequest extends SearchTerms {
  storeId: string;
  typeId: string | null;
  /** The geo coordinate property the points are placed by. */
  propertyId: string;
  /** The properties the points are coloured by, grouped as the visual pivot's cards are. */
  properties: PivotLevelSpec[];
  /** How many points at most; 0 is the server's own ceiling. */
  maxPoints?: number;
}

export interface MapResult {
  typeId: string;
  typeName: string;
  /** The position property the points were placed by. */
  propertyName: string;
  /** How many nodes the search found. */
  total: number;
  /** How many of them this map looked at: all of them unless the result is larger than the ceiling. */
  read: number;
  /** And how many of those had a position - the points that are actually on the map. */
  count: number;
  durationMs: number;
  query: string;
  /** One int32 per point, little-endian, base64: the node's int id. */
  ids: string;
  /** Two int32 per point, little-endian, base64: latitude then longitude, at ten million to the degree. */
  coordinates: string;
  /** Same shape as the visual pivot's, over the points rather than the whole result. */
  properties: VisualProperty[];
}

export function runMap(request: MapRequest, signal?: AbortSignal): Promise<MapResult> {
  return send<MapResult>("query.map", request, signal);
}

// ---- the word cloud: the words the result set is written with ----

export interface CloudRequest extends SearchTerms {
  storeId: string;
  typeId: string | null;
  /** The text property whose word index the words are read from. */
  propertyId: string;
  /** How many words at most; 0 is the server's own default. */
  maxWords?: number;
  /** A word held by fewer nodes than this is left out. */
  minDocuments?: number;
  /** A word shorter than this is left out; the index has its own minimum, this only raises it. */
  minWordLength?: number;
  /** Words to leave out whatever their count. */
  ignore?: string[];
  /** Leave out the words that are nothing but digits. */
  excludeNumbers?: boolean;
}

export interface CloudWord {
  word: string;
  /** How many nodes of the result hold it. */
  documents: number;
  /** How many times in all, repeats within a node counted. */
  occurrences: number;
  /** How many nodes hold it in the whole index - what tells a word common here from a word common everywhere. */
  documentsInIndex: number;
}

export interface CloudResult {
  typeId: string;
  typeName: string;
  /** The text property the words were read from. */
  propertyName: string;
  /** How many nodes the words were counted over. */
  total: number;
  durationMs: number;
  query: string;
  /** How many distinct words the result holds in all, against the few the cloud draws. */
  distinctWords: number;
  /** How many documents the whole index holds - the N of an inverse document frequency. */
  indexDocuments: number;
  /** How much work the count was, in postings looked at. */
  postingsEvaluated: number;
  /** Whether the count ran out of budget, leaving part of the index uncounted. */
  truncated: boolean;
  /** The commonest words, commonest first. */
  words: CloudWord[];
}

export function runCloud(request: CloudRequest, signal?: AbortSignal): Promise<CloudResult> {
  return send<CloudResult>("query.cloud", request, signal);
}

/* Nothing here turns an id into a guid to make a selection any more: the page selects by the id the
   store addresses a node with, which is the id a hit carries and a card is drawn with, and the guids
   are read with the handful of nodes a form actually opens (see fetchNodes, which takes either). */

/**
 * The ids of the nodes a query matches: the search as the page has it, without paging, answering
 * with the int id and the guid of each. `take` bounds how many come back - a few hundred for the
 * sample a form is built from - and without one it is the whole result. `total` is what the search
 * found, `count` what came back. The same byte format as fetchNodeGuids, and for the same reason.
 *
 * Selecting a whole result does NOT go through here: a selection of a million nodes is kept as the
 * query itself (see saveAll and deleteAll), and this is only for the handful a form has to read.
 */
export async function fetchAllIds(request: SearchRequest, take = 0): Promise<{ intIds: Int32Array; guids: string[]; total: number }> {
  const answer = await send<{ count: number; total: number; intIds: string; guids: string }>("query.selectAll", { ...request, page: 0, pageSize: take });
  const intBytes = bytesOf(answer.intIds);
  return { intIds: new Int32Array(intBytes.buffer, intBytes.byteOffset, answer.count), guids: guidsOf(bytesOf(answer.guids), answer.count), total: answer.total };
}

/** What a selection turned out to hold in common for one property (see fetchCommon). */
export interface CommonProperty {
  id: string;
  /** the nodes read do not all hold the same thing here */
  mixed: boolean;
  /** the property is not on every selected node's type, so the form does not show it */
  missing: boolean;
  /** a couple of the distinct values found, in the shape a PropertyView's value takes */
  values: unknown[];
}

/** How far a survey got, and what it found (see fetchCommon). */
export interface CommonSurvey {
  /** how many nodes were actually read and compared */
  read: number;
  /** how many are selected altogether */
  total: number;
  /** it stopped because every property had been caught differing, not because it ran out of room */
  settled: boolean;
  durationMs: number;
  properties: CommonProperty[];
}

/**
 * What a selection of nodes holds in COMMON: per property, whether the nodes disagree about it and
 * a couple of the values found. The form is built from the first few hundred nodes (see fetchNodes)
 * but "they all have this value" is a claim about the whole selection, so it is asked of as much of
 * the selection as can be read - the server stops as soon as every property has been caught
 * differing, and otherwise at `take` nodes, saying which in `read`.
 *
 * Only the verdict comes back, never the nodes: a hundred thousand node forms is six hundred
 * megabytes of json for an answer that fits in a line per property. A selection of a whole result
 * is asked about as the SEARCH, so nothing is resolved in the browser at all.
 */
export function fetchCommon(
  storeId: string,
  target: { ids: string[] | readonly number[] } | { search: SearchRequest },
  take: number,
): Promise<CommonSurvey> {
  if ("search" in target) return send<CommonSurvey>("query.common", { storeId, search: target.search, take });
  const ids = target.ids;
  return send<CommonSurvey>("query.common", isInts(ids) ? { storeId, intIds: base64Of(intBytesOf(ids)), take } : { storeId, ids, take });
}

/**
 * The same write as saveNodes, to every node a QUERY matches rather than to a list of ids: the
 * search travels, the ids are resolved on the server and never come back. What a selection of a
 * million nodes is saved through.
 */
export function saveAll(
  storeId: string,
  search: SearchRequest,
  values: Record<string, unknown>,
  relations: Record<string, string[]> = {},
): Promise<{ changed: number }> {
  return send<{ changed: number }>("query.saveAll", { storeId, search, values, relations });
}

/** And the same delete, to every node a query matches. The search carries the store it belongs to. */
export function deleteAll(search: SearchRequest): Promise<{ deleted: number }> {
  return send<{ deleted: number }>("query.deleteAll", search);
}

/** Bytes as base64, in chunks: a whole megabyte of arguments at once is more than apply takes. */
export function base64Of(bytes: Uint8Array): string {
  let text = "";
  const chunk = 0x8000;
  for (let i = 0; i < bytes.length; i += chunk) text += String.fromCharCode(...bytes.subarray(i, i + chunk));
  return btoa(text);
}

const hex: string[] = Array.from({ length: 256 }, (_, i) => i.toString(16).padStart(2, "0"));

/**
 * Guids out of the sixteen bytes each, as .NET writes them (Guid.TryWriteBytes): the first three
 * fields little-endian, the last eight bytes in order. Written out by hand rather than by
 * formatting, since this runs over as many nodes as a rectangle caught.
 */
function guidsOf(bytes: Uint8Array, count: number): string[] {
  const out = new Array<string>(count);
  for (let i = 0; i < count; i++) {
    const b = i * 16;
    out[i] =
      hex[bytes[b + 3]] + hex[bytes[b + 2]] + hex[bytes[b + 1]] + hex[bytes[b]] + "-" +
      hex[bytes[b + 5]] + hex[bytes[b + 4]] + "-" +
      hex[bytes[b + 7]] + hex[bytes[b + 6]] + "-" +
      hex[bytes[b + 8]] + hex[bytes[b + 9]] + "-" +
      hex[bytes[b + 10]] + hex[bytes[b + 11]] + hex[bytes[b + 12]] + hex[bytes[b + 13]] + hex[bytes[b + 14]] + hex[bytes[b + 15]];
  }
  return out;
}

/** What a card shows when it is wide enough to be read: the node's display name and where its picture is. */
export interface CardInfo {
  id: number;
  name: string;
  /** The id of the file property holding the node's picture: the first image the store can convert; null for none. */
  image: string | null;
  /** The file's version (its hash), so a picture can be kept for as long as the file is the same. */
  version: string | null;
  /** The original picture's size in pixels; 0 until the store has read the file's metadata. */
  width: number;
  height: number;
}

/** One picture to fetch: a card's whole picture, or with `tile` a part of it (x, y, size as fractions of the picture; width in pixels). */
export interface CardImageItem {
  id: number;
  p: string;
  tile?: { x: number; y: number; size: number; width: number };
}

/** The names and picture properties of the cards on screen, by their int ids (up to a thousand). A node that is gone is left out. */
export function fetchCards(storeId: string, ids: number[]): Promise<{ cards: CardInfo[] }> {
  return send<{ cards: CardInfo[] }>("query.cards", { storeId, ids });
}

/**
 * The pictures of a batch of cards at one width (a level the server knows), streamed back as
 * records in the order they come ready: `onRecord` is called for each with the node id, a status -
 * 0 the picture follows, 1 it is still being converted (ask again later), 2 there is none, 3 a tile
 * could not be made - the encoded bytes, and for a tile the part of the picture it shows (x0, y0,
 * x1, y1 as fractions). Resolves when the response has ended; rejects if it failed as a whole.
 */
export async function streamCardImages(
  storeId: string,
  level: number,
  items: CardImageItem[],
  onRecord: (id: number, status: number, bytes: Uint8Array, region: Float32Array | null) => void,
  signal?: AbortSignal,
): Promise<void> {
  const response = await fetch(`${adminBase}/ui/card-images`, {
    method: "POST",
    headers: { "content-type": "application/json" },
    body: JSON.stringify({ storeId, level, items }),
    signal,
  });
  if (!response.ok) {
    let message = `The pictures could not be fetched (HTTP ${response.status}).`;
    try {
      const body = await response.json();
      if (typeof body?.error === "string") message = body.error;
    } catch {
      // not json, keep the default message
    }
    throw new Error(message);
  }
  await readCardImages(response, onRecord);
}

/**
 * The records of a card pictures response, handed to `onRecord` as they arrive: the admin UI's route
 * above and an endpoint's facet search (explorer/facetSource.ts) write the same stream.
 */
export async function readCardImages(response: Response, onRecord: (id: number, status: number, bytes: Uint8Array, region: Float32Array | null) => void): Promise<void> {
  // records: int32 id, uint8 status, uint8 flags, int32 length, [4 float32 of region when flags bit 0], bytes -
  // parsed as the chunks come in
  const headerSize = 10;
  let buffer = new Uint8Array(64 * 1024);
  let end = 0; // bytes held
  let start = 0; // the first byte not yet consumed
  const consume = () => {
    while (end - start >= headerSize) {
      const view = new DataView(buffer.buffer, buffer.byteOffset + start, headerSize);
      const length = view.getInt32(6, true);
      if (length < 0) throw new Error("A picture record is malformed.");
      const flags = view.getUint8(5);
      const regionSize = (flags & 1) !== 0 ? 16 : 0;
      if (end - start < headerSize + regionSize + length) return;
      const id = view.getInt32(0, true);
      const status = view.getUint8(4);
      let region: Float32Array | null = null;
      if (regionSize > 0) {
        const r = new DataView(buffer.buffer, buffer.byteOffset + start + headerSize, 16);
        region = new Float32Array([r.getFloat32(0, true), r.getFloat32(4, true), r.getFloat32(8, true), r.getFloat32(12, true)]);
      }
      const at = start + headerSize + regionSize;
      const bytes = buffer.slice(at, at + length);
      start = at + length;
      onRecord(id, status, bytes, region);
    }
  };
  const append = (chunk: Uint8Array) => {
    if (start > 0 && start === end) {
      start = 0;
      end = 0;
    }
    if (end + chunk.length > buffer.length) {
      // room for what is held plus the chunk, dropping what has been consumed
      const held = end - start;
      let size = buffer.length;
      while (size < held + chunk.length) size *= 2;
      const next = new Uint8Array(size);
      next.set(buffer.subarray(start, end), 0);
      buffer = next;
      end = held;
      start = 0;
    }
    buffer.set(chunk, end);
    end += chunk.length;
  };
  if (!response.body) {
    append(new Uint8Array(await response.arrayBuffer()));
    consume();
    return;
  }
  const reader = response.body.getReader();
  for (;;) {
    const { done, value } = await reader.read();
    if (done) break;
    if (value) {
      append(value);
      consume();
    }
  }
  consume();
}

/** Base64 as sent by System.Text.Json for a byte[], back to bytes. */
export function bytesOf(base64: string): Uint8Array {
  const text = atob(base64);
  const bytes = new Uint8Array(text.length);
  for (let i = 0; i < text.length; i++) bytes[i] = text.charCodeAt(i);
  return bytes;
}

export function fetchPivotModel(storeId: string, typeId: string | null, propertyScope?: PropertyScope): Promise<PivotModel> {
  return send<PivotModel>("query.pivotModel", { storeId, typeId, propertyScope });
}

export function runPivot(request: PivotRequest, signal?: AbortSignal): Promise<PivotResult> {
  return send<PivotResult>("query.pivot", request, signal);
}

export function fetchQueryModel(storeId: string): Promise<QueryModel> {
  return send<QueryModel>("query.model", { storeId });
}

/** What a slow query may be waiting for: read without the database's lock, so it answers while queries wait. */
export interface QueryWait {
  /** queries and reads waiting for the database's lock right now */
  readersWaiting: number;
  writersWaiting: number;
  /** what the database is busy with besides answering queries: a transaction, a flush, a rewrite… */
  busy: { category: string; description: string | null; progress: number | null }[];
}

// the signal stops the query on the server too (see send): what the Query page's Stop button uses
export function runSearch(request: SearchRequest, signal?: AbortSignal): Promise<SearchResult> {
  return send<SearchResult>("query.search", request, signal);
}

export function fetchNode(storeId: string, id: string, revisionId?: string | null): Promise<NodeView> {
  return send<NodeView>("query.node", { storeId, id, revisionId });
}

/**
 * Several nodes as forms, for editing a selection together - by guid, or by the internal id a
 * selection made on this page holds. A node that is gone is left out rather than failing the lot.
 */
export function fetchNodes(storeId: string, ids: string[] | readonly number[]): Promise<NodeView[]> {
  return send<NodeView[]>("query.nodes", isInts(ids) ? { storeId, intIds: base64Of(intBytesOf(ids)) } : { storeId, ids });
}

/** Whether a list of ids is internal ids rather than guids; an empty list is neither and goes as guids. */
function isInts(ids: string[] | readonly number[]): ids is readonly number[] {
  return ids.length > 0 && typeof ids[0] === "number";
}

/** Internal ids as the int32 little-endian bytes the server reads them from. */
function intBytesOf(ids: readonly number[]): Uint8Array {
  const array = ids instanceof Int32Array ? ids : Int32Array.from(ids);
  return new Uint8Array(array.buffer, array.byteOffset, array.length * 4);
}

/**
 * Saves the fields that changed. `values` is keyed by property id and holds the property's own
 * shape (a null clears the property back to its model default); `relations` is keyed by relation
 * property id and holds the complete list of related node ids - the server writes the difference.
 */
export function saveNode(
  storeId: string,
  id: string,
  values: Record<string, unknown>,
  relations: Record<string, string[]> = {},
  revisionId?: string | null,
): Promise<{ changed: number }> {
  return send<{ changed: number }>("query.save", { storeId, id, values, relations, revisionId });
}

/**
 * The same fields written to several nodes, in one transaction: every node takes the change or none
 * does. `changed` counts the writes over all of them.
 */
export function saveNodes(storeId: string, ids: string[] | readonly number[], values: Record<string, unknown>, relations: Record<string, string[]> = {}): Promise<{ changed: number }> {
  if (isInts(ids)) return send<{ changed: number }>("query.saveMany", { storeId, intIds: base64Of(intBytesOf(ids)), values, relations });
  return send<{ changed: number }>("query.saveMany", { storeId, ids, values, relations });
}

/** Makes a node of a type, with its defaults, and hands it back as a reference to it. */
export function createNode(storeId: string, typeId: string): Promise<NodeRef> {
  return send("query.create", { storeId, typeId });
}

/** Deletes a node. What points at it is cleared with it; a revert window is the only way back. */
export function deleteNode(storeId: string, id: string): Promise<{ deleted: boolean }> {
  return send("query.delete", { storeId, id });
}

/** Deletes several nodes in one transaction: all of them, or none if one is already gone. */
export function deleteNodes(storeId: string, ids: string[] | readonly number[]): Promise<{ deleted: number }> {
  if (isInts(ids)) return send<{ deleted: number }>("query.deleteMany", { storeId, intIds: base64Of(intBytesOf(ids)) });
  return send("query.deleteMany", { storeId, ids });
}

/**
 * Writes the whole inner node list of an embedded property. Adding, removing, editing and reordering
 * are one write: the list is a document inside the node and is replaced as one.
 */
export function saveEmbedded(
  storeId: string,
  id: string,
  propertyId: string,
  nodes: { id: string | null; typeId: string; values: Record<string, unknown> }[],
  revisionId?: string | null,
): Promise<{ count: number }> {
  return send("query.saveEmbedded", { storeId, id, propertyId, nodes, revisionId });
}

export function lookupNodes(storeId: string, typeIds: string[], text: string, take = 20): Promise<NodeRef[]> {
  return send<NodeRef[]>("query.lookup", { storeId, typeIds, text, take });
}

/**
 * Where the bytes of a file property are served (a url rather than a command, so an <img> or a
 * <video> can point straight at it; the login cookie authenticates it like everything else).
 *
 * Without a size the file is served as it was uploaded. With one it is an image adjusted to fit
 * inside it - and for a video, a frame taken out of it, which is how a clip gets a picture at all.
 * The conversion may not be done: the answer then carries the store's status image and the header
 * `X-Relatude-Ready: 0`, and asking again is what waits for it.
 */
export function mediaUrl(storeId: string, file: FileValueView, size?: { width?: number; height?: number }): string {
  const query = new URLSearchParams({ storeId, p: file.path, v: file.version });
  if (!size) query.set("original", "true");
  if (size?.width) query.set("w", String(Math.round(size.width)));
  if (size?.height) query.set("h", String(Math.round(size.height)));
  return `${adminBase}/ui/media?${query}`;
}

/**
 * Downloads the whole result set - not just the page on screen - as a csv file, one column per
 * property. A file download rather than a command: it has its own route so the rows can be streamed
 * and the browser can save them straight to disk.
 */
export async function exportCsv(request: SearchRequest): Promise<void> {
  const response = await fetch(`${adminBase}/ui/query-csv`, {
    method: "POST",
    headers: { "content-type": "application/json" },
    body: JSON.stringify(request),
  });
  if (!response.ok) {
    let message = `The export failed (HTTP ${response.status}).`;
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
    link.download = filenameOf(response.headers.get("content-disposition")) ?? "query.csv";
    link.click();
  } finally {
    URL.revokeObjectURL(url);
  }
}

function filenameOf(contentDisposition: string | null): string | null {
  const match = contentDisposition?.match(/filename="([^"]+)"/);
  return match ? match[1] : null;
}
