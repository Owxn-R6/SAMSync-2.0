// Talking to ORBIT's service: saving, loading, and picking up other people's changes
/* ============================================================ ACCOUNTS AND SAVING
   Everything people sign in with, change or save goes to ORBIT's own service (src\Orbit.Core\OrbitStore.cs), which checks every request itself.
   Orbit.exe runs that service inside itself; in Azure, Orbit.Web runs it and the same requests go over HTTPS. Nothing here decides who may do what: it only shows the answer. */
// TOKEN proves who's signed in (kept in memory only, so closing ORBIT signs you out) · REV the version of the saved data this page has · SENT numbers each request
// SAVING how many saves are on their way · QUEUE keeps requests in order · LAST the saves a message like "Settings saved" is waiting for
// WAS what each of those replaced, for Undo (live-pill.js): [store, customer, what it was, did somebody else save in between]
let TOKEN = '', REV = 0, SENT = 0, SAVING = 0, QUEUE = Promise.resolve(), LAST = [], WAS = [];
const WAITING = {}, OFFLINE = { ok: false, code: 'offline', error: IN_APP ? "ORBIT's accounts service isn't running. Close ORBIT and open it again." : "ORBIT can't be reached. Check your connection, then refresh this page." };
// Who signs people in, in Azure: 'samsync' (the same email and password as SAMSync) or 'microsoft'. Empty on a PC, where ORBIT has its own passwords.
// The service says which when the page opens (start.js)
let OUTSIDE = '';
// Inside the app, answers come back through the window with the number of the request they belong to
if (IN_APP) window.chrome.webview.addEventListener('message', (e) => { const m = /^api:(\d+):([\s\S]*)$/.exec(e.data); if (m && WAITING[m[1]]) { WAITING[m[1]](JSON.parse(m[2])); delete WAITING[m[1]]; } });
// Sends one request and waits for its answer: through the window in the app, or over the network in a browser. Use api() or slowApi(), not this, so the sign-in goes with it
function send(q, ms = 20000) {
  if (IN_APP) return new Promise((done) => { const id = ++SENT; WAITING[id] = done; win(`api:${id}:${JSON.stringify(q)}`); setTimeout(() => { if (WAITING[id]) { delete WAITING[id]; done(OFFLINE); } }, ms); });
  if (location.protocol === 'file:') return Promise.resolve(OFFLINE);
  return fetch('/api', { method: 'POST', headers: { 'Content-Type': 'application/json', 'X-Orbit-Data-Mode': DATA_MODE || '' }, body: JSON.stringify(q) }).then((r) => { showDataMode(r.headers.get('X-Orbit-Data-Mode')); return r.status === 401 ? { ok: false, code: 'signin', error: 'Your Microsoft sign-in has run out. Refresh this page to sign in again.' } : r.json(); });
}
// Issue #784: while live is unlocked, a small notice. Admins get a link to lock it: ORBIT itself can't
function showUnlocked(mode) {
  let n = document.getElementById('live-unlocked');
  if (mode !== 'live') { if (n) n.remove(); return; }
  if (!n) { n = document.createElement('div'); n.id = 'live-unlocked'; n.setAttribute('role', 'status'); document.body.append(n); }
  const admin = typeof ME !== 'undefined' && ME.console, html = 'Live data is unlocked' + (admin ? ` <a href="${E(ME.console.replace(/\/?$/, '/') + 'settings#data-mode')}" target="_blank" rel="noopener noreferrer">Lock it in the admin console</a>` : '');
  if (n.dataset.html !== html) { n.dataset.html = html; n.innerHTML = html; }
}
// Issue #140: a banner on every page while the admin console has ORBIT showing the demo database (OrbitWeb.cs sends the header)
let DATA_MODE = null;
function showDataMode(mode) {
  // What's on screen came from the other database: start again rather than mix live and demo customers
  if (mode && DATA_MODE && mode !== DATA_MODE && mode !== 'unknown') { location.reload(); return; }
  if (mode && mode !== 'unknown') DATA_MODE = mode;
  showUnlocked(mode);
  let b = document.getElementById('demo-banner');
  if (mode !== 'demo') { if (b) b.remove(); return; }
  if (b) return;
  b = document.createElement('div'); b.id = 'demo-banner'; b.setAttribute('role', 'status');
  b.textContent = 'Demo data: every customer here is made up. Nothing you see or change is live.';
  document.body.prepend(b);
}
// Sends a request as whoever is signed in, and goes back to the sign-in page if they no longer are.
// Azure puts ORBIT to sleep when nobody is using it, and it wakes up having forgotten who was in. Their SAMSync or Microsoft sign-in is still good, so it asks to come
// back in and sends the request again. That's safe, because the service refuses before it does anything. BACK stops several requests all asking at once
let BACK = null;
async function ask(q, ms) {
  let t = TOKEN, r = await send({ token: t, ...q }, ms).catch(() => OFFLINE);
  if (r.code !== 'signin' || !S.in) { liveHeard(r.code !== 'offline'); return r; }
  if (OUTSIDE && t === TOKEN) { BACK = BACK || send({ op: 'enter' }).catch(() => OFFLINE).then((b) => { if (b.ok && S.in) TOKEN = b.token; BACK = null; }); await BACK; }
  if (OUTSIDE && t !== TOKEN && S.in) { t = TOKEN; r = await send({ token: t, ...q }, ms).catch(() => OFFLINE); }
  if (r.code === 'signin' && S.in && t === TOKEN) leave(r.error);   // not if they've signed in again since
  liveHeard(r.code !== 'offline'); return r;
}
// One request at a time, in the order they were made, so an older save can never land on top of a newer one
function api(q) { const run = QUEUE.then(() => ask(q)); QUEUE = run; return run; }
// For work that takes a while, such as reading a customer's Snow Atlas: it doesn't make saves wait behind it
// If it's slow and it changes something, use this only when the service checks nothing changed meanwhile, as the Snow Atlas check does
const slowApi = (q) => ask(q, 200000);
// Save one thing about one customer (null removes it). Says so if it didn't save, and goes back to what is really saved
// TO SAVE SOMETHING NEW: add its name to Stores in OrbitStore.cs with who may save it, add a fill(...) for it in hydrate below, then call keep('name', customer, value)
function keep(store, key, value) {
  SAVING++; liveSaving();
  // was: what this replaces, read when the request is sent, so the service can refuse if somebody else changed it first. Not for logos: two would be too big to send
  const p = api({ op: 'save', store, key, value, get was() { const v = (SAVED[store] || {})[key]; return store === 'logos' ? undefined : v === undefined ? null : v; } }).then((r) => {
    SAVING--;
    // REV only moves on if nobody else saved in between. If they did, it stays behind, so the next sync fetches their change too
    if (r.ok) {
      const had = SAVED[store] = SAVED[store] || {}; WAS.push([store, key, had[key] === undefined ? null : had[key], r.before !== REV]);
      if (value === null) delete had[key]; else had[key] = copy(value);   // so the next Undo goes back to this
      if (r.before === REV) REV = r.rev; return true;
    }
    if (r.code !== 'signin') { toast(`Not saved. ${r.error}`); REV = 0; sync(); }
    return false;
  });
  LAST.push(p); return p;
}
// Waits for every save made since the last message, then says it worked, with an Undo when everything in it can be put back (live-pill.js). If any failed, keep() has already said so
const saved = (msg, undo = true) => { const all = LAST; LAST = []; return Promise.all(all).then((r) => {
  const ok = r.every(Boolean), was = WAS; WAS = []; if (!ok) return false;
  UNDO = undo && was.length && was.every((w) => UNDOABLE.includes(w[0]) && !w[3]) ? { list: was, rev: REV } : null; toast(msg, 'ok', UNDO); return true; }); };

