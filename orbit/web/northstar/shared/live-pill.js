// The Live pill at the top of every page: saving, saved with an Undo, and news about your customers. It took over from the messages that used to pop up at the bottom
/* ============================================================ THE LIVE PILL (Rob, 22 Dec 2026)
   One small pill that grows when it has something to say and settles back afterwards. Clicking it shows what it said since you signed in.
     toast('Settings saved')     says something. Every page uses this
     moved                       the list also starts with whose score moved the most this week, up to three (Rob, 22 Dec 2026)
     bandNews(before)            says when a customer's health changes colour, or SAMSync makes one HOT. Called by sync (saving.js)
   What it said is only kept in memory, and signing out empties it (liveClear), so the next person never sees it.
   CAREFUL: never put anything here that ORBIT doesn't know for sure. "Up to date" means the last check worked, and it says so when one didn't. */

// LIVE: say what it's saying now ({ m, tone, undo, ring }) · open the list is showing · off ORBIT can't be reached · spin a save is taking a moment · at when ORBIT last answered
// log what it has said, newest first · next news waiting for its turn
const LIVE = { say: null, open: false, off: false, spin: false, at: 0, log: [], next: [] };
let liveTimer = 0, liveKey = '';
const liveBox = document.createElement('div'); liveBox.id = 'live'; liveBox.hidden = true;
// Read out by screen readers. Separate from the pill, so its buttons aren't read out every time it changes
const liveSaid = document.createElement('div'); liveSaid.className = 'live-said'; liveSaid.setAttribute('role', 'status');
document.body.append(liveBox, liveSaid);

// The message every page uses. tone: 'ok' a green dot · 'bad' something went wrong · 'hint' an explanation, which isn't worth keeping in the list. Left out, it's worked out from the words
function toast(m, tone = /^Not saved|isn't connected|can't be reached/.test(m) ? 'bad' : 'ok', undo = null) { liveSay({ m, tone, undo }); }
function liveSay(x) {
  if (x.tone !== 'hint') { LIVE.log.unshift({ ...x, undo: null, at: Date.now() }); LIVE.log.length = Math.min(LIVE.log.length, 12); }
  LIVE.say = x; LIVE.open = false; liveSaid.textContent = x.m; clearTimeout(liveTimer); liveDraw();
  // Long enough to read, and longer when there's something to click
  liveTimer = setTimeout(liveNext, x.undo ? 8000 : Math.max(3200, x.m.length * 65));
}
// What's next: more news, or back to resting. Waits while the pointer or the keyboard is on it
function liveNext() {
  if (liveBox.matches(':hover, :focus-within')) { liveTimer = setTimeout(liveNext, 800); return; }
  LIVE.say = null; const n = LIVE.next.shift(); if (n) { liveSay(n); return; } liveDraw();
}
// News waits for whatever is showing to finish
const liveNews = (x) => { if (LIVE.say || LIVE.open) LIVE.next.push(x); else liveSay(x); };
// Signing out: nothing left for the next person
function liveClear() { clearTimeout(liveTimer); Object.assign(LIVE, { say: null, open: false, off: false, spin: false, log: [], next: [] }); liveSaid.textContent = ''; UNDO = null; liveDraw(); }

