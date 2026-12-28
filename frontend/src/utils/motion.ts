// How Sync moves from page to page. KEEP IN STEP: the same moves as ORBIT, in orbit/web/northstar/shared/motion.js
//   in         opening something: the row you clicked opens up and becomes the page, and its name travels with it
//   out        going back: the page folds away into its row, and the list is where you left it
//   up, down   another page in the menu above or below this one
// Only position, outline and see-through-ness move, so it stays smooth on a laptop. How the rest looks is under "How Sync moves" in styles.css
export type Move = 'in' | 'out' | 'up' | 'down';

const EASE = 'cubic-bezier(.2, .8, .2, 1)';
const UNFOLD = 'cubic-bezier(.3, .9, .2, 1)';
const OPEN_MS = 480;
const FOLD_MS = 360;
const GLIDE_MS = 240;
/** How long a closing box, side panel or message takes to go. KEEP IN STEP: .leaving in styles.css */
export const LEAVE_MS = 180;

/** Nothing moves for anyone who asked their computer for less movement, or while the tab is hidden */
export const calm = () =>
  document.hidden ||
  typeof window.matchMedia !== 'function' ||
  typeof Element.prototype.animate !== 'function' ||
  window.matchMedia('(prefers-reduced-motion: reduce)').matches;

/* ---------- what kind of move ---------- */
const depth = (path: string) => path.split('/').filter(Boolean).length;
const section = (path: string) => path.split('/')[1] ?? '';

// Where a page is in the menu: the longest link it starts with, or -1
function menuPlace(path: string, menu: string[]): number {
  let best = -1;
  menu.forEach((to, i) => {
    const on = path === to || (to !== '/' && path.startsWith(`${to}/`));
    if (on && (best < 0 || to.length > menu[best].length)) best = i;
  });
  return best;
}

/** menu: the menu's links in order when the menu was clicked, or null when it wasn't */
export function moveKind(from: string, to: string, back: boolean, menu: string[] | null): Move {
  if (menu) return menuPlace(to, menu) < menuPlace(from, menu) ? 'up' : 'down';
  if (back) return depth(to) > depth(from) ? 'in' : 'out';
  return depth(to) < depth(from) && section(to) === section(from) ? 'out' : 'in';
}

/* ---------- the last thing clicked ---------- */
let clicked: { el: Element; at: number } | null = null;
document.addEventListener(
  'click',
  (e) => {
    const el = (e.target as Element).closest?.('a, button');
    clicked = el ? { el, at: Date.now() } : null;
  },
  true
);
const justClicked = () => (clicked && Date.now() - clicked.at < 1500 && clicked.el.isConnected ? clicked.el : null);

/* ---------- just before the page changes ---------- */
interface Words {
  say: string;
  box: DOMRect;
  size: number;
}
export interface Before {
  scroll: number;
  menu: string[] | null;
  nodes: Node[];
  box?: DOMRect;
  area?: DOMRect;
  from?: DOMRect;
  words: Words[];
}

const ROW = 'tr, .triage-item';

// The words inside something: what they say, where they are and how big
function wordsIn(el: Element, most: number): Words[] {
  const walk = document.createTreeWalker(el, NodeFilter.SHOW_TEXT);
  const found: Words[] = [];
  for (let t = walk.nextNode(); t && found.length < most; t = walk.nextNode()) {
    const say = t.nodeValue!.trim();
    if (!say) continue;
    const range = document.createRange();
    range.selectNodeContents(t);
    found.push({ say, box: range.getBoundingClientRect(), size: parseFloat(getComputedStyle(t.parentElement!).fontSize) });
  }
  return found;
}

// The part of the page panel that's on screen
function onScreen(page: Element): DOMRect {
  const r = (page.closest('.workspace-canvas') ?? page).getBoundingClientRect();
  const top = Math.max(r.top, 0);
  return new DOMRect(r.left, top, r.width, Math.max(0, Math.min(r.bottom, window.innerHeight) - top));
}

/** Everything the move needs from the page that's about to go */
export function before(page: HTMLElement): Before {
  const el = justClicked();
  const list = el?.closest('.nav-list');
  const base: Before = {
    scroll: window.scrollY,
    menu: list ? [...list.querySelectorAll('a')].map((a) => a.pathname) : null,
    nodes: [],
    words: [],
  };
  if (calm()) return base;
  const from = el && page.contains(el) ? (el.closest(ROW) ?? el) : null;
  return {
    ...base,
    nodes: [...page.childNodes],
    box: page.getBoundingClientRect(),
    area: onScreen(page),
    from: from?.getBoundingClientRect(),
    words: from ? wordsIn(from, 12) : [],
  };
}

/* ---------- the move ---------- */
/** Something React has taken away, put back for a moment as a picture nobody can click, tab to or hear.
    A form, so a ticked option in it can't untick one with the same name on the page */
export function ghost(className: string): HTMLFormElement {
  const g = document.createElement('form');
  g.className = className;
  g.inert = true;
  g.setAttribute('aria-hidden', 'true');
  return g;
}

