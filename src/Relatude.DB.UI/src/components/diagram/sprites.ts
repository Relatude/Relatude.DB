import type { DiagramGl } from "./gl";
import { setFont, type Item } from "./look";
import { svgDataUrl } from "../../server/icons";

/** Something drawn once on a canvas and then as a texture, in the drawing's own units. */
export interface Drawing {
  /** everything the picture depends on: another key is another picture */
  key: string;
  w: number;
  h: number;
  /** how far it reaches out past w and h */
  pad: number;
  items: () => Item[];
}

export interface Sprite {
  texture: WebGLTexture;
  /** device pixels to a unit it was drawn at */
  scale: number;
  width: number;
  height: number;
}

interface Kept extends Sprite {
  key: string;
  w: number;
  h: number;
  used: number;
  bytes: number;
}

export interface Sprites {
  /** Fetches icons ahead of the first picture that has them. */
  load(svgs: string[]): void;
  /** Begins a frame: `scale` is what the view needs, `settled` whether it is done changing. */
  begin(scale: number, settled: boolean, budgetMs: number): void;
  /** The picture to draw now, made here when the frame has time for it. Null while there is none of that size. */
  get(id: string, drawing: Drawing, family: string): Sprite | null;
  /** Whether a picture was left for a later frame. */
  pending(): boolean;
  /** Ends a frame, letting go of what has not been on screen for the longest. */
  end(): void;
  clear(): void;
}

/** Below this a picture is made no smaller, and its mipmaps do the rest. */
const minScale = 0.3;
const maxBytes = 192 * 1024 * 1024;

/**
 * The boxes and the names of the lines, drawn with the browser's own text at just the size they are
 * shown in, so they are as sharp as text on the page. While the view is zoomed they are stretched, and
 * made again once it rests, a few milliseconds' worth to a frame.
 */
export function createSprites(gl: DiagramGl, onIcon: () => void): Sprites {
  const kept = new Map<string, Kept>();
  const canvas = document.createElement("canvas");
  // kept off the GPU, as every picture is read back from it at once
  const ctx = canvas.getContext("2d", { willReadFrequently: true })!;
  const icons = createIcons(onIcon);
  let frame = 0;
  let scale = 1;
  let settled = true;
  let until = 0;
  let left = false;
  let bytes = 0;

  function drop(id: string, k: Kept) {
    gl.free(k.texture);
    bytes -= k.bytes;
    kept.delete(id);
  }

  return {
    load: (svgs) => svgs.forEach((svg) => icons.get(svg, 1)),
    begin(s, done, budget) {
      frame++;
      scale = s;
      settled = done;
      until = performance.now() + budget;
      left = false;
    },
    get(id, d, family) {
      const k = kept.get(id);
      if (k) k.used = frame;
      const outerW = d.w + 2 * d.pad;
      const outerH = d.h + 2 * d.pad;
      const want = Math.min(Math.max(scale, minScale), gl.maxTexture / Math.max(outerW, outerH));
      const sameSize = k !== undefined && k.w === d.w && k.h === d.h;
      const ratio = k ? want / k.scale : 0;
      const good = sameSize && k.key === d.key && (Math.abs(ratio - 1) < 0.001 || (!settled && ratio < 1.8 && ratio > 0.3));
      if (good) return k;
      if (performance.now() > until) {
        left = true;
        return sameSize ? k : null;
      }
      const width = Math.ceil(outerW * want);
      const height = Math.ceil(outerH * want);
      if (canvas.width < width || canvas.height < height) {
        canvas.width = Math.max(canvas.width, width);
        canvas.height = Math.max(canvas.height, height);
      }
      ctx.setTransform(1, 0, 0, 1, 0, 0);
      ctx.clearRect(0, 0, width, height);
      ctx.setTransform(want, 0, 0, want, d.pad * want, d.pad * want);
      paint(ctx, d.items(), family, want, icons);
      const texture = gl.texture(canvas, width, height);
      if (k) drop(id, k);
      if (!texture) return null;
      const made: Kept = { texture, scale: want, width, height, key: d.key, w: d.w, h: d.h, used: frame, bytes: (width * height * 16) / 3 };
      bytes += made.bytes;
      kept.set(id, made);
      return made;
    },
    pending: () => left,
    end() {
      if (bytes <= maxBytes) return;
      const old = [...kept].filter(([, k]) => k.used !== frame).sort((a, b) => a[1].used - b[1].used);
      for (const [id, k] of old) {
        if (bytes <= maxBytes * 0.75) return;
        drop(id, k);
      }
    },
    clear() {
      for (const [id, k] of [...kept]) drop(id, k);
    },
  };
}

function paint(ctx: CanvasRenderingContext2D, items: Item[], family: string, scale: number, icons: Icons) {
  for (const i of items) {
    if (i.kind === "path") {
      const path = new Path2D(i.d);
      if (i.shadow) {
        ctx.shadowColor = "rgba(0, 0, 0, 0.14)";
        ctx.shadowBlur = 3.5 * scale;
        ctx.shadowOffsetY = scale;
      }
      if (i.fill) {
        ctx.fillStyle = i.fill;
        ctx.fill(path);
      }
      ctx.shadowColor = "transparent";
      if (i.stroke) {
        ctx.strokeStyle = i.stroke;
        ctx.lineWidth = i.width ?? 1;
        ctx.setLineDash(i.dash ?? []);
        ctx.stroke(path);
      }
    } else if (i.kind === "text") {
      setFont(ctx, i.font, family);
      ctx.textAlign = i.anchor === "middle" ? "center" : i.anchor;
      ctx.globalAlpha = i.opacity ?? 1;
      if (i.halo) {
        ctx.strokeStyle = i.halo;
        ctx.lineWidth = 3;
        ctx.lineJoin = "round";
        ctx.setLineDash([]);
        ctx.strokeText(i.text, i.x, i.y);
      }
      ctx.fillStyle = i.fill;
      ctx.fillText(i.text, i.x, i.y);
      ctx.globalAlpha = 1;
    } else {
      const picture = icons.get(i.svg, i.size * scale);
      if (picture) ctx.drawImage(picture, i.x, i.y, i.size, i.size);
    }
  }
}

interface Icons {
  get(svg: string, pixels: number): CanvasImageSource | null;
}

/** The icons as bitmaps of the size they are needed in, as a browser draws an SVG image anew every time. */
function createIcons(onLoad: () => void): Icons {
  const images = new Map<string, HTMLImageElement | null>();
  const bitmaps = new Map<string, HTMLCanvasElement>();
  return {
    get(svg, pixels) {
      const image = images.get(svg);
      if (image === undefined) {
        const img = new Image();
        images.set(svg, null);
        img.onload = () => {
          images.set(svg, img);
          onLoad();
        };
        img.src = svgDataUrl(svg);
        return null;
      }
      if (!image) return null;
      const side = Math.max(1, Math.round(pixels));
      const key = side + "|" + svg;
      let bitmap = bitmaps.get(key);
      if (!bitmap) {
        bitmap = document.createElement("canvas");
        bitmap.width = bitmap.height = side;
        bitmap.getContext("2d")!.drawImage(image, 0, 0, side, side);
        if (bitmaps.size > 400) bitmaps.clear();
        bitmaps.set(key, bitmap);
      }
      return bitmap;
    },
  };
}
