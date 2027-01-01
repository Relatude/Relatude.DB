// The names of nodes a setting holds by id: a type's access group, the collection a node is in.
//
// A form asks for one id at a time as it is drawn, so the ids asked for in one go are sent together,
// and what was answered is kept for the page. A database that is closed is never asked: ids are then
// shown as they are.

import { useEffect, useSyncExternalStore } from "react";
import { fetchNodeRefs, lookupNodes, type NodeRef } from "./query";

export const emptyGuid = "00000000-0000-0000-0000-000000000000";
const guidPattern = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;
export const isGuid = (text: string) => guidPattern.test(text);

// NodeConstants.BaseUserGroupId and BaseCollectionId
export const userGroupType = "afd3b9e4-7565-49ae-ac3b-ed20b5ccfe6a";
export const collectionType = "be94c359-2b08-4f58-b116-bb5fef89a5cc";

/** The groups every database has (NodeConstants.UserGroupEveryone and the two beside it), which no node stands for. */
export const builtInGroups = [
  { id: "11111111-1111-1111-1111-111111111111", name: "Everyone", hint: "visitors who are not signed in too" },
  { id: "22222222-2222-2222-2222-222222222222", name: "Members", hint: "every signed-in user" },
  { id: "ffffffff-ffff-ffff-ffff-ffffffffffff", name: "Administrators", hint: "users of the type Admin" },
];
export const builtInGroup = (id: unknown) => (typeof id === "string" ? builtInGroups.find((g) => g.id === id.toLowerCase()) : undefined);

/** A node's name, told apart from a built-in group's where it is the same: many databases have "Members" of their own. */
export const ownName = (name: string) => (builtInGroups.some((g) => g.name.toLowerCase() === name.toLowerCase()) ? name + " (this database's own)" : name);

/** How many of a database's groups a field lists itself; past that they are searched for. */
export const listedGroups = 50;

interface Names {
  /** by id in lower case; null for an id no node has */
  known: Map<string, NodeRef | null>;
  wanted: Set<string>;
  /** the first groups by name, null until they are read, or when they could not be */
  groups: NodeRef[] | null;
  groupsReadAt: number;
  /** nothing is asked before this, after an answer that did not come */
  askAfter: number;
}

const stores = new Map<string, Names>();
const listeners = new Set<() => void>();
let version = 0;

function namesOf(storeId: string): Names {
  let names = stores.get(storeId);
  if (!names) stores.set(storeId, (names = { known: new Map(), wanted: new Set(), groups: null, groupsReadAt: 0, askAfter: 0 }));
  return names;
}
function changed() {
  version++;
  listeners.forEach((l) => l());
}
function subscribe(listener: () => void) {
  listeners.add(listener);
  return () => void listeners.delete(listener);
}

/** Puts a node that was just chosen among the names, so its field shows it without asking. */
export function rememberNode(storeId: string, node: NodeRef) {
  namesOf(storeId).known.set(node.id.toLowerCase(), node);
  changed();
}

/** Draws the component again when names arrive. */
export function useNodeNames() {
  return useSyncExternalStore(subscribe, () => version);
}

/** A node by its id: undefined while it is asked for, null when no node has the id. For a component that calls useNodeNames. */
export function nodeOfId(storeId: string, id: string): NodeRef | null | undefined {
  const names = namesOf(storeId);
  const key = id.toLowerCase();
  const node = names.known.get(key);
  if (node === undefined && isGuid(id) && !names.wanted.has(key) && Date.now() >= names.askAfter) {
    if (names.wanted.size === 0) window.setTimeout(() => void ask(storeId, names), 0);
    names.wanted.add(key);
  }
  return node;
}

async function ask(storeId: string, names: Names) {
  const ids = [...names.wanted];
  try {
    const found = await fetchNodeRefs(storeId, ids);
    for (const id of ids) names.known.set(id, found.find((n) => n.id.toLowerCase() === id) ?? null);
  } catch {
    names.askAfter = Date.now() + 5000; // closed meanwhile, say: the ids are shown
  }
  names.wanted.clear();
  changed();
}

/** The database's own user groups by name, read again when a form opens. Null while they are not known. */
export function useUserGroups(storeId: string, open: boolean): NodeRef[] | null {
  useNodeNames();
  useEffect(() => {
    if (!open) return;
    const names = namesOf(storeId);
    if (Date.now() - names.groupsReadAt < 5000) return; // the fields of one form share a read
    names.groupsReadAt = Date.now();
    lookupNodes(storeId, [userGroupType], "", listedGroups).then(
      (groups) => {
        names.groups = groups;
        for (const g of groups) names.known.set(g.id.toLowerCase(), g);
        changed();
      },
      () => void (names.groupsReadAt = 0),
    );
  }, [storeId, open]);
  return open ? namesOf(storeId).groups : null;
}

/** Forgets what is known of a database: it was closed or opened, and may be another one's content now. */
export function forgetNames(storeId: string) {
  if (stores.delete(storeId)) changed();
}
