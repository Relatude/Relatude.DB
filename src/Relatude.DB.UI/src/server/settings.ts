import { send } from "./channel";

/** How the field is rendered, decided on the server from the setting's CLR type. */
export type SettingEditor = "text" | "number" | "integer" | "toggle" | "choice" | "color";

/** When a change starts to matter. Shown on the field so a save is never mistaken for an effect. */
export type SettingApplies = "live" | "reopen" | "restart";

export interface SettingChoice {
  value: string;
  label: string;
  hint?: string | null;
}

/**
 * A condition on a sibling field, holding while the sibling has one of these values - compared
 * without regard to case or surrounding spaces, "" standing for no value. Paths are full, already
 * prefixed.
 */
export interface SettingVisibility {
  path: string;
  values: string[];
  /** a further condition that must hold as well */
  and?: SettingVisibility | null;
}

/** Somewhere to read more about a setting, for a choice that needs more than its help text gives. */
export interface SettingLink {
  url: string;
  text: string;
}

/**
 * Asked in a dialog when the field is changed to `value` from a saved value that is anything else:
 * what will happen, and optionally the steps of another way to do it.
 */
export interface SettingConfirmation {
  value: string;
  title: string;
  text: string;
  stepsIntro?: string | null;
  steps?: string[] | null;
  note?: string | null;
  confirmLabel: string;
}

export interface SettingView {
  path: string;
  label: string;
  /** The inline explanation of what this setting does. */
  help: string;
  /** A page worth reading before choosing, shown under the help text. */
  link?: SettingLink | null;
  /** Asked before the field takes a value whose cost the field does not show. */
  confirm?: SettingConfirmation | null;
  unit?: string | null;
  placeholder?: string | null;
  /** Names a runtime list in `pickers` to choose from instead of typing a value. */
  picker?: string | null;
  /** Offers a button that fills the field with a freshly made value; "guid" is the one kind so far. */
  generate?: string | null;
  /** Shows the field only while this holds, for one whose relevance depends on another field. */
  visibleWhen?: SettingVisibility | null;
  /** Hides the field while this holds: a service URL the built-in provider does not need. */
  hiddenWhen?: SettingVisibility | null;
  /**
   * Only with `picker`: the list applies only while this holds, and the field is plain text
   * otherwise - the models the Relatude AI service publishes mean nothing to any other provider.
   */
  pickerWhen?: SettingVisibility | null;
  secret: boolean;
  readOnly: boolean;
  applies: SettingApplies;
  editor: SettingEditor;
  /** The value may be cleared; a required setting falls back to its zero value instead. */
  optional: boolean;
  choices?: SettingChoice[] | null;
  /**
   * The choices are suggestions, not the legal values: the field stays free text with the list one
   * click away. Set from `Suggestions` on the setting's catalog entry.
   */
  allowCustom: boolean;
  /** null for secrets, which are never sent back to the browser. */
  value: unknown;
  default: unknown;
  hasValue: boolean;
  isDefault: boolean;
  /** Decided by the configuration section, so it cannot be edited here. */
  overridden: boolean;
  configuredValue: unknown;
  /** Set by the application's code (OnServerSettingsInit and its kind) at every start: locked too. */
  codeSet: boolean;
  /** Saved in relatude.db.overrides.json - changed here - rather than coming from relatude.db.json. */
  inOverrides: boolean;
  /** What the project's file gives the setting, where something else decides it or it was changed here; null for secrets. */
  fileValue: unknown;
  fileHasValue: boolean;
  /** the entry of the overrides file it is in; null when it was not changed here */
  entry?: SettingEntry | null;
  /** what was saved here under a value decided elsewhere; null for secrets */
  savedHere?: unknown;
  /** said beside the setting while this installation's overrides file holds it: one every installation should agree on */
  warning?: string | null;
}

