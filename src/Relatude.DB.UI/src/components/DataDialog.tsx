import type { ReactNode } from "react";
import { SourceTag } from "./SourceTag";

// What the changes dialog (ChangesDialog) and the pages share: one side of a value, a count in words and
// the deployed-copy warning.

/** One side of an entry's values: what the project has, or what was changed here. */
export function DataValue({ side, children }: { side: "settings" | "data"; children: ReactNode }) {
  return (
    <span className="overrides-value">
      <SourceTag kind={side} small />{" "}
      <code>{children}</code>
    </span>
  );
}

export function count(n: number, one: string, many?: string): string {
  return `${n} ${n === 1 ? one : (many ?? one + "s")}`;
}

/** What is asked before the project's files of a deployed application are written to. */
export function deployedCopyWarning(environment: string): string {
  return `This application runs as ${environment}, so its project's files are most likely a deployed copy. The next deployment replaces them, and what is written into them now is lost.`;
}
