// ORBIT on a phone: the bar along the bottom, the menu that slides up from it, and a team's pages along the top
/* ============================================================ ON A PHONE (Rob, 28 Dec 2026)
   There's one ORBIT, not two. A phone gets the same pages, buttons and menu as a laptop: styles/33-phone.css lays them out for a narrow screen, and this file adds the few things a thumb needs.
   Nothing here shows on a laptop. phBar and phPages are always on the page but hidden, so turning a phone on its side, or making a window narrow, just works.
   The menu is the same one (shell in menu.js), so a page added there is on phones too, without doing anything here. */
// KEEP IN STEP: the first line of 33-phone.css, and tests/phone.test.js checks they match. The second half is a phone on its side: short, and used with a finger
const PHONE = matchMedia('(max-width: 760px), (max-height: 500px) and (pointer: coarse)');

// The bar: the three places people go most, and everything else behind Menu
function phBar() {
  const at = S.cust || S.view === 'customers' ? 'customers' : S.view === 'brief' ? 'brief' : S.view === 'team' && S.team === ME.home ? 'team' : 'more', T = ME.home && ME.areas.includes(ME.home) ? teamOf(ME.home) : null, hot = hotCust().length;
  const b = (k, data, icon, word, more = '') => `<button class="${at === k ? 'on' : ''}" ${data} ${at === k ? 'aria-current="page"' : ''}>${icon}<span>${word}</span>${more}</button>`;
  return `<nav class="phbar" aria-label="Main pages">${b('brief', 'data-view="brief"', ic('home'), 'Home')}${b('customers', 'data-view="customers"', ic('users'), 'Customers', hot ? `<i class="ph-hot" title="${plural(hot, 'HOT customer')}">${hot}</i>` : '')}${T ? b('team', `data-team-go="${T.k}"`, `<span class="tdot" style="--c:${T.c}"></span>`, menuName(T)) : ''}<button class="ph-more ${at === 'more' ? 'on' : ''}" data-phmenu="1" aria-expanded="false" aria-controls="menu"><i class="ph-lines" aria-hidden="true"></i><span>Menu</span></button></nav>`;
}
// The pages of the team you're in, along the top: on a laptop they drop down in the menu
function phPages() {
  const T = S.view === 'team' && !S.cust && !S.set && teamOf(S.team), at = T && menuOn(T); if (!T || T.menu.length < 2) return '';
  return `<div class="phpages" style="--tc:${T.c}" role="group" aria-label="${T.n}">${T.main ? '' : `<button class="${at ? '' : 'on'}" data-team-go="${T.k}">${menuName(T)}</button>`}${T.menu.map((k) => `<button class="${at === k ? 'on' : ''}" data-team-go="${T.k}" data-tt="${k}" ${at === k ? 'aria-current="page"' : ''}>${menuWord(T, k)}</button>`).join('')}</div>`;
}

/* ---------- the menu, sliding up ---------- */
// Open is a class on the body, not part of the page, so choosing something redraws the page while the menu slides away
const phOpen = () => document.body.classList.contains('ph-open');
function phMenu(open) {
  if (open === phOpen()) return; document.body.classList.toggle('ph-open', open); const b = document.querySelector('.ph-more'); if (!b) return;
  b.setAttribute('aria-expanded', open); b.querySelector('span').textContent = open ? 'Close' : 'Menu'; if (open) { closeLook(true); document.querySelector('.side').scrollTop = 0; } else b.focus({ preventScroll: true });
}
document.addEventListener('click', (e) => {
  const t = e.target; if (t.closest('[data-phmenu]')) { phMenu(!phOpen()); return; }
  // Anything in the menu that goes somewhere closes it. Light and Dark, your name and the list of platforms don't. Neither does a press on the menu itself
  if (phOpen() && (!t.closest('.side') || t.closest('.side :is([data-ask], [data-view], [data-team-go], [data-present], [data-trailer], [data-news], [data-pp], [data-paint], a)'))) phMenu(false);
}, true);
document.addEventListener('keydown', (e) => { if (e.key === 'Escape' && phOpen()) { e.stopImmediatePropagation(); e.preventDefault(); phMenu(false); } }, true);
PHONE.addEventListener('change', () => { if (phOpen()) phMenu(false); });
// Pulling the menu down by its top closes it, the way people expect
let phPull = null;
document.addEventListener('pointerdown', (e) => { const s = phOpen() && e.target.closest?.('.side'); phPull = s && e.clientY - s.getBoundingClientRect().top < 44 ? { y: e.clientY, s } : null; });
document.addEventListener('pointermove', (e) => { if (phPull) phPull.s.style.transform = `translateY(${Math.max(0, e.clientY - phPull.y)}px)`; }, { passive: true });
['pointerup', 'pointercancel'].forEach((k) => document.addEventListener(k, (e) => { if (!phPull) return; const { y, s } = phPull; phPull = null; s.style.transform = ''; if (e.clientY - y > 70) phMenu(false); }));