/** An entry of the overrides file: what is saved to the project or undone as one. */
export interface SettingEntry {
  /** the entry's own path, as the move and discard commands take it */
  path: string;
  label: string;
  /** it holds more than the setting: an object the project lacks is saved whole, and so is an element added here */
  wider: boolean;
  added: boolean;
  /** why one press does not save it to the project: it holds a secret, configuration decides it, or it usually stays here */
  stays: "secret" | "configured" | "usual" | null;
  undoBlocked: string | null;
}

/** What a save put in the project's file, and what it left here. */
export interface SavedEntries {
  file: string;
  moved: SettingEntry[];
  here: SettingEntry[];
}

/** One element of an editable collection: a storage provider, a file store. */
export interface SettingListItem {
  id: string;
  /** the element's own fields, on paths that address it by id */
  settings: SettingView[];
  /** what points at this element, in plain words */
  usedBy: string[];
  removable: boolean;
  /** the uses that stand in the way of removing it */
  blocking: string[];
  /** what removing it costs beyond the settings file, when that is not visible from here */
  removeWarning?: string | null;
  /** added here: relatude.db.overrides.json holds it, relatude.db.json does not */
  addedHere: boolean;
  entry?: SettingEntry | null;
}

export interface SettingList {
  path: string;
  /** what one element is called: "storage provider" */
  itemName: string;
  /** the field naming an element in its header */
  labelField: string;
  emptyHelp: string;
  /** configuration supplied part of this list, so it cannot be edited here */
  locked: boolean;
  /** elements removed here that relatude.db.json still has, by name */
  removedHere: string[];
  items: SettingListItem[];
}

export interface SettingGroup {
  id: string;
  title: string;
  help?: string | null;
  settings: SettingView[];
  /** set when the group edits a collection rather than a fixed set of settings */
  list?: SettingList | null;
}

/** A top level entry in the settings navigation. `icon` is a name the UI maps to a glyph. */
export interface SettingSection {
  id: string;
  title: string;
  icon: string;
  groups: SettingGroup[];
}

export interface SettingsPage {
  /** "custom" for the tab of a set of settings the application registers */
  scope: "server" | "database" | "custom";
  storeId?: string;
  title: string;
  /** custom scope only: the set's file key, whether it is the server's or each database's, and what it is for */
  customKey?: string;
  customScope?: "server" | "database";
  description?: string | null;
  /** database scope only */
  state?: string;
  isOpen?: boolean;
  settingsFile: string;
  /** the configuration section that may override these settings, when one is configured */
  configSection?: string | null;
  /**
   * where the changes made here are saved; null when they go straight into relatude.db.json. `error`
   * says the file could not be read at start: nothing in it is in force and saves are refused.
   */
  overrides?: {
    file: string;
    count: number;
    error?: string | null;
    /** the application runs on a developer's computer: the project's files are the ones to commit */
    development: boolean;
    /** the project's file has comments, which a change saved there takes away */
    comments: boolean;
  } | null;
  /** the secrets relatude.db.json itself holds; null when it holds none, or the settings do not come from a file */
  secretsInFile?: SecretsInFile | null;
  sections: SettingSection[];
  pickers: Record<string, SettingChoice[] | undefined>;
}

/**
 * The secrets relatude.db.json holds - a file usually committed to source control - for the warning at
 * the top of the settings pages. Never their values. `items` are this page's; `elsewhere` names the
 * other pages the file holds secrets for, since it is one file and one fix.
 */
export interface SecretsInFile {
  /** Relatude.Settings/relatude.db.json, as the page names it */
  file: string;
  /** the configuration section the server reads, the place to move them to; null when it reads none */
  configSection?: string | null;
  items: SecretInFile[];
  elsewhere: SecretsElsewhere[];
}

export interface SecretInFile {
  /** the setting's path on this page */
  path: string;
  label: string;
  sectionId: string;
  groupId: string;
  /** "Security › Relatude.License", or the list and the element: "IO providers › Archive" */
  where: string;
  /** why the file's copy is not used, when it is not - then deleting it from the file is the whole fix */
  unused?: string | null;
  /** the configuration key to keep it under instead; null when the server reads no configuration section */
  configKey?: string | null;
  /** keys to set beside it, so configuration matches its list elements by id rather than by position */
  configIds: { key: string; value: string }[];
}

