import { useEffect, useMemo, useRef, useState } from "react";
import { modelIcon } from "../TypeIcon";
import { IconArrowsMaximize, IconArrowsShuffle, IconFileTypeSvg, IconHandStop, IconViewportNarrow, IconViewportWide, IconZoomIn, IconZoomOut } from "@tabler/icons-react";
import { saveSvg } from "../../svgExport";
import { FullscreenButton } from "../DatamodelGraph";
import { indexMarks } from "../DatamodelIcons";
import type { EditorContext, Selection } from "../DatamodelEditors";
import { layouts, spacings, type EdgeKind, type LayoutMode } from "./layouts";
import { buildDiagram, edgeKinds, type Box } from "./model";
import { createDiagramPicture, type Content, type DiagramPicture, type PictureEvents } from "./picture";
import { readKinds, readLayout, readLines, readPanMode, readPositions, readSpacing, writeKinds, writeLayout, writeLines, writePanMode, writePositions, writeSpacing } from "./storage";
import { diagramSvg, markStroke } from "./svg";

interface Props {
  ctx: EditorContext;
  visibleTypes: Set<string>;
  ghostTypes: Set<string>;
  selection: Selection | null;
  query: string;
  storeId: string;
}

/**
 * The model as boxes and lines, arranged by one of four published methods (see ./layouts) and joined
 * by right-angled lines that go round the boxes rather than through them (see ./router), both worked
 * out in a worker (see ./arrange).
 * Everything can then be moved by hand: a box is dragged and stays where it was put, a line is
 * pushed sideways piece by piece, both per database and per arrangement, until "Arrange again".
 * The drawing itself is ./picture, in WebGL and out of React: what is kept here is what it is told to
 * draw and what comes of a gesture, never a frame of one.
 */
