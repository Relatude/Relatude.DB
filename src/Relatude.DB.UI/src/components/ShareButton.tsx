import { IconFileImport } from "@tabler/icons-react";

/**
 * How much was changed on this installation in what a page is about: the settings pages, the databases
 * list, what Activity records, the data model, log definitions and GraphQL endpoints. It looks the same
 * everywhere, at the top right of the module it belongs to, and opens the one dialog of what was changed
 * here (ChangesDialog, openChanges in changes.ts) on that module's branch.
 *
 * It is a count and no more: most of it is meant to stay here, such as a memory budget.
 */
export function ShareButton({
  count,
  error,
  title,
  onClick,
  disabled,
  className,
}: {
  /** null while it is being read */
  count: number | null;
  error?: string | null;
  /** what is kept where, for this module */
  title: string;
  onClick: () => void;
  disabled?: boolean;
  className?: string;
}) {
  const label = error ? "Changed here: not read" : count === null ? "Changed here: …" : count > 0 ? `Changed here: ${count}` : "Nothing changed here";
  return (
    <button
      className={"share-button" + (error ? " error" : count === 0 ? " none" : "") + (className ? " " + className : "")}
      title={error ? "It could not be read: " + error : title}
      onClick={onClick}
      disabled={disabled}
    >
      <IconFileImport size={15} stroke={1.8} className="share-button-icon" />
      {label}
    </button>
  );
}