const liveWhen = (t) => { const m = Math.floor((Date.now() - t) / 6e4); return m < 1 ? 'just now' : m < 60 ? `${m} min ago` : new Date(t).toLocaleTimeString('en-GB', { hour: '2-digit', minute: '2-digit' }); };
const liveDot = (tone) => `<i class="lv-dot ${tone === 'bad' ? 'bad' : ''}"></i>`;
// The scores that moved the most since Monday: everybody's for SAM Technical, the ones you look after for everyone else
function liveMoved() {
  const l = movedMost(ME.home === 'tech' ? allCust() : mine()); if (!l.length) return '';
  return `<p class="lv-s">What changed this week${l.some((c) => c.th.samplePast) ? ' · sample' : ''}</p>${l.map((c) => { const d = sinceWeek(c.th); return `<button class="lv-row" data-open="1" data-c="${E(c.n)}">${miniRing(c.th.score, thBand(c.th))}<span>${E(c.n)}</span><small>${d > 0 ? 'up' : 'down'} ${Math.abs(d)}, from ${c.th.score - d}</small></button>`; }).join('')}${LIVE.log.length ? '<p class="lv-s">What ORBIT told you</p>' : ''}`;
}
// What the pill looks like now: [a name for it, what's in it]. The same name twice means nothing changed, so it doesn't move
function liveLook() {
  const s = LIVE.say;
  if (LIVE.open) return ['open' + LIVE.log.length, `<div class="lv lv-list"><b class="lv-h">${LIVE.off ? "ORBIT can't be reached" : 'Up to date'}<small>${LIVE.at ? `checked ${liveWhen(LIVE.at)}` : ''}</small></b>${liveMoved()}${LIVE.log.length ? LIVE.log.slice(0, 6).map((x) => { const go = x.c && find(x.c) ? ` data-open="1" data-c="${E(x.c)}"` : '';
    return `<${go ? 'button' : 'div'} class="lv-row"${go}>${liveDot(x.tone)}<span>${E(x.m)}</span><small>${liveWhen(x.at)}</small></${go ? 'button' : 'div'}>`; }).join('') : '<p>What you save, and news about your customers, shows here.</p>'}</div>`];
  if (s) return ['say' + s.m, `<div class="lv lv-say">${s.ring || liveDot(s.tone)}${s.c && find(s.c) ? `<button class="lv-go" data-open="1" data-c="${E(s.c)}">${E(s.m)}</button>` : `<span>${E(s.m)}</span>`}${s.undo ? '<button class="lv-undo" data-live="undo">Undo</button>' : ''}</div>`];
  if (LIVE.spin) return ['spin', '<div class="lv"><i class="lv-spin"></i>Saving…</div>'];
  if (LIVE.off) return ['off', `<button class="lv" data-live="open">${liveDot('bad')}Can't reach ORBIT</button>`];
  return ['rest', `<button class="lv" data-live="open" aria-expanded="false" title="What ORBIT has told you since you signed in">${liveDot()}Up to date</button>`];
}
/* Draws it and moves from the old shape to the new one.
   SPEED: only the outline (clip-path) and see-through-ness move. Changing its width and height instead made the whole page measure itself again for every picture */
function liveDraw() {
  const [key, html] = liveLook(), on = S.in || !!LIVE.say; liveBox.hidden = !on; liveBox.classList.toggle('msg', !!LIVE.say || LIVE.open); liveBox.classList.toggle('out', !S.in);
  if (!on) { liveKey = ''; liveBox.replaceChildren(); return; } if (key === liveKey) return;
  const old = liveBox.lastElementChild, a = old && old.getBoundingClientRect(); liveKey = key; liveBox.insertAdjacentHTML('beforeend', html); const now = liveBox.lastElementChild;
  [...liveBox.children].forEach((x) => { if (x !== now && x !== old) x.remove(); });
  if (!old || !a.width || calm()) { old?.remove(); return; }
  const b = now.getBoundingClientRect(), dx = (b.width - a.width) / 2, dy = b.height - a.height;
  old.inert = true; old.classList.add('going'); old.animate([{ opacity: 1 }, { opacity: 0 }], { duration: 130, fill: 'forwards' }).onfinish = () => old.remove();
  // Smaller than before: the new shape can't start bigger than itself, so it settles from slightly large
  now.animate(dx >= 0 && dy >= 0 ? [{ clipPath: `inset(0 ${dx}px ${dy}px ${dx}px round 24px)` }, { clipPath: 'inset(0 0 0 0 round 24px)' }] : [{ transform: `scale(${Math.min(1.25, a.width / b.width).toFixed(3)}, 1.06)`, opacity: .3 }, { transform: 'none', opacity: 1 }], { duration: 420, easing: 'cubic-bezier(.3,1.15,.4,1)' });
}
document.addEventListener('click', (e) => {
  const b = e.target.closest('[data-live]');
  if (b && b.dataset.live === 'open') { LIVE.open = true; liveDraw(); liveBox.querySelector('.lv-row')?.focus?.(); return; }
  if (b && b.dataset.live === 'undo') { undoSave(); return; }
  if (LIVE.open && (!e.target.closest('#live') || e.target.closest('[data-open]'))) { LIVE.open = false; liveDraw(); }
});
// Escape closes the list before anything else on the page (start.js has the rest of the order)
document.addEventListener('keydown', (e) => { if (e.key === 'Escape' && LIVE.open) { e.stopImmediatePropagation(); LIVE.open = false; liveDraw(); liveBox.querySelector('button')?.focus(); } });
// Resting, it gets out of the way as soon as you scroll down. A message still shows
document.addEventListener('scroll', (e) => { if (e.target.matches?.('.main')) liveBox.classList.toggle('down', e.target.scrollTop > 30); }, { capture: true, passive: true });

