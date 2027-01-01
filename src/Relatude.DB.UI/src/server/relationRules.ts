// The rules of a relation's end as the rule editor's form shows them. The server reads the text and says what it comes
// to (datamodel.rulesCheck); the form only writes text, so there is one reader of it.

import { send } from "./channel";
import type { ModelJson, NodeTypeJson, PropertyJson, RelationJson } from "./datamodel";
import { fullName } from "./datamodel";
import { lineage, ownPropertySetting } from "./overrides";
import type { NodeRef } from "./query";

export type Reach = "itself" | "directly" | "anywhere";
export interface RuleEnd {
  nodeId: string | null;
  typeId: string | null;
  /** the type as it is written, which is kept */
  typeName: string | null;
  reach: Reach;
  via: string | null;
}
export interface Rule {
  isDefault: boolean;
  anything: boolean;
  nothing: boolean;
  sites: RuleEnd[];
  others: RuleEnd[][];
}
/** What the rules come to in the open database. A type new in the draft has notes alone. */
export interface RuleFound {
  notes: string[];
  free?: boolean;
  places?: NodeRef[];
  morePlaces?: boolean;
  outside?: { node: NodeRef; other: NodeRef | null }[];
  outsideCount?: number;
  looked?: number;
  /** whether every node was looked at */
  complete?: boolean;
}
export interface RuleAnswer {
  problem: string | null;
  says?: string[];
  rules?: Rule[];
  found?: RuleFound | null;
}
export interface RuleItem {
  typeId: string;
  propertyId: string;
  text: string;
}

/** What rules say, in the draft given (null while there is none), and with count what they come to among the nodes there are. */
export function checkRules(storeId: string, draft: ModelJson | null, items: RuleItem[], count = false, signal?: AbortSignal): Promise<RuleAnswer[]> {
  return send<RuleAnswer[]>("datamodel.rulesCheck", { storeId, model: draft, items, count }, signal);
}

// ---- the form ----

/** same: as in every site, for the sites that have something else to say. */
export type Limit = "same" | "any" | "only" | "none";
export type Default = "same" | "none" | "nodes";
export interface Place {
  /** all of them have to hold; the form makes places of one */
  ends: RuleEnd[];
  /** with "anywhere below" the node itself as well, which is written as two places */
  andItself: boolean;
}
export interface RuleGroup {
  /** empty for every site */
  sites: RuleEnd[];
  limit: Limit;
  places: Place[];
  default: Default;
  defaults: string[];
}

const sameEnd = (a: RuleEnd, b: RuleEnd) => (a.nodeId ?? a.typeId) === (b.nodeId ?? b.typeId) && a.via === b.via;
export const emptyGroup = (sites: RuleEnd[]): RuleGroup => ({ sites, limit: sites.length ? "same" : "any", places: [], default: sites.length ? "same" : "none", defaults: [] });

/** The statements as the form's groups: one for every site, first, and one for each set of sites. */
export function groupsOf(rules: Rule[]): RuleGroup[] {
  const groups = [emptyGroup([])];
  const key = (sites: RuleEnd[]) => sites.map((s) => s.nodeId ?? s.typeId).sort().join();
  for (const rule of rules) {
    let group = groups.find((g) => key(g.sites) === key(rule.sites));
    if (!group) groups.push((group = emptyGroup(rule.sites)));
    if (rule.isDefault) {
      group.default = rule.nothing ? "none" : "nodes";
      group.defaults.push(...rule.others.flatMap((all) => all.map((e) => e.nodeId!)));
    } else {
      group.limit = rule.anything ? "any" : rule.nothing ? "none" : "only";
      group.places.push(...rule.others.map((ends) => ({ ends, andItself: false })));
    }
  }
  for (const group of groups) group.places = joined(group.places);
  return groups;
}
// "X, X/**" is one place in the form
function joined(places: Place[]): Place[] {
  const itself = (p: Place) => p.ends.length === 1 && p.ends[0].reach === "itself";
  const below = places.filter((p) => p.ends.length === 1 && p.ends[0].reach === "anywhere");
  const taken = new Set<Place>();
  for (const p of below) {
    const own = places.find((o) => itself(o) && !taken.has(o) && (o.ends[0].nodeId ?? o.ends[0].typeId) === (p.ends[0].nodeId ?? p.ends[0].typeId));
    if (!own) continue;
    taken.add(own);
    p.andItself = true;
  }
  return places.filter((p) => !taken.has(p));
}

