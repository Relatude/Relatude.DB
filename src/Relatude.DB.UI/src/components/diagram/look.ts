import { embeddedColor, indexMarks, kindMeta, propertyColor, relationColor } from "../DatamodelIcons";
import { headerHeight, rowHeight, type Box, type Edge } from "./model";

/** The colours the drawing is made with, as the page's stylesheet says them. */
export interface Theme {
  stage: string;
  panel: string;
  border: string;
  text: string;
  textMuted: string;
  textFaint: string;
  accent: string;
  accentSoft: string;
  hover: string;
  family: string;
}

export function readTheme(el: HTMLElement): Theme {
  const cs = getComputedStyle(el);
  const v = (name: string) => cs.getPropertyValue(name).trim();
  return {
    stage: v("--stage"),
    panel: v("--panel"),
    border: v("--border"),
    text: v("--text"),
    textMuted: v("--text-muted"),
    textFaint: v("--text-faint"),
    accent: v("--accent"),
    accentSoft: v("--accent-soft"),
    hover: v("--hover"),
    family: cs.fontFamily,
  };
}

export interface Font {
  size: number;
  weight: number;
  spacing: number;
}

/** What a box is made of. The canvas that fills its texture and the SVG file are both painted from these. */
export type Item =
  | { kind: "path"; d: string; fill?: string; stroke?: string; width?: number; dash?: number[]; shadow?: boolean }
  | { kind: "text"; x: number; y: number; text: string; font: Font; fill: string; anchor: "start" | "middle" | "end"; opacity?: number; halo?: string }
  | { kind: "icon"; x: number; y: number; size: number; svg: string };

const fonts = {
  kind: { size: 10, weight: 600, spacing: 0.6 },
  badge: { size: 9, weight: 700, spacing: 0.36 },
  title: { size: 13, weight: 700, spacing: 0 },
  prop: { size: 11.5, weight: 400, spacing: 0 },
  type: { size: 10.5, weight: 400, spacing: 0 },
  label: { size: 10.5, weight: 400, spacing: 0 },
  strongLabel: { size: 10.5, weight: 600, spacing: 0 },
} satisfies Record<string, Font>;

export const cornerOfBox = 8;
export const bodyStroke = 1.2;
export const innerDash = [5, 3];
/** Where a box's first row begins. */
export const rowsTop = headerHeight + 4;
const iconSize = 14;
const markSize = 11;
const badgeWidth = 36;

/** What a box looks like besides what the model says of it. */
export interface BoxLook {
  color: string;
  /** its icon as SVG, already in its colour; null for none, or none yet */
  icon: string | null;
  /** whether the icon has colours of its own, and so gets a white disc to sit on */
  disc: boolean;
  open: boolean;
  selectedProperty: string | null;
}

const ruler = document.createElement("canvas").getContext("2d")!;
const fitted = new Map<string, { text: string; width: number }>();

export function setFont(ctx: CanvasRenderingContext2D, font: Font, family: string) {
  ctx.font = `${font.weight} ${font.size}px ${family}`;
  ctx.letterSpacing = font.spacing + "px";
}

/** The text cut with an ellipsis to the room there is, and how wide it came out. */
export function fit(text: string, font: Font, family: string, room = Infinity): { text: string; width: number } {
  const key = `${font.size}|${font.weight}|${family}|${Math.round(room)}|${text}`;
  const known = fitted.get(key);
  if (known) return known;
  setFont(ruler, font, family);
  let shown = text;
  let width = ruler.measureText(text).width;
  if (width > room) {
    let lo = 1;
    let hi = text.length;
    while (lo < hi) {
      const mid = (lo + hi + 1) >> 1;
      if (ruler.measureText(text.slice(0, mid) + "…").width <= room) lo = mid;
      else hi = mid - 1;
    }
    shown = text.slice(0, lo) + "…";
    width = ruler.measureText(shown).width;
  }
  if (fitted.size > 20_000) fitted.clear();
  const result = { text: shown, width };
  fitted.set(key, result);
  return result;
}

const roundRect = (x: number, y: number, w: number, h: number, r: number) =>
  `M${x + r} ${y}h${w - 2 * r}a${r} ${r} 0 0 1 ${r} ${r}v${h - 2 * r}a${r} ${r} 0 0 1 ${-r} ${r}h${2 * r - w}a${r} ${r} 0 0 1 ${-r} ${-r}v${2 * r - h}a${r} ${r} 0 0 1 ${r} ${-r}z`;
