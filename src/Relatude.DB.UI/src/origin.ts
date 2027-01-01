// Where a value comes from, layer by layer, and what can be done about it: what the tag beside a value says
// (SourceTag) and what the panel it opens shows (OriginPanel). Worked out here, with no JSX, so it can be tested.
//
// There are two places a change can be. The project: the files in Relatude.Settings, in source control and
// deployed to every installation. Changed here: the overrides files in the data folder, what the admin UI
// saved on this installation, which win over the project's and stay when a new version is deployed.

import type { SavedEntries, SettingApplies, SettingEntry, SettingView } from "./server/settings";

/** default: built in. settings: the project's files. data: changed here. The last two are decided elsewhere, at every start. */
export type SourceKind = "default" | "settings" | "data" | "appsettings" | "code";

export const sourceLabels: Record<SourceKind, string> = {
  default: "built in",
  settings: "project",
  data: "changed here",
  appsettings: "locked by appsettings",
  code: "locked by code",
};

export interface OriginLine {
  kind: SourceKind;
  /** "Changed here", "The code says" */
  label: string;
  /** null where there is no one value to show: a log's definition */
  value: string | null;
  /** the file, or what decides it */
  where?: string | null;
}

export interface OriginAction {
  label: string;
  note?: string;
}

export interface Origin {
  kind: SourceKind;
  /** what the tag says */
  label: string;
  /** the project has it, and it is taken away here */
  removed?: boolean;
  /** each layer that has the value, the one in use first */
  lines: OriginLine[];
  /** fill: puts the project's value in the field, to be saved with the rest. discard: done at once, asked first */
  undo: (OriginAction & { how: "fill" | "discard" }) | null;
  toProject: OriginAction | null;
  note: string | null;
}

/** The files a page's values come from. */
export interface OriginPlace {
  settingsFile: string;
  /** null when what is saved goes straight to the project's file */
  dataFile: string | null;
  configSection: string | null;
  /** the code that sets a setting locked by code */
  codeHook: string;
  /** the application runs on a developer's computer, so the project's files are the ones to commit */
  development: boolean;
}

const staysNote = "A change saved here stays on this installation.";
const isSet = (v: unknown) => v !== undefined && v !== null && v !== "";
const same = (a: unknown, b: unknown) => (!isSet(a) && !isSet(b)) || JSON.stringify(a) === JSON.stringify(b);

export function displayValue(value: unknown): string {
  if (!isSet(value)) return "not set";
  return typeof value === "string" ? value : JSON.stringify(value);
}

/** "Undo, use 5": what it goes back to, where that says something and fits a button. */
function goingBack(action: string, to: string): string {
  return to === "not set" || to === "" || to.length > 30 ? action : `${action}, use ${to}`;
}

function projectWhere(place: OriginPlace): string {
  return place.development ? place.settingsFile : place.settingsFile + ", deployed with the application";
}

/** What is asked before something with a name of its own is undone. */
export function undoQuestion(origin: Origin, name: string): string {
  const label = origin.undo?.label ?? "Undo";
  return label !== "Undo" ? label + "?" : `Undo ${origin.label === "added here" ? "adding" : "the change of"} ${name}?`;
}

// ---- a setting ----

type OriginSetting = Pick<
  SettingView,
  "value" | "default" | "isDefault" | "secret" | "hasValue" | "readOnly" | "overridden" | "configuredValue" | "codeSet" | "fileValue" | "fileHasValue" | "savedHere" | "entry"
>;

/** null for a setting only shown, which comes from none of them. */
export function settingOrigin(s: OriginSetting, place: OriginPlace, edited = false): Origin | null {
  const entry = s.entry ?? null;
  const locked = s.overridden || s.codeSet;
  const kind: SourceKind = s.overridden ? "appsettings" : s.codeSet ? "code" : entry && !(entry.added && s.isDefault) ? "data" : s.isDefault ? "default" : "settings";
  if (s.readOnly && !locked && kind !== "data") return null;
  const shown = (value: unknown, has: boolean) => (s.secret ? (has ? "a secret" : "not set") : displayValue(value));

  const lines: OriginLine[] = [];
  if (s.overridden) lines.push({ kind: "appsettings", label: "Appsettings", value: shown(s.configuredValue, true), where: `the ${place.configSection ?? "RelatudeDB"} section: appsettings, an environment variable or user secrets` });
  if (s.codeSet) lines.push({ kind: "code", label: "The code", value: shown(s.value, s.hasValue), where: place.codeHook });
  if (entry) lines.push({ kind: "data", label: entry.added ? "Added here" : "Changed here", value: shown(locked ? s.savedHere : s.value, locked ? true : s.hasValue), where: place.dataFile });
  // the file as read says the built-in value of everything it leaves out, so only another value is the project's
  const fileValue = kind === "settings" ? s.value : s.fileValue;
  const inProject = kind === "settings" ? true : s.secret ? s.fileHasValue : s.fileHasValue && !same(fileValue, s.default);
  if (inProject && !entry?.added) lines.push({ kind: "settings", label: "Project", value: shown(fileValue, true), where: projectWhere(place) });
  lines.push({ kind: "default", label: "Built in", value: shown(s.default, false) });

  const origin: Origin = { kind, label: kind === "data" && entry?.added ? "added here" : sourceLabels[kind], lines, undo: null, toProject: null, note: null };
  if (locked) origin.note = "It is set there at every start, so it cannot be changed on this page.";
  else if (kind === "data" && entry) {
    if (!entry.undoBlocked) {
      origin.undo =
        s.secret || entry.wider
          ? { how: "discard", ...entryUndo(entry) }
          : { how: "fill", label: goingBack("Undo", displayValue(s.fileValue)), note: "Undo fills in the field. Save afterwards." };
    }
    Object.assign(origin, entryToProject(entry, place, edited));
  } else origin.note = place.dataFile ? staysNote : `A change is saved in ${place.settingsFile}.`;
  return origin;
}

