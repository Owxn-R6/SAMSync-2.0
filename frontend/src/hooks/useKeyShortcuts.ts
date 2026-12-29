import { useEffect, useRef } from 'react';
import type { PermissionAction } from '../auth/RoleContext';
import { offersPage } from '../components/pageAccess';

// Issue #674. "?" opens the shortcut list; G then a letter jumps to a page.
// A choice about this browser only (no data). On unless switched off (WCAG 2.1.4)
const KEY = 'samsync_single_keys';
export const singleKeysOn = () => localStorage.getItem(KEY) !== '0';
export const setSingleKeys = (on: boolean) => localStorage.setItem(KEY, on ? '1' : '0');

const GO_KEYS: [letter: string, to: string][] = [
  ['h', '/'],
  ['c', '/accounts'],
  ['a', '/cases'],
  ['p', '/consultancy'],
  ['d', '/documents'],
  ['r', '/reporting'],
  ['m', '/mappings'],
];
/** The jumps this person is offered: the same rule as the menu */
export const goKeys = (can: (action: PermissionAction) => boolean) => GO_KEYS.filter(([, to]) => offersPage(can, to));

const SEQUENCE_MS = 1500;
// Where a letter means something else: typing, or a control that searches as you type
const TYPING = 'input:not([type="checkbox"]):not([type="radio"]):not([type="button"]), textarea, select, [contenteditable]:not([contenteditable="false"]), [role="textbox"], [role="combobox"], [role="listbox"], [role="menu"]';
const DIALOG = '[role="dialog"], [aria-modal="true"], .modal, .drawer, .cmdk-modal';

export function useKeyShortcuts(
  can: (action: PermissionAction) => boolean,
  go: (to: string) => void,
  help: () => void
): void {
  const gAt = useRef(0);
  useEffect(() => {
    const onKeyDown = (e: KeyboardEvent) => {
      // Shift on its own is on the way to "?" and doesn't break a sequence
      if (e.key === 'Shift') return;
      const pending = gAt.current > 0 && Date.now() - gAt.current <= SEQUENCE_MS;
      gAt.current = 0;
      if (e.defaultPrevented || e.ctrlKey || e.metaKey || e.altKey || e.repeat || !singleKeysOn()) return;
      if ((e.target as Element).closest?.(TYPING) || document.querySelector(DIALOG)) return;
      const key = e.key.toLowerCase();
      const page = pending ? goKeys(can).find(([letter]) => letter === key) : undefined;
      if (page) go(page[1]);
      else if (key === '?') help();
      else if (key === 'g') gAt.current = Date.now();
      else return;
      e.preventDefault();
    };
    window.addEventListener('keydown', onKeyDown);
    return () => window.removeEventListener('keydown', onKeyDown);
  }, [can, go, help]);
}
