import { useEffect, useRef, useState } from 'react';

/**
 * A detail page's editable copy of a saved record. It follows the record while there are no unsaved
 * edits, so a background refresh never overwrites what the user is typing (issue #210).
 */
export function useRecordDraft<T extends { id: string }>(source: T | undefined) {
  const [draft, setDraft] = useState<T | undefined>(() => (source ? { ...source } : source));
  const [dirty, setDirty] = useState(false);
  // The saved record as it was when the draft was last copied from it
  const [base, setBase] = useState(() => (source ? JSON.stringify(source) : undefined));
  const latest = useRef(draft);
  useEffect(() => {
    latest.current = draft;
  }, [draft]);

  // Re-copy during render when the record or the dirty flag changes; typing alone must not
  const [seen, setSeen] = useState({ source, dirty });
  if (seen.source !== source || seen.dirty !== dirty) {
    setSeen({ source, dirty });
    if (source && !(dirty && draft?.id === source.id)) {
      setBase(JSON.stringify(source));
      setDraft({ ...source });
      setDirty(false);
    }
  }

  /** Call after a successful save with what was sent. Anything typed while it was saving stays unsaved. */
  const markSaved = (sent: T) => {
    setBase(undefined);
    if (latest.current === sent) setDirty(false);
  };

  const changedElsewhere =
    dirty && !!source && base !== undefined && JSON.stringify(source) !== base;

  return { draft, setDraft, dirty, setDirty, markSaved, changedElsewhere };
}
