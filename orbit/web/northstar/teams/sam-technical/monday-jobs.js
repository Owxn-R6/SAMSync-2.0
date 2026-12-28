// SAM Technical: the jobs people agree to at the Monday meeting, who's asking for help, and the Monday meeting page in the menu
/* ============================================================ JOBS AND ASKING FOR HELP (28 Dec 2026)
   MONDAY (pages/team-actions.js) is everything that's been agreed, by its own letters: { t what, c the customer or '', on what it's about, who has it, help, done, by who wrote it down, at, doneBy, doneAt }.
   help: true is somebody asking for help. who is then the person helping, once there is one. Both kinds carry over from week to week until they're ticked off.
   on says what it's about, so the same thing is never given out twice: proj:<id>, fix:<the problem's key>, call:<id> or case:<number>.
   Who may save them, and who wrote or ticked what, is worked out by the service (Monday in OrbitStore.cs), so nobody can say it for somebody else.
   A step ticked here is a job from the meeting. A project's own steps are ticked off in Sync, and show here by themselves. */

const MN_HAS = ['t', 'c', 'on', 'who', 'help', 'done'];
// all: which list is showing everybody, not just the first few. back: the slide to go back to, while somebody has left the meeting to look at a customer
const MNS = { all: '', back: null };
const mnCan = () => !ME.view && (!!ME.admin || ['tech', 'cjt'].includes(ME.home));
// Every job, oldest first. key: its letters. d and dd: the days it was agreed and ticked off, counted from today
const mnAll = () => Object.entries(MONDAY).map(([key, j]) => ({ ...j, key, d: dayOf(j.at) ?? 0, dd: j.done ? dayOf(j.doneAt) ?? 0 : null })).sort((a, b) => String(a.at || '').localeCompare(String(b.at || '')));
const mnOpen = () => mnAll().filter((j) => !j.done), mnAsks = () => mnOpen().filter((j) => j.help), mnJobs = () => mnOpen().filter((j) => !j.help);
const mnMine = () => mnJobs().filter((j) => j.who === ME.name);
// What was agreed before this Monday: still to do, or done since last Monday
const mnTold = () => mnAll().filter((j) => !j.help && j.d < mnMon() && (!j.done || j.dd >= mnWas()));
// Who a job can go to: SAM Technical, and anybody with a project
const mnTeam = () => [...new Set([...((SAMFEED && SAMFEED.people) || []).filter((x) => /technical/i.test(x[1])).map((x) => x[0]), ...mnPeople(), ...(ME.home === 'tech' ? [ME.name] : [])])].filter(Boolean).sort((a, b) => a.localeCompare(b));
const mnOthers = () => ((SAMFEED && SAMFEED.people) || []).map((x) => x[0]).filter((n) => !mnTeam().includes(n)).sort((a, b) => a.localeCompare(b));

/* ---------- one job in a list ---------- */
// short: on a card that already says whose it is
function mnJob(j, i = 0, short = false) {
  const old = !j.done && j.d < mnWas(), when = j.done ? `Done ${jnBack(-j.dd)}${j.doneBy && j.doneBy !== j.who ? ` by ${E(j.doneBy)}` : ''}` : j.d < mnMon() ? `Since ${jnShort(j.d)}` : '', c = mnCust(j.c), who = short ? '' : j.who ? E(j.who) : 'Nobody yet';
  return `<li class="mn-j ${j.done ? 'done' : ''}" style="--i:${i}"><button class="mn-tick" data-mntick="${j.key}" aria-pressed="${!!j.done}" aria-label="${j.done ? 'Put back' : 'Tick off'}: ${PR.anon ? 'a job' : E(j.t)}" ${mnCan() ? '' : 'disabled'}>${TA_TICK}</button>
    <div><b>${mnSay(j.t)}</b><small>${[c, who, when && `<span class="${old ? 'a' : ''}">${when}</span>`].filter(Boolean).join(', ')}</small></div>${mnCan() && !j.done ? `<button class="mn-ed" data-mnedit="${j.key}">Change</button>` : ''}</li>`;
}

