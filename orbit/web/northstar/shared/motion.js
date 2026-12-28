// How ORBIT moves: going from page to page, the menu gliding, and pop-ups closing. How it all looks and how long it takes is in styles/22-motion.css
/* ============================================================ MOTION
   Every move to a different page goes through go(), which works out what kind of move it is:
     in     opening something (a customer, a door, a team from Home): what you clicked opens up and becomes the page. Its name and score travel with it, and the light ripples out
     out    going back: the page folds away into the row or door it came from, and the list is where you left it
     up, down       another page in the menu above or below this one
     prev, next     another tab on the same page
     enter, leave   signing in and out
   Anyone who has asked Windows for less movement gets none of this: pages simply change. */
const calm = () => document.hidden || matchMedia('(prefers-reduced-motion: reduce)').matches;
const EASE = 'cubic-bezier(.2,.8,.2,1)';

/* ---------- where you are ---------- */
// The name of the place on screen, for remembering how far down it was scrolled
const placeNow = () => [S.view, S.team, S.tt, S.ep, S.srcv, S.cp, S.cust, S.set, S.mode].map((x) => x || '').join('|');
// How deep into a page you are. Going deeper is "in", coming back is "out"
const depthNow = () => (S.home ? 1 : 0) + (S.view === 'sources' && S.srcv ? 1 : 0) + (S.cust ? 2 : 0) + (S.set ? 4 : 0);
// The place's position in the menu, from the top. TO ADD A PAGE: put its name here in the same order as the menu (shell in menu.js)
const menuPos = () => { const t = TEAMS.findIndex((T) => T.k === S.team); return S.view === 'team' ? 10 + t + (TEAMS[t].menu.indexOf(menuOn(TEAMS[t])) + 1) / 10 : { brief: 0, customers: 1, platform: 3, scoring: 4, people: 30, sources: 31 }[S.view]; };
// The tab's position on a page that has tabs along the top: Engagement
const tabPos = () => { const T = S.view === 'team' && S.tt === 'eng' && teamOf(S.team); return T && T.eng ? T.eng.indexOf(engAt(T)) : 0; };   // Customer Journey's Engagement has none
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
  const was = { in: S.in, place: placeNow(), depth: S.in && depthNow(), menu: S.in && menuPos(), tab: S.in && tabPos(), ...S }, main = () => document.querySelector('.main');
  if (main()) SCROLLS[was.place] = main().scrollTop; placeLeave();
  const hit = CLICK && Date.now() - CLICK.at < 1500 && CLICK, inPage = !!(hit && hit.el.closest('.canvas, #peek, .look, #live'));
  const snap = calm() || !S.in ? null : snapNow(inPage ? hit.el : null);   // before anything changes
  const run = () => { closePeek(true); change(); if (S.cust !== was.cust) { S.cv = null; S.sv = null; S.svcv = null; S.jnv = null; if (S.jn) { S.jn.stop = ''; S.jn.more.pm = 0; } } placeMore(); draw(); placeKeep(true); };   // a customer's page always opens on its first tab, with nothing ticked
  const kind = () => {
    if (!was.in || !S.in) return S.in ? 'enter' : was.in ? 'leave' : 'next';
    const d = depthNow() - was.depth, m = menuPos() - was.menu;
    if (m && hit && !inPage) return m > 0 ? 'down' : 'up';   // the menu
    if (d) return d > 0 ? 'in' : 'out';
    if (m) return inPage ? 'in' : m > 0 ? 'down' : 'up';
    return tabPos() < was.tab ? 'prev' : 'next';
  };
  // Back on a list, or the browser's Back and Forward (places.js): to where it was. Anywhere else: to the top
  const place = (k) => { if (main()) main().scrollTop = k === 'out' || PLACE.pop ? SCROLLS[placeNow()] || 0 : 0; };
  run(); const k = kind(); place(k);
  if (calm()) return;
  // SPEED: only the page and the one before it move, and only their outline, position and see-through-ness, which any laptop draws
  // without effort. (It used to photograph the whole screen for each move, which stuttered badly in Chrome on laptops.)
  const id = ++MOVE, doc = document.documentElement, page = document.querySelector('.page'); doc.dataset.go = k;
  setTimeout(() => { if (id === MOVE) delete doc.dataset.go; }, 320);
  if (!page) return;
  if (k === 'in' && hit) lightRipple(hit.x, hit.y);
  if (snap && k === 'in' && snap.from) { openOut(snap, page); return; }
  if (snap && k === 'out' && foldAway(snap, was, page)) return;
  const r = page.getBoundingClientRect(); page.style.transformOrigin = `${Math.round((hit ? hit.x : innerWidth / 2) - r.left)}px ${Math.round((hit ? hit.y : innerHeight / 3) - r.top)}px`;
  page.animate([{ opacity: 0, transform: PAGE_FROM[k] || 'none' }, { opacity: 1, offset: .55 }, { opacity: 1, transform: 'none' }], { duration: 260, easing: EASE });
}
// Where the new page comes from, for each kind of move
const PAGE_FROM = { in: 'scale(.97)', out: 'scale(1.02)', down: 'translateY(18px)', enter: 'translateY(18px)', up: 'translateY(-18px)', leave: 'translateY(-18px)', next: 'translateX(24px)', prev: 'translateX(-24px)' };
// The Light/Dark switch: the whole screen cross-fades into the new colours. It's the one move that still photographs the screen, and it's rare
let MOVE = 0, MOVING = null;
function shift(change) {
  const id = ++MOVE, doc = document.documentElement; let vt;
  const tidy = () => { if (id !== MOVE) return; MOVING = null; delete doc.dataset.go; };
  vt = document.startViewTransition(() => { doc.dataset.go = change(); });
  MOVING = vt; vt.ready.catch(() => {}); vt.updateCallbackDone.catch((e) => console.error(e)); vt.finished.then(tidy, tidy);   // ready fails when the window is hidden, or another move starts first. Both are fine
}
// While a move is playing the browser shows a picture of the page, so a click lands on nothing. This finishes the move at once and passes the click on, so nobody ever has to wait
document.addEventListener('click', (e) => {
  if (!MOVING || e.target !== document.documentElement) return; const x = e.clientX, y = e.clientY;
  const pass = () => { const el = document.elementFromPoint(x, y); if (!el || el === document.documentElement) return; el.closest('input, textarea, select')?.focus(); el.dispatchEvent(new MouseEvent('click', { bubbles: true, cancelable: true, clientX: x, clientY: y })); };
  MOVING.finished.then(pass, pass); MOVING.skipTransition();
});