export interface SecretsElsewhere {
  scope: "server" | "database";
  storeId?: string | null;
  /** "the server", or 'database "Main"' */
  title: string;
  count: number;
  /** where a link to that page lands: its first secret */
  path: string;
  sectionId: string;
  groupId: string;
  /** false for a database the file has and this server does not */
  canOpen: boolean;
}

/**
 * The warning on its own, for a page other than the settings pages: the account page asks for the API
 * key's. `paths` narrows the page's own secrets to those settings; the file's others are named as other
 * pages'. Null when the file holds none, or the settings do not come from a file.
 */
export function fetchSecretsInFile(storeId: string | null, paths?: string[]): Promise<SecretsInFile | null> {
  return send<SecretsInFile | null>("settings.secrets", { storeId, paths: paths ?? null });
}

export interface SettingsSaveResult {
  changed: string[];
  rejected: { path: string; reason: string }[];
  reopened: boolean;
  /** null when saves go straight to the project's file */
  entries: SavedEntries | null;
  settings: SettingsPage;
}

export type SettingValues = Record<string, unknown>;

export function fetchServerSettings(): Promise<SettingsPage> {
  return send<SettingsPage>("settings.server");
}

/** With toProject, what was saved is moved into the project's file at once, but for what stays here. */
export function saveServerSettings(values: SettingValues, toProject = false): Promise<SettingsSaveResult> {
  return send<SettingsSaveResult>("settings.serverSave", { values, toProject });
}

export function fetchDatabaseSettings(storeId: string): Promise<SettingsPage> {
  return send<SettingsPage>("settings.db", { storeId });
}

/**
 * The models the configured AI service publishes, for the two model fields in the AI group. Asked
 * for on its own rather than with the page: it follows the provider type as it is edited rather
 * than as it was saved, and a service that cannot be reached must not hold up the settings page.
 *
 * A provider type that publishes no list answers with two empty lists rather than an error, which
 * is what leaves those fields as the plain text boxes a vendor's own model name needs. `error` is
 * set when the service was asked and could not answer; the fields still work.
 */
export interface AiModelChoices {
  embeddings: SettingChoice[];
  completions: SettingChoice[];
  error?: string | null;
}

export function fetchAiModels(typeName: string, serviceUrl: string): Promise<AiModelChoices> {
  return send<AiModelChoices>("settings.aiModels", { typeName, serviceUrl });
}

export function saveDatabaseSettings(storeId: string, values: SettingValues, reopen: boolean, toProject = false): Promise<SettingsSaveResult> {
  return send<SettingsSaveResult>("settings.dbSave", { storeId, values, reopen, toProject });
}

/** Adding and removing write straight through: a collection's shape is not something to stage. */
export interface ListChangeResult {
  added?: string;
  removed?: string;
  rejected?: { path: string; reason: string }[];
  settings: SettingsPage;
}

export function addListItem(storeId: string, path: string, values?: SettingValues): Promise<ListChangeResult> {
  return send<ListChangeResult>("settings.dbListAdd", { storeId, path, values: values ?? null });
}

export function removeListItem(storeId: string, path: string, id: string): Promise<ListChangeResult> {
  return send<ListChangeResult>("settings.dbListRemove", { storeId, path, id });
}

// ---- custom settings: the sets the application registers, each on a tab of its own ----

/** The tab of the custom settings `key`: the server's, or those of the database `storeId` for a set per database. */
export function fetchCustomSettings(key: string, storeId: string | null): Promise<SettingsPage> {
  return send<SettingsPage>("settings.custom", { key, storeId });
}

export function saveCustomSettings(key: string, storeId: string | null, values: SettingValues, toProject = false): Promise<SettingsSaveResult> {
  return send<SettingsSaveResult>("settings.customSave", { key, storeId, values, toProject });
}

