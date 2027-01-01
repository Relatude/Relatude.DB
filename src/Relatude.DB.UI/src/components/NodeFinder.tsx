import { useEffect, useLayoutEffect, useMemo, useRef, useState, type KeyboardEvent, type ReactNode } from "react";
import { createPortal } from "react-dom";
import { IconCheck, IconCopy, IconSearch, IconX } from "@tabler/icons-react";
import { useLiveResult } from "../server/hooks";
import { builtInGroup, builtInGroups, emptyGuid, isGuid, listedGroups, nodeOfId, ownName, rememberNode, useNodeNames, useUserGroups, userGroupType } from "../server/nodeNames";
import { lookupNodes, type NodeRef } from "../server/query";
import { DialogTools } from "./DialogTools";
import { TypeGlyph } from "./TypeIcon";

// Choosing a node by finding it, for the settings that hold one by its id: the user groups of the
// data model's access settings and of a node's meta, the collection a node is in. While the database
// is open a node is shown by its name and found in a dialog; while it is closed there is nothing to
// look in, and the id is typed or pasted as it is.

/** What is looked for, as a person says it: "a user group", "user groups". */
export interface Wanted {
  typeIds: string[];
  one: string;
  many: string;
}
export const aUserGroup: Wanted = { typeIds: [userGroupType], one: "user group", many: "user groups" };

const shownAtOnce = 50; // the most the server answers

/** Finds a node of the types wanted, by its name, its text or its id, and hands it back. */
export function NodeFinderDialog({ storeId, wanted, value, onPick, onClose }: { storeId: string; wanted: Wanted; value: string | null; onPick: (id: string) => void; onClose: () => void }) {
  const [text, setText] = useState("");
  const [active, setActive] = useState(0);
  const listRef = useRef<HTMLDivElement>(null);
  const request = useMemo(() => ({ storeId, typeIds: wanted.typeIds, text }), [storeId, wanted, text]);
  const { result, loading, error } = useLiveResult(request, (r) => lookupNodes(r.storeId, r.typeIds, r.text, shownAtOnce));
  const found = result ?? [];
  const typed = text.trim();
  const at = Math.min(active, found.length - 1);

  // the keyboard goes back to where it was
  const [opener] = useState(() => document.activeElement);
  useEffect(() => () => (opener as HTMLElement | null)?.focus?.(), [opener]);

  useLayoutEffect(() => {
    listRef.current?.querySelector(".finder-row.active")?.scrollIntoView({ block: "nearest" });
  }, [at, result]);

  function pick(node: NodeRef) {
    rememberNode(storeId, node);
    onPick(node.id);
  }
  // the page behind has keys of its own, which are not for what is typed here
  function onKeyDown(e: KeyboardEvent) {
    e.stopPropagation();
    if (e.key === "Escape") onClose();
    else if (e.key === "ArrowDown") setActive(Math.min(found.length - 1, at + 1));
    else if (e.key === "ArrowUp") setActive(Math.max(0, at - 1));
    else if (e.key === "Enter" && (e.target as HTMLElement).tagName === "INPUT" && found[at] && !loading) pick(found[at]);
    else return;
    e.preventDefault();
  }

  return createPortal(
    <div className="dialog-backdrop" onKeyDown={onKeyDown}>
      <div className="dialog finder-dialog" role="dialog" aria-modal="true" aria-label={"Find a " + wanted.one}>
        <h3>
          Find a {wanted.one}
          <DialogTools onClose={onClose} />
        </h3>
        <div className="query-search">
          <IconSearch size={14} stroke={1.8} />
          <input
            className="text-input"
            value={text}
            placeholder="Name or id"
            aria-label={"Find a " + wanted.one + " by name or id"}
            spellCheck={false}
            autoFocus
            onChange={(e) => {
              setText(e.target.value);
              setActive(0);
            }}
          />
        </div>
        <div className="finder-list" ref={listRef}>
          {error && <div className="finder-said query-error">{error}</div>}
          {!error && result === null && <div className="finder-said">Looking…</div>}
          {!error && result !== null && found.length === 0 && !loading && (
            <div className="finder-said">
              {isGuid(typed) ? `No ${wanted.one} in this database has this id.` : typed ? `No ${wanted.one} here is called that.` : `This database has no ${wanted.many} yet.`}
              {isGuid(typed) && (
                <button className="link-button" onClick={() => onPick(typed.toLowerCase())}>
                  Use the id anyway
                </button>
              )}
            </div>
          )}
          {found.map((n, i) => (
            <button key={n.id} className={"finder-row" + (i === at ? " active" : "") + (n.id === value?.toLowerCase() ? " chosen" : "")} onClick={() => pick(n)} title={n.id}>
              <TypeGlyph icon={n.icon} kind="Interface" size={16} />
              <span className="finder-name">
                {n.name}
                {!!n.path?.length && <em>{n.path.join(" › ")}</em>}
              </span>
              <span className="finder-type">{n.typeName}</span>
              <code>{n.id.slice(0, 8)}</code>
            </button>
          ))}
        </div>
        <div className="dialog-row">
          <span className="muted">{found.length === shownAtOnce ? `The first ${shownAtOnce}. Type more of the name to find others.` : ""}</span>
          <div className="header-spacer" />
          <button className="action-button" onClick={onClose}>
            Cancel
          </button>
        </div>
      </div>
    </div>,
    document.fullscreenElement ?? document.body,
  );
}

