import React, { useEffect, useRef, useState } from 'react';
import { Check, ChevronDown, ShieldCheck } from 'lucide-react';
import { SamSyncLogo } from './SamSyncLogo';
// Each platform's own logo: SAMSync's app icon and ORBIT's "O" mark
import samsyncIcon from '../assets/platform-samsync.svg';
import orbitIcon from '../assets/platform-orbit.png';

// The SAMSync logo at the top of the menu. Clicking it lists the two platforms that share this sign-in,
// so people can jump between SAMSync and ORBIT, and admins also get the admin console at the bottom (adminConsoleUrl is
// null for everyone else). The console checks its own sign-in, so this only decides who sees the link.
// KEEP IN STEP with ORBIT's own switcher on its logo (orbit/web/northstar/shared/menu.js, platSwitch)
export const PlatformSwitcher: React.FC<{ orbitUrl: string | null; adminConsoleUrl?: string | null }> = ({
  orbitUrl,
  adminConsoleUrl,
}) => {
  const [open, setOpen] = useState(false);
  const rootRef = useRef<HTMLDivElement>(null);

  useEffect(() => {
    if (!open) return;
    const onDown = (e: MouseEvent) => {
      if (rootRef.current && !rootRef.current.contains(e.target as Node)) setOpen(false);
    };
    const onKey = (e: KeyboardEvent) => {
      if (e.key === 'Escape') setOpen(false);
    };
    document.addEventListener('mousedown', onDown);
    document.addEventListener('keydown', onKey);
    return () => {
      document.removeEventListener('mousedown', onDown);
      document.removeEventListener('keydown', onKey);
    };
  }, [open]);

  return (
    <div className="plat-switch" ref={rootRef}>
      <button
        type="button"
        className="brand-mark plat-switch-btn"
        aria-haspopup="menu"
        aria-expanded={open}
        aria-label="SAMSync. Switch platform"
        title="Switch between SAMSync and ORBIT"
        onClick={() => setOpen((v) => !v)}
      >
        <SamSyncLogo className="brand-logo" tone="chrome" decorative />
        <ChevronDown size={14} strokeWidth={2} className="plat-switch-chev nav-label" aria-hidden="true" />
      </button>

      {open && (
        <div className="plat-menu" role="menu" aria-label="Platforms">
          <div className="plat-menu-label">Your platforms</div>
          <span className="plat-item here" role="menuitem" aria-current="page">
            <img className="plat-logo" src={samsyncIcon} alt="" aria-hidden="true" />
            <span className="plat-text">
              <b>SAMSync</b>
              <small>You're here</small>
            </span>
            <Check size={15} strokeWidth={2} aria-hidden="true" />
          </span>
          {orbitUrl ? (
            <a className="plat-item" role="menuitem" href={orbitUrl}>
              <span className="plat-logo orbit" aria-hidden="true">
                <img src={orbitIcon} alt="" />
              </span>
              <span className="plat-text">
                <b>ORBIT</b>
                <small>Every team, every source</small>
              </span>
            </a>
          ) : (
            <div className="plat-menu-empty">ORBIT isn't set up here yet.</div>
          )}
          {adminConsoleUrl && (
            <>
              <div className="plat-menu-sep" role="separator" />
              <a className="plat-item" role="menuitem" href={adminConsoleUrl} target="_blank" rel="noopener noreferrer">
                <span className="plat-logo admin" aria-hidden="true">
                  <ShieldCheck size={17} strokeWidth={1.75} />
                </span>
                <span className="plat-text">
                  <b>Admin console</b>
                  <small>People, connections and settings</small>
                </span>
              </a>
            </>
          )}
        </div>
      )}
    </div>
  );
};