const circle = (cx: number, cy: number, r: number) => `M${cx - r} ${cy}a${r} ${r} 0 1 0 ${2 * r} 0a${r} ${r} 0 1 0 ${-2 * r} 0z`;

/** Where the badge of an inner type sits in the header, which is also where its hint is given. */
export function badgePlace(box: Box, hasIcon: boolean, family: string): { x: number; w: number } | null {
  if (!box.type.IsInnerNode) return null;
  const kind = kindMeta[box.type.ModelType] ?? kindMeta.Class;
  return { x: kindLeft(hasIcon) + fit(kind.label.toUpperCase(), fonts.kind, family).width + 8, w: badgeWidth };
}
const kindLeft = (hasIcon: boolean) => (hasIcon ? 12 + iconSize + 6 : 12);

/**
 * One type as a box: the header in its source's colour with its icon, its kind, a badge when it only
 * exists embedded, and its name; then a row per property, with its type's colour, the marks for how it
 * is indexed, and its property type.
 */
export function boxItems(box: Box, look: BoxLook, theme: Theme, marks: Record<string, string>): Item[] {
  const items: Item[] = [];
  const { w, h } = box;
  const r = cornerOfBox;
  const family = theme.family;
  const kind = kindMeta[box.type.ModelType] ?? kindMeta.Class;
  items.push({ kind: "path", d: roundRect(0, 0, w, h, r), fill: theme.panel, stroke: theme.border, width: bodyStroke, dash: box.type.IsInnerNode ? innerDash : undefined, shadow: true });
  items.push({ kind: "path", d: `M0 ${r}a${r} ${r} 0 0 1 ${r} ${-r}h${w - 2 * r}a${r} ${r} 0 0 1 ${r} ${r}v${headerHeight - r}h${-w}z`, fill: look.color });
  if (look.icon) {
    const top = (headerHeight - iconSize) / 2;
    if (look.disc) items.push({ kind: "path", d: circle(11 + iconSize / 2, headerHeight / 2, iconSize * 0.68), fill: "#ffffff" });
    items.push({ kind: "icon", x: 11, y: top, size: iconSize, svg: look.icon });
  }
  const left = kindLeft(look.icon !== null);
  const kindText = fit(kind.label.toUpperCase(), fonts.kind, family);
  items.push({ kind: "text", x: left, y: headerHeight / 2 + 4.5, text: kindText.text, font: fonts.kind, fill: "#ffffff", anchor: "start", opacity: 0.85 });
  let used = left + kindText.width + 8;
  const badge = badgePlace(box, look.icon !== null, family);
  if (badge) {
    items.push({ kind: "path", d: roundRect(badge.x, 6, badge.w, headerHeight - 12, 5), fill: "rgba(255, 255, 255, 0.3)" });
    items.push({ kind: "text", x: badge.x + badge.w / 2, y: headerHeight / 2 + 3.5, text: "inner", font: fonts.badge, fill: "#ffffff", anchor: "middle" });
    used = badge.x + badge.w + 8;
  }
  items.push({ kind: "text", x: w - 10, y: headerHeight / 2 + 4.5, text: fit(box.type.CodeName, fonts.title, family, w - 10 - used).text, font: fonts.title, fill: "#ffffff", anchor: "end" });
  box.rows.forEach((row, i) => {
    const top = rowsTop + i * rowHeight;
    const mid = top + rowHeight / 2;
    if (look.selectedProperty === row.id) items.push({ kind: "path", d: roundRect(4, top, w - 8, rowHeight, 3), fill: theme.accentSoft });
    items.push({ kind: "path", d: circle(14, mid, 3.5), fill: propertyColor(row.propertyType) });
    const type = fit(row.propertyType, fonts.type, family);
    // the marks sit between the name and the type, and the name gives up the room
    const name = fit(row.name, fonts.prop, family, w - 24 - 10 - type.width - 8 - row.marks.length * markSize);
    items.push({ kind: "text", x: 24, y: mid + 4, text: name.text, font: fonts.prop, fill: theme.text, anchor: "start" });
    row.marks.forEach((key, m) => items.push({ kind: "icon", x: 26 + name.width + m * markSize, y: mid - markSize / 2, size: markSize, svg: marks[key] }));
    items.push({ kind: "text", x: w - 10, y: mid + 4, text: type.text, font: fonts.type, fill: theme.textMuted, anchor: "end" });
  });
  if (hasFooter(box, look.open)) {
    const text = box.more > 0 ? `+${box.more} more — click to show` : "show fewer";
    items.push({ kind: "text", x: 24, y: rowsTop + (box.rows.length + 0.5) * rowHeight + 4, text, font: fonts.type, fill: theme.accent, anchor: "start" });
  } else if (box.rows.length === 0) {
    items.push({ kind: "text", x: 24, y: rowsTop + rowHeight / 2 + 4, text: "no properties", font: fonts.type, fill: theme.textMuted, anchor: "start" });
  }
  return items;
}

