// Focus management for every dialog in the app (WCAG 2.1 AA: 2.1.2, 2.4.3), in one place so new ones get it too.
// A dialog is any .modal, .drawer or .cmdk-modal: move focus in, keep Tab inside, Escape closes, focus goes back.
const DIALOG = '.modal, .drawer, .cmdk-modal';
const FOCUSABLE =
  'a[href], button:not([disabled]), input:not([disabled]):not([type="hidden"]), select:not([disabled]), textarea:not([disabled]), [tabindex]:not([tabindex="-1"])';
const CLOSE = '.modal-header [aria-label^="Close"], .drawer-header [aria-label^="Close"], .cmdk-input-row [aria-label^="Close"]';

const focusable = (el: Element) =>
  [...el.querySelectorAll<HTMLElement>(FOCUSABLE)].filter((n) => !n.closest('[hidden]'));

let ids = 0;

export function installDialogFocus(): () => void {
  let open: { el: HTMLElement; opener?: HTMLElement }[] = [];
  // Recent focus, because an autoFocus field takes focus before we see its dialog
  let recent: HTMLElement[] = [];

  const onFocus = (e: FocusEvent) => {
    recent = [e.target as HTMLElement, ...recent].slice(0, 10);
  };

  const sync = () => {
    const now = [...document.querySelectorAll<HTMLElement>(DIALOG)];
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
      open.push({ el, opener: recent.find((n) => n.isConnected && !el.contains(n)) });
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
    const top = open[open.length - 1]?.el;
    if (!top || e.defaultPrevented) return;
    if (e.key === 'Escape') {
      // Same as pressing the X (or Cancel), so a busy (disabled) dialog stays open
      const close =
        top.querySelector<HTMLElement>(CLOSE) ??
        [...top.querySelectorAll<HTMLElement>('.modal-header button, .modal-footer button')].find((b) =>
          /^(Cancel|Close)$/.test(b.textContent!.trim())
        );
      close?.click();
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
  document.addEventListener('keydown', onKey);
  return () => {
    observer.disconnect();
    document.removeEventListener('focusin', onFocus);
    document.removeEventListener('keydown', onKey);
  };
}