/* ---------- opening up, and folding away ---------- */
const OPEN_MS = 620, FOLD_MS = 440, UNFOLD = 'cubic-bezier(.3,.9,.2,1)';
// The first words inside something: what they say, where they are and how big. Measured round the words themselves, not the box they're in
function wordsOf(el) {
  const w = document.createTreeWalker(el, NodeFilter.SHOW_TEXT); let t; while ((t = w.nextNode()) && !t.nodeValue.trim());
  if (!t) return null; const r = document.createRange(); r.selectNodeContents(t); return { say: t.nodeValue.trim(), box: r.getBoundingClientRect(), size: parseFloat(getComputedStyle(t.parentElement).fontSize) };
}
// What can travel between two pages: names and scores
const TRAVELS = 'h1, h2, h3, b, .sc';
// Everything the move needs from the page that's about to go. el: what was clicked, or nothing when going back
function snapNow(el) {
  const main = document.querySelector('.main'), page = document.querySelector('.page'); if (!main || !page) return null;
  // Opened from a panel or box on top of the page: the whole box opens, not just its button
  const from = el && (el.closest('#peek aside, .look, .openup button') || el), names = from ? (el.matches('tr, .trow, .crow, .cu, .cu-h') ? el : from) : page;
  return { busy: !!page.closest('.busy'), main: main.getBoundingClientRect(), box: page.getBoundingClientRect(), page, from: from && from.getBoundingClientRect(),
    words: [...names.querySelectorAll(from ? TRAVELS : 'h1, .cl-ring b')].slice(0, 12).map(wordsOf).filter(Boolean) };
}
// The old page, kept for the half second it takes to go. draw() has already taken it off the screen, so this puts it back as a picture nobody can click
function ghost(snap, above) {
  const g = document.createElement('div'), p = snap.page, m = snap.main; g.className = 'ghost' + (above ? ' above' : '') + (snap.busy ? ' busy' : ''); g.inert = true; g.setAttribute('aria-hidden', 'true');
  // The space round .main: 14px on a laptop, none on a phone
  const room = getComputedStyle(document.querySelector('.main')), up = parseFloat(room.paddingTop) || 0; Object.assign(g.style, { left: `${m.left}px`, top: `${m.top + up}px`, width: `${m.width - (parseFloat(room.paddingRight) || 0)}px`, height: `${m.height - up - (parseFloat(room.paddingBottom) || 0)}px` });
  p.className = 'gpage'; Object.assign(p.style, { left: `${snap.box.left - m.left}px`, top: `${snap.box.top - m.top - up}px`, width: `${snap.box.width}px` });
  g.append(p); document.querySelector('.shell').append(g); setTimeout(() => g.remove(), OPEN_MS + 200); return g;
}
// A name or score flies from where it was to where it is now. Matched by what it says, so no page has to mark anything.
// Gives back what to start, so everything on the page is measured in one go before anything is added to it. SPEED: measuring and changing in turns made a laptop lay the page out again each time
function flights(snap, spots) {
  const list = [...spots].map((el) => { const now = wordsOf(el), was = now && now.box.width && snap.words.find((w) => w.say === now.say); return was && Math.abs(was.box.top - now.box.top) < innerHeight * 1.5 ? { el, now, was, b: el.getBoundingClientRect(), door: el.closest('.door, .vendor') } : null; }).filter(Boolean);
  return (ms) => list.map(({ el, now, was, b, door }) => {
    if (door) { door.style.zIndex = 3; setTimeout(() => (door.style.zIndex = ''), ms + 200); }   // over the doors round it
    const transformOrigin = `${now.box.left - b.left}px ${now.box.top - b.top}px`;
    return el.animate([{ transformOrigin, transform: `translate(${was.box.left - now.box.left}px, ${was.box.top - now.box.top}px) scale(${was.size / now.size})` }, { transformOrigin, transform: 'none' }], { duration: ms, easing: UNFOLD, fill: 'backwards' }); });
}
// A heading that's about to fly mustn't also be fading in
const settle = (spots) => spots.forEach((el) => el.closest('.reveal')?.classList.remove('reveal'));
// Holds a move still until the new page has been drawn once, then starts all of it together. The first drawing of a customer page takes a moment, and this way it's before the move, not a stutter in the middle
function together(moves) { moves.forEach((m) => m.pause()); requestAnimationFrame(() => requestAnimationFrame(() => moves.forEach((m) => m.play()))); }
// How far in from each side of a box another one is, as a clip-path
const cutTo = (box, r, round) => `inset(${r.top - box.top}px ${box.right - r.right}px ${box.bottom - r.bottom}px ${r.left - box.left}px round ${round}px)`;
function openOut(snap, page) {
  const spots = page.querySelectorAll('h1, .cl-ring b'); settle(spots); const box = page.getBoundingClientRect(), go = flights(snap, spots), g = ghost(snap);
  together([g.animate([{ opacity: 1, transform: 'none' }, { opacity: 0, transform: 'scale(.965)' }], { duration: 330, easing: 'ease-out', fill: 'both' }),
    page.animate([{ clipPath: cutTo(box, snap.from, 20), opacity: .2 }, { opacity: 1, offset: .3 }, { clipPath: cutTo(box, snap.main, 22), opacity: 1 }], { duration: OPEN_MS, easing: UNFOLD, fill: 'backwards' }), ...go(OPEN_MS)]);
}
// Going back. Finds the row or door the page came from and folds into it. Gives back false if it isn't on screen, and the page just settles instead
function foldAway(snap, was, page) {
  const is = (k, v) => (el) => el.dataset[k] === v, tries = was.set ? [] : was.cust ? [['c', was.cust], ['peek', was.cust], ['eng', was.cust]] : was.view === 'team' ? [['teamGo', was.team]] : was.view === 'sources' ? [['srcv', was.srcv]] : [];
  const seen = (el) => { const r = el.getBoundingClientRect(); return r.width && r.bottom > snap.main.top + 20 && r.top < snap.main.bottom - 20; };
  const to = tries.flatMap(([k, v]) => [...page.querySelectorAll(`[data-${k.replace(/[A-Z]/g, (x) => '-' + x.toLowerCase())}]`)].filter(is(k, v))).find(seen); if (!to) return false;
  const at = to.getBoundingClientRect(), go = flights(snap, to.querySelectorAll(TRAVELS)), g = ghost(snap, true), box = g.getBoundingClientRect(), full = 'inset(0px 0px 0px 0px round 22px)';
  together([g.animate([{ clipPath: full, opacity: 1 }, { opacity: .6, offset: .5 }, { clipPath: cutTo(box, at, 20), opacity: 0 }], { duration: FOLD_MS, easing: UNFOLD, fill: 'both' }),
    page.animate([{ opacity: 0 }, { opacity: 1 }], { duration: FOLD_MS, easing: UNFOLD, fill: 'backwards' }), ...go(FOLD_MS)]); return true;
}
// One step back, for Esc and the Back button at the top. False when there's nowhere to go back to. Settings and connections aren't left this way, because something may not be saved
function stepBack() {
  if (!S.in || S.set) return false;
  const how = S.cust ? () => (S.cust = null) : S.view === 'customers' && S.cp ? () => { S.cp = null; S.call = false; } : S.view === 'sources' && S.srcv ? () => (S.srcv = null) : S.home ? () => { S.home = false; S.view = 'brief'; S.tt = null; } : S.view === 'brief' && S.ask ? () => { S.ask = null; S.askt = ''; } : null;
  if (!how) return false; CLICK = null; go(how); return true;
}