/* ---------- saving ---------- */
// Shown straight away. If it couldn't be saved, keep() says why and puts back what's really there
function mnKeep(key, j) {
  const had = MONDAY[key], send = Object.fromEntries(MN_HAS.map((k) => [k, j[k]])); MONDAY[key] = { by: ME.name, at: new Date().toISOString(), ...had, ...send, ...(send.done ? (had && had.done ? {} : { doneBy: ME.name, doneAt: new Date().toISOString() }) : { doneBy: '', doneAt: '' }) };
  keep('monday', key, send);
}
const mnKey = () => 'm' + Date.now().toString(36) + Math.random().toString(36).slice(2, 8).padEnd(6, '0');
// Draws what's on screen again without the animations: the slide during the meeting, or the page
function mnDraw() { if (PR.open) { if (PR.mon) prDraw(0, true); } else quietDraw(); }
// Somebody else has saved something, or Sync has sent something new, while the slides are open. Not under a box somebody is typing in
function mnHeard() { if (!PR.open || !PR.mon || document.getElementById('mnbox')) return; const s = PR.deck[PR.i]; PR.step = Math.min(PR.step, s.steps - 1); prDraw(0, true); }
function mnTick(key) {
  const j = MONDAY[key]; if (!j || !mnCan()) return; const done = !j.done; mnKeep(key, { ...j, done }); saved(done ? (j.help ? 'Sorted' : 'Ticked off') : 'Put back on the list', false);
  document.querySelectorAll(`[data-mntick="${key}"]`).forEach((b) => { b.setAttribute('aria-pressed', done); b.closest('li')?.classList.toggle('done', done); });
  setTimeout(() => { mnDraw(); document.querySelector(`[data-mntick="${key}"]`)?.focus({ preventScroll: true }); }, calm() ? 0 : 520);   // long enough to see the tick land
}

