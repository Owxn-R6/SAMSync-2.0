// How ORBIT moves: going from page to page, the menu gliding, and pop-ups closing. How it all looks and how long it takes is in styles/22-motion.css
/* ============================================================ MOTION
   Every move to a different page goes through go(), which works out what kind of move it is:
     in     opening something (a customer, a door, a team from the Briefing): a soft burst from where you clicked, and the page grows out of it
     out    going back: the page settles back, and the list is where you left it
     up, down       another page in the menu above or below this one
     prev, next     another tab on the same page
     enter, leave   signing in and out
   Anyone who has asked Windows for less movement gets none of this: pages simply change. */
const calm = () => document.hidden || matchMedia('(prefers-reduced-motion: reduce)').matches;
const EASE = 'cubic-bezier(.2,.8,.2,1)';

/* ---------- where you are ---------- */
// The name of the place on screen, for remembering how far down it was scrolled
const placeNow = () => [S.view, S.team, S.tt, S.at, S.ep, S.srcv, S.cp, S.cust, S.set, S.mode].map((x) => x || '').join('|');
// How deep into a page you are. Going deeper is "in", coming back is "out"
const depthNow = () => (S.view === 'customers' && S.cp ? 1 : 0) + (S.view === 'sources' && S.srcv ? 1 : 0) + (S.cust ? 2 : 0) + (S.set ? 4 : 0);
// The place's position in the menu, from the top. TO ADD A PAGE: put its name here in the same order as the menu (shell in menu.js)
const menuPos = () => { const t = TEAMS.findIndex((T) => T.k === S.team); return S.view === 'team' ? 10 + t + (TEAMS[t].menu.indexOf(menuOn(TEAMS[t])) + 1) / 10 : { brief: 0, customers: 1, work: 2, platform: 3, people: 30, sources: 31 }[S.view]; };
// The tab's position on a page that has tabs along the top: Team actions and Engagement
const tabPos = () => (S.view === 'work' ? TEAMS.findIndex((T) => T.k === actTeam()) : S.view === 'team' && S.tt === 'eng' ? teamOf(S.team).eng.indexOf(engAt(teamOf(S.team))) : 0);
const SCROLLS = {};   // how far down each place was, by its name
// CLICK: the last thing clicked, where, and its colour. A button's colour is --av (a customer), --tc or --c (a team)
let CLICK = null;
document.addEventListener('click', (e) => {
  const el = e.target.closest('button, [data-open], [data-act]'); if (!el) { CLICK = null; return; }
  const b = el.getBoundingClientRect(), st = getComputedStyle(el), keys = e.clientX || e.clientY;   // opened with the keyboard: use the middle of the button
  CLICK = { el, at: Date.now(), x: keys ? e.clientX : b.left + b.width / 2, y: keys ? e.clientY : b.top + b.height / 2, col: st.getPropertyValue('--av') || st.getPropertyValue('--tc') || st.getPropertyValue('--c') || 'var(--pink)' };
}, true);

/* ---------- moving ---------- */
// Use go() to move to a different page, and draw() or quietDraw() to refresh the one you're on. E.g. go(() => { S.view = 'customers'; })
function go(change) {
  const was = { in: S.in, place: placeNow(), depth: S.in && depthNow(), menu: S.in && menuPos(), tab: S.in && tabPos(), cust: S.cust }, main = () => document.querySelector('.main');
  if (main()) SCROLLS[was.place] = main().scrollTop;
  const hit = CLICK && Date.now() - CLICK.at < 1500 && CLICK, inPage = !!(hit && hit.el.closest('.canvas, #peek, #askwrap'));
  const run = () => { closePeek(true); shut('askwrap', true); change(); draw(); };
  const kind = () => {
    if (!was.in || !S.in) return S.in ? 'enter' : was.in ? 'leave' : 'next';
    const d = depthNow() - was.depth, m = menuPos() - was.menu;
    if (d) return d > 0 ? 'in' : 'out';
    if (m) return inPage ? 'in' : m > 0 ? 'down' : 'up';
    return tabPos() < was.tab ? 'prev' : 'next';
  };
  // Back on a list: to where it was. Anywhere else: to the top
  const place = (k) => { if (main()) main().scrollTop = k === 'out' ? SCROLLS[placeNow()] || 0 : 0; };
  if (calm() || !document.startViewTransition) { run(); place(kind()); return; }
  // A customer's badge travels between the list and their page. This is the one it sets off from
  const from = hit && !was.cust ? hit.el.querySelector('.cav') || document.querySelector('#peek .cav') : document.querySelector('.chead .cav'); if (from) from.style.viewTransitionName = 'badge';
  shift(() => {
    const oldTop = document.querySelector('.page')?.getBoundingClientRect().top || 0;
    run(); const k = kind(), doc = document.documentElement; place(k);
    const page = document.querySelector('.page')?.getBoundingClientRect(), to = S.cust !== was.cust && (S.cust ? document.querySelector('.chead .cav') : [...document.querySelectorAll('.page [data-c]')].find((b) => b.dataset.c === was.cust)?.querySelector('.cav'));
    if (to) to.style.viewTransitionName = 'badge';
    // --dy keeps the old page still while the new one opens at a different height. --gx and --gy are the point it grows from
    if (page) { const set = (n, v) => doc.style.setProperty(n, `${Math.round(v)}px`); set('--dy', oldTop - page.top); set('--gx', (hit ? hit.x : innerWidth / 2) - page.left); set('--gy', (hit ? hit.y : innerHeight / 3) - page.top); }
    if (k === 'in' && hit) burst(hit);
    return k;
  }, was.in);
}
// Runs a change as one smooth move. change gives back what kind it was. stay: the menu and the page's frame hold still, and only what's inside moves
let MOVE = 0, MOVING = null;
function shift(change, stay) {
  const id = ++MOVE, doc = document.documentElement; let vt;
  const tidy = () => { if (id !== MOVE) return; MOVING = null; delete doc.dataset.go; delete doc.dataset.stay; document.querySelector('.burst')?.remove(); document.querySelectorAll('.cav').forEach((b) => (b.style.viewTransitionName = '')); };
  vt = document.startViewTransition(() => { document.querySelector('.burst')?.remove(); const k = change(); doc.dataset.go = k; if (stay && S.in && k !== 'theme') doc.dataset.stay = '1'; else delete doc.dataset.stay; });
  MOVING = vt; vt.ready.catch(() => {}); vt.updateCallbackDone.catch((e) => console.error(e)); vt.finished.then(tidy, tidy);   // ready fails when the window is hidden, or another move starts first. Both are fine
}
// While a move is playing the browser shows a picture of the page, so a click lands on nothing. This finishes the move at once and passes the click on, so nobody ever has to wait
document.addEventListener('click', (e) => {
  if (!MOVING || e.target !== document.documentElement) return; const x = e.clientX, y = e.clientY;
  const pass = () => { const el = document.elementFromPoint(x, y); if (!el || el === document.documentElement) return; el.closest('input, textarea, select')?.focus(); el.dispatchEvent(new MouseEvent('click', { bubbles: true, cancelable: true, clientX: x, clientY: y })); };
  MOVING.finished.then(pass, pass); MOVING.skipTransition();
});
// The soft glow that opens out from where you clicked, in the colour of what you opened
function burst(hit) { const b = document.createElement('div'); b.className = 'burst'; b.innerHTML = '<i></i>'; b.style.cssText = `left:${hit.x}px;top:${hit.y}px;--bc:${hit.col};--cut:${Math.max(0, 360 - (hit.x - (document.querySelector('.canvas')?.getBoundingClientRect().left || 0)))}px`; document.body.appendChild(b); }