/** Copies an id: it is not shown where its name is. */
function CopyId({ id }: { id: string }) {
  const [copied, setCopied] = useState(false);
  useEffect(() => {
    if (!copied) return;
    const timer = window.setTimeout(() => setCopied(false), 1500);
    return () => window.clearTimeout(timer);
  }, [copied]);
  return (
    <button className="icon-button" title={copied ? "Copied" : "Copy the id " + id} aria-label="Copy the id" onClick={() => void navigator.clipboard?.writeText(id).then(() => setCopied(true))}>
      {copied ? <IconCheck size={14} stroke={2} /> : <IconCopy size={14} stroke={1.8} />}
    </button>
  );
}

/** An id typed as it is, which is a value only once it is a whole one. */
function IdInput({ value, disabled, autoFocus, onChange }: { value: string; disabled: boolean; autoFocus?: boolean; onChange: (id: string) => void }) {
  const [text, setText] = useState<string | null>(null);
  const shown = text ?? value;
  return (
    <input
      className={"text-input finder-id" + (shown && !isGuid(shown.trim()) ? " invalid" : "")}
      type="text"
      value={shown}
      disabled={disabled}
      autoFocus={autoFocus}
      spellCheck={false}
      placeholder={emptyGuid}
      title="The database is closed, so its content cannot be searched. Type or paste the id."
      onChange={(e) => {
        setText(e.target.value);
        const id = e.target.value.trim();
        if (isGuid(id)) onChange(id);
      }}
      onBlur={() => setText(null)}
    />
  );
}

const findOption = "find";

/**
 * A user group: one of the three every database has, one of the database's own by its name, or one
 * found in the dialog where there are more than a list is good for.
 */
export function UserGroupField({ storeId, open, value, unsetLabel, disabled = false, onChange }: { storeId: string; open: boolean; value: string | null; unsetLabel: string; disabled?: boolean; onChange: (value: string | null) => void }) {
  useNodeNames();
  const groups = useUserGroups(storeId, open);
  const [finding, setFinding] = useState(false);
  const [byId, setById] = useState(false); // closed: "by its id" was chosen, and nothing is typed yet
  const id = value && value !== emptyGuid ? value.toLowerCase() : null;
  const known = builtInGroup(id);
  const own = id !== null && !known;
  const node = own && open ? nodeOfId(storeId, id) : undefined;
  const listed = groups ?? [];
  const typing = !open && (own || byId);

  return (
    <span className="finder-field">
      <span className="finder-field-row">
        <select
          className="select"
          value={typing ? findOption : id ?? ""}
          disabled={disabled}
          title={own ? id : undefined}
          onChange={(e) => {
            const chosen = e.target.value;
            setById(chosen === findOption);
            if (chosen !== findOption) onChange(chosen || null);
            else if (open) setFinding(true);
          }}
        >
          <option value="">{unsetLabel}</option>
          <optgroup label="In every database">
            {builtInGroups.map((g) => (
              <option key={g.id} value={g.id} title={g.hint}>
                {g.name}
              </option>
            ))}
          </optgroup>
          {open && (listed.length > 0 || own) && (
            <optgroup label="In this database">
              {listed.map((g) => (
                <option key={g.id} value={g.id.toLowerCase()}>
                  {ownName(g.name)}
                </option>
              ))}
              {own && !listed.some((g) => g.id.toLowerCase() === id) && <option value={id}>{node ? ownName(node.name) : id}</option>}
            </optgroup>
          )}
          <option value={findOption}>{open ? (listed.length >= listedGroups ? "Find another group…" : "Find a group by name or id…") : "Another group, by its id"}</option>
        </select>
        {own && open && <CopyId id={id} />}
      </span>
      {typing && <IdInput value={own ? id : ""} disabled={disabled} autoFocus={byId} onChange={onChange} />}
      {own && open && node === null && <span className="finder-missing">No user group in this database has this id.</span>}
      {finding && (
        <NodeFinderDialog
          storeId={storeId}
          wanted={aUserGroup}
          value={id}
          onClose={() => setFinding(false)}
          onPick={(found) => {
            setFinding(false);
            onChange(found);
          }}
        />
      )}
    </span>
  );
}

/** A node of the types wanted, by its name, chosen in the dialog; by its id while the database is closed. */
export function NodeField({ storeId, open, wanted, value, disabled = false, children, onChange }: { storeId: string; open: boolean; wanted: Wanted; value: string | null; disabled?: boolean; children?: ReactNode; onChange: (value: string | null) => void }) {
  useNodeNames();
  const [finding, setFinding] = useState(false);
  const id = value && value !== emptyGuid ? value.toLowerCase() : null;
  const node = id && open ? nodeOfId(storeId, id) : undefined;
  if (!open) return <IdInput value={id ?? ""} disabled={disabled} onChange={onChange} />;
  return (
    <span className="finder-field">
      <span className="finder-field-row">
        {id ? (
          <span className="node-chip" title={id}>
            {node && <TypeGlyph icon={node.icon} kind="Interface" size={12} />}
            {node?.name ?? id}
            {!disabled && (
              <button className="icon-button" title={"Take the " + wanted.one + " away"} onClick={() => onChange(null)}>
                <IconX size={12} stroke={2} />
              </button>
            )}
          </span>
        ) : (
          <span className="muted">none</span>
        )}
        {!disabled && (
          <button className="link-button" onClick={() => setFinding(true)}>
            {id ? "Change…" : "Choose…"}
          </button>
        )}
        {id && <CopyId id={id} />}
      </span>
      {id && node === null && <span className="finder-missing">No {wanted.one} in this database has this id.</span>}
      {children}
      {finding && (
        <NodeFinderDialog
          storeId={storeId}
          wanted={wanted}
          value={id}
          onClose={() => setFinding(false)}
          onPick={(found) => {
            setFinding(false);
            onChange(found);
          }}
        />
      )}
    </span>
  );
}
