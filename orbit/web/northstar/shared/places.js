// Never lose your place: the browser's Back and Forward, refreshing, and links to a page
/* ============================================================ PLACES (27 Dec 2026)
   Every page has its own address, after a #, and go() in motion.js adds each move to the browser's history. So Back and Forward work, refreshing opens the page you were on,
   and a customer's page can be sent to somebody (Copy link, linkBtn below).
   PRIVATE: a customer's name is never in an address or in the browser's history, only a code for them: their id in Sync, or letters made from their name when they have none.
   What was typed in a search or asked on Home is only kept in memory (PLACE_MEM), so Back brings it back and refreshing doesn't.
   An address never gives anybody more than the menu does: placeRead leaves out teams and pages they can't see, and the service checks everything it sends anyway.
   TO ADD A PAGE: give it its address in PLACE_NAMES, or refreshing on it goes to Home. tests/places.test.js checks every page in the menu has one */
const PLACE_NAMES = { customers: 'customers', platform: 'how-orbit-works', scoring: 'how-scores-work', news: 'whats-new', people: 'people', sources: 'sources' };

/* ---------- a customer's code ---------- */
// The same name always gives the same letters, and the letters can't be read back into the name
const nameKey = (n) => { let a = 0xdeadbeef, b = 0x41c6ce57; for (const ch of n.trim().toLowerCase()) { const v = ch.codePointAt(0); a = Math.imul(a ^ v, 2654435761); b = Math.imul(b ^ v, 1597334677); }
  a = Math.imul(a ^ (a >>> 16), 2246822507) ^ Math.imul(b ^ (b >>> 13), 3266489909); b = Math.imul(b ^ (b >>> 16), 2246822507) ^ Math.imul(a ^ (a >>> 13), 3266489909); return 'n' + (4294967296 * (2097151 & b) + (a >>> 0)).toString(36); };
const custKey = (c) => (c.ss && c.ss.id ? c.ss.id.toLowerCase() : nameKey(c.n));
// Either one finds them, so an address from before Sync knew them still works
const custOf = (k) => (k ? allCust().find((c) => (c.ss && c.ss.id && c.ss.id.toLowerCase() === k) || nameKey(c.n) === k) : null) || null;

