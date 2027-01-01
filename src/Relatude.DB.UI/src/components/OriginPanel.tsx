import { useEffect, useLayoutEffect, useRef, useState } from "react";
import { createPortal } from "react-dom";
import { IconArrowBackUp, IconFileImport } from "@tabler/icons-react";
import { showError } from "../dialogs";
import type { Origin } from "../origin";
import { tagClass, TagText } from "./SourceTag";

/**
 * The tag saying where a value comes from, and the panel a press on it opens: every layer that has the value,
 * the one in use first, and what can be done about a change made here - undo it, or save it to the
 * project. What the panel says is worked out in origin.ts; the page does what the buttons say.
 */
export function OriginTag({
  origin,
  small,
  onUndo,
  onToProject,
}: {
  origin: Origin;
  small?: boolean;
  onUndo?: () => void | Promise<void>;
  onToProject?: () => void | Promise<void>;
}) {
  const [open, setOpen] = useState(false);
  const button = useRef<HTMLButtonElement>(null);
  return (
    <>
      <button
        ref={button}
        type="button"
        className={tagClass(origin.kind, small, origin.removed) + " opens"}
        aria-expanded={open}
        aria-haspopup="dialog"
        title="Where this comes from"
        onClick={(e) => {
          // the tag is often in a row that opens something of its own
          e.stopPropagation();
          setOpen((o) => !o);
        }}
      >
        <TagText kind={origin.kind}>{origin.label}</TagText>
      </button>
      {open && <OriginPanel origin={origin} anchor={button.current} onClose={() => setOpen(false)} onUndo={onUndo} onToProject={onToProject} />}
    </>
  );
}

const gap = 6;
const edge = 8;

function OriginPanel({
  origin,
  anchor,
  onClose,
  onUndo,
  onToProject,
}: {
  origin: Origin;
  anchor: HTMLElement | null;
  onClose: () => void;
  onUndo?: () => void | Promise<void>;
  onToProject?: () => void | Promise<void>;
}) {
  const panel = useRef<HTMLDivElement>(null);
  const [place, setPlace] = useState<{ left: number; top: number } | null>(null);
  const close = useRef(onClose);
  close.current = onClose;

  // under the tag, or over it where there is no room, inside the window either way
  useLayoutEffect(() => {
    if (!anchor || !panel.current) return;
    const a = anchor.getBoundingClientRect();
    const p = panel.current.getBoundingClientRect();
    const below = a.bottom + gap + p.height <= window.innerHeight - edge;
    setPlace({
      left: Math.max(edge, Math.min(a.left, window.innerWidth - p.width - edge)),
      top: below ? a.bottom + gap : Math.max(edge, a.top - gap - p.height),
    });
  }, [anchor, origin]);

  useEffect(() => {
    panel.current?.focus({ preventScroll: true });
    const away = (e: Event) => {
      const at = e.target as Node;
      if (!panel.current?.contains(at) && !anchor?.contains(at)) close.current();
    };
    const key = (e: KeyboardEvent) => {
      if (e.key !== "Escape") return;
      e.stopPropagation();
      close.current();
      anchor?.focus({ preventScroll: true });
    };
    window.addEventListener("pointerdown", away, true);
    window.addEventListener("scroll", away, true);
    window.addEventListener("keydown", key, true);
    return () => {
      window.removeEventListener("pointerdown", away, true);
      window.removeEventListener("scroll", away, true);
      window.removeEventListener("keydown", key, true);
    };
  }, [anchor]);

  // closed first: what follows may ask in a dialog of its own, and changes what the panel says
  async function run(act: () => void | Promise<void>): Promise<void> {
    close.current();
    try {
      await act();
    } catch (e) {
      await showError("It could not be done", e instanceof Error ? e.message : String(e));
    }
  }

  const undo = onUndo ? origin.undo : null;
  const toProject = onToProject ? origin.toProject : null;
  return createPortal(
    <div
      ref={panel}
      className="origin-panel"
      role="dialog"
      aria-label="Where this comes from"
      tabIndex={-1}
      style={place ? { left: place.left, top: place.top } : { left: 0, top: 0, visibility: "hidden" }}
      // React hands events of a portal to the row the tag is in
      onClick={(e) => e.stopPropagation()}
      onPointerDown={(e) => e.stopPropagation()}
      onKeyDown={(e) => e.stopPropagation()}
    >
      {origin.lines.map((line, i) => (
        <div key={i} className={"origin-line source-" + line.kind + (i === 0 ? " in-use" : "")}>
          <span className="origin-line-label">{line.label}</span>
          {line.value !== null && <code className="origin-line-value">{line.value}</code>}
          {i === 0 && origin.lines.length > 1 && <span className="origin-line-use">in use</span>}
          {line.where && <span className="origin-line-where">{line.where}</span>}
        </div>
      ))}
      {origin.note && <div className="origin-note">{origin.note}</div>}
      {(undo || toProject) && (
        <div className="origin-actions">
          {undo && (
            <button type="button" className="action-button" onClick={() => void run(onUndo!)}>
              <IconArrowBackUp size={14} stroke={1.8} /> {undo.label}
            </button>
          )}
          {toProject && (
            <button type="button" className="action-button" onClick={() => void run(onToProject!)}>
              <IconFileImport size={14} stroke={1.8} /> {toProject.label}
            </button>
          )}
          {[undo?.note, toProject?.note].filter(Boolean).map((n, i) => (
            <div key={i} className="origin-action-note">
              {n}
            </div>
          ))}
        </div>
      )}
    </div>,
    document.fullscreenElement ?? document.body,
  );
}
