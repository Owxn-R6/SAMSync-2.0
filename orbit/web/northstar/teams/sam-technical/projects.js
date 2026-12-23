// SAM Technical: consultancy projects, from start to sign-off
/* Consultancy projects live in SAMSync: consultants run their tasks there, and ORBIT only shows what SAMSync sends. Nothing here can be ticked or changed.
   Sample projects until SAMSync is connected. Tasks depend on the scope of work, and the customer signs off at the end.
   done = tasks finished · wait = on hold, waiting on somebody else · ask = the customer asked for an update · log = messages each way, newest first */
// SAMPLE: c customer, p platform, scope what was sold, who the consultant. The last task is always the customer's sign-off
// joinSamSync (samsync.js) adds each SAMSync customer's open project, marked ss: true, with no tasks, because ORBIT can't read samsync.consultancy_tasks
const PROJ = [];   // no sample ones open right now: the one sample customer, Contoso, has signed off (below)
/* Dates, days and what we need from the customer. Sample until SAMSync sends them. start and due count days from today (weekends move to the Monday),
   used and sold are consultancy days, owes = [what we need, when we asked] */
const PLANS = {};
PROJ.forEach((p) => Object.assign(p, PLANS[p.c]));
// A date that many days from today, moved to the Monday if it lands on a weekend
const workDay = (n) => { const d = new Date(); d.setHours(0, 0, 0, 0); d.setDate(d.getDate() + n); while (d.getDay() % 6 === 0) d.setDate(d.getDate() + 1); return d; };
const dayMon = (d) => d.toLocaleDateString('en-GB', { day: 'numeric', month: 'short' });
const daysTo = (d) => Math.round((d - new Date().setHours(0, 0, 0, 0)) / 864e5);
// The facts under a project: when it started, when it's due, and days used against days sold. Late or over is marked
function projFacts(p) {
  const due = workDay(p.due), left = daysTo(due), over = p.used - p.sold, in_ = left > 1 ? `in ${left} days` : left === 1 ? 'tomorrow' : left === 0 ? 'today' : `${-left} days late`;
  return `<div class="dujf pfacts"><div><small>Started</small><b>${dayMon(workDay(p.start))}</b></div><div><small>Target finish</small><b>${dayMon(due)}</b><small class="${left < 0 ? 'late' : ''}">${in_}</small></div><div><small>Consultancy days</small><b>${p.used} of ${p.sold} used</b><small class="${over > 0 ? 'late' : ''}">${over > 0 ? `${over} over` : `${-over} left`}</small></div></div>`;
}
const owesCard = (p) => `<section class="card reveal" style="--i:2"><div class="card-h"><h3>Waiting on the customer</h3><small>what we still need from them</small></div>${p.owes.length ? `<ul class="owes">${p.owes.map(([w, s]) => `<li><span class="dot a"></span><b>${E(w)}</b><small>${E(s)}</small></li>`).join('')}</ul>` : '<p class="hint last">Nothing right now. The next step is with us.</p>'}</section>`;
// A customer's open project. ORBIT expects one at a time; if SAMSync can have two, this needs to give back a list
const projOf = (c) => PROJ.find((p) => p.c === c.n);
// Run now, so the sample consultants are right before anything is drawn. hydrate() runs it again when saved choices arrive
applyAlign();
// No data coming in yet because SAM Technical is still setting them up: an open project, or a customer just added in Sources.
// SAMSync customers are made with newCust too (added: true), so for them only an open project counts, or every one without a reading would be "In setup"
const inSetup = (c) => !c.th && (!!projOf(c) || (!!c.added && !c.ss));
// A SAMSync project has no tasks here, only its status there
const nextTask = (p) => p.wait || (p.tasks ? `Next: ${p.tasks[p.done].toLowerCase()}` : `${p.status || 'Open'} in SAMSync`);
const stage = (p) => (p.tasks ? `${p.done} of ${p.tasks.length} done` : p.status || 'Open');
const toGo = (p) => (p.tasks ? p.tasks.length - p.done : 0);   // tasks left, for closest-to-finishing-first
/* ============================================================ CONSULTANCY PROJECTS: the consultants' own page, under SAM Technical in the menu.
   SAMSync holds the project; this shows where each one is. When every task is ticked and the customer has signed off, the project closes
   and the customer moves across to Customer health, with a score like everyone else. */
