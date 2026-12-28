import { useEffect } from 'react';
import { useLocation } from 'react-router-dom';

/** Brings the card named in the address (#id) into view and focuses it. */
export function useHashScroll(): void {
  const { hash, key } = useLocation();
  useEffect(() => {
    const el = hash && document.getElementById(hash.slice(1));
    if (!el) return;
    el.focus({ preventScroll: true });
    el.scrollIntoView?.();
    if (!window.ResizeObserver) return;
    // Cards above load their data late and push this one down, so follow it until the admin does something
    const watch = new ResizeObserver(() => el.scrollIntoView());
    watch.observe(el.parentElement!);
    const events = ['wheel', 'pointerdown', 'keydown'];
    const stop = () => {
      watch.disconnect();
      events.forEach((e) => window.removeEventListener(e, stop));
    };
    events.forEach((e) => window.addEventListener(e, stop));
    const timer = window.setTimeout(stop, 3000);
    return () => {
      window.clearTimeout(timer);
      stop();
    };
  }, [hash, key]);
}
