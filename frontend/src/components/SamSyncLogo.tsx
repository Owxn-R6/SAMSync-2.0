import React from 'react';

export interface SamSyncLogoProps {
  /** 'lockup' renders the Governance Frame mark + SAMSync wordmark; 'mark' renders the standalone 40x40 emblem. */
  variant?: 'lockup' | 'mark';
  /** 'chrome' adapts to the corporate purple sidebar/auth header; 'surface' adapts to Light/Dark content cards. */
  tone?: 'chrome' | 'surface';
  className?: string;
  style?: React.CSSProperties;
  /** Set true when an enclosing link or button already provides the accessible name. */
  decorative?: boolean;
  ariaLabel?: string;
}

/** Theme-aware E6 (Minimal Signal) Governance Frame vector logo for SAMSync 2.0. */
export const SamSyncLogo: React.FC<SamSyncLogoProps> = ({
  variant = 'lockup',
  tone = 'chrome',
  className,
  style,
  decorative = false,
  ariaLabel = 'SAMSync',
}) => {
  const primary = tone === 'chrome' ? 'var(--sidebar-text)' : 'var(--text)';
  const secondary = tone === 'chrome' ? 'var(--sidebar-text-muted)' : 'var(--text-secondary)';
  const signal = tone === 'chrome' ? 'var(--logo-signal-chrome)' : 'var(--logo-signal)';

  const accessibilityProps = decorative
    ? { 'aria-hidden': true as const }
    : { role: 'img' as const, 'aria-label': ariaLabel };

  return (
    <svg
      viewBox={variant === 'mark' ? '0 0 40 40' : '0 0 164 40'}
      fill="none"
      xmlns="http://www.w3.org/2000/svg"
      className={className}
      style={style}
      {...accessibilityProps}
    >
      <path
        d="M 7 17.5 V 11 A 4 4 0 0 1 11 7 H 17.5"
        stroke={primary}
        strokeWidth="3.5"
        strokeLinecap="round"
        strokeLinejoin="round"
      />
      <path
        d="M 33 22.5 V 29 A 4 4 0 0 1 29 33 H 22.5"
        stroke={primary}
        strokeWidth="3.5"
        strokeLinecap="round"
        strokeLinejoin="round"
      />
      <rect x="21.5" y="6" width="12.5" height="12.5" rx="6.25" fill={signal} />
      <rect x="6" y="21.5" width="12.5" height="12.5" rx="3.2" fill={primary} />

      {variant === 'lockup' && (
        <text
          x="48"
          y="28"
          fontSize="23"
          letterSpacing="-0.02em"
          style={{ fontFamily: "'IBM Plex Sans', 'Segoe UI', -apple-system, BlinkMacSystemFont, sans-serif" }}
        >
          <tspan fontWeight={600} fill={primary}>
            SAM
          </tspan>
          <tspan fontWeight={400} fill={secondary}>
            Sync
          </tspan>
        </text>
      )}
    </svg>
  );
};
