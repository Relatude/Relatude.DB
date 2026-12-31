import { CardKind, alwaysPicturesBelow, cardFill, detailCssPx, imageLevels, imageShare, tileSlots, tileWidths, type FieldSurface, type Sight, type TileOnScreen } from "./cardField";
import { leastFetchedWidth } from "./levelTextures";
import type { Layout } from "./layouts";
import { IntMap } from "./intMap";
import type { CardSource } from "./visualSource";

/**
 * Keeps the cards on the screen supplied with their names and pictures, once they are wide enough
 * to carry them, and decides which layer of which texture level every card draws (cardField.ts
 * only draws what it is told). Everything here is driven by what is in view: a result of a million
 * cards costs nothing until the zoom brings a few hundred of them up to readable size, and then only
 * those few hundred are ever asked about.
 *
 * How it works, per frame drawn:
 *
 *  1. The cards in view are found. The flat picture looks them up: its layouts put a card on an
 *     integer cell, so the cells under the viewport are read from a cell-to-card map (built once per
 *     layout, when first needed). A picture of solids is asked what its camera sees (FieldSurface.sight),
 *     as cards there hide one another and each has a width of its own. Both answer for where the camera
 *     is going, so a wheel step and a glide fetch for where they land.
 *  2. Every card in view is given the level it is to have (assign): the one its width asks for while
 *     that has layers, those in the middle first, and the closest with room after that.
 *  3. A card whose name and picture are not known is asked about (query.cards), and one that does not
 *     hold its level is put on that level's list. The lists go out in batches, each a stream of encoded
 *     pictures (card-images), decoded off the main thread as they arrive. Few requests are on their way
 *     at once, and one whose cards have mostly left the view is stopped, so what is looked at now never
 *     waits for what was looked at before.
 *  4. Decoded pictures are uploaded into a free layer of their level - or the least missed of those
 *     no card in view needs - within a budget of texels per frame, so a burst of arrivals never
 *     stalls a pan. Each upload rewrites the three picture words of one card.
 *
 * Nothing may be left waiting for the next movement: whatever is still to come keeps the passes
 * going (kick), and anything that holds a picture back has an end.
 *
 * Levels are held loosely: a card keeps every level it was given until the layer is needed by
 * someone else, so zooming back out costs nothing, and zooming in again finds the sharper level
 * still there. What the card draws is the smallest held level that is at least as wide as the card
 * on screen (or the largest held, when none is), and a change of level is a cross-fade in the shader.
 *
 * Encoded bytes are cached here too, keyed by node, file version and level, so a card that lost
 * its layer and comes back into view is a decode away rather than a request.
 *
 * Past the largest level the zoom goes on with tiles: the part of a card's picture that is in view,
 * cut out by the server at the width of the canvas (through the same conversion cache, as a zoomed
 * and focused adjustment), on a grid that halves with every doubling of the card - so a tile is
 * never more than a screen of pixels, and the picture stays sharp down to the pixels of the
 * original, past which the tiles are simply magnified. A card wider than the canvas is at most four
 * tiles; coarser ones stay underneath while sharper ones arrive.
 */

export interface CardMedia {
  /** Where the cards' names and pictures come from; one with another key drops everything known. */
  setSource(source: CardSource): void;
  /** A new set of cards, by node id in card order. What is known about the nodes is kept; every card starts flat. */
  setCards(ids: Int32Array): void;
  /** Where the cards are (or are going): the layout the viewport is read against. */
  setLayout(layout: Layout | null): void;
  /**
   * Whether the cards are given pictures at all. Off, nothing is asked for and nothing is held: what
   * had been fetched is let go of, and only the names go on coming - they are what the tooltip over
   * a card says, whether or not the card is showing anything. The field is told separately (its own
   * setPictures), since it is the one that decides what a card draws.
   */
  setPictures(on: boolean): void;
  /** How wide a card is, in css px, when it shows its picture; the field is told the same. */
  setPictureWidth(cssPx: number): void;
  /** Called after every frame the field draws: keeps the pictures of the cards in view coming, within a time budget. */
  frame(now: number): void;
  /** The cards in view as of the last frame, by card index; valid until the next frame. */
  visible(): { indexes: Int32Array; count: number };
  /** The name of a card, once known. */
  nameOf(index: number): string | null;
  /**
   * Everything held for one node, let go of: its name, its picture, the bytes cached for it and the
   * texture layers its cards draw. For a file replaced under the page - see forgetNode below.
   */
  forgetNode(nodeId: number): void;
  destroy(): void;
}

// ---- tuning ----

/** how far outside the viewport, in cells, cards are fetched for */
const marginCells = 1;
/** how often the lists are looked at and requests sent */
const scheduleEveryMs = 100;
/** and how soon after an answer, as there is room for another request then */
const soonMs = 10;
/** requests for pictures on their way at once, all levels together: a browser on plain http gives a host six connections, and the names and the page's events need theirs */
const maxRequests = 4;
/** a request is stopped when less than this share of what it still owes is wanted, but not before it has had time to answer what was ready */
const staleShare = 1 / 3;
const staleAfterMs = 250;
/** a card's width on screen, as a share of the one its picture shows at, at which fetching starts: a little before the pictures show */
const engageShare = 0.85;
/** how many pictures one request asks for (the server allows 128; the small levels take the most, a screen holds thousands of them), and how many names */
const imagesPerBatchFor = (level: number) => (level <= 2 ? 128 : 64);
/**
 * How many requests one level may have on its way at once. A screen of the smallest cards is
 * thousands of pictures - a dozen batches - and one at a time would fill the screen in stages you
 * could count; the small pictures are a few kilobytes each, so several batches at once cost little.
 * The large levels stay at one: those requests are megabytes and seconds of conversion.
 */
const maxRequestsFor = (level: number) => (level <= 2 ? 4 : level <= 4 ? 2 : 1);
const namesPerBatch = 1000;
/** texels uploaded per frame at most: a 2048 picture is three million, a 256 one fifty thousand */
const uploadTexelBudget = 3_500_000;
/** and no more once this long has been spent on it, or a fifth of a long frame: an upload is a driver call, and the small levels arrive in hundreds */
const uploadMs = 6;
const uploadMostMs = 24;
/** decodes running at once, of large pictures and of small */
const maxDecodingFor = (level: number) => (level <= 2 ? 16 : 6);
/** pictures in hand that wait for the decoder at most: the rest are taken up by the next pass */
const maxToDecode = 1024;
/** encoded bytes kept, across results */
const byteCacheBudget = 96 * 1024 * 1024;
/**
 * The most layers each level is given, a picture each: 1 KB at 16, 16 KB at 64, 64 KB at 128, 256 KB at
 * 256, 1 MB at 512, 4 MB at 1024, 16 MB at 2048. A level is made when it is first needed and grows with
 * what is (see fit). Fewer layers than cards on screen at a level means the rest draw the level below,
 * one step softer.
 */
