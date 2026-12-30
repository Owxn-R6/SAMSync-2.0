// Who looks after a customer: managed services, aligned consultant and account manager
/* Which Softcat services a customer has, and who their contact is. Saved per customer. */
// [key, name, the question, words over the contact box, the team it belongs to]. The key is that team's k, so it always has that team's colour. TO ADD A SERVICE: add a line here, and who can be picked for it in teamPpl
const SVC = [['intel', 'SAM Intelligence managed service', 'Does this customer have the Intelligence managed service?', 'Intelligence contact', 'SAM Intelligence', 'Turn on if they take the service. It marks them as managed, so SAM Intelligence reports on them.'],
  ['cjt', 'Customer Journey (CJT)', 'Does this customer have a Customer Journey contact?', 'CJT contact', 'Customer Journey', 'Turn on if someone in Customer Journey looks after them, and name that person.']];
// Who can be picked for each service, from Sync's feed: its people who can be assigned work, and its active people with Customer Journey's first. Away from SAMSync, nobody: a name can still be typed
const teamPpl = (k) => (k === 'intel' ? (SAMFEED && SAMFEED.analysts) || [] : ((SAMFEED && SAMFEED.people) || []).slice().sort((a, b) => /journey/i.test(b[1]) - /journey/i.test(a[1]) || a[0].localeCompare(b[0])).map((x) => x[0]));
// CSET: each customer's answers. intel: true means they have it, and intelName is their contact there
const CSET = Object.assign({ 'Contoso Ltd': { intel: true, intelName: 'Marcus Lee', cjt: true, cjtName: 'Priya Shah' } });
const CSET0 = JSON.parse(JSON.stringify(CSET));   // the sample answers, before anything saved is laid over them
function svcBlock(c) {
  const v = (c && CSET[c.n]) || {};
  // Next to Sync the Intelligence service is the customer's SAM Intelligence product there, so it can't be switched here
  const fixed = (k) => k === 'intel' && fromSamSync(c);
  return `<div class="svc">${SVC.map(([k, label, q, fl, , help]) => `<div class="svcrow ${v[k] ? 'open' : ''}" data-svcrow="${k}" style="--c:${teamOf(k).c}">
    <label class="tog"><input type="checkbox" data-svc="${k}" ${v[k] ? 'checked' : ''} ${fixed(k) ? 'disabled' : ''}><span class="sw"></span><span class="tl"><b>${label}</b><small>${fixed(k) ? "Follows the customer's SAM Intelligence product in Sync" : q}</small></span></label>${helpTip(label, help)}
    <div class="svcf"><div>${`<label class="fld"><span>${fl}</span><input id="svc-${k}" list="ppl-${k}" value="${E(v[k + 'Name'] || '')}" placeholder="Name of their ${fl.replace(' contact', '')} contact"></label>`}
      <datalist id="ppl-${k}">${teamPpl(k).map((p) => `<option value="${E(p)}">`).join('')}</datalist></div></div></div>`).join('')}</div>`;
}
// Saves only when something changed
function saveSvc() {
  const name = S.set; if (!name || name === '__new') return;
  const o = {}; SVC.forEach(([k]) => { const cb = document.querySelector(`[data-svc="${k}"]`), inp = document.getElementById('svc-' + k); o[k] = !!(cb && cb.checked); if (o[k] && inp) o[k + 'Name'] = inp.value.trim(); });
  const was = CSET[name] || {}; if (SVC.every(([k]) => !!was[k] === o[k] && (!o[k] || (was[k + 'Name'] || '') === (o[k + 'Name'] || '')))) return;
  CSET[name] = o; keep('svc', name, o);
}
/* The consultant aligned to a customer comes from their SAMSync project, and goes completely when the project is signed off. Until then, SAM Technical (or an admin)
   can choose somebody else in the customer's settings: their open project moves to that person as well. ALIGN holds those choices. */
