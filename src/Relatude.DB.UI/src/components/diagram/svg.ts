import { indexMarks } from "../DatamodelIcons";
import { printPalette } from "../../svgExport";
import { svgDataUrl } from "../../server/icons";
import { gapRadius } from "./arrange";
import { bodyStroke, boxItems, labelItem, marksOf, strokeOf, type Item, type Theme } from "./look";
import { labelPlace, orthoPath, plainPath } from "./router";
import type { Snapshot } from "./picture";

const printTheme = (family: string): Theme => ({
  stage: "#ffffff",
  panel: printPalette["--panel"],
  border: printPalette["--border"],
  text: printPalette["--text"],
  textMuted: printPalette["--text-muted"],
  textFaint: printPalette["--text-faint"],
  accent: printPalette["--accent"],
  accentSoft: printPalette["--accent-soft"],
  hover: printPalette["--hover"],
  family,
});

/** The drawing as an SVG file that stands alone, in the light palette as it is for paper. */
export function diagramSvg(s: Snapshot, marks: Record<string, string>, family: string, title: string): string {
  const theme = printTheme(family);
  const out: string[] = [];
  const w = Math.round(s.width);
  const h = Math.round(s.height);
  out.push(`<?xml version="1.0" encoding="UTF-8"?>\n<svg xmlns="http://www.w3.org/2000/svg" width="${w}" height="${h}" viewBox="0 0 ${w} ${h}" font-family="${esc(family)}">`);
  out.push(`<title>${esc(title)}</title><rect width="100%" height="100%" fill="#ffffff"/>`);
  out.push(`<g transform="translate(${num(s.view.x)} ${num(s.view.y)}) scale(${num(s.view.k, 4)})">`);
  for (const l of s.lines) {
    const stroke = strokeOf(l.edge, l.highlighted, theme);
    out.push(`<g${l.alpha < 1 ? ` opacity="${l.alpha}"` : ""}>`);
    const d = l.orthogonal ? orthoPath(l.points, l.gaps, gapRadius) : plainPath(l.points);
    out.push(`<path d="${d}" fill="none" stroke="${stroke.color}" stroke-width="${stroke.width}"${stroke.dash ? ` stroke-dasharray="${stroke.dash.join(" ")}"` : ""}/>`);
    for (const m of marksOf(l.edge, l.points, stroke, theme)) {
      out.push(`<polygon points="${m.points.map((p) => num(p.x) + "," + num(p.y)).join(" ")}" fill="${m.fill}"${m.stroke ? ` stroke="${m.stroke.color}" stroke-width="${num(m.stroke.width)}"` : ""}/>`);
    }
    if (l.edge.kind !== "inherits") {
      const at = labelPlace(l.points);
      out.push(itemSvg({ ...labelItem(l.edge, theme), x: at.x, y: at.y, anchor: at.anchor }, marks));
    }
    out.push("</g>");
  }
  for (const b of s.boxes) {
    out.push(`<g transform="translate(${num(b.x)} ${num(b.y)})"${b.alpha < 1 ? ` opacity="${b.alpha}"` : ""}>`);
    const [body, ...rest] = boxItems(b.box, b.look, theme, marks);
    if (b.selected && body.kind === "path") out.push(itemSvg({ ...body, stroke: theme.accent, width: bodyStroke + 1.3 }, marks));
    else out.push(itemSvg(body, marks));
    for (const i of rest) out.push(itemSvg(i, marks));
    out.push("</g>");
  }
  out.push("</g></svg>");
  return out.join("\n");
}

function itemSvg(i: Item, marks: Record<string, string>): string {
  if (i.kind === "path") {
    return `<path d="${i.d}" fill="${i.fill ?? "none"}"${i.stroke ? ` stroke="${i.stroke}" stroke-width="${i.width ?? 1}"` : ""}${i.dash ? ` stroke-dasharray="${i.dash.join(" ")}"` : ""}/>`;
  }
  // without the halo the labels wear on screen: it needs paint-order, which not every viewer has
  if (i.kind === "text") {
    const spacing = i.font.spacing ? ` letter-spacing="${i.font.spacing}"` : "";
    return `<text x="${num(i.x)}" y="${num(i.y)}" font-size="${i.font.size}" font-weight="${i.font.weight}"${spacing} text-anchor="${i.anchor}" fill="${i.fill}"${i.opacity ? ` opacity="${i.opacity}"` : ""}>${esc(i.text)}</text>`;
  }
  const mark = indexMarks.find((m) => marks[m.key] === i.svg);
  // a mark as shapes, as Office skips an svg or a picture of one; a type's own icon stays a picture, so nothing in it runs
  if (mark) {
    const inner = i.svg.replace(/^<svg[^>]*>/, "").replace(/<\/svg>$/, "");
    return `<g transform="translate(${num(i.x)} ${num(i.y)}) scale(${num(i.size / 24, 4)})" fill="none" stroke="${mark.color}" stroke-width="${markStroke}" stroke-linecap="round" stroke-linejoin="round">${inner}</g>`;
  }
  return `<image href="${esc(svgDataUrl(i.svg))}" x="${num(i.x)}" y="${num(i.y)}" width="${i.size}" height="${i.size}"/>`;
}

/** How thick the index marks are drawn, here and on screen. */
export const markStroke = 2.4;

const num = (v: number, digits = 2) => String(Number(v.toFixed(digits)));
const esc = (s: string) => s.replace(/&/g, "&amp;").replace(/</g, "&lt;").replace(/>/g, "&gt;").replace(/"/g, "&quot;");
