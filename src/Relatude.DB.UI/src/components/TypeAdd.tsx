import { useEffect, useLayoutEffect, useMemo, useRef, useState } from "react";
import { createPortal } from "react-dom";
import { IconPlus, IconSearch, IconX } from "@tabler/icons-react";
import { fullName, type NodeTypeJson } from "../server/datamodel";
import type { EditorContext } from "./DatamodelEditors";
import { SourceDot } from "./DatamodelIcons";
import { TypeGlyph, modelIcon } from "./TypeIcon";

/** Where the type list opens: under the button, or over it when the window has more room above. */
interface MenuPlace {
  left: number;
  width: number;
  top?: number;
  bottom?: number;
  maxHeight: number;
}

/**
 * The "+ add…" of a type list: a searched list rather than a plain select, which was unusable once a
 * model had more than a few dozen types. A name starting with what is typed comes before one merely
 * holding it; the namespace counts too, so "Shop." narrows to one namespace.
 *
 * The list is portalled to the body: the editor panel scrolls and is a size container, and a size
 * container is the containing block of fixed descendants, so a list kept inside it would be clipped.
 */
export function TypeAdd({ options, ctx, label = "add…", onPick }: { options: NodeTypeJson[]; ctx: EditorContext; label?: string; onPick: (id: string) => void }) {
  const [place, setPlace] = useState<MenuPlace | null>(null);
  const [query, setQuery] = useState("");
  const [active, setActive] = useState(0);
  const buttonRef = useRef<HTMLButtonElement>(null);
  const listRef = useRef<HTMLDivElement>(null);
  const shown = useMemo(() => {
    const q = query.trim().toLowerCase();
    if (!q) return options;
    const rank = (t: NodeTypeJson) => {
      const name = t.CodeName.toLowerCase();
      if (name.startsWith(q)) return 0;
      if (name.includes(q)) return 1;
      return fullName(t).toLowerCase().includes(q) ? 2 : -1;
    };
    return options
      .map((t) => ({ t, r: rank(t) }))
      .filter((x) => x.r >= 0)
      .sort((a, b) => a.r - b.r)
      .map((x) => x.t);
  }, [options, query]);

  useEffect(() => setActive((a) => Math.min(a, Math.max(0, shown.length - 1))), [shown.length]);
  useLayoutEffect(() => {
    listRef.current?.querySelector<HTMLElement>(".type-option.active")?.scrollIntoView({ block: "nearest" });
  }, [active, place]);
  // a list pinned to where the button was is wrong once the window changes size
  useEffect(() => {
    if (!place) return;
    const close = () => setPlace(null);
    window.addEventListener("resize", close);
    return () => window.removeEventListener("resize", close);
  }, [place]);

  function openMenu() {
    const r = buttonRef.current?.getBoundingClientRect();
    if (!r) return;
    const margin = 8;
    const width = Math.min(320, window.innerWidth - 2 * margin);
    const left = Math.max(margin, Math.min(r.left, window.innerWidth - width - margin));
    const below = window.innerHeight - r.bottom - margin;
    const above = r.top - margin;
    setQuery("");
    setActive(0);
    if (below >= 260 || below >= above) setPlace({ left, width, top: r.bottom + 4, maxHeight: Math.min(400, below - 4) });
    else setPlace({ left, width, bottom: window.innerHeight - r.top + 4, maxHeight: Math.min(400, above - 4) });
  }
  function close() {
    setPlace(null);
    buttonRef.current?.focus();
  }
  function pick(t: NodeTypeJson) {
    onPick(t.Id);
    close();
  }
  function onKeyDown(e: React.KeyboardEvent) {
    if (e.key === "ArrowDown" || e.key === "ArrowUp") {
      e.preventDefault();
      setActive((a) => Math.min(shown.length - 1, Math.max(0, a + (e.key === "ArrowDown" ? 1 : -1))));
    } else if (e.key === "Enter") {
      e.preventDefault();
      if (shown[active]) pick(shown[active]);
    } else if (e.key === "Escape") {
      e.preventDefault();
      e.stopPropagation();
      close();
    }
  }

  return (
    <>
      <button ref={buttonRef} className={"select dm-chip-add" + (place ? " open" : "")} onClick={() => (place ? close() : openMenu())} aria-haspopup="listbox" aria-expanded={!!place}>
        <IconPlus size={12} stroke={2} /> {label}
      </button>
      {place &&
        createPortal(
          <>
            <div className="dm-typeadd-backdrop" onMouseDown={close} />
            <div className="dm-typeadd-menu" style={{ left: place.left, width: place.width, top: place.top, bottom: place.bottom, maxHeight: place.maxHeight }} onKeyDown={onKeyDown}>
              <div className="type-picker-search">
                <IconSearch size={14} stroke={2} />
                <input autoFocus value={query} placeholder="Search types…" spellCheck={false} onChange={(e) => setQuery(e.target.value)} />
                {query && (
                  <button className="icon-button" onClick={() => setQuery("")} title="Clear">
                    <IconX size={13} stroke={2} />
                  </button>
                )}
              </div>
              <div className="type-picker-list" role="listbox" ref={listRef}>
                {shown.map((t, i) => (
                  <button
                    key={t.Id}
                    role="option"
                    aria-selected={i === active}
                    className={"type-option" + (i === active ? " active" : "")}
                    onMouseEnter={() => setActive(i)}
                    onMouseDown={(e) => e.preventDefault()}
                    onClick={() => pick(t)}
                    title={fullName(t)}
                  >
                    <span className="type-mark">
                      <TypeGlyph icon={modelIcon(ctx.model, t.Id)} kind={t.ModelType} size={15} />
                      <SourceDot color={ctx.colors.get(t.DatamodelSourceId) ?? "#8a8781"} />
                    </span>
                    <span className="type-option-name">{t.CodeName}</span>
                    {t.Namespace && <span className="dm-typeadd-ns">{t.Namespace}</span>}
                  </button>
                ))}
                {shown.length === 0 && <div className="muted type-picker-empty">No type matches “{query.trim()}”.</div>}
              </div>
            </div>
          </>,
          document.body,
        )}
    </>
  );
}