// The consultants who can be picked: SAMSync's Consultants and Leads, SAM Technical's first (samsync.js sends them). A name that isn't here can still be typed
const consultants = () => ((SAMFEED && SAMFEED.consultants) || []).slice().sort((a, b) => /technical/i.test(b[1]) - /technical/i.test(a[1]) || a[0].localeCompare(b[0])).map((x) => x[0]);
const ALIGN = {};
const canRules = () => !ME.view && (ME.admin || ME.team === 'Technical' || ME.home === 'cjt');
// The aligned consultant goes into Sync's project, so Sync's Support role can't change it (ORBIT refuses it too)
const canAlign = () => canRules() && !ME.support;
// Their open SAMSync project's consultant (the newest open one with somebody on it)
const ssProject = (c) => (c && c.ss && (c.ss.projects || []).find((x) => x.open && x.who)) || null;
const fromProject = (c) => { const p = projOf(c), s = ssProject(c); return p ? p.who0 || p.who : s ? s.who : ''; };
// Are they being set up? Only then do they have an aligned consultant
const hasJob = (c) => !!projOf(c) || !!ssProject(c) || inSetup(c);
// Whoever was chosen in ORBIT, otherwise whoever SAMSync says
const alignedTo = (c) => (hasJob(c) ? ALIGN[c.n] || fromProject(c) : '');
// who0 remembers the project's own consultant, so clearing the choice puts them back
const applyAlign = () => PROJ.forEach((p) => { p.who0 = p.who0 || p.who; p.who = ALIGN[p.c] || p.who0; });
function saveAlign() {
  const el = document.getElementById('aligned'), c = el && find(S.set); if (!c) return;
  const v = el.value.trim().replace(/\s+/g, ' '), name = consultants().find((p) => p.toLowerCase() === v.toLowerCase()) || v;
  if (name === alignedTo(c)) return;
  if (name && name !== fromProject(c)) ALIGN[c.n] = name; else delete ALIGN[c.n];
  keep('align', c.n, ALIGN[c.n] || null); applyAlign();
}
const alignField = (c) => (!canAlign() || !hasJob(c) ? '' : '<div class="fld-help">' + fld('Aligned consultant', `<input id="aligned" list="ppl-cons" autocomplete="off" value="${E(alignedTo(c))}" placeholder="Name of their SAM Technical consultant">`, projOf(c) ? 'Their project and its jobs in Team actions move to this person too.' : '') + helpTip('Aligned consultant', 'The SAM Technical consultant who looks after this customer. Changing it also moves their open project to that person.') + '</div>'
  + `<datalist id="ppl-cons">${[...new Set(consultants().concat(Object.values(ALIGN)))].map((p) => `<option value="${E(p)}">`).join('')}</datalist>`);
document.addEventListener('click', (e) => { const b = e.target.closest('[data-align]'); if (!b) return;
  go(() => { S.set = b.dataset.align; S.mode = null; S.tgt = null; S.logo = undefined; }); setTimeout(() => { const i = document.getElementById(b.dataset.field || 'aligned'); if (i) { i.focus(); i.select(); } }, 450); });
