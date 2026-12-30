// One customer's connections page, and adding a new customer
/* ============================================================ CONNECTIONS. Customers and their platforms are added in one place: Sources.
   ORBIT never asks which platforms a customer has. It knows from what is connected here, and everything else (the Customers list, filters,
   customer pages) reads c.plats. Saved: names and platforms only, never anything typed into a connection. */
const PLAT_WHAT = { 'Snow Atlas': 'Snow in the cloud', 'SLM / SPE': 'Snow License Manager', 'Flexera One': 'The wider Flexera platform', 'IT Visibility': 'Hardware and software inventory', 'Flexera CCO': 'Cloud costs', Xensam: 'Software and licences', Aternity: 'How devices and apps feel to use', Zluri: 'SaaS applications' };
// ATLAS: the one platform ORBIT reads so far. Every other connection is set up in the admin console under Connections, never here:
// ORBIT has no form, settings or sign-in for them
const ATLAS = ['Snow Atlas'];
// data-needs lists the platforms a section belongs to: it shows while any of them is on the customer
const needs = (list, on) => `data-needs="${list.join('|')}" ${list.some((p) => on.includes(p)) ? '' : 'hidden'}`;
// A label, its box, and an optional line of help. Used by forms all over ORBIT
const fld = (label, inner, help) => `<label class="fld"><span>${label}</span>${inner}${help ? `<small>${help}</small>` : ''}</label>`;
// Where a customer's connections stand: [colour, words, filter key]
function connState(c) {
  if (!c.plats.length) return ['', 'Nothing connected', 'none'];
  if (c.plats.includes('Snow Atlas')) return HEALTH[c.n] ? ['g', 'Connected', 'ok'] : ['a', 'Connect in admin console', 'todo'];
  return ['', 'Coming', 'soon'];
}
/* One customer's connections (or a new customer). S.set is the customer, S.mode is 'conn', S.plats the unsaved list of platforms */
// The platforms they have, and buttons to add the rest
const platPick = () => `<div class="pon">${S.plats.length ? S.plats.map((p) => `<span class="pchip" style="--c:${PLAT[p]}"><span><b>${p}</b><small>${PLAT_WHAT[p]}</small></span><button type="button" data-pdel="${p}" aria-label="Remove ${p}">${ic('x')}</button></span>`).join('') : '<p class="muted">Nothing connected yet. Add the first one below.</p>'}</div>
  ${S.plats.length < Object.keys(PLAT).length ? `<div class="padd"><small>Add a connection</small>${Object.keys(PLAT).filter((p) => !S.plats.includes(p)).map((p) => `<button type="button" data-padd="${p}" style="--c:${PLAT[p]}">＋ ${p}</button>`).join('')}</div>` : ''}`;
function redrawConn() {   // only shows and hides sections, so nothing already typed is lost
  document.getElementById('platpick').innerHTML = platPick();
  document.querySelectorAll('[data-needs]').forEach((s) => { s.hidden = !s.dataset.needs.split('|').some((p) => S.plats.includes(p)); });
}
// No form: just where the connection lives and when ORBIT last scored a stored reading
const atlasStored = (c) => { const h = c && HEALTH[c.n]; return `<p class="hint">Snow Atlas is connected in the admin console, under <b>Connections</b>${ME.console ? ` (<a href="${E(ME.console)}" target="_blank" rel="noopener noreferrer">open it</a>)` : ''}. ORBIT scores each reading the console stores, so there's nothing to type here.</p>
        <p class="hint last">${h && h.from === 'stored' && h.checkedAt ? `Last reading ${dayAgo(h.checkedAt)} at ${new Date(h.checkedAt).toLocaleTimeString('en-GB', { hour: '2-digit', minute: '2-digit' })}.` : 'No stored reading for this customer yet.'}</p>`; };
