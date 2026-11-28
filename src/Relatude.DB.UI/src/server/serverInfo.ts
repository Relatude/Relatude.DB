import { send } from "./channel";

export interface DatabaseInfo {
  id: string;
  name: string;
  state: string; // Closed | Open | Opening | Closing | Error | Disposed
  nodeCount?: number | null;
  /** file conversions still owed: running plus queued. Rides the container broadcast, so the nav
      badge stays live without the Conversions page having to be open. */
  conversionCount?: number;
  /** background tasks still owed: pending plus running, across both queues. Rides the same broadcast. */
  taskCount?: number;
  /**
   * The open revert window, if one is - begun here, from code or from the CLI alike. Rides the
   * broadcast so every page can say so the moment it happens (see server/revert.ts).
   */
  revertWindow?: { timestamp: string; begunUtc: string } | null;
}

/**
 * A set of settings the application registers for itself (ICustomSettingsDefinition on the server): a tab
 * of its own beside the server settings, or beside each database's settings for a set per database.
 */
export interface CustomSettingsTab {
  /** the set's file key, which names it */
  key: string;
  title: string;
  scope: "server" | "database";
  /** a name mapped to a glyph, as a settings section's is */
  icon: string;
}

export interface ServerInfo {
  version: string;
  upTimeMs: number;
  containers: DatabaseInfo[];
  /** the tabs of custom settings; absent from a server that has none to offer */
  customSettings?: CustomSettingsTab[];
  /** links a library adds to the menu, above the signed-in user (IAdminUILink): an application beside the database, such as a CMS */
  adminLinks?: AdminLink[];
}

/** A link to an application beside the database, at the foot of the menu: opened in a window of its own. */
export interface AdminLink {
  label: string;
  url: string;
  hint?: string | null;
  /** the window's name, so every click comes to the one window; none for a new window each time */
  target?: string | null;
}

export function fetchServerInfo(): Promise<ServerInfo> {
  return send<ServerInfo>("server.info");
}

/**
 * Who is looking at the admin UI. Two ways in, and they are not the same thing: a token is a session
 * that can be ended, while the localhost bypass (NoLoginRequiredForLocalhost) is not one - there is
 * nothing to log out of, so the UI must not offer it.
 */
export interface WhoAmI {
  userName: string | null;
  viaLocalhost: boolean;
  /** How the session was opened: "master" or "license" (a Relatude.License account); null under the bypass. */
  via: "master" | "license" | null;
  canLogOut: boolean;
  machine: string;
}

export function fetchWhoAmI(): Promise<WhoAmI> {
  return send<WhoAmI>("server.whoami");
}