// Finished projects, newest first: customer, scope, consultant, the day the customer signed off. Sample until SAMSync is connected
const CLOSED = BESIDE_SAMSYNC ? [] : [{ c: 'Contoso Ltd', scope: 'Full Snow Atlas install', who: 'Alex Reed', on: '4 Dec' }];
function implList() {
  const mine = (p) => !S.pm || p.who === ME.name, open = PROJ.filter(mine).sort((a, b) => toGo(a) - toGo(b)), shut = CLOSED.filter(mine);
  const row = (p) => `<button class="irow" data-c="${E(p.c)}" data-open="1"><span class="iname">${custBadge(find(p.c))}<span><b>${E(p.c)}</b><small>${E(p.scope)}</small></span></span><span class="iwho">${E(p.who)}${p.tasks ? `<small>finish ${dayMon(workDay(p.due))}</small>` : ''}</span>
    ${p.tasks ? `<span class="iprog"><span class="sbar"><i class="fill p" style="width:${Math.round((100 * p.done) / p.tasks.length)}%"></i></span><small class="${p.wait ? 'hold' : ''}">${stage(p)} · ${E(nextTask(p).replace(/^\w/, (w) => w.toLowerCase()))}</small></span>` : !p.on ? `<span class="iprog"><small>${E(nextTask(p))}</small></span>` : `<span class="iprog idone"><span class="pk">✓</span><small>Signed off ${E(p.on)}${find(p.c).th ? ' · now in Customer health' : ''}</small></span>`}<span class="chev">›</span></button>`;
  return `<section class="wsec"><h3>Being set up<em>${open.length}</em><small>closest to finishing first</small></h3><div class="card wcard">${open.map(row).join('') || '<p class="tnone">No open projects.</p>'}</div></section>
    ${shut.length ? `<section class="wsec"><h3>Signed off<em>${shut.length}</em><small>closed, and being checked like every other customer</small></h3><div class="card wcard">${shut.map(row).join('')}</div></section>` : ''}`;
}
function implPage(T) {
  return `<div class="teampage" style="--tc:${T.c}">${menuHead(T, 'impl', BESIDE_SAMSYNC ? 'What your consultants are working on in SAMSync' : "What your consultants are working on in SAMSync · sample until it's connected")}
    <div class="tthead"><div class="seg mini reveal" style="--i:1"><button data-pm="" class="${S.pm ? '' : 'on'}">Everyone</button><button data-pm="1" class="${S.pm ? 'on' : ''}">Just mine</button></div></div>
    <div id="ilist" class="reveal" style="--i:2">${implList()}</div></div>`;
}
/* The customer has signed off: close the project and start the health checks. SAMSync will trigger this; until then there's a demo link on the last task.
   The demo borrows Adventure Works' health data under the customer's own name. Nothing is saved, so reopening ORBIT puts it back. */
function signOff(name) {
  const i = PROJ.findIndex((p) => p.c === name), p = PROJ[i], c = find(name); if (!p) return;
  // Order matters: the project has to go before linkTH runs, because linkTH keeps back the health of anyone who still has one
  PROJ.splice(i, 1); CLOSED.unshift({ c: name, scope: p.scope, who: p.who, on: 'today' }); delete ALIGN[name];
  const like = TH && !c.held && p.p === 'Snow Atlas' && TH.base.find((x) => x.name === 'Adventure Works');
  if (like) {
    const x = JSON.parse(JSON.stringify(like).replace(/AW-/g, initials(name) + '-'));
    Object.assign(x, { id: 'demo-' + name, name, cases: [], serviceNowId: null, serviceNowSysId: null, serviceNowName: null, trend: 0 });
    TH.base.push(x);
  }
  linkTH();
  go(() => { S.cust = name; }); toast(`${name} has signed off. Setup is closed.`);
}
const signedNote = (c) => { const p = CLOSED.find((x) => x.c === c.n && x.on === 'today'); return p ? `<div class="note ok reveal"><span class="pk ok">✓</span><span>${E(p.scope)} signed off today. Setup is closed and health checks have started.</span></div>` : ''; };
document.addEventListener('click', (e) => {
  const pm = e.target.closest('[data-pm]'), so = e.target.closest('[data-signoff]');
  if (pm) { S.pm = !!pm.dataset.pm; document.querySelectorAll('[data-pm]').forEach((b) => b.classList.toggle('on', b === pm)); document.getElementById('ilist').innerHTML = implList(); }
  if (so) signOff(so.dataset.signoff);
});