export function DatamodelDiagram({ ctx, visibleTypes, ghostTypes, selection, query, storeId }: Props) {
  const [layout, setLayout] = useState<LayoutMode>(() => readLayout(storeId));
  const [positions, setPositions] = useState(() => readPositions(storeId, layout));
  // how much room the arrangement leaves round the boxes, as a step of `spacings`
  const [spacing, setSpacing] = useState(() => readSpacing(storeId));
  // which kinds of line are drawn at all
  const [kinds, setKinds] = useState(() => readKinds(storeId));
  // lines a hand has moved, by edge id: drawn as they are for as long as they still fit the boxes
  const [lines, setLines] = useState(() => readLines(storeId, layout));
  // types whose box shows every property rather than the first few
  const [openBoxes, setOpenBoxes] = useState<Set<string>>(new Set());
  // the types picked out to be moved together, by id: a picture of this model rather than a
  // preference, so it is not remembered anywhere
  const [picked, setPicked] = useState<Set<string>>(new Set());
  // whether dragging the background pans the drawing or draws a square round boxes to pick them
  const [panMode, setPanMode] = useState(readPanMode);
  // counts rearrangements, which the view follows
  const [rearranged, setRearranged] = useState(0);
  const [fullscreen, setFullscreen] = useState(false);
  const [working, setWorking] = useState(false);
  const [glOk, setGlOk] = useState(true);
  const viewRef = useRef<HTMLDivElement>(null);
  const canvasRef = useRef<HTMLCanvasElement>(null);
  const bandRef = useRef<HTMLDivElement>(null);
  const marksRef = useRef<HTMLSpanElement>(null);
  const picture = useRef<DiagramPicture | null>(null);
  const marks = useRef<Record<string, string>>({});

  // the model, not the whole editor context: the node counts in it change on their own, and neither
  // the boxes nor the arrangement have anything to do with them
  // eslint-disable-next-line react-hooks/exhaustive-deps
  const { boxes, edges } = useMemo(() => buildDiagram(ctx, visibleTypes, ghostTypes, openBoxes, kinds), [ctx.model, ctx.baseTypeId, visibleTypes, ghostTypes, openBoxes, kinds]);
  const icon = useMemo(() => {
    const known = new Map<string, string | null>();
    return (typeId: string) => {
      let i = known.get(typeId);
      if (i === undefined) known.set(typeId, (i = modelIcon(ctx.model, typeId)));
      return i;
    };
  }, [ctx.model]);

  const selectedType = selection?.kind === "type" ? selection.id : selection?.kind === "property" ? selection.typeId : null;
  const selectedRelation = selection?.kind === "relation" ? selection.id : null;
  const selectedProperty = selection?.kind === "property" ? selection.id : null;
  const q = query.trim().toLowerCase();
  const content = useMemo<Content>(
    () => ({
      boxes,
      edges,
      layout,
      spacing,
      positions,
      lines,
      open: openBoxes,
      color: (box: Box) => ctx.colors.get(box.type.DatamodelSourceId) ?? "#888",
      icon,
      picked,
      selectedType,
      selectedProperty,
      selectedRelation,
      query: q,
      panMode,
      rearranged,
    }),
    [boxes, edges, layout, spacing, positions, lines, openBoxes, ctx.colors, icon, picked, selectedType, selectedProperty, selectedRelation, q, panMode, rearranged],
  );

  // the picture lives as long as the view, and what it calls is this render's
  const events = useRef<PictureEvents>(null!);
  events.current = {
    select: ctx.select,
    pick: setPicked,
    moved: (places) => setPositions((prev) => ({ ...prev, ...places })),
    line: (id, points) =>
      setLines((prev) => {
        const next = { ...prev };
        if (points) next[id] = points;
        else delete next[id];
        return next;
      }),
    toggle: toggleBox,
    working: setWorking,
  };
  useEffect(() => {
    const drawn = [...marksRef.current!.children];
    marks.current = Object.fromEntries(indexMarks.map((m, i) => [m.key, drawn[i].outerHTML]));
    const p = createDiagramPicture(canvasRef.current!, bandRef.current!, marks.current, {
      select: (s) => events.current.select(s),
      pick: (ids) => events.current.pick(ids),
      moved: (places) => events.current.moved(places),
      line: (id, points) => events.current.line(id, points),
      toggle: (id) => events.current.toggle(id),
      working: (on) => events.current.working(on),
    });
    setGlOk(p !== null);
    picture.current = p;
    return () => {
      picture.current = null;
      p?.dispose();
    };
  }, []);
  useEffect(() => picture.current?.show(content), [content]);

  // ---- the whole screen ----

  // the browser owns the fullscreen state - Escape and F11 change it without asking - so the button
  // follows the document rather than the other way round. Filling the screen gives the drawing far
  // more room than it had, so it is refitted into it, once the new size has actually been laid out:
  // the change fires before the layout, and one frame is not always enough to have it.
  useEffect(() => {
    const sync = () => {
      setFullscreen(document.fullscreenElement !== null && document.fullscreenElement === viewRef.current);
      requestAnimationFrame(() => requestAnimationFrame(() => picture.current?.glideToFit()));
    };
    document.addEventListener("fullscreenchange", sync);
    return () => document.removeEventListener("fullscreenchange", sync);
  }, []);

  /** Hands the view to the browser's fullscreen, toolbar and all, so the controls stay within reach. */
  function toggleFullscreen() {
    const el = viewRef.current;
    if (!el) return;
    if (document.fullscreenElement === el) {
      void document.exitFullscreen().catch(() => {});
      return;
    }
    // refused (a permissions policy, or no gesture behind this call): the view stays where it is
    void el
      .requestFullscreen?.()
      .then(() => canvasRef.current?.focus({ preventScroll: true }))
      .catch(() => {});
  }
  function onKeyDown(e: React.KeyboardEvent) {
    // a keypress is a gesture the browser accepts fullscreen from
    if (e.code === "KeyF" && !e.ctrlKey && !e.metaKey && !e.altKey) {
      e.preventDefault();
      toggleFullscreen();
    }
    if (e.code === "Escape" && picked.size > 0) setPicked(new Set());
  }

  function saveDrawing() {
    const p = picture.current;
    if (p) saveSvg(diagramSvg(p.snapshot(), marks.current, getComputedStyle(canvasRef.current!).fontFamily, "Relatude.DB data model"), "datamodel-diagram.svg");
  }

  useEffect(() => writeSpacing(storeId, spacing), [spacing, storeId]);
  useEffect(() => writeKinds(storeId, kinds), [kinds, storeId]);
  useEffect(() => writePanMode(panMode), [panMode]);
  useEffect(() => writePositions(storeId, layout, positions), [positions, storeId, layout]);
  useEffect(() => writeLines(storeId, layout, lines), [lines, storeId, layout]);

  const rearrange = () => setRearranged((n) => n + 1);

  /** A kind of line in or out of the drawing. The boxes travel with it: the arrangement is worked out
   *  from the lines that are drawn, so leaving relations out is a different picture, not a hidden one. */
  function toggleKind(kind: EdgeKind) {
    rearrange();
    // the set this is toggling, not the one this render closed over: three clicks in a row would
    // otherwise keep only the last of them
    setKinds((prev) => {
      const next = new Set(prev);
      if (next.has(kind)) next.delete(kind);
      else next.add(kind);
      return next;
    });
  }

  /** Back to the arranged places, forgetting what was dragged here - and the boxes walk back. */
  function autoLayout() {
    rearrange();
    setPositions({});
    setLines({});
  }

  /** Another arrangement, with whatever was dragged in that one. The boxes travel to their new places. */
  function chooseLayout(mode: LayoutMode) {
    if (mode === layout) return;
    rearrange();
    setLayout(mode);
    setPositions(readPositions(storeId, mode));
    setLines(readLines(storeId, mode));
    writeLayout(storeId, mode);
  }

  /** Tighter or airier: the same arrangement worked out again with less or more room between the
   *  boxes, and they travel to where that puts them. */
  function respace(step: number) {
    if (spacing + step < 0 || spacing + step >= spacings.length) return;
    rearrange();
    setSpacing((prev) => Math.min(spacings.length - 1, Math.max(0, prev + step)));
  }

  function toggleBox(id: string) {
    setOpenBoxes((prev) => {
      const next = new Set(prev);
      if (next.has(id)) next.delete(id);
      else next.add(id);
      return next;
    });
  }

  return (
    <div className="dm-diagram" ref={viewRef}>
      <div className="dm-diagram-tools">
        <button className="icon-button" title="Zoom in" onClick={() => picture.current?.zoom(1.25)}>
          <IconZoomIn size={16} stroke={1.9} />
        </button>
        <button className="icon-button" title="Zoom out" onClick={() => picture.current?.zoom(1 / 1.25)}>
          <IconZoomOut size={16} stroke={1.9} />
        </button>
        <button className="icon-button" title="Fit to view" onClick={() => picture.current?.fit()}>
          <IconArrowsMaximize size={16} stroke={1.9} />
        </button>
        <button className="icon-button" title="More compact: less room between the boxes" onClick={() => respace(-1)} disabled={spacing === 0}>
          <IconViewportNarrow size={16} stroke={1.9} />
        </button>
        <button className="icon-button" title="More spaced out: more room between the boxes, so the lines are easier to follow" onClick={() => respace(1)} disabled={spacing === spacings.length - 1}>
          <IconViewportWide size={16} stroke={1.9} />
        </button>
        <button className="icon-button" title="Arrange again, forgetting what was dragged in this layout" onClick={autoLayout}>
          <IconArrowsShuffle size={16} stroke={1.9} />
        </button>
        <button
          className="icon-button"
          title="Save what is on screen as an SVG file, ready to print — fit to view first for the whole model"
          onClick={saveDrawing}
        >
          <IconFileTypeSvg size={16} stroke={1.9} />
        </button>
        <FullscreenButton on={fullscreen} onToggle={toggleFullscreen} what="diagram" />
        <button
          className={"icon-button" + (panMode ? " active" : "")}
          aria-pressed={panMode}
          title={
            panMode
              ? "Dragging the background moves the drawing. Hold shift to draw a square round boxes instead. Click for the other way round"
              : "Dragging the background draws a square that picks up every box it touches — shift or ctrl to add to what is picked, and a picked box drags the whole selection. The middle or right mouse button always moves the drawing. Click to make dragging move the drawing instead"
          }
          onClick={() => setPanMode((prev) => !prev)}
        >
          <IconHandStop size={16} stroke={1.9} />
        </button>
        {/* how the boxes are arranged; each layout keeps whatever was dragged in it */}
        <div className="dm-layout-picker" role="tablist" aria-label="How the boxes are arranged">
          {layouts.map((l) => (
            <button key={l.id} role="tab" aria-selected={layout === l.id} className={layout === l.id ? "active" : ""} title={l.hint} onClick={() => chooseLayout(l.id)}>
              <l.icon size={14} stroke={1.9} />
              {l.label}
            </button>
          ))}
        </div>
        {/* the legend is the switch as well: what it names, it draws */}
        <div className="dm-diagram-legend" role="group" aria-label="Which lines are drawn">
          {edgeKinds.map((k) => (
            <button
              key={k.id}
              className={"dm-legend-toggle" + (kinds.has(k.id) ? "" : " off")}
              aria-pressed={kinds.has(k.id)}
              title={(kinds.has(k.id) ? "Drawn: " : "Left out: ") + k.hint + ". Click to " + (kinds.has(k.id) ? "leave it out of the drawing" : "draw it again")}
              onClick={() => toggleKind(k.id)}
            >
              <span className={"dm-legend-line " + k.id} />
              {k.label}
            </button>
          ))}
        </div>
      </div>
      <div className="dm-diagram-stage">
        <canvas ref={canvasRef} className="dm-diagram-svg" tabIndex={0} onKeyDown={onKeyDown} aria-label="Diagram of the data model" />
        <div ref={bandRef} className="dm-select-band" hidden />
        {/* drawn once for the picture to take them from */}
        <span ref={marksRef} hidden>
          {indexMarks.map((m) => (
            <m.icon key={m.key} size={24} stroke={markStroke} color={m.color} />
          ))}
        </span>
        {working && <div className="dm-diagram-note dm-diagram-working">Arranging…</div>}
        {!glOk && <div className="dm-diagram-note">This browser has no WebGL 2, which the diagram is drawn with.</div>}
        {glOk && boxes.length === 0 && <div className="dm-diagram-note">No types to draw. Switch a source on.</div>}
      </div>
    </div>
  );
}
