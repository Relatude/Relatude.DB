import { useEffect, useMemo, useRef, useState, type ReactNode } from "react";
import { createPortal } from "react-dom";
import { IconAlertTriangle, IconArrowBackUp, IconPencil, IconPlus, IconTrash, IconX } from "@tabler/icons-react";
import { fullName, type NodeTypeJson, type PropertyJson, type RelationJson } from "../server/datamodel";
import { useLiveResult } from "../server/hooks";
import { collectionType, isGuid, nodeOfId, useNodeNames } from "../server/nodeNames";
import { inheritedPropertySetting, lineage, propertyOverride, setOverride } from "../server/overrides";
import type { NodeRef } from "../server/query";
import {
  checkRules,
  emptyGroup,
  endsOf,
  groupsOf,
  lacks,
  nameToWrite,
  namesNodes,
  nodeEnd,
  otherTypes,
  rulesOf,
  textOf,
  treesOf,
  typeEnd,
  typesToName,
  withPlace,
  type Default,
  type Limit,
  type Place,
  type Reach,
  type RuleAnswer,
  type RuleEnd,
  type RuleFound,
  type RuleGroup,
} from "../server/relationRules";
import type { EditorContext, FieldOverride } from "./DatamodelEditors";
import { DialogTools } from "./DialogTools";
import { NodeFinderDialog, type Wanted } from "./NodeFinder";
import { TypeAdd } from "./TypeAdd";
import { TypeGlyph, modelIcon } from "./TypeIcon";

// The rules of a relation's end, set by choosing types and nodes. A field shows them as sentences and opens the editor,
// which holds them as text all along: the form writes text, and the server reads it and says what it comes to.



/** The end the rules are for: what a node of the type may be linked to there. */
interface End {
  type: NodeTypeJson;
  owner: NodeTypeJson;
  property: PropertyJson;
  relation: RelationJson;
}
function endOf(ctx: EditorContext, viewId: string, ownerId: string, propertyId: string): End | null {
  const [type, owner] = [ctx.model.NodeTypes[viewId], ctx.model.NodeTypes[ownerId]];
  const property = owner?.Properties[propertyId];
  const relation = property?.RelationId ? ctx.model.Relations[property.RelationId] : undefined;
  return type && property && relation ? { type, owner, property, relation } : null;
}

/** Undoes a model change of the rules, and says what then applies. */
type Reset = { title: string; onClick: () => void } | null;

export function RulesField({ value, disabled, ctx, viewId, ownerId, propertyId, reset, onChange }: { value: string; disabled: boolean; ctx: EditorContext; viewId: string; ownerId: string; propertyId: string; reset?: Reset; onChange: (value: unknown) => void }) {
  const [editing, setEditing] = useState(false);
  const end = endOf(ctx, viewId, ownerId, propertyId);
  const request = useMemo(() => (value.trim() ? { text: value, draft: ctx.draft } : null), [value, ctx.draft]);
  const { result, error } = useLiveResult(request, (r, signal) => checkRules(ctx.storeId, r.draft, [{ typeId: viewId, propertyId, text: r.text }], false, signal));
  if (!end) return <span className="muted">none</span>;
  return (
    <div className="rules-field">
      {request ? <Said answer={result?.[0] ?? null} error={error} text={value} /> : <p className="rules-none">No rules: anything the relation takes will do.</p>}
      {!disabled && (
        <button className="action-button dm-button" onClick={() => setEditing(true)}>
          <IconPencil size={14} stroke={1.9} /> {value.trim() ? "Edit the rules…" : "Set rules…"}
        </button>
      )}
      {editing && <EditRules value={value} end={end} ctx={ctx} reset={reset ?? null} onChange={onChange} onClose={() => setEditing(false)} />}
    </div>
  );
}

function EditRules({ value, end, ctx, reset, onChange, onClose }: { value: string; end: End; ctx: EditorContext; reset: Reset; onChange: (value: unknown) => void; onClose: () => void }) {
  return createPortal(
    <RulesDialog
      initial={value}
      end={end}
      ctx={ctx}
      reset={reset}
      onClose={onClose}
      onApply={(text, withDatabase) => {
        onClose();
        if (withDatabase) ctx.update((m) => setOverride(m, end.type.Id, end.property.Id, "Rules", text));
        else onChange(text);
      }}
    />,
    document.fullscreenElement ?? document.body,
  );
}

