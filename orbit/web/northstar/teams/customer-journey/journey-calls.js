// Customer Journey: the boxes that save something. Booking, moving and writing up a call, what a customer said about renewing, and our own services
/* Everything is saved once, in the database ORBIT shares with Sync, so it's there the moment it's saved here, and the other way round (JourneyWork.cs).
   The service checks all of it again, including who may do it (Journey.cs). Boxes are pBox from pages/people.js */

// KEEP IN STEP: who may do what, in Check in Journey.cs. It only decides which buttons show
const jnMay = (what) => jnOn() && !ME.view && (what === 'services' ? ME.admin : !['book', 'renew'].includes(what) || ME.admin || ['cjt', 'intel'].includes(ME.home));
// Saves one thing and shows it straight away. Gives back whether it worked; box: say what's wrong in the open box instead of at the top of the page
let JNSAVING = false;
async function jnSave(op, c, more, box) {
  if (JNSAVING) return false; JNSAVING = true; document.querySelectorAll('#pmodal .btn').forEach((b) => (b.disabled = true));
  const r = await api({ op: `cj.${op}`, ...(c ? { account: c.ss.id } : {}), ...more }).finally(() => { JNSAVING = false; });
  if (!r.ok) { if (r.code !== 'signin') { if (box) perr(r.error); else toast(`Not saved. ${r.error}`); } return false; }
  if (r.samsync) { takeSamSync(r.samsync); linkTH(); quietDraw(); } return true;
}
const jnPick = (id, l, at) => `<select id="${id}">${l.map((o) => { const [v, t] = Array.isArray(o) ? o : [o, o]; return `<option value="${E(v)}" ${v === at ? 'selected' : ''}>${E(t)}</option>`; }).join('')}</select>`;
const jnVal = (id) => { const e = document.getElementById(id); return e ? e.value.trim() : ''; };
// what: which box it is, c: the customer, id and at: the row being changed and when it last changed, so two people can't write over each other
const jnBox = (title, what, c, fields, go_, { id = '', at = '', more = '' } = {}) => pBox(`<form id="jnform" class="jnform" data-what="${what}" data-c="${E(c ? c.n : '')}" data-id="${E(id)}" data-at="${E(at)}" autocomplete="off" novalidate><div class="card-h"><h3 id="pmh">${E(title)}</h3></div><div class="pform">${fields}<div id="perr" class="gerr" role="alert"></div></div>
  <div class="pfoot">${more}<span class="grow"></span><button type="button" class="btn sm q" data-pp="close">Cancel</button><button class="btn sm" type="submit">${go_}</button></div></form>`);

/* ---------- booking and moving ---------- */
const jnLen = (k) => (['QBR', 'Kick-off', 'Session'].includes(k) ? 60 : 30), jnTitle = (c, k) => `${c.n} and Softcat: ${{ QBR: 'quarterly review', Healthcheck: 'platform check', Session: 'getting to know your platform' }[k] || k.toLowerCase()}`;
function jnBookBox(c, id) {
  const m = jnMeets(c).find((x) => x.id === id), idea = !m && jnNext(c), who = jnMain(c), k = m ? m.kind : idea && idea.idea ? idea.kind : 'Call';
  jnBox(m && m.time ? `Move ${c.n}'s ${jnKind(k)}` : `Book a call with ${c.n}`, 'book', c, `<div class="pcols">${fld('What it is', jnPick('jkind', JN_KINDS, k))}${fld('Who will be there', `<input id="jpeople" maxlength="500" value="${E(m && m.people ? m.people : who ? who[0] : '')}">`)}</div>
    <div class="pcols three">${fld('Day', `<input id="jday" type="date" min="${jnIso(0)}" value="${m ? m.day : jnIso(jnWork(idea ? Math.max(1, idea.d) : 7))}">`)}${fld('Time', `<input id="jtime" type="time" step="900" value="${(m && m.time) || '10:00'}">`)}${fld('How long', jnPick('jmins', [['15', '15 minutes'], ['30', '30 minutes'], ['45', '45 minutes'], ['60', 'An hour'], ['90', 'An hour and a half'], ...(m && m.mins && ![15, 30, 45, 60, 90].includes(m.mins) ? [[String(m.mins), `${m.mins} minutes`]] : [])], String((m && m.mins) || jnLen(k))))}</div>
    ${fld('Title', `<input id="jtitle" maxlength="160" value="${E(m && m.title ? m.title : jnTitle(c, k))}">`, 'The customer sees this in the invite.')}${fld('Notes, just for us', `<textarea id="jnote" rows="3" maxlength="2000">${E(m ? m.note : '')}</textarea>`)}`,
  'Save it', { id: m ? m.id : '', at: m ? m.at : '', more: m ? '<button type="button" class="btn sm q" data-jncancel="1">Cancel the call</button>' : '' });
}
// A UK day and time as the moment it is, for the link
const jnUtc = (day, time) => { const t = Date.parse(`${day}T${time}:00Z`), uk = Date.parse(new Date(t).toLocaleString('sv-SE', { timeZone: 'Europe/London' }).replace(' ', 'T') + 'Z'); return t - (uk - t); };
// Opens a new meeting in Teams with the title and time filled in, and the person adds the customer and sends it. CAREFUL: never put the customer's email address in the link.
// TO CHANGE: when Softcat IT let ORBIT make the meeting itself, the invite goes by itself and this link isn't needed
const jnTeamsLink = (title, day, time, mins) => { const t = jnUtc(day, time), iso = (x) => new Date(x).toISOString().slice(0, 19) + '+00:00'; return `https://teams.microsoft.com/l/meeting/new?${new URLSearchParams({ subject: title, startTime: iso(t), endTime: iso(t + mins * 6e4) }).toString().replace(/\+/g, '%20')}`; };
const jnSent = (c, q) => pBox(`<div class="card-h"><span class="pk ok">✓</span><h3 id="pmh" style="margin-left:10px">Saved in ORBIT and Sync</h3></div><div class="pform"><p class="phint">${E(q.kind)} with ${E(c.n)}, ${jnLong(jnD(q.day))} at ${E(q.time)}. Now send the invite: Teams opens with the title and time filled in, and you add ${E(q.people || 'the customer')} and press Send.</p></div>
  <div class="pfoot"><span class="grow"></span><button type="button" class="btn sm q" data-pp="close">Later</button><a class="btn sm" target="_blank" rel="noopener noreferrer" href="${E(jnTeamsLink(q.title, q.day, q.time, q.mins))}">Open in Teams</a></div>`);