/* ---------- the box: give somebody a job, ask for help, or change one ---------- */
let MNB = null;   // { key when it's an old one, c, on, help, done, fixed: the customer can't be changed here, from: where the keyboard was }
function mnBox(o) {
  if (!mnCan()) return; mnShut(); const j = o.key ? MONDAY[o.key] : null; if (o.key && !j) return;
  MNB = { key: o.key || '', c: j ? j.c : o.c || '', on: j ? j.on : o.on || '', help: j ? !!j.help : !!o.help, done: j ? !!j.done : false, fixed: !!(j ? j.c : o.c), from: document.activeElement };
  const t = j ? j.t : o.t || '', who = j ? j.who : '', help = MNB.help, team = mnTeam(), others = mnOthers(), out = who && !team.includes(who), own = j && (j.by === ME.name || ME.admin), w = document.createElement('div');
  const chip = (n, l) => `<label class="mn-chip"><input type="radio" name="mnw" value="${E(n)}" ${n === who ? 'checked' : ''}><span>${n ? mnFace(n) : ''}${l}</span></label>`, title = j ? (help ? 'Who can help?' : 'Change this job') : help ? 'Ask for help' : 'Give somebody a job';
  w.id = 'mnbox'; w.innerHTML = `<div class="scrim" data-mnshut="1"></div><form class="card" role="dialog" aria-modal="true" aria-label="${title}" novalidate><header><h2 class="display">${title}</h2><button type="button" class="px" data-mnshut="1" aria-label="Close">${ic('x')}</button></header>
    <label for="mnt">${help ? 'What do you need help with?' : 'What needs doing?'}</label><textarea id="mnt" rows="2" maxlength="200" placeholder="${help ? 'For example: their firewall is blocking the connector' : 'For example: chase them for the server list'}">${E(t)}</textarea>
    ${MNB.fixed ? `<p class="mn-for">${PR.anon ? '' : E(MNB.c)}</p>` : `<label for="mnc">Which customer? <small>You can leave this empty</small></label><input id="mnc" list="mncs" autocomplete="off" value="${E(MNB.c)}"><datalist id="mncs">${allCust().map((c) => `<option value="${E(c.n)}"></option>`).join('')}</datalist>`}
    <fieldset><legend>${help ? 'Who can help?' : 'Who has it?'}</legend><div class="mn-chips">${chip('', help ? 'Not sure yet' : 'Nobody yet')}${team.map((n) => chip(n, E(n))).join('')}</div>${others.length || out ? `<select id="mno" aria-label="Somebody in another team"><option value="">Somebody in another team</option>${[...new Set(out ? [who, ...others] : others)].map((n) => `<option ${n === who ? 'selected' : ''}>${E(n)}</option>`).join('')}</select>` : ''}</fieldset>
    <p class="mn-err" role="alert"></p><footer>${own ? '<button type="button" class="btn q mn-off" data-mnoff="1">Take it off</button>' : ''}<button type="button" class="btn q" data-mnshut="1">Cancel</button><button class="btn">${j ? 'Save' : help ? 'Ask for help' : 'Add it'}</button></footer></form>`;
  document.body.appendChild(w); if (out) w.querySelectorAll('[name="mnw"]').forEach((r) => { r.checked = false; }); const box = w.querySelector('#mnt'); if (j && help) (w.querySelector('[name="mnw"]:checked') || box).focus(); else { box.focus(); box.setSelectionRange(t.length, t.length); }
}
function mnShut() { const w = document.getElementById('mnbox'), from = MNB && MNB.from; MNB = null; if (!w) return; w.remove(); if (from && from.isConnected) from.focus({ preventScroll: true }); }
function mnSubmit() {
  const w = document.getElementById('mnbox'); if (!w || !MNB) return; const say = (m, el) => { w.querySelector('.mn-err').textContent = m; el.focus(); }, box = w.querySelector('#mnt'), cust = w.querySelector('#mnc');
  const t = box.value.replace(/[<>\x00-\x1f]/g, ' ').replace(/\s+/g, ' ').trim(); if (!t) return say(MNB.help ? 'Say what you need help with.' : 'Say what needs doing.', box);
  let c = MNB.c, on = MNB.on; if (cust) { const v = cust.value.trim(), f = v && (find(v) || allCust().find((x) => x.n.toLowerCase() === v.toLowerCase())); if (v && !f) return say("That customer isn't in ORBIT. Pick one from the list, or leave it empty.", cust); c = f ? f.n : ''; }
  if (MNB.help && c && !on) { const p = projOf(find(c) || { n: c }); on = p ? mnOn(p) : ''; }   // help with a customer is help with their project, when they have one
  const pick = w.querySelector('[name="mnw"]:checked'), other = w.querySelector('#mno'), who = (pick && pick.value) || (other && other.value) || '', { key, help, done } = MNB, fresh = !key;
  mnKeep(key || mnKey(), { t, c, on, who, help, done }); mnShut(); saved(!fresh ? 'Saved' : help ? 'Asked for help' : who ? `${who === ME.name ? 'You have' : `${who} has`} it` : 'Added', false); mnDraw();
}

/* ---------- leaving the meeting to look at a customer, and coming back ---------- */
function mnGo(n) {
  const at = PR.open && PR.mon ? { k: PR.deck[PR.i].k, step: PR.step } : MNS.back; closePresent(); go(() => { S.cust = n; S.set = null; }); if (at) mnBackPill(at);
}
function mnBackPill(at) {
  mnForget(); MNS.back = at; const b = document.createElement('div'); b.id = 'mnback'; b.innerHTML = `<button data-mnback="1">${ic('play')}Back to the meeting</button><button data-mnbackx="1" aria-label="Finish the meeting">${ic('x')}</button>`; document.body.appendChild(b);
}
function mnForget() { MNS.back = null; document.getElementById('mnback')?.remove(); }
function mnBack() { const at = MNS.back; mnForget(); if (!at) return; openPresent(at.k); if (PR.open) { PR.step = Math.min(at.step, PR.deck[PR.i].steps - 1); prDraw(0, true); } }

