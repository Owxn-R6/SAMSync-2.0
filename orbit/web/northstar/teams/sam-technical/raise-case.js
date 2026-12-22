// SAM Technical: raising a ServiceNow case from a problem
/* ============================================================ RAISING CASES: one ServiceNow case per problem.
   Each problem has a key from the engine (e.g. "connector|Microsoft 365"). ORBIT writes "ORBIT|<key>" into the case's
   correlation_id, so every case is tied to exactly one problem, a problem never gets two open cases, and audits can trace it. */
// Cases ORBIT raised: customer, then problem key, then the case. What's in each is in OrbitStore.cs (RaiseCase), which also follows them: closedAt, check and gone come from there.
// ServiceNow's own cases are in c.th.cases. DUJ cases are filed under 'site:<name>'
const RAISED = {};
// Finds the case for a problem, if there is one, so nobody raises it twice
function caseFor(c, key) {
  if (!key) return null; const x = c.th || {};
  const sn = (x.cases || []).find((k) => k.issue === key); if (sn) return sn;
  const r = (RAISED[c.n] || {})[key]; return r && r.id ? { ...r, local: true } : null;   // no id: made up by the prototype, before ORBIT could raise any
}
// Does this case stop another being raised? Open ones do, and ones that have just closed, until a reading says whether it worked. KEEP IN STEP: Holds in OrbitStore.cs
const raisedHolds = (k) => !!k && (!k.local || !k.closedAt || (k.check === 'waiting' && Date.now() - new Date(k.closedAt) < 2 * 864e5));
const mayRaise = (c, key) => !raisedHolds(caseFor(c, key));
// The cases ORBIT raised for a customer. Open ones leave out any that ServiceNow's own list already has. Closed ones go from the page a month after they're known to be fixed
const raisedFor = (n) => Object.values(RAISED[n] || {}).filter((k) => k && k.id);
const openRaised = (n, has = []) => raisedFor(n).filter((k) => !k.closedAt && !has.some((h) => h.number === k.number));
const doneRaised = (n) => raisedFor(n).filter((k) => k.closedAt && (k.check !== 'fixed' || Date.now() - new Date(k.checkedAt) < 30 * 864e5)).sort((a, b) => b.closedAt.localeCompare(a.closedAt));
const CHECKED = { fixed: ['g', 'Fixed'], still: ['r', 'Still there'], waiting: ['', 'Not checked yet'] };
// One line about a problem's case, for the What to fix list
function caseLine(k) {
  if (!k.closedAt) return [`${k.number} · ${k.state || 'New'}${k.local ? ' · raised from ORBIT' : ''}`, ''];
  return k.check === 'still' ? [`${k.number} closed, but the problem is still there`, 'bad'] : k.check === 'fixed' ? [`${k.number} fixed this before, and it's back`, 'bad'] : [`${k.number} closed. ORBIT checks whether it worked at the next reading`, ''];
}
// Closed cases on the customer's page, and whether each one really worked
const doneCases = (c) => { const d = doneRaised(c.n); return d.length ? `<h4 class="casesub">Closed, raised from ORBIT</h4><div class="cases">${d.map((k) => { const [cl, w] = CHECKED[k.check] || CHECKED.waiting; return `<div class="case"><div class="t"><b>${E(k.number)}</b> ${E(k.title)}<small>closed ${ago(k.closedAt)} · <span class="pill ${cl}">${w}</span></small></div></div>`; }).join('')}</div>` : ''; };
// The category each kind of problem gets in ServiceNow. The first half of the problem's key chooses it. These need checking against Softcat's real categories
const KIND = { extender: 'Snow Atlas · Extender', 'extender-release': 'Snow Atlas · Extender upgrade', connector: 'Snow Atlas · Connector', agents: 'Snow Atlas · Agent upgrade', coverage: 'Snow Atlas · Inventory coverage', arriving: 'Snow Atlas · Data arriving', housekeeping: 'Snow Atlas · Housekeeping' };
// Fills in the case from what ORBIT knows. f is the problem: text, title, level, key
function caseDraft(c, f) {
  const x = c.th, [kind, item] = f.key.split('|'), when = new Date().toLocaleString('en-GB', { day: 'numeric', month: 'short', year: 'numeric', hour: '2-digit', minute: '2-digit' });
  const ago = (s) => { if (!s) return 'never'; const h = (Date.now() - new Date(s)) / 36e5; return h < 48 ? `${Math.floor(h)} hours ago` : `${Math.floor(h / 24)} days ago`; };
  // facts go in the internal notes: [label, value], different for each kind of problem
  let facts = [];
  if (kind === 'extender' || kind === 'extender-release') { const e = (x.extenders || []).find((v) => v.name === item) || {}; facts = [['Extender', item], ['Status', e.status || 'Unknown'], ['Last heartbeat', ago(e.lastHeartbeat)], ['Release', `${e.release || '?'} (latest ${x.latestExtender || '?'})`]]; }
  else if (kind === 'connector') { const k = (x.connectors || []).find((v) => v.name === item) || {}; facts = [['Connector', item], ['Type', k.type || ''], ['Settings check', k.settings || '—'], ['Sync', k.sync || '—'], ['Last sync', ago(k.lastSync)]].concat(k.message ? [['Message', k.message]] : []); }
  else if (kind === 'agents') { const rows = (x.agentVersions || []).filter((v) => item === 'older' ? v.support === 'supported' && v.current !== 'current' : v.support !== 'supported' && (item.startsWith('5') ? parseInt(v.version, 10) <= 5 : parseInt(v.version, 10) === parseInt(item, 10) && item.includes('Unix') === v.version.includes('Unix'))); facts = rows.map((v) => [`Agent ${v.version}`, `${v.devices.toLocaleString('en-GB')} devices · ${v.supportLabel}`]).concat([['Upgrade to', TH.rules.currentAgents[0]]]); }
  else if (kind === 'coverage') facts = [['Active devices', (x.devices || 0).toLocaleString('en-GB')], [`Scanned in ${x.days || 7} days`, `${(x.reporting || 0).toLocaleString('en-GB')} (${Math.floor(x.reportingPct)}%)`], ['Target', `${x.target}%`]];
  else facts = [['Detail', f.text]];
  // What the customer reads: plain words, one ask, signed as raised from ORBIT on their behalf by SAM Technical
  const first = (c.contacts[0] || ['there'])[0].split(' ')[0], sup = (x.agentVersions || []).find((v) => v.support !== 'supported');
  // What the customer is told, for each kind of problem: [what we found, what we'd like them to do]. No internal details, scores or blame here
  const say = {
    connector: [`your Snow Atlas connector "${item}" isn't collecting data at the moment (${String((facts.find((v) => v[0] === 'Message') || facts.find((v) => v[0] === 'Sync') || ['', 'not syncing'])[1]).replace(/\.$/, '')})`, 'Could you check its sign-in details and permissions in Snow Atlas, or let us know a good time to look at it together?'],
    extender: [`your Snow Extender "${item}" isn't running properly (${(facts.find((v) => v[0] === 'Status') || ['', ''])[1].toLowerCase()}, last heard from ${(facts.find((v) => v[0] === 'Last heartbeat') || ['', ''])[1]})`, 'Could you check the server it runs on is up and the Snow Extender service is running?'],
    'extender-release': [`your Snow Extender "${item}" is on an older release (${(facts.find((v) => v[0] === 'Release') || ['', ''])[1]})`, `We recommend upgrading it to ${x.latestExtender}. Let us know when suits and we'll help.`],
    agents: [item === 'older' ? `some of your devices are on an older Snow agent` : `${facts.filter((v) => v[0].startsWith('Agent')).reduce((s, v) => s + parseInt(v[1].replace(/,/g, ''), 10), 0).toLocaleString('en-GB')} of your devices are on Snow agent ${item}, which ${sup ? sup.supportLabel.toLowerCase() : 'is out of support'}`, `We recommend upgrading them to agent ${TH.rules.currentAgents[0]}. Would you like us to plan the upgrade with you?`],
    coverage: [`only ${Math.floor(x.reportingPct)}% of your active devices have sent inventory in the last ${x.days || 7} days, against a target of ${x.target}%`, 'Could you help us find the devices that aren\'t scanning? We can send you the list.'],
    arriving: ['no new inventory has reached Snow Atlas recently', 'Could you check the Extender and agents are running?'],
    housekeeping: [`${(x.old90 || 0).toLocaleString('en-GB')} devices haven't been seen for over 90 days but are still in Snow Atlas`, 'Shall we archive them so your figures stay accurate?'],
  }[kind] || [f.text, ''];
  const msg = `Hi ${first},\n\nDuring our routine health check, our SAM Technical team found that ${say[0]}.\n\n${say[1]}\n\nThis case was raised from ORBIT on your behalf by ${ME.name}, SAM Technical, Softcat.`;
  // Priority comes from how bad the problem is: red is High, amber Moderate, anything else Low. People can change it before raising
  return { short: `${f.title || f.text} – ${c.n}`, kind: KIND[kind] || 'Snow Atlas', priority: f.level === 'red' ? '2 - High' : f.level === 'amber' ? '3 - Moderate' : '4 - Low', msg,
    desc: `${f.text}\n\n${facts.map(([a, b]) => `${a}: ${b}`).join('\n')}\n\nTechnical health ${x.score}/100 (${x.band}) · ${x.platform}\nRaised from ORBIT by ${ME.name} (SAM Technical) on ${when}.`, corr: `ORBIT|${f.key}` };
}
// SAMPLE: the ServiceNow groups. The real ones will need their IDs, not only their names. KEEP IN STEP: CaseGroups in OrbitStore.cs
const GROUPS = ['SAM Technical', 'SAM Intelligence'];
// Opens the form. A customer with no ServiceNow ID can be looked at, but not raised
function openRaise(cn, key) {
  const c = find(cn), f = (c.th.fixes || []).find((v) => v.key === key); if (!f || !mayRaise(c, key)) return; const d = caseDraft(c, f), last = caseFor(c, key), x = c.th, ok = !!x.serviceNowSysId;
  closeRaise(true); const el = document.createElement('div'); el.id = 'raisewrap';
  el.innerHTML = `<div class="scrim" data-act="raiseclose"></div><div class="rmodal" role="dialog" aria-label="Raise a ServiceNow case">
    <div class="card-h"><span class="tdot" style="background:#62d84e"></span><h3>Raise a ServiceNow case</h3><small>one problem, one case</small>
      <span class="sp"><span class="seg mini"><button class="on" data-act="raiseedit">Edit</button><button data-act="raiseprev">Preview</button></span></span></div>
    <div class="set redit"><div class="form">
      ${last ? `<p class="fine">${E(caseLine(last)[0])}. This raises a new one.</p>` : ''}
      <div class="row2"><label class="fld"><span>Company (account)</span><div class="ro">${ok ? `${E(x.serviceNowName)} · ${E(x.serviceNowId)}` : '<span style="color:var(--amber)">No ServiceNow ID: add it in Sources first</span>'}</div></label>
        <label class="fld"><span>Customer contact</span><select id="r-contact">${c.contacts.map((p, i) => `<option value="${i}">${E(p[0])} · ${E(p[1])}</option>`).join('')}</select></label></div>
      <label class="fld"><span>Subject (short description)</span><input id="r-short" maxlength="160" value="${E(d.short)}"></label>
      <div class="row2"><label class="fld"><span>Category</span><div class="ro">${E(d.kind)}</div></label>
        <label class="fld"><span>Priority</span><select id="r-pri">${['1 - Critical', '2 - High', '3 - Moderate', '4 - Low'].map((p) => `<option ${p === d.priority ? 'selected' : ''}>${p}</option>`).join('')}</select></label></div>
      <div class="row2"><label class="fld"><span>Assignment group</span><select id="r-group">${ME.raw && ME.raw.notSent ? '<option value="">ServiceNow connector\'s group</option>' : ''}${GROUPS.map((g) => `<option>${g}</option>`).join('')}</select></label>
        <label class="fld"><span>Assigned to</span><input id="r-assign" value="${E(ME.name)}"></label></div>
      <label class="fld"><span>Message to the customer <em class="vis">customer can see this</em></span><textarea id="r-msg" rows="8">${E(d.msg)}</textarea></label>
      <label class="fld"><span>Technical details <em class="vis int">internal work notes</em></span><textarea id="r-desc" rows="8">${E(d.desc)}</textarea></label>
      <label class="fld"><span>Problem ID (correlation_id)</span><div class="ro"><code>${E(d.corr)}</code></div><small>Ties this case to this one problem, for auditing</small></label>
    </div></div>
    ${ME.raw && ME.raw.notSent ? '<p class="fine" role="note">Nothing is sent to ServiceNow yet: this is saved for review in the Admin console.</p>' : ''}
    <div class="rprev" hidden></div>
    <div class="ract"><button class="btn q" data-act="raiseclose">Cancel</button><button class="btn q" data-act="raiseprev">Preview</button><button class="btn" data-act="raisego" data-c="${E(c.n)}" data-k="${E(key)}" ${ok ? '' : 'disabled'}>Raise in ServiceNow</button></div></div>`;
  el.dataset.c = cn; el.dataset.k = key;
  document.body.appendChild(el); setTimeout(() => document.getElementById('r-short')?.focus(), 50);
}
// What the case will look like once it's in ServiceNow, built from what's in the form right now
// Reads the form as it is now, for the preview and for raising
function raiseVals() {
  const el = document.getElementById('raisewrap'), c = find(el.dataset.c), x = c.th, v = (id) => document.getElementById(id).value, p = c.contacts[+v('r-contact')] || ['', ''];
  return { c, x, contact: p, short: v('r-short'), pri: v('r-pri'), group: v('r-group'), assign: v('r-assign'), msg: v('r-msg'), desc: v('r-desc'), corr: `ORBIT|${el.dataset.k}`, kind: caseDraft(c, c.th.fixes.find((f) => f.key === el.dataset.k)).kind };
}
function showPreview(on) {
  const el = document.getElementById('raisewrap'); if (!el) return;
  el.querySelector('.redit').hidden = on; const pv = el.querySelector('.rprev'); pv.hidden = !on;
  el.querySelectorAll('.seg.mini button').forEach((b) => b.classList.toggle('on', (b.dataset.act === 'raiseprev') === on));
  el.querySelector('.ract [data-act="raiseprev"]').hidden = on;
  if (!on) return; const r = raiseVals(), now = new Date().toLocaleString('en-GB', { day: '2-digit', month: '2-digit', year: 'numeric', hour: '2-digit', minute: '2-digit' });
  const f2 = (a, b) => `<div class="pf"><span>${a}</span><b>${b}</b></div>`;
  pv.innerHTML = `<div class="sncase"><div class="snbar"><b>Case</b><span>New record</span><span class="sp"></span><span class="snpill">${E(r.pri)}</span></div>
    <div class="sngrid">${f2('Number', 'Assigned on save')}${f2('State', 'New')}${f2('Account', E(r.x.serviceNowName) + ` <small>${E(r.x.serviceNowId)}</small>`)}${f2('Priority', E(r.pri))}
      ${f2('Contact', `${E(r.contact[0])} <small>${E(r.contact[1])}</small>`)}${f2('Category', E(r.kind))}${f2('Assignment group', E(r.group) || 'From the ServiceNow connector\'s case settings (the first, if it has several)')}${f2('Assigned to', E(r.assign) || '—')}
      ${f2('Opened by', `${E(ME.name)} <small>via ORBIT</small>`)}${f2('Correlation ID', `<code>${E(r.corr)}</code>`)}</div>
    <div class="snsec"><span>Short description</span><p class="snshort">${E(r.short)}</p></div>
    <div class="snsec"><span>Additional comments <em class="vis">customer visible</em></span><div class="snnote cust"><small>${E(ME.name)} · ${now}</small><pre>${E(r.msg)}</pre></div></div>
    <div class="snsec"><span>Work notes <em class="vis int">internal</em></span><div class="snnote"><small>${E(ME.name)} · ${now}</small><pre>${E(r.desc)}</pre></div></div></div>
    <p class="fine" style="padding:0 20px">This is how the case will look in ServiceNow. The customer gets the comment above by email, from ServiceNow.</p>`;
}
function closeRaise(now) { shut('raisewrap', now); }
// The service raises the case (RaiseCase in OrbitStore.cs). Next to SAMSync it's only saved for review (not sent). In a demo it goes to the practice ServiceNow
let RAISING = false;
function doRaise(cn, key) {
  if (RAISING) return; const r = raiseVals(), b = document.querySelector('#raisewrap [data-act="raisego"]'); b.disabled = true; b.textContent = 'Raising…';
  // If it didn't work the form stays as it was, so nothing typed is lost
  sendCase(cn, key, { title: r.short, kind: r.kind, priority: r.pri, group: r.group, assign: r.assign, contact: r.contact[0], msg: r.msg, notes: r.desc }).then((k) => {
    if (k) { closeRaise(); quietDraw(); return; } if (b.isConnected) { b.disabled = false; b.textContent = 'Raise in ServiceNow'; } });
}
// Raises one case, and gives back the case, or null if it didn't happen (having said why)
async function sendCase(cn, issue, v) {
  RAISING = true; const r = await api({ op: 'case.raise', key: cn, issue, ...v }).finally(() => { RAISING = false; });
  if (!r.ok) { if (r.code !== 'signin') toast(r.error); if (r.code === 'taken' || r.code === 'gone') { closeRaise(); REV = 0; sync(); } return null; }
  if (r.before === REV) REV = r.rev;   // as keep() does in saving.js
  if (r.notSent) { toast('Saved for review in the Admin console. Nothing was sent to ServiceNow'); return {}; }
  (RAISED[cn] = RAISED[cn] || {})[issue] = r.case;
  toast(r.linked ? `${r.case.number} was already open for this, so ORBIT linked it` : `${r.case.number} raised${r.practice ? ' in the practice ServiceNow. Nothing was sent to the customer' : ` in ServiceNow for ${cn}`}`);
  return r.case;
}

// Picking a different customer contact on a case updates the greeting in the customer message
document.addEventListener('change', (e) => { if (e.target.id !== 'r-contact') return; const c = find(document.getElementById('raisewrap').dataset.c), p = c.contacts[+e.target.value], m = document.getElementById('r-msg'); if (p) m.value = m.value.replace(/^Hi [^,\n]*,/, `Hi ${p[0].split(' ')[0]},`); });