/* ---------- writing it up ---------- */
function jnWriteBox(c, id) {
  const m = jnMeets(c).find((x) => x.id === id), who = jnMain(c), kind = m ? (m.kind === 'QBR' ? 'QBR' : ['Session', 'Healthcheck'].includes(m.kind) ? 'Workshop' : 'Call') : 'Call';
  jnBox(`Write up a call with ${c.n}`, 'wrote', c, `<div class="pcols three">${fld('What it was', jnPick('jkind', JN_WROTE, kind))}${fld('Day', `<input id="jday" type="date" max="${jnIso(0)}" value="${m && m.d <= 0 ? m.day : jnIso(0)}">`)}${fld('Who was there', `<input id="jpeople" maxlength="500" value="${E(m && m.people ? m.people : who ? who[0] : '')}">`)}</div>
    ${fld('What you spoke about', '<textarea id="jsum" rows="4" maxlength="4000"></textarea>')}${fld('What was agreed', '<textarea id="jout" rows="2" maxlength="2000"></textarea>')}
    <div class="pcols">${fld("When it's needed by", '<input id="jnext" type="date">', 'ORBIT puts it on Team actions.')}${fld("Who's doing it", `<input id="jnextwho" maxlength="120" value="${E(ME.name)}">`)}</div>`, 'Save it', { id: m ? m.id : '' });
}

/* ---------- what they said about renewing ---------- */
function jnRenewBox(c, id) {
  const e = jnEnds(c).find((x) => x.deal && x.deal.id === id); if (!e) return; const l = jnServices(), guess = e.svc || (l.filter((s) => s.plat && c.plats.includes(s.plat)).length === 1 ? l.find((s) => c.plats.includes(s.plat)) : null);   // only suggested when there's one it could be
  jnBox(`${c.n}'s renewal`, 'renewal', c, `${fld('What they bought', jnPick('jsvc', [['', 'Not sure'], ...l.map((s) => [s.id, s.name])], guess ? guess.id : ''), l.length ? `It ends ${jnYear(e.end)}. ORBIT works out their last day to decide from this.` : 'An ORBIT admin has to add our services first, on Renewals.')}
    <div class="pcols">${fld('When we told them', `<input id="jtold" type="date" max="${jnIso(0)}" value="${e.told ? e.deal.told : jnIso(0)}">`, "Leave it empty if we haven't yet.")}${fld('What they said', jnPick('jans', [['', "They haven't said"], ['Staying', "They're staying"], ['Not sure', "They're not sure"], ['Leaving', "They're leaving"]], e.answer))}</div>`, 'Save it', { id, at: e.deal.at });
}