// After every draw: the page you're on is showing in the row along the top, not off the side of it
function phAfter() { if (PHONE.matches) document.querySelectorAll('.phpages .on, .cl-tabs [aria-selected="true"]').forEach((on) => { const a = on.getBoundingClientRect(), b = on.parentElement.getBoundingClientRect(); on.parentElement.scrollLeft += a.left + a.width / 2 - b.left - b.width / 2; }); }

/* ---------- swiping through Present and Team Day ---------- */
// The same as pressing Next or Back. Something on a slide that slides sideways itself keeps its own swipes, and the last slide stays put: Finish is a button, so nobody leaves by accident
let phSwipe = null;
document.addEventListener('pointerdown', (e) => { const p = e.pointerType === 'touch' && e.target.closest?.('#prstage'); let own = false; for (let x = p ? e.target : null; x && x !== p; x = x.parentElement) own = own || (x.scrollWidth > x.clientWidth + 4 && /auto|scroll/.test(getComputedStyle(x).overflowX)); phSwipe = p && !own ? { x: e.clientX, y: e.clientY } : null; });
document.addEventListener('pointerup', (e) => { if (!phSwipe) return; const x = e.clientX - phSwipe.x, y = e.clientY - phSwipe.y; phSwipe = null; if (Math.abs(x) < 60 || Math.abs(x) < Math.abs(y) * 1.6 || (x < 0 && prLast())) return;
  const b = document.querySelector(x < 0 ? '#present :is([data-prnext], [data-tdnext])' : '#present :is([data-prback], [data-tdback])'); if (b && !b.disabled) b.click(); });
document.addEventListener('pointercancel', () => { phSwipe = null; });

/* ---------- press and hold: Quick Look ---------- */
// A mouse rests on a customer's name to see how they're doing (quick-look.js). A finger presses and holds their row, and letting go doesn't open their page
let phHold = 0, phHeld = false, phAt = null;
const phLet = () => { clearTimeout(phHold); phHold = 0; };
document.addEventListener('pointerdown', (e) => {
  phHeld = false; phLet(); if (e.pointerType !== 'touch' || !S.in || e.target.closest?.('input, textarea, select, .look')) return;
  const at = nameAt(e.target) || rowName(e.target.closest?.(LOOK_ROWS)); if (!at) return; phAt = { x: e.clientX, y: e.clientY };
  phHold = setTimeout(() => { phHold = 0; if (!at.el.isConnected) return; phHeld = true; openLook(at.el, at.c); navigator.vibrate?.(12); }, 480);
});
document.addEventListener('pointermove', (e) => { if (phHold && Math.hypot(e.clientX - phAt.x, e.clientY - phAt.y) > 10) phLet(); }, { passive: true });
['pointerup', 'pointercancel'].forEach((k) => document.addEventListener(k, phLet));
document.addEventListener('click', (e) => { if (!phHeld) return; phHeld = false; if (e.target.closest?.('.look')) return; e.preventDefault(); e.stopImmediatePropagation(); }, true);
document.addEventListener('contextmenu', (e) => { if (phHeld || phHold) e.preventDefault(); });   // Android's own menu for a long press