/** A list element added here: a storage provider, a zone. */
export function elementOrigin(entry: SettingEntry, place: OriginPlace): Origin {
  return {
    kind: "data",
    label: "added here",
    lines: [{ kind: "data", label: "Added here", value: null, where: place.dataFile }],
    undo: entry.undoBlocked ? null : { how: "discard", ...entryUndo(entry) },
    ...entryToProject(entry, place, false),
  };
}

function entryUndo(entry: SettingEntry): OriginAction {
  if (entry.added) return { label: entry.wider ? `Undo ${entry.label}` : "Undo", note: `Undo removes ${entry.wider ? "all of it" : "it"}, as it is only here.` };
  return entry.wider ? { label: `Undo ${entry.label}`, note: `Undo takes all of ${entry.label} back to what the project says.` } : { label: "Undo", note: "Undo goes back to what the project says." };
}

/** The Save to project of one entry, or why there is none. */
function entryToProject(entry: SettingEntry, place: OriginPlace, edited: boolean): Pick<Origin, "toProject" | "note"> {
  if (!place.development) return { toProject: null, note: "It stays when a new version is deployed." };
  if (entry.stays === "secret") {
    return { toProject: null, note: entry.wider ? `${entry.label} holds a secret, so it is not saved to the project from here.` : "Secrets are not saved to the project. Put it in user secrets, or in the environment of a server." };
  }
  if (entry.stays === "configured") return { toProject: null, note: null };
  if (edited) return { toProject: null, note: "Save the change before it can go to the project." };
  return {
    toProject: { label: entry.wider ? `Save ${entry.label} to the project` : "Save to project", note: entry.wider ? `Saving takes all of ${entry.label} along.` : undefined },
    note: entry.stays === "usual" ? "This usually stays here, as it fits one installation." : null,
  };
}

// ---- a log's or an endpoint's definition ----

export interface DefinitionPlace {
  source: "settings" | "data";
  /** how this installation's definition stands to the project's; none for one that comes from the project */
  change?: "added" | "changed" | "removed" | "same" | null;
  dataFile: string;
  settingsFile: string | null;
  development: boolean;
}

export function definitionOrigin(d: DefinitionPlace, what: "log" | "endpoint"): Origin {
  const place: OriginPlace = { settingsFile: d.settingsFile ?? "the project's files", dataFile: d.dataFile, configSection: null, codeHook: "", development: d.development };
  const project: OriginLine = { kind: "settings", label: "Project", value: null, where: projectWhere(place) };
  if (d.source === "settings") return { kind: "settings", label: sourceLabels.settings, lines: [project], undo: null, toProject: null, note: staysNote };
  const added = d.change === "added" || !d.settingsFile;
  const gone = what === "log" ? "Undo removes the log, as it is only here. What it recorded is kept." : "Undo removes the endpoint, as it is only here.";
  return {
    kind: "data",
    label: added ? "added here" : sourceLabels.data,
    lines: [{ kind: "data", label: added ? "Added here" : "Changed here", value: null, where: d.dataFile }, ...(added ? [] : [project])],
    undo: { how: "discard", label: "Undo", note: added ? gone : "Undo goes back to the project's definition." },
    toProject: d.development ? { label: "Save to project" } : null,
    note: d.development ? null : "It stays when a new version is deployed.",
  };
}

// ---- a schedule ----

export function scheduleOrigin(s: { addedHere: boolean; changedHere: string[]; entries: SettingEntry[] }, place: OriginPlace): Origin {
  const project: OriginLine = { kind: "settings", label: "Project", value: null, where: projectWhere(place) };
  if (s.entries.length === 0) return { kind: "settings", label: sourceLabels.settings, lines: [project], undo: null, toProject: null, note: staysNote };
  if (s.addedHere) return elementOrigin(s.entries[0], place);
  const changed = s.changedHere.join(", ");
  return {
    kind: "data",
    label: sourceLabels.data,
    lines: [{ kind: "data", label: "Changed here", value: changed, where: place.dataFile }, project],
    undo: { how: "discard", label: "Undo", note: `Undo takes ${changed} back to what the project says.` },
    toProject: place.development ? { label: "Save to project" } : null,
    note: place.development ? null : "It stays when a new version is deployed.",
  };
}