/* ---------- where you are, as a place ---------- */
// v page · t team · tt its page · ep Engagement's platform · sv which door in Sources · cp the filter on Customers · h opened from Home · c the customer's code · tab the tab open on their page
// · si, sj their page as Intelligence or Customer Journey sees it, once somebody has switched · set settings or connections are open over it
function placeAt() {
  const c = S.cust && find(S.cust), team = S.view === 'team', p = { v: S.view, t: team ? S.team : '', tt: (team && S.tt) || '', ep: (team && S.ep) || '', sv: (S.view === 'sources' && S.srcv) || '', cp: (S.view === 'customers' && S.cp) || '', h: !!S.home, c: c ? custKey(c) : '', set: !!S.set };
  return { ...p, si: c && S.svcv != null ? S.svcv : null, sj: c && S.jnv != null ? S.jnv : null, tab: (c && ((svOn(c) && S.sv && S.sv.n === S.cust && S.sv.tab) || (S.cv && S.cv.n === S.cust && S.cv.tab))) || '' };
}
// Two places are the same page when these match. The tab isn't here: changing tab isn't a step for Back to undo
const placeKey = (p, ask) => JSON.stringify([p.v, p.t, p.tt, p.ep, p.sv, p.cp, p.c, p.set, p.si, p.sj, ask || '']);
// Its address. Home has none
function placeUrl(p) {
  const l = p.c ? ['customer', p.c, ...(CTABS.slice(1).some(([k]) => k === p.tab) ? [p.tab] : [])] : p.v === 'team' ? ['team', p.t, p.tt, p.tt && p.ep] : PLACE_NAMES[p.v] ? [PLACE_NAMES[p.v], p.sv || p.cp] : [];
  return l.length ? '#/' + l.filter(Boolean).map(encodeURIComponent).join('/') : '';
}
// An address back into a place, or null when it isn't one of ours. #account= is what Sync's own links say
function placeRead(hash) {
  const sync = /[#&]account=([0-9a-f-]{36})(?:&|$)/i.exec(hash || ''); if (sync) return { v: 'brief', c: sync[1].toLowerCase() };
  if (!/^#\//.test(hash || '')) return null; let l; try { l = hash.slice(2).split('/').map(decodeURIComponent); } catch (e) { return null; }
  if (l[0] === 'customer') return /^(?:n[0-9a-z]{1,14}|[0-9a-f-]{36})$/.test(l[1] || '') ? { v: 'customers', c: l[1], tab: l[2] || '' } : null;
  if (l[0] === 'team') return { v: 'team', t: l[1] || '', tt: l[2] || '', ep: l[3] || '' };
  const v = Object.keys(PLACE_NAMES).find((k) => PLACE_NAMES[k] === l[0]); return v ? { v, sv: v === 'sources' ? l[1] || '' : '', cp: v === 'customers' ? l[1] || '' : '' } : null;
}
// Can this person go there? Their team may have changed since, or a colleague who can see more may have sent it. A team or page they can't see becomes Home
function placeCan(p) {
  const T = p.v === 'team' && teamOf(p.t), ok = p.v === 'team' ? !!T && ME.areas.includes(p.t) : p.v === 'people' ? adminPages() : p.v === 'sources' ? !!ME.admin : p.v === 'brief' || !!PLACE_NAMES[p.v];
  if (!ok) return { v: 'brief', c: p.c, tab: p.tab, no: !p.c };
  return { ...p, tt: T && T.menu.includes(p.tt) ? p.tt : '', sv: ['cust', 'src', 'data'].includes(p.sv) ? p.sv : '', cp: ['hot', 'mine', 'unassigned'].includes(p.cp) || PLAT[p.cp] || VENDORS.some((x) => 'v:' + x[0] === p.cp) ? p.cp : '' };
}

/* ---------- the browser's history ---------- */
// i the step you're on, key its page, said what the browser was last told, pop while Back or Forward is happening, more what opens once the page is there, late a customer Sync hasn't sent yet, set this move came from an address, not from a click
const PLACE = { i: 0, key: '', said: '', pop: false, more: null, late: null, set: false, skip: 0, out: false };
// What was asked, typed and filtered at each step. Only in memory: it can have customers' names in it
const PLACE_MEM = [], PLACE_WORDS = ['cq', 'sq', 'lq', 'lf', 'call', 'tw'];
const placeWrite = (how, state, url) => { try { history[how](state, '', location.pathname + location.search + url); } catch (e) { /* not allowed for a local file: harmless */ } };
// Just before a move: what was typed here
const placeLeave = () => { if (S.in) PLACE_MEM[PLACE.i] = { ...PLACE_MEM[PLACE.i], ...Object.fromEntries(PLACE_WORDS.map((k) => [k, S[k]])) }; };
// Tells the browser where you are. moved: a new step, when it's a different page. Otherwise it only keeps this step up to date, for example with the tab that's open
function placeKeep(moved) {
  if (!S.in) return; const p = placeAt(), key = placeKey(p, S.ask); if (moved === true && !PLACE.set) PLACE.late = null; PLACE.set = false;
  if (PLACE.late) return;   // still waiting for Sync, so the address stays as it is
  const step = moved === true && !PLACE.pop && PLACE.key && key !== PLACE.key; if (step) { PLACE.i++; PLACE_MEM.length = PLACE.i; }
  const said = JSON.stringify([PLACE.i, p]); PLACE.key = key; PLACE_MEM[PLACE.i] = { ...PLACE_MEM[PLACE.i], ask: S.ask }; if (said === PLACE.said) return;
  PLACE.said = said; placeWrite(step ? 'pushState' : 'replaceState', { orbit: p, i: PLACE.i }, placeUrl(p));
}
// Puts a place on screen. Always inside go(), which draws it
function placeSet(raw, mem) {
  const p = placeCan(raw), c = custOf(p.c), m = mem || {};
  Object.assign(S, { view: p.v, team: p.v === 'team' ? p.t : S.team, tt: p.tt || null, ep: p.ep || null, srcv: p.sv || null, cp: p.cp || null, home: !!p.h && p.v === 'team', cust: c ? c.n : null, set: null, mode: null, tgt: null, ask: m.ask || null, askt: m.ask || '' });
  PLACE_WORDS.forEach((k) => { S[k] = m[k]; }); S.cq = S.cq || ''; S.sq = S.sq || ''; S.lq = S.lq || ''; if (p.sv === 'src') SRCLIVE = null;
  PLACE.more = c ? p : null; PLACE.late = null; PLACE.set = true;
  if (p.c && !c) { if (BESIDE_SAMSYNC && !SAMFEED) PLACE.late = p; else setTimeout(placeLost, 0); } else if (p.no && !PLACE.pop) setTimeout(() => toast("Your account can't open that page, so this is Home.", 'hint'), 0);
}
const placeLost = () => toast("That customer isn't in ORBIT. They may have been removed.", 'hint');
// go() empties a customer's page whenever the customer changes, so what was open on it goes back after that
function placeMore() {
  const p = PLACE.more, c = S.cust && find(S.cust); PLACE.more = null; if (!p || !c) return;
  if (p.si != null) S.svcv = p.si; if (p.sj != null) S.jnv = p.sj; if (!p.tab) return;
  if (svOn(c)) { if (SV_TABS.some(([k]) => k === p.tab)) svView().tab = p.tab; } else if (custTabs().some(([k]) => k === p.tab)) custView().tab = p.tab;
}
// Straight after signing in, or a refresh: the page the address asks for. Gives back false for plain Home
function placeFirst() {
  const h = history.state, p = h && h.orbit && placeUrl(h.orbit) === location.hash ? h.orbit : placeRead(location.hash); PLACE.i = (h && h.i) || 0; PLACE.key = PLACE.said = ''; PLACE.out = false; if (!p) return false; placeSet(p); PLACE.top = (h && h.top) || 0; return true;
}
// Sync's customers have just arrived: was somebody waiting for one of them?
function placeLate() {
  const p = PLACE.late; if (!p || !SAMFEED) return ''; const c = custOf(p.c); PLACE.late = null; if (!c) { placeLost(); return ''; } PLACE.more = p; return c.n;
}
// Signed out by choice: the next person starts at Home, and Back can't show them where the last one was
function placeForget() { PLACE_MEM.length = 0; Object.assign(PLACE, { i: 0, key: '', said: '', more: null, late: null, out: true }); placeWrite('replaceState', null, ''); }

// Something on top of the page: Back closes that first, the way Escape does, and stays on the page
const placeOver = () => !!document.querySelector('#keys, #why, #mnbox, #raisewrap, #pmodal, #packview, #present, #trailer, #paint, #peek, .openup:not([inert]), .look, .ph-open') || WS.open;
window.addEventListener('popstate', (e) => {
  if (PLACE.skip) { PLACE.skip--; return; }
  if (!S.in) { if (PLACE.out) placeWrite('replaceState', null, ''); return; }
  const h = e.state && e.state.orbit ? e.state : null;
  if (placeOver()) {
    if (h && h.i !== PLACE.i) { PLACE.skip++; history.go(PLACE.i - h.i); } else { PLACE.said = ''; placeKeep(); }
    (document.activeElement || document.body).dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape', bubbles: true, cancelable: true })); return;
  }
  // No step of ours: an address typed or pasted over this one, which is a new step
  const p = h ? h.orbit : placeRead(location.hash) || { v: 'brief' }, i = h ? h.i || 0 : PLACE.i + 1; CLICK = null; PLACE.pop = true;
  try { go(() => { PLACE.i = i; PLACE.said = ''; placeSet(p, h && PLACE_MEM[i]); }); } finally { PLACE.pop = false; }
});
// Tabs and filters change without go(), so this looks after every click. SPEED: it only tells the browser when something is different
document.addEventListener('click', () => setTimeout(placeKeep, 0), true);
// How far down the page is, for a refresh: noted once they stop scrolling. (The browser ignores a note made as the page closes)
let placeScroll = 0;
document.addEventListener('scroll', (e) => { if (!e.target.matches?.('.main')) return; clearTimeout(placeScroll); placeScroll = setTimeout(() => { const m = document.querySelector('.main'), h = history.state; if (S.in && m && h && h.orbit) placeWrite('replaceState', { ...h, top: m.scrollTop }, location.hash); }, 200); }, { capture: true, passive: true });

/* ---------- copying a link ---------- */
// The desktop app's own address only works on that PC, so there's no link to copy there
const canLink = () => !IN_APP && /^https?:$/.test(location.protocol);
const custLink = (c) => location.origin + location.pathname + placeUrl({ v: 'customers', c: custKey(c) });
const linkBtn = (c) => (canLink() ? `<button class="lnk" data-link="${custKey(c)}" title="A link to this page for a colleague. It doesn't have the customer's name in it">${ic('link')}<span>Copy link</span></button>` : '');
const copyLink = (c) => navigator.clipboard.writeText(custLink(c)).then(() => true, () => false);
const copyLinkSay = (c) => copyLink(c).then((ok) => toast(ok ? 'Link copied' : "The link couldn't be copied"));   // from the search bar, which has no button to say it on
document.addEventListener('click', async (e) => {
  const b = e.target.closest('[data-link]'); if (!b) return; e.stopPropagation(); const c = custOf(b.dataset.link), say = b.querySelector('span'), ok = !!c && await copyLink(c);
  say.textContent = ok ? 'Copied' : "It couldn't be copied"; clearTimeout(b.t); b.t = setTimeout(() => { say.textContent = 'Copy link'; }, 2200);
}, true);