/** The rules as sentences, or why they cannot be read. */
function Said({ answer, error, text }: { answer: RuleAnswer | null; error: string | null; text: string }) {
  if (error || answer?.problem)
    return (
      <div className="rules-problem" role="alert">
        {error ?? answer!.problem} <code>{text}</code>
      </div>
    );
  if (!answer) return <p className="rules-none">…</p>;
  return (
    <div className="rules-says">
      {answer.says?.map((s, i) => <p key={i}>{s}</p>)}
    </div>
  );
}

function RulesDialog({ initial, end, ctx, reset, onApply, onClose }: { initial: string; end: End; ctx: EditorContext; reset: Reset; onApply: (text: string | undefined, withDatabase: boolean) => void; onClose: () => void }) {
  const { type, owner, property } = end;
  const via = type.Id !== owner.Id;
  const [text, setText] = useState(initial);
  const [groups, setGroups] = useState<RuleGroup[] | null>(() => (initial.trim() ? null : groupsOf([])));
  const [tab, setTab] = useState<"form" | "text">("form");
  const [withDatabase, setWithDatabase] = useState(false);
  const readFor = useRef<string | null>(initial.trim() ? initial : null); // the text whose statements the form is to show
  const dialogRef = useRef<HTMLDivElement>(null);
  useNodeNames();

  const overridden = !!propertyOverride(ctx.model, type.Id, property.Id)?.Rules;
  const writable = ctx.writableSource(type.DatamodelSourceId);
  const toDatabase = overridden || !writable;
  // what the type goes by if nothing is said here: what it inherits, and under a model change what its source says
  const below = useMemo(
    () => (via || toDatabase ? String(inheritedPropertySetting(ctx.model, type.Id, property, owner.Id, "Rules", toDatabase) ?? "").trim() : ""),
    [ctx.model, via, toDatabase, type, property, owner],
  );
  const own = !toDatabase && initial.trim() !== "" && initial !== below;
  const source = ctx.sources.find((s) => s.id === type.DatamodelSourceId)?.name ?? "the model's source";

  const request = useMemo(() => ({ text, asked: text.trim() || below, draft: ctx.draft }), [text, below, ctx.draft]);
  const { result, loading, error } = useLiveResult(request, async (r, signal) => ({ text: r.text, answer: (await checkRules(ctx.storeId, r.draft, [{ typeId: type.Id, propertyId: property.Id, text: r.asked }], ctx.open, signal))[0] }));
  const answer = result?.answer ?? null;
  const problem = error ?? answer?.problem ?? null;
  useEffect(() => {
    if (!result?.answer.rules || result.text !== readFor.current) return;
    readFor.current = null;
    setGroups(groupsOf(result.answer.rules));
  }, [result]);

  function change(next: RuleGroup[]) {
    readFor.current = null;
    setGroups(next);
    setText(textOf(next, below !== ""));
  }
  function typed(next: string) {
    readFor.current = next;
    setText(next);
  }

  // the keyboard goes into the dialog, and back to where it was
  useEffect(() => {
    const before = document.activeElement as HTMLElement | null;
    dialogRef.current?.focus();
    return () => before?.focus?.();
  }, []);
  // a dialog or list opened from here keeps the key to itself
  const latest = useRef(onClose);
  latest.current = onClose;
  useEffect(() => {
    const close = (e: KeyboardEvent) => {
      if (e.key === "Escape" && !document.querySelector(".finder-dialog, .dm-typeadd-menu")) latest.current();
    };
    window.addEventListener("keydown", close);
    return () => window.removeEventListener("keydown", close);
  }, []);

  const missing = groups?.some((g) => lacks(g)) ?? false;
  const changed = text.trim() !== initial.trim();
  const name = type.CodeName + " › " + property.CodeName;
  const mayKeepHere = writable && !overridden && !!groups && namesNodes(groups);
  const place = usePlaceWords(ctx, end);

  return (
    <div className="dialog-backdrop">
      <div className="dialog rules-dialog" role="dialog" aria-modal="true" aria-label={"Rules for " + name} ref={dialogRef} tabIndex={-1}>
        <h3>
          Rules for {name}
          <DialogTools onClose={onClose} closeTitle="Cancel" />
        </h3>
        <div className={"rules-sentence" + (loading ? " waiting" : "")} aria-live="polite">
          {problem ? (
            <div className="rules-problem" role="alert">
              {problem}
            </div>
          ) : !answer ? (
            <p className="rules-none">…</p>
          ) : answer.says?.length ? (
            answer.says.map((s, i) => <p key={i}>{s}</p>)
          ) : (
            <p>There are no rules: anything the relation takes will do.</p>
          )}
        </div>
        <div className="tabs" role="tablist">
          {(["form", "text"] as const).map((t) => (
            <button key={t} className={"tab" + (tab === t ? " active" : "")} role="tab" aria-selected={tab === t} onClick={() => setTab(t)}>
              {t === "form" ? "Rules" : "As text"}
            </button>
          ))}
        </div>
        <div className="rules-body">
          {tab === "form" &&
            (problem && readFor.current !== null ? (
              <p className="rules-none">The text has a mistake, so it cannot be shown here. Mend it under As text.</p>
            ) : (
              groups?.map((g, i) => (
                <Group
                  key={i}
                  group={g}
                  words={place}
                  end={end}
                  ctx={ctx}
                  onChange={(next) => change(groups.map((x, at) => (at === i ? next : x)))}
                  onRemove={i === 0 ? undefined : () => change(groups.filter((_, at) => at !== i))}
                />
              ))
            ))}
          {tab === "form" && groups && !(problem && readFor.current !== null) && (
            <SiteAdd ctx={ctx} label="Other rules for a site" typeLabel="Other rules for a type of site" onPick={(site) => change([...groups, emptyGroup([site])])} />
          )}
          {tab === "text" && <AsText text={text} ctx={ctx} onChange={typed} groups={groups} />}
          {!problem && answer?.found && <Found found={answer.found} words={place} />}
          {!ctx.open && <p className="rules-note">The database is closed, so its content cannot be looked at, and a node is given by its id.</p>}
          {groups && namesNodes(groups) && (
            <p className="rules-note">
              These rules name a node by its id, so they only hold in databases where the node has the same id.
              {mayKeepHere && (
                <label className="dm-check">
                  <input type="checkbox" checked={withDatabase} onChange={(e) => setWithDatabase(e.target.checked)} />
                  <span>Keep these rules with this database, not in {source}</span>
                </label>
              )}
            </p>
          )}
        </div>
        <div className="dialog-row">
          {own && (
            <button className="action-button danger" onClick={() => onApply(undefined, false)} title={below ? "Go by what it inherits again" : undefined}>
              {below ? "Use the inherited rules" : "Remove the rules"}
            </button>
          )}
          {overridden && reset && (
            <button
              className="action-button danger"
              title={reset.title}
              onClick={() => {
                onClose();
                reset.onClick();
              }}
            >
              Undo the change
            </button>
          )}
          <span className="muted rules-kept">{toDatabase || (withDatabase && mayKeepHere) ? "Kept with the database, as a model change." : "Kept in " + source + "."}</span>
          <div className="header-spacer" />
          <button className="action-button" onClick={onClose}>
            Cancel
          </button>
          <button
            className="action-button primary"
            disabled={!changed || !!problem || missing}
            title={problem ? "The rules have a mistake" : missing ? "Something is still to be chosen" : undefined}
            onClick={() => onApply(text.trim() || undefined, withDatabase && mayKeepHere)}
          >
            Use these rules
          </button>
        </div>
      </div>
    </div>
  );
}

