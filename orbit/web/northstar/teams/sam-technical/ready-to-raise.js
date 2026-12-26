// SAM Technical: the cases ORBIT has written and nobody has raised yet
/* ORBIT writes a case for every red or amber problem that has no case (caseDraft in raise-case.js), worst first. This page never raises one: somebody opens it, reads it and presses the button,
   one at a time. There's no "raise all" on purpose, because each one is an email to a customer (Rob, 23 Dec 2026).
   An admin can let ORBIT raise new problems by itself (RaiseNew in OrbitStore.cs, off for now). Those leave this list. Whatever it isn't sure about, or a daily limit holds back, stays here for a person.
   They're shown on Team actions, a card for each customer (technical-actions.js). This works out what's on the list and its order, and offers the next one after each */
const READY_SAVED = new Set();   // next to SAMSync a request is only saved for review, so ORBIT has no case to show for it. askedFor leaves those out, once the service has read them back (up to 5 minutes). Until then, these are the ones saved here
const readyId = (n, key) => n + '\n' + key;
// Everyone with a case waiting: [{ c the customer, x their reading, ok can they be raised?, fixes their problems, worst first }]. Ones with no ServiceNow ID can't be raised yet, so they come last
// look: for somebody who can see the list but not raise anything
function readyCustomers(look) {
  if (!TH || !(look || canRaise())) return [];
  const worst = (a, b) => FIX_RANK[a.level] - FIX_RANK[b.level] || (b.points || 0) - (a.points || 0), at = new Map(allCust().map((c) => [c.n, c]));
  const l = TH.customers.map((x) => { const c = at.get(x.name); return { c, x, ok: !!x.serviceNowSysId, fixes: c ? (x.fixes || []).filter((f) => f.key && (f.level === 'red' || f.level === 'amber') && !READY_SAVED.has(readyId(c.n, f.key)) && !askedFor(c, f.key) && mayRaise(c, f.key)).sort(worst) : [] }; });
  return l.filter((r) => r.fixes.length).sort((a, b) => b.ok - a.ok || worst(a.fixes[0], b.fixes[0]) || b.fixes.length - a.fixes.length || a.c.n.localeCompare(b.c.n));
}
// The same, one after another, for "Open the next one": a customer's problems stay together
const readyCases = () => readyCustomers().flatMap((r) => r.fixes.map((f) => ({ ...r, f })));

const readyPill = (f) => `<span class="pill ${f.level === 'red' ? 'r">High' : 'a">Moderate'}</span>`;
// One case, in the box that offers the next one
const readyRow = (r, f) => `<button class="cl-row" style="--av:${avCol(r.c.n)}" data-ready="${E(r.c.n)}" data-rk="${E(f.key)}">${custBadge(r.c)}<span class="cl-why"><span><b>${E(r.c.n)}</b>${hotTag(r.c)}</span><small>${E(fixWrong(f, r.x))}</small></span>${readyPill(f)}<span class="chev">›</span></button>`;

/* ---------- one after another ---------- */
// The one to offer after this one: the next down the list, worked out before this one leaves it
function readyNext(n, key) { const l = readyCases().filter((r) => r.ok), r = l[l.findIndex((v) => v.c.n === n && v.f.key === key) + 1]; return r ? readyId(r.c.n, r.f.key) : ''; }
// It's raised: the form says so and offers the next one. k is the case, with no number when it was only saved for review
function readyDone(k, n, key, next) {
  if (!k.number) READY_SAVED.add(readyId(n, key));
  const box = document.querySelector('#raisewrap .rmodal'), l = readyCases().filter((r) => r.ok), r = l.find((v) => readyId(v.c.n, v.f.key) === next) || l[0]; if (!box) return;
  box.setAttribute('aria-label', k.number ? 'Case raised' : 'Case saved'); box.scrollTop = 0;
  box.innerHTML = `<div class="rdone"><span class="rtick"><svg class="i" viewBox="0 0 24 24"><path d="M5 12.5l4.6 4.6L19 7.6"/></svg></span><h3 role="status">${k.number ? 'Raised' : 'Saved'} for ${E(n)}</h3><p>${E(SAID)}.</p>
    ${r ? `<div class="cl-list rnext"><header><h2>Next</h2><small>${l.length} left</small></header>${readyRow(r, r.f)}</div>` : '<p>That was the last one.</p>'}</div>
    <div class="ract"><button class="btn q" data-act="raiseclose">${r ? 'Stop here' : 'Close'}</button>${r ? `<button class="btn" data-ready="${E(r.c.n)}" data-rk="${E(r.f.key)}">Open the next one</button>` : ''}</div>`;
  box.querySelector('.ract .btn:last-child').focus({ preventScroll: true });
}
document.addEventListener('click', (e) => { const go = e.target.closest('[data-ready]'); if (go) openRaise(go.dataset.ready, go.dataset.rk, true); });
