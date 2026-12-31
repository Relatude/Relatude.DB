// The wordmark as it appears on a login screen: one of ten short animations, picked at random. Each is a function of
// time answering SVG in currentColor, drawn for a logo 20 to 35px high, and reaches outside the wordmark's own box by
// some 16 units to the sides and 14 above and below, so nothing around it may clip it.
// The same file is in Relatude.DB.UI, Relatude.CMS and Relatude Services: change all three.
import { GLYPH, LETTERS } from "./wordmark";

export interface LogoIntro {
  key: string;
  seconds: number;
  /** The markup at a moment before `seconds`; the id is put before the ids of its masks. */
  frame: (t: number, id: string) => string;
}

type Point = [number, number];
type Ease = (k: number) => number;

const SHAPES = [GLYPH, ...LETTERS];
const STILL = `<g fill="currentColor">${SHAPES.map((d) => `<path d="${d}"/>`).join("")}</g>`;
const CENTER_X = 57.76;
const CENTER_Y = 7.18;
const LETTER_HEIGHT = 14.24;
const RAD = Math.PI / 180;
const MASK_AREA = `maskUnits="userSpaceOnUse" x="-20" y="-20" width="160" height="60"`;
const SHEET = "M-20-20H140V40H-20Z";
const MASK_ALL = `<path fill="#fff" d="${SHEET}"/>`;

const clamp = (v: number, low = 0, high = 1) => Math.min(high, Math.max(low, v));
const lerp = (a: number, b: number, k: number) => a + (b - a) * k;
const smooth: Ease = (k) => k * k * (3 - 2 * k);
const inOut: Ease = (k) => (k < 0.5 ? 4 * k ** 3 : 1 - (-2 * k + 2) ** 3 / 2);
const linear: Ease = (k) => k;
const slowing: Ease = (k) => k * (2 - k);
/** Past its end and back, a few times. */
const springy = (bounce: number, turns: number): Ease => (k) => (k >= 1 ? 1 : 1 - Math.exp(-bounce * k) * Math.cos(turns * 2 * Math.PI * k) * (1 - k ** 6));
const spring = springy(5, 1);
/** How far t is from one moment to another, 0 to 1. */
const part = (t: number, from: number, to: number, ease = smooth) => ease(clamp((t - from) / (to - from)));
const num = (v: number) => (Math.round(v * 100) / 100).toString();
const pathOf = (points: number[][], closed: boolean) => "M" + points.map((p) => num(p[0]) + " " + num(p[1])).join("L") + (closed ? "Z" : "");

/** Drawn in white on black and seen through that, so that black hides what is behind it. */
const throughMask = (id: string, body: string) => `<mask id="${id}g" ${MASK_AREA}>${body}</mask><path fill="currentColor" mask="url(#${id}g)" d="${SHEET}"/>`;

/** The same numbers from 0 to 1 every time. */
const randomFrom = (seed: number) => () => ((seed = (seed * 16807) % 2147483647) - 1) / 2147483646;

/** The outlines of a path as points: what the wordmark uses of the path syntax, no more. */
function outlinesOf(d: string): Point[][] {
  const tokens = d.match(/[a-zA-Z]|-?(?:\d+\.\d+|\.\d+|\d+)/g) ?? [];
  const rings: Point[][] = [];
  let ring: Point[] = [];
  let command = "";
  let i = 0;
  let x = 0;
  let y = 0;
  let controlX = 0;
  let controlY = 0;
  const next = () => Number(tokens[i++]);
  const curve = (x1: number, y1: number, x2: number, y2: number, x3: number, y3: number) => {
    const steps = clamp(Math.round(Math.hypot(x3 - x, y3 - y) * 2), 2, 7);
    for (let s = 1; s <= steps; s++) {
      const k = s / steps;
      const m = 1 - k;
      ring.push([m ** 3 * x + 3 * m * m * k * x1 + 3 * m * k * k * x2 + k ** 3 * x3, m ** 3 * y + 3 * m * m * k * y1 + 3 * m * k * k * y2 + k ** 3 * y3]);
    }
    [controlX, controlY, x, y] = [x2, y2, x3, y3];
  };
  while (i < tokens.length) {
    if (/[a-zA-Z]/.test(tokens[i])) command = tokens[i++];
    const relative = command === command.toLowerCase();
    const ox = relative ? x : 0;
    const oy = relative ? y : 0;
    const kind = command.toUpperCase();
    if (kind === "C" || kind === "S") {
      const first: Point = kind === "C" ? [ox + next(), oy + next()] : [2 * x - controlX, 2 * y - controlY];
      curve(first[0], first[1], ox + next(), oy + next(), ox + next(), oy + next());
      continue;
    }
    if (kind === "Z") {
      const [start, end] = [ring[0], ring[ring.length - 1]];
      if (Math.hypot(start[0] - end[0], start[1] - end[1]) < 0.02) ring.pop();
      rings.push(ring);
      [x, y] = start;
    } else {
      if (kind !== "V") x = ox + next();
      if (kind !== "H") y = oy + next();
      if (kind === "M") {
        ring = [];
        command = relative ? "l" : "L";
      }
      ring.push([x, y]);
    }
    [controlX, controlY] = [x, y];
  }
  return rings;
}

/** An outline in short steps, so that it can be bent. */
const inSteps = (ring: Point[], step: number) =>
  ring.flatMap((p, i) => {
    const q = ring[(i + 1) % ring.length];
    const steps = Math.ceil(Math.hypot(q[0] - p[0], q[1] - p[1]) / step);
    return Array.from({ length: steps }, (_, k): Point => [lerp(p[0], q[0], k / steps), lerp(p[1], q[1], k / steps)]);
  });

/** What is left of some outlines where ax + by is c or less. */
const cutAway = (rings: Point[][], a: number, b: number, c: number) =>
  rings
    .map((ring) =>
      ring.flatMap((p, i): Point[] => {
        const q = ring[(i + 1) % ring.length];
        const u = a * p[0] + b * p[1] - c;
        const v = a * q[0] + b * q[1] - c;
        const kept: Point[] = u <= 0 ? [p] : [];
        if (u < 0 !== v < 0 && u !== v) kept.push([lerp(p[0], q[0], u / (u - v)), lerp(p[1], q[1], u / (u - v))]);
        return kept;
      }),
    )
    .filter((ring) => ring.length > 2);

const OUTLINES = SHAPES.map(outlinesOf);
const SPANS = OUTLINES.map((rings) => {
  const xs = rings.flat().map((p) => p[0]);
  return { from: Math.min(...xs), to: Math.max(...xs) };
});

/* -------------------------------- untangle: one thread, a knot at first, is pulled out into the name */

interface Thread {
  /** How the thread lies when tight, and looser and looser after that. */
  loose: Point[][];
  /** Whether a point is on a stroke of a letter, or on the way to the next. */
  ink: boolean[];
  /** From where to where the thread only leads on. */
  leads: Point[];
}

function makeThread(): Thread {
  const raw: { x: number; y: number; ink: boolean }[] = [{ x: 9.85, y: 7.14, ink: true }];
  const to = (x: number, y: number, ink = true) => raw.push({ x, y, ink });
  const lead = (x: number, y: number) => to(x, y, false);
  const arc = (cx: number, cy: number, rx: number, ry: number, from: number, until: number) => {
    const steps = Math.ceil(Math.abs(until - from) / 9);
    for (let i = 1; i <= steps; i++) {
      const a = lerp(from, until, i / steps) * RAD;
      to(cx + rx * Math.cos(a), cy + ry * Math.sin(a));
    }
  };
  const restOfE = (x: number) => {
    to(x + 7.4, 1.01), to(x, 1.01), to(x, 7.06), to(x + 6.4, 7.06), to(x, 7.06), to(x, 13.22), to(x + 7.4, 13.22);
  };
  // the ring and its line
  arc(5.4, 7.14, 4.45, 4.45, 0, -360), to(22.45, 7.19);
  // R
  lead(27.4, 7.2), to(27.4, 13.9), to(27.4, 0.95), to(31.75, 0.95), arc(31.75, 4.07, 3.18, 3.12, -90, 90), to(27.4, 7.2), to(32.1, 7.2), to(35.05, 13.9);
  // E
  lead(39.6, 13.22), to(39.6, 1.01), restOfE(39.6);
  // L
  lead(50.72, 13.22), to(50.72, 0.35), to(50.72, 13.22), to(58.1, 13.22);
  // A
  lead(60.6, 13.9), to(61.95, 10.1), to(68.55, 10.1), to(61.95, 10.1), to(65.25, 0.7), to(69.92, 13.9);
  // T
  lead(74.9, 13.9), to(74.9, 0.95), to(70.4, 0.95), to(79.4, 0.95);
  // U
  lead(82.29, 0.35), to(82.29, 9.4), arc(86.15, 9.4, 3.86, 3.89, 180, 0), to(90.01, 0.35);
  // D
  lead(95.15, 1.01), to(95.15, 13.22), to(98.8, 13.22), arc(98.8, 7.12, 4.03, 6.1, 90, -90), to(95.15, 1.01), to(98.8, 1.01);
  // E
  lead(107.75, 1.01), restOfE(107.75);

  // in equal steps, the corners kept
  const along = [0];
  for (let i = 1; i < raw.length; i++) along.push(along[i - 1] + Math.hypot(raw[i].x - raw[i - 1].x, raw[i].y - raw[i - 1].y));
  const length = along[along.length - 1];
  const count = Math.round(length / 0.72);
  const tight: Point[] = [];
  const ink: boolean[] = [];
  for (let i = 0, k = 1; i < count; i++) {
    const at = (length * i) / (count - 1);
    while (k < raw.length - 1 && along[k] < at) k++;
    const share = clamp((at - along[k - 1]) / (along[k] - along[k - 1] || 1));
    tight.push([lerp(raw[k - 1].x, raw[k].x, share), lerp(raw[k - 1].y, raw[k].y, share)]);
    ink.push(raw[k].ink);
  }
  raw.forEach((p, k) => (tight[Math.round((along[k] / length) * (count - 1))] = [p.x, p.y]));

  const loosened = (width: number) =>
    tight.map((_, i): Point => {
      let [x, y, sum] = [0, 0, 0];
      for (let j = -Math.ceil(width * 2.6); j <= width * 2.6; j++) {
        const weight = Math.exp(-(j * j) / (2 * width * width));
        const p = tight[clamp(i + j, 0, count - 1)];
        x += p[0] * weight;
        y += p[1] * weight;
        sum += weight;
      }
      return [x / sum, y / sum];
    });
  const leads: Point[] = [];
  for (let i = 1; i < count; i++) {
    if (ink[i] || !ink[i - 1]) continue;
    let end = i;
    while (!ink[end]) end++;
    leads.push([i - 1, end]);
  }
  return { loose: [tight, ...[2.2, 5, 9, 14].map(loosened)], ink, leads };
}

