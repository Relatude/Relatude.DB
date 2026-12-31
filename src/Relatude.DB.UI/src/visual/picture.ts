import { createCardField, detailCssPx, transitionSeconds, type CardField, type CardFieldCommon, type FieldSurface, type FieldTheme } from "./cardField";
import { createCardField3D, defaultDepth, DetailLevel, homeHeading, type CardField3D } from "./cardField3d";
import { createCardLabels, type CardLabels, type LabelColors } from "./cardLabels";
import { createCardMedia, type CardMedia } from "./cardMedia";
import { IntMap } from "./intMap";
import { barLayout, gridLayout, laneLayout, type Bar, type Bounds, type DepthGrouping, type Layout, type Row, type Spread } from "./layouts";
import type { RGB } from "./palette";
import type { CardSource } from "./visualSource";
import { marqueeModeOf, marqueeThreshold, rectOf, untilEscape, type MarqueeMode, type Rect } from "../selection";

/** One way the cards are grouped: which group each is in, an index into `groups`. */
export interface PictureGrouping {
  groups: readonly { label: string; count: number }[];
  assignment: Uint16Array;
}

/** What a picture shows. Another object with the same ids is the same cards somewhere else, in other colours. */
export interface PictureContent {
  /** the cards, by the id their names and pictures are asked for */
  ids: Int32Array;
  /** the cards as sorted, as indexes into `ids`; null for the order they came in */
  order: Int32Array | null;
  /** side by side */
  bars: PictureGrouping | null;
  /** front to back in a solid picture, lanes one over another in a flat one */
  rows: PictureGrouping | null;
  /** the bands inside a bar, and what `colours` are of */
  colour: PictureGrouping | null;
  /** rgba bytes per group of `colour`; one colour without it */
  colours: Uint8Array;
  /** the silhouette of every card, or null for plain cards */
  shapes: Uint16Array | null;
  /** how thick every card is, in a solid picture; null for all alike */
  depths: Float32Array | null;
  spread?: Spread;
}

export interface PictureTheme extends FieldTheme {
  /** the page behind the cards */
  panel: RGB;
}

/** A place in the picture, by the groups it belongs to; null where a grouping is not there to say. */
export interface PicturePlace {
  bar: number | null;
  row: number | null;
}

export interface PictureEvents {
  /** The bars and rows shown: one child each in the hosts of their names, in this order. */
  onNames?(bars: Bar[], rows: Row[]): void;
  /** The card under the pointer, -1 for none, and where the pointer is on the canvas. */
  onHover?(card: number, x: number, y: number): void;
  onClick?(card: number, e: PointerEvent): void;
  /** The rectangle being drawn round cards, null once it is let go of. */
  onRectangle?(rect: Rect | null, count: number, mode: MarqueeMode): void;
  /** It was let go of: the ids of the cards in it. */
  onSelect?(ids: number[], mode: MarqueeMode): void;
  /** The cards marked as selected, as indexes. */
  onMarked?(cards: number[]): void;
  /** Selected cards taken hold of and carried (setCarries): over which place, and where. */
  onCarry?(phase: "move" | "drop" | "cancel", place: PicturePlace | null, x: number, y: number): void;
  /** Why the solids are drawn more simply than they can be, or null when they are not. */
  onReduced?(why: "size" | "frames" | null): void;
  /** The frames are long with all the detail given up already: this machine cannot draw the solids smoothly. Told once. */
  onHopeless?(): void;
  onFullscreenKey?(): void;
  /** The browser has no WebGL 2. */
  onFailed?(): void;
}

export interface PictureOptions extends PictureEvents {
  /** Where the canvases go: an element with a size of its own, everything else laid over it. */
  stage: HTMLElement;
  barNames: HTMLElement;
  rowNames: HTMLElement;
  source: CardSource;
  theme: PictureTheme;
  solid: boolean;
  pictures?: boolean;
  /** how wide a block is, in css px, before it shows its picture (see setPictureWidth) */
  pictureWidth?: number;
  spin?: boolean;
  /** Shift and a drag draws a rectangle, where it slides a solid picture otherwise. */
  shiftSelects?: boolean;
}

/** Where a name is written in a solid picture: the far end of its line on the floor. */
interface Anchor {
  x: number;
  y: number;
  z: number;
}

/** One renderer on a canvas of its own, as a canvas hands out one drawing context for its life. */
interface Engine {
  canvas: HTMLCanvasElement;
  text: HTMLCanvasElement | null;
  field: CardFieldCommon & FieldSurface;
  flat: CardField | null;
  solid: CardField3D | null;
  media: CardMedia;
  labels: CardLabels | null;
  destroy(): void;
}

interface Shown {
  content: PictureContent;
  layout: Layout;
  depths: Float32Array | null;
}

/** What the pointer is doing between down and up; the camera's channels are the solid picture's. */
interface Drag {
  x: number;
  y: number;
  ax: number;
  ay: number;
  t: number;
  moved: boolean;
  vx: number;
  vy: number;
  kind: "flat" | "orbit" | "pan" | "look" | "marquee" | "carry";
  mode: MarqueeMode;
  stopEscape?: () => void;
}

const flatPadding = 28;
/** smaller, as the box a solid picture is fitted by takes more of the view than the cards in it do */
const solidPadding = 10;
export const refitSeconds = 0.7;
const labelMinWidth = 64;
const keySlidePxPerSecond = 560;
const keyTurnPxPerSecond = 210;
const keyZoomPerSecond = 3.2;
const keyTickMs = 16;
const cameraKeys = new Set(["ArrowLeft", "ArrowRight", "ArrowUp", "ArrowDown", "Shift", "+", "=", "-", "_", "Add", "Subtract"]);
const namePad = 3;
const nameStandoff = 13;
/** how far past the picture a line on the floor runs to reach its name, as a share of the picture */
const leadShare = 0.07;
/** how many cards may be seen flying out at once; past this a filter simply replaces them */
const maxLeaving = 150_000;
/** and past this a very large set starts as plain boxes, which the frames may show there is room to improve on */
const veryHeavyCards = 600_000;
const hopelessFrameMs = 130;
/** past this, flat and solid change places without the cards travelling between them */
const maxTurning = 250_000;
/** thin enough that a solid seen straight on looks as the flat card does */
const paperDepth = 0.02;

/**
 * A result drawn with a card a node, flat or as solids: which cards stand where, how they get there, the camera, the
 * names of bars and rows, the pointer and the keys. It knows nothing of where the result came from or of the controls
 * round it: the admin UI's visual pivot and the CMS's chart are two views of this one picture.
 *
 * The two kinds are two renderers (cardField.ts, cardField3d.ts), each with its canvas; one exists at a time, but for
 * the moment one turns into the other. A picture is changed by showing other content: the same cards travel, those
 * that are new come in, and those that are gone fall out.
 */