/* ---------- our services, for an admin. The words are Softcat's own, so they're only ever in the database ---------- */
const JN_SILENT = [['Renews', 'It renews by itself'], ['Stops', 'It stops'], ['Ask', "It depends, so ask them"]];
const jnProm = (p = {}) => `<div class="jn-pr" data-id="${E(p.id || '')}"><input class="w" maxlength="200" placeholder="What we promise" aria-label="What we promise" value="${E(p.what || '')}">${jnPick('', TEAMS.map((T) => [T.k, menuName(T)]), p.team || 'cjt').replace(' id=""', ' class="t" aria-label="Whose job it is"')}${jnPick('', [['0', 'Once'], ['1', 'Every month'], ['2', 'Every 2 months'], ['3', 'Every 3 months'], ['6', 'Every 6 months'], ['12', 'Every year']], String(p.every ?? 3)).replace(' id=""', ' class="e" aria-label="How often"')}${jnPick('', [['', 'Somebody ticks it'], ['Call', 'A call does it'], ['Meeting', 'A meeting does it'], ['QBR', 'A QBR does it'], ['Workshop', 'A workshop does it']], p.counts || '').replace(' id=""', ' class="c" aria-label="What counts as done"')}<button type="button" data-jnpdel="1" aria-label="Take this line out">&times;</button></div>`;
const jnServicesBox = () => pBox(`<div class="card-h"><h3 id="pmh">Our services</h3></div><div class="pform"><p class="phint">What each service promises and how much notice it needs. ORBIT works out everybody's dates from these, and Sync uses the same ones.</p>${jnServices().map((s) => `<button type="button" class="cl-row" data-jnsvc="${E(s.id)}"><span class="cl-why"><b>${E(s.name)}</b><small>${s.amount ? `${s.amount} ${E(s.unit)}' notice` : 'No notice written down'}, ${plural((s.promises || []).length, 'promise')}</small></span><span class="chev">›</span></button>`).join('') || '<p class="phint">None yet.</p>'}</div>
  <div class="pfoot"><span class="grow"></span><button type="button" class="btn sm q" data-pp="close">Close</button><button type="button" class="btn sm" data-jnsvc="">Add a service</button></div>`);
function jnServiceBox(id) {
  const s = jnServices().find((x) => x.id === id) || { silent: 'Ask', unit: 'days', reviews: 3, calls: 0, promises: [{}] };
  jnBox(s.id ? s.name : 'Add a service', 'services', null, `<div class="pcols">${fld('Name', `<input id="jname" maxlength="120" value="${E(s.name || '')}">`)}${fld('Platform', jnPick('jplat', [['', 'Any'], ...Object.keys(PLAT)], s.plat || ''))}</div>
    <div class="pcols three">${fld('If they say nothing', jnPick('jsilent', JN_SILENT, s.silent))}${fld('Notice needed', `<input id="jamount" type="number" min="1" max="400" value="${s.amount || ''}">`)}${fld('Counted in', jnPick('junit', ['days', 'working days', 'months'], s.unit))}</div>
    <div class="pcols">${fld('Reviews', jnPick('jrev', [['0', 'None'], ['3', 'Every 3 months'], ['6', 'Every 6 months'], ['12', 'Every year']], String(s.reviews || 0)), "Sync plans the days for managed customers.")}${fld('Days between calls', `<input id="jcalls" type="number" min="0" max="366" value="${s.calls || ''}" placeholder="The usual">`)}</div>
    <fieldset><legend>What we promise</legend><div id="jproms">${(s.promises || []).map(jnProm).join('')}</div><button type="button" class="btn sm q" data-jnpadd="1">Add a line</button></fieldset>`, 'Save it', { id: s.id || '', more: s.id ? '<button type="button" class="btn sm q" data-jnsvcoff="1">Stop using it</button>' : '' });
}

/* ---------- the two emails that go before a call ---------- */
function jnMailBox(c, which) {
  const e = jnNext(c), m = which === 'heads' ? jnHeadsThem(c) : e && jnBeforeThem(c, e); if (!m) return;
  pBox(`<div class="card-h"><h3 id="pmh">${which === 'heads' ? 'Tell them first' : 'Before your call'}</h3></div><div class="pform">${fld('Subject', `<input id="jmsub" value="${E(m.s)}">`)}${fld('Email', `<textarea id="jmbody" rows="13">${E(m.b)}</textarea>`, 'Change anything you like. ORBIT never sends it: copy it into your own email.')}</div>
    <div class="pfoot"><span class="grow"></span><button type="button" class="btn sm q" data-pp="close">Close</button><button type="button" class="btn sm" data-jncopy="1">Copy it</button></div>`);
}