const reachText: Record<Reach, string> = { itself: "", directly: "/*", anywhere: "/**" };
const endText = (e: RuleEnd) => (e.nodeId ?? e.typeName ?? "") + reachText[e.reach] + (e.via && e.reach !== "itself" ? " via " + e.via : "");
function placeText(p: Place): string[] {
  const text = p.ends.map(endText).join(" & ");
  return p.andItself && p.ends.length === 1 && p.ends[0].reach === "anywhere" ? [endText({ ...p.ends[0], reach: "itself" }), text] : [text];
}

/**
 * The groups as text. Where the type would otherwise take rules from a type it inherits, "anywhere" has to be said.
 * A group whose places are still to be chosen says nothing yet.
 */
export function textOf(groups: RuleGroup[], inherits: boolean): string {
  const statements: string[] = [];
  for (const g of groups) {
    const where = g.sites.length ? "for " + g.sites.map(endText).join(", ") + ": " : "";
    if (g.limit === "only" && g.places.length) statements.push(where + g.places.flatMap(placeText).join(", "));
    else if (g.limit === "none") statements.push(where + "none");
    else if (g.limit === "any" && where) statements.push(where + "*");
    if (g.default === "nodes" && g.defaults.length) statements.push(where + "default " + g.defaults.join(", "));
    else if (g.default === "none" && where) statements.push(where + "default none");
  }
  return statements.length ? statements.join("; ") : inherits ? "*" : "";
}

/** What a group still lacks, or null. */
export function lacks(group: RuleGroup): "places" | "defaults" | null {
  return group.limit === "only" && !group.places.length ? "places" : group.default === "nodes" && !group.defaults.length ? "defaults" : null;
}
export const namesNodes = (groups: RuleGroup[]) =>
  groups.some((g) => (g.default === "nodes" && g.defaults.length > 0) || g.sites.some((s) => s.nodeId) || (g.limit === "only" && g.places.some((p) => p.ends.some((e) => e.nodeId))));

export const sameNode = (e: RuleEnd, id: string) => e.nodeId?.toLowerCase() === id.toLowerCase();
export function withPlace(group: RuleGroup, end: RuleEnd): RuleGroup {
  if (group.places.some((p) => p.ends.length === 1 && sameEnd(p.ends[0], end) && p.ends[0].reach === end.reach)) return group;
  return { ...group, limit: "only", places: [...group.places, { ends: [end], andItself: false }] };
}

// ---- what there is to choose from ----

const signWords = ["for", "default", "via", "none"];
/** A name the text finds the type by: its short one while no other type has it. */
export function nameToWrite(type: NodeTypeJson | RelationJson, among: (NodeTypeJson | RelationJson)[]): string {
  const same = among.filter((t) => t.CodeName.toLowerCase() === type.CodeName.toLowerCase());
  return same.length > 1 || signWords.includes(type.CodeName.toLowerCase()) ? fullName(type) : type.CodeName;
}
export function typeEnd(model: ModelJson, type: NodeTypeJson): RuleEnd {
  return { nodeId: null, typeId: type.Id, typeName: nameToWrite(type, Object.values(model.NodeTypes)), reach: "itself", via: null };
}
export const nodeEnd = (id: string): RuleEnd => ({ nodeId: id.toLowerCase(), typeId: null, typeName: null, reach: "itself", via: null });

