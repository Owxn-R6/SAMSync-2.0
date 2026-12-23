import { useEffect } from 'react';

/** Ctrl+S / Cmd+S runs `save` instead of the browser's Save Page, but only while `enabled`. */
export function useSaveShortcut(enabled: boolean, save: () => void): void {
  useEffect(() => {
    const onKeyDown = (e: KeyboardEvent) => {
      if ((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === 's' && enabled) {
        e.preventDefault();
        save();
      }
    };
    window.addEventListener('keydown', onKeyDown);
    return () => window.removeEventListener('keydown', onKeyDown);
  }, [enabled, save]);
}
