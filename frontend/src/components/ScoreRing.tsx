import React, { useId } from 'react';
import { OrbitBand } from '../types';

// A score out of 100 as a ring: deep colour building to a lit tip where the score ends. The colours are .score-ring in styles.css.
// KEEP IN STEP: arc() in orbit/web/northstar/shared/helpers.js and styles/23-glowing-bars.css, so both apps look the same
const MID = 40;
const R = 34;
const C = 2 * Math.PI * R;
const CAP = 6;
const PIECES = 40;

const shade = (f: number) =>
  f < 0.7
    ? `color-mix(in srgb, var(--ring-c) ${Math.round((f / 0.7) * 100)}%, var(--ring-lo))`
    : `color-mix(in srgb, var(--ring-hi) ${Math.round(((f - 0.7) / 0.3) * 100)}%, var(--ring-c))`;

/** Without a score it shows an empty ring round whatever is inside. */
export const ScoreRing: React.FC<{ score: number | null; band: OrbitBand; children: React.ReactNode }> = ({ score, band, children }) => {
  const id = useId();
  const end = (C * Math.max(0, Math.min(100, score ?? 0))) / 100;
  const piece = (end + 2 * CAP) / PIECES;
  const angle = end / R;
  return (
    <div className={`score-ring ring-${band}`}>
      <svg viewBox="0 0 80 80" aria-hidden="true">
        <circle className="score-ring-groove" cx={MID} cy={MID} r={R} />
        {end > 0 && (
          <>
            <mask id={id}>
              <circle cx={MID} cy={MID} r={R} stroke="#fff" strokeLinecap="round" strokeDasharray={`${end} ${C}`} />
            </mask>
            <g mask={`url(#${id})`}>
              {Array.from({ length: PIECES }, (_, i) => (
                <circle
                  key={i}
                  cx={MID}
                  cy={MID}
                  r={R}
                  strokeDasharray={`${piece + 0.4} ${C - piece - 0.4}`}
                  strokeDashoffset={CAP - i * piece}
                  style={{ stroke: shade(i / (PIECES - 1)) }}
                />
              ))}
            </g>
            <circle className="score-ring-tip" cx={MID + R * Math.cos(angle)} cy={MID + R * Math.sin(angle)} r={3.3} />
          </>
        )}
      </svg>
      {children}
    </div>
  );
};