interface PlaceWords {
  limit: string;
  limits: Record<Limit, string>;
  start: string;
  many: boolean;
}
/** How the form speaks of the end: a page goes in another, takes others, or is linked to something. */
function usePlaceWords(ctx: EditorContext, { relation, property }: End): PlaceWords {
  return useMemo(() => {
    const isTree = treesOf(ctx.model, relation, property)[0]?.Id === relation.Id;
    const many = property.IsMany === true;
    if (isTree && property.FromTargetToSource) return { limit: "Goes in", limits: { same: "The same as in every site", any: "Anywhere", only: "Only these", none: "Nowhere" }, start: "By itself in", many };
    return { limit: isTree ? "Takes" : "Links to", limits: { same: "The same as in every site", any: "Anything", only: "Only these", none: "Nothing" }, start: "Starts with", many };
  }, [ctx.model, relation, property]);
}

function Group({ group, words, end, ctx, onChange, onRemove }: { group: RuleGroup; words: PlaceWords; end: End; ctx: EditorContext; onChange: (group: RuleGroup) => void; onRemove?: () => void }) {
  const forSites = group.sites.length > 0;
  const types = useMemo(() => typesToName(ctx.model, end.relation, end.property, ctx.baseTypeId), [ctx.model, ctx.baseTypeId, end]);
  const trees = useMemo(() => treesOf(ctx.model, end.relation, end.property), [ctx.model, end]);
  const wanted: Wanted = useMemo(() => ({ typeIds: otherTypes(end.relation, end.property), one: "node", many: "nodes" }), [end]);
  const limits: Limit[] = forSites ? ["same", "any", "only", "none"] : ["any", "only", "none"];
  const defaults: Default[] = forSites ? ["same", "none", "nodes"] : ["none", "nodes"];
  const setPlaces = (places: Place[]) => onChange({ ...group, places });
  return (
    <section className="rules-group">
      <header>
        {forSites ? (
          <>
            <span>In</span>
            {group.sites.map((s, i) => (
              <Chip key={i} end={s} ctx={ctx} onRemove={group.sites.length > 1 ? () => onChange({ ...group, sites: group.sites.filter((x) => x !== s) }) : undefined} />
            ))}
            <SiteAdd ctx={ctx} label="Site" typeLabel="Type of site" onPick={(site) => onChange({ ...group, sites: [...group.sites, site] })} />
            <span className="header-spacer" />
            <button className="icon-button" title="Remove the rules for this site" onClick={onRemove}>
              <IconTrash size={14} stroke={1.9} />
            </button>
          </>
        ) : (
          <span>In every site</span>
        )}
      </header>
      <div className="rules-row">
        <span className="rules-label">{words.limit}</span>
        <select className="select" aria-label={words.limit} value={group.limit} onChange={(e) => onChange({ ...group, limit: e.target.value as Limit })}>
          {limits.map((l) => (
            <option key={l} value={l}>
              {words.limits[l]}
            </option>
          ))}
        </select>
        {group.limit === "only" && (
          <div className="rules-chips">
            {group.places.map((p, i) => (
              <PlaceChip key={i} place={p} trees={trees} relation={end.relation} ctx={ctx} onChange={(next) => setPlaces(group.places.map((x) => (x === p ? next : x)))} onRemove={() => setPlaces(group.places.filter((x) => x !== p))} />
            ))}
            <TypeAdd options={types} ctx={ctx} label="Type" onPick={(id) => onChange(withPlace(group, typeEnd(ctx.model, ctx.model.NodeTypes[id])))} />
            <NodeAdd ctx={ctx} wanted={wanted} label="Node" onPick={(id) => onChange(withPlace(group, nodeEnd(id)))} />
          </div>
        )}
      </div>
      <div className="rules-row">
        <span className="rules-label">{words.start}</span>
        <select className="select" aria-label={words.start} value={group.default} onChange={(e) => onChange({ ...group, default: e.target.value as Default })}>
          {defaults.map((d) => (
            <option key={d} value={d}>
              {d === "same" ? "The same as in every site" : d === "none" ? "None" : words.many ? "These" : "This one"}
            </option>
          ))}
        </select>
        {group.default === "nodes" && (
          <div className="rules-chips">
            {group.defaults.map((id) => (
              <Chip key={id} end={nodeEnd(id)} ctx={ctx} onRemove={() => onChange({ ...group, defaults: group.defaults.filter((x) => x !== id) })} />
            ))}
            {(words.many || group.defaults.length === 0) && (
              <NodeAdd ctx={ctx} wanted={wanted} label="Node" onPick={(id) => onChange({ ...group, defaults: [...group.defaults.filter((x) => x !== id.toLowerCase()), id.toLowerCase()] })} />
            )}
          </div>
        )}
      </div>
    </section>
  );
}

