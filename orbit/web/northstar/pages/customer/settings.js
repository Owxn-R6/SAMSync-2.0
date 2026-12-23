// A customer's settings page
/* Customer settings: who they are and the team's rules. What they're connected to lives in Sources */
// S.set is the customer. Nothing is saved until Save changes, which runs each part's own save (see setsave in start.js). Only SAM Technical and admins can change the health rules
function settings() {
  const c = find(S.set), x = c.th, rule = ruleOf(c), tgt = S.tgt ?? rule.target, lock = canAlign() ? '' : 'disabled', atlas = c.plats.includes('Snow Atlas');
  return `<div class="crumb"><button data-act="setback">${E(c.n)}</button> / Settings</div>
    <div class="chead reveal"><div><div class="eyebrow">Customer settings</div><h1 class="display">${E(c.n)}</h1></div>
      <div class="acts">${ME.view ? '<button class="btn q" data-act="setback">Back</button>' : '<button class="btn q" data-act="setback">Cancel</button><button class="btn" data-act="setsave">Save changes</button>'}</div></div>
    ${ME.view ? `<div class="note reveal">${ic('users')}<span>Your account can look at these settings but not change them.</span></div>` : ''}
    <div class="two set" ${ME.view ? 'inert' : ''}>
      <section class="card reveal" style="--i:1"><div class="card-h"><h3>Customer</h3></div><div class="form">
        <div class="fld"><span>Logo</span><div class="logobox" id="logobox">${logoBox(c)}</div></div>
        <div class="fld"><span>Customer name</span><div class="rofld"><b>${E(c.n)}</b><small>${snOf(c) ? `ServiceNow ID ${E(snOf(c).id)}` : 'ServiceNow not linked yet'}</small></div><small>Names come from SAMSync, matched by ServiceNow ID, so they can't be changed here.</small></div>
        ${amField(c)}${alignField(c)}
        ${svcBlock(c)}
      </div></section>
      <div style="display:grid;gap:18px;align-content:start">
        <section class="card reveal" style="--i:2"><div class="card-h"><h3>Platforms</h3><small>picked up from Sources</small></div><div class="srcpl">${platPills(c)}</div>${ME.admin ? `<div class="testrow"><button class="btn sm q" data-act="conn" data-c="${E(c.n)}">Manage in Sources</button></div>` : '<p class="hint last">Ask your ORBIT admin to change these.</p>'}</section>
        ${atlas ? `<section class="card reveal" style="--i:2"><div class="card-h"><h3>Technical health</h3><small>this customer's rules</small></div><div class="form">
          ${fld(`Check-in target <b id="tgtv">${tgt}%</b>`, `<input type="range" id="tgt" min="50" max="100" step="5" value="${tgt}" ${lock}>`, 'Share of active devices that must scan within the reporting window. Under target, the customer can\'t be green.')}
          ${fld('Reporting window', `<select id="rwin" ${lock}>${WINDOWS.map((d) => `<option value="${d}" ${d === rule.days ? 'selected' : ''}>${d} days</option>`).join('')}</select>`, 'A device counts as reporting if it has scanned in this time. Shorter is stricter. 7 days is the usual choice.')}
          <div class="preview" id="tgtprev">${tgtPreview(x, tgt, rule.days)}</div>${lock ? '<p class="hint last">SAM Technical sets these.</p>' : ''}
        </div></section>` : ''}
      </div>
    </div>`;
}
// What ORBIT reads, and where it's used: [source, what, when, which part of the score, the permission it needs]. Only words for people to read: the reading itself is in SnowAtlas.cs. Change both together
const PULLS = [
  ['Snow Atlas', 'Active devices, and how many scanned in the last 7, 14 and 30 days', 'Each reading', 'Inventory coverage', 'sam.computer.r'],
  ['Snow Atlas', 'Newest scan received', 'Each reading', 'Data arriving', 'sam.computer.r'],
  ['Snow Atlas', 'Extenders: status, release, last heartbeat', 'Each reading', 'Extenders', 'appmanagement + id.applications.r'],
  ['Snow Atlas', 'SaaS, cloud and container connectors: checks and last sync', 'Each reading', 'SaaS and cloud connectors', 'saas.connectors.r + sam.containers.health.r'],
  ['Snow Atlas', 'Snow agent version on each device (counts only)', 'Each reading', 'Agent versions', 'sam.computer.r'],
  ['ServiceNow', 'Open cases on the customer\'s account', 'On a schedule', 'Cases', 'Read on customer cases'],
];
// Shows what a new target would do to the score before saving. It works on a copy, so nothing changes until then
function tgtPreview(x, t, d) {
  if (!x || x.reportingPct == null) return `Coverage points at this target: hitting ${t}% earns 30 of 40, below ${t / 2}% earns 0.`;
  const y = rescore(JSON.parse(JSON.stringify(x)), { target: t, days: d }), p = y.reportingPct, pts = covPts(p, t);
  return `<b>${Math.floor(p)}%</b> have scanned in the last ${d} days, so coverage would score <b>${pts.toFixed(1)} / 40</b> and technical health <b>${y.score}</b> ${p >= t ? '<span class="pill g">on target</span>' : '<span class="pill r">under target: held below green</span>'}`;
}
const redrawRules = () => { const c = find(S.set), t = +document.getElementById('tgt').value, d = +document.getElementById('rwin').value; document.getElementById('tgtv').textContent = t + '%'; document.getElementById('tgtprev').innerHTML = tgtPreview(c && c.th, t, d); };
document.addEventListener('change', (e) => { if (e.target.id === 'rwin') redrawRules(); });
document.addEventListener('input', (e) => { if (e.target.id === 'tgt') { S.tgt = +e.target.value; redrawRules(); } });