let thread: Thread | undefined;

function untangle(t: number, id: string): string {
  const { loose, ink, leads } = (thread ??= makeThread());
  const count = ink.length;
  const last = part(t, 0, 0.82, (k) => k ** 0.85) * (count - 1);
  const pulled = clamp((t - 0.74 - 0.3) / 0.8);
  const front = loose[2][Math.round(pulled * (count - 1))][0];
  // the knot shrinks and moves to the right as the thread leaves it
  const size = lerp(0.55, 1, part(t, 0, 0.7)) * lerp(1, 0.42, pulled);
  const knotX = lerp(CENTER_X, clamp(front + 13, CENTER_X, 112), smooth(pulled));
  const turn = 0.4 + t * 1.45;

  const at: [number, number, number][] = [];
  const pull: number[] = [];
  for (let i = 0; i < count; i++) {
    const s = i / (count - 1);
    const k = clamp((t - 0.74 - s * 0.8) / 0.84);
    const a = s * Math.PI * 2;
    const across = 1.02 * Math.sin(5 * a + 0.3) + 0.34 * Math.sin(12 * a + 1.1);
    const deep = Math.cos(6 * a + 0.7) + 0.3 * Math.sin(9 * a);
    const x = across * Math.cos(turn) + deep * Math.sin(turn);
    const y = 0.92 * Math.sin(7 * a + 1.9) + 0.22 * Math.cos(10 * a);
    const z = deep * Math.cos(turn) - across * Math.sin(turn);
    const near = 80 / (80 + z * 13 * size);
    const placed = part(k, 0, 0.86);
    const slack = 4 * (1 - part(k, 0.3, 1));
    const less = Math.floor(slack);
    const from = loose[less][i];
    const to = loose[Math.min(4, less + 1)][i];
    at.push([
      lerp(knotX + x * 17 * size * near, lerp(from[0], to[0], slack - less), placed),
      lerp(CENTER_Y + y * 13 * size * near, lerp(from[1], to[1], slack - less), placed),
      z * 13 * size * (1 - placed),
    ]);
    pull.push(k);
  }
  // on its way out it bends as a thread does, with no kinks
  for (let pass = 0; pass < 7; pass++) {
    let [beforeX, beforeY] = at[0];
    for (let i = 1; i < count - 1; i++) {
      const weight = 0.5 * Math.min(1, 7 * pull[i] * (1 - pull[i]));
      const [x, y] = at[i];
      if (weight > 0) {
        at[i][0] = lerp(x, (beforeX + at[i + 1][0]) / 2, weight);
        at[i][1] = lerp(y, (beforeY + at[i + 1][1]) / 2, weight);
      }
      [beforeX, beforeY] = [x, y];
    }
  }

  const hidden = crossings(at, Math.floor(last / 2));
  // what only led from letter to letter lets go in the middle
  for (const [from, to] of leads) {
    const s = from / count;
    const open = part(t, 1.56 + s * 0.78, 1.78 + s * 0.78, (k) => k ** 1.4);
    const middle = (from + to) / 2;
    if (open > 0) hidden.push([middle - (middle - from) * open, middle + (to - middle) * open]);
  }
  hidden.sort((a, b) => a[0] - b[0]);
  const seen: Point[] = [];
  let from = 0;
  for (const [start, end] of hidden) {
    if (start > from) seen.push([from, Math.min(start, last)]);
    from = Math.max(from, end);
    if (from >= last) break;
  }
  if (from < last) seen.push([from, last]);

  const between = (i: number) => {
    const a = at[Math.floor(i)];
    const b = at[Math.min(count - 1, Math.floor(i) + 1)];
    const f = i - Math.floor(i);
    return [lerp(a[0], b[0], f), lerp(a[1], b[1], f), lerp(a[2], b[2], f)];
  };
  let thin = "";
  for (const [start, stop] of seen) {
    if (stop - start <= 2.2) continue;
    for (let i = start; i < stop; ) {
      const end = Math.min(stop, (Math.floor(i / 3) + 1) * 3);
      const points = [between(i)];
      for (let j = Math.floor(i) + 1; j < end; j++) points.push(at[j]);
      points.push(between(end));
      const near = clamp(0.5 - points[0][2] / 26);
      const k = pull[Math.floor(i)];
      const filling = k >= 1 && t > 1.66 + (i / count) * 0.74 && ink[Math.floor(i)] && ink[Math.ceil(end)];
      if (!filling) thin += `<path d="${pathOf(points, false)}" stroke-width="${num(lerp(lerp(0.45, 0.85, near), 0.8, part(k, 0.2, 0.8)))}"/>`;
      i = end;
    }
  }
  // the letters are uncovered by the thread as it grows
  let thick = "";
  for (let i = 0; i < count - 1; i += 3) {
    const s = i / count;
    const grown = part(t, 1.62 + s * 0.74, 2.12 + s * 0.74);
    const end = Math.min(count - 1, i + 3);
    if (grown && ink[Math.min(i + 1, count - 1)] && ink[end]) thick += `<path d="${pathOf(at.slice(i, end + 1), false)}" stroke-width="${num(lerp(0.62, 3.3, grown))}"/>`;
  }
  const round = `stroke-linecap="round" stroke-linejoin="round"`;
  return (
    `<g fill="none" stroke="currentColor" ${round}>${thin}</g>` +
    (thick ? `<mask id="${id}w" ${MASK_AREA}><g fill="none" stroke="#fff" ${round}>${thick}</g></mask><g mask="url(#${id}w)">${STILL}</g>` : "")
  );
}

/** Where the thread passes under itself, so it can be broken there: the stretches to hide, in points along it. */
function crossings(at: [number, number, number][], pieces: number): Point[] {
  const hidden: Point[] = [];
  for (let i = 0; i < pieces; i++) {
    const p = at[2 * i];
    const q = at[2 * i + 2];
    if (!q || Math.abs(p[2]) < 0.4) continue;
    for (let j = i + 3; j < pieces; j++) {
      const u = at[2 * j];
      const v = at[2 * j + 2];
      if (Math.max(p[0], q[0]) < Math.min(u[0], v[0]) || Math.max(u[0], v[0]) < Math.min(p[0], q[0])) continue;
      if (Math.max(p[1], q[1]) < Math.min(u[1], v[1]) || Math.max(u[1], v[1]) < Math.min(p[1], q[1])) continue;
      const [ax, ay, bx, by] = [q[0] - p[0], q[1] - p[1], v[0] - u[0], v[1] - u[1]];
      const cross = ax * by - ay * bx;
      if (Math.abs(cross) < 1e-6) continue;
      const k = ((u[0] - p[0]) * by - (u[1] - p[1]) * bx) / cross;
      const m = ((u[0] - p[0]) * ay - (u[1] - p[1]) * ax) / cross;
      if (k < 0 || k > 1 || m < 0 || m > 1) continue;
      const depth = lerp(p[2], q[2], k);
      const otherDepth = lerp(u[2], v[2], m);
      const apart = clamp((Math.abs(depth - otherDepth) - 0.8) / 2.5);
      if (!apart) continue;
      const length = Math.hypot(ax, ay);
      const otherLength = Math.hypot(bx, by);
      const wide = Math.min(2.6, (0.86 * 1.45) / Math.max(0.32, Math.abs(cross) / (length * otherLength))) * apart;
      const [where, reach] = depth > otherDepth ? [2 * (i + k), (2 * wide) / length] : [2 * (j + m), (2 * wide) / otherLength];
      hidden.push([where - reach, where + reach]);
    }
  }
  return hidden;
}

/* -------------------------------- drifts: a line becomes a land of snow, and the name rises out of it */

interface Drifts {
  rows: { y: number; inside: Float32Array; late: number }[];
}

const DRIFT_START = -13;
const DRIFT_STEP = 0.4;
const DRIFT_COLUMNS = 355;
const ROW_HEIGHT = LETTER_HEIGHT / 7;

/** Rows across the land, each with how far inside (or outside, below 0) the letters it is along the way. */
function makeDrifts(): Drifts {
  const rows: Drifts["rows"] = [];
  for (let j = -Math.round(9.2 / ROW_HEIGHT); j < Math.round(23.4 / ROW_HEIGHT); j++) {
    const y = (j + 0.5) * ROW_HEIGHT;
    const inside = new Float32Array(DRIFT_COLUMNS).fill(-9);
    OUTLINES.forEach((rings, shape) => {
      const edges = rings.flatMap((ring) => ring.map((p, i) => [p, ring[(i + 1) % ring.length]]));
      const first = Math.max(0, Math.floor((SPANS[shape].from - 4 - DRIFT_START) / DRIFT_STEP));
      for (let c = first; c < Math.min(DRIFT_COLUMNS, (SPANS[shape].to + 4 - DRIFT_START) / DRIFT_STEP); c++) {
        const x = DRIFT_START + c * DRIFT_STEP;
        let nearest = 81;
        let within = false;
        for (const [a, b] of edges) {
          const ex = b[0] - a[0];
          const ey = b[1] - a[1];
          const k = clamp(((x - a[0]) * ex + (y - a[1]) * ey) / (ex * ex + ey * ey || 1));
          nearest = Math.min(nearest, (a[0] + ex * k - x) ** 2 + (a[1] + ey * k - y) ** 2);
          if (a[1] > y !== b[1] > y && x < a[0] + (ex * (y - a[1])) / ey) within = !within;
        }
        inside[c] = Math.max(inside[c], within ? Math.sqrt(nearest) : -Math.sqrt(nearest));
      }
    });
    rows.push({ y, inside, late: (((Math.sin(j * 12.9898) * 43758.5453) % 1) + 1) % 1 });
  }
  return { rows };
}