/** A type or a node by its name, as a chip. */
function Chip({ end, ctx, before, children, onRemove }: { end: RuleEnd; ctx: EditorContext; before?: ReactNode; children?: ReactNode; onRemove?: () => void }) {
  const type = end.typeId ? ctx.model.NodeTypes[end.typeId] : undefined;
  const node = end.nodeId && ctx.open ? nodeOfId(ctx.storeId, end.nodeId) : undefined;
  const gone = end.nodeId !== null && node === null;
  return (
    <span className={"dm-chip" + (gone ? " missing" : "")} title={end.nodeId ?? (type ? fullName(type) : (end.typeName ?? ""))}>
      {before}
      {type ? <TypeGlyph icon={modelIcon(ctx.model, type.Id)} kind={type.ModelType} size={13} /> : node && <TypeGlyph icon={node.icon} kind="Interface" size={13} />}
      <span className="dm-chip-name">
        {type?.CodeName ?? node?.name ?? end.typeName ?? end.nodeId}
        {gone && " (not in this database)"}
      </span>
      {children}
      {onRemove && (
        <button className="dm-chip-remove" title="Remove" onClick={onRemove}>
          <IconX size={11} stroke={2} />
        </button>
      )}
    </span>
  );
}

type Reached = Reach | "both";
const reached = (end: RuleEnd): Record<Reached, string> =>
  end.nodeId ? { itself: "in", directly: "right below", anywhere: "anywhere below", both: "in or below" } : { itself: "a", directly: "right below a", anywhere: "anywhere below a", both: "in or below a" };

