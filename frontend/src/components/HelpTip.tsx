import { useEffect, useId, useRef, useState } from 'react';
import { HELP, HelpKey } from '../data/fieldHelp';

/**
 * Issue #678: a "what is this" button beside a field's name. Click, tap, Enter or Space opens it; Escape or anywhere
 * else closes it. Put it next to a label, never inside one, or it becomes part of the field's name.
 * KEEP IN STEP with admin-frontend/src/components/HelpTip.tsx
 */
export function HelpTip({ field }: { field: HelpKey }) {
  const [label, text] = HELP[field];
  const id = useId();
  const [open, setOpen] = useState(false);
  const root = useRef<HTMLSpanElement>(null);
  const tip = useRef<HTMLSpanElement>(null);

  useEffect(() => {
    if (!open) return;
    // Window capture runs first, so Escape closes only this and not the drawer or dialog behind it
    const onKey = (e: KeyboardEvent) => {
      if (e.key !== 'Escape') return;
      e.preventDefault();
      e.stopImmediatePropagation();
      setOpen(false);
    };
    const onPointer = (e: Event) => {
      if (!root.current?.contains(e.target as Node)) setOpen(false);
    };
    window.addEventListener('keydown', onKey, true);
    document.addEventListener('pointerdown', onPointer);
    // Keeps it on the screen near the right-hand edge
    const el = tip.current!;
    el.style.left = '0px';
    const over = el.getBoundingClientRect().right - (document.documentElement.clientWidth - 8);
    if (over > 0) el.style.left = `${-over}px`;
    return () => {
      window.removeEventListener('keydown', onKey, true);
      document.removeEventListener('pointerdown', onPointer);
    };
  }, [open]);

  return (
    <span className="help-tip" ref={root} onBlur={(e) => !e.currentTarget.contains(e.relatedTarget) && setOpen(false)}>
      <button
        type="button"
        className="help-tip-btn"
        aria-label={`What is ${label}?`}
        aria-expanded={open}
        aria-describedby={id}
        onClick={() => setOpen((o) => !o)}
      >
        ?
      </button>
      <span ref={tip} id={id} role="tooltip" className="help-tip-text" hidden={!open}>
        {text}
      </span>
    </span>
  );
}
