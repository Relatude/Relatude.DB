import { useCallback, useContext, useEffect, useLayoutEffect, useMemo, useRef, useState } from "react";
import { IconArrowNarrowDown, IconArrowNarrowUp, IconCube3dSphere, IconFocusCentered, IconListDetails, IconMinus, IconPhoto, IconPhotoOff, IconPlus, IconRestore, IconRotate360 } from "@tabler/icons-react";
import { BareButton, FullscreenButton, MaximizeButton } from "./DatamodelGraph";
import type { PivotBase } from "./PivotView";
import { bytesOf, type PivotModel, type PivotProperty, type VisualGroup, type VisualRequest, type VisualResult } from "../server/query";
import { RunGroupContext, useLiveResult } from "../server/hooks";
import { formatCount, formatQuery } from "../format";
import { showConfirm } from "../dialogs";
import type { VisualDefinition } from "../queryTabs";
import { alwaysPicturesBelow, detailCssPx, pictureWidthAt, pictureWidthOf, pictureWidthShare, type RGBf } from "../visual/cardField";
import type { Bar, Row, Spread } from "../visual/layouts";
import { CardPicture, refitSeconds, type PictureContent, type PictureTheme } from "../visual/picture";
import { buildPalette, hashText, paletteSlot, palettes, parseCssColor, type PaletteColor, type RGB } from "../visual/palette";
import { shapeLabel, shapeMaskUrl, shapeSlotFor } from "../visual/shapes";
import { adminVisualSource, type VisualSource } from "../visual/visualSource";
import { subscribeNodePicture } from "../nodeMedia";
import { selectModeOf, type MarqueeMode, type Rect, type SelectMode } from "../selection";
import { marqueeModeClass, MarqueeBox, useMarqueeMode } from "../marquee";

/** A visual pivot before anyone has chosen anything: a grid of one colour, in the result's order. */
export const emptyVisual: VisualDefinition = { colorProperty: null, colorMode: "auto", shapeProperty: null, shapeMode: "auto", depthProperty: null, depthMode: "auto", depthGroupProperty: null, depthGroupMode: "auto", barProperty: null, barMode: "auto", sortProperty: null, sortDescending: false, legend: true, palette: palettes[0].id };

/** what a group stands for: a value of the property, the nodes without one, or the ones outside the groups kept */
type GroupKind = "value" | "none" | "other";

interface DecodedGroup extends VisualGroup {
  kind: GroupKind;
  /** the group's place in the palette (see paletteSlots); -1 for the two greys */
  ordinal: number;
  /** the silhouette this group's cards are cut out to when the picture is shaped by this property (see shapeSlotFor); 0 is the plain card */
  shape: number;
}

interface DecodedProperty {
  propertyId: string;
  name: string;
  groups: DecodedGroup[];
  /** the group of every card, an index into `groups` */
  assignment: Uint16Array;
}

/** The result with its byte arrays turned into typed arrays, done once per result. */
interface Decoded {
  count: number;
  total: number;
  ids: Int32Array;
  /** the cards as sorted by the sort property, as indexes into `ids`; null for the result's order */
  order: Int32Array | null;
  byProperty: Map<string, DecodedProperty>;
}

interface Theme extends PictureTheme {
  /** the blue the app is drawn in: the hue a palette that names none of its own takes */
  accent: RGB;
  none: RGB;
  other: RGB;
}

interface Tooltip {
  x: number;
  y: number;
  lines: string[];
}

/** no node open in a form: what a picture that opens nothing is given */
const noCards: readonly number[] = [];

const modeOptions = [
  { value: "auto", label: "auto" },
  { value: "values", label: "values" },
  { value: "ranges", label: "ranges" },
];
const paletteSize = 512; // above the server's cap of groups per property
/**
 * The two sliders that stretch a solid picture. The slider runs 0 to 100 and the scale it stands for
 * doubles every `scaleSteps` of it, so the middle is the shape the layout chose for itself and the
 * ends are a tenth and ten times it. A scale is stored rather than a position, so the sliders mean
 * the same thing whatever the range is set to later.
 */
const scaleSteps = 15;
const scaleToSlider = (scale: number) => Math.round(50 + scaleSteps * Math.log2(Math.max(0.05, scale)));
const sliderToScale = (at: number) => Math.round(Math.pow(2, (at - 50) / scaleSteps) * 100) / 100;
/** what the sliders set */
type Slid = Pick<VisualDefinition, "xScale" | "depthScale" | "pictureWidth">;
/** how long after the last nudge of a slider the picture is laid out again */
const slideSettleMs = 140;
/**
 * How thick a card can be, in cells of the grid, so 1 is as deep as a card is wide. The thinnest is
 * a card that still reads as a solid seen edge on; the thickest is a tower two cards deep, which is
 * as far as a picture can go before the near ones start hiding the ones behind them.
 */
const depthMin = 0.16;
const depthMax = 2;
/**
 * How many cards are enough to ask before the picture is drawn as solids. A card is six triangles
 * there rather than two, with a face to shade rather than a quad, so a set that the flat picture
 * carries comfortably can be several times the work - and the browser has no way back from a frame
 * it has already begun. Past this the question is put; the guard in cardField3d.ts then gives up
 * detail on its own if the frames still run long.
 */
const heavyCards = 250_000;
/**
 * The visual pivot: every node of the result on screen as a card, in a grid or stacked into bars by
 * a property, coloured by another. Pan by dragging, zoom with the wheel, click a card to open it -
 * ctrl-click adds another to the form, shift-click too (see selection.ts). With drag to select on,
 * the left button draws a rectangle instead and every card showing inside it opens (marquee.tsx);
 * the other buttons then move the picture.
 *
 * The picture is drawn by visual/picture.ts, which the CMS's chart is a view of too; this component
 * decides what it shows and has the controls round it. The server hands over the result as ids and a group index per card per property, a few
 * bytes a card, and everything from there on is a pass over typed arrays: a layout is a position per
 * card (visual/layouts.ts), a colouring is an index per card into a palette. Changing either uploads
 * the new arrays and the cards travel there themselves.
 *
 * Two things turn the picture into a picture of solids, and either alone will do it: a thickness
 * property, which says how deep each card is, and a depth grouping, which lays the cards in rows one
 * behind another - bars by one property across and rows by another into the distance, which is a bar
 * chart on two axes. Solids are seen through a camera that orbits (drag), slides (shift-drag, or the
 * right button) and closes in on what is under the pointer (the wheel).
 *
 * What is laid over the canvas in html - the bar labels, the tooltip, the legend - follows the
 * camera without going through React on every frame.
 */