let last: HTMLElement | null = null;
function oldPage(b: Before, above: boolean): HTMLElement | null {
  last?.remove();
  // React keeps the old page while a new one is still loading
  if (!b.box?.width || !b.area?.height || b.nodes.some((n) => n.isConnected)) return null;
  const g = ghost(above ? 'page-ghost above' : 'page-ghost');
  const inner = document.createElement('div');
  Object.assign(g.style, { left: `${b.area.left}px`, top: `${b.area.top}px`, width: `${b.area.width}px`, height: `${b.area.height}px` });
  Object.assign(inner.style, { left: `${b.box.left - b.area.left}px`, top: `${b.box.top - b.area.top}px`, width: `${b.box.width}px` });
  inner.append(...b.nodes);
  // Boxes over the page have their own way out, and a document preview would load again
  inner.querySelectorAll('.overlay, .overlay-center, iframe').forEach((x) => x.remove());
  g.append(inner);
  document.body.append(g);
  last = g;
  window.setTimeout(() => g.remove(), OPEN_MS + 200);
  return g;
}

// How far in from each side of a box another one is
const cutTo = (box: DOMRect, r: DOMRect, round: number) =>
  `inset(${r.top - box.top}px ${box.right - r.right}px ${box.bottom - r.bottom}px ${r.left - box.left}px round ${round}px)`;

// Waits until the new page has been drawn once, so the first drawing isn't a stutter in the middle of the move
function together(moves: Animation[]): void {
  moves.forEach((m) => m.pause());
  requestAnimationFrame(() => requestAnimationFrame(() => moves.forEach((m) => m.play())));
}

let opening: Animation | null = null;
function openOut(b: Before, page: HTMLElement): void {
  const title = page.querySelector<HTMLElement>('.record-title, h1');
  const now = title && wordsIn(title, 1)[0];
  const was = now && b.words.find((w) => w.say === now.say);
  const at = title?.getBoundingClientRect();
  const box = page.getBoundingClientRect();
  const area = onScreen(page);
  const g = oldPage(b, false);
  const open = page.animate(
    [
      { clipPath: cutTo(box, b.from!, 12), opacity: 0.2 },
      { opacity: 1, offset: 0.25 },
      { clipPath: cutTo(box, area, 18), opacity: 1 },
    ],
    { duration: OPEN_MS, easing: UNFOLD, fill: 'backwards' }
  );
  const moves = [open];
  if (g) moves.push(g.animate([{ opacity: 1 }, { opacity: 0 }], { duration: OPEN_MS * 0.55, easing: 'ease-out', fill: 'both' }));
  if (title && now && was && at) {
    const transformOrigin = `${now.box.left - at.left}px ${now.box.top - at.top}px`;
    const transform = `translate(${was.box.left - now.box.left}px, ${was.box.top - now.box.top}px) scale(${was.size / now.size})`;
    moves.push(
      title.animate([{ transformOrigin, transform }, { transformOrigin, transform: 'none' }], {
        duration: OPEN_MS,
        easing: UNFOLD,
        fill: 'backwards',
      })
    );
  }
  // Solid while it opens, so the old page doesn't show through the new one
  opening = open;
  page.dataset.opening = '';
  const done = () => {
    if (opening === open) delete page.dataset.opening;
  };
  open.finished.then(done, done);
  together(moves);
}

// Folds into the row the page came from. False when that row isn't on screen, and the page just settles instead
function foldAway(b: Before, from: string, page: HTMLElement): boolean {
  if (!b.box || !b.area) return false;
  const area = onScreen(page);
  const row = [...page.querySelectorAll('a')]
    .filter((a) => a.pathname === from)
    .map((a) => (a.closest(ROW) ?? a).getBoundingClientRect())
    .find((r) => r.width > 0 && r.bottom > area.top + 20 && r.top < area.bottom - 20);
  const g = row && oldPage(b, true);
  if (!row || !g) return false;
  together([
    g.animate(
      [
        { clipPath: 'inset(0px 0px 0px 0px round 18px)', opacity: 1 },
        // Solid until it's nearly there, so the two pages are never read on top of each other
        { opacity: 1, offset: 0.7 },
        { clipPath: cutTo(b.area, row, 12), opacity: 0 },
      ],
      { duration: FOLD_MS, easing: UNFOLD, fill: 'both' }
    ),
    page.animate([{ opacity: 0 }, { opacity: 1 }], { duration: FOLD_MS, easing: UNFOLD, fill: 'backwards' }),
  ]);
  return true;
}

// Where the new page comes from when there's no row to open or fold into
const FROM: Record<Move, string> = {
  in: 'scale(.985)',
  out: 'scale(1.015)',
  down: 'translateY(18px)',
  up: 'translateY(-18px)',
};

/** Straight after the page changed, once it's scrolled to its place */
export function playMove(kind: Move, b: Before, from: string, page: HTMLElement): void {
  if (calm()) return;
  page.getAnimations().forEach((a) => a.cancel());
  if (kind === 'in' && b.from) return openOut(b, page);
  if (kind === 'out' && foldAway(b, from, page)) return;
  last?.remove();
  const top = page.getBoundingClientRect().top;
  page.animate(
    [
      { opacity: 0, transform: FROM[kind], transformOrigin: `50% ${Math.round(window.innerHeight / 3 - top)}px` },
      { opacity: 1, transform: 'none', transformOrigin: `50% ${Math.round(window.innerHeight / 3 - top)}px` },
    ],
    { duration: GLIDE_MS, easing: EASE }
  );
}

/** The menu's highlight, gliding from one item to the next */
export function glide(el: HTMLElement, fromY: number, toY: number): void {
  if (calm() || fromY === toY) return;
  el.animate([{ transform: `translateY(${fromY}px)` }, { transform: `translateY(${toY}px)` }], { duration: GLIDE_MS, easing: EASE });
}