export class CardPicture {
  readonly #o: PictureOptions;
  #engine: Engine | null = null;
  #content: PictureContent | null = null;
  #shown: Shown | null = null;
  #theme: PictureTheme;
  #solid: boolean;
  #pictures: boolean;
  #pictureWidth: number;
  #spin: boolean;
  #source: CardSource;
  #selected: readonly number[] | "all" = [];
  #marked: number[] = [];
  #marquee = false;
  #carries = false;
  #labelColors: LabelColors | null = null;
  #indexOf: { ids: Int32Array; map: IntMap } | null = null;
  #anchors: { bars: Anchor[]; rows: Anchor[]; middle: Anchor } = { bars: [], rows: [], middle: { x: 0, y: 0, z: 0 } };
  /** which side of a solid picture the names are on, along each axis: the one the camera is on */
  #facing = { x: 1, z: 1 };
  #thickest = defaultDepth;
  #drag: Drag | null = null;
  /** someone has moved or come closer to the picture since it was fitted: it is theirs, and is not fitted again as the page changes shape */
  #moved = false;
  #keys = new Set<string>();
  #keyClock = 0;
  #keyGesture: "pan" | "orbit" | null = null;
  #keyTimer = 0;
  #lastHover = 0;
  #nextPreview = 0;
  /** standing up out of the depth: the flat picture takes over when it has */
  #turning = 0;
  #watch = 0;
  #askedWayBack = false;
  readonly #resizes: ResizeObserver;
  #refit = 0;