let land: Drifts | undefined;

const dune = (x: number, y: number, t: number) =>
  3.3 * Math.sin(x * 0.068 + y * 0.1 + 1 + t * 1.25) + 1.9 * Math.sin(x * 0.034 - y * 0.17 + 2.2 + t * 0.8) + 0.8 * Math.sin(x * 0.15 + y * 0.06 - t * 0.9);

/** A line's weight by how steeply the snow falls away from the light, the last for the tops of the letters. */
const DRIFT_WEIGHTS = [0.42, 0.5, 0.6, 0.72, 0.9];
const TOPS = DRIFT_WEIGHTS.length;
const shadeOf = (slope: number) => (slope < -0.6 ? 4 : slope < -0.27 ? 3 : slope < -0.17 ? 2 : slope < -0.08 ? 1 : 0);

function drifts(t: number, id: string): string {
  const { rows } = (land ??= makeDrifts());
  // from the side at first, straight from above at the end
  const risen = part(t, 1.1, 2.06, (k) => smooth(k) * 0.75 + inOut(k) * 0.25);
  const pitch = lerp(lerp(90, 61, part(t, 0.3, 0.92)), 0, risen) * RAD;
  const cos = Math.cos(pitch);
  const sin = Math.sin(pitch);
  const wild = part(t, 0.3, 0.95) * (1 - part(t, 1.15, 1.85));
  const soft = lerp(3, 0.25, part(t, 0.95, 1.62));
  const standing = 1 - part(t, 1.64, 2.04);
  const topWeight = lerp(DRIFT_WEIGHTS[0], 1.15, part(t, 1.5, 2.02));
  const left = -16;
  const step = t > 1.6 ? 0.15 : 0.8; // fine enough at the end to stop at the letters' own edges
  const columns = Math.ceil(148 / step);
  const horizon = new Float32Array(columns + 1).fill(99);
  const lines: string[] = new Array(TOPS + 1).fill("");

  // nearest first, so that what is behind is hidden by what is in front
  for (let r = rows.length - 1; r >= 0 && t < 2.7; r--) {
    const { y, inside, late } = rows[r];
    const depth = y - CENTER_Y;
    const near = 130 / (130 - depth * sin);
    // some lines are there from the start, the others are drawn in as the land opens up, and the wind takes them all
    const wait = r % 4 === 1 ? 0 : (r % 4 === 3 ? 0.34 : 0.5) + late * 0.16;
    const drawnTo = lerp(-17, 134, part(t, wait, wait + 0.5, (k) => k * (2 - k)));
    const goneTo = lerp(-20, 160, part(t, 1.98 + late * 0.2, 2.5 + late * 0.2, (k) => k ** 1.7));
    let drawing = false;
    let turned = true;
    let kind = 0;
    let heightBefore = 0;
    let slopeBefore = 99;
    let [lastX, lastY] = [0, 0];
    for (let i = 0; i <= columns; i++) {
      const x = left + i * step;
      if (x > drawnTo && !wait) break;
      const landX = CENTER_X + (x - CENTER_X) / near;
      const column = (landX - DRIFT_START) / DRIFT_STEP;
      const c = Math.floor(column);
      const within = c < 0 || c >= DRIFT_COLUMNS - 1 ? -9 : lerp(inside[c], inside[c + 1], column - c);
      const letter = within > -soft ? 6.6 * standing * part(t, 0.84 + landX * 0.0022, 1.42 + landX * 0.0022) * smooth(clamp((within + soft) / (soft + 0.55))) : 0;
      const height = (wild ? wild * dune(landX, y, t) : 0) + letter;
      const seenY = CENTER_Y + 2.2 * sin + (depth * cos - height * sin) * near;
      const seen = seenY <= horizon[i] + 0.001 && x >= goneTo && x <= drawnTo;
      if (seenY < horizon[i] && x <= drawnTo) horizon[i] = seenY;
      const slope = i ? (height - heightBefore) / step : 0;
      heightBefore = height;
      const here = within > 0 && slope > -0.27 ? TOPS : shadeOf(slope);
      if (!seen) {
        if (drawing) lines[kind] += num(lastX) + " " + num(lastY);
        drawing = false;
      } else if (!drawing) {
        drawing = true;
        turned = true;
        kind = here;
        slopeBefore = 99;
        lines[here] += `M${num(x)} ${num(seenY)}L`;
      } else {
        // a point only where the line has turned
        const seenSlope = (seenY - lastY) / (x - lastX);
        if (here !== kind) {
          lines[kind] += num(lastX) + " " + num(lastY);
          kind = here;
          lines[here] += `M${num(lastX)} ${num(lastY)}L`;
        } else if (Math.abs(seenSlope - slopeBefore) > 0.022) lines[kind] += num(lastX) + " " + num(lastY) + " ";
        else turned = false;
        if (turned) slopeBefore = seenSlope;
        turned = true;
      }
      [lastX, lastY] = [x, seenY];
    }
    if (drawing) lines[kind] += num(lastX) + " " + num(lastY);
  }

  // seen from above, the lines through the letters widen until they fill them
  const filling = t >= 2.04;
  const slats = !filling
    ? ""
    : SPANS.map(({ from, to }, i) => {
        const d = rows.filter((row) => row.y > 0 && row.y < 14.3).map((row) => `M${num(from - 0.2)} ${num(row.y)}H${num(to + 0.2)}`);
        return `<path d="${d.join("")}" stroke-width="${num(lerp(topWeight, ROW_HEIGHT * 1.35, part(t, 2.04 + i * 0.035, 2.5 + i * 0.035)))}"/>`;
      }).join("");
  const stop = (offset: number, opacity: number) => `<stop offset="${offset}" stop-color="currentColor" stop-opacity="${opacity}"/>`;
  const strokes = lines.map((d, i) => (d && (i < TOPS || !filling) ? `<path d="${d}" stroke-width="${num(i < TOPS ? DRIFT_WEIGHTS[i] : topWeight)}"/>` : ""));
  return (
    `<linearGradient id="${id}g" gradientUnits="userSpaceOnUse" x1="-15" x2="130.5" y1="0" y2="0">${stop(0, 0)}${stop(0.09, 1)}${stop(0.91, 1)}${stop(1, 0)}</linearGradient>` +
    `<g fill="none" stroke="url(#${id}g)" stroke-linejoin="round">${strokes.join("")}</g>` +
    (slats ? `<mask id="${id}s" ${MASK_AREA}><g stroke="#fff" fill="none">${slats}</g></mask><g mask="url(#${id}s)">${STILL}</g>` : "")
  );
}

/* -------------------------------- looking glass: the ring goes over rows of data and finds the letters */

interface Data {
  rows: { y: number; strokes: Point[]; late: number }[];
  /** The letters' outlines in short steps, so the glass can bend them. */
  letters: Point[][][];
}

function makeData(): Data {
  const random = randomFrom(11);
  const rows: Data["rows"] = [];
  for (let y = -1.25; y < 16.6; y += 2.5) {
    const strokes: Point[] = [];
    for (let x = -3 + random() * 1.5; x < 117; ) {
      const width = 0.3 + random() ** 1.7 * 4.5;
      strokes.push([x, Math.min(width, 118.5 - x)]);
      x += width + 1.5 + random() * 0.8;
    }
    rows.push({ y, strokes, late: random() });
  }
  const letters = OUTLINES.slice(1).map((rings) => rings.map((ring) => inSteps(ring, 0.6)));
  return { rows, letters };
}

let data: Data | undefined;