/* ---------- the buttons ---------- */
// what: open, book, write, renew, follow, kept, before, heads, report, services
function jnDo(what, n, id) {
  const c = n && find(n); if (what === 'services') { jnServicesBox(); return; } if (!c) return;
  if (what === 'open') go(() => { S.cust = c.n; });
  else if (what === 'book') jnBookBox(c, id); else if (what === 'write') jnWriteBox(c, id); else if (what === 'renew') jnRenewBox(c, id);
  else if (what === 'before' || what === 'heads') jnMailBox(c, what); else if (what === 'report') jnReport(c, id);
  else if (what === 'follow') jnSave('follow', c, { id, done: true }).then((ok) => ok && toast('Done, and saved to Sync'));
  else if (what === 'kept') jnSave('kept', c, { promise: id, day: jnIso(0), done: true }).then((ok) => ok && toast('Done, and saved to Sync'));
}
async function jnSubmit(f) {
  const what = f.dataset.what, c = find(f.dataset.c), id = f.dataset.id, at = f.dataset.at; perr('');
  if (what === 'book') { const q = { id, at, kind: jnVal('jkind'), title: jnVal('jtitle'), day: jnVal('jday'), time: jnVal('jtime'), mins: +jnVal('jmins'), people: jnVal('jpeople'), note: jnVal('jnote') }; if (await jnSave('book', c, q, true)) jnSent(c, q); return; }
  if (what === 'wrote') { if (await jnSave('wrote', c, { id, kind: jnVal('jkind'), day: jnVal('jday'), people: jnVal('jpeople'), summary: jnVal('jsum'), outcome: jnVal('jout'), next: jnVal('jnext'), nextWho: jnVal('jnext') ? jnVal('jnextwho') : '' }, true)) { pClose(); toast('Written up, and saved to Sync'); } return; }
  if (what === 'renewal') { if (await jnSave('renewal', c, { id, at, service: jnVal('jsvc'), told: jnVal('jtold'), answer: jnVal('jans') }, true)) { pClose(); toast('Saved to Sync'); } return; }
  const promises = [...document.querySelectorAll('#jproms .jn-pr')].map((r) => ({ id: r.dataset.id, what: r.querySelector('.w').value.trim(), team: r.querySelector('.t').value, every: +r.querySelector('.e').value, counts: r.querySelector('.c').value })).filter((p) => p.what || p.id);
  if (await jnSave('services', null, { id, name: jnVal('jname'), plat: jnVal('jplat'), silent: jnVal('jsilent'), amount: jnVal('jamount') ? +jnVal('jamount') : '', unit: jnVal('junit'), reviews: +jnVal('jrev'), calls: +jnVal('jcalls') || 0, promises }, true)) jnServicesBox();
}
document.addEventListener('submit', (e) => { if (e.target.id === 'jnform') { e.preventDefault(); jnSubmit(e.target); } });
// A new kind of meeting gets its usual title and length, unless somebody has already typed their own
document.addEventListener('change', (e) => { const f = e.target.closest('#jnform[data-what="book"]'); if (!f || e.target.id !== 'jkind') return; const c = find(f.dataset.c), t = document.getElementById('jtitle'); if (JN_KINDS.some((k) => jnTitle(c, k) === t.value) || !t.value) t.value = jnTitle(c, e.target.value); document.getElementById('jmins').value = String(jnLen(e.target.value)); });
// Before the page's own clicks (capture), because these buttons sit inside rows that open the customer
document.addEventListener('click', (e) => {
  const b = e.target.closest('[data-jn]'); if (b) { e.stopPropagation(); e.preventDefault(); jnDo(b.dataset.jn, b.dataset.c, b.dataset.id); return; }
  const f = document.getElementById('jnform'), s = e.target.closest('[data-jnsvc]'), copy = e.target.closest('[data-jncopy]');
  if (s) jnServiceBox(s.dataset.jnsvc);
  else if (e.target.closest('[data-jnpadd]')) { const l = document.getElementById('jproms'); l.insertAdjacentHTML('beforeend', jnProm()); l.lastElementChild.querySelector('.w').focus(); }
  else if (e.target.closest('[data-jnpdel]')) e.target.closest('.jn-pr').remove();
  else if (f && e.target.closest('[data-jncancel]')) jnSave('cancel', find(f.dataset.c), { id: f.dataset.id, at: f.dataset.at }, true).then((ok) => { if (ok) { pClose(); toast('Cancelled in ORBIT and Sync. Cancel the invite in Teams too'); } });
  else if (f && e.target.closest('[data-jnsvcoff]')) jnSave('services', null, { id: f.dataset.id, off: true }, true).then((ok) => ok && jnServicesBox());
  else if (copy) navigator.clipboard.writeText(`${jnVal('jmsub')}\n\n${jnVal('jmbody')}`).then(() => { copy.textContent = 'Copied'; }, () => { copy.textContent = "Couldn't copy"; });
}, true);