function PlaceChip({ place, trees, relation, ctx, onChange, onRemove }: { place: Place; trees: RelationJson[]; relation: RelationJson; ctx: EditorContext; onChange: (place: Place) => void; onRemove: () => void }) {
  if (place.ends.length > 1)
    return (
      <span className="rules-both" title="All of these have to hold. It is changed under As text.">
        {place.ends.map((e, i) => (
          <Chip key={i} end={e} ctx={ctx} before={<span className="rules-reach">{(i ? "and " : "") + (e.reach === "itself" ? "" : reached(e)[e.reach])}</span>} onRemove={i === place.ends.length - 1 ? onRemove : undefined} />
        ))}
      </span>
    );
  const [end] = place.ends;
  const now: Reached = place.andItself ? "both" : end.reach;
  const viaOf = (tree: RelationJson) => (tree.Id === relation.Id ? null : nameToWrite(tree, Object.values(ctx.model.Relations)));
  function setReach(to: Reached) {
    const reach: Reach = to === "both" ? "anywhere" : to;
    onChange({ ends: [{ ...end, reach, via: reach === "itself" ? null : (end.via ?? viaOf(trees[0])) }], andItself: to === "both" });
  }
  const words = reached(end);
  return (
    <Chip
      end={end}
      ctx={ctx}
      onRemove={onRemove}
      before={
        trees.length > 0 ? (
          <select className="rules-reach" aria-label="How far below" value={now} onChange={(e) => setReach(e.target.value as Reached)}>
            {(["itself", "directly", "anywhere", "both"] as const).map((r) => (
              <option key={r} value={r}>
                {words[r]}
              </option>
            ))}
          </select>
        ) : undefined
      }
    >
      {end.reach !== "itself" && trees.length > 1 && (
        <select className="rules-reach" aria-label="By which tree" title="The tree it is below in" value={end.via ?? viaOf(relation) ?? ""} onChange={(e) => onChange({ ...place, ends: [{ ...end, via: e.target.value || null }] })}>
          {trees.map((t) => (
            <option key={t.Id} value={viaOf(t) ?? ""}>
              by {t.CodeName}
            </option>
          ))}
          {end.via && !trees.some((t) => viaOf(t) === end.via) && <option value={end.via}>by {end.via}</option>}
        </select>
      )}
    </Chip>
  );
}

/** Adds a node found in the database, or by its id while it is closed. */
function NodeAdd({ ctx, wanted, label, onPick }: { ctx: EditorContext; wanted: Wanted; label: string; onPick: (id: string) => void }) {
  const [asking, setAsking] = useState(false);
  const [typed, setTyped] = useState("");
  function pick(id: string) {
    setAsking(false);
    setTyped("");
    onPick(id);
  }
  return (
    <>
      <button className="select dm-chip-add" onClick={() => setAsking(!asking)}>
        <IconPlus size={12} stroke={2} /> {label}
      </button>
      {asking && !ctx.open && (
        <input
          className={"text-input dm-guid" + (typed && !isGuid(typed.trim()) ? " invalid" : "")}
          value={typed}
          autoFocus
          spellCheck={false}
          placeholder={"The " + wanted.one + "'s id"}
          onChange={(e) => {
            setTyped(e.target.value);
            if (isGuid(e.target.value.trim())) pick(e.target.value.trim());
          }}
        />
      )}
      {asking && ctx.open && <NodeFinderDialog storeId={ctx.storeId} wanted={wanted} value={null} onClose={() => setAsking(false)} onPick={pick} />}
    </>
  );
}