function lookingGlass(t: number, id: string): string {
  const { rows, letters } = (data ??= makeData());
  const xAt = (time: number) => lerp(lerp(5.4, 111.5, part(time, 0.46, 1.36, inOut)), 5.4, part(time, 1.36, 2.32, inOut));
  const out = part(t, 0.46, 1.36, inOut);
  const back = part(t, 1.36, 2.32, inOut);
  const lift = part(t, 0.4, 0.82) * (1 - part(t, 2.0, 2.62));
  const x = xAt(t);
  const y = 7.14 - 2.3 * Math.sin(Math.PI * out) * (1 - back) + 1.9 * Math.sin(Math.PI * back);
  const speed = (xAt(t + 0.03) - xAt(t - 0.03)) / 0.06;
  // the handle trails behind, and settles when the glass is put down
  const angle = lift * (43 + clamp(speed / 230, -1, 1) * 27) - 5 * Math.sin(Math.PI * part(t, 2.5, 2.74));
  const radius = lerp(4.45, 10.9, lift);
  const rim = lerp(1.9, 1.6, lift);
  const inner = radius - rim / 2;
  const outer = radius + rim / 2;
  const bulge = 0.95 * lift;
  const bend = (px: number, py: number): Point => {
    const far = Math.hypot(px - x, py - y) / inner;
    const g = far >= 1 ? 1 : (1 + bulge) / (1 + bulge * far);
    return far >= 1 ? [px, py] : [x + (px - x) * g, y + (py - y) * g];
  };
  const enlarged = (px: number, py: number) => {
    const far = Math.hypot(px - x, py - y) / inner;
    return far >= 1 ? 1 : (1 + bulge) / (1 + bulge * far) ** 1.6;
  };

  // the data runs in from the left, and is gone where the letters have been brought out
  let far = "";
  let near = "";
  const shownTo = part(t, 0.36, 0.98, linear) * 135 - 8;
  const foundFrom = back > 0 ? lerp(x, -7, part(back, 0.8, 1)) : 999;
  const throughGlass = lift * (1 - part(t, 1.36, 1.6));
  if (shownTo > -4 && back < 1) {
    for (const row of rows) {
      for (const [from, width] of row.strokes) {
        const to = Math.min(from + width, shownTo - row.late * 14, foundFrom);
        if (to <= from) continue;
        far += `M${num(from)} ${num(row.y)}H${num(to)}`;
        if (throughGlass > 0 && Math.abs(row.y - y) < inner && from < x + inner && to > x - inner) {
          const points = [0, 1, 2, 3, 4].map((k) => bend(lerp(from, to, k / 4), row.y));
          near += `<path d="${pathOf(points, false)}" stroke-width="${num(0.7 * enlarged((from + to) / 2, row.y) * 0.8)}"/>`;
        }
      }
    }
  }

  const circle = (r: number) => `<circle cx="${num(x)}" cy="${num(y)}" r="${num(r)}"/>`;
  const placed = `transform="translate(${num(x)} ${num(y)}) rotate(${num(angle)})"`;
  const thick = lerp(1.9, 3, lift);
  const line = part(t, 0.24, 0.46);
  const handle = `<rect x="${num(outer - lerp(0.1, 0.9, lift))}" y="${num(-thick / 2 + 0.05 * (1 - lift))}" width="${num(lerp(12, 12.5, lift) * line + 0.1)}" height="${num(thick)}" rx="${num((thick / 2) * lift)}"/>`;
  // rim and handle stand clear of what is behind them
  const clear = 0.75 * lift;
  const handleClear = `<g ${placed} stroke="#000" stroke-width="${num(2 * clear)}">${handle}</g>`;

  let s = "";
  if (far) {
    s += `<mask id="${id}d" ${MASK_AREA}>${MASK_ALL}${circle(outer + clear)}${handleClear}</mask>`;
    s += `<g mask="url(#${id}d)"><path fill="none" stroke="currentColor" stroke-width="0.7" d="${far}" opacity="0.5"/></g>`;
  }
  if (back > 0) {
    s += `<mask id="${id}f" ${MASK_AREA}><path fill="#fff" d="M${num(x)} -20H140V40H${num(x)}Z"/>${circle(lift ? outer + clear : 0)}${lift ? handleClear : ""}</mask>`;
    s += `<g mask="url(#${id}f)"><path fill="currentColor" d="${LETTERS.join("")}"/></g>`;
  }
  if (lift > 0) {
    const inGlass = letters.filter((_, i) => SPANS[i + 1].to > x - inner && SPANS[i + 1].from < x + inner);
    const bent = inGlass.map((rings) => rings.map((ring) => pathOf(ring.map((p) => bend(p[0], p[1])), true)).join("")).join("");
    s += `<clipPath id="${id}l">${circle(inner + 0.1)}</clipPath><g clip-path="url(#${id}l)">`;
    if (near) s += `<g fill="none" stroke="currentColor" opacity="${num(0.4 * throughGlass)}">${near}</g>`;
    if (bent) s += `<path fill="currentColor" fill-rule="evenodd" d="${bent}"/>`;
    s += "</g>";
  }
  const ring = part(t, 0, 0.34);
  const dash = ring < 1 ? ` stroke-dasharray="${num(2 * Math.PI * radius * ring)} 99"` : "";
  s += `<g ${placed} fill="currentColor"><circle r="${num(radius)}" fill="none" stroke="currentColor" stroke-width="${num(rim)}"${dash}/>${line > 0 ? handle : ""}</g>`;
  if (lift > 0.02) {
    const r = inner * 0.77;
    const on = (a: number) => `${num(x + r * Math.cos(a * RAD))} ${num(y + r * Math.sin(a * RAD))}`;
    s += `<path d="M${on(196)}A${num(r)} ${num(r)} 0 0 1 ${on(240)}" fill="none" stroke="currentColor" stroke-linecap="round" stroke-width="0.7" opacity="${num(lift * 0.8)}"/>`;
  }
  return s;
}

/* -------------------------------- node graph: the ring is the first node, and every letter a graph of its own */

interface Joint {
  /** Where it ends up, on a stroke of a letter. */
  x: number;
  y: number;
  /** Where it hangs before that. */
  hang: { x: number; y: number; z: number };
  hub: boolean;
  /** When the first relation reaches it. */
  at: number;
}

interface Relation {
  from: number;
  to: number;
  /** The points on the way of a stroke that is not straight. */
  bend: Point[];
  /** Whether it only leads from letter to letter, and lets go. */
  link: boolean;
  starts: number;
  arrives: number;
  late: number;
}

function makeGraph() {
  const random = randomFrom(89);
  const joints: Joint[] = [];
  const relations: Relation[] = [];
  const first: number[] = [];
  const joint = (x: number, y: number, hub = false) => joints.push({ x, y, hub, at: 99, hang: { x, y: CENTER_Y, z: 0 } });
  const relate = (from: number, to: number, bend: Point[] = [], link = false) => relations.push({ from, to, bend, link, starts: 0, arrives: 0, late: 0 });
  const arc = (cx: number, cy: number, rx: number, ry: number, from: number, to: number) =>
    Array.from({ length: 9 }, (_, i): Point => {
      const a = lerp(from, to, i / 8) * RAD;
      return [cx + rx * Math.cos(a), cy + ry * Math.sin(a)];
    });
  const letter = (hub: number, at: Point[], strokes: [number, number, Point[]?][]) => {
    const start = joints.length;
    first.push(start);
    at.forEach(([x, y], i) => joint(x, y, i === hub));
    for (const [from, to, bend] of strokes) relate(start + from, start + to, bend);
  };
  const letterE = (x: number) =>
    letter(2, [[x, 1.01], [x + 6.6, 1.01], [x, 7.06], [x + 5.7, 7.06], [x, 13.22], [x + 6.6, 13.22]], [[0, 1], [0, 2], [2, 3], [2, 4], [4, 5]]);
  joint(5.4, 7.14);
  // R
  letter(
    3,
    [[27.4, 0.95], [34.93, 4.07], [31.9, 7.2], [27.4, 7.2], [27.4, 13.2], [34.7, 13.2]],
    [[0, 1, [[31.75, 0.95], ...arc(31.75, 4.07, 3.18, 3.12, -90, 0)]], [1, 2, arc(31.75, 4.07, 3.18, 3.12, 0, 90)], [2, 3], [0, 3], [3, 4], [2, 5]],
  );
  letterE(39.6);
  // L
  letter(1, [[50.72, 1], [50.72, 13.22], [57.4, 13.22]], [[0, 1], [1, 2]]);
  // A
  letter(2, [[60.85, 13.2], [61.95, 10.1], [65.25, 1], [68.55, 10.1], [69.65, 13.2]], [[0, 1], [1, 2], [2, 3], [3, 4], [1, 3]]);
  // T
  letter(1, [[71.1, 0.95], [74.9, 0.95], [78.7, 0.95], [74.9, 13.2]], [[0, 1], [1, 2], [1, 3]]);
  // U
  letter(
    2,
    [[82.29, 1], [82.29, 9.2], [86.15, 13.29], [90.01, 9.2], [90.01, 1]],
    [[0, 1], [1, 2, arc(86.15, 9.4, 3.86, 3.89, 180, 90)], [2, 3, arc(86.15, 9.4, 3.86, 3.89, 90, 0)], [3, 4]],
  );
  // D
  letter(
    1,
    [[95.15, 1.01], [102.83, 7.12], [95.15, 13.22]],
    [[0, 1, [[98.8, 1.01], ...arc(98.8, 7.12, 4.03, 6.1, -90, 0)]], [1, 2, [...arc(98.8, 7.12, 4.03, 6.1, 0, 90), [98.8, 13.22]]], [0, 2]],
  );
  letterE(107.75);

  const nearest = first[0] + 3;
  relate(0, nearest, [], true);
  // from a joint of one letter to a joint of another
  const links = [[0, 1, 1, 2], [0, 5, 1, 4], [0, 0, 1, 1], [1, 3, 2, 0], [1, 5, 2, 1], [1, 1, 3, 2], [2, 2, 3, 1], [2, 0, 3, 2], [3, 4, 4, 3], [3, 2, 4, 0], [4, 2, 5, 0], [4, 3, 5, 1], [5, 2, 6, 2], [5, 4, 6, 0], [4, 1, 6, 0], [6, 1, 7, 2], [6, 0, 7, 0], [6, 2, 7, 4]];
  for (const [a, i, b, j] of links) relate(first[a] + i, first[b] + j, [], true);

  // they hang in space, held by their relations and kept away from each other
  joints.forEach(({ x, hang }, i) => {
    if (i) Object.assign(hang, { x: x + (random() - 0.5) * 10, y: CENTER_Y + (random() - 0.5) * 24, z: (random() - 0.5) * 50 });
  });
  Object.assign(joints[nearest].hang, { x: 25, y: 0, z: 15 });
  for (let pass = 0; pass < 160; pass++) {
    const cool = 1 - pass / 170;
    const push = joints.map(() => [0, 0, 0]);
    const pull = (i: number, j: number, force: (length: number) => number) => {
      const p = joints[i].hang;
      const q = joints[j].hang;
      const way = [q.x - p.x, q.y - p.y, q.z - p.z];
      const length = Math.hypot(...way) || 1;
      const k = force(length) / length;
      way.forEach((v, axis) => {
        push[i][axis] += v * k;
        push[j][axis] -= v * k;
      });
    };
    for (let i = 0; i < joints.length; i++) for (let j = 0; j < i; j++) pull(i, j, (l) => (l < 34 ? -90 / (l * l + 6) : 0));
    for (const { from, to, link } of relations) pull(from, to, (l) => (l - (link ? 19 : 13)) * 0.06);
    joints.forEach(({ x, y, hang }, i) => {
      if (!i || i === nearest) return;
      hang.x = clamp(hang.x + cool * (push[i][0] + (x - hang.x) * 0.05), 20, 111);
      hang.y += cool * (push[i][1] + (CENTER_Y + (y - CENTER_Y) * 1.35 - hang.y) * 0.045);
      hang.z += cool * push[i][2];
      const out = Math.hypot((hang.y - CENTER_Y) / 11.8, hang.z / 27);
      if (out <= 1) return;
      hang.y = CENTER_Y + (hang.y - CENTER_Y) / out;
      hang.z /= out;
    });
  }

  // the graph grows from the ring along its relations, the long ones taking longer
  const costs = relations.map(({ from, to }) => {
    const [p, q] = [joints[from].hang, joints[to].hang];
    return 0.5 + Math.hypot(p.x - q.x, p.y - q.y, p.z - q.z) * 0.035;
  });
  joints[0].at = 0;
  for (let pass = 0; pass < 40; pass++) {
    relations.forEach(({ from, to }, i) => {
      joints[to].at = Math.min(joints[to].at, joints[from].at + costs[i]);
      joints[from].at = Math.min(joints[from].at, joints[to].at + costs[i]);
    });
  }
  const scale = 0.92 / Math.max(...joints.map((p) => p.at));
  relations.forEach((r, i) => {
    if (joints[r.to].at < joints[r.from].at) {
      [r.from, r.to] = [r.to, r.from];
      r.bend.reverse();
    }
    r.starts = 0.14 + joints[r.from].at * scale;
    r.arrives = r.starts + costs[i] * scale;
    r.late = random();
  });
  for (const p of joints) p.at = 0.14 + p.at * scale;
  return { joints, relations, rootLink: relations.findIndex((r) => r.from === 0) };
}