/* ---------- saving (called from saving.js) ---------- */
// A save that's over in a blink shows nothing, only one that takes a moment
function liveSaving() { setTimeout(() => { const on = SAVING > 0; if (on !== LIVE.spin) { LIVE.spin = on; liveDraw(); } if (on) liveSaving(); }, 250); }
// Did ORBIT answer?
function liveHeard(ok) { if (ok) LIVE.at = Date.now(); if (LIVE.off === !ok) return; LIVE.off = !ok; liveDraw(); }
/* Undo puts back what was saved before, for the settings on a customer and for Team colours. It's only offered when nobody else has saved anything since, so it can never undo somebody else's work.
   Not for platforms, connections or removing a customer: those delete keys and health readings, which can't be put back */
const UNDOABLE = ['am', 'align', 'rules', 'logos', 'svc', 'looks'];
let UNDO = null;   // { list: [[store, customer, what it was]], rev }
async function undoSave() {
  const u = UNDO; UNDO = null; if (!u) return;
  if (u.rev !== REV) { toast('Not undone. Somebody has saved something since, so check the settings instead.', 'bad'); return; }
  LIVE.say = null; clearTimeout(liveTimer); u.list.forEach(([store, key, was]) => keep(store, key, was));
  const ok = await saved('Put back to how it was', false); if (ok) { REV = 0; sync(); }
}

/* ---------- news about customers ---------- */
// The colour of each customer whose news you'd want: everybody for SAM Technical, the ones you look after for everyone else
const newsMap = () => new Map((ME.home === 'tech' ? allCust() : mine()).map((c) => [c.n, { band: c.th && c.th.score != null ? thBand(c.th) : '', hot: !!hotOf(c) }]));
// Compares with how they were just before the new readings arrived
function bandNews(before) {
  const rank = { r: 0, a: 1, g: 2 }, news = [];
  newsMap().forEach((now, n) => { const was = before.get(n), c = find(n); if (!was) return;
    if (was.band && now.band && was.band !== now.band) { const up = rank[now.band] > rank[was.band];
      news.push({ m: now.band === 'g' ? `${n} is back to green` : up ? `${n} is up to amber` : `${n} has dropped to ${now.band === 'a' ? 'amber' : 'red'}`, tone: up ? 'ok' : 'bad', c: n, ring: miniRing(c.th.score, now.band) }); }
    if (now.hot && !was.hot) news.push({ m: `${n} has been made HOT in SAMSync`, tone: 'bad', c: n }); });
  if (news.length < 3) { news.forEach(liveNews); return; }
  // A lot at once: one message, and each of them in the list
  news.forEach((x) => LIVE.log.unshift({ ...x, at: Date.now() })); LIVE.log.length = Math.min(LIVE.log.length, 12);
  liveNews({ m: `${news.length} customers have news. Click here to see who`, tone: 'hint' });
}