/* ---------- the menu: the highlight slides to its new place, and a team's choices drop down, instead of everything jumping ---------- */
const menuKey = (b) => b.dataset.view || (b.dataset.teamGo ? `${b.dataset.teamGo}:${b.dataset.tt || ''}` : b.textContent);
const menuItems = () => [...root.querySelectorAll('.side .nav, .side .subnav button, .side .grp')];
const pillBox = () => { const on = root.querySelector('.side .nav.on, .side .subnav button.on'); return on && { x: on.offsetLeft, y: on.offsetTop, w: on.offsetWidth, h: on.offsetHeight }; };
const pillFrame = (p) => ({ transform: `translate(${p.x}px, ${p.y}px)`, width: `${p.w}px`, height: `${p.h}px` });
// Where everything is, just before a redraw
const menuWas = () => { const s = root.querySelector('.side'); return s && { top: s.scrollTop, pill: pillBox(), at: new Map(menuItems().map((b) => [menuKey(b), b.offsetTop])) }; };
// Straight after it: put the highlight in place, and glide whatever moved
function menuNow(was) {
  const s = root.querySelector('.side'); if (!s) return; const pill = document.createElement('i'), p = pillBox(); pill.className = 'navpill'; s.prepend(pill);
  if (p) Object.assign(pill.style, pillFrame(p)); else pill.hidden = true;
  if (!was) return; s.scrollTop = was.top; if (calm()) return;
  const t = { duration: 260, easing: EASE };
  if (p && was.pill && (p.y !== was.pill.y || p.x !== was.pill.x)) pill.animate([pillFrame(was.pill), pillFrame(p)], t);
  let i = 0;
  menuItems().forEach((b) => { const y = was.at.get(menuKey(b));
    if (y == null) b.animate([{ opacity: 0, transform: 'translateY(-6px)' }, { opacity: 1, transform: 'none' }], { ...t, duration: 200, delay: 16 * i++, fill: 'backwards' });
    else if (y !== b.offsetTop) b.animate([{ transform: `translateY(${y - b.offsetTop}px)` }, { transform: 'none' }], t); });
}
window.addEventListener('resize', () => { const el = root.querySelector('.navpill'), p = pillBox(); if (el && p) Object.assign(el.style, pillFrame(p)); });

/* ---------- pop-ups, panels and lists ---------- */
// Closes a pop-up by its id: it fades away, then it's really gone. now: straight away. Use this, never remove(), so nothing vanishes with a snap
function shut(id, now) {
  const el = document.getElementById(id); if (!el || (el.classList.contains('closing') && !now)) return;
  if (now || calm()) { el.remove(); return; }
  el.classList.add('closing'); setTimeout(() => el.remove(), 190);
}
// Lists that redraw themselves when a filter, tab or fold is clicked settle into place. Typing in a search doesn't do this, so the list stays still while you type
// TO ADD ONE: the label on the button, then the list it redraws
const SETTLE = { '[data-tf], [data-tv], [data-tfold]': '#tlist', '[data-lf], [data-lfold]': '#ranklist', '[data-mine], [data-more]': '#acts', '[data-pm]': '#ilist', '[data-csort]': '#clist', '[data-sf]': '#slist', '[data-dujfold]': '#dujlist', '[data-act="raiseprev"], [data-act="raiseedit"]': '.redit:not([hidden]), .rprev:not([hidden])' };
document.addEventListener('click', (e) => {
  const hit = Object.keys(SETTLE).find((k) => e.target.closest(k)); if (!hit || calm()) return;
  requestAnimationFrame(() => document.querySelector(SETTLE[hit])?.animate([{ opacity: .25, transform: 'translateY(6px)' }, { opacity: 1, transform: 'none' }], { duration: 260, easing: EASE }));
});