let graph: ReturnType<typeof makeGraph> | undefined;

const THIN = 0.74;

function nodeGraph(t: number, id: string): string {
  const { joints, relations, rootLink } = (graph ??= makeGraph());
  // seen from the ring's end at first, so that it is near and the rest behind it, and then from the front
  const turn = 88 * (1 - part(t, 0.05, 1.78, (k) => smooth(k) * 0.7 + inOut(k) * 0.3)) * RAD;
  const tilt = 6 * Math.sin(Math.PI * part(t, 0, 1.75)) * RAD;
  const place = (x: number, y: number, z: number) => {
    const away = z * Math.cos(turn) - (x - CENTER_X) * Math.sin(turn);
    const near = 118 / (118 - (away * Math.cos(tilt) - (y - CENTER_Y) * Math.sin(tilt)));
    return {
      x: CENTER_X + ((x - CENTER_X) * Math.cos(turn) + z * Math.sin(turn)) * near,
      y: CENTER_Y + ((y - CENTER_Y) * Math.cos(tilt) + away * Math.sin(tilt)) * near,
      near,
    };
  };
  const fillsAt = (p: Joint) => 1.86 + (p.x / 115) * 0.36;
  const seen = joints.map((p, i) => {
    const late = (p.x / 115) * 0.42;
    const placed = i ? part(t, 0.92 + late, 1.6 + late, inOut) : 1;
    const at = place(lerp(p.hang.x, p.x, placed), lerp(p.hang.y, p.y, placed), lerp(p.hang.z, 0, placed));
    const large = p.hub ? lerp(1.45, 1, placed) : 1;
    const size = 1.68 * large * at.near ** 1.2 * spring(clamp((t - p.at) / 0.5)) * lerp(1, 0.55, part(t, fillsAt(p), fillsAt(p) + 0.3));
    return { ...at, placed, size: Math.max(0, size) };
  });
  const circle = (x: number, y: number, r: number, more = "") => `<circle cx="${num(x)}" cy="${num(y)}" r="${num(r)}"${more}/>`;

  let lines = "";
  relations.forEach((r, i) => {
    if (i === rootLink || t <= r.starts) return;
    const [p, q] = [seen[r.from], seen[r.to]];
    const [a, b] = [joints[r.from], joints[r.to]];
    const letsGo = (b.x / 115) * 0.42 + r.late * 0.1;
    const start = r.link ? part(t, 0.98 + letsGo, 1.36 + letsGo, (k) => k * k) : 0;
    const end = part(t, r.starts, r.arrives, slowing);
    if (end <= start) return;
    // a stroke bends as its joints find their places
    const bent = Math.min(p.placed, q.placed);
    const bend = r.bend.map(([x, y], k) => {
      const s = (k + 1) / (r.bend.length + 1);
      return [s, (x - lerp(a.x, b.x, s)) * bent, (y - lerp(a.y, b.y, s)) * bent];
    });
    const points = [[0, 0, 0], ...bend, [1, 0, 0]].map(([s, dx, dy]) => {
      const along = lerp(start, end, s);
      return [lerp(p.x, q.x, along) + dx, lerp(p.y, q.y, along) + dy];
    });
    lines += `<path d="${pathOf(points, false)}" stroke-width="${num((THIN * (p.near + q.near)) / 2)}"/>`;
  });

  // every node is a ring as the first one is, the near ones in front of the far, and closes as its letter fills
  const order = seen.map((_, i) => i).filter((i) => i && t > joints[i].at).sort((a, b) => seen[a].near - seen[b].near);
  let nodes = "";
  for (const i of order) {
    const { x, y, near, size } = seen[i];
    const fills = fillsAt(joints[i]);
    const rim = lerp(Math.min(size, 0.74 * near), size, part(t, fills, fills + 0.24));
    nodes += circle(x, y, size - rim / 2, ` stroke-width="${num(rim)}"`);
  }

  // the letters' weight runs out along the strokes from every node
  let weight = "";
  for (const r of relations) {
    const fills = fillsAt(joints[r.from]);
    const run = part(t, fills, fills + 0.5, linear);
    if (r.link || !run) continue;
    const corners = [seen[r.from], ...r.bend.map(([x, y]) => ({ x, y })), seen[r.to]];
    const steps = [[corners[0].x, corners[0].y]];
    for (let i = 1; i < corners.length; i++) {
      const [p, q] = [corners[i - 1], corners[i]];
      const count = Math.ceil(Math.hypot(q.x - p.x, q.y - p.y) / 1.1);
      for (let k = 1; k <= count; k++) steps.push([lerp(p.x, q.x, k / count), lerp(p.y, q.y, k / count)]);
    }
    const half = (steps.length - 1) / 2;
    for (let i = 0; i < steps.length - 1; i++) {
      const fromNode = (half - Math.abs(i + 0.5 - half)) * 1.1;
      const grown = clamp((run * (half * 1.1 + 5.5) - fromNode) / 5.5);
      if (grown) weight += `<path d="${pathOf([steps[i], steps[i + 1]], false)}" stroke-width="${num(lerp(THIN, 3.3, smooth(grown)))}"/>`;
    }
  }

  // the ring stands clear of what is behind it, and its relation becomes the line on it
  const ring = seen[0];
  const pop = spring(clamp(t / 0.5));
  const radius = 4.45 * ring.near * pop;
  const rim = lerp(1.5, 1.9, part(t, 0.6, 1.6)) * ring.near * Math.min(1, pop);
  const clear = 1.1 * ring.near * (1 - part(t, 1.2, 1.7));
  const { starts, arrives, to } = relations[rootLink];
  const target = seen[to];
  const reached = Math.min(part(t, starts, arrives, slowing), 1 - (target.size * 0.8) / Math.hypot(target.x - ring.x, target.y - ring.y));
  const back = part(t, 1.3, 1.72, inOut);
  const own = place(22.8, 7.19, 0);
  const endX = lerp(lerp(ring.x, target.x, reached), own.x, back);
  const endY = lerp(lerp(ring.y, target.y, reached), own.y, back);
  const rimAt = radius / (Math.hypot(endX - ring.x, endY - ring.y) || 1);
  let glyph = circle(ring.x, ring.y, radius, ` stroke-width="${num(rim)}"`);
  if (t > starts && rimAt < 1)
    glyph += `<path d="${pathOf([[lerp(ring.x, endX, rimAt), lerp(ring.y, endY, rimAt)], [endX, endY]], false)}" stroke-width="${num(lerp(THIN * ring.near, 1.9, part(t, 1.62, 2.1)))}"/>`;

  const letters = weight ? `<mask id="${id}w" ${MASK_AREA}><g fill="none" stroke="#fff" stroke-linecap="round">${weight}</g></mask><path fill="#fff" stroke="none" mask="url(#${id}w)" d="${LETTERS.join("")}"/>` : "";
  return throughMask(
    id,
    `<g fill="none" stroke="#fff" stroke-linejoin="round">${lines}${letters}<g fill="#000">${nodes}${circle(ring.x, ring.y, radius + rim / 2 + clear, ` stroke="none"`)}</g>${glyph}</g>`,
  );
}

/* -------------------------------- orbit: the letters circle the ring, and roll out beside it */

const ORBIT = 25;
const LETTERS_FROM = 26.35;
const LETTERS_MIDDLE = 70.95;
let orbiting: Point[][][] | undefined;

