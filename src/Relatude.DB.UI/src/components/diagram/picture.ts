import type { Selection } from "../DatamodelEditors";
import { svgOf, usesCurrentColor } from "../../server/icons";
import { gapRadius, type Answer, type HandLines } from "./arrange";
import { startArranger } from "./arranger";
import { createDiagramGl, rgba, type DiagramGl } from "./gl";
import type { LayoutMode } from "./layouts/methods";
import { badgePlace, boxItems, fit, labelItem, markTitle, marksOf, readTheme, rowAt, rowsTop, strokeOf, type BoxLook, type Theme } from "./look";
import { headerHeight, rowHeight, type Box, type Edge } from "./model";
import { borderPoint, followBoxes, labelPlace, moveSegment, orthoRuns, resample, simplify, validManual, type Gap, type Pt, type Route, type RouteRect } from "./router";
import { createSprites, type Drawing, type Sprites } from "./sprites";
import { joinMeshes, meshOf, type Mesh } from "./strokes";

/** What to draw, and how it is told apart. New boxes, edges, layout or spacing are arranged anew. */
export interface Content {
  boxes: Box[];
  edges: Edge[];
  layout: LayoutMode;
  spacing: number;
  /** where a hand has put boxes, by type id */
  positions: Record<string, Pt>;
  /** lines a hand has placed, by edge id */
  lines: HandLines;
  open: Set<string>;
  color: (box: Box) => string;
  /** the icon of a type, as the model has it */
  icon: (typeId: string) => string | null;
  picked: Set<string>;
  selectedType: string | null;
  selectedProperty: string | null;
  selectedRelation: string | null;
  query: string;
  panMode: boolean;
  /** counts the rearrangements asked for: the view follows the boxes of one to where they go */
  rearranged: number;
}

export interface PictureEvents {
  select(selection: Selection): void;
  pick(ids: Set<string>): void;
  moved(positions: Record<string, Pt>): void;
  /** a line placed by hand, or null for one handed back to the router */
  line(id: string, points: Pt[] | null): void;
  toggle(typeId: string): void;
  /** whether an arrangement is taking long enough to say so */
  working(on: boolean): void;
}

/** The drawing as it is on screen, for a file of it. */
export interface Snapshot {
  width: number;
  height: number;
  view: View;
  boxes: { box: Box; x: number; y: number; look: BoxLook; selected: boolean; alpha: number }[];
  lines: { edge: Edge; points: Pt[]; gaps: Gap[] | undefined; orthogonal: boolean; highlighted: boolean; alpha: number }[];
}

export interface DiagramPicture {
  show(content: Content): void;
  zoom(factor: number): void;
  fit(): void;
  /** Glides to where everything is in view. */
  glideToFit(): void;
  snapshot(): Snapshot;
  dispose(): void;
}

/** The drawing is panned to (x, y) and scaled by k. */
export interface View {
  x: number;
  y: number;
  k: number;
}

const moveMs = 520;
/** How long the boxes wait for their lines, to set out together. */
const waitForLinesMs = 250;
const ease = (p: number) => 1 - Math.pow(1 - Math.min(1, Math.max(0, p)), 3);
const blendPoints = 16;
/** How near a line counts as on it. */
const lineReach = 6;
const boxPad = 6;
/** The baseline of a line's name in its picture. */
const nameBase = 11;

type Hit = { kind: "box"; box: Box; x: number; y: number; row: number | "footer" | null } | { kind: "line"; edge: Edge; seg: number | null };

type Drag =
  | { kind: "pan"; sx: number; sy: number; ox: number; oy: number }
  | { kind: "band"; x0: number; y0: number; x1: number; y1: number; add: boolean }
  | { kind: "boxes"; id: string; from: Map<string, Pt>; sx: number; sy: number; moved: boolean; additive: boolean }
  | { kind: "line"; edge: Edge; seg: number; points: Pt[]; now: Pt[]; sx: number; sy: number; moved: boolean }
  | { kind: "press"; hit: Hit };

interface DrawnLine {
  points: Pt[];
  /** right-angled, so rounded, broken at crossings and a handle to push */
  orthogonal: boolean;
  gaps: Gap[] | undefined;
  moving?: boolean;
}
type Lines = Extract<Answer, { kind: "routes" }>;
interface KeptMesh {
  points: Pt[];
  gaps: Gap[] | undefined;
  /** its pieces are handles */
  orthogonal: boolean;
  /** on its way to where it belongs, as evenly spaced points */
  moving: boolean;
  key: string;
  mesh: Mesh;
}

/**
 * The diagram drawn with WebGL: the lines as one mesh, the boxes and names as textures the browser's own
 * text was drawn on. Nothing of it is in React: it is told what to draw by `show`, and moves, zooms and
 * drags by itself, saying what came of it. Null where the browser has no WebGL 2.
 */
