import type { PreferredAxis } from "../router";
import { fruchtermanReingold } from "./force";
import type { LayoutBox, LayoutEdge } from "./graph";
import { orthogonalLayout } from "./orthogonal";
import { stressLayout } from "./stress";
import { sugiyama } from "./sugiyama";

export type { EdgeKind } from "./graph";
export type LayoutMode = "sugiyama" | "force" | "orthogonal" | "stress";

export interface LayoutMethod {
  /** Which way the router prefers to leave a box when the other one is beside and above it. */
  axis: PreferredAxis;
  run: (boxes: LayoutBox[], edges: LayoutEdge[], spacing: number) => void;
}

/** The methods without their names and icons, which the worker that runs them has no use for. */
export const methods: Record<LayoutMode, LayoutMethod> = {
  sugiyama: { axis: "v", run: sugiyama },
  force: { axis: "auto", run: fruchtermanReingold },
  orthogonal: { axis: "auto", run: orthogonalLayout },
  stress: { axis: "auto", run: stressLayout },
};

/**
 * How much room the arrangements leave around the boxes: the steps the two spacing buttons walk
 * through, 1 being what each method is tuned at. Compact fits a big model on a screen; spaced out
 * gives the lines between the boxes room to be told apart. Below about 0.5 the lines start going
 * round pairs of boxes rather than between them - there is no lane left - which is part of what the
 * tightest steps look like.
 */
export const spacings = [0.35, 0.45, 0.6, 0.8, 1, 1.3, 1.7, 2.2, 3];
export const defaultSpacing = spacings.indexOf(1);