function orbit(t: number, id: string): string {
  const letters = (orbiting ??= OUTLINES.slice(1).map((rings) => rings.map((ring) => inSteps(ring, 1.1))));
  const grown = part(t, 0.2, 0.9, (k) => 1 - (1 - k) ** 2.4);
  const open = part(t, 1.3, 2.2, inOut);
  // the circle they are on is opened until it is a straight line
  const bend = (1 - open) / ORBIT + 1e-5;
  const size = lerp(0.8, 1, open);
  const turned = -430 * (1 - part(t, 0, 1.75, slowing)) * RAD;
  const tilt = 21 * (1 - part(t, 1.35, 2.15)) * RAD;
  const away = lerp(84, 260, open);
  const middleX = lerp(CENTER_X, LETTERS_MIDDLE, open);
  const middleY = lerp(CENTER_Y + 1.5, CENTER_Y, open);
  const angleOf = (x: number) => (x - LETTERS_MIDDLE) * size * bend + turned;
  const place = ([x, y]: number[]) => {
    const angle = angleOf(x);
    const across = (Math.sin(angle) / bend) * grown;
    const up = (y - CENTER_Y) * size * lerp(0.2, 1, grown);
    const near = ((Math.cos(angle) - 1) / bend + ORBIT * (1 - open)) * grown;
    const scale = away / (away - near * Math.cos(tilt));
    return [middleX + across * scale, middleY + (up * Math.cos(tilt) + near * Math.sin(tilt)) * scale];
  };
  let behind = "";
  let before = "";
  letters.forEach((rings, i) => {
    const facing = lerp(Math.cos(angleOf((SPANS[i + 1].from + SPANS[i + 1].to) / 2)), 1, open);
    const d = rings.map((ring) => pathOf(ring.map(place), true)).join("");
    if (grown > 0.06 && facing < 0) behind += `<path d="${d}" fill-opacity="${num(lerp(0.75, 0.38, -facing))}"/>`;
    else if (grown > 0.06) before += `<path d="${d}"/>`;
  });
  const home = part(t, 1.25, 2.1, inOut);
  const x = lerp(CENTER_X, 5.4, home);
  const y = lerp(middleY, 7.14, home);
  const radius = 4.45 * lerp(1.55, 1, home) * spring(clamp(t / 0.5));
  const rim = 1.9 * lerp(1.45, 1, home) * Math.min(1, radius / 3);
  const line = part(t, 1.95, 2.35);
  // what is in front stands clear of what is behind it
  const clear = 1 - open;
  return throughMask(
    id,
    `<g fill="#fff">${behind}<circle cx="${num(x)}" cy="${num(y)}" r="${num(radius + rim / 2 + 1.4 * clear)}" fill="#000"/><circle cx="${num(x)}" cy="${num(y)}" r="${num(radius)}" fill="none" stroke="#fff" stroke-width="${num(rim)}"/>` +
      (clear > 0.1 ? `<g fill="#000" stroke="#000" stroke-width="${num(1.7 * clear)}">${before}</g>` : "") +
      `${before}${line ? `<path stroke="#fff" stroke-width="1.9" d="M9.8 7.19H${num(lerp(9.8, 22.8, line))}"/>` : ""}</g>`,
  );
}

/* -------------------------------- rings in water: a drop falls, and where its waves pass the letters they stay */

const WAVE = 3.05;
const DROP_LANDS = 0.26;

function ripples(t: number, id: string): string {
  const [x, y] = [5.4, 7.14];
  if (t < DROP_LANDS) {
    const fallen = (t / DROP_LANDS) ** 2;
    return `<ellipse fill="currentColor" cx="${x}" cy="${num(lerp(-14, y, fallen))}" rx="${num(lerp(0.3, 1.1, fallen))}" ry="${num(lerp(0.3, 2.4, fallen))}"/>`;
  }
  const front = 5 + 210 * part(t, DROP_LANDS, 2.42, (k) => k * 0.75 + k * k * 0.25);
  const drift = 30 * (1 - part(t, 1, 2.2)) ** 2;
  let waves = "";
  let letters = "";
  for (let r = 6.2 + (drift % WAVE); r < Math.min(front, 135); r += WAVE) {
    const since = front - r;
    const risen = smooth(clamp(since / 16));
    const wave = 0.95 * risen * (1 - part(since / 132, 0.22, 0.5)) * lerp(1, 0.6, r / 124);
    const stays = smooth(clamp((since - 12) / 44)) * lerp(0.35, 1, part(t, 0.95, 1.6));
    const circle = (width: number) => `<circle cx="${x}" cy="${y}" r="${num(r)}" stroke-width="${num(width)}"/>`;
    if (wave > 0.04) waves += circle(wave);
    if (r > 19 && (stays || wave > 0.04)) letters += circle(Math.max(wave, lerp(wave, WAVE * 1.12, stays)));
  }
  const filled = part(t, 2, 2.3);
  if (filled) letters += `<path stroke-width="${num(16 * filled)}" d="M24 7.12H118"/>`;
  const radius = 4.45 * springy(4.5, 1.2)(clamp((t - DROP_LANDS) / 0.6));
  const line = part(t, 0.5, 0.95, (k) => 1 - (1 - k) ** 3);
  const lineTo = (end: number, width: number, color: string) => `<path stroke="${color}" stroke-width="${width}" d="M9.4 7.19H${num(lerp(9.4, end, line))}"/>`;
  const fades = (name: string, ends: string, stops: [number, number][], color: string) =>
    `<linearGradient id="${id}${name}" gradientUnits="userSpaceOnUse" ${ends}>${stops.map(([at, opacity]) => `<stop offset="${at}" stop-color="${color}" stop-opacity="${opacity}"/>`).join("")}</linearGradient>`;
  return (
    fades("v", `x1="0" x2="0" y1="-13" y2="27.3"`, [[0, 0], [0.32, 1], [0.68, 1], [1, 0]], "#fff") +
    fades("h", `x1="-16" x2="131.5" y1="0" y2="0"`, [[0, 1], [0.11, 0], [0.86, 0], [1, 1]], "#000") +
    `<mask id="${id}w" ${MASK_AREA}><path fill="#fff" d="${LETTERS.join("")}"/></mask>` +
    throughMask(
      id,
      `<g fill="none"><g stroke="url(#${id}v)">${waves}</g><path fill="url(#${id}h)" d="${SHEET}"/><g mask="url(#${id}w)" stroke="#fff">${letters}</g>` +
        `<circle cx="${x}" cy="${y}" r="${num(radius + 1.9)}" fill="#000"/>${line ? lineTo(23.6, 3.6, "#000") + lineTo(22.8, 1.9, "#fff") : ""}` +
        `<circle cx="${x}" cy="${y}" r="${num(radius)}" stroke="#fff" stroke-width="1.9" fill="#000"/></g>`,
    )
  );
}

/* -------------------------------- back in time: the ring is a clock, and while its hand goes backwards the pieces come together */

interface Piece {
  letter: number;
  rings: Point[][];
  center: Point;
  /** Where it comes from, seen from its place in the letter. */
  way: Point;
  depth: number;
  spin: number;
  flips: number;
  axis: number;
  starts: number;
}

const PIECE_SECONDS = 1.15;
let broken: { pieces: Piece[]; wholeAt: number[] } | undefined;

function breakLetters() {
  const random = randomFrom(23);
  const pieces: Piece[] = [];
  LETTERS.forEach((_, letter) => {
    const rings = OUTLINES[letter + 1];
    const { from, to } = SPANS[letter + 1];
    const seeds: Point[] = [];
    for (let tries = 0; seeds.length < 6 && tries < 200; tries++) {
      const [x, y] = [lerp(from, to, random()), random() * LETTER_HEIGHT];
      if (seeds.every((q) => Math.hypot(x - q[0], y - q[1]) > 3.1)) seeds.push([x, y]);
    }
    for (const p of seeds) {
      // a piece is what is nearer to its seed than to any other
      const own = seeds.reduce((left, q) => (q === p ? left : cutAway(left, q[0] - p[0], q[1] - p[1], (q[0] ** 2 - p[0] ** 2 + q[1] ** 2 - p[1] ** 2) / 2)), rings);
      const points = own.flat();
      if (!points.length) continue;
      const center: Point = [0, 1].map((axis) => points.reduce((sum, q) => sum + q[axis], 0) / points.length) as Point;
      const angle = random() * 2 * Math.PI;
      pieces.push({
        letter,
        rings: own,
        center,
        way: [Math.cos(angle) * (8 + 13 * random()), Math.sin(angle) * (5 + 6 * random())],
        depth: random() < 0.3 ? -10 - 12 * random() : 20 + 80 * random(),
        spin: (random() - 0.5) * 11,
        flips: (random() - 0.5) * 12,
        axis: random() * Math.PI,
        starts: 0.22 + ((center[0] - LETTERS_FROM) / 90) * 0.75 + random() * 0.16,
      });
    }
  });
  return { pieces, wholeAt: LETTERS.map((_, letter) => PIECE_SECONDS + Math.max(...pieces.filter((p) => p.letter === letter).map((p) => p.starts))) };
}

function backInTime(t: number): string {
  const { pieces, wholeAt } = (broken ??= breakLetters());
  let shards = "";
  for (const { letter, rings, center, way, depth, spin, flips, axis, starts } of pieces) {
    const here = part(t, starts, starts + PIECE_SECONDS, (k) => k ** 1.5 * (1.8 - 0.8 * k));
    if (!here || t >= wholeAt[letter]) continue;
    const left = 1 - here;
    const scale = (60 / (60 + depth * left ** 1.3)) * smooth(clamp(here * 5));
    // it swings in along a curve, and turns over on the way
    const swing = 1.5 * left;
    const x = center[0] + (way[0] * Math.cos(swing) - way[1] * Math.sin(swing) * 1.4) * left;
    const y = center[1] + (way[1] * Math.cos(swing) + way[0] * Math.sin(swing) * 0.5) * left;
    const flat = Math.cos(flips * left);
    const [ca, sa, cs, ss] = [Math.cos(axis), Math.sin(axis), Math.cos(spin * left), Math.sin(spin * left)];
    for (const ring of rings) {
      const turned = ring.map((p) => {
        const [px, py] = [p[0] - center[0], p[1] - center[1]];
        const along = (px * ca + py * sa) * flat;
        const across = py * ca - px * sa;
        const [qx, qy] = [along * ca - across * sa, along * sa + across * ca];
        return [x + (qx * cs - qy * ss) * scale, y + (qx * ss + qy * cs) * scale];
      });
      shards += pathOf(turned, true);
    }
  }
  const whole = LETTERS.filter((_, letter) => t >= wholeAt[letter]).join("");
  const drawn = part(t, 0, 0.26);
  const hand = part(t, 0.12, 0.32);
  const turn = -1080 * part(t, 0.2, 2.35, (k) => (k < 0.5 ? 2 * k * k : 1 - 2 * (1 - k) ** 2));
  // the hours and the small hand are there only while it is a clock
  const clock = part(t, 0.26, 0.42) * (1 - part(t, 2, 2.3));
  const hours = Array.from({ length: 12 }, (_, i) => {
    const [cos, sin] = [Math.cos(i * 30 * RAD), Math.sin(i * 30 * RAD)];
    return `M${num(5.4 + 6.6 * cos)} ${num(7.14 + 6.6 * sin)}L${num(5.4 + 7.7 * cos)} ${num(7.14 + 7.7 * sin)}`;
  });
  return (
    `<g fill="currentColor">${shards ? `<path fill-rule="evenodd" d="${shards}"/>` : ""}${whole ? `<path d="${whole}"/>` : ""}</g>` +
    `<g fill="none" stroke="currentColor" stroke-width="1.9"><circle cx="5.4" cy="7.14" r="4.45" stroke-dasharray="${num(27.96 * drawn)} 99"/>` +
    (clock ? `<path stroke-width="0.65" opacity="${num(clock)}" d="${hours.join("")}"/><path stroke-width="${num(1.1 * clock)}" stroke-linecap="round" transform="rotate(${num(turn / 12 - 60)} 5.4 7.14)" d="M5.4 7.14H8"/>` : "") +
    (hand ? `<path transform="rotate(${num(turn)} 5.4 7.19)" d="M9.8 7.19H${num(Math.max(9.8, lerp(5.4, 22.8, hand)))}"/>` : "") +
    "</g>"
  );
}