// What's saved, laid over the sample customers. Starts from the originals each time, so something cleared by somebody else is cleared here too
// START: the sample customers as they first were. HEALTH: the latest reading for each connected customer, by name
const copy = (o) => JSON.parse(JSON.stringify(o)), START = new Map(CUST.map((c) => [c, { am: c.am, plats: c.plats.slice(), t: c.t }])), HEALTH = {};
function hydrate(d) {
  d = d || {};
  // fill empties a list and refills it without replacing it, because other files hold on to the same one
  const fill = (o, from) => { Object.keys(o).forEach((k) => delete o[k]); Object.assign(o, from || {}); }, plats = (p) => newNames(p).filter((x) => PLAT[x]);
  NEWC.splice(0, NEWC.length, ...Object.entries(d.cust || {}).map(([n, o]) => { const c = newCust({ ...o, n }); c.plats = plats(c.plats); return c; }));
  CUST.forEach((c) => { const b = START.get(c); c.am = b.am; c.plats = b.plats.slice(); });
  Object.entries(d.plats || {}).forEach(([n, p]) => { const c = find(n); if (c && Array.isArray(p)) c.plats = plats(p); });
  Object.entries(d.am || {}).forEach(([n, am]) => { const c = find(n); if (c) c.am = am; });
  fill(CSET, { ...copy(CSET0), ...d.svc }); fill(ALIGN, d.align); fill(RULES, d.rules); fill(LOGOS, d.logos); fill(RAISED, d.raised); fill(PACKS, d.packs); fill(HEALTH, d.health); fill(LOOKS, d.looks); applyLooks(); fill(SVKEPT, d.service); fill(TAKES, d.takes); fill(MONDAY, d.monday);
  SAVED = d; joinSamSync(); applyAlign(); linkTH();
}

