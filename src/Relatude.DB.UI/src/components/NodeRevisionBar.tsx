import { useState } from "react";
import { IconDots, IconFilePlus, IconGitBranch, IconLanguage, IconPlus, IconSend, IconTrash } from "@tabler/icons-react";
import { addCulture, revisionAction, type RevisionAction, type RevisionType, type RevisionView, type RevisionsView } from "../server/query";
import { showChoice, showConfirm, showError, showPrompt } from "../dialogs";
import { formatTime } from "../format";

export const revisionTypes: { value: RevisionType; label: string }[] = [
  { value: "Published", label: "Published" },
  { value: "Preliminary", label: "Draft" },
  { value: "Archived", label: "Archived" },
  { value: "Binned", label: "In the bin" },
  { value: "PublishOverride", label: "Publish override" },
  { value: "AwaitingPublicationApproval", label: "Awaiting publication approval" },
  { value: "AwaitingArchiveApproval", label: "Awaiting archive approval" },
  { value: "AwaitingDeleteApproval", label: "Awaiting delete approval" },
];

export function revisionLabel(type: string | null | undefined): string {
  return revisionTypes.find((t) => t.value === type)?.label ?? type ?? "";
}

const neutral = "";

function cultureKey(r: RevisionView): string {
  return r.cultureCode ?? neutral;
}

/**
 * Which version of the node the form has open, and the writes that make, publish, translate and
 * remove versions. Every action is a write of its own, made at once; the form then reads the node
 * again in the revision the action leaves open.
 */