/* -------------------------------- folding rule: the ring's line runs out, and the letters fold up out of it */

interface Bar {
  rings: Point[][];
  hinge: Point;
  /** The bar it hangs on; the first of a letter lies in the line. */
  on: number;
  /** How many degrees it is folded, or a door that is shut. */
  folded: number | "door";
}

let folding: Bar[][] | undefined;

function makeRule(): Bar[][] {
  type Part = [part: (rings: Point[][]) => Point[][], hinge: Point, on: number, folded: number | "door"];
  const within = (left: number, right: number, top = -5, bottom = 20) => (rings: Point[][]) => cutAway(cutAway(cutAway(cutAway(rings, -1, 0, -left), 1, 0, right), 0, -1, -top), 0, 1, bottom);
  // a leg of the A: what is outside its inner edge, and its half of the top
  const leg = (side: 1 | -1) => (rings: Point[][]) => {
    const [a, b, c] = side > 0 ? [6.23, 2, 412.26] : [-6.23, 2, -400.87];
    return [...cutAway(cutAway(rings, a, b, c), side, 0, side * 65.25), ...cutAway(cutAway(cutAway(rings, -a, -b, -c), 0, 1, 5), side, 0, side * 65.25)];
  };
  const barOfA = (rings: Point[][]) => cutAway(cutAway(cutAway(rings, 0, -1, -5), -6.23, -2, -412.26), 6.23, -2, 400.87);
  const letterE = (x: number): Part[] => [
    [within(x, x + 2.09), [x + 1.04, 7.19], -1, 90],
    [within(x + 2.09, 200, -5, 2.03), [x + 1.04, 1.01], 0, 90],
    [within(x + 2.09, 200, 5, 9), [x + 1.04, 7.06], 0, 90],
    [within(x + 2.09, 200, 12, 20), [x + 1.04, 13.22], 0, -90],
  ];
  const letters: Part[][] = [
    [
      [within(26, 28.44), [27.4, 7.19], -1, 90],
      [within(28.44, 200), [28.44, 7], 0, "door"],
    ],
    letterE(38.55),
    [
      [within(49, 51.76), [50.72, 7.19], -1, 90],
      [within(51.76, 200, 12), [50.72, 13.22], 0, -90],
    ],
    [
      [leg(1), [62.75, 7.19], -1, 71],
      [leg(-1), [65.25, 0.9], 0, 38],
      [barOfA, [63.2, 10.1], 0, "door"],
    ],
    [
      [within(73.8, 76, 1.91), [74.9, 7.19], -1, 90],
      [within(69, 81, -5, 1.91), [74.9, 0.95], 0, 90],
    ],
    [
      [within(81, 83.34), [82.3, 7.19], -1, 90],
      [within(83.34, 92), [83.34, 7], 0, "door"],
    ],
    [
      [within(94, 96.2), [95.15, 7.19], -1, 90],
      [within(96.2, 200), [96.2, 7], 0, "door"],
    ],
    letterE(106.71),
  ];
  return letters.map((parts, letter) => parts.map(([own, hinge, on, folded]) => ({ rings: own(OUTLINES[letter + 1]).map((ring) => inSteps(ring, 1.6)), hinge, on, folded })));
}

function foldingRule(t: number): string {
  const letters = (folding ??= makeRule());
  const reach = Math.min(115.5, lerp(10, 116, part(t, 0.2, 1, linear)));
  let bars = "";
  let whole = "";
  let used = 22.8;
  letters.forEach((parts, letter) => {
    const end = SPANS[letter + 1].to;
    const starts = 0.2 + (0.8 * (end - 10)) / 106;
    if (t <= starts) return;
    used = end - 1.4 * (1 - part(t, starts, starts + 0.1));
    if (t > starts + 1.02) {
      whole += LETTERS[letter];
      return;
    }
    const moves: ((p: number[]) => number[])[] = [];
    parts.forEach(({ rings, hinge: [hx, hy], on, folded }, i) => {
      const from = starts + (i ? 0.2 + i * 0.07 : 0);
      const left = 1 - springy(5.6, i ? 0.95 : 0.85)(clamp((t - from) / (i ? 0.6 : 0.62)));
      const angle = (folded === "door" ? 90 : folded) * left * RAD;
      const [cos, sin] = [Math.cos(angle), Math.sin(angle)];
      const own =
        folded === "door"
          ? ([x, y]: number[]) => [hx + (x - hx) * cos, hy + (y - hy) * (1 + 0.02 * (x - hx) * sin)]
          : ([x, y]: number[]) => [hx + (x - hx) * cos - (y - hy) * sin, hy + (x - hx) * sin + (y - hy) * cos];
      const move = on < 0 ? own : (p: number[]) => moves[on](own(p));
      moves.push(move);
      bars += `<path d="${rings.map((ring) => pathOf(ring.map(move), true)).join("")}"/>`;
    });
  });
  const line = `M9.8 7.19H${num(Math.min(22.8, reach))}${reach > used ? `M${num(used)} 7.19H${num(reach)}` : ""}`;
  return (
    `<g fill="currentColor"><g fill-rule="evenodd">${bars}</g>${whole ? `<path d="${whole}"/>` : ""}</g>` +
    `<g fill="none" stroke="currentColor" stroke-width="1.9"><circle cx="5.4" cy="7.14" r="4.45" stroke-dasharray="${num(27.96 * part(t, 0, 0.26))} 99"/>${t > 0.2 ? `<path d="${line}"/>` : ""}</g>`
  );
}

/* -------------------------------- regroup: small blocks stand as a chart, and are then grouped another way */

interface Block {
  /** Its place in the logo. */
  x: number;
  y: number;
  /** And in the chart, seen from the middle. */
  across: number;
  down: number;
  row: number;
  column: number;
  late: number;
  way: number;
}

const COLUMNS = 15;
let blocks: Block[] | undefined;

function makeBlocks(): Block[] {
  const random = randomFrom(7);
  const places: Point[] = [];
  OUTLINES.forEach((rings, shape) => {
    const edges = rings.flatMap((ring) => ring.map((p, i) => [p, ring[(i + 1) % ring.length]]));
    for (let x = SPANS[shape].from + 0.5225; x < SPANS[shape].to; x += 1.045) {
      for (let row = 0; row < 14; row++) {
        const y = ((row + 0.5) * LETTER_HEIGHT) / 14;
        const crossed = edges.filter(([a, b]) => a[1] > y !== b[1] > y && x < a[0] + ((b[0] - a[0]) * (y - a[1])) / (b[1] - a[1]));
        if (crossed.length % 2) places.push([x, y]);
      }
    }
  });
  const mixed = places.map((p) => ({ p, order: random() })).sort((a, b) => a.order - b.order);
  const heap = (column: number, middle: number, width: number) => Math.exp(-(((column - middle) / width) ** 2));
  const heights = Array.from({ length: COLUMNS }, (_, c) => 0.42 + 1.05 * heap(c, 4.2, 2.3) + 0.8 * heap(c, 10.6, 1.9) + 0.22 * random());
  const total = heights.reduce((a, b) => a + b);
  const made: Block[] = [];
  heights.forEach((height, column) => {
    const count = column === COLUMNS - 1 ? mixed.length - made.length : Math.round((height / total) * mixed.length);
    for (let i = 0; i < count; i++) {
      const [x, y] = mixed[made.length].p;
      const row = Math.floor(i / 3);
      made.push({ x, y, row, column, across: (column - (COLUMNS - 1) / 2) * 6.1 + ((i % 3) - 1) * 1.2, down: 12 - row * 1.2, late: random(), way: random() - 0.5 });
    }
  });
  return made;
}

function regroup(t: number, id: string): string {
  blocks ??= makeBlocks();
  const turn = 44 * (1 - part(t, 0, 1.5)) * RAD;
  const tilt = 9 * (1 - part(t, 0.9, 1.6)) * RAD;
  const merged = part(t, 2, 2.5);
  let d = "";
  for (const { x, y, across, down, row, column, late, way } of blocks) {
    const landed = clamp((t - 0.02 - column * 0.024 - row * 0.02) / 0.34);
    if (!landed) continue;
    const leaves = 1 + (x / 115) * 0.34 + late * 0.16;
    const k = part(t, leaves, leaves + 0.55, inOut);
    const arch = Math.sin(Math.PI * k);
    const px = lerp(across, x - CENTER_X, k);
    const py = lerp(down - 15 * (1 - landed) ** 2, y - CENTER_Y, k) - arch * (4 + way * 12);
    const pz = arch * (12 + way * 26);
    const away = pz * Math.cos(turn) - px * Math.sin(turn);
    const near = 150 / (150 - away);
    const grows = 1.86 + (x / 115) * 0.24;
    const half = near * lerp(0.5, lerp(0.44, 0.78, part(t, grows, grows + 0.42)), k) * Math.min(1, landed * 2);
    const wide = half * lerp(Math.cos(turn), 1, k);
    d += `M${num(CENTER_X + (px * Math.cos(turn) + pz * Math.sin(turn)) * near - wide)} ${num(CENTER_Y + (py * Math.cos(tilt) + away * Math.sin(tilt)) * near - half)}h${num(2 * wide)}v${num(2 * half)}h${num(-2 * wide)}z`;
  }
  if (!d) return "";
  // what sticks out of the letters fades as the blocks grow together
  const fades = merged ? `<mask id="${id}k" ${MASK_AREA}><path fill="#fff" fill-opacity="${num(1 - merged)}" d="${SHEET}"/><path fill="#fff" d="${SHAPES.join("")}"/></mask>` : "";
  return `${fades}<path fill="currentColor"${merged ? ` mask="url(#${id}k)"` : ""} d="${d}"/>`;
}