const layerCaps = [65536, 8192, 1024, 160, 48, 12, 2];
/** how long tiles are kept after the zoom has left them before their textures are let go */
const tileIdleMs = 8000;
/** how far beyond the part in view a tile is asked for, as a share of the part in view */
const tileMargin = 0.1;
/** how far a tile may magnify the original's pixels before a sharper one is pointless: there is nothing sharper to show */
const tileMaxMagnification = 2;
/** tile requests in flight at once */
const maxTileRequests = 2;
/** how long to wait before asking again for a picture still being converted, or after a request that failed: doubling each time, and never long, as it may be ready by then */
const retryBaseMs = 400;
const retryMostMs = 4000;
/** the most cards in view that are looked after: past this they are too small to carry pictures anyway */
const maxVisible = 131_072;
/** the level a card with nothing gets on its way to a sharper one */
const quickLevel = 3;
/** no level had room for the card */
const noLevel = 255;

/** a picture of a node at a level, as a number; a part of one, as text (tileKey) */
type Key = number | string;

const enum State {
  Unknown = 0,
  Asked = 1,
  Image = 2,
  None = 3,
}

interface Level {
  layers: number;
  /** the card in each layer, -1 for free */
  slotCard: Int32Array;
  /** the last pass (see mark) at which a card in view needed the layer */
  slotNeeded: Int32Array;
  free: number[];
  /** the layer of each card, -1 for none; empty until the level is made */
  placeOf: Int32Array;
  /** where the search for a layer to take goes on: round and round, so what was given longest ago goes first */
  hand: number;
  /** the pass at which no layer was to be had */
  fullAt: number;
  /** requests on their way for this level */
  requests: number;
  /** pictures on their way for this level, asked for or being decoded */
  coming: number;
}

/** A request for pictures of one level. */
interface Asked {
  level: number;
  /** the nodes it has not answered for yet */
  left: Set<number>;
  sent: number;
  stop: AbortController;
}

interface Ready {
  index: number;
  id: number;
  level: number;
  bitmap: ImageBitmap;
}

/** a tile: the card, the node and file version, the grid it is on (p halvings, cell i, j) and the width it is made at */
interface TileWanted {
  index: number;
  id: number;
  v: string;
  p: number;
  i: number;
  j: number;
  width: number;
  dist: number;
}

interface TileSlot extends TileWanted {
  /** the part of the picture the tile shows, as the server made it */
  rect: Float32Array;
  arrival: number;
  lastWanted: number;
}

export interface CardMediaOptions {
  /**
   * Whether a card zoomed past the largest picture level shows tiles of its picture. The flat
   * picture does; the three-dimensional one does not - a card there is a face of a solid seen at an
   * angle, and there is no part of a picture "in view" to cut out - so it stops at the largest level.
   */
  tiles?: boolean;
}