export function VisualPivotView({
  base,
  definition,
  onChange,
  refreshToken = 0,
  showQuery = false,
  onOpen,
  onSelectMany,
  marquee = false,
  selected = noCards,
  allSelected = false,
  fullscreen,
  onToggleFullscreen,
  maximized = false,
  onToggleMaximized,
  head,
  source,
  simple = false,
}: {
  base: PivotBase;
  /** The definition as the page keeps it - null until this view has opened once for the type. */
  definition: VisualDefinition | null;
  onChange: (definition: VisualDefinition) => void;
  /** Changes when the page is asked to run again with nothing else changed. */
  refreshToken?: number;
  showQuery?: boolean;
  /**
   * A card was clicked: this node goes to the form beside the picture - on its own, toggled (ctrl),
   * or added (shift). By the INTERNAL id the card was drawn with, which is what the page selects by:
   * nothing is looked up to make a selection, and a guid is fetched only for what a form reads.
   * Without it a card opens nothing, and a click makes the card's colour group pulse instead.
   */
  onOpen?: (nodeId: number, mode: SelectMode) => void;
  /** A rectangle was drawn round some cards: these nodes become the selection, or are added to or taken out of it (see applyMarquee). */
  onSelectMany?: (ids: number[], mode: MarqueeMode) => void;
  /** Drag to select is on: the left button draws a rectangle round cards rather than moving the picture. */
  marquee?: boolean;
  /** The nodes the form has open, by internal id: the picture marks their cards, and stops when the form lets go. */
  selected?: readonly number[];
  /**
   * The selection is the whole result set (the page's Select all). Every card is then marked without
   * asking which node each one is: the picture knows a card's int id and the form knows a guid, and
   * pairing a million of them up to say what "all of them" already says would be the only cost in it.
   */
  allSelected?: boolean;
  /** Whether the row this picture is in - the facet rail with it - is filling the screen. */
  fullscreen: boolean;
  /** Fills the screen with that row, or hands it back; the page owns it, since the rail is not ours. */
  onToggleFullscreen: () => void;
  /** The same row filling the browser window instead of the screen (see useMaximized); the page owns it too. */
  maximized?: boolean;
  onToggleMaximized?: () => void;
  /**
   * What the result's own head would say, when the page has folded that head away and handed it here
   * instead: how many nodes were found, and the switch for the facet rail. Filling the screen with a
   * picture and then giving a line of it back to a heading is not what filling the screen is for, so
   * the page passes them down and they ride along with the picture's own controls.
   */
  head?: React.ReactNode;
  /** Where the picture's data comes from; absent is the admin UI's own commands for `base.storeId`. Keep it the same object from render to render. */
  source?: VisualSource;
  /**
   * The picture on its own, to be looked at rather than worked with - the facet page of a GraphQL
   * endpoint: the builder keeps the colour, the bars and the depth and drops the rest of its knobs,
   * and the query is never shown. Nothing selects cards there; a click opens what the page opens for one (onOpen).
   */
  simple?: boolean;
}) {
  const [model, setModel] = useState<PivotModel | null>(null);
  const [modelError, setModelError] = useState<string | null>(null);
  const def = definition ?? emptyVisual;
  const src = source ?? adminVisualSource(base.storeId);
  // read when the card media is made, which happens with the field rather than on every render
  const srcRef = useRef(src);
  srcRef.current = src;

  useEffect(() => {
    let cancelled = false;
    setModel(null);
    setModelError(null);
    src
      .pivotModel(base.typeId, base.propertyScope)
      .then((m) => !cancelled && setModel(m))
      .catch((e) => !cancelled && setModelError(e instanceof Error ? e.message : String(e)));
    return () => {
      cancelled = true;
    };
  }, [src, base.typeId, base.propertyScope]);

  const groupable = useMemo(() => model?.properties.filter((p) => p.groupable) ?? [], [model]);

  // the first time the view opens for a type it colours by the first property that can be grouped,
  // so there is a picture before anyone chooses; the choice is then the query's own
  useEffect(() => {
    if (model && definition === null) onChange({ ...emptyVisual, colorProperty: groupable[0]?.id ?? null });
  }, [model, definition, groupable, onChange]);

  const colorProperty = groupable.some((p) => p.id === def.colorProperty) ? def.colorProperty : null;
  const barProperty = groupable.some((p) => p.id === def.barProperty) ? def.barProperty : null;
  // read defensively: a definition saved before there were shapes has neither field
  const shapeProperty = groupable.some((p) => p.id === def.shapeProperty) ? def.shapeProperty! : null;
  const shapeMode = def.shapeMode ?? "auto";
  // and the same for the two depth channels, either of which makes the picture a solid one
  const depthProperty = groupable.some((p) => p.id === def.depthProperty) ? def.depthProperty! : null;
  const depthMode = def.depthMode ?? "auto";
  const rowProperty = groupable.some((p) => p.id === def.depthGroupProperty) ? def.depthGroupProperty! : null;
  const rowMode = def.depthGroupMode ?? "auto";
  const solidPicture = depthProperty !== null || rowProperty !== null;
  // The pictures on the cards, remembered once for each kind of picture: a flat field is a wall of
  // photographs and starts with them on, a field of solids is usually read as a shape and starts with
  // them off. Which of the two the switch writes follows which picture is on screen.
  const picturesOn = solidPicture ? def.solidPictures === true : def.pictures !== false;
  // only a picture of solids has anything to turn; the flat one is looked at square on
  const spinning = solidPicture && def.spin === true;
  // thickness and shape are folded away unless asked for, or unless one of them is being used
  const inUse = depthProperty !== null || shapeProperty !== null;
  const extras = inUse || def.extras === true;
  /**
   * The two stretches. What is laid out is the committed value, and what the thumb shows is the one
   * being dragged: a nudge of a slider re-lays every card and hands the whole picture to the card
   * field again, which at a million of them is not something to do sixty times a second, so the
   * commit waits for the hand to settle. The thumb follows it all the way regardless.
   */
  const [dragged, setDragged] = useState<Slid>({});
  const settle = useRef(0);
  const pending = useRef<Slid>({});
  const xScale = def.xScale ?? 1;
  const depthScale = def.depthScale ?? 1;
  const spread: Spread = { x: xScale, z: depthScale };

  // this one the picture follows as it is dragged, as nothing is laid out again for it
  const pictureWidth = pictureWidthOf(dragged.pictureWidth ?? def.pictureWidth);

  function slide(patch: Slid) {
    pending.current = { ...pending.current, ...patch };
    setDragged({ ...dragged, ...patch });
    window.clearTimeout(settle.current);
    settle.current = window.setTimeout(() => {
      const done = pending.current;
      pending.current = {};
      setDragged({});
      onChange({ ...def, ...done });
    }, slideSettleMs);
  }
  // sorting needs a single value per node with an order to it, which is what an indexed scalar is
  const sortable = useMemo(() => model?.properties.filter((p) => p.aggregatable) ?? [], [model]);
  // read defensively: a definition saved before there was a sort has neither field
  const sortProperty = sortable.some((p) => p.id === def.sortProperty) ? def.sortProperty! : null;
  const sortDescending = def.sortDescending === true;

  const request = useMemo<VisualRequest | null>(() => {
    if (model === null || definition === null) return null;
    const properties: { propertyId: string; mode: string }[] = [];
    const asked = new Set<string>();
    // one grouping per property however many channels it feeds: the answer is the same either way
    const ask = (id: string | null, mode: string) => {
      if (id === null || asked.has(id)) return;
      asked.add(id);
      properties.push({ propertyId: id, mode });
    };
    ask(colorProperty, def.colorMode);
    ask(shapeProperty, shapeMode);
    ask(depthProperty, depthMode);
    ask(rowProperty, rowMode);
    ask(barProperty, def.barMode);
    return {
      storeId: base.storeId,
      typeId: base.typeId,
      text: base.text,
      match: base.match,
      anyWord: base.anyWord,
      semanticRatio: base.semanticRatio,
      minimumSimilarity: base.minimumSimilarity,
      selections: base.selections,
      properties,
      sortBy: sortProperty,
      sortDescending,
    };
    // the token is not part of the request; a new object is how the runner is told to run again
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [model, definition === null, base, colorProperty, def.colorMode, shapeProperty, shapeMode, depthProperty, depthMode, rowProperty, rowMode, barProperty, def.barMode, sortProperty, sortDescending, refreshToken]);

  /**
   * The next picture is this same picture read again, and the camera is to be left alone.
   *
   * A change of the token is a REFRESH - somebody saved or deleted, and the page asked for the
   * result once more (QuerySection.refreshData). The cards that come back are a different set or
   * stand in different places, which normally fits the camera to them; but nobody moved the view,
   * they moved the data, and someone who zoomed into a card to edit it should still be looking at
   * that card once the write lands. Every other way of getting a new picture - another type,
   * another search, another grouping - is a different thing to look at, and is fitted as it was.
   */
  const keepCamera = useRef(false);
  const tokenSeen = useRef(refreshToken);
  useEffect(() => {
    if (tokenSeen.current === refreshToken) return; // the first render is not a refresh of anything
    tokenSeen.current = refreshToken;
    keepCamera.current = true;
  }, [refreshToken]);
  const { result, loading, error } = useLiveResult(request, src.visual, useContext(RunGroupContext)); // stopped with the Query tab it is in
  const decoded = useMemo(() => (result ? decode(result) : null), [result]);

  // ---- the picture ----

  const stageRef = useRef<HTMLDivElement>(null);
  const canvasesRef = useRef<HTMLDivElement>(null);
  const labelsRef = useRef<HTMLDivElement>(null);
  const rowLabelsRef = useRef<HTMLDivElement>(null);
  const picture = useRef<CardPicture | null>(null);
  const [glOk, setGlOk] = useState(true);
  const [theme, setTheme] = useState<Theme | null>(null);
  /** the bars and rows named over the picture */
  const [names, setNames] = useState<{ bars: Bar[]; rows: Row[] }>({ bars: [], rows: [] });
  const [tooltip, setTooltip] = useState<Tooltip | null>(null);
  /** the cards marked as open in the form, as indexes into the result; for the note over the picture */
  const [marks, setMarks] = useState<number[]>([]);
  /** the rectangle being drawn round cards, on the canvas, and how many it holds */
  const [marqueeRect, setMarqueeRect] = useState<Rect | null>(null);
  const [marqueeCount, setMarqueeCount] = useState(0);
  /** and what the keys held would do with them: it puts a plus or a minus on the pointer, and signs the count */
  const marqueeMode = useMarqueeMode(marquee);
  /** why the solids are being drawn more simply than they can be, or null when they are not */
  const [reduced, setReduced] = useState<"size" | "frames" | null>(null);
  // the stage exists once the model is known (nothing is rendered before), so the picture is made then
  const hasStage = model !== null && glOk;

  // what the picture tells of, read as it is now: the picture outlives the render that made it
  const told = useRef({ hover: (_card: number, _x: number, _y: number) => {}, click: (_card: number, _e: PointerEvent) => {}, select: (_ids: number[], _mode: MarqueeMode) => {}, fullscreen: () => {}, wayBack: () => {} });
  told.current = {
    hover: (i, x, y) => {
      if (i < 0 || !decoded) return setTooltip(null);
      const lines: string[] = [];
      const name = picture.current?.nameOf(i);
      if (name) lines.push(name);
      for (const p of [colorData, shapeData, depthData, rowData, barData]) {
        if (!p || lines.some((l) => l.startsWith(p.name + ": "))) continue;
        lines.push(p.name + ": " + p.groups[p.assignment[i]].label);
      }
      setTooltip({ x, y, lines });
    },
    click: (i, e) => {
      if (!decoded) return;
      // nothing to open a card in: its colour group shows where it is instead, as its legend entry would
      if (!onOpen) {
        if (colorData) picture.current?.pulseGroup(colorData.assignment[i]);
        return;
      }
      onOpen(decoded.ids[i], selectModeOf(e));
    },
    select: (ids, mode) => onSelectMany?.(ids, mode),
    fullscreen: onToggleFullscreen,
    wayBack: () => void offerTheWayBack(),
  };

  useLayoutEffect(() => {
    const stage = stageRef.current;
    if (!stage || !canvasesRef.current || !labelsRef.current || !rowLabelsRef.current) return;
    const t = readTheme(stage);
    setTheme(t);
    const p = new CardPicture({
      stage: canvasesRef.current,
      barNames: labelsRef.current,
      rowNames: rowLabelsRef.current,
      source: srcRef.current,
      theme: t,
      solid: solidPicture,
      pictures: picturesOn,
      pictureWidth,
      spin: spinning,
      onNames: (bars, rows) => setNames({ bars, rows }),
      onHover: (card, x, y) => told.current.hover(card, x, y),
      onClick: (card, e) => told.current.click(card, e),
      onRectangle: (rect, count) => {
        setMarqueeRect(rect);
        if (count >= 0) setMarqueeCount(count);
      },
      onSelect: (ids, mode) => told.current.select(ids, mode),
      onMarked: setMarks,
      onReduced: setReduced,
      onHopeless: () => told.current.wayBack(),
      onFullscreenKey: () => told.current.fullscreen(),
      onFailed: () => setGlOk(false),
    });
    picture.current = p;
    const mo = new MutationObserver(() => applyTheme());
    mo.observe(document.documentElement, { attributes: true, attributeFilter: ["data-theme"] });
    return () => {
      mo.disconnect();
      p.destroy();
      picture.current = null;
    };
    // eslint-disable-next-line react-hooks/exhaustive-deps -- lives with the stage; what changes after is told below
  }, [hasStage]);

  const applyTheme = useCallback(() => {
    if (!stageRef.current) return;
    const next = readTheme(stageRef.current);
    setTheme(next);
    picture.current?.setTheme(next);
  }, []);

  async function offerTheWayBack() {
    const answer = await showConfirm(
      "This machine cannot draw the solids smoothly",
      "The picture is already drawn as simply as it can be and the frames are still slow. Going back to the flat picture will make it answer again; fewer cards - a search, or a facet - would let the solids back.",
      { confirmLabel: "Back to the flat picture" },
    );
    if (answer.ok) onChange({ ...def, depthProperty: null });
  }

  // The quieter of the two brightnesses, which is all the switch does in the light theme: the page
  // there is white and stays white, so what gives way is the cards. In the dark theme the ground has
  // already gone black and the palette is left alone (buildPalette decides which of the two applies).
  const palette = useMemo(
    () => buildPalette(paletteSize, theme?.panel ?? [255, 255, 255], theme?.accent ?? [9, 96, 178], def.palette, def.bare === true),
    [theme, def.palette, def.bare],
  );

  useEffect(() => picture.current?.setSolid(solidPicture), [solidPicture]);
  useEffect(() => picture.current?.setSource(src), [src]);
  useEffect(() => picture.current?.setPictures(picturesOn), [picturesOn]);
  useEffect(() => picture.current?.setPictureWidth(pictureWidth), [pictureWidth]);
  useEffect(() => picture.current?.setSpin(spinning), [spinning]);
  useEffect(() => picture.current?.setMarquee(marquee), [marquee]);
  useEffect(() => picture.current?.setMarqueeMode(marqueeMode), [marqueeMode]);
  // the ground is a class on the stage rather than the page's theme, so the observer never sees it
  useEffect(() => applyTheme(), [def.bare, applyTheme]);
  // a file put on a node from the form beside this picture: only what is held of that node is of the old file
  useEffect(
    () =>
      subscribeNodePicture(({ storeId, nodeId }) => {
        if (storeId === base.storeId) picture.current?.forgetNode(nodeId);
      }),
    [base.storeId],
  );

  // What the picture is coloured and stacked by. When a picker changes, the answer for the new
  // property is a round trip away and the answer on hand has nothing for it - so until it arrives
  // the old grouping stays on screen. Without that the legend would vanish for the wait, the canvas
  // widen into its place, the cards fall back to one colour and the grid be re-laid for the wider
  // canvas, and the picture would jump twice for a change that moves nothing at all.
  const colorNow = decoded && colorProperty ? (decoded.byProperty.get(colorProperty) ?? null) : null;
  const barNow = decoded && barProperty ? (decoded.byProperty.get(barProperty) ?? null) : null;
  const shapeNow = decoded && shapeProperty ? (decoded.byProperty.get(shapeProperty) ?? null) : null;
  const depthNow = decoded && depthProperty ? (decoded.byProperty.get(depthProperty) ?? null) : null;
  const rowNow = decoded && rowProperty ? (decoded.byProperty.get(rowProperty) ?? null) : null;
  const lastColor = useRef<DecodedProperty | null>(null);
  const lastBar = useRef<DecodedProperty | null>(null);
  const lastShape = useRef<DecodedProperty | null>(null);
  const lastDepth = useRef<DecodedProperty | null>(null);
  const lastRow = useRef<DecodedProperty | null>(null);
  const colorData = colorNow ?? (colorProperty !== null ? lastColor.current : null);
  const barData = barNow ?? (barProperty !== null ? lastBar.current : null);
  const shapeData = shapeNow ?? (shapeProperty !== null ? lastShape.current : null);
  const depthData = depthNow ?? (depthProperty !== null ? lastDepth.current : null);
  const rowData = rowNow ?? (rowProperty !== null ? lastRow.current : null);
  lastColor.current = colorData;
  lastBar.current = barData;
  lastShape.current = shapeData;
  lastDepth.current = depthData;
  lastRow.current = rowData;

  useEffect(() => {
    if (!picture.current || !decoded || !theme) return;
    const content: PictureContent = {
      ids: decoded.ids,
      order: decoded.order,
      bars: barData,
      rows: rowData,
      colour: colorData,
      colours: paletteBytes(colorData, palette, theme),
      shapes: shapeData ? cardShapes(shapeData, decoded.count) : null,
      depths: solidPicture && depthData ? cardDepths(depthData, decoded.count, depthScale) : null,
      spread,
    };
    picture.current.show(content, keepCamera.current);
    keepCamera.current = false; // spent: the next picture is fitted unless something says otherwise
    // eslint-disable-next-line react-hooks/exhaustive-deps -- the spread is its two scales
  }, [decoded, colorData, barData, shapeData, depthData, rowData, theme, palette, xScale, depthScale, solidPicture]);

  // the form's selection changed - a node let go of, the form closed: the marks follow it
  useEffect(() => picture.current?.setSelected(allSelected ? "all" : selected), [selected, allSelected, hasStage]);

  if (modelError) return <div className="query-error">{modelError}</div>;
  if (!model) return null;
  const colorInfo = groupable.find((p) => p.id === colorProperty);
  const barInfo = groupable.find((p) => p.id === barProperty);
  const shapeInfo = groupable.find((p) => p.id === shapeProperty);
  const depthInfo = groupable.find((p) => p.id === depthProperty);
  const rowInfo = groupable.find((p) => p.id === rowProperty);

  /**
   * Turning either depth channel on is what turns the picture into a picture of solids, and that is
   * several times the work of the flat one - so past a certain number of cards it is asked for
   * rather than done. A machine has no way back out of a frame it has begun, and the browser would
   * be the thing that stopped answering, so these are the two choices in the builder that are put as
   * a question.
   */
  async function chooseDepth(field: "depthProperty" | "depthGroupProperty", id: string | null) {
    const cards = decoded?.count ?? 0;
    if (id !== null && !solidPicture && cards > heavyCards) {
      const answer = await showConfirm(
        "Draw " + formatCount(cards) + " cards as solids?",
        "Every card becomes a solid with sides of its own, which is several times the work of the flat picture. On a machine without much of a graphics card this one may be slow to answer, or stop answering for a while. The picture gives up detail on its own if the frames run long.",
        { confirmLabel: "Show the solids" },
      );
      if (!answer.ok) return;
    }
    onChange({ ...def, [field]: id });
  }
  /** One of the two stretches: a slider whose middle is the shape the layout chose for itself. */
  const stretch = (label: string, title: string, committed: number, dragging: number | undefined, onSlide: (scale: number) => void) => {
    const scale = dragging ?? committed;
    return (
      <span className="visual-stretch" title={title}>
        <span className="visual-stretch-label">{label}</span>
        <input type="range" min={0} max={100} step={1} value={scaleToSlider(scale)} onChange={(e) => onSlide(sliderToScale(Number(e.target.value)))} />
        <span className="visual-stretch-value">{scale.toFixed(2)}×</span>
      </span>
    );
  };

  const propertySelect = (value: string | null, none: string, title: string, onPick: (id: string | null) => void) => (
    <select className="select" value={value ?? ""} title={title} onChange={(e) => onPick(e.target.value || null)}>
      <option value="">{none}</option>
      {groupable.map((p) => (
        <option key={p.id} value={p.id}>
          {p.name}
          {p.declaredBy ? " (" + p.declaredBy + ")" : ""}
        </option>
      ))}
    </select>
  );
  const modeSelect = (property: PivotProperty | undefined, value: string, onPick: (mode: string) => void) =>
    property && hasModes(property) && !simple ? (
      <select className="select" value={value} title="How the values are grouped: one group per value, or ranges of them" onChange={(e) => onPick(e.target.value)}>
        {modeOptions.map((m) => (
          <option key={m.value} value={m.value}>
            {m.label}
          </option>
        ))}
      </select>
    ) : null;
  return (
    <div className="visual">
      <div className="pivot-builder">
        <div className="pivot-builder-row">
          <span className="pivot-builder-label">Colour by</span>
          <span className="pivot-chip">
            {propertySelect(colorProperty, "(one colour)", "The property whose values colour the cards", (id) => onChange({ ...def, colorProperty: id }))}
            {modeSelect(colorInfo, def.colorMode, (mode) => onChange({ ...def, colorMode: mode }))}
            <select className="select" value={def.palette ?? palettes[0].id} title="The colours the cards are painted with" onChange={(e) => onChange({ ...def, palette: e.target.value })}>
              {palettes.map((p) => (
                <option key={p.id} value={p.id}>
                  {p.name}
                </option>
              ))}
            </select>
          </span>
          <span className="pivot-builder-label visual-label-2">Bars by</span>
          <span className="pivot-chip">
            {propertySelect(barProperty, "(grid)", "The property whose values the cards are stacked into bars by; without one they form a grid", (id) => onChange({ ...def, barProperty: id }))}
            {modeSelect(barInfo, def.barMode, (mode) => onChange({ ...def, barMode: mode }))}
          </span>
          {/* the one channel that turns the picture into a picture of solids, marked with the same
              cube the datamodel graph marks its own three-dimensional view with */}
          <span className="pivot-builder-label visual-label-2 with-icon">
            <IconCube3dSphere size={13} stroke={1.8} /> 3D Depth
          </span>
          <span className="pivot-chip">
            {propertySelect(
              rowProperty,
              "(one row)",
              "The property whose values lay the cards in rows one behind another, into the distance — a second axis for the bars; choosing one draws the picture as solids you can turn",
              (id) => chooseDepth("depthGroupProperty", id),
            )}
            {modeSelect(rowInfo, rowMode, (mode) => onChange({ ...def, depthGroupMode: mode }))}
          </span>
          {!simple && <span className="pivot-builder-label visual-label-2">Sort by</span>}
          {!simple && <span className="pivot-chip">
            <select
              className="select"
              value={sortProperty ?? ""}
              title="The property the cards are laid in the order of: along the grid, and up each bar; without one they keep the order the search found them in"
              onChange={(e) => onChange({ ...def, sortProperty: e.target.value || null })}
            >
              <option value="">(result order)</option>
              {sortable.map((p) => (
                <option key={p.id} value={p.id}>
                  {p.name}
                  {p.declaredBy ? " (" + p.declaredBy + ")" : ""}
                </option>
              ))}
            </select>
            {sortProperty && (
              <button
                className="icon-button"
                title={sortDescending ? "Largest first — click for smallest first" : "Smallest first — click for largest first"}
                onClick={() => onChange({ ...def, sortDescending: !sortDescending })}
              >
                {sortDescending ? <IconArrowNarrowDown size={14} stroke={2} /> : <IconArrowNarrowUp size={14} stroke={2} />}
              </button>
            )}
          </span>}
          {/* The two channels the picture can do without: how thick a card is, and what it is cut out
              to. They are folded away behind the plus at the end of the line, and unfolded when one
              of them is in use - a picture whose cards are hearts has to say somewhere why. */}
          {extras && !simple && (
            <>
              <span className="pivot-builder-label visual-label-2">Thickness</span>
              <span className="pivot-chip">
                {propertySelect(depthProperty, "(all alike)", "The property whose values give the cards their thickness; choosing one draws the picture as solids you can turn", (id) => chooseDepth("depthProperty", id))}
                {modeSelect(depthInfo, depthMode, (mode) => onChange({ ...def, depthMode: mode }))}
              </span>
              <span className="pivot-builder-label visual-label-2">Shape by</span>
              <span className="pivot-chip">
                {propertySelect(shapeProperty, "(one shape)", "The property whose values give the cards their shapes; without one every card is a square", (id) => onChange({ ...def, shapeProperty: id }))}
                {modeSelect(shapeInfo, shapeMode, (mode) => onChange({ ...def, shapeMode: mode }))}
              </span>
            </>
          )}
          {/* only in a picture of solids: there is nothing to stretch in a flat one, which is fitted
              to the panel it is drawn in */}
          {solidPicture && !simple && (
            <>
              <span className="pivot-builder-label visual-label-2">Stretch</span>
              <span className="pivot-chip">
                {stretch("Across", "How far the picture reaches across: wider bars, standing lower", xScale, dragged.xScale, (v) => slide({ xScale: v }))}
                {stretch("Deep", "How far the picture reaches back: more floor between the rows, and thicker cards", depthScale, dragged.depthScale, (v) => slide({ depthScale: v }))}
              </span>
            </>
          )}
          {/* a set smaller than this shows them at any size */}
          {picturesOn && !simple && (decoded?.count ?? 0) >= alwaysPicturesBelow && (
            <>
              <span className="pivot-builder-label visual-label-2">Pictures</span>
              <span className="pivot-chip">
                <span className="visual-stretch" title={"How wide a card is on the screen before it shows its picture: further left, more of them do. Double-click for the usual " + detailCssPx + " pixels"}>
                  <span className="visual-stretch-label">From</span>
                  <input
                    type="range"
                    min={0}
                    max={100}
                    step={1}
                    aria-label="How wide a card is before it shows its picture"
                    aria-valuetext={pictureWidth + " pixels"}
                    value={Math.round(pictureWidthShare(pictureWidth) * 100)}
                    onChange={(e) => slide({ pictureWidth: pictureWidthAt(Number(e.target.value) / 100) })}
                    onDoubleClick={() => slide({ pictureWidth: detailCssPx })}
                  />
                  <span className="visual-stretch-value">{pictureWidth} px</span>
                </span>
              </span>
            </>
          )}
          <div className="pivot-options">
            {head}
            {/* forced open while one of them is in use, so it cannot be folded away and forgotten */}
            {!simple && (
              <button
                className={"icon-button" + (extras ? " active" : "")}
                disabled={inUse}
                title={inUse ? "Thickness and shape are in use, so they stay on show" : extras ? "Hide thickness and shape" : "Show thickness and shape"}
                onClick={() => onChange({ ...def, extras: !extras })}
              >
                {extras ? <IconMinus size={16} stroke={1.9} /> : <IconPlus size={16} stroke={1.9} />}
              </button>
            )}
            <button className="icon-button" title="Fit the whole picture in view (or double-click it)" onClick={() => picture.current?.fit(refitSeconds)}>
              <IconFocusCentered size={16} stroke={1.9} />
            </button>
            {solidPicture && (
              <button className="icon-button" title="Back to the angle the picture opened at" onClick={() => picture.current?.home(refitSeconds)}>
                <IconRestore size={16} stroke={1.9} />
              </button>
            )}
            {solidPicture && (
              <button
                className={"icon-button" + (spinning ? " active" : "")}
                aria-pressed={spinning}
                title={spinning ? "Stop the slow turn" : "Turn the picture slowly, on its own"}
                onClick={() => onChange({ ...def, spin: !spinning })}
              >
                <IconRotate360 size={16} stroke={1.9} />
              </button>
            )}
            <button
              className={"icon-button" + (picturesOn ? " active" : "")}
              title={
                picturesOn
                  ? "Hide the pictures: the cards stay plain blocks of colour however far you close in" + (solidPicture ? " (remembered for the picture of solids)" : " (remembered for the flat picture)")
                  : "Show the pictures: a card close enough to be read gets its own, or a placeholder with its name" + (solidPicture ? " (remembered for the picture of solids)" : " (remembered for the flat picture)")
              }
              onClick={() => onChange(solidPicture ? { ...def, solidPictures: !picturesOn } : { ...def, pictures: !picturesOn })}
            >
              {picturesOn ? <IconPhoto size={16} stroke={1.9} /> : <IconPhotoOff size={16} stroke={1.9} />}
            </button>
            {!simple && (
              <BareButton
                on={def.bare === true}
                onToggle={() => onChange({ ...def, bare: def.bare !== true })}
                what="picture"
                offTitle="Quieten the picture — a black ground in the dark theme, deeper cards in the light one"
              />
            )}
            <button className={"icon-button" + (def.legend ? " active" : "")} title={def.legend ? "Hide the legend" : "Show the legend"} onClick={() => onChange({ ...def, legend: !def.legend })}>
              <IconListDetails size={16} stroke={1.9} />
            </button>
            {onToggleMaximized && <MaximizeButton on={maximized} onToggle={onToggleMaximized} what="picture" />}
            <FullscreenButton on={fullscreen} onToggle={onToggleFullscreen} what="picture" />
          </div>
        </div>
      </div>

      {showQuery && result && <div className="query-string">{formatQuery(result.query)}</div>}
      {error && <div className="query-error">{error}</div>}

      {/* No line of its own between the controls and the picture: what was found is on the result's
          own head above, and how to turn the picture is something the picture teaches by being
          dragged. Both were costing the canvas height it is better off keeping. */}
      <div className={"visual-stage" + (def.bare === true ? " bare" : "")} ref={stageRef}>
        <div className={"visual-canvas" + (marquee ? " marquee" + marqueeModeClass(marqueeMode) : "")}>
          {glOk ? (
            <div className="visual-canvases" ref={canvasesRef} />
          ) : (
            <div className="query-empty">This browser has no WebGL 2, which the picture is drawn with.</div>
          )}
          <div className={"visual-labels" + (solidPicture ? " outlined" : "")} ref={labelsRef}>
            {barData && names.bars.map((bar) => nameOver("visual-label", barData.groups[bar.group], bar))}
          </div>
          <div className={"visual-labels" + (solidPicture ? " outlined" : "")} ref={rowLabelsRef}>
            {rowData && names.rows.map((row) => nameOver("visual-row-label", rowData.groups[row.group], row))}
          </div>
          {tooltip && tooltip.lines.length > 0 && (
            <div className="visual-tooltip" style={{ transform: `translate(${tooltip.x + 14}px, ${tooltip.y + 14}px)` }}>
              {tooltip.lines.map((line) => (
                <div key={line}>{line}</div>
              ))}
            </div>
          )}
          {marqueeRect && <MarqueeBox rect={marqueeRect} count={marqueeCount} mode={marqueeMode} />}
          {decoded && decoded.count === 0 && !loading && <div className="visual-empty">Nothing matched.</div>}
          {/* the one thing the head above still had to say, moved onto the picture itself */}
          {loading && <span className="visual-loading-note">{decoded ? "updating…" : "loading the cards…"}</span>}
          {decoded && decoded.count < decoded.total && (
            <span className="visual-count-note" title={"The picture holds the first " + formatCount(decoded.count) + " of " + formatCount(decoded.total) + " nodes; narrow the set to see the rest."}>
              first {formatCount(decoded.count)} of {formatCount(decoded.total)}
            </span>
          )}
          {marks.length === 1 && <span className="visual-selected-note">card {formatCount(marks[0] + 1)} open</span>}
          {marks.length > 1 && <span className="visual-selected-note">{formatCount(marks.length)} cards open</span>}
          {reduced && (
            <span
              className="visual-detail-note"
              title={
                reduced === "size"
                  ? "There are enough cards here that they are drawn as plain boxes with a shaded edge rather than as the shapes cut out and extruded. A smaller set - a search, or a facet - gets those back."
                  : "The frames were running long, so the solids are drawn more simply. A smaller set, or a closer view, takes the detail back."
              }
            >
              drawn simply
            </span>
          )}
        </div>
        {def.legend && theme && (colorData || shapeData || depthData) && (
          <div className="visual-legend">
            {colorData && (
              <>
                <div className="visual-legend-head">{colorData.name}</div>
                {colorData.groups.map((g, i) => (
                  <button className="visual-legend-item" key={"colour" + i} title={groupTitle(g)} onClick={() => picture.current?.pulseGroup(i)}>
                    {/* the swatch carries the shape as well when the picture is shaped by the same property, so one row says all of it */}
                    <span className={"visual-swatch" + (shapeData?.propertyId === colorData.propertyId ? " shaped" : "")} style={{ background: swatchCss(g, palette, theme), ...maskOf(shapeData?.propertyId === colorData.propertyId ? g.shape : null) }} />
                    {depthData?.propertyId === colorData.propertyId && depthBar(depthData, i)}
                    <span className="visual-legend-label">{g.label}</span>
                    <span className="visual-legend-count">{formatCount(g.count)}</span>
                  </button>
                ))}
              </>
            )}
            {shapeData && shapeData.propertyId !== colorData?.propertyId && (
              <>
                <div className="visual-legend-head">{shapeData.name}</div>
                {shapeData.groups.map((g, i) => (
                  <button className="visual-legend-item" key={"shape" + i} title={groupTitle(g) + " \u2014 " + shapeLabel(g.shape).toLowerCase()} onClick={() => picture.current?.pulseShape(g.shape)}>
                    <span className="visual-swatch shaped" style={maskOf(g.shape)} />
                    {depthData?.propertyId === shapeData.propertyId && depthBar(depthData, i)}
                    <span className="visual-legend-label">{g.label}</span>
                    <span className="visual-legend-count">{formatCount(g.count)}</span>
                  </button>
                ))}
              </>
            )}
            {/* depth on a property of its own: the rows say how thick, and nothing else - a thickness
                is not a colour or a silhouette, so there is no swatch to blink and nothing to click */}
            {depthData && depthData.propertyId !== colorData?.propertyId && depthData.propertyId !== shapeData?.propertyId && (
              <>
                <div className="visual-legend-head">{depthData.name}</div>
                {depthData.groups.map((g, i) => (
                  <span className="visual-legend-item static" key={"depth" + i} title={groupTitle(g)}>
                    {depthBar(depthData, i)}
                    <span className="visual-legend-label">{g.label}</span>
                    <span className="visual-legend-count">{formatCount(g.count)}</span>
                  </span>
                ))}
              </>
            )}
          </div>
        )}
      </div>
    </div>
  );
}

/**
 * How thick each group's cards are: the value groups run from the thinnest to the deepest in the
 * order the server sent them, which for ranges of a number or a date is ascending, so a deeper card
 * is a larger value. The nodes with no value, and the ones outside the groups kept, stay as thin as
 * a card gets - the same thing a plain card says in the flat picture.
 */
function cardDepths(property: DecodedProperty, count: number, scale: number): Float32Array {
  const groups = property.groups;
  const rank = new Int32Array(groups.length).fill(-1);
  let ranks = 0;
  for (let g = 0; g < groups.length; g++) if (groups[g].kind === "value") rank[g] = ranks++;
  const byGroup = new Float32Array(groups.length);
  for (let g = 0; g < groups.length; g++) {
    const low = depthMin * scale;
    const high = depthMax * scale;
    if (rank[g] < 0) byGroup[g] = low;
    // one value on its own has no scale to be read against, so it takes the middle of the range
    else byGroup[g] = ranks <= 1 ? (low + high) / 2 : low + (high - low) * (rank[g] / (ranks - 1));
  }
  const out = new Float32Array(count);
  for (let i = 0; i < count; i++) out[i] = byGroup[property.assignment[i]];
  return out;
}

/** The legend's picture of a thickness: how far up the range this group's cards stand. */
function depthBar(property: DecodedProperty, group: number): React.ReactNode {
  const groups = property.groups;
  let ranks = 0;
  let rank = -1;
  for (let g = 0; g < groups.length; g++) {
    if (groups[g].kind !== "value") continue;
    if (g === group) rank = ranks;
    ranks++;
  }
  const share = rank < 0 ? 0 : ranks <= 1 ? 0.5 : rank / (ranks - 1);
  return (
    <span className="visual-depth" style={{ ["--depth" as string]: (0.12 + 0.88 * share).toFixed(3) }}>
      <i />
    </span>
  );
}

/** The name of a bar or a row, which the picture places. */
function nameOver(className: string, group: DecodedGroup | undefined, of: { group: number; count: number }) {
  if (!group) return null;
  return (
    <div className={className} key={of.group} style={{ visibility: "hidden" }} title={group.label + " · " + formatCount(of.count)}>
      <span className="visual-label-name">{group.label}</span>
      <span className="visual-label-count">{formatCount(of.count)}</span>
    </div>
  );
}

/** Numbers, dates and durations can be grouped by ranges as well as by value. */
function hasModes(property: PivotProperty): boolean {
  return property.numeric || property.isDate || property.type === "TimeSpan";
}

function decode(result: VisualResult): Decoded {
  const idBytes = bytesOf(result.ids);
  const ids = new Int32Array(idBytes.buffer, idBytes.byteOffset, result.count);
  let order: Int32Array | null = null;
  if (result.order) {
    const orderBytes = bytesOf(result.order);
    if (orderBytes.length === result.count * 4) order = new Int32Array(orderBytes.buffer, orderBytes.byteOffset, result.count);
  }
  const byProperty = new Map<string, DecodedProperty>();
  for (const p of result.properties) {
    const bytes = bytesOf(p.assignment);
    const assignment = new Uint16Array(bytes.buffer, bytes.byteOffset, result.count);
    const groups: DecodedGroup[] = p.groups.map((g) => ({
      ...g,
      kind: g.value === null && g.value2 === null ? "none" : "value",
      ordinal: -1,
      shape: 0,
    }));
    paletteSlots(groups);
    shapeSlots(groups);
    if (p.unassigned > 0) {
      // the cards outside the groups kept become one group of their own, so every card has a place
      const other = groups.length;
      groups.push({ label: "(other)", value: null, value2: null, count: p.unassigned, kind: "other", ordinal: -1, shape: 0 });
      for (let i = 0; i < assignment.length; i++) if (assignment[i] === 0xffff) assignment[i] = other;
    }
    byProperty.set(p.propertyId, { propertyId: p.propertyId, name: p.name, groups, assignment });
  }
  return { count: result.count, total: result.total, ids, order, byProperty };
}

/**
 * Which colour of the palette each value group gets. The slot is hashed from the value itself rather
 * than counted off the list, so a value keeps its colour when the picture is narrowed to fewer
 * groups - the brand that was blue stays blue with the others filtered out - and two values that
 * hash to the same slot are moved apart by probing, which only shifts colours when a property has
 * a great many values.
 */
function paletteSlots(groups: DecodedGroup[]) {
  const taken = new Set<number>();
  for (const g of groups) {
    if (g.kind !== "value") continue;
    g.ordinal = paletteSlot(groupKey(g), taken, paletteSize);
  }
}

/** What a group is hashed by: its value, which is the same string in every view that shows it. */
function groupKey(g: DecodedGroup): string {
  return (g.value ?? "") + "|" + (g.value2 ?? "");
}

/**
 * Which silhouette each value gets when the picture is shaped by this property. Hashed from the
 * value like the colour is, and for the same reason - a value keeps its shape when the picture is
 * narrowed - but handed out through shapeSlotFor, which gives out whole shapes before it starts
 * turning and shrinking them. The nodes with no value, and the ones outside the groups kept, stay
 * plain cards: the plain card is what "nothing to say here" looks like.
 */
function shapeSlots(groups: DecodedGroup[]) {
  const taken = new Set<number>();
  for (const g of groups) {
    if (g.kind !== "value") continue;
    g.shape = shapeSlotFor(hashText(groupKey(g)), taken);
    taken.add(g.shape);
  }
}

function groupColor(g: DecodedGroup, palette: PaletteColor[], theme: Theme): [number, number, number] {
  if (g.kind === "none") return theme.none;
  if (g.kind === "other") return theme.other;
  return palette[g.ordinal % palette.length].rgb;
}

function swatchCss(g: DecodedGroup, palette: PaletteColor[], theme: Theme): string {
  const [r, gg, b] = groupColor(g, palette, theme);
  return `rgb(${r} ${gg} ${b})`;
}

function groupTitle(g: DecodedGroup): string {
  const what = g.kind === "other" ? "The values with fewer nodes than the groups kept" : g.kind === "none" ? "The nodes without a value" : g.label;
  return what + " — click to see where these cards are";
}

/** The legend's swatch wears the silhouette as a mask, so it is the shape its cards are cut out to, in whatever colour the swatch is painted. */
function maskOf(slot: number | null): React.CSSProperties {
  if (slot === null) return {};
  const url = `url("${shapeMaskUrl(slot)}")`;
  return { maskImage: url, WebkitMaskImage: url };
}

/** The silhouette of every card: its group's, looked up through a table of the groups' own. */
function cardShapes(property: DecodedProperty, count: number): Uint16Array {
  const byGroup = new Uint16Array(property.groups.length);
  property.groups.forEach((g, i) => (byGroup[i] = g.shape));
  const shapes = new Uint16Array(count);
  for (let i = 0; i < count; i++) shapes[i] = byGroup[property.assignment[i]];
  return shapes;
}

/** The palette texture: rgba bytes per group of the colour property, or one colour when there is none. */
function paletteBytes(property: DecodedProperty | null, palette: PaletteColor[], theme: Theme): Uint8Array {
  if (!property) {
    const [r, g, b] = palette[0].rgb;
    return new Uint8Array([r, g, b, 255]);
  }
  const bytes = new Uint8Array(property.groups.length * 4);
  property.groups.forEach((g, i) => {
    const [r, gg, b] = groupColor(g, palette, theme);
    bytes[i * 4] = r;
    bytes[i * 4 + 1] = gg;
    bytes[i * 4 + 2] = b;
    bytes[i * 4 + 3] = 255;
  });
  return bytes;
}

/** The page's colours, read from the stylesheet so the picture follows the theme. */
function readTheme(el: HTMLElement): Theme {
  const cs = getComputedStyle(el);
  const v = (name: string, fallback: string) => cs.getPropertyValue(name).trim() || fallback;
  // the ground the picture is drawn on, which is the panel until a switch takes it to the far end of
  // the theme (--stage, app.css): the canvas is cleared with it and the names are read against it
  const panel = parseCssColor(v("--stage", v("--panel", "#ffffff")));
  const text = parseCssColor(v("--text", "#1d1c1a"));
  const accent = parseCssColor(v("--accent", "#0960b2"));
  const faint = parseCssColor(v("--text-faint", "#a6a39d"));
  const border = parseCssColor(v("--border", "#c6c1b9"));
  const f = (c: RGB): RGBf => [c[0] / 255, c[1] / 255, c[2] / 255];
  return {
    panel,
    accent,
    clear: f(panel),
    // the selected cards' mark: a red of its own rather than the accent, which is what the cards
    // themselves are very often painted in (--select-mark, app.css)
    outline: f(parseCssColor(v("--select-mark", "#d93025"))),
    ink: f(text),
    // the nodes without a value, and the ones outside the groups kept: two greys the palette does not use
    none: faint,
    other: border,
  };
}
