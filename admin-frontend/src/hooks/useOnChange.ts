import { useState } from 'react';

/** Calls `onChange` during render when `key` changes (not on mount), so state can be reset without an effect. */
export function useOnChange(key: unknown, onChange: () => void) {
  const [seen, setSeen] = useState(() => key);
  if (!Object.is(seen, key)) {
    setSeen(() => key);
    onChange();
  }
}
