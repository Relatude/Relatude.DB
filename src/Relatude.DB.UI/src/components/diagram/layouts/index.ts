import { IconAffiliate, IconGridDots, IconHierarchy2, IconTopologyStar3 } from "@tabler/icons-react";
import type { LayoutMode } from "./methods";

export type { EdgeKind, LayoutBox, LayoutEdge } from "./graph";
export { defaultSpacing, spacings, type LayoutMode } from "./methods";

/**
 * The four ways the boxes can be arranged. Each is a published method rather than a house rule, and
 * each answers a different question about a model: what inherits and holds what, which types cluster
 * together, how the whole thing looks laid out on a grid, and how far apart any two types really are.
 * All four write x and y straight onto the boxes and nothing else in the diagram knows which one ran;
 * the lines are then routed round them the same way whichever it was, and anything can be dragged
 * afterwards.
 */
export interface LayoutInfo {
  id: LayoutMode;
  label: string;
  hint: string;
  icon: typeof IconHierarchy2;
}

export const layouts: LayoutInfo[] = [
  {
    id: "sugiyama",
    label: "Layered",
    hint: "Sugiyama: layers down the model's own direction, parents above children and sources above targets, ordered to cross as little as it can",
    icon: IconHierarchy2,
  },
  {
    id: "force",
    label: "Force",
    hint: "Fruchterman-Reingold: boxes push apart, lines pull together, cooling into a rest - clusters fall out of the relations",
    icon: IconAffiliate,
  },
  {
    id: "orthogonal",
    label: "Orthogonal",
    hint: "Topology-Shape-Metrics: boxes on a grid, each beside or above a neighbour, so most lines are one straight run",
    icon: IconGridDots,
  },
  {
    id: "stress",
    label: "Stress",
    hint: "Stress majorization with PRISM: distance on screen follows distance through the model, then the boxes are made room for",
    icon: IconTopologyStar3,
  },
];

export function isLayoutMode(value: string | null): value is LayoutMode {
  return layouts.some((l) => l.id === value);
}
