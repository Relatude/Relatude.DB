import { IconLock } from "@tabler/icons-react";
import type { ReactNode } from "react";
import { sourceLabels, type SourceKind } from "../origin";

export type { SourceKind };

/**
 * Where a value comes from, said the same way on every page that shows one - settings, the data model,
 * custom logs, GraphQL endpoints, schedules (see origin.ts for what the words mean). This is the word alone,
 * for where there is nothing to open; OriginTag is the one that opens what is known of the value.
 */
export function SourceTag({ kind, title, label, small, removes }: { kind: SourceKind; title?: string; label?: string; small?: boolean; removes?: boolean }) {
  return (
    // prefixed: a bare "settings" class is the settings page's own root, whose height and flex the tag took on
    <span className={tagClass(kind, small, removes)} title={title}>
      <TagText kind={kind}>{label ?? sourceLabels[kind]}</TagText>
    </span>
  );
}

export function tagClass(kind: SourceKind, small?: boolean, removes?: boolean): string {
  return "source-tag source-" + kind + (small ? " small" : "") + (removes ? " removes" : "");
}

export function TagText({ kind, children }: { kind: SourceKind; children: ReactNode }) {
  return (
    <>
      {(kind === "appsettings" || kind === "code") && <IconLock size={11} stroke={2} />}
      {children}
    </>
  );
}

/** Something the project has, taken away on this installation. */
export function RemovedTag({ title, small }: { title?: string; small?: boolean }) {
  return <SourceTag kind="data" removes small={small} label="removed here" title={title} />;
}
