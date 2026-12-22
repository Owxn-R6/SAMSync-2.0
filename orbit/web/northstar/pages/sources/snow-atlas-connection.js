// Connecting a customer's Snow Atlas, testing it and reading it
/* ============================================================ CUSTOMER SETTINGS: where a customer's sources are added.
   Snow Atlas API details, the ServiceNow ID, the check-in target, a connection test, and exactly what ORBIT will pull. */
// KEEP IN STEP: the same regions are in Regions in OrbitStore.cs, which refuses any other. A new one has to go in both
const REGIONS = [['westeurope', 'West Europe'], ['uksouth', 'UK South'], ['eastus2', 'East US 2'], ['australiasoutheast', 'Australia Southeast']];
/* ---------- Snow Atlas connections. The details and keys live in ORBIT's service; CONNS holds what it lets a page know (never the key) */
// CONNS: each customer's connection, by name. CONNDEMO: whether the made-up Snow Atlas is offered. MORNING: how the last daily reading went
// CONNSTORED: next to SAMSync, Snow Atlas is connected in the admin console and ORBIT scores the readings it stores, so ORBIT reads nothing itself
const CONNS = {}; let CONNDEMO = true, MORNING = {}, CONNSTORED = false;
// SAMPLE: goes with the made-up Snow Atlas, along with the data-demoacc button
const DEMO_ACC = { 'Harbour Lane Foods': 'harbourlane', 'Oakfield University': 'oakfield', 'Penrose Legal': 'penrose', 'Quayside Logistics': 'quayside', 'Redwood Housing': 'redwood' };   // customers with an account in the made-up Snow Atlas
// KEEP IN STEP: the names of the steps in Test() in SnowAtlas.cs. Shown while waiting, then replaced by the real answers
const CONN_STEPS = ['Sign in', 'Devices and scans', 'Extender names', 'Extenders', 'SaaS and cloud connectors', 'Container connectors'];
// Admins only. Everyone else gets customers' health from sync, never how they connect
async function loadConns() {
  if (!ME.admin) return;
  const r = await api({ op: 'conns' }); if (!r.ok) return;
  Object.keys(CONNS).forEach((k) => delete CONNS[k]); Object.assign(CONNS, r.conns); CONNDEMO = r.demo; MORNING = r.morning || {}; CONNSTORED = !!r.stored;
}
const clock = (t) => new Date(t).toLocaleTimeString('en-GB', { hour: '2-digit', minute: '2-digit' });
// What the daily reading last did. ORBIT reads everyone at 7am UK time, or when it's next opened
const morningLine = () => CONNSTORED ? `Snow Atlas is connected in the admin console${ME.console ? ` (<a href="${E(ME.console)}" target="_blank" rel="noopener noreferrer">Connections</a>)` : ''}. ORBIT scores each reading it stores there.` : `ORBIT reads every connected customer each morning at 7.${MORNING.at ? ` Last done ${dayAgo(MORNING.at)} at ${clock(MORNING.at)}: ${MORNING.read} read${MORNING.failed ? `, <button data-sf="fix">${MORNING.failed} couldn't be</button>` : ''}.` : ''}`;
// Redraws the list only, if somebody is typing in its search
const showConns = () => { if (S.view !== 'sources' || S.set) return; if (document.activeElement && document.activeElement.id === 'sq') redrawSrc(); else quietDraw(); };
// What's typed in a box, without spaces at the ends
const fval = (id) => { const e = document.getElementById(id); return e ? e.value.trim() : ''; };
// What's typed in the Snow Atlas form. The secret is blank unless it's new: the service then uses the saved one
const atlasForm = () => ({ region: fval('ar'), tenant: fval('at'), client: fval('ac'), secret: fval('as') });
const atlasErr = (m, id) => { const e = document.getElementById('aerr'); if (!e) { if (m) toast(m); return; } e.textContent = m || ''; if (m) { e.scrollIntoView({ block: 'nearest' }); document.getElementById(id)?.focus(); } };
// Which box to point at when the service refuses something, by the code it gives
const ATLAS_BOX = { region: 'ar', tenant: 'at', client: 'ac', secret: 'as' };
const stepRows = (steps) => `<div class="tsteps">${steps.map((s) => `<div class="ts"><span class="pk ${{ ok: 'ok', bad: 'bad', wait: 'spin' }[s.state] || ''}">${{ ok: '✓', bad: '✕', skip: '–' }[s.state] || ''}</span><b>${E(s.name)}</b><small>${E(s.text || '')}${s.state === 'bad' && s.perm && /permission/.test(s.text) ? ` <code>${E(s.perm)}</code>` : ''}</small></div>`).join('')}</div>`;
// What a result means: ok everything read, part some of it, bad can't connect
const CONN_SAY = { ok: 'Everything ORBIT needs is there.', part: 'It connects, but something is missing. ORBIT can still score what it can read.', bad: "ORBIT can't use this connection yet." };
const connResult = (r) => `${r.steps && r.steps.length ? stepRows(r.steps) : ''}<p class="hint last csay ${r.state}">${r.steps && r.steps.length ? CONN_SAY[r.state] : E(r.msg)}</p>`;
// Tries the details on screen without saving them
async function runTest() {
  const out = document.getElementById('testout'), btn = document.querySelector('[data-act=settest]'), name = S.set === '__new' ? '' : S.set; if (!out || btn.disabled) return;
  atlasErr(''); btn.disabled = true; out.innerHTML = stepRows(CONN_STEPS.map((n) => ({ name: n, state: 'wait' })));
  const r = await slowApi({ op: 'conn.test', name, ...atlasForm() });
  // They left the page while it was checking
  if (!out.isConnected) return;
  btn.disabled = false;
  if (!r.ok) { out.innerHTML = ''; atlasErr(r.error, ATLAS_BOX[r.code]); return; }
  out.innerHTML = connResult(r);
}
// Reads a saved connection: ORBIT tests it, collects the customer's health and shares it with everyone. Takes a few seconds, so nobody has to wait on the page
async function checkNow(name) {
  if (CONNS[name]) CONNS[name].state = 'checking'; showConns();
  const r = await slowApi({ op: 'conn.check', name }); if (!S.in) return;
  await loadConns(); await sync();
  const here = S.set === name && S.mode === 'conn', c = find(name);
  if (here && r.ok) { document.getElementById('testout').innerHTML = connResult(r); const p = document.getElementById('apill'), s = connState(c); p.className = `pill ${s[0]}`; p.textContent = s[1]; } else showConns();
  if (!r.ok) { if (r.code !== 'signin') toast(r.error); return; }
  toast(r.state === 'bad' ? `${name} isn't connected. ${r.msg}` : `${name} is connected${c && c.held ? '. Their health shows once their project is signed off' : r.state === 'part' ? ', but something is missing. See Sources' : ''}.`);
}
document.addEventListener('click', (e) => {
  const d = e.target.closest('[data-demoacc]'), n = e.target.closest('[data-connread]');
  if (d) {
    const name = S.set === '__new' ? S.found && S.found.name : S.set, k = DEMO_ACC[name]; if (!name) { toast('Choose the customer first.', 'hint'); return; }
    if (!k) { toast(`The made-up Snow Atlas has no account for ${name}. Try Harbour Lane Foods.`, 'hint'); return; }
    const box = document.querySelector('[data-act=setsecret]'); if (box) box.click();
    Object.entries({ ar: 'demo', at: 't-' + k, ac: 'demo-' + k, as: 'demo-secret-' + k }).forEach(([id, v]) => (document.getElementById(id).value = v)); atlasErr('');
  }
  if (n) { n.disabled = true; document.getElementById('testout').innerHTML = stepRows(CONN_STEPS.map((x) => ({ name: x, state: 'wait' }))); checkNow(S.set).finally(() => (n.disabled = false)); }
});
