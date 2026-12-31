import { useId, useLayoutEffect, useRef, useState } from "react";
import { nextLogoIntro, playLogoIntro } from "./logoIntro";
import { WORDMARK } from "./wordmark";

// The wordmark on the login screen, appearing in one of ten ways (logoIntro.ts). It ends as the still
// Logo of the same height. It moves whatever prefers-reduced-motion says, which Windows asks for wherever
// its own animations are off, remote desktops too.

// The intro is a greeting, not something to sit through on every visit: it plays at most once an
// hour in a browser, and every other time the login screen shows the still logo.
const introEveryMs = 60 * 60 * 1000;
const introKey = "logoIntroAt";
let introClaimed = false;

/**
 * Whether the login screen should play the intro now, recording it when so. Asked once per mount.
 * The time is kept in this browser; without storage (a private window, blocked site data) the intro
 * plays once per page load, and a second mount in the same page - after a logout - never replays it.
 */
function claimLogoIntro(): boolean {
  if (introClaimed) return false;
  introClaimed = true;
  const now = Date.now();
  try {
    const last = Number(localStorage.getItem(introKey));
    if (last > 0 && last <= now && now - last < introEveryMs) return false;
    localStorage.setItem(introKey, String(now));
  } catch {
    // storage unavailable: once per page load it is
  }
  return true;
}

/** A click plays another one. */
export function AnimatedLogo({ height }: { height: number }) {
  const id = useId();
  const svg = useRef<SVGSVGElement>(null);
  const [intro, setIntro] = useState(() => (claimLogoIntro() ? nextLogoIntro() : null));
  useLayoutEffect(() => playLogoIntro(svg.current!, intro, id), [intro, id]);
  return (
    <svg
      ref={svg}
      className="logo-anim"
      viewBox={`0 0 ${WORDMARK.width} ${WORDMARK.height}`}
      height={height}
      role="img"
      aria-label="Relatude"
      onMouseDown={(e) => e.preventDefault()} // the focus stays in the field it is in
      onClick={() => setIntro(nextLogoIntro())}
    />
  );
}
