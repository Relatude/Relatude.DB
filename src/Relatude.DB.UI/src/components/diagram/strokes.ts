import { lineFloats, rgba } from "./gl";
import type { Mark, Stroke } from "./look";
import type { Pt } from "./router";

/** A line with what ends it, as triangles. */
export interface Mesh {
  vertices: Float32Array;
  indexes: Uint32Array;
}

export function meshOf(runs: Pt[][], stroke: Stroke, marks: Mark[], alpha: number): Mesh {
  const vertices: number[] = [];
  const indexes: number[] = [];
  let count = 0;
  const color = (css: string) => {
    const c = rgba(css);
    return [c[0], c[1], c[2], c[3] * alpha];
  };

  function band(points: Pt[], closed: boolean, width: number, dash: number[] | null, ink: number[], start: number): number {
    const n = points.length;
    const pieces = closed ? n : n - 1;
    const dir = (i: number): Pt => {
      const a = points[(i + n) % n];
      const b = points[(i + 1 + n) % n];
      const l = Math.hypot(b.x - a.x, b.y - a.y) || 1;
      return { x: (b.x - a.x) / l, y: (b.y - a.y) / l };
    };
    let s = start;
    const first = count;
    const total = closed ? n + 1 : n;
    for (let i = 0; i < total; i++) {
      const p = points[i % n];
      const before = closed || i > 0 ? dir(i - 1) : dir(0);
      const after = closed || i < n - 1 ? dir(i) : before;
      // the corner's own normal, longer the sharper the corner
      const nx = -(before.y + after.y);
      const ny = before.x + after.x;
      const l = Math.hypot(nx, ny) || 1;
      const sharp = Math.min(3, 1 / Math.max(0.01, (-before.y * nx + before.x * ny) / l));
      for (const side of [1, -1]) vertices.push(p.x, p.y, (nx / l) * sharp * side, (ny / l) * sharp * side, s, (width / 2) * side, dash ? dash[0] : 0, dash ? dash[1] : 0, ...ink);
      count += 2;
      if (i < pieces) {
        const q = points[(i + 1) % n];
        s += Math.hypot(q.x - p.x, q.y - p.y);
        const v = first + i * 2;
        indexes.push(v, v + 1, v + 2, v + 2, v + 1, v + 3);
      }
    }
    return s;
  }

  const ink = color(stroke.color);
  let s = 0;
  for (const run of runs) s = band(run, false, stroke.width, stroke.dash, ink, s);
  for (const m of marks) {
    const fill = color(m.fill);
    const first = count;
    for (const p of m.points) vertices.push(p.x, p.y, 0, 0, 0, 0, 0, 0, ...fill);
    count += m.points.length;
    for (let i = 1; i + 1 < m.points.length; i++) indexes.push(first, first + i, first + i + 1);
    if (m.stroke) band(m.points, true, m.stroke.width, null, color(m.stroke.color), 0);
  }
  return { vertices: new Float32Array(vertices), indexes: new Uint32Array(indexes) };
}

/** Many meshes as one, in the order they are drawn. */
export function joinMeshes(meshes: Mesh[]): Mesh {
  let v = 0;
  let i = 0;
  for (const m of meshes) {
    v += m.vertices.length;
    i += m.indexes.length;
  }
  const vertices = new Float32Array(v);
  const indexes = new Uint32Array(i);
  v = i = 0;
  for (const m of meshes) {
    vertices.set(m.vertices, v);
    const base = v / lineFloats;
    for (let k = 0; k < m.indexes.length; k++) indexes[i + k] = m.indexes[k] + base;
    v += m.vertices.length;
    i += m.indexes.length;
  }
  return { vertices, indexes };
}