/* ---------- signing in: the launch ---------- */
// Where the sign-in page's rings and logo are, just before it goes. Nothing when the sign-in page isn't showing (already signed in through SAMSync), or with less movement
function launchFrom() {
  const hero = document.querySelector('.signin .hero-logo'), brand = document.querySelector('.signin .brand'); if (!hero || calm()) return null;
  const box = (el) => { const r = el.getBoundingClientRect(); return { x: r.left, y: r.top, w: r.width, h: r.height }; }, wm = hero.querySelector('.wm');
  return { em: parseFloat(getComputedStyle(hero).fontSize), hero: box(hero), brand: box(brand), wm: box(wm), logo: wm.outerHTML };
}
// Straight after Home is drawn. The rings start exactly where they were, grow past the edges of the page round your greeting, and fade into it.
// SPEED: only position, size and see-through-ness move, on five things, for about a second. Nothing waits for it: Home can be clicked straight away
function launch(from) {
  const to = document.querySelector('.main'), side = document.querySelector('.side .logo .wm'); if (!from || !to) return;
  const el = document.createElement('div'), m = to.getBoundingClientRect(), cx = from.hero.x + from.hero.w / 2, cy = from.hero.y + from.hero.h / 2, ex = m.left + m.width / 2, ey = m.top + Math.min(260, m.height * .3);
  el.className = 'launch'; el.setAttribute('aria-hidden', 'true'); el.innerHTML = `<div class="lback"></div><i></i><i></i><i></i>${from.logo}`; document.body.appendChild(el);
  const back = el.querySelector('.lback'); Object.assign(back.style, { left: `${from.brand.x}px`, top: `${from.brand.y}px`, width: `${from.brand.w}px`, height: `${from.brand.h}px` });
  back.animate([{ opacity: 1 }, { opacity: 0 }], { duration: 420, easing: 'ease-out', fill: 'both' });
  // [how big it starts, in the logo's em (KEEP IN STEP with .ring a, b and c in 02-sign-in.css), how big it ends as a share of the page's width, how long it waits, how far it turns]
  [[4.2, .62, 0, 0], [6.6, .98, 60, 120], [9.4, 1.4, 120, -90]].forEach(([em, end, delay, turn], n) => {
    const i = el.querySelectorAll('i')[n], size = m.width * end, s = (from.em * em) / size;
    Object.assign(i.style, { width: `${size}px`, height: `${size}px`, left: `${ex - size / 2}px`, top: `${ey - size / 2}px` });
    i.animate([{ opacity: .9, transform: `translate(${cx - ex}px, ${cy - ey}px) scale(${s})` }, { opacity: .5, offset: .55 }, { opacity: 0, transform: `rotate(${turn}deg)` }], { duration: 1150, delay, easing: 'cubic-bezier(.22,.7,.2,1)', fill: 'both' });
  });
  const wm = el.querySelector('.wm'), b = side && side.getBoundingClientRect(); Object.assign(wm.style, { left: `${from.wm.x}px`, top: `${from.wm.y}px`, fontSize: `${from.em}px` });
  wm.animate(b && b.width ? [{ transform: 'none', opacity: 1 }, { opacity: 1, offset: .8 }, { transform: `translate(${b.left - from.wm.x}px, ${b.top - from.wm.y}px) scale(${b.height / from.wm.h})`, opacity: 0 }] : [{ opacity: 1 }, { opacity: 0 }], { duration: 720, easing: 'cubic-bezier(.5,0,.15,1)', fill: 'both' });
  setTimeout(() => el.remove(), 1400);
}