const aSite: Wanted = { typeIds: [collectionType], one: "site", many: "sites" };
function SiteAdd({ ctx, label, typeLabel, onPick }: { ctx: EditorContext; label: string; typeLabel: string; onPick: (site: RuleEnd) => void }) {
  const kinds = useMemo(() => Object.values(ctx.model.NodeTypes).filter((t) => t.Id !== ctx.baseTypeId && lineage(ctx.model, t.Id).has(collectionType)), [ctx.model, ctx.baseTypeId]);
  return (
    <span className="rules-chips">
      <NodeAdd ctx={ctx} wanted={aSite} label={label} onPick={(id) => onPick(nodeEnd(id))} />
      {kinds.length > 1 && <TypeAdd options={kinds} ctx={ctx} label={typeLabel} onPick={(id) => onPick(typeEnd(ctx.model, ctx.model.NodeTypes[id]))} />}
    </span>
  );
}

const signs: [string, string][] = [
  ["INewsSection", "a node of the type, or of one inheriting it"],
  ["4544…1125", "the node with that id"],
  ["…/*", "right below it"],
  ["…/**", "anywhere below it"],
  [",", "either will do"],
  ["&", "both have to hold"],
  ["*", "anything"],
  ["none", "nothing"],
  ["default 4544…1125", "linked to by itself"],
  ["for 9f12…3a01: …", "in that site alone"],
  [";", "between statements"],
  ["… via MyTree", "below it in another relation"],
];
function AsText({ text, ctx, groups, onChange }: { text: string; ctx: EditorContext; groups: RuleGroup[] | null; onChange: (text: string) => void }) {
  const ids = [...new Set((groups ?? []).flatMap((g) => [...g.defaults, ...g.sites.map((s) => s.nodeId), ...g.places.flatMap((p) => p.ends.map((e) => e.nodeId))]).filter((id) => id !== null))];
  return (
    <div className="rules-text">
      <textarea className="text-input" rows={4} value={text} autoFocus spellCheck={false} aria-label="The rules as text" onChange={(e) => onChange(e.target.value)} />
      {ctx.open && ids.length > 0 && (
        <dl>
          {ids.map((id) => (
            <div key={id}>
              <dt>{id}</dt>
              <dd>{nodeOfId(ctx.storeId, id)?.name ?? "not in this database"}</dd>
            </div>
          ))}
        </dl>
      )}
      <dl className="rules-signs">
        {signs.map(([sign, means]) => (
          <div key={sign}>
            <dt>{sign}</dt>
            <dd>{means}</dd>
          </div>
        ))}
      </dl>
    </div>
  );
}

const shownAtOnce = 6;
/** What the rules come to among the nodes there are. */
function Found({ found, words }: { found: RuleFound; words: PlaceWords }) {
  const isPlace = words.start === "By itself in";
  const places = found.places ?? [];
  const outside = found.outside ?? [];
  const many = found.outsideCount ?? 0;
  const count = many.toLocaleString();
  return (
    <div className="rules-found">
      {found.notes.map((n) => (
        <p key={n} className="rules-warning">
          <IconAlertTriangle size={14} stroke={2} /> {n}
        </p>
      ))}
      {!found.free && places.length > 0 && (
        <Listed
          says={(found.morePlaces ? "More than " + places.length : places.length) + (isPlace ? (places.length === 1 && !found.morePlaces ? " place now" : " places now") : places.length === 1 && !found.morePlaces ? " node fits now" : " nodes fit now")}
          items={places.map((p) => ({ key: p.id, node: p, also: null }))}
        />
      )}
      {many > 0 && (
        <Listed
          says={
            (found.complete ? "" : "Of the first " + (found.looked ?? 0).toLocaleString() + " looked at, ") +
            count +
            (isPlace ? (many === 1 ? " is somewhere else today, and stays there" : " are somewhere else today, and stay there") : many === 1 ? " is linked to something else today, and stays so" : " are linked to something else today, and stay so")
          }
          items={outside.map((o, i) => ({ key: o.node.id + i, node: o.node, also: o.other }))}
        />
      )}
    </div>
  );
}
function Listed({ says, items }: { says: string; items: { key: string; node: NodeRef; also: NodeRef | null }[] }) {
  const [all, setAll] = useState(false);
  const shown = all ? items : items.slice(0, shownAtOnce);
  return (
    <div className="rules-listed">
      <p>
        {says}
        {!all && ": " + shown.map((i) => (i.also ? i.node.name + " in " + i.also.name : i.node.name)).join(", ") + (items.length > shown.length ? " …" : ".")}{" "}
        <button className="link-button" onClick={() => setAll(!all)}>
          {all ? "Show less" : "Show them"}
        </button>
      </p>
      {all && (
        <ul>
          {shown.map((i) => (
            <li key={i.key} title={i.node.id}>
              <TypeGlyph icon={i.node.icon} kind="Interface" size={14} />
              <span className="finder-name">
                {i.node.name}
                {!!i.node.path?.length && <em>{i.node.path.join(" › ")}</em>}
              </span>
              <span className="muted">{i.node.typeName}</span>
            </li>
          ))}
        </ul>
      )}
    </div>
  );
}