// Every 10 seconds: has anybody changed anything? Never redraws under somebody who is typing: it waits until they've finished
// Is the person in the middle of something? Open settings, a case being written, a number or Quick Look open, Team colours open, a job from the Monday meeting being written, or anything with typing in it. The search on Home (#askin), Customers (#cq) and Customer Journey (#jq), and the boxes on What to fix don't count
const busy = () => { const a = document.activeElement; return !!(S.set || document.getElementById('raisewrap') || document.getElementById('packview') || document.querySelector('.openup, .look, #paint, .ov-live, .ph-open, #mnbox') || (a && root.contains(a) && a.matches('textarea, select, input:not(#cq, #askin, #jq, [data-fixtick])')) || [...root.querySelectorAll('textarea')].some((t) => t.value.trim())); };
// Draws again without the animations and without moving the page, so someone else's change just appears
function quietDraw() { const m = document.querySelector('.main'), top = m ? m.scrollTop : 0; draw(true); const n = document.querySelector('.main'); if (n) n.scrollTop = top; if (document.getElementById('peek')) redrawPeek(); }
async function sync() {
  if (!S.in || (busy() && REV)) return;
  const r = await api({ op: 'sync', rev: REV, srev: SREV }); if (!r.ok || !S.in) return;
  const me = JSON.stringify(r.me) !== JSON.stringify(ME.raw); if (me) setMe(r.me);
  if (r.data && (SAVING || (busy() && REV))) return;   // something of ours is on its way: look again next time
  const before = REV ? newsMap() : null;   // how everyone was, so the Live pill can say who has changed
  if (r.data) { hydrate(r.data); REV = r.rev; }
  // A customer SAMSync asked to open (#account=) whose details have only just arrived
  if (r.samsync) { takeSamSync(r.samsync); linkTH(); const w = wanted() || placeLate(); if (w) { S.cust = w; S.cv = S.sv = S.svcv = S.jnv = null; placeMore(); } }
  if (before && (r.data || r.samsync)) bandNews(before);
  if (r.data || r.samsync) taNews();
  // The customer on screen may have just been removed by somebody else
  const pk = document.getElementById('peek'); if (pk && pk.dataset.kind !== 'list' && !find(pk.dataset.c)) { toast(`${pk.dataset.c} has been removed.`); pk.remove(); }
  if (S.cust && !find(S.cust)) { toast(`${S.cust} has been removed.`); S.cust = null; }
  if (r.data || r.samsync || me) { if (busy()) return; quietDraw(); mnHeard(); placeKeep(); }
}
setInterval(() => { if (!document.hidden) sync(); }, 10000);
