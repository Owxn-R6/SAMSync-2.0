// Issue #29: text typed but not saved survives a session timeout. Fields the user edited are copied to sessionStorage
// as the sign-in screen takes over, then put back as the same fields appear on the same page. A field is only filled
// while it still shows what it showed before the edit, so a newer saved value is never overwritten.
// Passwords, secrets and file inputs are never copied. KEEP IN STEP with the other app's copy.

const KEY = 'samsync_kept_text_v1';
const TEXT_TYPES = ['text', 'search', 'email', 'url', 'tel', 'number', 'date', 'datetime-local', 'time', 'month', 'week'];
const SECRET = /pass\s?word|passphrase|secret|token|api.?key|credential|connection.?string|one-time-code/i;

type Field = HTMLInputElement | HTMLTextAreaElement | HTMLSelectElement;
interface Kept {
  path: string;
  field: string;
  before: string;
  value: string;
}
interface Store {
  owner: string;
  fields: Kept[];
}

let owner = '';
const edited = new Map<Field, string>(); // field -> what it showed before the first edit
let stopRestoring = () => {};
const listeners = new Set<() => void>();

// A label wrapped round its field also contains the field's value and options, which must not be part of the name
function labelText(el: Field): string {
  const label = el.labels?.[0]?.cloneNode(true) as HTMLElement | undefined;
  label?.querySelectorAll('input, textarea, select').forEach((f) => f.remove());
  return label?.textContent?.trim() ?? '';
}

const labelOf = (el: Field) => el.getAttribute('aria-label') || labelText(el) || el.getAttribute('placeholder') || '';

function keepable(el: EventTarget | null): el is Field {
  if (el instanceof HTMLInputElement) {
    if (!TEXT_TYPES.includes(el.type) || el.hasAttribute('data-no-keep')) return false;
  } else if (!(el instanceof HTMLTextAreaElement || el instanceof HTMLSelectElement)) {
    return false;
  }
  return !SECRET.test(`${el.name} ${el.id} ${el.getAttribute('autocomplete') ?? ''} ${labelOf(el)}`);
}

/** Which field this is: its form or dialog, its name or label, and its position among fields that share those. */
function identify(el: Field): string {
  const describe = (f: Field) => {
    const box = f.closest('form, [role="dialog"]');
    return [box?.getAttribute('aria-label') ?? box?.id ?? '', f.tagName, f.name || labelOf(f) || f.id].join('|');
  };
  const mine = describe(el);
  const same = Array.from(document.querySelectorAll<Field>('input, textarea, select')).filter((f) => describe(f) === mine);
  return `${mine}|${same.indexOf(el)}`;
}

function read(): Store | null {
  try {
    return JSON.parse(window.sessionStorage.getItem(KEY) ?? 'null') as Store | null;
  } catch {
    return null;
  }
}

function write(store: Store | null): void {
  try {
    if (store && store.fields.length > 0) window.sessionStorage.setItem(KEY, JSON.stringify(store));
    else window.sessionStorage.removeItem(KEY);
  } catch {
    // Storage is unavailable or full: nothing is kept
  }
  listeners.forEach((notify) => notify());
}

function setValue(el: Field, value: string): void {
  // The prototype's setter, so React notices the change and updates its own state
  Object.getOwnPropertyDescriptor(Object.getPrototypeOf(el), 'value')?.set?.call(el, value);
  el.dispatchEvent(new Event('input', { bubbles: true }));
  el.dispatchEvent(new Event('change', { bubbles: true }));
}

function restore(): void {
  const store = read();
  if (!store || store.owner !== owner) return;
  const left = store.fields.slice();
  for (const el of Array.from(document.querySelectorAll<Field>('input, textarea, select'))) {
    if (!keepable(el) || el.disabled) continue;
    const field = identify(el);
    const i = left.findIndex((k) => k.path === window.location.pathname && k.field === field && k.before === el.value);
    if (i < 0) continue;
    const [kept] = left.splice(i, 1);
    edited.set(el, kept.before);
    setValue(el, kept.value);
  }
  if (left.length !== store.fields.length) write({ owner, fields: left });
}

export const draftKeeper = {
  /** Call once someone is signed in. Text kept for anyone else is thrown away. */
  signedIn(who: string): void {
    owner = who;
    const store = read();
    if (store && store.owner !== who) write(null);
    stopRestoring();
    // Fields arrive as pages load and dialogs open, so look again whenever the page changes
    const observer = new MutationObserver(() => {
      if (read()) restore();
    });
    observer.observe(document.body, { childList: true, subtree: true, attributes: true, attributeFilter: ['value', 'disabled'] });
    stopRestoring = () => observer.disconnect();
    restore();
  },
  /** Call when the session has ended, while the page is still on screen. */
  keep(): void {
    stopRestoring();
    const fields: Kept[] = [];
    edited.forEach((before, el) => {
      if (el.isConnected && el.value !== before) {
        fields.push({ path: window.location.pathname, field: identify(el), before, value: el.value });
      }
    });
    edited.clear();
    // Several calls can fail at once, and text not yet put back from last time still counts
    const earlier = (read()?.fields ?? []).filter((k) => !fields.some((f) => f.path === k.path && f.field === k.field));
    if (owner) write({ owner, fields: [...earlier, ...fields] });
  },
  /** Sign-out, or the user discarding what was kept. */
  clear(): void {
    edited.clear();
    write(null);
  },
  count: (): number => read()?.fields.length ?? 0,
  subscribe(notify: () => void): () => void {
    listeners.add(notify);
    return () => void listeners.delete(notify);
  },
};

if (typeof document !== 'undefined') {
  const remember = (e: Event) => {
    if (keepable(e.target) && !edited.has(e.target)) edited.set(e.target, e.target.value);
  };
  // Focus and press both come before the edit, so the value seen is the one being replaced
  document.addEventListener('focusin', remember, true);
  document.addEventListener('pointerdown', remember, true);
}