// ---- a model change: an attribute of a type, a property or a relation the database uses in place of what the code says ----

export interface ModelChange {
  /** what the draft uses; undefined when it says nothing of its own */
  value: unknown;
  /** what the project's datamodel.json says; undefined when nothing */
  settingsValue: unknown;
  /** the value without any change, and who says it: "The code says" */
  declared: string;
  says: string;
  /** the change is in the file already, not only in the draft */
  activated: boolean;
  show: (value: unknown) => string;
  settingsLocation: string;
  dataLocation: string;
  development: boolean;
}

/** null when neither file changes the attribute. */
export function modelOrigin(c: ModelChange): Origin | null {
  const changed = c.value !== undefined && c.value !== null;
  const inProject = c.settingsValue !== undefined && c.settingsValue !== null;
  if (!changed && !inProject) return null;
  const place: OriginPlace = { settingsFile: c.settingsLocation, dataFile: c.dataLocation, configSection: null, codeHook: "", development: c.development };
  const project: OriginLine = { kind: "settings", label: "Project", value: c.show(c.settingsValue), where: projectWhere(place) };
  const declared: OriginLine = { kind: "default", label: c.says, value: c.declared };
  if (changed && inProject && JSON.stringify(c.value) === JSON.stringify(c.settingsValue)) {
    return {
      kind: "settings",
      label: sourceLabels.settings,
      lines: [project, declared],
      undo: { how: "discard", label: goingBack("Remove here", c.declared), note: "For this installation alone. The project keeps it." },
      toProject: null,
      note: staysNote,
    };
  }
  const notYet = "Activate the model first. Then it can be saved to the project.";
  const toProject = c.development && c.activated ? { label: "Save to project" } : null;
  const note = !c.development ? "It stays when a new version is deployed." : c.activated ? null : notYet;
  if (!changed) {
    return {
      kind: "data",
      label: "removed here",
      removed: true,
      lines: [{ ...declared, kind: "data" }, project],
      undo: { how: "discard", label: goingBack("Undo", c.show(c.settingsValue)) },
      toProject,
      note,
    };
  }
  return {
    kind: "data",
    label: sourceLabels.data,
    lines: [{ kind: "data", label: "Changed here", value: c.show(c.value), where: c.dataLocation }, ...(inProject ? [project] : []), declared],
    undo: { how: "discard", label: goingBack("Undo", inProject ? c.show(c.settingsValue) : c.declared) },
    toProject,
    note,
  };
}

// ---- what a save says ----

export interface SaveReport {
  changed: number;
  reopened: boolean;
  applies: SettingApplies[];
  /** null when what is saved goes straight to the project's file */
  entries: SavedEntries | null;
  toProject: boolean;
  development: boolean;
}

const listed = (names: string[]) => (names.length < 2 ? names.join("") : names.slice(0, -1).join(", ") + " and " + names[names.length - 1]);

/** The line after a save, and the entries it offers to save to the project. */
export function describeSave(r: SaveReport): { text: string; offer: string[] } {
  if (r.changed === 0) return { text: "Nothing changed.", offer: [] };
  const saved = `${r.changed} ${r.changed === 1 ? "setting" : "settings"} saved`;
  const parts: string[] = [];
  let offer: string[] = [];
  const e = r.entries;
  if (!e) parts.push(saved + ".");
  else if (e.moved.length === 0 && e.here.length === 0) parts.push(saved + ", back to what the project says.");
  else if (!r.toProject) {
    offer = r.development ? e.here.filter((x) => x.stays === null).map((x) => x.path) : [];
    parts.push(offer.length > 0 ? saved + " here, not in the project yet." : saved + " here.");
  } else {
    parts.push(...projectSaid(e));
  }
  if (r.reopened) parts.push("The database was closed and reopened.");
  else if (r.applies.includes("restart")) parts.push("Some of it takes effect after the application restarts.");
  else if (r.applies.includes("reopen")) parts.push("Some of it takes effect when the database is next opened.");
  return { text: parts.join(" "), offer };
}

/** What went to the project, what to commit, and what stayed here and why. */
export function projectSaid(e: SavedEntries): string[] {
  const parts: string[] = [];
  const moved = e.moved.length;
  if (moved > 0) parts.push(`${moved} ${moved === 1 ? "change" : "changes"} saved to the project: commit ${e.file}.`);
  const whole = e.moved.filter((x) => x.wider).map((x) => x.label);
  if (whole.length > 0) parts.push(`All of ${listed(whole)} went along.`);
  const secrets = e.here.filter((x) => x.stays === "secret");
  if (secrets.length > 0) parts.push(`${secrets.length} ${secrets.length === 1 ? "secret stays" : "secrets stay"} here: put ${secrets.length === 1 ? "it" : "them"} in user secrets.`);
  const usual = e.here.filter((x) => x.stays === "usual").map((x) => x.label);
  if (usual.length > 0) parts.push(`${listed(usual)} usually ${usual.length === 1 ? "stays here, so it did" : "stay here, so they did"}.`);
  return parts;
}