// The Softcat people on a customer page: aligned consultant, account manager, plus Intelligence and CJT contacts when the customer has them
// alone: without the customer's own heading underneath, when their people are somewhere else on the page
function softcatTeam(c, alone) {
  const v = CSET[c.n] || {}, con = alignedTo(c), edit = canAlign() ? `<button class="plink" data-align="${E(c.n)}" aria-label="${con ? 'Change' : 'Choose'} the aligned consultant">${con ? 'Change' : 'Choose'}</button>` : '', rows = (hasJob(c) ? [['Aligned consultant, SAM Technical', con || 'Not aligned yet', teamOf('tech').c, edit]] : []).concat([[c.ss && c.ss.amLocal ? 'Account manager, set by hand (ServiceNow no longer changes it)' : 'Account manager', c.am || NOAM, '#7d8499', `${ME.view ? '' : `<button class="plink" data-align="${E(c.n)}" data-field="acctmgr" aria-label="Change the account manager">Change</button>`}`]], SVC.filter(([k]) => v[k]).map(([k, , , , team]) => [team, v[k + 'Name'] || 'No contact set', teamOf(k).c]));
  return `<div class="steam"><h4>At Softcat</h4>${rows.map(([r, n, col, more]) => `<div class="person"><span class="av" style="width:30px;height:30px;font-size:11px;background:${col}">${E(n).split(' ').map((w) => w[0]).join('').slice(0, 2)}</span><div><b>${E(n)}</b><small>${r}</small></div>${more || ''}</div>`).join('')}${alone ? '' : `<h4>At ${E(c.n)}</h4>`}</div>`;
}
// The customer's own people, under "At <customer>". From SAMSync they come as [name, job, main contact?, from ServiceNow?, backup?]: the main contact
// (ServiceNow's primary contact for the account, or SAMSync's lead), then the backup to try if they can't be reached, then everyone else
function custPeople(c) {
  if (!c.contacts.length) return `<div class="facts"><p class="hint">${fromSamSync(c) ? 'No contacts in Sync yet. Add them on their customer page there, or bring them in from ServiceNow in the admin console.' : 'No contacts yet.'}</p></div>`;
  // Main and backup sit together: a numbered card each, joined by a line. Everyone else waits behind the Others button (18 Dec 2026).
  // With no main contact there's nobody to lead with, so the first three show and the rest wait
  const ini = (n) => E(n).split(' ').map((w) => w[0]).join('').slice(0, 2);
  const job = (p) => `${E(p[1] || '')}${p[3] ? `${p[1] ? ' · ' : ''}<span class="psn" title="Comes from ServiceNow">ServiceNow</span>` : ''}`;
  const key = (p, n, cls, role) => `<div class="kperson ${cls}"><span class="kav">${ini(p[0])}<i>${n}</i></span><div class="kwho"><b>${E(p[0])}</b><small>${job(p)}</small></div><span class="krole"><b>${role}</b></span></div>`;
  const main = c.contacts.find((p) => p[2]), backup = c.contacts.find((p) => p[4]), rest = c.contacts.filter((p) => p !== main && p !== backup);
  const order = main ? `<div class="callorder">${key(main, 1, 'main', 'Main')}${backup ? key(backup, 2, 'backup', 'Backup') : ''}</div>` : '';
  const row = (p) => `<div class="person"><span class="av" style="width:30px;height:30px;font-size:11px">${ini(p[0])}</span><div><b>${E(p[0])}</b><small>${job(p)}</small></div></div>`;
  const shown = order ? [] : rest.slice(0, 3), others = rest.slice(shown.length), open = S.others === c.n;
  return `<div class="facts">${order}${shown.map(row).join('')}${others.length ? `<button type="button" class="pothers" data-others="${E(c.n)}" aria-expanded="${open}" aria-controls="pothers">Others <span>${others.length}</span></button><div id="pothers" ${open ? '' : 'hidden'}>${others.map(row).join('')}</div>` : ''}</div>`;
}
// Opens and closes Others where it is, so the page doesn't jump. S.others remembers whose is open, so ORBIT refreshing itself doesn't close it
document.addEventListener('click', (e) => { const b = e.target.closest('[data-others]'); if (!b) return;
  const open = S.others !== b.dataset.others; S.others = open ? b.dataset.others : null; b.setAttribute('aria-expanded', open); document.getElementById('pothers').hidden = !open; });
document.addEventListener('change', (e) => { const k = e.target.dataset && e.target.dataset.svc; if (!k) return; const row = document.querySelector(`[data-svcrow="${k}"]`); row.classList.toggle('open', e.target.checked); if (e.target.checked) setTimeout(() => document.getElementById('svc-' + k)?.focus(), 200); });

// Managed customers are the ones SAM Intelligence reports on
const isManaged = (c) => !!(CSET[c.n] || {}).intel;

// Account managers changed in a customer's settings. Cleared means "Not set". Customers added in Sources keep theirs with the rest of their details
const NOAM = 'Not set', amList = () => [...new Set(allCust().map((c) => c.am).filter((a) => a && a !== NOAM))].sort();
// If it's a name ORBIT already knows in different capitals, the known one is used, so "hannah price" doesn't become a second person
function saveAm() {
  const el = document.getElementById('acctmgr'), c = el && find(S.set); if (!c) return;
  const v = el.value.trim().replace(/\s+/g, ' '), am = amList().find((p) => p.toLowerCase() === v.toLowerCase()) || v || NOAM;
  if (am === (c.am || NOAM)) return;
  c.am = am; keep('am', c.n, am === NOAM && fromSamSync(c) ? null : am);   // SAMSync is told nobody, never the words "Not set"
}
const amField = (c) => '<div class="fld-help">' + fld('Account manager', `<input id="acctmgr" list="ppl-am" autocomplete="off" value="${E(c.am === NOAM ? '' : c.am)}" placeholder="Who owns this customer at Softcat">`) + helpTip('Account manager', 'The Softcat account manager. Once someone sets it by hand, ServiceNow no longer changes it.') + `</div><datalist id="ppl-am">${amList().map((p) => `<option value="${E(p)}">`).join('')}</datalist>`;