/* -------------------------------- flock: birds come out of the distance, turn together, and land as the name */

interface Bird {
  x: number;
  y: number;
  /** The way of the stroke it lands on, and how much of it it covers. */
  angle: number;
  half: number;
  /** Its place in the flock. */
  own: [number, number, number];
  late: number;
  beat: number;
}

let birds: Bird[] | undefined;

function makeFlock(): Bird[] {
  const random = randomFrom(41);
  const arc = (cx: number, cy: number, rx: number, ry: number, from: number, to: number) =>
    Array.from({ length: 13 }, (_, i): Point => {
      const a = lerp(from, to, i / 12) * RAD;
      return [cx + rx * Math.cos(a), cy + ry * Math.sin(a)];
    });
  const letterE = (x: number): Point[][] => [[[x, 0.6], [x, 13.7]], [[x + 1.5, 1.01], [x + 7.3, 1.01]], [[x + 1.5, 7.06], [x + 6.3, 7.06]], [[x + 1.5, 13.22], [x + 7.3, 13.22]]];
  const strokes: Point[][] = [
    arc(5.4, 7.14, 4.45, 4.45, 0, 360), [[10.8, 7.19], [22.3, 7.19]],
    // R
    [[27.4, 0.6], [27.4, 13.7]], [[28.9, 0.95], [31.75, 0.95], ...arc(31.75, 4.07, 3.18, 3.12, -90, 90), [28.9, 7.2]], [[32.3, 8], [34.9, 13.7]],
    ...letterE(39.6),
    // L, A, T
    [[50.72, 0.6], [50.72, 13.7]], [[52.2, 13.22], [58, 13.22]],
    [[60.7, 13.7], [65.25, 0.8], [69.8, 13.7]], [[63, 10.1], [67.6, 10.1]],
    [[70.6, 0.95], [79.2, 0.95]], [[74.9, 2.3], [74.9, 13.7]],
    // U, D
    [[82.29, 0.6], [82.29, 9.4], ...arc(86.15, 9.4, 3.86, 3.89, 180, 0), [90.01, 0.6]],
    [[95.15, 0.6], [95.15, 13.7]], [[96.7, 1.01], [98.8, 1.01], ...arc(98.8, 7.12, 4.03, 6.1, -90, 90), [96.7, 13.22]],
    ...letterE(107.75),
  ];
  const made: Bird[] = [];
  for (const stroke of strokes) {
    const steps = stroke.slice(1).map((p, i) => Math.hypot(p[0] - stroke[i][0], p[1] - stroke[i][1]));
    const length = steps.reduce((a, b) => a + b);
    const count = Math.max(2, Math.round(length / 1.25));
    for (let i = 0, k = 0, before = 0; i < count; i++) {
      const at = (length * (i + 0.5)) / count;
      while (k < steps.length - 1 && before + steps[k] < at) before += steps[k++];
      const [p, q] = [stroke[k], stroke[k + 1]];
      const share = (at - before) / (steps[k] || 1);
      const [up, round, out] = [Math.acos(2 * random() - 1), random() * 2 * Math.PI, random() ** 0.45];
      made.push({
        x: lerp(p[0], q[0], share),
        y: lerp(p[1], q[1], share),
        angle: Math.atan2(q[1] - p[1], q[0] - p[0]),
        half: length / count / 2,
        own: [out * Math.sin(up) * Math.cos(round), out * Math.sin(up) * Math.sin(round), out * Math.cos(up)],
        late: random(),
        beat: random() * 2 * Math.PI,
      });
    }
  }
  return made;
}

function flock(t: number, id: string): string {
  birds ??= makeFlock();
  const placeOf = ({ x, y, own, late }: Bird, time: number) => {
    const u = time - late * 0.13 + own[0] * 0.07;
    const swell = 1 + 0.35 * Math.sin(u * 4.2 + own[1] * 2);
    const wide = lerp(30, 21, part(u, 0.2, 1)) * swell;
    const [cos, sin] = [Math.cos(u * 2.9), Math.sin(u * 2.9)];
    const across = own[0] * cos + own[2] * sin;
    // out of the distance, down to the left, and up and round to the right
    const depth = lerp(-330, 6, part(u, -0.25, 0.95, (k) => 1 - (1 - k) ** 3)) + 16 * Math.sin(u * 3.1) + (own[2] * cos - own[0] * sin) * wide * 0.9;
    const near = 110 / (110 - depth);
    const flownX = CENTER_X + (34 * Math.sin(u * 2.75 - 1.15) + across * wide) * near;
    const flownY = CENTER_Y + (5.5 * Math.sin(u * 4.3 + 0.5) + own[1] * 9.5 * swell + across * 3.4 * Math.sin(u * 3.4)) * near;
    const lands = 1 + (x / 115) * 0.42 + late * 0.14;
    const k = part(time, lands, lands + 0.72, (s) => 1 - (1 - s) ** 2.6);
    const landed = lerp(k, smooth(k), 0.5);
    return { x: lerp(flownX, x, landed), y: lerp(flownY, y, landed), near, k };
  };
  let flying = "";
  let weight = "";
  for (const bird of birds) {
    const { x, y, near, k } = placeOf(bird, t);
    const next = placeOf(bird, t + 0.02);
    const heading = Math.atan2(next.y - y, next.x - x);
    const down = part(k, 0.72, 1);
    const angle = heading + Math.atan(Math.tan(bird.angle - heading)) * down;
    const size = lerp(near, 1, down);
    const half = lerp(1.15 * size * (0.75 + 0.3 * Math.sin(t * 24 + bird.beat)), bird.half + 0.1, down);
    const [cos, sin] = [Math.cos(angle), Math.sin(angle)];
    // the wings beat, and lie flat once it has landed
    const lift = half * 0.62 * (0.35 + 0.65 * Math.sin(t * 26 + bird.beat)) * (1 - down);
    const wings = [[x - cos * half, y - sin * half], ...(down < 1 ? [[x - sin * lift, y + cos * lift]] : []), [x + cos * half, y + sin * half]];
    const fills = 1.98 + (bird.x / 115) * 0.3;
    const full = part(t, fills, fills + 0.4);
    if (full) weight += `<path d="${pathOf(wings, false)}" stroke-width="${num(lerp(0.82, 3.5, full))}"/>`;
    if (full < 0.9 && size > 0.12) flying += `<path d="${pathOf(wings, false)}" stroke-width="${num(0.82 * size)}"/>`;
  }
  return (
    `<g fill="none" stroke="currentColor" stroke-linecap="round">${flying}</g>` +
    (weight ? `<mask id="${id}w" ${MASK_AREA}><g fill="none" stroke="#fff" stroke-linecap="round">${weight}</g></mask><g mask="url(#${id}w)">${STILL}</g>` : "")
  );
}

/* -------------------------------- choosing and playing one */

export const LOGO_INTROS: LogoIntro[] = [
  { key: "untangle", seconds: 2.86, frame: untangle },
  { key: "drifts", seconds: 2.82, frame: drifts },
  { key: "looking-glass", seconds: 2.74, frame: lookingGlass },
  { key: "node-graph", seconds: 2.8, frame: nodeGraph },
  { key: "orbit", seconds: 2.45, frame: orbit },
  { key: "ripples", seconds: 2.45, frame: ripples },
  { key: "back-in-time", seconds: 2.5, frame: backInTime },
  { key: "folding-rule", seconds: 2.1, frame: foldingRule },
  { key: "regroup", seconds: 2.55, frame: regroup },
  { key: "flock", seconds: 2.7, frame: flock },
];

const lastKey = "relatude.logo.intro";
let last: string | null = null;

/** One at random, but not the one this browser saw last. */
export function nextLogoIntro(): LogoIntro {
  try {
    last = localStorage.getItem(lastKey) ?? last;
  } catch {
    // storage unavailable: not the last one in this page
  }
  const others = LOGO_INTROS.filter((intro) => intro.key !== last);
  return others[Math.floor(Math.random() * others.length)];
}

/**
 * Plays an intro in an svg whose viewBox is the wordmark's, and leaves the still wordmark there; with none it is there
 * at once. The svg has data-playing until the letters are nearly done. Answers how to stop it.
 */
export function playLogoIntro(svg: SVGSVGElement, intro: LogoIntro | null, id: string): () => void {
  if (!intro) {
    svg.innerHTML = STILL;
    return () => {};
  }
  let at = 0;
  let before = 0;
  let request = 0;
  last = intro.key;
  try {
    localStorage.setItem(lastKey, last);
  } catch {
    // as above
  }
  svg.innerHTML = "";
  svg.toggleAttribute("data-playing", true);
  const step = (now: number) => {
    // a tab out of sight gets no frames, and goes on from where it was
    if (before) at += Math.min(0.05, (now - before) / 1000);
    before = now;
    try {
      svg.innerHTML = at < intro.seconds ? intro.frame(at, id) : STILL;
    } catch {
      at = intro.seconds; // a logo that cannot move must not take the login with it
      svg.innerHTML = STILL;
    }
    svg.toggleAttribute("data-playing", at < intro.seconds - 0.5);
    if (at < intro.seconds) request = requestAnimationFrame(step);
  };
  request = requestAnimationFrame(step);
  return () => cancelAnimationFrame(request);
}
