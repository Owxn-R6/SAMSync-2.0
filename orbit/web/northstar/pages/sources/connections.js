// One customer's connections page, and adding a new customer
/* ============================================================ CONNECTIONS. Customers and their platforms are added in one place: Sources.
   ORBIT never asks which platforms a customer has. It knows from what is connected here, and everything else (the Customers list, filters,
   customer pages) reads c.plats. Saved: names and platforms only, never anything typed into a connection. */
const PLAT_WHAT = { 'Snow Atlas': 'Snow in the cloud', 'SLM / SPE': 'Snow License Manager', 'Flexera One': 'The wider Flexera platform', 'IT Visibility': 'Hardware and software inventory', 'Flexera CCO': 'Cloud costs', Xensam: 'Software and licences', Aternity: 'How devices and apps feel to use' };
// Platforms ORBIT can't connect to yet, grouped by how they sign in: [section, platforms it covers, colour, what ORBIT will ask for, note]
const CONN = [
  ['Snow License Manager', ['SLM / SPE'], PLAT['SLM / SPE'], ['Server address', 'API user name', 'API password'], 'Next in line after Snow Atlas.'],
  ['Flexera One', ['Flexera One', 'IT Visibility', 'Flexera CCO'], '#ffa347', ['Region', 'Organisation ID', 'Client ID', 'Client secret'], 'One sign-in covers Flexera One, IT Visibility and CCO.'],
  ['Xensam', ['Xensam'], '#F0569A', ['Web address', 'API account email', 'API password', 'API key'], 'Each customer has their own Xensam address.'],
  ['Riverbed Aternity', ['Aternity'], '#20c4b5', ['Web address', 'API account email', 'API password'], 'Each customer has their own Aternity address.'],
];
// ATLAS: the one platform ORBIT can really connect to so far. When another is built, take it out of CONN and give it its own form, the way Snow Atlas has one below
const ATLAS = ['Snow Atlas'];
// data-needs lists the platforms a section belongs to: it shows while any of them is on the customer
const needs = (list, on) => `data-needs="${list.join('|')}" ${list.some((p) => on.includes(p)) ? '' : 'hidden'}`;
// A label, its box, and an optional line of help. Used by forms all over ORBIT
const fld = (label, inner, help) => `<label class="fld"><span>${label}</span>${inner}${help ? `<small>${help}</small>` : ''}</label>`;
// Where a customer's connections stand: [colour, words, filter key]
function connState(c) {
  if (!c.plats.length) return ['', 'Nothing connected', 'none'];
  if (c.plats.includes('Snow Atlas') && CONNSTORED) return (HEALTH[c.n] || {}).from === 'stored' ? ['g', 'Connected', 'ok'] : ['a', 'Connect in admin console', 'todo'];
  if (c.plats.includes('Snow Atlas')) return { ok: ['g', 'Connected', 'ok'], part: ['a', 'Something missing', 'fix'], bad: ['r', "Can't connect", 'fix'], new: ['a', 'Not checked yet', 'fix'], checking: ['', 'Checking…', 'ok'] }[(CONNS[c.n] || {}).state] || ['a', 'Needs details', 'todo'];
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
// Next to SAMSync: no form, just where the connection lives and when ORBIT last scored a stored reading
const atlasStored = (c) => { const h = c && HEALTH[c.n]; return `<p class="hint">Snow Atlas is connected in the admin console, under <b>Connections</b>${ME.console ? ` (<a href="${E(ME.console)}" target="_blank" rel="noopener noreferrer">open it</a>)` : ''}. ORBIT scores each reading the console stores, so there's nothing to type here.</p>
        <p class="hint last">${h && h.from === 'stored' && h.checkedAt ? `Last reading ${dayAgo(h.checkedAt)} at ${new Date(h.checkedAt).toLocaleTimeString('en-GB', { hour: '2-digit', minute: '2-digit' })}.` : 'No stored reading for this customer yet.'}</p>`; };
// The Snow Atlas form, when ORBIT connects to it itself
const atlasForm_ = (k, on, isNew, c, did) => `<p class="hint">In the customer's Snow Atlas: <b>Settings › Application registrations › New</b>, give it the read permissions below, then paste its details here.</p>
        <div class="form twof">
          ${fld('Region', `<select id="ar">${(CONNDEMO ? [['demo', 'Made-up Snow Atlas']] : []).concat(REGIONS.map(([r, n]) => [r, `${n} · ${r}.snowsoftware.io`])).map(([r, n]) => `<option value="${r}" ${k && k.region === r ? 'selected' : ''}>${n}</option>`).join('')}</select>`)}
          ${fld('Tenant ID', `<input id="at" value="${k ? E(k.tenant) : ''}" autocomplete="off" spellcheck="false" placeholder="From Snow Atlas › Settings › Tenant">`)}
          ${fld('Client ID', `<input id="ac" value="${k ? E(k.client) : ''}" autocomplete="off" spellcheck="false" placeholder="From the application registration">`)}
          ${fld('Client secret', on ? `<div class="secret"><span>••••••••••••</span><button type="button" class="btn sm q" data-act="setsecret">Replace</button></div>` : `<input id="as" type="password" autocomplete="off" placeholder="Paste once: ORBIT stores it encrypted">`, on ? 'Stored encrypted, and never shown again.' : 'Nobody can read it back, not even admins.')}
        </div>
        <details class="more"><summary>Read permissions it needs, and what ORBIT reads</summary><div class="perms">${[['sam.computer.r', 'Devices and scans'], ['appmanagement.clients.r', 'Extenders'], ['id.applications.r', 'Extender and container names'], ['saas.connectors.r', 'SaaS and cloud connectors'], ['sam.containers.health.r', 'Container connectors']].map(([p, w]) => `<div class="perm" data-perm="${p}"><span class="pk ${did[p] === 'bad' ? 'bad' : did[p] ? '' : 'na'}">${did[p] === 'bad' ? '✕' : did[p] ? '✓' : '·'}</span><code>${p}</code><small>${w}</small></div>`).join('')}</div>
          <div class="pulls">${PULLS.filter((p) => p[0] === 'Snow Atlas').map((p) => `<div class="pull"><span class="tdot" style="background:#3aa0ff"></span><div><b>${p[1]}</b><small>${p[2]} · feeds <i>${p[3]}</i></small></div></div>`).join('')}<p class="fine">Read only. ORBIT keeps counts and statuses: no device names or users leave the customer's tenant.</p></div></details>
        <div id="aerr" class="gerr aerr" role="alert"></div>
        <div class="testrow"><button type="button" class="btn sm q" data-act="settest">Test connection</button>${on ? '<button type="button" class="btn sm q" data-connread="1">Read their health now</button>' : ''}<span class="muted">${on ? 'Testing changes nothing.' : 'Testing changes nothing. Saving connects them and reads their health.'}</span>${CONNDEMO && (isNew || DEMO_ACC[c.n]) ? '<button type="button" class="demolink" data-demoacc="1">Demo: use made-up details</button>' : ''}</div>
        <div id="testout" aria-live="polite">${k && k.steps ? connResult(k) : ''}</div>`;
// The page itself. isNew: adding a customer, otherwise changing one
function connections() {
  const isNew = S.set === '__new', c = isNew ? null : find(S.set), k = (c && CONNS[c.n]) || null, on = !!k, cs = c ? connState(c) : null, did = Object.fromEntries(((k && k.steps) || []).filter((s) => s.perm).map((s) => [s.perm, s.state])), sn = snOf(c), P = S.plats;
  return `<div class="wpage"><div class="crumb">${adminPages() ? '<button data-view="sources">Sources</button>' : '<button data-view="customers">Customers</button>'} / ${S.srcv === 'cust' && adminPages() ? '<button data-act="setback">Customer connections</button> / ' : ''}${isNew ? 'Add a customer' : E(c.n)}</div>
    <div class="chead reveal">${isNew ? '' : custBadge(c, true)}<div><div class="eyebrow">${isNew ? 'New customer' : 'Connections'}</div><h1 class="display">${isNew ? 'Add a customer' : E(c.n)}</h1></div>
      <div class="acts"><button class="btn q" data-act="setback">Cancel</button><button class="btn" data-act="connsave">${isNew ? 'Add customer' : 'Save changes'}</button></div></div>
    <div class="set connset">
      ${isNew ? `<section class="card reveal" style="--i:1"><div class="card-h"><span class="tdot" style="background:#A06BFF"></span><h3>Customer</h3><small>from SAMSync · sample until it's connected</small></div><div id="pickbox">${pickBox()}</div><div class="form">${fld('Account manager', '<input id="cam" list="ppl-am" placeholder="Who owns the account at Softcat" autocomplete="off">')}<datalist id="ppl-am">${amList().map((p) => `<option value="${E(p)}">`).join('')}</datalist></div><p class="hint last bad" id="cerr" role="alert" hidden></p></section>` : ''}
      <section class="card reveal" style="--i:1"><div class="card-h"><h3>Platforms</h3><small>ORBIT uses these everywhere, so there's nothing else to set</small></div><div id="platpick">${platPick()}</div></section>

      <section class="card reveal src-card" ${needs(ATLAS, P)} style="--i:2"><div class="card-h"><span class="tdot" style="background:#3aa0ff"></span><h3>Snow Atlas</h3><small>API connection</small><span class="sp">${k && k.checkedAt ? `<small class="cwhen">read ${dayAgo(k.checkedAt)} at ${new Date(k.checkedAt).toLocaleTimeString('en-GB', { hour: '2-digit', minute: '2-digit' })}</small>` : ''}<span class="pill ${on || (CONNSTORED && cs) ? cs[0] : ''}" id="apill">${on || (CONNSTORED && cs) ? cs[1] : 'Not connected'}</span></span></div>
        ${CONNSTORED ? atlasStored(c) : atlasForm_(k, on, isNew, c, did)}</section>

      ${CONN.map(([n, list, k, ask, note]) => `<section class="card src-card" ${needs(list, P)}><div class="card-h"><span class="tdot" style="background:${k}"></span><h3>${n}</h3><small>API connection</small><span class="sp"><span class="pill">Coming</span></span></div>
        <p class="hint">ORBIT can't connect to this yet. When it can, it will ask for:</p><div class="askfor">${ask.map((a) => `<span>${a}</span>`).join('')}</div><p class="hint last">${note}</p></section>`).join('')}

      ${isNew ? '' : `<section class="card reveal src-card" style="--i:3"><div class="card-h"><span class="tdot" style="background:#62d84e"></span><h3>ServiceNow</h3><small>cases, for every customer</small><span class="sp"><span class="pill ${sn ? 'g' : 'a'}">${sn ? 'Linked' : 'Not linked'}</span></span></div>
        <div class="form">${fld('ServiceNow ID', `<div class="inrow"><input id="snid" autocomplete="off" spellcheck="false" value="${sn ? E(sn.id) : ''}" placeholder="Account number (ACC…) or the account's sys_id"><button type="button" class="btn sm q" data-act="setfind">Find</button></div>`, 'Comes from SAMSync with the customer. ORBIT uses it to match their ServiceNow cases.')}</div>
        <div id="snout" aria-live="polite">${sn ? snFound(sn) : ''}</div></section>`}
      ${c && c.added && !c.ss ? '<div class="rmrow"><button class="btn sm q" data-act="custdel">Remove this customer</button></div>' : ''}
    </div></div>`;
}
// A customer added here is saved whole, so any change to one saves all of it
const keepNew = (c) => keep('cust', c.n, { am: c.am, plats: c.plats, sn: c.sn });
// The order matters: the connection is saved first. If the service refuses it, nothing else has changed and the form is still filled in
async function saveConn() {
  const isNew = S.set === '__new', m = S.found, er = document.getElementById('cerr'), btn = document.querySelector('[data-act=connsave]'); if (btn.disabled) return;
  if (isNew && !m) { er.textContent = 'Choose the customer first.'; er.hidden = false; document.getElementById('syncq').focus(); return; }
  const name = isNew ? m.name : S.set, plats = S.plats.slice(), d = atlasForm(), old = CONNS[name], am = fval('cam');
  // link: is there anything to send? Opening a connected customer and saving without touching the details sends nothing
  const link = !CONNSTORED && plats.includes('Snow Atlas') && (old ? d.secret || ['region', 'tenant', 'client'].some((f) => d[f] !== old[f]) : !!(d.tenant || d.client || d.secret));
  atlasErr('');
  if (link) {
    btn.disabled = true; const r = await api({ op: 'conn.save', name, ...d }); btn.disabled = false;
    if (!r.ok) { atlasErr(r.error, ATLAS_BOX[r.code]); return; }
    CONNS[name] = r.conn;
  }
  if (!plats.includes('Snow Atlas')) delete CONNS[name];
  if (isNew) { const c = newCust({ n: name, am, plats, sn: m }); NEWC.push(c); keepNew(c); S.found = null; S.sf = ''; S.sq = ''; S.srcv = 'cust'; }
  else { const c = find(name); if (JSON.stringify(c.plats) !== JSON.stringify(plats)) { c.plats = plats; if (c.added && NEWC.includes(c)) keepNew(c); else keep('plats', name, plats); linkTH(); } }
  closeSet();
  const ok = await saved(isNew ? `${name} added.${link ? ' Connecting to their Snow Atlas…' : ''}` : link ? 'Saved. Connecting to their Snow Atlas…' : 'Connections saved.');
  if (link && ok) checkNow(name);
}
// Leaves settings or connections and goes back to the page underneath
const closeSet = () => go(() => { S.set = null; S.tgt = null; S.mode = null; });
async function openConn(name) { await loadConns(); const c = name && find(name); go(() => { if (S.view !== 'sources') S.srcv = null; if (c) S.srcv = 'cust'; if (adminPages()) S.view = 'sources'; S.cust = null; S.set = c ? c.n : '__new'; S.mode = 'conn'; S.plats = c ? c.plats.slice() : []; S.found = null; S.sc = ''; S.logo = undefined; }); }
// Only customers added in ORBIT can be removed. The service takes everything saved about them too, including their key
function removeCust(btn) {
  if (!btn.dataset.sure) { btn.dataset.sure = 1; btn.textContent = 'Click again to remove'; return; }
  const n = S.set; NEWC.splice(NEWC.findIndex((c) => c.n === n), 1); [CSET, ALIGN, RULES, LOGOS, RAISED].forEach((o) => delete o[n]); keep('cust', n, null); closeSet(); saved(`${n} removed.`);
}
document.addEventListener('click', (e) => {
  const a = e.target.closest('[data-padd]'), d = e.target.closest('[data-pdel]'), f = e.target.closest('[data-sf]'), v = e.target.closest('[data-srcv]');
  if (a) { const k = Object.keys(PLAT); S.plats = S.plats.concat(a.dataset.padd).sort((p, q) => k.indexOf(p) - k.indexOf(q)); redrawConn(); }
  if (d) { S.plats = S.plats.filter((p) => p !== d.dataset.pdel); redrawConn(); }
  if (f) { S.sf = f.dataset.sf; redrawSrc(); }
  if (v) loadConns().then(showConns); if (v) go(() => { S.srcv = v.dataset.srcv || null; S.sf = ''; S.sq = ''; });
});
document.addEventListener('input', (e) => { if (e.target.id === 'sq') { S.sq = e.target.value; redrawSrc(); } });