/* ---------- the menu: the highlight slides to its new place, and a team's choices drop down, instead of everything jumping ---------- */
const menuKey = (b) => b.dataset.view || (b.dataset.teamGo ? `${b.dataset.teamGo}:${b.dataset.tt || ''}` : b.textContent);
const menuItems = () => [...root.querySelectorAll('.side > .nav, .side .subnav button, .side .grp')];
const pillBox = () => { const on = root.querySelector('.side > .nav.on, .side .subnav button.on'); return on && { x: on.offsetLeft, y: on.offsetTop, w: on.offsetWidth, h: on.offsetHeight }; };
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
const SETTLE = { '[data-tp], [data-tf], [data-tv], [data-tmore]': '#tlist', '[data-lf], [data-lfold]': '#ranklist', '[data-mine], [data-more]': '#acts', '[data-pm]': '#ilist', '[data-csort], [data-call]': '#clist', '[data-sf]': '#slist', '[data-dujfold]': '#dujlist', '[data-readyall]': '#ready', '[data-act="raiseprev"], [data-act="raiseedit"]': '.redit:not([hidden]), .rprev:not([hidden])' };
document.addEventListener('click', (e) => {
  const hit = Object.keys(SETTLE).find((k) => e.target.closest(k)); if (!hit || calm()) return;
  requestAnimationFrame(() => document.querySelector(SETTLE[hit])?.animate([{ opacity: .25, transform: 'translateY(6px)' }, { opacity: 1, transform: 'none' }], { duration: 260, easing: EASE }));
});