/** The rules at both ends of a relation, by the type that has them, and the way to give more types some. */
export function RelationRulesList({ relation, ctx, fieldOf }: { relation: RelationJson; ctx: EditorContext; fieldOf: (owner: NodeTypeJson, view: NodeTypeJson, property: PropertyJson) => FieldOverride | null | undefined }) {
  const [editing, setEditing] = useState<{ typeId: string; ownerId: string; propertyId: string } | null>(null);
  const rules = useMemo(() => rulesOf(ctx.model, relation), [ctx.model, relation]);
  const ends = useMemo(() => endsOf(ctx.model, relation), [ctx.model, relation]);
  const request = useMemo(() => (rules.length ? { items: rules.map((r) => ({ typeId: r.type.Id, propertyId: r.property.Id, text: r.text })), draft: ctx.draft } : null), [rules, ctx.draft]);
  const { result } = useLiveResult(request, (r, signal) => checkRules(ctx.storeId, r.draft, r.items, false, signal));
  const end = editing && endOf(ctx, editing.typeId, editing.ownerId, editing.propertyId);
  const field = end && fieldOf(end.owner, end.type, end.property);
  const overridden = rules.filter((r) => r.overridden).length;
  if (rules.length === 0 && ends.length === 0) return null;
  return (
    <div className="dm-group">
      <div className="dm-group-head static">
        <span>Rules</span>
        {rules.length > 0 && <span className="badge">{rules.length}</span>}
        {overridden > 0 && <span className="badge dm-badge-override">{overridden} changed</span>}
      </div>
      <div className="dm-proplist">
        {rules.map((r, i) => {
          const frame = fieldOf(r.owner, r.type, r.property)?.frame;
          const name = `${r.type.CodeName}.${r.property.CodeName}`;
          const edit = () => setEditing({ typeId: r.type.Id, ownerId: r.owner.Id, propertyId: r.property.Id });
          return (
            <div key={r.type.Id + r.property.Id} className={"dm-proprow static rules-listrow" + (r.overridden ? " overridden" : "")} title={r.text}>
              <TypeGlyph icon={modelIcon(ctx.model, r.type.Id)} kind={r.type.ModelType} size={14} />
              {frame ? (
                <button className="link-button dm-propname" title={"Edit the rules for " + name} onClick={edit}>
                  {name}
                </button>
              ) : (
                <span className="dm-propname">{name}</span>
              )}
              {r.overridden && frame?.chips}
              {r.overridden && frame?.reset && (
                <button className="dm-reset dm-reset-override" title={frame.reset.title} onClick={frame.reset.onClick}>
                  <IconArrowBackUp size={12} stroke={2} />
                </button>
              )}
              <span className="header-spacer" />
              {frame && (
                <button className="icon-button" title={"Edit the rules for " + name} onClick={edit}>
                  <IconPencil size={14} stroke={1.9} />
                </button>
              )}
              <span className="rules-listsays">{result?.[i]?.problem ?? result?.[i]?.says?.join(" ") ?? r.text}</span>
            </div>
          );
        })}
      </div>
      {ends.map(({ owner, property, types }) => (
        <div key={property.Id} className="rules-listadd">
          <span className="muted">Set rules for {property.CodeName} of</span>
          <TypeAdd options={types.filter((t) => !rules.some((r) => r.type.Id === t.Id && r.property.Id === property.Id))} ctx={ctx} label="a type" onPick={(typeId) => setEditing({ typeId, ownerId: owner.Id, propertyId: property.Id })} />
        </div>
      ))}
      {end && field && <EditRules value={typeof field.value === "string" ? field.value : ""} end={end} ctx={ctx} reset={field.frame.reset} onChange={field.onChange} onClose={() => setEditing(null)} />}
    </div>
  );
}