// The page itself. isNew: adding a customer, otherwise changing one
function connections() {
  const isNew = S.set === '__new', c = isNew ? null : find(S.set), cs = c ? connState(c) : null, sn = snOf(c), P = S.plats;
  return `<div class="wpage"><div class="crumb">${adminPages() ? '<button data-view="sources">Sources</button>' : '<button data-view="customers">Customers</button>'} / ${S.srcv === 'cust' && adminPages() ? '<button data-act="setback">Customer connections</button> / ' : ''}${isNew ? 'Add a customer' : E(c.n)}</div>
    <div class="chead reveal">${isNew ? '' : custBadge(c, true)}<div><div class="eyebrow">${isNew ? 'New customer' : 'Connections'}</div><h1 class="display">${isNew ? 'Add a customer' : E(c.n)}</h1></div>
      <div class="acts"><button class="btn q" data-act="setback">Cancel</button><button class="btn" data-act="connsave">${isNew ? 'Add customer' : 'Save changes'}</button></div></div>
    <div class="set connset">
      ${isNew ? `<section class="card reveal" style="--i:1"><div class="card-h"><span class="tdot" style="background:#A06BFF"></span><h3>Customer</h3><small>from Sync · sample until it's connected</small></div><div id="pickbox">${pickBox()}</div><div class="form">${fld('Account manager', '<input id="cam" list="ppl-am" placeholder="Who owns this customer at Softcat" autocomplete="off">')}<datalist id="ppl-am">${amList().map((p) => `<option value="${E(p)}">`).join('')}</datalist></div><p class="hint last bad" id="cerr" role="alert" hidden></p></section>` : ''}
      <section class="card reveal" style="--i:1"><div class="card-h"><h3>Platforms</h3><small>ORBIT uses these everywhere, so there's nothing else to set</small></div><div id="platpick">${platPick()}</div></section>

      <section class="card reveal src-card" ${needs(ATLAS, P)} style="--i:2"><div class="card-h"><span class="tdot" style="background:#3aa0ff"></span><h3>Snow Atlas</h3><small>API connection</small><span class="sp">${cs ? `<span class="pill ${cs[0]}">${cs[1]}</span>` : '<span class="pill">Not connected</span>'}</span></div>
        ${atlasStored(c)}</section>

      <section class="card reveal src-card" ${needs(Object.keys(PLAT).filter((p) => !ATLAS.includes(p)), P)}><div class="card-h"><h3>Other platforms</h3><small>API connections</small><span class="sp"><span class="pill">Coming</span></span></div>
        <p class="hint last">ORBIT doesn't show data from these yet. Connections are set up in the admin console, under <b>Connections</b>${ME.console ? ` (<a href="${E(ME.console)}" target="_blank" rel="noopener noreferrer">open it</a>)` : ''}, never here.</p></section>

      ${isNew ? '' : `<section class="card reveal src-card" style="--i:3"><div class="card-h"><span class="tdot" style="background:#62d84e"></span><h3>ServiceNow</h3><small>cases, for every customer</small><span class="sp"><span class="pill ${sn ? 'g' : 'a'}">${sn ? 'Linked' : 'Not linked'}</span></span></div>
        <div class="form">${fld('ServiceNow ID', `<div class="inrow"><input id="snid" autocomplete="off" spellcheck="false" value="${sn ? E(sn.id) : ''}" placeholder="Account number (ACC…) or the account's sys_id"><button type="button" class="btn sm q" data-act="setfind">Find</button></div>`, 'Comes from Sync with the customer. ORBIT uses it to match their ServiceNow cases.')}</div>
        <div id="snout" aria-live="polite">${sn ? snFound(sn) : ''}</div></section>`}
      ${c && c.added && !c.ss ? '<div class="rmrow"><button class="btn sm q" data-act="custdel">Remove this customer</button></div>' : ''}
    </div></div>`;
}
// A customer added here is saved whole, so any change to one saves all of it
const keepNew = (c) => keep('cust', c.n, { am: c.am, plats: c.plats, sn: c.sn });
async function saveConn() {
  const isNew = S.set === '__new', m = S.found, er = document.getElementById('cerr'), btn = document.querySelector('[data-act=connsave]'); if (btn.disabled) return;
  if (isNew && !m) { er.textContent = 'Choose the customer first.'; er.hidden = false; document.getElementById('syncq').focus(); return; }
  const name = isNew ? m.name : S.set, plats = S.plats.slice(), am = isNew ? document.getElementById('cam').value.trim() : '';
  if (isNew) { const c = newCust({ n: name, am, plats, sn: m }); NEWC.push(c); keepNew(c); S.found = null; S.sf = ''; S.sq = ''; S.srcv = 'cust'; }
  else { const c = find(name); if (JSON.stringify(c.plats) !== JSON.stringify(plats)) { c.plats = plats; if (c.added && NEWC.includes(c)) keepNew(c); else keep('plats', name, plats); linkTH(); } }
  closeSet();
  await saved(isNew ? `${name} added.` : 'Connections saved.');
}
// Leaves settings or connections and goes back to the page underneath
const closeSet = () => go(() => { S.set = null; S.tgt = null; S.mode = null; });
function openConn(name) { const c = name && find(name); go(() => { if (S.view !== 'sources') S.srcv = null; if (c) S.srcv = 'cust'; if (adminPages()) S.view = 'sources'; S.cust = null; S.set = c ? c.n : '__new'; S.mode = 'conn'; S.plats = c ? c.plats.slice() : []; S.found = null; S.sc = ''; S.logo = undefined; }); }
// Only customers added in ORBIT can be removed. The service takes everything saved about them too, including their health
function removeCust(btn) {
  if (!btn.dataset.sure) { btn.dataset.sure = 1; btn.textContent = 'Click again to remove'; return; }
  const n = S.set; NEWC.splice(NEWC.findIndex((c) => c.n === n), 1); [CSET, ALIGN, RULES, LOGOS, RAISED].forEach((o) => delete o[n]); keep('cust', n, null); closeSet(); saved(`${n} removed.`);
}
document.addEventListener('click', (e) => {
  const a = e.target.closest('[data-padd]'), d = e.target.closest('[data-pdel]'), f = e.target.closest('[data-sf]'), v = e.target.closest('[data-srcv]');
  if (a) { const k = Object.keys(PLAT); S.plats = S.plats.concat(a.dataset.padd).sort((p, q) => k.indexOf(p) - k.indexOf(q)); redrawConn(); }
  if (d) { S.plats = S.plats.filter((p) => p !== d.dataset.pdel); redrawConn(); }
  if (f) { S.sf = f.dataset.sf; redrawSrc(); }
  if (v) go(() => { S.srcv = v.dataset.srcv || null; S.sf = ''; S.sq = ''; if (S.srcv === 'src') SRCLIVE = null; });   // Source health reads afresh each time
});
document.addEventListener('input', (e) => { if (e.target.id === 'sq') { S.sq = e.target.value; redrawSrc(); } });
