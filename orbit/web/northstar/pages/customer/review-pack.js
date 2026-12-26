// A customer's review pack: Present's slides as a document to print, save as a PDF or send (18 Dec 2026).
/* The numbers are the ones Present shows (present-customer.js). The service checks them, writes the document and keeps it (ReviewPack.cs and SavePack in OrbitStore.cs).
   Customers read the document, so it never has their score in it. Our own list of saved ones does.
   There's one pack a day for each customer: making another the same day replaces it. The next one says what got done since. */

// Each customer's saved packs, newest first: { id, at, by, score, to, plan: [{ key, part, what }] }. The document itself is fetched when it's opened
const PACKS = {};
const canPack = (c) => !ME.view && !!(c && c.th && c.th.score != null);
const packBtn = (c, cls = 'btn q') => (canPack(c) ? `<button class="${cls}" data-pack="${E(c.n)}">Save review pack</button>` : '');
const packDay = (at) => new Date(at).toLocaleDateString('en-GB', { day: 'numeric', month: 'short', year: 'numeric' });
// The last review before today, or nothing. Days are counted in UTC, as the service counts them
const packLast = (n) => (PACKS[n] || []).find((p) => p.at.slice(0, 10) !== new Date().toISOString().slice(0, 10));

// What happened to each job from the last review: { at, was, items: [{ what, state }] }. A job is done when ORBIT looked and the problem has gone.
// If that part couldn't be read this time it's 'unknown', never 'done'
function packSince(n, x) {
  const last = packLast(n); if (!last) return null;
  const now = new Set((x.fixes || []).map((f) => f.key)), read = new Set((x.parts || []).filter((p) => p.got != null).map((p) => p.key));
  return { at: last.at, was: last.score, items: last.plan.map((p) => ({ what: p.what, state: now.has(p.key) ? 'open' : !p.part || read.has(p.part) ? 'done' : 'unknown' })) };
}
// Everything in the pack, always with real names, even if they're hidden in Present
function packOf(n, x) {
  const r = reachOf(x), pct = (p, v) => Math.max(0, Math.min(100, Math.round((100 * v) / p.max)));
  return { score: x.score, to: r.score, target: x.target, parts: r.parts.map((p) => ({ name: p.name, note: p.note || '', now: pct(p, p.got), then: pct(p, p.to) })),
    plan: reachPlan(x, r, true).map((s) => ({ key: s.key, part: s.part, what: s.t[0], why: s.t[1], at: s.at })), facts: pcFacts(x, r).map(([label, now, then]) => ({ label, now, then })), since: packSince(n, x) };
}
let PACKING = false;
async function makePack(n) {
  const c = find(n); if (PACKING) return;
  if (!canPack(c)) { toast(ME.view ? 'Your account can look but not change anything.' : 'A review pack needs a technical health score first.', 'hint'); return; }
  PACKING = true; const r = await api({ op: 'pack.save', key: n, pack: packOf(n, c.th) }).finally(() => { PACKING = false; });
  if (!r.ok) { if (r.code !== 'signin') toast(`Not saved. ${r.error}`); return; }
  if (r.before === REV) REV = r.rev;   // as keep() does in saving.js
  PACKS[n] = r.packs; closePresent(); quietDraw(); showPack(n, r.html);
  toast(r.filed ? 'Review pack saved, with a copy in the shared documents' : 'Review pack saved');
}
async function openPack(n, id) {
  const r = await api({ op: 'pack.open', key: n, id }); if (r.ok) showPack(n, r.html); else if (r.code !== 'signin') toast(r.error);
}
// A document, over the page: a review pack, a health pack (health-pack.js) or one of Customer Journey's reports (journey-report.js). name is what it's called, bar any choices to go at the top. It sits in a shadow root, so ORBIT's look can't change it and its look can't change ORBIT
let PACKBACK = null;
function showPack(n, html, name = 'Snow Atlas review', bar = '') {
  const again = !!document.getElementById('packview'), back = PACKBACK; closePack(); PACKBACK = again ? back : document.activeElement;
  const w = document.createElement('div'); w.id = 'packview'; w.className = again ? 'pv-again' : ''; w.setAttribute('role', 'dialog'); w.setAttribute('aria-modal', 'true'); w.setAttribute('aria-label', `${name}: ${n}`); w.dataset.title = `${n} ${name}`;
  w.innerHTML = `<div class="pv-bar"><b>${E(n)}</b><small>${E(name)}</small>${bar}<button class="btn" data-packprint="1">Print or save as PDF</button><button class="btn q" data-packclose="1">Close</button></div><div class="pv-page"></div>`;
  w.querySelector('.pv-page').attachShadow({ mode: 'open' }).innerHTML = html;   // everything typed is made safe with E, here or in ReviewPack.cs
  document.body.appendChild(w); document.body.classList.add('pack-open'); w.querySelector('[data-packprint]').focus();
}
function closePack() { const w = document.getElementById('packview'); if (!w) return; w.remove(); document.body.classList.remove('pack-open'); if (PACKBACK && PACKBACK.isConnected) PACKBACK.focus(); }
// The saved ones, on the customer's page (trailTab in trail.js). Nothing shows until there is one
const packRows = (c) => (PACKS[c.n] || []).map((p) => `<button type="button" class="packrow" data-packopen="${E(p.id)}" data-c="${E(c.n)}"><span><b>${packDay(p.at)}</b><small>${E(p.by)}</small></span>${pill(p.score)}<i>→</i>${pill(p.to)}</button>`).join('');

document.addEventListener('click', (e) => {
  const t = e.target, mk = t.closest('[data-pack]'); if (mk) { makePack(mk.dataset.pack); return; }
  const op = t.closest('[data-packopen]'); if (op) { openPack(op.dataset.c, op.dataset.packopen); return; }
  if (t.closest('[data-packprint]')) { const was = document.title; document.title = document.getElementById('packview').dataset.title; window.print(); document.title = was; return; }   // the title is the PDF's name
  if (t.closest('[data-packclose]')) closePack();
});
document.addEventListener('keydown', (e) => { if (e.key === 'Escape' && document.getElementById('packview')) { e.preventDefault(); e.stopImmediatePropagation(); closePack(); } }, true);
