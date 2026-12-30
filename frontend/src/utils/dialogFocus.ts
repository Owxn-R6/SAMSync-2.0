// Focus management for every dialog in the app (WCAG 2.1 AA: 2.1.2, 2.4.3), in one place so new ones get it too.
// A dialog is any .modal, .drawer or .cmdk-modal: move focus in, keep Tab inside, Escape closes, focus goes back.
// Escape, the X and a backdrop marked data-dismiss ask first if a field was edited.
import { confirmDialog } from '../components/confirmDialog';

const DIALOG = '.modal, .drawer, .cmdk-modal';
const FOCUSABLE =
  'a[href], button:not([disabled]), input:not([disabled]):not([type="hidden"]), select:not([disabled]), textarea:not([disabled]), [tabindex]:not([tabindex="-1"])';
const CLOSE = '.modal-header [aria-label^="Close"], .drawer-header [aria-label^="Close"], .cmdk-input-row [aria-label^="Close"]';

const focusable = (el: Element) =>
  [...el.querySelectorAll<HTMLElement>(FOCUSABLE)].filter((n) => !n.closest('[hidden]'));
// Search boxes are not edits
const FIELD = 'input:not([type="search"]):not([aria-label^="Search"]), select, textarea';
type Field = HTMLInputElement;
const valueOf = (f: Field) => (f.type === 'checkbox' || f.type === 'radio' ? String(f.checked) : f.value);

interface Open {
  el: HTMLElement;
  opener?: HTMLElement;
  initial: Map<Field, string>;
  edited: Set<Field>;
}

const closeButton = (top: HTMLElement) =>
  top.querySelector<HTMLElement>(CLOSE) ??
  [...top.querySelectorAll<HTMLElement>('.modal-header button, .modal-footer button')].find((b) =>
    /^(Cancel|Close)$/.test(b.textContent!.trim())
  );

// Changed and then changed back is not dirty
const isClean = ({ el, initial, edited }: Open) =>
  el.matches('.cmdk-modal') || ![...edited].some((f) => f.isConnected && valueOf(f) !== initial.get(f));

let ids = 0;

export function installDialogFocus(): () => void {
  let open: Open[] = [];
  let confirmed = false;
  // Recent focus, because an autoFocus field takes focus before we see its dialog
  let recent: HTMLElement[] = [];

  // A field that appears after the dialog opened gets its starting value when first focused
  const remember = (d: Open, f: Field) => {
    if (!d.initial.has(f)) d.initial.set(f, valueOf(f));
  };

  const onEdit = (e: Event) => {
    const f = e.target as Field;
    open.find((d) => d.el.contains(f) && f.matches(FIELD))?.edited.add(f);
  };

  // The click that would close was stopped, so make it again once the answer is yes
  const askThenClose = async (close: HTMLElement) => {
    const discard = await confirmDialog({
      title: 'Discard changes?',
      message: "Your unsaved changes will be lost. This can't be undone.",
      confirmLabel: 'Discard changes',
      danger: true,
    });
    if (!discard || !close.isConnected) return;
    confirmed = true;
    close.click();
    confirmed = false;
  };

  const onClick = (e: MouseEvent) => {
    const d = open[open.length - 1];
    if (!d || confirmed) return;
    const target = e.target as HTMLElement;
    const x = target.closest(CLOSE);
    const closing = (x && d.el.contains(x)) || (target === d.el.parentElement && target.hasAttribute('data-dismiss'));
    // Capture on document runs before React, so stopping here keeps the dialog open
    if (closing && !isClean(d)) {
      e.preventDefault();
      e.stopPropagation();
      void askThenClose((x ?? target) as HTMLElement);
    }
  };

  const onFocus = (e: FocusEvent) => {
    const f = e.target as Field;
    const d = open.find((o) => o.el.contains(f) && f.matches(FIELD));
    if (d) remember(d, f);
    recent = [e.target as HTMLElement, ...recent].slice(0, 10);
  };

  const sync = () => {
    // Not one that has closed and is only fading away (softClose.ts)
    const now = [...document.querySelectorAll<HTMLElement>(DIALOG)].filter((el) => !el.closest('.leaving'));
    const closed = open.filter((d) => !now.includes(d.el));
    open = open.filter((d) => now.includes(d.el));
    if (closed.length) {
      const opener = closed[0].opener;
      const top = open[open.length - 1]?.el;
      const back = opener?.isConnected ? opener : top ?? document.getElementById('main-content');
      back?.focus();
    }
    for (const el of now) {
      if (open.some((d) => d.el === el)) continue;
      const entry: Open = { el, opener: recent.find((n) => n.isConnected && !el.contains(n)), initial: new Map(), edited: new Set() };
      el.querySelectorAll<Field>(FIELD).forEach((f) => remember(entry, f));
      open.push(entry);
      if (!el.hasAttribute('role')) el.setAttribute('role', 'dialog');
      el.setAttribute('aria-modal', 'true');
      const title = el.querySelector('h2, h3');
      if (title && !el.hasAttribute('aria-label') && !el.hasAttribute('aria-labelledby')) {
        title.id ||= `dialog-title-${++ids}`;
        el.setAttribute('aria-labelledby', title.id);
      }
      if (!el.contains(document.activeElement)) {
        const body = el.querySelector('.modal-body, .drawer-body');
        const first = (body && focusable(body)[0]) || focusable(el)[0];
        if (first) first.focus();
        else {
          el.tabIndex = -1;
          el.focus();
        }
      }
    }
  };

  const onKey = (e: KeyboardEvent) => {
    const d = open[open.length - 1];
    const top = d?.el;
    if (!top || e.defaultPrevented) return;
    if (e.key === 'Escape') {
      // An open list (a combobox) closes first; the dialog waits for the next Escape
      if ((e.target as Element).closest?.('[aria-expanded="true"]')) return;
      // Same as pressing the X (or Cancel), so a busy (disabled) dialog stays open
      const close = closeButton(top);
      if (!close) return;
      // Keeps the dialogs' own Escape handlers from closing without asking
      e.preventDefault();
      e.stopPropagation();
      if (close.matches(':disabled')) return;
      if (!isClean(d)) return void askThenClose(close);
      confirmed = true;
      close.click();
      confirmed = false;
    } else if (e.key === 'Tab') {
      const items = focusable(top);
      if (!items.length) return e.preventDefault();
      const at = items.indexOf(document.activeElement as HTMLElement);
      const next = e.shiftKey ? (at <= 0 ? items.length - 1 : null) : at === -1 || at === items.length - 1 ? 0 : null;
      if (next === null) return;
      e.preventDefault();
      items[next].focus();
    }
  };

  const observer = new MutationObserver(sync);
  observer.observe(document.body, { childList: true, subtree: true });
  document.addEventListener('focusin', onFocus);
  document.addEventListener('keydown', onKey, true);
  document.addEventListener('click', onClick, true);
  document.addEventListener('input', onEdit, true);
  document.addEventListener('change', onEdit, true);
  return () => {
    observer.disconnect();
    document.removeEventListener('focusin', onFocus);
    document.removeEventListener('keydown', onKey, true);
    document.removeEventListener('click', onClick, true);
    document.removeEventListener('input', onEdit, true);
    document.removeEventListener('change', onEdit, true);
  };
}