export function createDiagramPicture(canvas: HTMLCanvasElement, band: HTMLElement, marks: Record<string, string>, events: PictureEvents): DiagramPicture | null {
  let gl = createDiagramGl(canvas);
  if (!gl) return null;
  let sprites: Sprites;
  let content: Content | null = null;
  let theme: Theme = readTheme(canvas);
  let version = 0; // of the theme and of the icons that have come, which the pictures depend on
  let size = { width: 1, height: 1, dpr: 1 };
  let view: View = { x: 20, y: 20, k: 1 };
  let viewMove: { from: View; to: View; start: number } | null = null;
  let zoomedAt = -1e9;
  let raf = 0;
  let disposed = false;

  let byId = new Map<string, Box>();
  /** where the arrangement put the boxes, before any hand */
  let arranged: Record<string, Pt> = {};
  /** where the boxes belong */
  let goals = new Map<string, Pt>();
  let travel: { from: Map<string, Pt>; start: number } | null = null;
  let routes = new Map<string, Route>();
  let gaps = new Map<string, Gap[]>();
  /** where the boxes were when the lines were found */
  let routedAt = new Map<string, Pt>();
  let blend: { from: Map<string, Pt[]>; to: Map<string, Pt[]>; start: number } | null = null;
  let meshes = new Map<string, KeptMesh>();
  let linesDirty = true;
  let first = true;

  /** places on their way to being the goals, held back a moment so that the lines set out with the boxes */
  let coming: { seq: number; goals: Map<string, Pt>; follow: boolean; timer: number } | null = null;
  /** lines that have come and are not taken yet, as the boxes are on their way; each is a change to the one before */
  let waiting: { lines: Lines; at: Map<string, Pt> }[] = [];
  /** the lines known are of another arrangement, so they are drawn straight until the new ones come */
  let straightened = false;
  const asked = new Map<number, { at: Map<string, Pt>; smooth: boolean }>();
  let arranging = 0; // the arrangement being worked out, by its number
  let routeAgain = false;
  let follow = false;
  let workingTimer = 0;

  let drag: Drag | null = null;
  let hover: Hit | null = null;
  let lastLineClick: { id: string; at: number } | null = null;
  const iconSvgs = new Map<string, string | null>();

  const arranger = startArranger(answered);

  // ---- what is asked and answered ----

  function arrange() {
    const c = content!;
    if (coming) {
      clearTimeout(coming.timer);
      follow ||= coming.follow;
      coming = null;
    }
    waiting = [];
    asked.clear();
    arranging = arranger.arrange({
      kind: "arrange",
      boxes: c.boxes.map((b) => ({ id: b.id, x: 0, y: 0, w: b.w, h: b.h })),
      edges: c.edges.map((e) => ({ id: e.id, from: e.from, to: e.to, kind: e.kind })),
      layout: c.layout,
      spacing: c.spacing,
      moved: c.positions,
      lines: c.lines,
    });
    routeAgain = false;
    clearTimeout(workingTimer);
    workingTimer = window.setTimeout(() => events.working(true), 300);
  }

  /** Asks for the lines round the boxes at `at`: all of them anew and travelling there when smooth, else only those disturbed. */
  function askLines(at: Map<string, Pt>, smooth: boolean): number {
    if (arranging) {
      routeAgain = true;
      return 0;
    }
    const pushed = drag?.kind === "line" && drag.moved ? drag : null;
    const seq = arranger.route({
      kind: "route",
      at: Object.fromEntries(at),
      gentle: !smooth,
      lines: pushed ? { ...content!.lines, [pushed.edge.id]: pushed.now } : content!.lines,
      line: pushed ? pushed.edge.id : null,
    });
    asked.set(seq, { at: new Map(at), smooth });
    return seq;
  }

  function answered(a: Answer) {
    if (!content || disposed) return;
    if (a.kind === "places") {
      // what is held was held where the last arrangement had it
      if (drag?.kind === "boxes" || drag?.kind === "line") drag = null;
      arranged = a.places;
      const places = placesOf(content);
      asked.set(a.seq, { at: places, smooth: true });
      wait(a.seq, places, follow);
      follow = false;
      return;
    }
    if (a.seq === arranging) {
      arranging = 0;
      clearTimeout(workingTimer);
      events.working(false);
    }
    const question = asked.get(a.seq);
    for (const seq of asked.keys()) if (seq <= a.seq) asked.delete(seq);
    waiting.push({ lines: a, at: question?.at ?? new Map(goals) });
    if (coming?.seq === a.seq) settle(true);
    else if (!coming && !travel) takeLines(question?.smooth ?? false);
    if (routeAgain && !arranging) {
      routeAgain = false;
      askLines(goals, false);
    }
    invalidate();
  }

  function wait(seq: number, to: Map<string, Pt>, following: boolean) {
    if (coming) clearTimeout(coming.timer);
    coming = { seq, goals: to, follow: following || (coming?.follow ?? false), timer: window.setTimeout(() => settle(false), waitForLinesMs) };
  }

  /** The places that were coming are where the boxes belong now: they set out, with their lines when those have come. */
  function settle(withLines: boolean) {
    const c = coming;
    if (!c) return;
    coming = null;
    clearTimeout(c.timer);
    const now = performance.now();
    const before = new Map<string, Pt>();
    for (const b of content!.boxes) {
      const p = placeOf(b.id, now);
      if (p) before.set(b.id, p);
    }
    const moves = [...c.goals].some(([id, p]) => before.has(id) && (Math.abs(before.get(id)!.x - p.x) > 0.5 || Math.abs(before.get(id)!.y - p.y) > 0.5));
    const from = linesNow(now);
    goals = c.goals;
    travel = moves ? { from: before, start: now } : null;
    if (withLines) applyLines();
    else if (moves || first) straightened = true;
    if (!first) startBlend(from, now);
    if (first && goals.size > 0) {
      first = false;
      const v = fitView();
      if (v) view = v;
    } else if (c.follow) glideToFit();
    linesDirty = true;
    invalidate();
  }

  /** Takes the lines that have come, the ones drawn now travelling to them when smooth. */
  function takeLines(smooth: boolean) {
    const now = performance.now();
    const from = smooth ? linesNow(now) : null;
    applyLines();
    if (from) startBlend(from, now);
    linesDirty = true;
  }
  function applyLines() {
    const pushed = drag?.kind === "line" && drag.moved ? drag.edge.id : null;
    for (const w of waiting) {
      if (w.lines.all) routes = new Map();
      for (const r of w.lines.changed) if (r.id !== pushed) routes.set(r.id, r);
      gaps = w.lines.gaps;
      routedAt = w.at;
      straightened = false;
    }
    waiting = [];
  }

  /** The lines as they are drawn now, as points to set out from. */
  function linesNow(now: number): Map<string, Pt[]> {
    const from = new Map<string, Pt[]>();
    for (const e of content!.edges) {
      const l = lineOf(e, now);
      if (l) from.set(e.id, resample(l.points, blendPoints));
    }
    return from;
  }
  function startBlend(from: Map<string, Pt[]>, start: number) {
    const to = new Map<string, Pt[]>();
    for (const e of content!.edges) {
      if (!from.has(e.id)) continue;
      const points = (straightened ? undefined : routes.get(e.id)?.points) ?? straight(e, goals);
      if (points) to.set(e.id, resample(points, blendPoints));
    }
    blend = { from, to, start };
  }

  // ---- where things are ----

  const placesOf = (c: Content) => new Map(c.boxes.filter((b) => arranged[b.id]).map((b) => [b.id, c.positions[b.id] ?? arranged[b.id]]));

  function placeOf(id: string, now: number): Pt | undefined {
    const p = goals.get(id);
    const from = travel?.from.get(id);
    if (!p || !from) return p;
    const t = ease((now - travel!.start) / moveMs);
    return { x: from.x + (p.x - from.x) * t, y: from.y + (p.y - from.y) * t };
  }
  function rectOf(id: string, at: Map<string, Pt>): RouteRect | null {
    const b = byId.get(id);
    const p = at.get(id);
    return b && p ? { id, x: p.x, y: p.y, w: b.w, h: b.h } : null;
  }
  const everyRect = () => content!.boxes.map((b) => rectOf(b.id, goals)).filter((r) => r !== null);

  function straight(e: Edge, at: Map<string, Pt>): Pt[] | null {
    const a = rectOf(e.from, at);
    const b = rectOf(e.to, at);
    if (!a || !b) return null;
    if (e.from === e.to) return [{ x: a.x + a.w, y: a.y + 20 }, { x: a.x + a.w + 26, y: a.y + 20 }, { x: a.x + a.w + 26, y: a.y + a.h - 20 }, { x: a.x + a.w, y: a.y + a.h - 20 }];
    return [borderPoint(a, { x: b.x + b.w / 2, y: b.y + b.h / 2 }), borderPoint(b, { x: a.x + a.w / 2, y: a.y + a.h / 2 })];
  }

  function lineOf(e: Edge, now: number): DrawnLine | null {
    if (drag?.kind === "line" && drag.edge.id === e.id) return { points: drag.now, orthogonal: true, gaps: gaps.get(e.id) };
    const from = blend?.from.get(e.id);
    const to = blend?.to.get(e.id);
    if (from && to) {
      const t = ease((now - blend!.start) / moveMs);
      if (t < 1) return { points: from.map((p, i) => ({ x: p.x + (to[i].x - p.x) * t, y: p.y + (to[i].y - p.y) * t })), orthogonal: false, gaps: undefined, moving: true };
    }
    const r = straightened ? undefined : routes.get(e.id);
    if (r) {
      const [a, b] = [shift(e.from), shift(e.to)];
      if (!a && !b) return { points: r.points, orthogonal: r.orthogonal, gaps: travel ? undefined : gaps.get(e.id) };
      if (r.orthogonal) return { points: followBoxes(r.points, a ?? { x: 0, y: 0 }, b ?? { x: 0, y: 0 }), orthogonal: true, gaps: undefined };
    }
    const points = straight(e, travel ? new Map([e.from, e.to].flatMap((id) => (goals.has(id) ? [[id, placeOf(id, now)!] as const] : []))) : goals);
    return points && { points, orthogonal: false, gaps: undefined };
  }
  /** How far a box has gone since the lines were found, null when it is where it was. */
  function shift(id: string): Pt | null {
    const p = goals.get(id);
    const q = routedAt.get(id);
    return p && q && (p.x !== q.x || p.y !== q.y) ? { x: p.x - q.x, y: p.y - q.y } : null;
  }

  // ---- the view ----

  function bounds(): RouteRect | null {
    let [x0, y0, x1, y1] = [Infinity, Infinity, -Infinity, -Infinity];
    for (const r of everyRect()) {
      x0 = Math.min(x0, r.x);
      y0 = Math.min(y0, r.y);
      x1 = Math.max(x1, r.x + r.w);
      y1 = Math.max(y1, r.y + r.h);
    }
    return x1 > x0 ? { id: "", x: x0, y: y0, w: x1 - x0, h: y1 - y0 } : null;
  }
  function fitView(): View | null {
    const b = content && bounds();
    if (!b) return null;
    const k = Math.min(1.25, Math.max(0.15, Math.min((size.width - 40) / b.w, (size.height - 40) / b.h)));
    return { k, x: (size.width - b.w * k) / 2 - b.x * k, y: (size.height - b.h * k) / 2 - b.y * k };
  }
  function glideToFit() {
    const to = fitView();
    if (!to) return;
    viewMove = { from: view, to, start: performance.now() };
    invalidate();
  }
  function zoomAt(factor: number, px: number, py: number) {
    viewMove = null;
    const k = Math.min(3, Math.max(0.1, view.k * factor));
    view = { k, x: px - ((px - view.x) * k) / view.k, y: py - ((py - view.y) * k) / view.k };
    zoomedAt = performance.now();
    invalidate();
  }

  // ---- drawing ----

  function invalidate() {
    if (!raf && !disposed) raf = requestAnimationFrame(draw);
  }

  function isHighlighted(e: Edge): boolean {
    const c = content!;
    return (c.selectedType !== null && (e.from === c.selectedType || e.to === c.selectedType)) || (e.kind === "relation" && c.selectedRelation !== null && e.id.startsWith(c.selectedRelation + ":"));
  }
  function isDim(e: Edge): boolean {
    const [a, b] = [byId.get(e.from)!, byId.get(e.to)!];
    const q = content!.query;
    return (a.ghost && b.ghost) || (q.length > 0 && !(a.type.CodeName.toLowerCase().includes(q) || b.type.CodeName.toLowerCase().includes(q)));
  }
  function boxAlpha(b: Box): number {
    const q = content!.query;
    if (q.length > 0 && !(b.type.CodeName.toLowerCase().includes(q) || b.rows.some((r) => r.name.toLowerCase().includes(q)))) return 0.25;
    return b.ghost ? 0.4 : 1;
  }

  function lookOf(b: Box): BoxLook {
    const c = content!;
    const name = c.icon(b.id);
    let svg: string | null = null;
    if (name) {
      const known = iconSvgs.get(name);
      if (known !== undefined) svg = known;
      else {
        iconSvgs.set(name, null);
        void svgOf(name).then((s) => {
          if (!s || disposed) return;
          iconSvgs.set(name, s);
          sprites.load([tinted(s)]);
          newLooks();
        });
      }
    }
    return {
      color: c.color(b),
      icon: svg && tinted(svg),
      disc: svg !== null && !usesCurrentColor(svg),
      open: c.open.has(b.id),
      selectedProperty: b.rows.some((r) => r.id === c.selectedProperty) ? c.selectedProperty : null,
    };
  }
  const tinted = (svg: string) => (usesCurrentColor(svg) ? svg.replace(/currentColor/gi, "#ffffff") : svg);

  // the pictures' keys and looks, which only a new content, theme or icon changes
  let drawings = new Map<string, { drawing: Drawing; look: BoxLook }>();
  const names = new Map<string, Drawing>();
  function newLooks() {
    version++;
    drawings = new Map();
    names.clear();
    invalidate();
  }
  function drawingOf(b: Box): { drawing: Drawing; look: BoxLook } {
    let d = drawings.get(b.id);
    if (!d) {
      const look = lookOf(b);
      const key = [version, look.color, look.icon ? 1 : 0, look.open, look.selectedProperty, b.type.CodeName, b.type.ModelType, b.type.IsInnerNode, b.more, ...b.rows.map((r) => r.name + ":" + r.propertyType + ":" + r.marks.join())].join("|");
      d = { look, drawing: { key, w: b.w, h: b.h, pad: boxPad, items: () => boxItems(b, look, theme, marks) } };
      drawings.set(b.id, d);
    }
    return d;
  }

  /** The name of a line as a picture, one for all lines of a kind with the same name. */
  function nameOf(e: Exclude<Edge, { kind: "inherits" }>): { id: string; drawing: Drawing } {
    const id = "name:" + e.kind + ":" + e.label;
    let drawing = names.get(id);
    if (!drawing) {
      const item = labelItem(e, theme);
      drawing = { key: String(version), w: fit(item.text, item.font, theme.family).width, h: 14, pad: 2, items: () => [{ ...item, y: nameBase }] };
      names.set(id, drawing);
    }
    return { id, drawing };
  }

  function buildLines(now: number) {
    const parts: Mesh[] = [];
    const next = new Map<string, KeptMesh>();
    for (const e of content!.edges) {
      const l = lineOf(e, now);
      if (!l) continue;
      const highlighted = isHighlighted(e);
      const alpha = isDim(e) ? 0.2 : 1;
      const key = `${highlighted}|${alpha}|${l.orthogonal}|${version}`;
      let k = meshes.get(e.id);
      if (!k || k.key !== key || k.points !== l.points || !sameGaps(k.gaps, l.gaps)) {
        const stroke = strokeOf(e, highlighted, theme);
        k = { points: l.points, gaps: l.gaps, orthogonal: l.orthogonal, moving: l.moving === true, key, mesh: meshOf(l.orthogonal ? orthoRuns(l.points, l.gaps, gapRadius) : [l.points], stroke, marksOf(e, l.points, stroke, theme), alpha) };
      }
      next.set(e.id, k);
      parts.push(k.mesh);
    }
    meshes = next;
    const all = joinMeshes(parts);
    gl!.setLines(all.vertices, all.indexes);
  }

  function drawPicture(id: string, d: Drawing, x: number, y: number, alpha: number, box: Parameters<DiagramGl["sprite"]>[0]["box"]) {
    const scale = view.k * size.dpr;
    const outerW = d.w + 2 * d.pad;
    const outerH = d.h + 2 * d.pad;
    let px = (view.x + (x - d.pad) * view.k) * size.dpr;
    let py = (view.y + (y - d.pad) * view.k) * size.dpr;
    const [w, h] = [outerW * scale, outerH * scale];
    if (px > canvas.width || py > canvas.height || px + w < 0 || py + h < 0) return;
    const s = sprites.get(id, d, theme.family);
    if (!s && !box) return;
    // at its own size a picture goes on whole pixels, or its text is smeared over two
    if (s && Math.abs(s.scale - scale) < 0.0001) {
      px = Math.round(px);
      py = Math.round(py);
    }
    gl!.sprite({ texture: s?.texture ?? null, x: px, y: py, w, h, u: s ? (outerW * s.scale) / s.width : 1, v: s ? (outerH * s.scale) / s.height : 1, alpha, scale, box });
  }

  function draw() {
    raf = 0;
    if (!content || !gl || disposed) return;
    const now = performance.now();
    let busy = false;
    if (viewMove) {
      const p = (now - viewMove.start) / moveMs;
      const t = ease(p);
      const { from, to } = viewMove;
      view = { x: from.x + (to.x - from.x) * t, y: from.y + (to.y - from.y) * t, k: from.k + (to.k - from.k) * t };
      zoomedAt = now;
      if (p >= 1) viewMove = null;
      busy = true;
    }
    if (travel) {
      busy = true;
      linesDirty = true;
      if (now - travel.start >= moveMs) travel = null;
    }
    if (blend) {
      busy = true;
      linesDirty = true;
      if (now - blend.start >= moveMs) blend = null;
    }
    if (waiting.length > 0 && !travel && !coming) {
      takeLines(!drag);
      busy = true;
    }
    const settled = now - zoomedAt > 120;
    if (!settled) busy = true;
    sprites.begin(view.k * size.dpr, settled, 6);
    gl.begin(canvas.width, canvas.height);
    if (linesDirty) {
      linesDirty = false;
      buildLines(now);
    }
    gl.lines(view.x * size.dpr, view.y * size.dpr, view.k * size.dpr);
    if (view.k > 0.22) {
      for (const e of content.edges) {
        const k = meshes.get(e.id);
        if (e.kind === "inherits" || !k) continue;
        const mid = k.points[k.points.length >> 1];
        const at = k.moving ? { x: mid.x, y: mid.y - 4, anchor: "middle" } : labelPlace(k.points);
        const { id, drawing } = nameOf(e);
        drawPicture(id, drawing, at.anchor === "middle" ? at.x - drawing.w / 2 : at.x, at.y - nameBase, isDim(e) ? 0.2 : 1, null);
      }
    }
    for (const b of content.boxes) {
      const p = placeOf(b.id, now);
      if (!p) continue;
      const { drawing, look } = drawingOf(b);
      const row = hover?.kind === "box" && hover.box.id === b.id && !drag ? hover.row : null;
      const top = row === null ? 0 : rowsTop + (row === "footer" ? b.rows.length : row) * rowHeight;
      drawPicture(b.id, drawing, p.x, p.y, boxAlpha(b), {
        w: b.w,
        h: b.h,
        pad: boxPad,
        head: rgba(look.color),
        dashed: b.type.IsInnerNode === true,
        selected: content.selectedType === b.id || content.picked.has(b.id),
        hover: row === null ? null : [top, top + rowHeight],
      });
    }
    sprites.end();
    if (busy || sprites.pending()) invalidate();
  }

  function resize() {
    const r = canvas.getBoundingClientRect();
    const dpr = window.devicePixelRatio || 1;
    size = { width: r.width, height: r.height, dpr };
    const w = Math.max(1, Math.round(r.width * dpr));
    const h = Math.max(1, Math.round(r.height * dpr));
    if (canvas.width !== w || canvas.height !== h) {
      canvas.width = w;
      canvas.height = h;
      // a canvas is emptied by a new size, so it is drawn again before the page is
      if (raf) cancelAnimationFrame(raf);
      draw();
    }
  }

  function takeTheme() {
    theme = readTheme(canvas);
    gl!.setColors({ stage: rgba(theme.stage), panel: rgba(theme.panel), border: rgba(theme.border), accent: rgba(theme.accent), hover: rgba(theme.hover) });
    linesDirty = true;
    newLooks();
  }

  function start() {
    sprites = createSprites(gl!, newLooks);
    sprites.load(Object.values(marks));
    takeTheme();
  }

  // ---- the hand ----

  function at(e: { clientX: number; clientY: number }): Pt {
    const r = canvas.getBoundingClientRect();
    return { x: (e.clientX - r.left - view.x) / view.k, y: (e.clientY - r.top - view.y) / view.k };
  }

  function hitAt(p: Pt): Hit | null {
    if (!content) return null;
    for (let i = content.boxes.length - 1; i >= 0; i--) {
      const b = content.boxes[i];
      const q = goals.get(b.id);
      if (q && p.x >= q.x && p.x <= q.x + b.w && p.y >= q.y && p.y <= q.y + b.h) {
        const [x, y] = [p.x - q.x, p.y - q.y];
        return { kind: "box", box: b, x, y, row: rowAt(b, content.open.has(b.id), x, y) };
      }
    }
    for (let i = content.edges.length - 1; i >= 0; i--) {
      const e = content.edges[i];
      const k = meshes.get(e.id);
      if (!k) continue;
      for (let s = k.points.length - 2; s >= 0; s--)
        if (distanceTo(p, k.points[s], k.points[s + 1]) <= lineReach) return { kind: "line", edge: e, seg: k.orthogonal ? s : null };
    }
    return null;
  }

  function setHover(h: Hit | null) {
    const same = h?.kind === hover?.kind && (h?.kind !== "box" || (hover?.kind === "box" && hover.box === h.box && hover.row === h.row));
    hover = h;
    if (!same) invalidate();
    canvas.style.cursor = !h ? "" : h.kind === "box" || h.seg === null ? (h.kind === "line" && !choice(h.edge) ? "" : "pointer") : isHorizontal(h.edge, h.seg) ? "ns-resize" : "ew-resize";
    const title = hintOf(h);
    if (canvas.title !== title) canvas.title = title;
  }
  function isHorizontal(e: Edge, seg: number): boolean {
    const p = meshes.get(e.id)!.points;
    return Math.abs(p[seg].y - p[seg + 1].y) < 0.01;
  }
  function hintOf(h: Hit | null): string {
    if (!h) return "";
    if (h.kind === "line") {
      if (h.seg === null) return "";
      return routes.get(h.edge.id)?.manual ? "Placed by hand. Drag a piece to move it; click the line twice to have it routed again" : "Drag a piece of the line to move it sideways";
    }
    const b = h.box;
    if (typeof h.row === "number") {
      const row = b.rows[h.row];
      // the row's marks are at the same places in the picture
      const mark = boxItems(b, drawingOf(b).look, theme, marks)
        .filter((i) => i.kind === "icon" && i.y > headerHeight && i.y > rowsTop + (h.row as number) * rowHeight && i.y < rowsTop + ((h.row as number) + 1) * rowHeight)
        .findIndex((i) => i.kind === "icon" && h.x >= i.x && h.x <= i.x + i.size);
      return mark < 0 ? "" : markTitle(row.marks[mark]);
    }
    const badge = h.y < headerHeight ? badgePlace(b, drawingOf(b).look.icon !== null, theme.family) : null;
    return badge && h.x >= badge.x && h.x <= badge.x + badge.w ? "Only exists embedded inside another node" : "";
  }

  /** What a click on a line opens; nothing for inheritance. */
  function choice(e: Edge): Selection | null {
    if (e.kind === "relation") return { kind: "relation", id: e.id.split(":")[0] };
    if (e.kind === "inherits") return null;
    return { kind: "property", id: e.propertyId, typeId: e.from };
  }

  function onDown(e: PointerEvent) {
    if (!content || drag) return;
    viewMove = null;
    const c = content;
    const p = at(e);
    const additive = e.shiftKey || e.ctrlKey || e.metaKey;
    const hit = e.button === 0 ? hitAt(p) : null;
    if (hit?.kind === "box" && hit.row !== null) drag = { kind: "press", hit };
    else if (hit?.kind === "box") {
      endTravel();
      let ids: string[];
      if (additive) {
        const next = new Set(c.picked);
        if (next.has(hit.box.id)) next.delete(hit.box.id);
        else next.add(hit.box.id);
        events.pick(next);
        // taken out of what is picked: there is nothing to drag by it
        if (!next.has(hit.box.id)) return;
        ids = [...next];
      } else if (c.picked.has(hit.box.id)) ids = [...c.picked];
      else {
        ids = [hit.box.id];
        if (c.picked.size > 0) events.pick(new Set());
      }
      drag = { kind: "boxes", id: hit.box.id, from: new Map(ids.flatMap((id) => (goals.has(id) ? [[id, goals.get(id)!] as const] : []))), sx: e.clientX, sy: e.clientY, moved: false, additive };
    } else if (hit?.kind === "line" && hit.seg !== null) {
      if (coming) settle(false);
      const points = meshes.get(hit.edge.id)!.points;
      drag = { kind: "line", edge: hit.edge, seg: hit.seg, points, now: points, sx: e.clientX, sy: e.clientY, moved: false };
    } else if (hit?.kind === "line" && choice(hit.edge)) drag = { kind: "press", hit };
    else if (e.button === 0 && (!c.panMode || additive)) drag = { kind: "band", x0: p.x, y0: p.y, x1: p.x, y1: p.y, add: c.panMode ? false : additive };
    else if (e.button <= 2) drag = { kind: "pan", sx: e.clientX, sy: e.clientY, ox: view.x, oy: view.y };
    else return;
    if (drag.kind === "pan") canvas.classList.add("grabbing");
    canvas.setPointerCapture(e.pointerId);
    invalidate();
  }

  /** Boxes still on their way are where they were going, as a hand takes hold of them. */
  function endTravel() {
    if (coming) settle(false);
    if (!travel && !blend) return;
    travel = null;
    blend = null;
    linesDirty = true;
  }

  function onMove(e: PointerEvent) {
    if (!content) return;
    const d = drag;
    if (!d) {
      setHover(hitAt(at(e)));
      return;
    }
    if (d.kind === "pan") {
      view = { ...view, x: d.ox + e.clientX - d.sx, y: d.oy + e.clientY - d.sy };
      invalidate();
    } else if (d.kind === "band") {
      const p = at(e);
      d.x1 = p.x;
      d.y1 = p.y;
      drawBand(d);
    } else if (d.kind === "boxes" || d.kind === "line") {
      // a move now would be undone by the arrangement that is being worked out
      if (arranging) return;
      const dx = (e.clientX - d.sx) / view.k;
      const dy = (e.clientY - d.sy) / view.k;
      if (Math.abs(e.clientX - d.sx) + Math.abs(e.clientY - d.sy) > 2) d.moved = true;
      if (!d.moved) return;
      if (d.kind === "boxes") for (const [id, from] of d.from) goals.set(id, { x: from.x + dx, y: from.y + dy });
      else {
        const [a, b] = [rectOf(d.edge.from, goals), rectOf(d.edge.to, goals)];
        if (!a || !b) return;
        const horizontal = Math.abs(d.points[d.seg].y - d.points[d.seg + 1].y) < 0.01;
        d.now = moveSegment(d.points, d.seg, horizontal ? dy : dx, a, b);
      }
      linesDirty = true;
      askLines(goals, false);
      invalidate();
    }
  }

  function drawBand(d: { x0: number; y0: number; x1: number; y1: number } | null) {
    band.hidden = !d;
    if (!d) return;
    band.style.left = view.x + Math.min(d.x0, d.x1) * view.k + "px";
    band.style.top = view.y + Math.min(d.y0, d.y1) * view.k + "px";
    band.style.width = Math.abs(d.x1 - d.x0) * view.k + "px";
    band.style.height = Math.abs(d.y1 - d.y0) * view.k + "px";
  }

  // let go, or the pointer taken away: a cancelled pointer carries no place, so a gesture ends where it was last seen
  function onUp(e: PointerEvent) {
    const d = drag;
    if (!d || !content) return;
    drag = null;
    canvas.classList.remove("grabbing");
    if (d.kind === "band") {
      drawBand(null);
      // a square of no size is a click on the background: it drops what was picked
      const touched = Math.abs(d.x1 - d.x0) + Math.abs(d.y1 - d.y0) > 3 ? boxesIn(d) : [];
      events.pick(new Set(d.add ? [...content.picked, ...touched] : touched));
    } else if (d.kind === "boxes") {
      if (d.moved) events.moved(Object.fromEntries([...d.from.keys()].map((id) => [id, goals.get(id)!])));
      else if (!d.additive) {
        events.select({ kind: "type", id: d.id });
        events.pick(new Set([d.id]));
      }
    } else if (d.kind === "line") {
      const id = d.edge.id;
      if (d.moved) {
        // pieces pushed into line with their neighbours fold away, and a line pushed through a box is not kept
        const tidy = simplify(d.now);
        const fits = validManual(tidy, rectOf(d.edge.from, goals) ?? undefined, rectOf(d.edge.to, goals) ?? undefined, everyRect());
        routes.set(id, { id, points: fits ? tidy : d.now, orthogonal: true, manual: true });
        linesDirty = true;
        events.line(id, fits ? tidy : null);
      } else {
        const now = performance.now();
        if (lastLineClick?.id === id && now - lastLineClick.at < 400 && content.lines[id]) {
          lastLineClick = null;
          events.line(id, null);
        } else {
          lastLineClick = { id, at: now };
          const s = choice(d.edge);
          if (s) events.select(s);
        }
      }
    } else if (d.kind === "press" && e.type === "pointerup") {
      const h = hitAt(at(e));
      if (d.hit.kind === "line") {
        if (h?.kind === "line" && h.edge === d.hit.edge) events.select(choice(h.edge)!);
      } else if (h?.kind === "box" && h.box.id === d.hit.box.id && h.row === d.hit.row) {
        if (h.row === "footer") events.toggle(h.box.id);
        else events.select({ kind: "property", id: h.box.rows[h.row as number].id, typeId: h.box.id });
      }
    }
    invalidate();
  }

  /** Every box a square touches, however little. */
  function boxesIn(s: { x0: number; y0: number; x1: number; y1: number }): string[] {
    const [x1, x2] = [Math.min(s.x0, s.x1), Math.max(s.x0, s.x1)];
    const [y1, y2] = [Math.min(s.y0, s.y1), Math.max(s.y0, s.y1)];
    return everyRect().filter((b) => b.x < x2 && b.x + b.w > x1 && b.y < y2 && b.y + b.h > y1).map((b) => b.id);
  }

  function onWheel(e: WheelEvent) {
    e.preventDefault();
    const r = canvas.getBoundingClientRect();
    zoomAt(e.deltaY < 0 ? 1.12 : 1 / 1.12, e.clientX - r.left, e.clientY - r.top);
  }
  const onLeave = () => !drag && setHover(null);
  const onMenu = (e: Event) => e.preventDefault();
  function onLost(e: Event) {
    e.preventDefault();
    gl = null;
  }
  function onRestored() {
    gl = createDiagramGl(canvas);
    meshes = new Map();
    if (gl) start();
  }

  start();
  resize();
  canvas.addEventListener("pointerdown", onDown);
  canvas.addEventListener("pointermove", onMove);
  canvas.addEventListener("pointerup", onUp);
  canvas.addEventListener("pointercancel", onUp);
  canvas.addEventListener("pointerleave", onLeave);
  canvas.addEventListener("wheel", onWheel, { passive: false });
  canvas.addEventListener("contextmenu", onMenu);
  canvas.addEventListener("webglcontextlost", onLost);
  canvas.addEventListener("webglcontextrestored", onRestored);
  const sized = new ResizeObserver(resize);
  sized.observe(canvas);
  const themed = new MutationObserver(() => gl && takeTheme());
  themed.observe(document.documentElement, { attributes: true, attributeFilter: ["data-theme"] });
  void document.fonts?.ready.then(() => !disposed && gl && takeTheme());

  return {
    show(next) {
      const before = content;
      content = next;
      canvas.classList.toggle("panning", next.panMode);
      if (before?.boxes !== next.boxes) byId = new Map(next.boxes.map((b) => [b.id, b]));
      drawings = new Map();
      linesDirty = true;
      if (before && before.rearranged !== next.rearranged) follow = true;
      const other = !before || before.layout !== next.layout || before.spacing !== next.spacing || ((before.boxes !== next.boxes || before.edges !== next.edges) && shapeOf(before) !== shapeOf(next));
      const placed = before?.positions !== next.positions || before?.lines !== next.lines;
      if (other || (placed && arranging)) arrange();
      else if (placed) {
        const to = placesOf(next);
        const moves = [...to].some(([id, p]) => goals.get(id)?.x !== p.x || goals.get(id)?.y !== p.y);
        const seq = askLines(to, moves);
        if (moves) wait(seq, to, follow);
        else if (follow) glideToFit();
        follow = false;
      }
      invalidate();
    },
    zoom: (factor) => zoomAt(factor, size.width / 2, size.height / 2),
    fit() {
      const v = fitView();
      if (!v) return;
      viewMove = null;
      view = v;
      zoomedAt = performance.now();
      invalidate();
    },
    glideToFit,
    snapshot() {
      const now = performance.now();
      const c = content!;
      return {
        width: size.width,
        height: size.height,
        view,
        boxes: c.boxes.flatMap((box) => {
          const p = placeOf(box.id, now);
          return p ? [{ box, ...p, look: lookOf(box), selected: c.selectedType === box.id || c.picked.has(box.id), alpha: boxAlpha(box) }] : [];
        }),
        lines: c.edges.flatMap((edge) => {
          const l = lineOf(edge, now);
          return l ? [{ edge, ...l, highlighted: isHighlighted(edge), alpha: isDim(edge) ? 0.2 : 1 }] : [];
        }),
      };
    },
    dispose() {
      disposed = true;
      cancelAnimationFrame(raf);
      clearTimeout(workingTimer);
      if (coming) clearTimeout(coming.timer);
      sized.disconnect();
      themed.disconnect();
      canvas.removeEventListener("pointerdown", onDown);
      canvas.removeEventListener("pointermove", onMove);
      canvas.removeEventListener("pointerup", onUp);
      canvas.removeEventListener("pointercancel", onUp);
      canvas.removeEventListener("pointerleave", onLeave);
      canvas.removeEventListener("wheel", onWheel);
      canvas.removeEventListener("contextmenu", onMenu);
      canvas.removeEventListener("webglcontextlost", onLost);
      canvas.removeEventListener("webglcontextrestored", onRestored);
      arranger.dispose();
      sprites.clear();
      gl?.dispose();
    },
  };
}

/** What an arrangement depends on: an edit of anything else about a type moves nothing. */
const shapeOf = (c: Content) => c.boxes.map((b) => `${b.id}:${b.h}`).join() + "|" + c.edges.map((e) => `${e.id}:${e.kind}`).join();

function sameGaps(a: Gap[] | undefined, b: Gap[] | undefined): boolean {
  if (a === b) return true;
  return a !== undefined && b !== undefined && a.length === b.length && a.every((g, i) => g.seg === b[i].seg && g.at === b[i].at);
}

function distanceTo(p: Pt, a: Pt, b: Pt): number {
  const [dx, dy] = [b.x - a.x, b.y - a.y];
  const l = dx * dx + dy * dy;
  const t = l === 0 ? 0 : Math.min(1, Math.max(0, ((p.x - a.x) * dx + (p.y - a.y) * dy) / l));
  return Math.hypot(p.x - a.x - dx * t, p.y - a.y - dy * t);
}
