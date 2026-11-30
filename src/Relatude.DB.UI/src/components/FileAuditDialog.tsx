import { useState } from "react";
import { IconAlertTriangle } from "@tabler/icons-react";
import { DialogTools } from "./DialogTools";

export interface FileAuditChoice {
  includeRecent: boolean;
  includeHistory: boolean;
}

interface Props {
  dbName: string;
  onCancel: () => void;
  onStart: (choice: FileAuditChoice) => void;
}

/** What the file check is to cover, asked before it starts. It only looks: deleting is asked about afterwards. */
export function FileAuditDialog(p: Props) {
  const [includeRecent, setIncludeRecent] = useState(false);
  const [includeHistory, setIncludeHistory] = useState(false);

  return (
    <div className="dialog-backdrop" onMouseDown={(e) => e.target === e.currentTarget && p.onCancel()}>
      <div
        className="dialog audit-dialog"
        role="dialog"
        aria-label="Missing and redundant files"
        onKeyDown={(e) => {
          if (e.key === "Escape") {
            e.preventDefault();
            p.onCancel();
          }
        }}
      >
        <h3>
          Missing and redundant files in {p.dbName}
          <DialogTools onClose={p.onCancel} closeTitle="Cancel" />
        </h3>
        <div className="dialog-body">
          Compares the database with the files in storage, and reports two things:
          <ul className="audit-list">
            <li>
              <b>Missing files</b> - the database expects a file, but it is not in storage.
            </li>
            <li>
              <b>Redundant files</b> - a file is in storage, but the database no longer uses it.
            </li>
          </ul>
          This only checks. Nothing is deleted unless you choose to afterwards.
        </div>
        <div className="dialog-choices audit-options">
          <label className={"dialog-choice audit-option" + (includeRecent ? " chosen" : "")}>
            <span>
              <input type="checkbox" checked={includeRecent} onChange={(e) => setIncludeRecent(e.target.checked)} /> Include files uploaded in the last 15 minutes
            </span>
            <span className="muted">
              Normally skipped, because a file that is still being uploaded is not linked to its node yet and would look redundant. Tick this only
              when nobody is uploading.
            </span>
          </label>
          <label className={"dialog-choice audit-option" + (includeHistory ? " chosen" : "")}>
            <span>
              <input type="checkbox" checked={includeHistory} onChange={(e) => setIncludeHistory(e.target.checked)} /> Include files in node history
            </span>
            <span className="muted">
              Older versions of a node can still use files that its current version does not. With this on, the report shows those history files
              apart from files nothing uses at all, and you choose which to delete. With it off, both count as redundant.
            </span>
          </label>
        </div>
        {includeHistory && (
          <div className="files-notice">
            <IconAlertTriangle size={15} stroke={1.8} />
            <span>
              <b>This is a much heavier check.</b> It reads every change ever saved from the database's log files, which can take a long time on a
              large database. The database stays in use meanwhile, and you can cancel the check at any time.
            </span>
          </div>
        )}
        <div className="dialog-row">
          <div className="header-spacer" />
          <button className="action-button dialog-confirm" onClick={() => p.onStart({ includeRecent, includeHistory })}>
            Start check
          </button>
          <button className="action-button" onClick={p.onCancel}>
            Cancel
          </button>
        </div>
      </div>
    </div>
  );
}
