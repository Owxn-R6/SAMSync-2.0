import { useState } from 'react';
import { useRole } from '../auth/RoleContext';

/**
 * The "Show vendor cases" choice on case lists (issue #419). Vendor cases (isVendorCase, e.g. Flexera cases) are
 * hidden until shown; the choice is kept per user in this browser, like the Home Mine / Team switch.
 */
export function useShowVendorCases(): [boolean, (show: boolean) => void] {
  const { user } = useRole();
  const key = `samsync_show_vendor_cases:${user?.id ?? 'local'}`;
  const [picked, setPicked] = useState<boolean | null>(null);
  const show = picked ?? readStored(key);
  const setShow = (next: boolean) => {
    setPicked(next);
    try {
      window.localStorage.setItem(key, next ? '1' : '0');
    } catch {
      // Storage blocked: the choice still applies until the page is left.
    }
  };
  return [show, setShow];
}

function readStored(key: string): boolean {
  try {
    return window.localStorage.getItem(key) === '1';
  } catch {
    return false;
  }
}