  constructor(options: PictureOptions) {
    this.#o = options;
    this.#theme = options.theme;
    this.#solid = options.solid;
    this.#pictures = options.pictures ?? true;
    this.#pictureWidth = options.pictureWidth ?? detailCssPx;
    this.#spin = options.spin ?? false;
    this.#source = options.source;
    this.#engine = this.#build(this.#solid);
    let was = this.#engine?.field.size() ?? { width: 0, height: 0 };
    this.#resizes = new ResizeObserver(() => {
      const e = this.#engine;
      if (!e) return;
      e.field.resize();
      const now = e.field.size();
      // the size of a solid picture follows the height of its canvas, camera or no camera: it is put back
      if (e.solid && was.height > 1 && Math.abs(now.height - was.height) >= 1) e.solid.keepScale(now.height / was.height);
      was = now;
      window.clearTimeout(this.#refit);
      this.#refit = window.setTimeout(() => {
        if (!this.#moved && this.#turning === 0) this.fit(refitSeconds);
      }, 180);
    });
    this.#resizes.observe(options.stage);
  }

  // ---- what it is told ----

  get solid(): boolean {
    return this.#solid;
  }

  setTheme(theme: PictureTheme) {
    this.#theme = theme;
    this.#engine?.field.setTheme(theme);
    if (this.#labelColors) this.#labelColors = { ...this.#labelColors, panel: theme.panel };
  }

  setSource(source: CardSource) {
    this.#source = source;
    this.#engine?.media.setSource(source);
  }

  /** A node was given another picture: what is held of the old one is let go of. */
  forgetNode(id: number) {
    this.#engine?.media.forgetNode(id);
  }

  setPictures(on: boolean) {
    this.#pictures = on;
    this.#engine?.field.setPictures(on);
    this.#engine?.media.setPictures(on);
  }

  /** How wide a block is on the screen, in css px, before it shows its picture; says nothing of a set small enough to always show them. */
  setPictureWidth(cssPx: number) {
    this.#pictureWidth = cssPx;
    this.#engine?.field.setPictureWidth(cssPx);
    this.#engine?.media.setPictureWidth(cssPx);
  }

  setSpin(on: boolean) {
    this.#spin = on;
    if (this.#turning === 0) this.#engine?.solid?.setSpin(on);
  }

  /** The left button draws a rectangle round cards; the others move the picture. */
  setMarquee(on: boolean) {
    this.#marquee = on;
    if (!on) this.#cancel();
  }

  /** The selected cards can be taken hold of and carried somewhere. */
  setCarries(on: boolean) {
    this.#carries = on;
  }

  /** The keys held have changed what a rectangle standing still would do. */
  setMarqueeMode(mode: MarqueeMode) {
    const d = this.#drag;
    if (d?.kind !== "marquee" || !d.moved) return;
    d.mode = mode;
    this.#nextPreview = 0;
    this.#preview(d);
  }

  /** The cards marked as selected, by id; "all" for every one, without asking which. */
  setSelected(ids: readonly number[] | "all") {
    this.#selected = ids;
    this.#applyMarks();
  }

  /**
   * Flat or solid. With `seconds`, and cards few enough to follow, one becomes the other: the lanes lie down into the
   * depth as the camera comes round, or the rows stand up into lanes as it goes back in front of them.
   */
  setSolid(solid: boolean, seconds = 0) {
    if (solid === this.#solid) return;
    this.#solid = solid;
    const old = this.#engine;
    const shown = this.#shown;
    const travels = seconds > 0 && !!old && !!shown && this.#turning === 0 && shown.content.ids.length <= maxTurning && shown.content.ids.length > 0;
    if (!travels) {
      this.#replace();
      return;
    }
    if (solid) {
      const e = this.#build(true);
      if (!e?.solid) return;
      // the very picture there is, on paper, seen from straight in front
      this.#engine = e;
      this.#place(e, shown.content, shown.layout, new Float32Array(shown.content.ids.length).fill(paperDepth));
      e.solid.fitFrom(this.#room(shown.layout, false), flatPadding, 0, 0, 0);
      this.#shown = { content: shown.content, layout: shown.layout, depths: null };
      this.#afterDrawn(e, () => old.destroy());
      requestAnimationFrame(() => {
        if (this.#engine !== e) return;
        e.solid!.setHeading(0, 0);
        this.#show(shown.content, { seconds, heading: homeHeading });
      });
    } else {
      const s = old.solid!;
      const n = shown.content.ids.length;
      const layout = this.#layout(shown.content, false);
      s.setSpin(false);
      s.setFloorLines(new Float32Array(0));
      this.#o.onNames?.([], []);
      s.setRows(new Float32Array(n));
      s.setDepths(new Float32Array(n).fill(paperDepth), seconds);
      s.moveTo(layout.positions);
      s.fitFrom(this.#room(layout, false), flatPadding, seconds, 0, 0);
      this.#turning = window.setTimeout(() => this.#replace(true), seconds * 1000 + 60);
    }
  }

  /** Shows something else, or the same again; `keepCamera` for a result read again after a change, which moves the data and not the view. */
  show(content: PictureContent, keepCamera = false) {
    if (this.#turning !== 0) {
      // on its way to being flat: it gets there now, as what it was to look like is no longer it
      this.#content = content;
      this.#replace();
      return;
    }
    this.#content = content;
    this.#show(content, { keepCamera });
  }

  fit(seconds = refitSeconds) {
    const e = this.#engine;
    if (!e || !this.#shown) return;
    e.field.fit(this.#room(this.#shown.layout, !!e.solid), e.solid ? solidPadding : flatPadding, seconds);
    this.#moved = false;
  }

  /** All of it, from the angle it opened at. */
  home(seconds = refitSeconds) {
    const s = this.#engine?.solid;
    if (s && this.#shown) {
      s.home(this.#room(this.#shown.layout, true), solidPadding, seconds);
      this.#moved = false;
    } else this.fit(seconds);
  }

  /** Where a solid picture is seen from, and how to have it seen from there. */
  get heading(): { yaw: number; pitch: number } | null {
    return this.#engine?.solid?.pose() ?? null;
  }
  look(heading: { yaw: number; pitch: number }, seconds = 0) {
    const s = this.#engine?.solid;
    if (s && this.#shown) s.fitFrom(this.#room(this.#shown.layout, true), solidPadding, seconds, heading.yaw, heading.pitch);
  }

  /** Closer (above 0) or further away, about the middle of the view. */
  zoom(steps: number) {
    const e = this.#engine;
    if (!e) return;
    const { width, height } = e.field.size();
    this.#zoomAt(e, steps, width / 2, height / 2);
  }

  pulseGroup(group: number) {
    this.#engine?.field.pulseGroup(group);
  }
  pulseShape(slot: number) {
    this.#engine?.field.pulseShape(slot);
  }
  nameOf(card: number): string | null {
    return this.#engine?.media.nameOf(card) || null;
  }

  destroy() {
    window.clearTimeout(this.#turning);
    window.clearTimeout(this.#refit);
    window.clearInterval(this.#watch);
    window.clearInterval(this.#keyTimer);
    this.#drag?.stopEscape?.();
    this.#resizes.disconnect();
    this.#engine?.destroy();
    this.#engine = null;
  }

  // ---- the renderers ----

  #build(solid: boolean): Engine | null {
    const stage = this.#o.stage;
    const canvas = document.createElement("canvas");
    canvas.tabIndex = 0;
    let field: (CardFieldCommon & FieldSurface) | null = null;
    // under the names, which are laid over it
    stage.insertBefore(canvas, stage.firstChild);
    try {
      field = solid ? createCardField3D(canvas) : createCardField(canvas);
    } catch (e) {
      console.error("The picture could not set up its drawing:", e);
    }
    if (!field) {
      canvas.remove();
      this.#o.onFailed?.();
      return null;
    }
    const f = field;
    let text: HTMLCanvasElement | null = null;
    // the names on the cards are the flat picture's: a face turned away has no upright strip to write them in
    if (!solid) {
      text = document.createElement("canvas");
      text.className = "visual-text";
      stage.insertBefore(text, canvas.nextSibling);
    }
    f.setTheme(this.#theme);
    f.resize();
    // a solid stops at the largest picture: there is no part of one "in view" to cut a sharper tile out of
    const media = createCardMedia(f, this.#source, { tiles: !solid });
    const labels = text ? createCardLabels(text) : null;
    f.setPictures(this.#pictures);
    media.setPictures(this.#pictures);
    f.setPictureWidth(this.#pictureWidth);
    media.setPictureWidth(this.#pictureWidth);
    const e: Engine = {
      canvas,
      text,
      field: f,
      flat: solid ? null : (f as CardField),
      solid: solid ? (f as CardField3D) : null,
      media,
      labels,
      destroy: () => {
        for (const [type, listener, options] of listeners) canvas.removeEventListener(type, listener, options);
        media.destroy();
        f.destroy();
        canvas.remove();
        text?.remove();
      },
    };
    e.solid?.setSpin(this.#spin);
    f.onFrame(() => {
      if (this.#engine === e) this.#placeNames(e);
      media.frame(performance.now());
      if (this.#pictures) labels?.draw(f, media, this.#labelColors);
      else labels?.clear();
    });
    const listeners: [string, EventListener, AddEventListenerOptions?][] = [
      ["pointerdown", (ev) => this.#down(e, ev as PointerEvent)],
      ["pointermove", (ev) => this.#move(e, ev as PointerEvent)],
      ["pointerup", (ev) => this.#up(e, ev as PointerEvent)],
      ["pointercancel", (ev) => this.#up(e, ev as PointerEvent)],
      ["pointerleave", () => this.#hover(e, -1, 0, 0)],
      ["dblclick", () => this.fit()],
      ["contextmenu", (ev) => (e.solid || this.#marquee) && ev.preventDefault()],
      ["keydown", (ev) => this.#keyDown(ev as KeyboardEvent)],
      ["keyup", (ev) => this.#keyUp(ev as KeyboardEvent)],
      ["blur", () => this.#letGoOfKeys()],
      // not passive, or the page would scroll under the picture
      ["wheel", (ev) => this.#wheel(e, ev as WheelEvent), { passive: false }],
    ];
    for (const [type, listener, options] of listeners) canvas.addEventListener(type, listener, options);

    window.clearInterval(this.#watch);
    this.#watch = 0;
    this.#askedWayBack = false;
    this.#o.onReduced?.(null);
    if (solid) {
      // asked for now and then rather than watched: it changes a few times in the life of a picture
      let reduced: "size" | "frames" | null = null;
      this.#watch = window.setInterval(() => {
        const d = e.solid!.detail();
        const now = d.level >= DetailLevel.Solid ? null : d.level < d.ceiling ? "frames" : "size";
        if (now !== reduced) this.#o.onReduced?.((reduced = now));
        if (d.level === DetailLevel.Flat && d.frameMs > hopelessFrameMs && !this.#askedWayBack) {
          this.#askedWayBack = true;
          this.#o.onHopeless?.();
        }
      }, 1000);
    }
    return e;
  }

  /** The other renderer; `landed` when the cards have come to where it has them, so nothing is to be seen of the change. */
  #replace(landed = false) {
    window.clearTimeout(this.#turning);
    this.#turning = 0;
    const old = this.#engine;
    const e = this.#build(this.#solid);
    this.#engine = e;
    this.#shown = null;
    if (e && this.#content) this.#show(this.#content, { landed });
    if (old) {
      if (e) this.#afterDrawn(e, () => old.destroy());
      else old.destroy();
    }
  }

  /** The old canvas stays over the new one until that has drawn, so the ground is never seen between them. */
  #afterDrawn(e: Engine, then: () => void) {
    let done = false;
    const finish = () => {
      if (done) return;
      done = true;
      then();
    };
    e.field.invalidate();
    requestAnimationFrame(() => requestAnimationFrame(finish));
    window.setTimeout(finish, 250); // a page out of sight is given no frames
  }

  // ---- what stands where ----

  #aspect(): number {
    const { clientWidth: w, clientHeight: h } = this.#o.stage;
    return h > 0 && w > 0 ? w / h : 1.6;
  }

  #layout(c: PictureContent, solid: boolean): Layout {
    const n = c.ids.length;
    const grouping: DepthGrouping | null = c.rows ? { groupOf: c.rows.assignment, groupCount: c.rows.groups.length, clearance: solid ? this.#thickest : 0 } : null;
    const within = c.colour?.assignment ?? null;
    const spread = solid ? c.spread : undefined;
    if (!solid && c.bars && grouping) return laneLayout(n, c.bars.assignment, c.bars.groups.length, grouping, within, this.#aspect(), c.order);
    if (c.bars) return barLayout(n, c.bars.assignment, c.bars.groups.length, within, this.#aspect(), c.order, solid ? grouping : null, spread);
    return gridLayout(n, this.#aspect(), c.order, solid ? grouping : null, spread);
  }

  /** Cards put where they belong with nothing travelling. */
  #place(e: Engine, content: PictureContent, layout: Layout, depths: Float32Array | null) {
    e.field.setCards(content.ids.length, null, layout.positions, null);
    e.solid?.setRows(layout.rows, null);
    e.solid?.setDepths(depths, 0);
    e.media.setCards(content.ids);
    e.media.setLayout(layout);
    e.field.setGroups(content.colour?.assignment ?? new Uint16Array(content.ids.length), content.colours);
    e.field.setShapes(content.shapes);
  }

  /**
   * The picture follows the data. Other ids are a new set of cards, and those that carried over leave from where they
   * are; the same ids elsewhere are a move; the same cards in the same places are other colours and nothing else, so
   * a change of colour never moves the camera.
   */
  #show(content: PictureContent, how: { keepCamera?: boolean; landed?: boolean; seconds?: number; heading?: { yaw: number; pitch: number } }) {
    const e = this.#engine;
    if (!e) return;
    const f = e.field;
    const depths = e.solid ? content.depths : null;
    this.#thickest = depths === null ? defaultDepth : depths.reduce((a, b) => (b > a ? b : a), 0);
    e.solid?.setDetailCeiling(content.ids.length > veryHeavyCards ? DetailLevel.Boxes : DetailLevel.Solid);
    const layout = this.#layout(content, !!e.solid);
    const prev = this.#shown;
    this.#shown = { content, layout, depths };
    const refit = (seconds: number) => {
      if (how.keepCamera) return;
      const room = this.#room(layout, !!e.solid);
      const padding = e.solid ? solidPadding : flatPadding;
      if (e.solid && how.heading) e.solid.fitFrom(room, padding, seconds, how.heading.yaw, how.heading.pitch);
      else f.fit(room, padding, seconds);
      this.#moved = false;
    };
    const seconds = how.seconds ?? transitionSeconds;
    let leaving: Leaving | null = null;
    if (how.landed) {
      this.#place(e, content, layout, depths);
      refit(0);
    } else if (prev === null || !sameValues(prev.content.ids, content.ids)) {
      const flight = planFlight(e.solid, prev, content, layout, depths, prev !== null && prev.content.ids.length > 0 ? f.positions() : null);
      leaving = flight.leaving;
      f.setCards(flight.count, flight.from, flight.to, flight.state);
      // told before the fit, which has to know how far back the picture reaches
      e.solid?.setRows(flight.rows, flight.rowsFrom);
      e.solid?.setDepths(flight.depths, 0);
      e.media.setCards(content.ids);
      refit(prev !== null ? seconds : 0);
    } else if (!sameValues(prev.layout.positions, layout.positions) || !sameValues(prev.layout.rows, layout.rows) || how.heading) {
      // the rows first, while the old timeline is still there for them to leave from
      e.solid?.setRows(layout.rows);
      e.solid?.setDepths(depths, seconds);
      f.moveTo(layout.positions);
      refit(seconds);
    } else if (!sameValues(prev.depths, depths)) {
      e.solid?.setDepths(depths, seconds);
      refit(seconds);
    }
    e.media.setLayout(layout);
    const groups = content.colour?.assignment ?? new Uint16Array(content.ids.length);
    if (leaving === null) {
      f.setGroups(groups, content.colours);
      f.setShapes(content.shapes);
    } else {
      f.setGroups(join(groups, leaving.groups), join(content.colours, leaving.colours));
      f.setShapes(content.shapes !== null || leaving.shaped ? join(content.shapes ?? new Uint16Array(content.ids.length), leaving.shapes) : null);
    }
    this.#labelColors = { assignment: content.colour?.assignment ?? null, palette: content.colours, shaped: content.shapes !== null, shapes: content.shapes, panel: this.#theme.panel };
    this.#o.onNames?.(layout.bars ?? [], layout.rowSlots ?? []);
    if (e.solid) {
      this.#keepNamesFacing(e.solid);
      this.#applyFloor(e.solid);
    }
    this.#applyMarks();
    this.#o.onHover?.(-1, 0, 0);
  }

  /** The bounds a picture is fitted by: with room for its names. */
  #room(layout: Layout, solid: boolean): Bounds {
    const b = layout.bounds;
    const room = { ...b };
    if (solid) {
      const span = Math.max(1, b.x1 - b.x0);
      if (layout.bars) {
        if (this.#facing.z > 0) room.z1 = (b.z1 ?? 0) + span * (leadShare + 0.05);
        else room.z0 = (b.z0 ?? 0) - span * (leadShare + 0.05);
      }
      if (layout.rowSlots) {
        if (this.#facing.x > 0) room.x1 = b.x1 + span * (leadShare + 0.06);
        else room.x0 = b.x0 - span * (leadShare + 0.06);
      }
      return room;
    }
    if (layout.bars) room.y1 = b.y1 + (b.y1 - b.y0) * (layout.rowSlots ? 0.12 : 0.16);
    if (layout.rowSlots) room.x0 = b.x0 - (b.x1 - b.x0) * 0.13;
    return room;
  }

  // ---- the marks ----

  #indexes(ids: Int32Array): IntMap {
    if (this.#indexOf?.ids !== ids) {
      const map = new IntMap(Math.max(1, ids.length));
      for (let i = 0; i < ids.length; i++) map.set(ids[i], i);
      this.#indexOf = { ids, map };
    }
    return this.#indexOf.map;
  }

  #applyMarks() {
    const f = this.#engine?.field;
    const ids = this.#content?.ids;
    let wanted: number[] = [];
    if (f && ids) {
      if (this.#selected === "all") {
        const every = new Int32Array(ids.length);
        for (let i = 0; i < every.length; i++) every[i] = i;
        f.setSelection(every);
        this.#marked = [];
        this.#o.onMarked?.(Array.from(every));
        return;
      }
      if (this.#selected.length > 0) {
        const map = this.#indexes(ids);
        for (const id of new Set(this.#selected)) {
          const i = map.get(id);
          if (i >= 0) wanted.push(i);
        }
        wanted = wanted.sort((a, b) => a - b);
      }
      f.setSelection(wanted);
    }
    this.#marked = wanted;
    this.#o.onMarked?.(wanted);
  }

  #cardsIn(rect: Rect): Int32Array {
    const e = this.#engine;
    const n = this.#content?.ids.length ?? 0;
    if (!e) return new Int32Array(0);
    const all = e.field.pickRect(rect.x0, rect.y0, rect.x1, rect.y1);
    let kept = 0;
    // those on their way out are no longer the result's
    for (let k = 0; k < all.length; k++) if (all[k] < n) all[kept++] = all[k];
    return all.subarray(0, kept);
  }

  /** The marks as letting go now would leave them, asked for no more often than the answer takes. */
  #preview(d: Drag) {
    const rect = rectOf(d.ax, d.ay, d.x, d.y);
    const started = performance.now();
    if (started < this.#nextPreview) {
      this.#o.onRectangle?.(rect, -1, d.mode);
      return;
    }
    const inside = this.#cardsIn(rect);
    this.#nextPreview = performance.now() + Math.max(40, (performance.now() - started) * 3);
    this.#o.onRectangle?.(rect, inside.length, d.mode);
    let marks: ArrayLike<number> = inside;
    if (d.mode === "subtract") {
      const caught = new Set<number>(inside);
      marks = this.#marked.filter((i) => !caught.has(i));
    } else if (d.mode === "add") {
      const had = new Set(this.#marked);
      const out = this.#marked.slice();
      for (const i of inside) if (!had.has(i)) out.push(i);
      marks = out;
    }
    this.#engine?.field.setSelection(marks);
  }

  #cancel() {
    const d = this.#drag;
    if (d?.kind !== "marquee" && d?.kind !== "carry") return;
    this.#drag = null;
    d.stopEscape?.();
    if (d.kind === "carry") {
      if (d.moved) this.#o.onCarry?.("cancel", null, d.x, d.y);
      return;
    }
    this.#o.onRectangle?.(null, 0, d.mode);
    this.#applyMarks();
  }

  // ---- the names of the bars and rows ----

  /** One line under every bar and every row, out past the picture on the side the camera is on, with a name at the end of each. */
  #applyFloor(s: CardField3D) {
    const layout = this.#shown!.layout;
    const b = layout.bounds;
    const back = b.z0 ?? 0;
    const front = (b.z1 ?? 0) + this.#thickest;
    const lead = Math.max(0.8, Math.max(b.x1 - b.x0, front - back) * leadShare);
    const side = this.#facing;
    const zEnd = side.z > 0 ? front + lead : back - lead;
    const zStart = side.z > 0 ? back : front;
    const xEnd = side.x > 0 ? b.x1 + lead : b.x0 - lead;
    const xStart = side.x > 0 ? b.x0 - lead * 0.35 : b.x1 + lead * 0.35;
    const points: number[] = [];
    // the shader takes world coordinates, where the depth of the layout is up
    const line = (x0: number, z0: number, x1: number, z1: number) => points.push(x0, -b.y1, z0, x1, -b.y1, z1);
    const bars = (layout.bars ?? []).map((bar) => {
      const middle = (bar.x0 + bar.x1) / 2;
      line(middle, zStart, middle, zEnd);
      return { x: middle, y: b.y1, z: zEnd };
    });
    const rows = (layout.rowSlots ?? []).map((row) => {
      const middle = row.z - (layout.rowDepth - 1) / 2;
      line(xStart, middle, xEnd, middle);
      return { x: xEnd, y: b.y1, z: middle };
    });
    this.#anchors = { bars, rows, middle: { x: (b.x0 + b.x1) / 2, y: b.y1, z: (back + front) / 2 } };
    s.setFloorLines(new Float32Array(points));
  }

  /** The names stand off the near side however the picture is turned, with a margin so a camera on the line does not flip them back and forth. */
  #keepNamesFacing(s: CardField3D) {
    if (!this.#shown || this.#turning !== 0) return;
    const b = this.#shown.layout.bounds;
    const eye = s.eye();
    const midX = (b.x0 + b.x1) / 2;
    const midZ = ((b.z0 ?? 0) + (b.z1 ?? 0) + this.#thickest) / 2;
    const marginX = Math.max(0.5, (b.x1 - b.x0) * 0.06);
    const marginZ = Math.max(0.5, ((b.z1 ?? 0) - (b.z0 ?? 0) + this.#thickest) * 0.06);
    const x = eye[0] > midX + marginX ? 1 : eye[0] < midX - marginX ? -1 : this.#facing.x;
    const z = eye[2] > midZ + marginZ ? 1 : eye[2] < midZ - marginZ ? -1 : this.#facing.z;
    if (x === this.#facing.x && z === this.#facing.z) return;
    this.#facing = { x, z };
    this.#applyFloor(s);
  }

  #placeNames(e: Engine) {
    const layout = this.#shown?.layout;
    if (!layout) return;
    if (e.solid) {
      this.#keepNamesFacing(e.solid);
      this.#placeAtAnchors(e, this.#o.barNames, this.#anchors.bars);
      this.#placeAtAnchors(e, this.#o.rowNames, this.#anchors.rows);
      return;
    }
    if (layout.bars) this.#placeBarNames(e.flat!, layout.bars);
    if (layout.rowSlots) this.#placeLaneNames(e.flat!, layout);
  }

  // The ends of the lines are not evenly spaced on the screen, so a name is left out when it would land on one
  // already written rather than every n-th of them being kept.
  #placeAtAnchors(e: Engine, host: HTMLElement, list: Anchor[]) {
    const f = e.field;
    const [mx, my] = f.worldToCss(this.#anchors.middle.x, this.#anchors.middle.y, this.#anchors.middle.z);
    const room = f.size();
    const taken: Rect[] = [];
    for (let i = 0; i < host.children.length && i < list.length; i++) {
      const el = host.children[i] as HTMLElement;
      if (el.style.width) el.style.width = el.style.alignItems = "";
      const [x, y] = f.worldToCss(list[i].x, list[i].y, list[i].z);
      const w = el.offsetWidth;
      const h = el.offsetHeight;
      if (!isFinite(x) || !isFinite(y) || x < -w || y < -h || x > room.width + w || y > room.height + h) {
        el.style.visibility = "hidden";
        continue;
      }
      // a step further out from the middle of the picture, along the line the name stands on
      const reach = Math.hypot(x - mx, y - my);
      const px = x + (reach < 1 ? 0 : ((x - mx) / reach) * nameStandoff);
      const py = y + (reach < 1 ? nameStandoff : ((y - my) / reach) * nameStandoff);
      const box = { x0: px - w / 2 - namePad, y0: py - h / 2 - namePad, x1: px + w / 2 + namePad, y1: py + h / 2 + namePad };
      if (taken.some((t) => box.x0 < t.x1 && box.x1 > t.x0 && box.y0 < t.y1 && box.y1 > t.y0)) {
        el.style.visibility = "hidden";
        continue;
      }
      taken.push(box);
      el.style.visibility = "visible";
      el.style.transform = `translate(${px.toFixed(1)}px, ${py.toFixed(1)}px) translate(-50%, -50%)`;
    }
  }

  #placeBarNames(f: CardField, bars: Bar[]) {
    const host = this.#o.barNames;
    const pitch = bars.length > 1 ? bars[1].x0 - bars[0].x0 : bars.length === 1 ? bars[0].x1 - bars[0].x0 + 1 : 1;
    const zoom = f.camera().zoom;
    const step = Math.max(1, Math.ceil(labelMinWidth / Math.max(1, pitch * zoom)));
    for (let i = 0; i < host.children.length && i < bars.length; i++) {
      const el = host.children[i] as HTMLElement;
      if (i % step !== 0) {
        el.style.visibility = "hidden";
        continue;
      }
      const [x0, y] = f.worldToCss(bars[i].x0, 0, 0);
      el.style.visibility = "visible";
      // one of several bars named: it begins under its own, not in the middle of those it speaks for
      el.style.alignItems = step > 1 ? "flex-start" : "";
      el.style.transform = `translate(${x0.toFixed(1)}px, ${(y + 5).toFixed(1)}px)`;
      el.style.width = Math.max(pitch * zoom * step - 6, (bars[i].x1 - bars[i].x0) * zoom).toFixed(1) + "px";
    }
  }

  #placeLaneNames(f: CardField, layout: Layout) {
    const host = this.#o.rowNames;
    let last = Infinity;
    for (let i = 0; i < host.children.length && i < layout.rowSlots!.length; i++) {
      const el = host.children[i] as HTMLElement;
      const [x, y] = f.worldToCss(layout.bounds.x0, layout.rowSlots![i].y ?? 0, 0);
      // upward from the first: one that would lie on the one under it is left out
      const fits = last - y > el.offsetHeight * 0.9;
      el.style.visibility = fits ? "visible" : "hidden";
      if (!fits) continue;
      last = y;
      el.style.transform = `translate(${(x - 10).toFixed(1)}px, ${y.toFixed(1)}px) translate(-100%, -100%)`;
    }
  }

  // ---- places, for what is carried ----

  /** The bar and row at a point of the canvas: of the card there, else of the name, else the closest there is. */
  placeAt(x: number, y: number): PicturePlace | null {
    const e = this.#engine;
    const shown = this.#shown;
    if (!e || !shown?.layout.bars) return null;
    const { bars, rows } = shown.content;
    const box = e.canvas.getBoundingClientRect();
    const over = (host: HTMLElement) =>
      Array.from(host.children).findIndex((el) => {
        const r = el.getBoundingClientRect();
        return (el as HTMLElement).style.visibility !== "hidden" && x + box.left >= r.left - 4 && x + box.left <= r.right + 4 && y + box.top >= r.top - 4 && y + box.top <= r.bottom + 4;
      });
    const named = over(this.#o.barNames);
    if (named >= 0 && named < shown.layout.bars.length) return { bar: shown.layout.bars[named].group, row: null };
    const lane = over(this.#o.rowNames);
    if (lane >= 0 && lane < (shown.layout.rowSlots?.length ?? 0)) return { bar: null, row: shown.layout.rowSlots![lane].group };
    const card = e.field.pick(x, y);
    if (card >= 0 && card < shown.content.ids.length) return { bar: bars!.assignment[card], row: rows?.assignment[card] ?? null };
    const f = e.field;
    if (e.flat) {
      const slots = shown.layout.rowSlots;
      const gap = shown.layout.bars.length > 1 ? (shown.layout.bars[1].x0 - shown.layout.bars[0].x1) / 2 : 1;
      const bar = shown.layout.bars.find((b) => x >= f.worldToCss(b.x0 - gap, 0, 0)[0] && x <= f.worldToCss(b.x1 + gap, 0, 0)[0]);
      const row = slots?.find((s, i) => y <= f.worldToCss(0, s.y ?? 0, 0)[1] && (i === slots.length - 1 || y > f.worldToCss(0, slots[i + 1].y ?? 0, 0)[1]));
      return bar ? { bar: bar.group, row: row?.group ?? null } : null;
    }
    // on the floor between the blocks: the footprint closest to the pointer
    let best: PicturePlace | null = null;
    let near = 90;
    for (const b of shown.layout.bars) {
      for (const s of shown.layout.rowSlots ?? [{ group: -1, z: 0 } as Row]) {
        const [px, py] = f.worldToCss((b.x0 + b.x1) / 2, shown.layout.bounds.y1, s.z - (shown.layout.rowDepth - 1) / 2);
        const d = Math.hypot(px - x, py - y);
        if (d < near) {
          near = d;
          best = { bar: b.group, row: s.group < 0 ? null : s.group };
        }
      }
    }
    return best;
  }

  // ---- the pointer ----

  #point(e: Engine, ev: { clientX: number; clientY: number }): [number, number] {
    const r = e.canvas.getBoundingClientRect();
    return [ev.clientX - r.left, ev.clientY - r.top];
  }

  #zoomAt(e: Engine, steps: number, x: number, y: number) {
    this.#moved = true;
    if (e.solid) e.solid.zoomAt(steps * 1.2, x, y);
    else e.flat!.zoomBy(Math.exp(steps * 0.35), x, y);
  }

  #wheel(e: Engine, ev: WheelEvent) {
    ev.preventDefault();
    const [x, y] = this.#point(e, ev);
    const step = ev.deltaMode === 1 ? ev.deltaY * 16 : ev.deltaMode === 2 ? ev.deltaY * 400 : ev.deltaY;
    this.#moved = true;
    if (e.solid) e.solid.zoomAt(Math.max(-1, Math.min(1, step / 100)) * -1.2, x, y);
    else e.flat!.zoomBy(Math.exp(-step * 0.0016), x, y);
  }

  // Flat, a drag slides the picture. Solid, the left button turns it about the point under it, the right button
  // slides it and the middle one turns the camera where it stands.
  #down(e: Engine, ev: PointerEvent) {
    const [x, y] = this.#point(e, ev);
    let kind: Drag["kind"] = "flat";
    let stopEscape: (() => void) | undefined;
    const rectangle = ev.button === 0 && (this.#marquee || (!!this.#o.shiftSelects && ev.shiftKey));
    if (rectangle) {
      kind = "marquee";
    } else if (ev.button === 0 && this.#carries && this.#marked.length > 0 && !ev.ctrlKey && !ev.metaKey && this.#isMarked(e.field.pick(x, y))) {
      kind = "carry";
    } else if (e.solid) {
      if (ev.button === 1 || (ev.button === 0 && (ev.ctrlKey || ev.altKey))) kind = "look";
      else if (ev.button === 2 || (ev.button === 0 && ev.shiftKey)) kind = "pan";
      else if (ev.button === 0) kind = "orbit";
      else return;
      e.solid.hold(kind, x, y);
    } else if (ev.button !== 0) {
      if (!this.#marquee || (ev.button !== 1 && ev.button !== 2)) return;
    }
    if (kind !== "flat") ev.preventDefault();
    if (kind === "marquee" || kind === "carry") stopEscape = untilEscape(() => this.#cancel());
    const mode = marqueeModeOf(ev);
    this.#drag = { x, y, ax: x, ay: y, t: performance.now(), moved: false, vx: 0, vy: 0, kind, mode, stopEscape };
    e.canvas.focus({ preventScroll: true });
    e.canvas.setPointerCapture(ev.pointerId);
    this.#hover(e, -1, x, y);
  }

  #isMarked(card: number): boolean {
    if (card < 0) return false;
    let low = 0;
    let high = this.#marked.length - 1;
    while (low <= high) {
      const mid = (low + high) >> 1;
      if (this.#marked[mid] === card) return true;
      if (this.#marked[mid] < card) low = mid + 1;
      else high = mid - 1;
    }
    return false;
  }

  #move(e: Engine, ev: PointerEvent) {
    const [x, y] = this.#point(e, ev);
    const d = this.#drag;
    if (!d) {
      // asked of the GPU about thirty times a second, and half as often where the answer is a raymarched pass
      const now = performance.now();
      if (now - this.#lastHover < (e.solid ? 66 : 33)) return;
      this.#lastHover = now;
      this.#hover(e, e.field.pick(x, y), x, y);
      return;
    }
    if (d.kind === "marquee" || d.kind === "carry") {
      d.x = x;
      d.y = y;
      d.mode = marqueeModeOf(ev);
      if (!d.moved && Math.hypot(x - d.ax, y - d.ay) > marqueeThreshold) d.moved = true;
      if (!d.moved) return;
      if (d.kind === "marquee") this.#preview(d);
      else {
        const now = performance.now();
        if (now - this.#lastHover < 33) return;
        this.#lastHover = now;
        this.#o.onCarry?.("move", this.placeAt(x, y), x, y);
      }
      return;
    }
    const now = performance.now();
    const dt = Math.max(1, now - d.t) / 1000;
    const dx = x - d.x;
    const dy = y - d.y;
    if (!d.moved && Math.hypot(dx, dy) > 4) d.moved = true;
    if (d.moved && e.solid) {
      if (d.kind === "orbit") e.solid.orbit(dx, dy);
      else if (d.kind === "look") e.solid.look(dx, dy);
      else e.solid.panBy(dx, dy);
      // turned, it is still all of it that is looked at
      if (d.kind !== "orbit") this.#moved = true;
    } else if (d.moved) {
      e.flat!.panBy(dx, dy);
      this.#moved = true;
    }
    // how fast the hand is going, for the coast after it lets go
    d.vx = d.vx * 0.6 + (dx / dt) * 0.4;
    d.vy = d.vy * 0.6 + (dy / dt) * 0.4;
    d.x = x;
    d.y = y;
    d.t = now;
  }

  #up(e: Engine, ev: PointerEvent) {
    const d = this.#drag;
    this.#drag = null;
    if (!d) return;
    d.stopEscape?.();
    if (d.kind === "marquee" && d.moved) {
      // from the gesture's own last point: a cancelled pointer arrives at 0,0, with no keys held either
      const mode = ev.type === "pointercancel" ? d.mode : marqueeModeOf(ev);
      const inside = this.#cardsIn(rectOf(d.ax, d.ay, d.x, d.y));
      const ids = new Array<number>(inside.length);
      for (let k = 0; k < inside.length; k++) ids[k] = this.#content!.ids[inside[k]];
      this.#o.onRectangle?.(null, 0, mode);
      if (ids.length === 0) this.#applyMarks();
      this.#o.onSelect?.(ids, mode);
      return;
    }
    if (d.kind === "carry" && d.moved) {
      this.#o.onCarry?.(ev.type === "pointercancel" ? "cancel" : "drop", this.placeAt(d.x, d.y), d.x, d.y);
      return;
    }
    const carried = d.moved && performance.now() - d.t < 80;
    if (d.kind === "orbit" || d.kind === "pan" || d.kind === "look") e.solid?.release(d.kind, carried ? d.vx : 0, carried ? d.vy : 0);
    if (d.moved) {
      if (d.kind === "flat" && carried) e.flat?.fling(d.vx, d.vy);
      return;
    }
    const [x, y] = this.#point(e, ev);
    const i = e.field.pick(x, y);
    if (i >= 0 && i < (this.#content?.ids.length ?? 0)) this.#o.onClick?.(i, ev);
  }

  #hover(e: Engine, card: number, x: number, y: number) {
    // one flying out is still the renderer's, but there is nothing to say of it
    const i = card < (this.#content?.ids.length ?? 0) ? card : -1;
    e.field.setHover(i);
    if (this.#engine === e) this.#o.onHover?.(i, x, y);
  }

  // ---- the keys ----

  /**
   * Acted on over and over on a timer while they are held, not on the frames drawn: a hand on a key moves the camera at
   * one rate whether the picture draws five frames a second or sixty. Through the same calls the pointer makes.
   */
  #applyKeys() {
    const s = this.#engine?.solid;
    const held = this.#keys;
    if (!s || held.size === 0) {
      if (s && this.#keyGesture !== null) s.release(this.#keyGesture);
      this.#keyGesture = null;
      window.clearInterval(this.#keyTimer);
      this.#keyTimer = 0;
      this.#keyClock = 0;
      return;
    }
    const now = performance.now();
    const dt = this.#keyClock === 0 ? 1 / 60 : Math.min(0.1, (now - this.#keyClock) / 1000);
    this.#keyClock = now;
    const { width, height } = s.size();
    const dx = (held.has("ArrowRight") ? 1 : 0) - (held.has("ArrowLeft") ? 1 : 0);
    const dy = (held.has("ArrowDown") ? 1 : 0) - (held.has("ArrowUp") ? 1 : 0);
    this.#moved = true;
    const wants = dx !== 0 || dy !== 0 ? (held.has("Shift") ? "orbit" : "pan") : null;
    if (wants !== this.#keyGesture) {
      if (this.#keyGesture !== null) s.release(this.#keyGesture);
      if (wants !== null) s.hold(wants, width / 2, height / 2);
      this.#keyGesture = wants;
    }
    if (wants === "orbit") s.orbit(dx * keyTurnPxPerSecond * dt, dy * keyTurnPxPerSecond * dt);
    else if (wants === "pan") s.panBy(dx * keySlidePxPerSecond * dt, dy * keySlidePxPerSecond * dt);
    const closer = held.has("+") || held.has("=") || held.has("Add");
    const further = held.has("-") || held.has("_") || held.has("Subtract");
    if (closer !== further) s.zoomAt((closer ? 1 : -1) * keyZoomPerSecond * dt, width / 2, height / 2);
    s.invalidate();
  }

  #keyDown(e: KeyboardEvent) {
    if (e.code === "KeyF" && !e.repeat && !e.ctrlKey && !e.metaKey && !e.altKey && this.#o.onFullscreenKey) {
      e.preventDefault();
      this.#o.onFullscreenKey();
      return;
    }
    if (!this.#engine?.solid || !cameraKeys.has(e.key)) return;
    e.preventDefault();
    if (e.repeat) return;
    this.#keys.add(e.key);
    if (e.shiftKey) this.#keys.add("Shift");
    if (this.#keyTimer === 0) this.#keyTimer = window.setInterval(() => this.#applyKeys(), keyTickMs);
    this.#applyKeys();
  }

  #keyUp(e: KeyboardEvent) {
    if (!cameraKeys.has(e.key)) return;
    this.#keys.delete(e.key);
    if (!e.shiftKey) this.#keys.delete("Shift");
    if (this.#keys.size === 0) this.#applyKeys();
  }

  /** A key held as the picture loses the keyboard is never heard let go of. */
  #letGoOfKeys() {
    this.#keys.clear();
    this.#applyKeys();
  }
}

// ---- how the cards get there ----

const CardState = { Settled: 0, Arriving: 1, Leaving: 2 } as const;

interface Leaving {
  groups: Uint16Array;
  shapes: Uint16Array;
  colours: Uint8Array;
  shaped: boolean;
}

interface Flight {
  count: number;
  from: Float32Array;
  to: Float32Array;
  state: Uint8Array | null;
  rows: Float32Array | null;
  rowsFrom: Float32Array | null;
  depths: Float32Array | null;
  leaving: Leaving | null;
}

/**
 * What the cards do when the result changes. One that was there and still is travels to where it now belongs. In a
 * solid picture a new one comes down out of the sky, and one that is gone drops out through the floor; both end well
 * outside what the camera is fitted to, so a filter reads as the picture letting go of things. Those leaving are
 * appended to the cards, with colours of their own, until the next result drops them. Flat, new cards come up where
 * they land.
 */
function planFlight(solid: CardField3D | null, prev: Shown | null, content: PictureContent, layout: Layout, depths: Float32Array | null, where: Float32Array | null): Flight {
  const real = content.ids.length;
  const wereOn = solid?.rows() ?? null;
  const tall = layout.bounds.y1 - layout.bounds.y0;
  const sky = Math.max(5, tall * 0.9);
  const abyss = Math.max(10, tall * 2.4);

  let leavers: number[] = [];
  if (solid && prev && where) {
    const now = new IntMap(Math.max(1, real));
    for (let i = 0; i < real; i++) now.set(content.ids[i], i);
    for (let j = 0; j < prev.content.ids.length && leavers.length <= maxLeaving; j++) if (now.get(prev.content.ids[j]) < 0) leavers.push(j);
    if (leavers.length > maxLeaving) leavers = [];
  }
  const count = real + leavers.length;
  const wide = count !== real;

  const to = wide ? new Float32Array(count * 2) : layout.positions;
  if (wide) to.set(layout.positions);
  const from = new Float32Array(count * 2);
  const state = new Uint8Array(count);
  let moving = false;
  const rows = layout.rows === null ? null : wide ? new Float32Array(count) : layout.rows;
  if (rows !== null && wide) rows.set(layout.rows as Float32Array);
  const rowsFrom = rows === null ? null : new Float32Array(count);
  const thickness = wide ? new Float32Array(count) : depths;
  if (wide && thickness !== null) {
    if (depths !== null) thickness.set(depths);
    else thickness.fill(defaultDepth, 0, real);
  }

  const byId = prev && where ? new IntMap(Math.max(1, prev.content.ids.length)) : null;
  if (byId && prev) for (let j = 0; j < prev.content.ids.length; j++) byId.set(prev.content.ids[j], j);
  for (let i = 0; i < real; i++) {
    const x = layout.positions[i * 2];
    const y = layout.positions[i * 2 + 1];
    const z = layout.rows === null ? 0 : layout.rows[i];
    const j = byId === null ? -1 : byId.get(content.ids[i]);
    if (j >= 0 && where !== null) {
      from[i * 2] = where[j * 2];
      from[i * 2 + 1] = where[j * 2 + 1];
      if (rowsFrom !== null) rowsFrom[i] = wereOn !== null && j < wereOn.length ? wereOn[j] : z;
      continue;
    }
    state[i] = CardState.Arriving;
    moving = true;
    from[i * 2] = x;
    from[i * 2 + 1] = solid ? y - sky : y;
    if (rowsFrom !== null) rowsFrom[i] = z;
  }

  let leaving: Leaving | null = null;
  if (leavers.length > 0 && prev && where) {
    const was = prev.content;
    const groupCount = content.colours.length / 4;
    const groups = new Uint16Array(leavers.length);
    const shapes = new Uint16Array(leavers.length);
    for (let k = 0; k < leavers.length; k++) {
      const j = leavers[k];
      const i = real + k;
      const x = where[j * 2];
      const y = where[j * 2 + 1];
      const z = wereOn !== null && j < wereOn.length ? wereOn[j] : 0;
      from[i * 2] = x;
      from[i * 2 + 1] = y;
      to[i * 2] = x;
      to[i * 2 + 1] = y + abyss;
      state[i] = CardState.Leaving;
      moving = true;
      if (rows !== null && rowsFrom !== null) rowsFrom[i] = rows[i] = z;
      if (thickness !== null) thickness[i] = prev.depths !== null && j < prev.depths.length ? prev.depths[j] : defaultDepth;
      groups[k] = groupCount + (was.colour?.assignment[j] ?? 0);
      shapes[k] = was.shapes?.[j] ?? 0;
    }
    leaving = { groups, shapes, colours: was.colours, shaped: was.shapes !== null };
  }
  return { count, from, to, state: moving ? state : null, rows, rowsFrom, depths: thickness, leaving };
}

function join<T extends Uint8Array | Uint16Array>(a: T, b: T): T {
  const out = new (a.constructor as new (n: number) => T)(a.length + b.length);
  out.set(a);
  out.set(b, a.length);
  return out;
}

function sameValues(a: Int32Array | Float32Array | null, b: Int32Array | Float32Array | null): boolean {
  if (a === b) return true;
  if (a === null || b === null || a.length !== b.length) return false;
  for (let i = 0; i < a.length; i++) if (a[i] !== b[i]) return false;
  return true;
}
