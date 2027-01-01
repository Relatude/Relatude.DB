import { methods, spacings, type EdgeKind, type LayoutMode } from "./layouts/methods";
import { crossingGaps, routeAll, routeMargin, routeTouches, validManual, type Gap, type Pt, type Route, type RouteRect } from "./router";

/** How much of a horizontal line is left out either side of a line crossing it. */
export const gapRadius = 3.5;

export interface ArrangedEdge {
  id: string;
  from: string;
  to: string;
  kind: EdgeKind;
}

/** Lines a hand has placed, by edge id. */
export type HandLines = Record<string, Pt[]>;

export type Question =
  /** Where the boxes go, and the lines round them. `moved` is where a hand has put boxes instead. */
  | { kind: "arrange"; seq: number; boxes: RouteRect[]; edges: ArrangedEdge[]; layout: LayoutMode; spacing: number; moved: Record<string, Pt>; lines: HandLines }
  /** The lines again, for boxes at other places: every one, or with `gentle` those the moved boxes disturb. `line` is the one being pushed. */
  | { kind: "route"; seq: number; at: Record<string, Pt>; gentle: boolean; lines: HandLines; line: string | null };

export type Answer =
  | { kind: "places"; seq: number; places: Record<string, Pt> }
  /** `changed` are the lines that differ from the answer before, or with `all` every line there is. */
  | { kind: "routes"; seq: number; all: boolean; changed: Route[]; gaps: Map<string, Gap[]> };

/**
 * Answers where boxes and lines go, keeping the lines it found last: a step of a drag then finds only
 * the lines it disturbs again. Runs in a worker, as a large model takes seconds.
 */
export function createArranger(clearance: number): (question: Question, answer: (a: Answer) => void) => void {
  let boxes: RouteRect[] = [];
  let edges: ArrangedEdge[] = [];
  let layout: LayoutMode = "sugiyama";
  /** the boxes as they were when the lines were found */
  let routedFor = new Map<string, RouteRect>();
  let routes = new Map<string, Route>();
  let gaps = new Map<string, Gap[]>();

  function route(gentle: boolean, lines: HandLines, line: string | null): Route[] {
    const byId = new Map(boxes.map((b) => [b.id, b]));
    const manual = new Map<string, Pt[]>();
    for (const e of edges) {
      const points = lines[e.id];
      // the line under the hand is where the hand has it; it is judged when let go
      if (points && (e.id === line || validManual(points, byId.get(e.from), byId.get(e.to), boxes))) manual.set(e.id, points);
    }
    const keep = new Map<string, Route>();
    const moved = boxes.filter((b) => {
      const was = routedFor.get(b.id);
      return !was || was.x !== b.x || was.y !== b.y;
    });
    if (gentle || moved.length === 0) {
      const disturbed = new Set(moved.map((b) => b.id));
      const reach = moved.map((b) => ({ ...b, x: b.x - routeMargin, y: b.y - routeMargin, w: b.w + 2 * routeMargin, h: b.h + 2 * routeMargin }));
      for (const e of edges) {
        const r = routes.get(e.id);
        if (!r || r.manual || manual.has(e.id) || disturbed.has(e.from) || disturbed.has(e.to)) continue;
        if (!reach.some((box) => routeTouches(r.points, box))) keep.set(e.id, r);
      }
    }
    const routed = routeAll(boxes, edges, manual, keep, methods[layout].axis);
    const changed: Route[] = [];
    for (const [id, r] of routed) {
      const before = routes.get(id);
      if (before && before.orthogonal === r.orthogonal && before.manual === r.manual && samePoints(before.points, r.points)) routed.set(id, before);
      else changed.push(r);
    }
    if (changed.length > 0) gaps = crossingGaps(routed.values(), clearance);
    routes = routed;
    routedFor = byId;
    return changed;
  }

  return (q, answer) => {
    if (q.kind === "arrange") {
      boxes = q.boxes.map((b) => ({ ...b }));
      edges = q.edges;
      layout = q.layout;
      // the page may have passed over the last answers for this question, so it is told every line
      routes = new Map();
      gaps = new Map();
      routedFor = new Map();
      methods[layout].run(boxes, edges, spacings[q.spacing]);
      answer({ kind: "places", seq: q.seq, places: Object.fromEntries(boxes.map((b) => [b.id, { x: b.x, y: b.y }])) });
      boxes = boxes.map((b) => ({ ...b, ...q.moved[b.id] }));
      const changed = route(false, q.lines, null);
      answer({ kind: "routes", seq: q.seq, all: true, changed, gaps });
      return;
    }
    boxes = boxes.map((b) => ({ ...b, ...q.at[b.id] }));
    const changed = route(q.gentle, q.lines, q.line);
    answer({ kind: "routes", seq: q.seq, all: false, changed, gaps });
  };
}

function samePoints(a: Pt[], b: Pt[]): boolean {
  return a.length === b.length && a.every((p, i) => p.x === b[i].x && p.y === b[i].y);
}