/* ============================================================ THE PAGE IN THE MENU */
const mnHelpBtn = (p) => (!mnCan() || !p ? '' : mnAsks().some((j) => j.on && j.on === mnOn(p)) ? '<p class="mn-asked">Help has been asked for. It\'s on the list for the Monday meeting.</p>' : `<button class="btn q sm mn-need" data-mnadd="" data-help="1" data-c="${E(p.c)}" data-on="${E(mnOn(p))}">Ask for help with this</button>`);
function mnPage(T) {
  const next = mnMon() < 0 ? mnMon() + 7 : mnMon(), b = bookSums(), jobs = mnJobs(), mine = S.mnm ? jobs.filter((j) => j.who === ME.name) : jobs, asks = mnAsks(), done = mnAll().filter((j) => j.done && j.dd >= mnWas()), calls = mnCalls().filter((x) => x.l.length).length;
  const order = mine.slice().sort((a, x) => (x.who === ME.name) - (a.who === ME.name) || a.d - x.d), need = mnNeeds().length, tile = ([k, n, w, s, c], i) => `<button class="card mn-tile ${c || ''}" data-present="${k}" style="--i:${i}"><b class="display" data-count="${n}">0</b><span>${w}</span><small>${s}</small></button>`;
  const ask = (j) => `<li class="mn-j"><button class="mn-tick" data-mntick="${j.key}" aria-pressed="false" aria-label="Sorted: ${E(j.t)}" ${mnCan() ? '' : 'disabled'}>${TA_TICK}</button><div><b>${E(j.t)}</b><small>${[mnCust(j.c), `asked by ${E(j.by)}`, j.who ? `${E(j.who)} is helping` : ''].filter(Boolean).join(', ')}</small></div>${mnCan() ? `<button class="mn-ed" data-mnedit="${j.key}">${j.who ? 'Change' : 'Who can help?'}</button>` : ''}</li>`;
  return `<div class="teampage mnp" style="--tc:${T.c}"><div class="mn-hd">${menuHead(T, 'mon', `${next === 0 ? "It's today" : `The next one is ${jnLong(next)}`}. The slides put themselves together from Sync and ORBIT each time they're opened.`)}<button class="btn mn-start reveal" data-present="mon">${ic('play')}Start the meeting</button></div>
    <div class="mn-tiles mn-six reveal" style="--i:1">${[['mn-help', need, need === 1 ? 'needs help' : 'need help', 'stuck, late or asking', need ? 'r' : 'g'], ['mn-proj', PROJ.length, 'open projects', `${plural(mnPeople().length, 'consultant')}`], ['mn-cal', mnWeek().filter((x) => !x.held).length, 'booked this week', 'calls and project dates'], ['mn-cjt', calls, 'calls to get ready for', 'with Customer Journey', calls ? 'a' : ''], ['mn-health', b.red + b.amber, 'below healthy', b.avg == null ? 'no scores yet' : `average ${b.avg}`, b.red ? 'r' : b.amber ? 'a' : 'g'], ['mn-raised', taQueue().length, 'tickets nobody has', `${taIn('raise').length} problems still to raise`, taQueue().length ? 'a' : 'g']].map(tile).join('')}</div>
    <div class="mn-2"><section class="card reveal" style="--i:2"><div class="card-h"><h3>Jobs from the meeting</h3><small>${jobs.length || ''}</small><span class="sp">${ME.home === 'tech' ? `<span class="seg mini"><button data-mnm="" class="${S.mnm ? '' : 'on'}">Everyone</button><button data-mnm="1" class="${S.mnm ? 'on' : ''}">Just mine</button></span>` : ''}${mnCan() ? '<button class="btn q sm" data-mnadd="">Add a job</button>' : ''}</span></div>
      ${order.length ? `<ul class="mn-js">${order.map((j) => mnJob(j)).join('')}</ul>` : `<p class="hint last">${S.mnm ? 'Nothing on the list is yours.' : 'Nothing has been agreed yet. Jobs given out in the meeting show here until they are ticked off.'}</p>`}
      ${done.length ? `<details class="mn-fold"><summary>Done ${mnSinceSay()}<span>${done.length}</span></summary><ul class="mn-js">${done.map((j) => mnJob(j)).join('')}</ul></details>` : ''}</section>
    <section class="card reveal" style="--i:3"><div class="card-h"><h3>Asking for help</h3><small>${asks.length || ''}</small><span class="sp">${mnCan() ? '<button class="btn sm" data-mnadd="" data-help="1">Ask for help</button>' : ''}</span></div>
      ${asks.length ? `<ul class="mn-js">${asks.map(ask).join('')}</ul>` : '<p class="hint last">Nobody has asked for help. Anything put here before Monday is on the first slides.</p>'}</section></div></div>`;
}

/* ---------- what's pressed ---------- */
document.addEventListener('click', (e) => {
  const b = e.target.closest('[data-mnadd], [data-mnedit], [data-mntick], [data-mngo], [data-mnto], [data-mnall], [data-mnshut], [data-mnoff], [data-mnback], [data-mnbackx], [data-mnm]'); if (!b || b.disabled) return; const d = b.dataset;
  if (d.mnshut) mnShut(); else if (d.mnoff) { const key = MNB && MNB.key; mnShut(); if (key) { delete MONDAY[key]; keep('monday', key, null); saved('Taken off the list', false); mnDraw(); } }
  else if (d.mntick) mnTick(d.mntick); else if (d.mnedit) mnBox({ key: d.mnedit }); else if (d.mnadd != null) mnBox({ t: d.mnadd, c: d.c || '', on: d.on || '', help: !!d.help });
  else if (d.mngo) mnGo(d.mngo); else if (d.mnback) mnBack(); else if (d.mnbackx) mnForget();
  else if (d.mnto) { const i = PR.deck.findIndex((s) => s.k === d.mnto); if (i >= 0) { PR.i = i; PR.step = 0; prDraw(1); } }
  else if (d.mnall) { MNS.all = d.mnall; prDraw(0, true); }
  else if (d.mnm != null) { S.mnm = !!d.mnm; quietDraw(); }
});
document.addEventListener('submit', (e) => { if (!e.target.closest('#mnbox')) return; e.preventDefault(); mnSubmit(); });
// Somebody in another team, or somebody in this one: never both
document.addEventListener('change', (e) => { const w = e.target.closest && e.target.closest('#mnbox'); if (!w) return; if (e.target.id === 'mno' && e.target.value) w.querySelectorAll('[name="mnw"]').forEach((r) => { r.checked = false; }); if (e.target.name === 'mnw' && w.querySelector('#mno')) w.querySelector('#mno').value = ''; });
// The box has the keyboard while it's open: Escape shuts only the box, Enter saves, and Tab stays inside it
document.addEventListener('keydown', (e) => {
  const w = document.getElementById('mnbox'); if (!w) return;
  if (e.key === 'Escape') { e.preventDefault(); e.stopImmediatePropagation(); mnShut(); return; }
  if (e.key === 'Enter' && !e.shiftKey && !e.isComposing && e.target.matches && e.target.matches('textarea, input')) { e.preventDefault(); e.stopImmediatePropagation(); mnSubmit(); return; }
  if (e.key === 'Tab') { const l = [...w.querySelectorAll('button, textarea, input, select')].filter((x) => !x.disabled), at = l.indexOf(document.activeElement), to = e.shiftKey ? (at <= 0 ? l.length - 1 : -1) : at === l.length - 1 ? 0 : -1; if (to >= 0 || at < 0) { e.preventDefault(); l[Math.max(0, to)].focus(); } }
  e.stopImmediatePropagation();
}, true);
