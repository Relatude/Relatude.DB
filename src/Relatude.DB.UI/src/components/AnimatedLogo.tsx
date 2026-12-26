import { useId, type CSSProperties } from "react";
import { GLYPH, LETTERS, WORDMARK } from "./wordmark";

// The wordmark on the login screen, put together as it comes up: rings light up along it, lines are
// drawn between them as in a network, and each letter grows out of its ring. It ends as the still
// Logo of the same height. The movement is in app.css (.logo-anim); Relatude Services has the same.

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
export function claimLogoIntro(): boolean {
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

/** A ring on each shape: where it is, the wave it comes in, and how far it has to grow to fill the shape. */
const nodes = [
  { d: GLYPH, x: 5.4, y: 7.24, wave: 0, reach: 18 },
  { d: LETTERS[0], x: 27.4, y: 1.2, wave: 1, reach: 16 },
  { d: LETTERS[1], x: 39.6, y: 13.2, wave: 1, reach: 16 },
  { d: LETTERS[2], x: 50.7, y: 3.6, wave: 2, reach: 14 },
  { d: LETTERS[3], x: 60.6, y: 13, wave: 2, reach: 17 },
  { d: LETTERS[4], x: 74.9, y: 1, wave: 3, reach: 14 },
  { d: LETTERS[5], x: 82.3, y: 8.6, wave: 3, reach: 13 },
  { d: LETTERS[6], x: 95.1, y: 13.2, wave: 4, reach: 17 },
  { d: LETTERS[7], x: 107.8, y: 7, wave: 5, reach: 12 },
];

/** Which rings the network joins, each line drawn once its first ring is there. */
const lines = [
  [0, 1],
  [0, 2],
  [1, 2],
  [1, 3],
  [2, 3],
  [2, 4],
  [3, 5],
  [4, 5],
  [4, 6],
  [5, 6],
  [5, 7],
  [6, 7],
  [6, 8],
  [7, 8],
];

const ring = 1.9;

export function AnimatedLogo({ height }: { height: number }) {
  const id = useId();
  return (
    <svg className="logo-anim" viewBox={`0 0 ${WORDMARK.width} ${WORDMARK.height}`} height={height} aria-label="Relatude">
      <g className="logo-anim-lines">
        {lines.map(([a, b]) => {
          const from = nodes[a];
          const to = nodes[b];
          // from the edge of one ring to the edge of the other
          const share = ring / Math.hypot(to.x - from.x, to.y - from.y);
          const dx = (to.x - from.x) * share;
          const dy = (to.y - from.y) * share;
          return (
            <line
              key={a + "-" + b}
              x1={from.x + dx}
              y1={from.y + dy}
              x2={to.x - dx}
              y2={to.y - dy}
              pathLength={1}
              style={{ "--wave": from.wave } as CSSProperties}
            />
          );
        })}
      </g>
      {nodes.map((n, i) => (
        <g key={i} style={{ "--wave": n.wave } as CSSProperties}>
          <circle className="logo-anim-ring" cx={n.x} cy={n.y} r={ring} />
          <clipPath id={id + i}>
            <path d={n.d} />
          </clipPath>
          <g clipPath={`url(#${id + i})`}>
            <circle className="logo-anim-fill" cx={n.x} cy={n.y} r={n.reach} />
          </g>
        </g>
      ))}
    </svg>
  );
}