/** The types a node of one of these can be of: they and those inheriting them, and the types all of those share with others. */
function kindsOf(model: ModelJson, typeIds: string[]): Set<string> {
  const lines = Object.values(model.NodeTypes).map((t) => ({ id: t.Id, line: lineage(model, t.Id) }));
  const out = new Set<string>();
  for (const { line } of lines) if (typeIds.some((id) => line.has(id))) line.forEach((id) => out.add(id));
  return out;
}
/** The types at the other end of a relation property, as the relation says it. */
export const otherTypes = (relation: RelationJson, property: PropertyJson) => (property.FromTargetToSource ? relation.SourceTypes : relation.TargetTypes);
/** The types a rule on this end can name. */
export function typesToName(model: ModelJson, relation: RelationJson, property: PropertyJson, baseTypeId: string): NodeTypeJson[] {
  const others = otherTypes(relation, property);
  const kinds = kindsOf(model, others);
  // what every one of them inherits says nothing: it is anything
  const lines = others.map((id) => lineage(model, id));
  return Object.values(model.NodeTypes)
    .filter((t) => t.Id !== baseTypeId && kinds.has(t.Id) && !(lines.length > 0 && !others.includes(t.Id) && lines.every((line) => line.has(t.Id))))
    .sort((a, b) => a.CodeName.localeCompare(b.CodeName));
}

/** The trees in which the nodes at the other end can be below something; the relation itself first, when it is one. */
export function treesOf(model: ModelJson, relation: RelationJson, property: PropertyJson): RelationJson[] {
  const kinds = kindsOf(model, otherTypes(relation, property));
  const isTree = (r: RelationJson) => {
    if (r.RelationType !== "OneToMany" || !r.TargetTypes.some((id) => kinds.has(id))) return false;
    const above = kindsOf(model, r.SourceTypes);
    return r.TargetTypes.some((id) => above.has(id));
  };
  const trees = Object.values(model.Relations).filter((r) => r.Id !== relation.Id && isTree(r));
  return isTree(relation) ? [relation, ...trees] : trees;
}

/** The ends of a relation that can have rules, each with the types that have it, the one declaring it first. */
export function endsOf(model: ModelJson, relation: RelationJson): { owner: NodeTypeJson; property: PropertyJson; types: NodeTypeJson[] }[] {
  const out: { owner: NodeTypeJson; property: PropertyJson; types: NodeTypeJson[] }[] = [];
  const all = Object.values(model.NodeTypes);
  for (const owner of all) {
    for (const property of Object.values(owner.Properties)) {
      if (property.PropertyType !== "Relation" || property.RelationId !== relation.Id || property.Internal) continue;
      const heirs = all.filter((t) => t.Id !== owner.Id && lineage(model, t.Id).has(owner.Id)).sort((a, b) => a.CodeName.localeCompare(b.CodeName));
      out.push({ owner, property, types: [owner, ...heirs] });
    }
  }
  return out;
}

export interface RuleEntry {
  type: NodeTypeJson;
  owner: NodeTypeJson;
  property: PropertyJson;
  text: string;
  overridden: boolean;
}
/** Every rule set on a relation, by the type that says it. */
export function rulesOf(model: ModelJson, relation: RelationJson): RuleEntry[] {
  const out: RuleEntry[] = [];
  for (const owner of Object.values(model.NodeTypes)) {
    for (const property of Object.values(owner.Properties)) {
      if (property.PropertyType !== "Relation" || property.RelationId !== relation.Id) continue;
      for (const type of Object.values(model.NodeTypes)) {
        const { value, overridden } = ownPropertySetting(model, type.Id, property, owner.Id, "Rules");
        if (typeof value === "string" && value.trim()) out.push({ type, owner, property, text: value, overridden });
      }
    }
  }
  return out.sort((a, b) => a.type.CodeName.localeCompare(b.type.CodeName));
}