export function NodeRevisionBar({
  storeId,
  nodeId,
  current,
  view,
  dirty,
  onOpen,
  onChanged,
}: {
  storeId: string;
  nodeId: string;
  /** the revision the form read, which every write of the form goes to */
  current: string | null;
  view: RevisionsView;
  /** unsaved fields in the form, which opening another revision drops */
  dirty: number;
  onOpen: (revisionId: string | null) => void;
  onChanged: (revisionId: string | null) => void;
}) {
  const [busy, setBusy] = useState(false);
  const revision = view.revisions.find((r) => r.revisionId === current) ?? view.revisions[0] ?? null;
  const culture = revision ? cultureKey(revision) : neutral;
  const cultures = [...new Set(view.revisions.map(cultureKey))];
  const ofCulture = view.revisions.filter((r) => cultureKey(r) === culture);
  const nameOf = (code: string) => (code === neutral ? "No culture" : (view.cultures.find((c) => c.code === code)?.name ?? code));
  const inCulture = (code: string) => (code === neutral ? "with no culture" : "in " + nameOf(code));
  const noCultureType = view.culturesAvailable
    ? undefined
    : "The data model has no culture type (ISystemCulture), so the database has no cultures. Add the engine's model: dm.AddNamespace<ISystemUser>().";

  async function leave(): Promise<boolean> {
    if (dirty === 0) return true;
    const answer = await showConfirm(
      `Drop ${dirty} unsaved ${dirty === 1 ? "change" : "changes"}?`,
      "Another version of the node is opened in the form, and what has not been saved is let go of.",
      { confirmLabel: "Drop and open" },
    );
    return answer.ok;
  }

  async function open(revisionId: string | null) {
    if (revisionId === current || !(await leave())) return;
    onOpen(revisionId);
  }

  async function act(action: RevisionAction, options: Parameters<typeof revisionAction>[3] = {}, keepOpen = true) {
    if (!(await leave())) return;
    setBusy(true);
    try {
      const result = await revisionAction(storeId, nodeId, action, { revisionId: current, ...options });
      onChanged(keepOpen ? (result.revisionId ?? null) : null);
    } catch (e) {
      await showError("Could not change the revisions", e instanceof Error ? e.message : String(e));
    } finally {
      setBusy(false);
    }
  }

  /** A culture the database has, or a new one by its code; null when the choice was closed. */
  async function pickCulture(title: string, body: string, skip: string[], allowNone: boolean): Promise<string | null> {
    const offered = view.cultures.filter((c) => !skip.includes(c.code));
    const options = [
      ...offered.map((c) => ({ label: c.name, hint: c.code + (c.nativeName && c.nativeName !== c.name ? " · " + c.nativeName : "") })),
      ...(allowNone ? [{ label: "No culture", hint: "neutral: read in every culture" }] : []),
      { label: "Another culture…", hint: "by its code, such as nb-NO; it is added to the database" },
    ];
    const pick = await showChoice(title, body, options);
    if (pick === null) return null;
    if (pick < offered.length) return offered[pick].code;
    if (allowNone && pick === offered.length) return neutral;
    const code = await showPrompt("Add a culture", "The culture is made in the database, with its names from .NET.", {
      label: "Culture code",
      confirmLabel: "Add",
      validate: (v) => (v.trim().length === 0 ? "Give a code, such as nb-NO." : null),
    });
    if (code === null) return null;
    try {
      return (await addCulture(storeId, code.trim())).code;
    } catch (e) {
      await showError("Could not add the culture", e instanceof Error ? e.message : String(e));
      return null;
    }
  }

  async function addTranslation() {
    if (!revision) return;
    if (cultures.length === 1 && cultures[0] === neutral) {
      const code = await pickCulture(
        "Put the node in a culture",
        "The node is in no culture. A node's versions are all in cultures or all in none, so its versions move to the culture chosen; translations can be added after.",
        [],
        false,
      );
      if (code) await act("nodeCulture", { cultureCode: code });
      return;
    }
    const code = await pickCulture(
      "Add a translation",
      `A copy of this version (${revisionLabel(revision.type).toLowerCase()}, ${inCulture(culture)}) is made in the culture chosen, to translate.`,
      cultures,
      false,
    );
    if (!code) return;
    const how = await showChoice("Add a translation", `In ${nameOf(code)}, the copy is:`, [
      { label: "A draft", hint: "readers of the culture do not see it until it is published" },
      { label: "Published", hint: "readers of the culture read it at once" },
    ]);
    if (how === null) return;
    await act("create", { type: how === 0 ? "Preliminary" : "Published", cultureCode: code });
  }

  async function publish() {
    if (!revision) return;
    const live = ofCulture.find((r) => r.type === "Published" && r.revisionId !== revision.revisionId);
    const answer = await showConfirm(
      "Publish this version?",
      (live ? `The version published ${inCulture(culture)} now is archived, and this one takes its place.` : `Readers ${culture === neutral ? "in every culture" : "of " + nameOf(culture)} read this version.`) +
        (revision.releaseUtc || revision.expireUtc ? " Its release and expiry still apply." : ""),
      { confirmLabel: "Publish" },
    );
    if (answer.ok) await act("publish");
  }

  async function remove() {
    if (!revision) return;
    const answer = await showConfirm(
      "Delete this version?",
      `The ${revisionLabel(revision.type).toLowerCase()} version ${inCulture(culture)} is removed from the node; its other versions stay. A revert window can take it back.`,
      { confirmLabel: "Delete version", danger: true },
    );
    if (answer.ok) await act("delete", {}, false);
  }

  async function more() {
    if (!revision) return;
    const pick = await showChoice("Versions", "More that can be done with the node's versions:", [
      { label: "Move this version to another culture", hint: "the version only; the node's others stay where they are" },
      { label: "Move the whole node to another culture", hint: "every version of it, or to none" },
      { label: "Keep only this version", hint: "turns revisions off: the node is this one version again, and the rest are deleted" },
    ]);
    if (pick === 0) {
      const code = await pickCulture("Move this version", "Which culture is this version in?", [culture], true);
      if (code !== null) await act("culture", { cultureCode: code });
    } else if (pick === 1) {
      const code = await pickCulture("Move the node", "Every version of the node is moved to:", [], true);
      if (code !== null) await act("nodeCulture", { cultureCode: code }, false);
    } else if (pick === 2) {
      const others = view.revisions.length - 1;
      const answer = await showConfirm(
        "Keep only this version?",
        "The node becomes one version again, this one." +
          (others === 0 ? "" : ` ${others === 1 ? "The other version is" : `The other ${others} versions are`} deleted. A revert window can take ${others === 1 ? "it" : "them"} back.`),
        { confirmLabel: "Keep only this one", danger: others > 0 },
      );
      if (answer.ok) await act("disable", {}, false);
    }
  }

  async function moveNode() {
    const code = await pickCulture("Culture of the node", "Which culture is the node in?", revision?.cultureCode ? [revision.cultureCode] : [], !!revision?.cultureCode);
    if (code !== null) await act("nodeCulture", { cultureCode: code }, false);
  }

  if (!view.enabled) {
    const code = revision?.cultureCode ?? null;
    return (
      <div className="node-revisions">
        <span className="node-revisions-label">
          <IconGitBranch size={14} stroke={1.8} /> One version
        </span>
        <span className="muted">no drafts or translations</span>
        <button className="link-button" onClick={moveNode} disabled={busy || !!noCultureType} title={noCultureType ?? "The culture the node is in"}>
          <IconLanguage size={13} stroke={1.8} /> {code ? nameOf(code) : "No culture"}
        </button>
        <div className="query-spacer" />
        {view.mayHaveRevisions && (
          <button
            className="action-button"
            onClick={() => act("enable")}
            disabled={busy}
            title={
              view.noRevisions
                ? "The type says its nodes have one version (NoRevisions). The database allows it all the same."
                : "Keep drafts, archived versions and translations beside the published one"
            }
          >
            <IconGitBranch size={15} stroke={1.8} /> Enable revisions
          </button>
        )}
      </div>
    );
  }

  return (
    <div className="node-revisions stacked">
      <div className="node-revisions-row">
        <div className="module-switch compact" title="The cultures the node has versions in">
          {cultures.map((code) => (
            <button
              key={code}
              className={code === culture ? "active" : ""}
              onClick={() => open(view.revisions.find((r) => cultureKey(r) === code)?.revisionId ?? null)}
              disabled={busy}
              title={code === neutral ? "Read in every culture" : nameOf(code)}
            >
              {code === neutral ? "No culture" : code}
            </button>
          ))}
          <button
            onClick={addTranslation}
            disabled={busy || !!noCultureType}
            title={noCultureType ?? (cultures.length === 1 && cultures[0] === neutral ? "Put the node in a culture" : "Add a translation")}
          >
            <IconPlus size={13} stroke={2} />
          </button>
        </div>
        <select className="select" value={current ?? ""} onChange={(e) => open(e.target.value || null)} disabled={busy} title="The version the form has open">
          {ofCulture.map((r) => (
            <option key={r.revisionId ?? ""} value={r.revisionId ?? ""}>
              {revisionLabel(r.type) + (r.live ? " · live" : r.type === "Published" ? " · not live now" : "") + " · " + formatTime(r.changedUtc)}
            </option>
          ))}
        </select>
        {revision && (
          <span className={"setting-badge" + (revision.live ? " live" : revision.type === "Preliminary" ? " unsaved" : " faint")}>
            {revision.live ? "live" : revisionLabel(revision.type)}
          </span>
        )}
      </div>
      <div className="node-revisions-row">
        {revision && revision.type !== "Published" && (
          <button className="action-button primary" onClick={publish} disabled={busy}>
            <IconSend size={15} stroke={1.8} /> Publish
          </button>
        )}
        <button className="action-button" onClick={() => act("create", { type: "Preliminary" })} disabled={busy} title="A copy of this version, as a draft in the same culture">
          <IconFilePlus size={15} stroke={1.8} /> New draft
        </button>
        <select
          className="select node-revisions-status"
          value=""
          disabled={busy || !revision}
          title="Set this version's status"
          onChange={(e) => {
            const type = e.target.value as RevisionType;
            if (!type) return;
            if (type === "Published") void publish();
            else void act("type", { type });
          }}
        >
          <option value="">Status…</option>
          {revisionTypes
            .filter((t) => t.value !== revision?.type)
            .map((t) => (
              <option key={t.value} value={t.value}>
                {t.label}
              </option>
            ))}
        </select>
        <div className="query-spacer" />
        <button className="icon-button danger" onClick={remove} disabled={busy || view.revisions.length < 2} title="Delete this version">
          <IconTrash size={15} stroke={1.8} />
        </button>
        <button className="icon-button" onClick={more} disabled={busy} title="Move to another culture, or turn revisions off">
          <IconDots size={16} stroke={1.8} />
        </button>
      </div>
    </div>
  );
}
