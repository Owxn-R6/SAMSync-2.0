// Quick Look: rest on any customer's name and a small card shows how they're doing, without leaving the page
/* ============================================================ QUICK LOOK (Rob, 22 Dec 2026)
   Rest the pointer on a customer's name for a moment, or press Space on their row. Escape or moving away closes it. Clicking or Enter still opens their page.
   It works everywhere by itself: any bold text on a page that is exactly a customer's name. Nothing has to be marked.
   Only what ORBIT really has is shown. A line it has nothing for is left out, never shown as a dash or a nought.
   TO ADD A LINE: add one to lookLines */

// A small, already filled score ring: the same look as a customer page's (arc in helpers.js). Also used by the Live pill
const miniRing = (v, k) => { const C = 2 * Math.PI * 27; return `<span class="ring mring"><svg viewBox="0 0 64 64" aria-hidden="true"><circle class="bg" cx="32" cy="32" r="27"/>${arc(32, 27, k, v, 'fg', `stroke-dasharray="${C}" stroke-dashoffset="${C * (1 - v / 100)}"`)}</svg><b class="display">${v}</b></span>`; };
const LOOK_WORDS = { g: 'Healthy', a: 'Needs attention', r: 'Critical' };
// [what it is, what it says] for each thing ORBIT knows about them
function lookLines(c) {
  const own = CUST.includes(c), open = snCases().filter((k) => k.cust === c.n).length + CASES.filter((k) => k.cust === c.n && k.src !== 'ServiceNow').length, who = (c.contacts || []).find((p) => p[2]) || (c.contacts || [])[0], ends = c.ss && c.ss.renews ? new Date(c.ss.renews) : null;
  return [
    own && ['Engagement', `${c.e} out of 100`],
    own ? ['Renews', `in ${plural(c.ren, 'day')}`] : ends && !isNaN(ends) && ['Renews', ends.toLocaleDateString('en-GB', { day: 'numeric', month: 'short', year: 'numeric' })],
    (c.th || open > 0) && ['Open cases', open || 'None'],
    who && ['Main contact', E(who[0])], c.am && ['Account manager', E(c.am)],
  ].filter(Boolean);
}
let looking = null, lookTimer = 0;
function closeLook(now) {
  clearTimeout(lookTimer); if (!looking) return; const o = looking; looking = null; if (now || calm()) { o.remove(); return; }
  o.inert = true; o.animate([{ opacity: 1 }, { opacity: 0, transform: 'scale(.95)' }], { duration: 130, fill: 'forwards' }).onfinish = () => o.remove();
}
// el: the name it opens beside
function openLook(el, c) {
  closeLook(true); const v = c.th && c.th.score != null ? c.th.score : CUST.includes(c) && !inSetup(c) ? c.t : null, k = v == null ? '' : c.th ? thBand(c.th) : healthLvl(v), lines = lookLines(c), o = document.createElement('div');
  o.className = 'look ' + k; o.dataset.c = c.n; o.setAttribute('role', 'status');
  o.innerHTML = `<div class="lk-top">${v == null ? badge(c.n, logoOf(c), true) : miniRing(v, k)}<div><h3 class="display">${E(c.n)}</h3><small>${v != null ? `${LOOK_WORDS[k]} · technical health` : inSetup(c) ? 'Being set up' : 'No health score yet'}</small>${hotTag(c)}</div></div>
    <div class="lk-plats">${platPills(c)}</div>${lines.length ? `<dl>${lines.map(([a, b]) => `<dt>${a}</dt><dd>${b}</dd>`).join('')}</dl>` : ''}
    <footer><button class="btn sm" data-open="1" data-c="${E(c.n)}">Open</button><small><kbd>Space</kbd> on any customer</small></footer>`;
  document.body.append(o); looking = o;
  // Beside the name, on whichever side has room, and never off the screen
  const r = el.getBoundingClientRect(), w = o.offsetWidth, h = o.offsetHeight, right = r.right + 16 + w < innerWidth - 12, x = right ? r.right + 16 : Math.max(12, r.left - w - 16), y = Math.max(12, Math.min(innerHeight - h - 12, r.top - h / 3));
  o.style.cssText = `left:${x}px;top:${y}px;transform-origin:${right ? 0 : w}px ${r.top + r.height / 2 - y}px`;
  if (!calm()) o.animate([{ opacity: 0, transform: 'scale(.78)' }, { opacity: 1, transform: 'none' }], { duration: 300, easing: 'cubic-bezier(.3,1.2,.45,1)' });
}
// The customer an element names: bold text that is exactly their name. The heading of their own page doesn't count
function nameAt(t) {
  const el = t.closest?.('.main b, .main .plink, #askwrap b'); if (!el || el.closest('h1, .openup, input')) return null;
  const c = find(el.textContent.trim()); return c && c.n !== S.cust ? { el, c } : null;
}
// The row the keyboard or the pointer is on, for Space
function rowName(row) { const el = row && [...row.querySelectorAll('b')].find((b) => find(b.textContent.trim())); return el ? { el, c: find(el.textContent.trim()) } : null; }
const LOOK_ROWS = '.main [data-open], .main [data-peek], .main [data-eng], #askwrap [data-open]';
document.addEventListener('pointerover', (e) => {
  if (e.pointerType === 'touch' || !S.in) return;
  if (e.target.closest?.('.look')) { clearTimeout(lookTimer); return; }
  const at = nameAt(e.target); clearTimeout(lookTimer);
  if (at) { if (!looking || looking.dataset.c !== at.c.n) lookTimer = setTimeout(() => { if (at.el.isConnected) openLook(at.el, at.c); }, 320); }
  else if (looking) lookTimer = setTimeout(closeLook, 220);
});
// Space on a row. It's the browser's key for pressing a button or scrolling, so it's only taken when there's a customer to show
document.addEventListener('keydown', (e) => {
  if (e.key === 'Escape' && looking) { e.stopImmediatePropagation(); closeLook(); return; }
  if (e.key !== ' ' || e.ctrlKey || e.altKey || !S.in) return; const a = document.activeElement;
  if (a && a.matches('input, textarea, select, [contenteditable]')) return;
  // Somebody using the keyboard means the row it's on. After a mouse click the row under the pointer is the one they mean
  const focused = a && a !== document.body && a.matches(':focus-visible'), row = focused ? a.closest(LOOK_ROWS) : [...document.querySelectorAll(LOOK_ROWS)].find((r) => r.matches(':hover')), at = rowName(row); if (!at) return;
  e.preventDefault(); if (looking && looking.dataset.c === at.c.n) closeLook(); else openLook(at.el, at.c);
});
document.addEventListener('scroll', () => closeLook(), { capture: true, passive: true });
document.addEventListener('pointerdown', (e) => { if (!e.target.closest?.('.look')) closeLook(); });
