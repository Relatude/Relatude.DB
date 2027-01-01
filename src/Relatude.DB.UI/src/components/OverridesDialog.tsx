import { useCallback, useEffect, useState } from "react";
import { openChanges, useChangesVersion, useOnChangesMade } from "../changes";
import { serverOverridesApi, type OverrideEntry, type OverrideGroup, type OverridesApi, type OverridesView } from "../server/settings";
import { ShareButton } from "./ShareButton";

/** The part of relatude.db.overrides.json a page writes, and so counts and opens the changes dialog on. */
export interface OverridesScope {
  /** what the page is about: "Settings of MyDatabase" */
  title: string;
  /** the entries this page writes; everything when left out */
  filter?: (entry: OverrideEntry, group: OverrideGroup) => boolean;
}

function scopedGroups(view: OverridesView, scope?: OverridesScope): OverrideGroup[] {
  const filter = scope?.filter;
  if (!filter) return view.groups;
  return view.groups.map((g) => ({ ...g, entries: g.entries.filter((e) => filter(e, g)) })).filter((g) => g.entries.length > 0);
}

/** The path below a database's own settings, "" for the database itself; null for a server setting. */
export function databasePath(entry: OverrideEntry, group: OverrideGroup): string | null {
  if (group.scope !== "database") return null;
  const close = entry.path.indexOf("]");
  return close < 0 || close === entry.path.length - 1 ? "" : entry.path.slice(close + 2);
}

/**
 * The Changed here button of a page that writes relatude.db.overrides.json (or a set of custom settings'
 * own). It reads the file itself, so the count is this page's part of it, and opens the changes dialog
 * (ChangesDialog) on that part: its branch open and in sight, the rest closed beside it. changeKey is
 * anything that changes when the page has saved, which reads it again; so does anything saved to the
 * project or undone, which also calls onChanged.
 */
export function SettingsShareButton({
  scope,
  api = serverOverridesApi,
  changeKey,
  onChanged,
  className,
}: {
  scope: OverridesScope;
  /** the pair of files: relatude.db.overrides.json and relatude.db.json unless a set of custom settings names its own;
   *  keep it the same object from render to render, or the file is read at every one */
  api?: OverridesApi;
  changeKey?: unknown;
  onChanged?: () => void;
  className?: string;
}) {
  const [view, setView] = useState<OverridesView | null>(null);
  const [error, setError] = useState<string | null>(null);
  const changesVersion = useChangesVersion();
  const read = useCallback(() => {
    api
      .fetch()
      .then((v) => {
        setView(v);
        setError(null);
      })
      .catch((e) => setError(e instanceof Error ? e.message : String(e)));
  }, [api]);
  useEffect(read, [read, changeKey, changesVersion]);
  // the page reads again after anything was saved to the project or undone, wherever from
  useOnChangesMade(() => onChanged?.());
  // the server writes straight into the project's file: nothing is kept apart
  if (view && !view.enabled) return null;
  const groups = view ? scopedGroups(view, scope) : [];
  const count = view ? groups.reduce((n, g) => n + g.entries.length, 0) : null;
  return (
    <ShareButton
      className={className}
      count={count}
      error={error ?? view?.error ?? null}
      title={`What is saved on this page stays on this installation, in ${view?.file ?? "relatude.db.overrides.json"}. See it, save it to the project or undo it.`}
      onClick={() => {
        // the dialog lists entries by the ids of settings.overridesExport, which carry the paths of this file
        const ids = new Set(groups.flatMap((g) => g.entries.map((e) => api.entryId(e.path))));
        openChanges({
          focus: (entry) => ids.has(entry.id),
          focusTitle: scope.title,
        });
      }}
    />
  );
}