export function addCustomListItem(key: string, storeId: string | null, path: string, values?: SettingValues): Promise<ListChangeResult> {
  return send<ListChangeResult>("settings.customListAdd", { key, storeId, path, values: values ?? null });
}

export function removeCustomListItem(key: string, storeId: string | null, path: string, id: string): Promise<ListChangeResult> {
  return send<ListChangeResult>("settings.customListRemove", { key, storeId, path, id });
}

/**
 * What was changed here in one set of custom settings, and saving it to the project or undoing it: the
 * same three calls as relatude.db.overrides.json has, for the set's own two files.
 */
export function customOverridesApi(key: string, storeId: string | null): OverridesApi {
  return {
    fetch: () => send<OverridesView>("settings.customOverrides", { key, storeId }),
    move: (paths) => send<MoveOverridesResult>("settings.customOverridesMove", { key, storeId, paths }),
    discard: (paths) => send<DiscardOverridesResult>("settings.customOverridesDiscard", { key, storeId, paths }),
    entryId: (path) => "custom|" + key + "|" + (storeId ?? "-") + "|" + path,
  };
}

// ---- relatude.db.overrides.json ----

/** One thing relatude.db.overrides.json changes: a setting, or a list element added or removed here. */
export interface OverrideEntry {
  path: string;
  kind: "value" | "added" | "removed";
  label: string;
  /** the section and group the setting is shown under */
  where?: string | null;
  secret: boolean;
  /** the value saved here; null for secrets and for elements */
  value: unknown;
  hasValue: boolean;
  /** what relatude.db.json has instead */
  fileValue: unknown;
  fileHasValue: boolean;
  summary?: string | null;
  canMove: boolean;
  /** why it cannot be moved: configuration decides it */
  moveBlocked?: string | null;
  canDiscard: boolean;
  discardBlocked?: string | null;
}

export interface OverrideGroup {
  scope: "server" | "database" | "custom";
  storeId?: string | null;
  title: string;
  entries: OverrideEntry[];
}

export interface OverridesView {
  /** false when the server writes the admin UI's changes straight into relatude.db.json */
  enabled: boolean;
  file: string | null;
  /** the file could not be read when the server started: nothing in it is in force, nothing can be saved */
  error?: string | null;
  settingsFile: string;
  configSection?: string | null;
  count: number;
  groups: OverrideGroup[];
}

export function fetchOverrides(): Promise<OverridesView> {
  return send<OverridesView>("settings.overrides");
}

export interface MoveOverridesResult {
  moved: string[];
  overrides: OverridesView;
}

export interface DiscardOverridesResult {
  discarded: string[];
  rejected: { path: string; reason: string }[];
  overrides: OverridesView;
}

/** Moves entries into relatude.db.json; what the configuration section decides stays where it is. */
export function moveOverrides(paths: string[]): Promise<MoveOverridesResult> {
  return send<MoveOverridesResult>("settings.overridesMove", { paths });
}

/** Drops entries, putting back what relatude.db.json says. */
export function discardOverrides(paths: string[]): Promise<DiscardOverridesResult> {
  return send<DiscardOverridesResult>("settings.overridesDiscard", { paths });
}

/** An installation's overrides file and the project's file under it, as the pages read and change them. */
export interface OverridesApi {
  fetch: () => Promise<OverridesView>;
  move: (paths: string[]) => Promise<MoveOverridesResult>;
  discard: (paths: string[]) => Promise<DiscardOverridesResult>;
  /** the id the changes dialog (settings.overridesExport) lists an entry of the file by, from its path */
  entryId: (path: string) => string;
}

/** relatude.db.overrides.json and relatude.db.json: the server's and every database's own settings. */
export const serverOverridesApi: OverridesApi = { fetch: fetchOverrides, move: moveOverrides, discard: discardOverrides, entryId: (path) => "settings|" + path };