export function createCardMedia(field: FieldSurface, initialSource: CardSource, options: CardMediaOptions = {}): CardMedia {
  const useTiles = options.tiles !== false && initialSource.tiles !== false;
  let pictures = true;
  let pictureWidth: number = detailCssPx;
  let source = initialSource;
  let ids: Int32Array = new Int32Array(0);
  let count = 0;
  let indexOf: IntMap | null = null; // node id → card index, built when the first answer needs it
  let layout: Layout | null = null;
  // the cell map: card index by cell, built when the zoom first calls for it
  let cells: IntMap | null = null;
  let cellX0 = 0;
  let cellY0 = 0;
  let spanX = 1;
  /**
   * Bumped whenever a node is forgotten. Requests and decodes carry the epoch they were started in,
   * and an answer from an older one is dropped: a picture that left the server before the file
   * changed must never be cached under the version that replaced it, nor uploaded into a layer.
   */
  let epoch = 0;
  // what is known about the nodes, by node id: kept across results
  const names = new Map<number, string>();
  const images = new Map<number, { p: string; v: string; w: number; h: number }>();
  // per card of the current result
  let state: Uint8Array = new Uint8Array(0);
  /** the level each card was last given (see assign) */
  let wantOf: Uint8Array = new Uint8Array(0);
  /** the level each card draws and the one it fades from, -1 for none */
  let shownLevel: Int8Array = new Int8Array(0);
  let shownFrom: Int8Array = new Int8Array(0);
  const levels: Level[] = imageLevels.map(() => ({ layers: 0, slotCard: new Int32Array(0), slotNeeded: new Int32Array(0), free: [], placeOf: new Int32Array(0), hand: 0, fullAt: -1, requests: 0, coming: 0 }));
  // the viewport, as of the last frame
  const visibleIndexes = new Int32Array(maxVisible);
  /** the lowest first */
  const visibleRank = new Float32Array(maxVisible);
  /** the level each one's width asks for */
  const visibleLevel = new Uint8Array(maxVisible);
  /** the visible ones by rank, as places in the arrays above, once they are assigned */
  const order = new Int32Array(maxVisible);
  const sortKeys = new Float64Array(maxVisible);
  let assigned = false;
  let sightAt = -1; // the look the visible cards were read from
  let visibleCount = 0;
  /** the number of the view, and the last one each card was in */
  let view = 1;
  let seenIn: Uint32Array = new Uint32Array(0);
  let scanned = ""; // what the flat picture's visible cards were read from
  let needs = 0; // the number of the last pass over what is needed
  // requests
  let abort = new AbortController();
  let namesInFlight = 0; // requests
  const inFlight = new Set<Key>();
  const requests = new Set<Asked>();
  const refused = new Set<Key>(); // what the server has no picture for
  let failures = 0; // requests that failed in a row, and when to ask again
  let quietUntil = 0;
  const retries = new Map<Key, { tries: number; notBefore: number }>();
  // bytes and bitmaps
  const byteCache = new Map<string, Uint8Array>(); // "id:v:width", oldest first
  let byteTotal = 0;
  const toDecode: { index: number; id: number; level: number; bytes: Uint8Array }[] = [];
  let decoding = 0;
  const ready: Ready[] = [];
  // tiles
  const tiles: (TileSlot | null)[] = Array.from({ length: tileSlots }, () => null);
  const tilesAsked = new Map<string, { sent: number; stop: AbortController }>(); // tile requests on their way, by key; a couple at a time, they are large and the server converts them beside each other
  let tileTimer = 0;
  let tilesWantedAt = 0; // when a tile was last wanted, for letting the textures go
  const noTiles = new Set<number>(); // node ids whose picture cannot be tiled (its size unknown, or the server said so)
  const tileRegions = new Map<string, Float32Array>(); // by byte cache key: the part of the picture a cached tile shows
  const tileReady: { want: TileWanted; bitmap: ImageBitmap; region: Float32Array }[] = [];
  let lastSchedule = 0;
  let lastFrame = 0;
  let timer = 0;
  let timerAt = 0;
  let destroyed = false;

  // ---- helpers ----

  function key(id: number, level: number): Key {
    return id * 8 + level;
  }
  /** the width a level is fetched at: the smallest is made from the one after it, so what is held for one is held for both */
  function fetchedWidth(level: number): number {
    return Math.max(leastFetchedWidth, imageLevels[level]);
  }
  function cacheKey(id: number, v: string, level: number): string {
    return id + ":" + v + ":" + fetchedWidth(level);
  }
  function isVisible(index: number): boolean {
    return seenIn[index] === view;
  }
  function holds(level: number, index: number): boolean {
    return levels[level].placeOf[index] >= 0;
  }
  /** the smallest level at least as wide as a card of `devPx` device pixels, or the largest there is */
  function levelFor(devPx: number): number {
    for (let i = 0; i < imageLevels.length; i++) if (imageLevels[i] >= devPx) return i;
    return imageLevels.length - 1;
  }
  /** the level a card should draw out of those it holds: the smallest at least `want`, else the largest; -1 for none */
  function bestHeld(index: number, want: number): number {
    let best = -1;
    for (let l = 0; l < levels.length; l++) {
      if (!holds(l, index)) continue;
      best = l;
      if (l >= want) break;
    }
    return best;
  }
  /** a picture is on its way, asked for or being decoded */
  function begin(id: number, level: number) {
    const k = key(id, level);
    if (inFlight.has(k)) return;
    inFlight.add(k);
    levels[level].coming++;
  }
  function end(id: number, level: number) {
    if (inFlight.delete(key(id, level))) levels[level].coming--;
  }
  /** to be asked for again, a little later each time */
  function putOff(k: Key) {
    const r = retries.get(k) ?? { tries: 0, notBefore: 0 };
    r.notBefore = performance.now() + Math.min(retryMostMs, retryBaseMs * Math.pow(2, r.tries++));
    retries.set(k, r);
  }
  function ensureIndexOf(): IntMap {
    if (indexOf === null) {
      indexOf = new IntMap(count);
      for (let i = 0; i < count; i++) indexOf.set(ids[i], i);
    }
    return indexOf;
  }
  /** Another pass, soon; sooner when there is something for it to do. */
  function kick(ms = scheduleEveryMs) {
    if (destroyed) return;
    const at = performance.now() + ms;
    if (timer !== 0) {
      if (timerAt <= at) return;
      window.clearTimeout(timer);
    }
    timerAt = at;
    timer = window.setTimeout(tick, ms);
  }
  function tick() {
    timer = 0;
    if (destroyed) return;
    schedule(performance.now());
  }

  // ---- what a card draws ----

  /** tells the field what a card draws, from the levels it holds; `now` stamps a change of level */
  function present(index: number, now: number) {
    const best = bestHeld(index, wantOf[index]);
    const was = shownLevel[index];
    if (best < 0) {
      if (was >= 0) setKind(index, CardKind.Image);
      return;
    }
    const layer = levels[best].placeOf[index];
    if (was === best) {
      // the same picture; the one it was fading from may have lost its layer meanwhile
      if (shownFrom[index] >= 0 && !holds(shownFrom[index], index)) {
        shownFrom[index] = -1;
        field.setCardImage(index, CardKind.Image, best, layer, -1, -1, now);
      }
      return;
    }
    const from = was >= 0 && holds(was, index) ? was : -1;
    shownLevel[index] = best;
    shownFrom[index] = from;
    field.setCardImage(index, CardKind.Image, best, layer, from, from < 0 ? -1 : levels[from].placeOf[index], now);
  }

  function setKind(index: number, kind: CardKind) {
    shownLevel[index] = -1;
    shownFrom[index] = -1;
    field.setCardImage(index, kind, -1, -1, -1, -1, 0);
  }

  // ---- layers ----

  /** how many layers a level may have: enough for a screen of the smallest cards it serves, within its cap */
  function capacityFor(level: number): number {
    const { width, height, dpr } = field.size();
    const sw = Math.max(window.screen?.width ?? 1920, width) * dpr;
    const sh = Math.max(window.screen?.height ?? 1080, height) * dpr;
    const small = count < alwaysPicturesBelow; // whose cards show theirs at any size
    const screenOf = (l: number) => {
      const minPx = Math.max(l > 0 ? imageLevels[l - 1] : 1, small ? 1 : pictureWidth * dpr);
      return Math.min(count, (Math.ceil(sw / minPx) + 2) * (Math.ceil(sh / minPx) + 2));
    };
    // the cards a small level has no room for have a larger picture (see assign)
    const over = level > 0 && level <= quickLevel ? Math.max(0, screenOf(level - 1) - layerCaps[level - 1]) : 0;
    return Math.max(2, Math.min(layerCaps[level], count, screenOf(level) + over));
  }

  /** Sees to it that a level has this many layers, and some to spare for what comes next; the pictures it has stay. */
  function fit(level: number, needed: number) {
    const L = levels[level];
    if (L.placeOf.length !== count) L.placeOf = new Int32Array(count).fill(-1);
    if (needed <= L.layers) return;
    field.ensureImageLevel(level, Math.min(Math.max(needed, capacityFor(level)), Math.ceil(needed * 1.5)));
    const layers = field.imageLayers(level);
    const slotCard = new Int32Array(layers).fill(-1);
    const slotNeeded = new Int32Array(layers);
    slotCard.set(L.slotCard);
    slotNeeded.set(L.slotNeeded);
    for (let s = layers - 1; s >= L.layers; s--) L.free.push(s);
    Object.assign(L, { layers, slotCard, slotNeeded, fullAt: -1 });
  }

  /** a layer for a card at a level: a free one, else one no card in view needs, of a card out of view if there is one; -1 when every layer is needed */
  function allocate(level: number, index: number, now: number): number {
    const L = levels[level];
    let layer = L.free.pop() ?? -1;
    if (layer < 0) {
      if (L.fullAt === needs) return -1;
      for (let n = 0; n < L.layers * 2 && layer < 0; n++) {
        L.hand = (L.hand + 1) % L.layers;
        if (L.slotNeeded[L.hand] < needs && (n >= L.layers || !isVisible(L.slotCard[L.hand]))) layer = L.hand;
      }
      if (layer < 0) {
        L.fullAt = needs;
        return -1;
      }
      const evicted = L.slotCard[layer];
      L.placeOf[evicted] = -1;
      present(evicted, now); // it draws what it still holds, or goes back to its colour
    }
    L.slotCard[layer] = index;
    L.slotNeeded[layer] = needs;
    L.placeOf[index] = layer;
    return layer;
  }

  function freeAllLayers() {
    for (const L of levels) {
      L.placeOf = new Int32Array(0);
      L.slotCard.fill(-1);
      L.free = [];
      for (let s = L.layers - 1; s >= 0; s--) L.free.push(s);
    }
  }

  // ---- the viewport ----

  function ensureCells(): IntMap | null {
    if (cells !== null || layout === null || count === 0) return cells;
    const b = layout.bounds;
    cellX0 = Math.floor(b.x0) - 1;
    cellY0 = Math.floor(b.y0) - 1;
    spanX = Math.ceil(b.x1) - cellX0 + 2;
    const map = new IntMap(count);
    const p = layout.positions;
    for (let i = 0; i < count; i++) {
      const cx = Math.round(p[i * 2]) - cellX0;
      const cy = Math.round(p[i * 2 + 1]) - cellY0;
      const k = cy * spanX + cx;
      if (k >= 0 && k < 0x7fffffff) map.set(k, i);
    }
    cells = map;
    return cells;
  }

  /** The cards in view of a picture that lies flat; none while they are too small. */
  function scan() {
    const cam = field.cameraTarget();
    const { width, height, dpr } = field.size();
    const from = [cam.x, cam.y, cam.zoom, width, height, dpr, pictureWidth].join();
    if (from === scanned) return;
    scanned = from;
    visibleCount = 0;
    assigned = false;
    view++;
    // Wide enough to be worth a picture - or few enough cards that the width was never the point:
    // the threshold exists to keep a screen of a million from asking for a million pictures, and a
    // small set has nothing to be kept from (see alwaysPicturesBelow). The field is told the same
    // thing separately, through the width it draws them at.
    const map = count < alwaysPicturesBelow || cardFill * cam.zoom >= pictureWidth * engageShare ? ensureCells() : null;
    if (map !== null && layout !== null) {
      const level = levelFor(cardFill * cam.zoom * dpr);
      const halfW = width / 2 / cam.zoom;
      const halfH = height / 2 / cam.zoom;
      const b = layout.bounds;
      const x0 = Math.max(Math.floor(b.x0), Math.floor(cam.x - halfW - marginCells));
      const x1 = Math.min(Math.ceil(b.x1), Math.ceil(cam.x + halfW + marginCells));
      const y0 = Math.max(Math.floor(b.y0), Math.floor(cam.y - halfH - marginCells));
      const y1 = Math.min(Math.ceil(b.y1), Math.ceil(cam.y + halfH + marginCells));
      for (let cy = y0; cy <= y1 && visibleCount < maxVisible; cy++) {
        for (let cx = x0; cx <= x1 && visibleCount < maxVisible; cx++) {
          const i = map.get((cy - cellY0) * spanX + (cx - cellX0));
          if (i < 0) continue;
          const dx = cx + 0.5 - cam.x;
          const dy = cy + 0.5 - cam.y;
          visibleIndexes[visibleCount] = i;
          visibleRank[visibleCount] = dx * dx + dy * dy;
          visibleLevel[visibleCount++] = level;
          seenIn[i] = view;
        }
      }
    }
  }

  /** The same for a picture of solids, which has looked for itself. */
  function readSight(sight: Sight) {
    if (sight.at === sightAt) return;
    sightAt = sight.at;
    visibleCount = 0;
    assigned = false;
    view++;
    for (let k = 0; k < sight.count && visibleCount < maxVisible; k++) {
      const i = sight.cards[k];
      if (i >= count) continue; // on its way out of the picture
      visibleIndexes[visibleCount] = i;
      visibleRank[visibleCount] = sight.ranks[k];
      visibleLevel[visibleCount++] = levelFor(sight.widths[k]);
      seenIn[i] = view;
    }
  }

  /**
   * Gives every card in view the level it is to have. The sharp levels have few layers, so they go to the cards that
   * matter most and the next ones have the level below, a step softer - rather than waiting for a layer that is not
   * coming. The smallest pictures are the other way round: with their layers taken, a card has a larger one.
   */
  function assign() {
    assigned = true;
    // the rank and the place in one number, which sorts many times faster than places compared by their rank
    for (let k = 0; k < visibleCount; k++) sortKeys[k] = Math.min(2 ** 34, Math.round(visibleRank[k] * 64)) * maxVisible + k;
    sortKeys.subarray(0, visibleCount).sort();
    for (let n = 0; n < visibleCount; n++) order[n] = sortKeys[n] % maxVisible;
    const left = levels.map((L, l) => Math.max(L.layers, capacityFor(l)));
    const given = levels.map(() => 0);
    for (let n = 0; n < visibleCount; n++) {
      const k = order[n];
      if (state[visibleIndexes[k]] === State.None) continue; // no picture to have a layer for
      const asks = visibleLevel[k];
      let level = asks;
      while (level >= 0 && left[level] === 0) level--;
      if (level < 0) {
        level = asks + 1;
        while (level <= quickLevel && left[level] === 0) level++;
        if (level > quickLevel) level = noLevel;
      }
      if (level !== noLevel) {
        left[level]--;
        given[level]++;
        if (level > quickLevel) given[quickLevel]++; // which it has first
      }
      wantOf[visibleIndexes[k]] = level;
    }
    given.forEach((n, l) => {
      if (n > 0) fit(l, Math.min(n, Math.max(levels[l].layers, capacityFor(l))));
    });
  }

  /** Notes the layers the cards in view draw from: every other one may be taken. */
  function mark() {
    needs++;
    for (let k = 0; k < visibleCount; k++) {
      const i = visibleIndexes[k];
      if (wantOf[i] === noLevel) continue;
      const best = bestHeld(i, wantOf[i]);
      if (best >= 0) levels[best].slotNeeded[levels[best].placeOf[i]] = needs;
    }
  }

  /** How many more pictures a level can take in, those on their way counted. */
  function roomAt(level: number): number {
    const L = levels[level];
    let n = L.free.length;
    for (let s = 0; s < L.layers; s++) if (L.slotCard[s] >= 0 && L.slotNeeded[s] < needs) n++;
    return n - L.coming;
  }

  // ---- requests ----

  function schedule(now: number) {
    lastSchedule = now;
    if (destroyed) return;
    if (!assigned) assign();
    stopStale(now);
    // whether anything is still to come, by itself or by asking again: then there is another pass
    let more = requests.size > 0;
    // names first: a card cannot ask for its picture before it knows which property holds it
    const needNames: number[] = [];
    const askNames = now >= quietUntil ? Math.max(namesInFlight === 0 ? 1 : 0, maxRequests - requests.size - namesInFlight) : 0;
    for (let n = 0; n < visibleCount && needNames.length < namesPerBatch * Math.max(1, askNames); n++) {
      const i = visibleIndexes[order[n]];
      if (state[i] !== State.Unknown) continue;
      // known from an earlier result, or another card of the same node?
      if (names.has(ids[i])) settle(i, ids[i]);
      else needNames.push(ids[i]);
    }
    if (needNames.length > 0) {
      more = true;
      for (let k = 0; k < askNames && needNames.length > 0; k++) requestNames(needNames.splice(0, namesPerBatch));
    }
    // with the pictures turned off the names are the whole of it: a card draws nothing, but the
    // tooltip over it still says what it is
    if (!pictures) {
      if (more) kick();
      return;
    }
    mark();
    const room = levels.map((_, l) => roomAt(l));
    const wanted: number[][] = levels.map(() => []);
    const spare: number[][] = levels.map(() => []);
    /** puts a card on a level's list, unless it is on its way or has to wait; false when nothing will come of it */
    const ask = (index: number, level: number, lists: number[][]): boolean => {
      // as many as this pass can send for: the rest are looked at by the next
      if (lists[level].length >= maxRequests * imagesPerBatchFor(level) || toDecode.length >= maxToDecode) return true;
      const id = ids[index];
      const k = key(id, level);
      if (inFlight.has(k)) return true;
      const info = images.get(id);
      if (info === undefined || refused.has(k)) return false;
      if ((retries.get(k)?.notBefore ?? 0) > now) return true;
      const cached = byteCache.get(cacheKey(id, info.v, level));
      if (cached === undefined) lists[level].push(index);
      else if (room[level] > 0) {
        // in hand: straight to the decoder, once (it is in flight while it decodes)
        room[level]--;
        begin(id, level);
        toDecode.push({ index, id, level, bytes: cached });
      }
      return true;
    };
    for (let n = 0; n < visibleCount; n++) {
      const i = visibleIndexes[order[n]];
      const want = wantOf[i];
      if (state[i] !== State.Image || want === noLevel) continue;
      const best = bestHeld(i, want);
      if (best !== shownLevel[i]) present(i, now);
      if (best === want) continue;
      if (best < want) {
        // nothing sharp enough: the level wanted, and a quick small one first when it has nothing at all
        if (best < 0 && want > quickLevel && ask(i, quickLevel, wanted)) more = true;
        if (ask(i, want, wanted)) more = true;
      } else if (best > want + 1 || room[best] <= 0) {
        // far sharper than the card is wide, which shimmers, or in the way of a card that needs the
        // layer: the right level, after everything else
        if (ask(i, want, spare)) more = true;
      }
    }
    pumpDecodes();
    // Every level has one request on its way before any has a second, so neither the many small ones nor the slow
    // large ones hold the rest up; and none is asked for more pictures than it has room for.
    if (now >= quietUntil) {
      const lists = wanted.map((list, l) => list.concat(spare[l]));
      for (let round = 0; round < maxRequests; round++) {
        for (let l = 0; l < levels.length && requests.size < maxRequests; l++) {
          if (levels[l].requests !== round || round >= maxRequestsFor(l) || room[l] <= 0 || lists[l].length === 0) continue;
          const batch = lists[l].splice(0, Math.min(imagesPerBatchFor(l), room[l]));
          room[l] -= batch.length;
          requestImages(l, batch, now);
        }
      }
    }
    if (more || namesInFlight > 0) kick();
  }

  /** Stops the requests that are mostly for cards no longer in view, or no longer wanted at that level. */
  function stopStale(now: number) {
    for (const r of requests) {
      if (now - r.sent < staleAfterMs) continue;
      let wanted = 0;
      const map = ensureIndexOf();
      for (const id of r.left) {
        const i = map.get(id);
        if (i >= 0 && isVisible(i) && (wantOf[i] === r.level || bestHeld(i, 0) < 0)) wanted++;
      }
      if (wanted < r.left.size * staleShare) letGo(r);
    }
  }

  function letGo(r: Asked) {
    if (!requests.delete(r)) return;
    for (const id of r.left) end(id, r.level);
    levels[r.level].requests--;
    r.stop.abort();
  }

  /** After a request that failed as a whole, the next ones wait a little; `ok` when the server answers again. */
  function answered(ok: boolean) {
    failures = ok ? 0 : failures + 1;
    quietUntil = ok ? 0 : performance.now() + Math.min(retryMostMs, retryBaseMs * Math.pow(2, failures - 1));
  }

  /** what is known about a node, applied to a card of it */
  function settle(index: number, id: number) {
    if (images.has(id)) {
      state[index] = State.Image;
      if (shownLevel[index] < 0) setKind(index, CardKind.Image);
    } else {
      noPicture(index);
    }
  }

  function requestNames(list: number[]) {
    namesInFlight++;
    const asked = list;
    const map = ensureIndexOf();
    for (const id of asked) {
      const i = map.get(id);
      if (i >= 0) state[i] = State.Asked;
    }
    // what an answer that is not used has to undo: the cards go back to being unknown, so the next
    // pass asks for them again rather than waiting for an answer nobody is going to apply
    const release = () => {
      for (const id of asked) {
        const i = map.get(id);
        if (i >= 0 && state[i] === State.Asked) state[i] = State.Unknown;
      }
    };
    const signal = abort.signal;
    const asOf = epoch;
    source
      .cards(asked)
      .then((answer) => {
        if (signal.aborted) return;
        if (asOf !== epoch) {
          release(); // a node was forgotten under this request; what it carries may be the old file
          return;
        }
        answered(true);
        const seen = new Set<number>();
        for (const card of answer.cards) {
          seen.add(card.id);
          names.set(card.id, card.name);
          if (card.image) images.set(card.id, { p: card.image, v: card.version ?? "", w: card.width ?? 0, h: card.height ?? 0 });
          else images.delete(card.id);
          const i = map.get(card.id);
          if (i >= 0) settle(i, card.id);
        }
        // a node the server did not answer for is gone: no name, no picture
        for (const id of asked) {
          if (seen.has(id)) continue;
          names.set(id, "");
          images.delete(id);
          const i = map.get(id);
          if (i >= 0) settle(i, id);
        }
        field.invalidate();
      })
      .catch(() => {
        if (signal.aborted) return;
        answered(false);
        release(); // asked again on a later pass
      })
      .finally(() => {
        if (signal.aborted) return;
        namesInFlight--;
        kick(soonMs);
      });
  }

  function requestImages(level: number, indexes: number[], now: number) {
    const items: { id: number; p: string }[] = [];
    for (const i of indexes) items.push({ id: ids[i], p: images.get(ids[i])!.p });
    const r: Asked = { level, left: new Set(items.map((item) => item.id)), sent: now, stop: new AbortController() };
    requests.add(r);
    levels[level].requests++;
    for (const item of items) begin(item.id, level);
    const asOf = epoch;
    const map = ensureIndexOf();
    source.cardImages(
      fetchedWidth(level),
      items,
      (id, status, bytes) => {
        if (!requests.has(r)) return; // let go of
        if (asOf !== epoch) return; // what is left is cleared when it ends, and asked for again
        answered(true);
        r.left.delete(id);
        end(id, level);
        const k = key(id, level);
        const i = map.get(id);
        const info = images.get(id);
        if (status === 0) {
          retries.delete(k);
          if (info !== undefined) cacheBytes(cacheKey(id, info.v, level), bytes);
          if (i >= 0 && isVisible(i)) {
            begin(id, level); // while it decodes
            toDecode.push({ index: i, id, level, bytes });
            pumpDecodes();
          }
        } else if (status === 1) {
          putOff(k); // still converting
        } else {
          // no picture of this size: the card keeps what it has, or is a card without one
          refused.add(k);
          if (i >= 0 && bestHeld(i, 0) < 0 && !levels.some((_, l) => inFlight.has(key(id, l)))) giveUp(id, i);
        }
      },
      r.stop.signal,
    )
      .catch(() => {
        if (requests.has(r)) answered(false); // what it carried is asked for again on a later pass
      })
      .finally(() => {
        if (!requests.has(r)) return;
        letGo(r);
        kick(soonMs);
      });
  }

  /** a picture that will not come: the card shows the placeholder from here on */
  function giveUp(id: number, index: number) {
    images.delete(id);
    noPicture(index);
  }

  function noPicture(index: number) {
    state[index] = State.None;
    assigned = false; // the layer it was to have goes to another
    setKind(index, CardKind.Placeholder);
  }

  function cacheBytes(k: string, bytes: Uint8Array) {
    const old = byteCache.get(k);
    if (old !== undefined) {
      byteTotal -= old.byteLength;
      byteCache.delete(k);
    }
    byteCache.set(k, bytes);
    byteTotal += bytes.byteLength;
    for (const [oldest, value] of byteCache) {
      if (byteTotal <= byteCacheBudget) break;
      byteCache.delete(oldest);
      tileRegions.delete(oldest);
      byteTotal -= value.byteLength;
    }
  }

  // ---- tiles: past the largest level, the part of the picture in view ----

  function tileKey(w: TileWanted): string {
    return w.id + ":" + w.v + ":t" + w.p + ":" + w.i + ":" + w.j + ":" + w.width;
  }
  function sameTile(a: TileWanted, b: TileWanted): boolean {
    return a.id === b.id && a.v === b.v && a.p === b.p && a.i === b.i && a.j === b.j && a.width === b.width;
  }
  /** the tile width for a canvas: the first at least as wide as it, so a tile's pixels are never stretched over the screen's */
  function tileWidthFor(canvasDevPx: number): number {
    for (const w of tileWidths) if (w >= canvasDevPx) return w;
    return tileWidths[tileWidths.length - 1];
  }

  /**
   * The tiles the cards in view want, nearest the centre first. A card wants tiles once it is wider
   * on screen than the largest level, on the grid whose tiles are at least as wide as the canvas
   * (p halvings of the picture), and no finer than the original's own pixels allow.
   */
  function wantedTiles(now: number): TileWanted[] {
    const wanted: TileWanted[] = [];
    if (layout === null || visibleCount === 0) return wanted;
    const cam = field.cameraTarget();
    const { width, height, dpr } = field.size();
    const cardDev = cardFill * cam.zoom * dpr;
    const top = imageLevels[imageLevels.length - 1];
    if (cardDev <= top) return wanted;
    const tw = tileWidthFor(width * dpr);
    const positions = layout.positions;
    const halfW = width / 2 / cam.zoom;
    const halfH = height / 2 / cam.zoom;
    const pictureH = cardFill * imageShare;
    for (let k = 0; k < visibleCount; k++) {
      const index = visibleIndexes[k];
      if (state[index] !== State.Image) continue;
      const id = ids[index];
      const info = images.get(id);
      if (info === undefined || noTiles.has(id) || info.w <= 0 || info.h <= 0) continue;
      // the picture is the middle of the original at the cards' own aspect (1 : imageShare); tiles
      // of it are sharp down to its pixels
      const pictureW = info.w * imageShare >= info.h ? info.h / imageShare : info.w;
      const pMax = Math.floor(Math.log2((tileMaxMagnification * pictureW) / tw));
      const p = Math.min(pMax, Math.floor(Math.log2(cardDev / tw)));
      if (p < 1) continue;
      const n = 1 << p;
      // the part of the picture in view, as fractions of the picture, with a margin around it
      const x0 = positions[index * 2] + 0.5 - cardFill / 2;
      const y0 = positions[index * 2 + 1] + 0.5 - cardFill / 2;
      let u0 = (cam.x - halfW - x0) / cardFill;
      let u1 = (cam.x + halfW - x0) / cardFill;
      let v0 = (cam.y - halfH - y0) / pictureH;
      let v1 = (cam.y + halfH - y0) / pictureH;
      const mu = tileMargin * (u1 - u0);
      const mv = tileMargin * (v1 - v0);
      u0 = Math.max(0, u0 - mu);
      u1 = Math.min(1, u1 + mu);
      v0 = Math.max(0, v0 - mv);
      v1 = Math.min(1, v1 + mv);
      if (u1 <= u0 || v1 <= v0) continue;
      const uc = (u0 + u1) / 2;
      const vc = (v0 + v1) / 2;
      const i0 = Math.min(n - 1, Math.floor(u0 * n));
      const i1 = Math.min(n - 1, Math.floor(u1 * n));
      const j0 = Math.min(n - 1, Math.floor(v0 * n));
      const j1 = Math.min(n - 1, Math.floor(v1 * n));
      for (let j = j0; j <= j1; j++) {
        for (let i = i0; i <= i1; i++) {
          const du = (i + 0.5) / n - uc;
          const dv = (j + 0.5) / n - vc;
          wanted.push({ index, id, v: info.v, p, i, j, width: tw, dist: du * du + dv * dv });
        }
      }
    }
    wanted.sort((a, b) => a.dist - b.dist);
    if (wanted.length > tileSlots) wanted.length = tileSlots;
    if (wanted.length > 0) tilesWantedAt = now;
    return wanted;
  }

  function tileFrame(now: number) {
    if (!useTiles || !pictures) return;
    const wanted = wantedTiles(now);
    // a tile of a view that has been left is not waited for
    const keys = new Set(wanted.map(tileKey));
    for (const [k, asked] of tilesAsked) if (!keys.has(k) && now - asked.sent >= staleAfterMs) endTile(k);
    let wait = Infinity;
    for (const w of wanted) {
      const held = tiles.find((t) => t !== null && sameTile(t, w));
      if (held) {
        held.lastWanted = now;
        continue;
      }
      const k = tileKey(w);
      if (inFlight.has(k)) continue;
      const retry = retries.get(k);
      if (retry !== undefined && retry.notBefore > now) {
        wait = Math.min(wait, retry.notBefore - now);
        continue;
      }
      const cached = byteCache.get(k);
      const region = tileRegions.get(k);
      if (cached !== undefined && region !== undefined) {
        inFlight.add(k);
        decodeTile(w, cached, region);
      } else if (tilesAsked.size < maxTileRequests) {
        requestTile(w);
      } else {
        wait = Math.min(wait, staleAfterMs); // for one of them to end, or to be let go of
      }
    }
    // only a frame asks for tiles, and nothing else may be about to draw one
    if (wait < Infinity && tileTimer === 0) {
      tileTimer = window.setTimeout(() => {
        tileTimer = 0;
        field.invalidate();
      }, wait);
    }
    uploadTilesReady(now);
    // tiles nobody has wanted for a while go, textures and all
    if (wanted.length === 0 && tilesWantedAt > 0 && now - tilesWantedAt > tileIdleMs && tiles.some((t) => t !== null)) {
      tiles.fill(null);
      field.freeTiles();
      tilesWantedAt = 0;
    }
  }

  function requestTile(w: TileWanted) {
    const info = images.get(w.id);
    if (info === undefined) return;
    const k = tileKey(w);
    const stop = new AbortController();
    tilesAsked.set(k, { sent: performance.now(), stop });
    inFlight.add(k);
    const current = () => tilesAsked.get(k)?.stop === stop;
    const asOf = epoch;
    const n = 1 << w.p;
    source.cardImages(
      w.width,
      [{ id: w.id, p: info.p, tile: { x: w.i / n, y: w.j / n, size: 1 / n, width: w.width } }],
      (id, status, bytes, region) => {
        if (!current() || id !== w.id || asOf !== epoch) return;
        if (status === 0 && region !== null) {
          retries.delete(k);
          cacheBytes(k, bytes);
          tileRegions.set(k, region);
          tilesAsked.delete(k); // and in flight while it decodes
          decodeTile(w, bytes, region);
        } else if (status === 1) {
          putOff(k);
        } else {
          noTiles.add(id); // no tile to be had for this picture; it keeps its largest level
        }
      },
      stop.signal,
    )
      .catch(() => {
        if (current()) putOff(k);
      })
      .finally(() => {
        if (current()) endTile(k);
        if (!destroyed) field.invalidate();
      });
  }

  function endTile(k: string) {
    const asked = tilesAsked.get(k);
    tilesAsked.delete(k);
    inFlight.delete(k);
    asked?.stop.abort();
  }

  function decodeTile(w: TileWanted, bytes: Uint8Array, region: Float32Array) {
    const signal = abort.signal;
    const asOf = epoch;
    createImageBitmap(new Blob([bytes as BlobPart]), { premultiplyAlpha: "none", colorSpaceConversion: "default" })
      .then((bitmap) => {
        if (signal.aborted || destroyed || asOf !== epoch) {
          bitmap.close();
          if (!signal.aborted) inFlight.delete(tileKey(w));
          return;
        }
        tileReady.push({ want: w, bitmap, region });
        field.invalidate();
      })
      .catch(() => {
        if (!signal.aborted) inFlight.delete(tileKey(w));
      });
  }

  /** one tile a frame into a free slot, or the slot whose tile has gone unwanted longest */
  function uploadTilesReady(now: number) {
    while (tileReady.length > 0) {
      const r = tileReady.shift()!;
      inFlight.delete(tileKey(r.want));
      if (ids[r.want.index] !== r.want.id || state[r.want.index] !== State.Image) {
        r.bitmap.close();
        continue;
      }
      let slot = tiles.findIndex((t) => t === null);
      if (slot < 0) {
        let oldest = Infinity;
        for (let s = 0; s < tileSlots; s++) {
          const t = tiles[s]!;
          if (t.lastWanted < now && t.lastWanted < oldest) {
            oldest = t.lastWanted;
            slot = s;
          }
        }
        if (slot < 0) {
          r.bitmap.close(); // every slot is wanted as it is
          continue;
        }
      }
      field.uploadTile(slot, r.bitmap);
      r.bitmap.close();
      tiles[slot] = { ...r.want, rect: r.region, arrival: now, lastWanted: now };
      showTiles();
      break;
    }
    if (tileReady.length > 0) field.invalidate();
  }

  /** the field is told the tiles held, coarsest first, so a sharper one is laid over the one it replaces */
  function showTiles() {
    const shown: TileOnScreen[] = [];
    for (let s = 0; s < tileSlots; s++) {
      const t = tiles[s];
      if (t !== null) shown.push({ card: t.index, slot: s, rect: t.rect, arrivalMs: t.arrival });
    }
    shown.sort((a, b) => tiles[a.slot]!.p - tiles[b.slot]!.p);
    field.setTiles(shown);
  }

  // ---- decoding and uploading ----

  function pumpDecodes() {
    while (toDecode.length > 0 && decoding < maxDecodingFor(toDecode[0].level)) {
      const job = toDecode.shift()!;
      if (!isVisible(job.index)) {
        end(job.id, job.level); // left the view while it waited; its bytes are kept
        continue;
      }
      decoding++;
      const signal = abort.signal;
      const asOf = epoch;
      const width = imageLevels[job.level];
      const shrunk = width < leastFetchedWidth ? { resizeWidth: width, resizeHeight: Math.round(width * imageShare), resizeQuality: "medium" as const } : {};
      createImageBitmap(new Blob([job.bytes as BlobPart]), { premultiplyAlpha: "none", colorSpaceConversion: "default", ...shrunk })
        .then((bitmap) => {
          if (signal.aborted || destroyed || asOf !== epoch) {
            bitmap.close();
            if (!signal.aborted) end(job.id, job.level); // asked for again
            return;
          }
          ready.push({ index: job.index, id: job.id, level: job.level, bitmap });
          field.invalidate(); // the frame uploads it
        })
        .catch(() => {
          // bytes that do not decode: not asked for again, and the card is left as it is
          if (signal.aborted) return;
          refused.add(key(job.id, job.level));
          end(job.id, job.level);
        })
        .finally(() => {
          decoding--;
          pumpDecodes();
        });
    }
  }

  function uploadReady(now: number) {
    let budget = uploadTexelBudget;
    const until = performance.now() + Math.min(uploadMostMs, Math.max(uploadMs, (now - lastFrame) / 5));
    lastFrame = now;
    while (ready.length > 0 && budget > 0 && performance.now() < until) {
      const r = ready.shift()!;
      end(r.id, r.level);
      // meanwhile the card may have left the screen, changed, or been given the level another way
      if (!isVisible(r.index) || ids[r.index] !== r.id || holds(r.level, r.index) || state[r.index] !== State.Image) {
        r.bitmap.close();
        continue;
      }
      const layer = allocate(r.level, r.index, now);
      if (layer < 0) {
        r.bitmap.close(); // no room at this level while every layer is needed; the card keeps what it has
        continue;
      }
      field.uploadImage(r.level, layer, r.bitmap);
      r.bitmap.close();
      budget -= imageLevels[r.level] * imageLevels[r.level] * imageShare;
      present(r.index, now);
    }
    if (ready.length > 0) field.invalidate(); // the rest next frame
  }

  // ---- the api ----

  /**
   * One node forgotten: its name and picture property, the encoded bytes cached for it at every
   * level, its tiles, and the texture layers its cards are drawing. Its cards go back to Unknown, so
   * the next frame asks for all of it again.
   *
   * This is what a file replaced under the page needs. Pictures are cached by node, file version and
   * level, which tells a new file from an old one by itself - but the version arrives with the card
   * info, and that is kept across results too, so a node has to be forgotten from the top or it
   * would go on drawing the picture it was given the first time it came into view.
   */
  function forgetNode(nodeId: number) {
    epoch++;
    names.delete(nodeId);
    images.delete(nodeId);
    noTiles.delete(nodeId);
    // keys are "id:..." and the colon is what keeps node 12 from matching node 123
    const prefix = nodeId + ":";
    for (const [k, bytes] of [...byteCache]) {
      if (!k.startsWith(prefix)) continue;
      byteCache.delete(k);
      tileRegions.delete(k);
      byteTotal -= bytes.byteLength;
    }
    for (const k of [...retries.keys()]) if (typeof k === "string" && k.startsWith(prefix)) retries.delete(k);
    levels.forEach((_, l) => {
      retries.delete(key(nodeId, l));
      refused.delete(key(nodeId, l));
    });
    // bitmaps on their way in are of the file that has just been replaced
    for (let k = toDecode.length - 1; k >= 0; k--) {
      if (toDecode[k].id !== nodeId) continue;
      end(nodeId, toDecode[k].level);
      toDecode.splice(k, 1);
    }
    for (let k = ready.length - 1; k >= 0; k--) {
      if (ready[k].id !== nodeId) continue;
      end(nodeId, ready[k].level);
      ready[k].bitmap.close();
      ready.splice(k, 1);
    }
    for (let k = tileReady.length - 1; k >= 0; k--) {
      if (tileReady[k].want.id !== nodeId) continue;
      inFlight.delete(tileKey(tileReady[k].want));
      tileReady[k].bitmap.close();
      tileReady.splice(k, 1);
    }
    let hadTile = false;
    for (let s = 0; s < tiles.length; s++) {
      if (tiles[s]?.id !== nodeId) continue;
      tiles[s] = null;
      hadTile = true;
    }
    if (hadTile) showTiles();
    // the cards of the node - a result can hold more than one card of it - give their layers back
    for (let i = 0; i < count; i++) {
      if (ids[i] !== nodeId) continue;
      for (const L of levels) {
        const layer = L.placeOf[i] ?? -1;
        if (layer < 0) continue;
        L.placeOf[i] = -1;
        L.slotCard[layer] = -1;
        L.free.push(layer);
      }
      setKind(i, CardKind.Image);
      state[i] = State.Unknown;
    }
    field.invalidate();
    kick();
  }

  function reset() {
    abort.abort();
    abort = new AbortController();
    for (const r of [...requests]) letGo(r);
    for (const k of [...tilesAsked.keys()]) endTile(k);
    inFlight.clear();
    retries.clear();
    namesInFlight = 0;
    answered(true);
    for (const L of levels) L.coming = 0;
    toDecode.length = 0;
    for (const r of ready) r.bitmap.close();
    ready.length = 0;
    for (const r of tileReady) r.bitmap.close();
    tileReady.length = 0;
    tiles.fill(null);
    field.setTiles([]);
    shownLevel.fill(-1);
    shownFrom.fill(-1);
    freeAllLayers();
    visibleCount = 0;
    view++;
    scanned = "";
    assigned = false;
    sightAt = -1;
    cells = null;
    indexOf = null;
  }

  return {
    setSource(next) {
      if (next.key === source.key) {
        source = next;
        return;
      }
      source = next;
      reset();
      names.clear();
      images.clear();
      noTiles.clear();
      refused.clear();
      byteCache.clear();
      tileRegions.clear();
      byteTotal = 0;
      state.fill(0);
    },
    setCards(nextIds) {
      reset();
      ids = nextIds;
      count = nextIds.length;
      state = new Uint8Array(count);
      wantOf = new Uint8Array(count);
      shownLevel = new Int8Array(count).fill(-1);
      shownFrom = new Int8Array(count).fill(-1);
      seenIn = new Uint32Array(count);
    },
    setLayout(next) {
      layout = next;
      cells = null;
      scanned = "";
    },
    setPictures(on) {
      if (on === pictures) return;
      pictures = on;
      // what was fetched is let go of either way: turned off there is nothing to hold it for, and
      // turned back on the cards in view ask again from where the camera now is
      reset();
      state.fill(State.Unknown); // and a card without one is told so again, as the field has forgotten it
      field.invalidate();
    },
    setPictureWidth(cssPx) {
      pictureWidth = cssPx;
      field.invalidate();
    },
    frame(now) {
      if (destroyed) return;
      if (count === 0 || layout === null) {
        visibleCount = 0;
        return;
      }
      if (field.sight) readSight(field.sight());
      else scan();
      uploadReady(now);
      tileFrame(now);
      if (now - lastSchedule >= scheduleEveryMs) schedule(now);
      else kick();
    },
    visible: () => ({ indexes: visibleIndexes, count: visibleCount }),
    forgetNode,
    nameOf(index) {
      if (index < 0 || index >= count) return null;
      return names.get(ids[index]) ?? null;
    },
    destroy() {
      destroyed = true;
      if (timer !== 0) window.clearTimeout(timer);
      timer = 0;
      window.clearTimeout(tileTimer);
      reset();
    },
  };
}