export const hasFooter = (box: Box, open: boolean) => box.more > 0 || open;

/** Which of a box's rows a point in it is on: a property, the footer, or none. */
export function rowAt(box: Box, open: boolean, x: number, y: number): number | "footer" | null {
  if (x < 4 || x > box.w - 4 || y < rowsTop) return null;
  const i = Math.floor((y - rowsTop) / rowHeight);
  if (i < box.rows.length) return i;
  return i === box.rows.length && hasFooter(box, open) ? "footer" : null;
}

export const markTitle = (key: string) => indexMarks.find((m) => m.key === key)?.title ?? "";

/** What the name of a line is written with. */
export function labelItem(edge: Exclude<Edge, { kind: "inherits" }>, theme: Theme): Extract<Item, { kind: "text" }> {
  const strong = edge.kind !== "reference";
  const fill = edge.kind === "relation" ? relationColor : edge.kind === "embeds" ? embeddedColor : theme.textMuted;
  return { kind: "text", x: 0, y: 0, text: edge.label, font: strong ? fonts.strongLabel : fonts.label, fill, anchor: "start", halo: theme.panel };
}

export interface Stroke {
  color: string;
  width: number;
  dash: number[] | null;
}

/** How a line is drawn: inheritance dashed, a reference dotted, a relation and an embedded type solid. */
export function strokeOf(edge: Edge, highlighted: boolean, theme: Theme): Stroke {
  const s: Stroke =
    edge.kind === "inherits"
      ? { color: theme.textFaint, width: 1.4, dash: [6, 4] }
      : edge.kind === "reference"
        ? { color: theme.accent, width: 1.4, dash: [2, 3] }
        : { color: edge.kind === "relation" ? relationColor : embeddedColor, width: 1.6, dash: null };
  return highlighted ? { ...s, width: 3 } : s;
}

/** A shape at the end of a line: its outline in the drawing, filled and for an open arrow outlined too. */
export interface Mark {
  points: { x: number; y: number }[];
  fill: string;
  stroke: { color: string; width: number } | null;
}

/**
 * What ends a line: a hollow arrow at the parent, an arrow at what a relation or a property points to,
 * a dot at both ends of a symmetric relation, and the filled diamond of containment at the type that
 * embeds another. They grow with the line's width.
 */
export function marksOf(edge: Edge, points: { x: number; y: number }[], stroke: Stroke, theme: Theme): Mark[] {
  const n = points.length;
  if (n < 2) return [];
  const out: Mark[] = [];
  const place = (at: { x: number; y: number }, toward: { x: number; y: number }, shape: [number, number][], scale: number, outline = false) => {
    const a = Math.atan2(toward.y - at.y, toward.x - at.x);
    const [c, s] = [Math.cos(a) * scale, Math.sin(a) * scale];
    out.push({
      points: shape.map(([x, y]) => ({ x: at.x + x * c - y * s, y: at.y + x * s + y * c })),
      fill: outline ? theme.panel : stroke.color,
      stroke: outline ? { color: stroke.color, width: 1.2 * scale } : null,
    });
  };
  const arrow: [number, number][] = [[10, -5], [0, 0], [10, 5]];
  const dot = (at: { x: number; y: number }) => place(at, { x: at.x + 1, y: at.y }, dotShape, (stroke.width * 7) / 12);
  const last = points[n - 1];
  if (edge.kind === "inherits") place(last, points[n - 2], arrow, stroke.width, true);
  else if (edge.kind === "relation" && !edge.directed) dot(last);
  else place(last, points[n - 2], arrow, stroke.width * 0.75);
  if (edge.kind === "embeds") place(points[0], points[1], [[0, 0], [7, -4], [14, 0], [7, 4]], (stroke.width * 10) / 14);
  if (edge.kind === "relation" && edge.symmetric) dot(points[0]);
  return out;
}
const dotShape = Array.from({ length: 20 }, (_, i): [number, number] => [4 * Math.cos((i * Math.PI) / 10), 4 * Math.sin((i * Math.PI) / 10)]);
