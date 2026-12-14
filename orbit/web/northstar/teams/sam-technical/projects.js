// SAM Technical: consultancy projects, from start to sign-off
/* Consultancy projects live in SAMSync: consultants run their tasks there, and ORBIT only shows what SAMSync sends. Nothing here can be ticked or changed.
   Sample projects until SAMSync is connected. Tasks depend on the scope of work, and the customer signs off at the end.
   done = tasks finished · wait = on hold, waiting on somebody else · ask = the customer asked for an update · log = messages each way, newest first */
// SAMPLE: c customer, p platform, scope what was sold, who the consultant. The last task is always the customer's sign-off
const PROJ = [
  { c: 'Graphic Design Institute', p: 'Snow Atlas', scope: 'Full Snow Atlas install', who: 'Rob', done: 5, tasks: ['Tenant ready', 'Extender installed', 'Agents rolled out', 'Connectors set up', 'Data checked', 'Customer sign-off'],
    log: [['SAMSync', 'Data checked, ready for the customer to sign off', 'Today 09:20'], ['ORBIT', 'Told SAMSync that devices are checking in', 'Yesterday 16:05'], ['SAMSync', 'Connectors set up', 'Yesterday 11:40']] },
  { c: 'Trey Research', p: 'Snow Atlas', scope: 'Full Snow Atlas install', who: 'Rob', done: 2, ask: 'today', tasks: ['Tenant ready', 'Extender installed', 'Agents rolled out', 'Connectors set up', 'Data checked', 'Customer sign-off'],
    log: [['SAMSync', 'Extender installed', 'Today 10:12'], ['ORBIT', 'Told SAMSync that the Extender has reported in', 'Today 10:05'], ['SAMSync', 'Project started', 'Monday 09:00']] },
  { c: 'Coho Winery', p: 'IT Visibility', scope: 'IT Visibility setup', who: 'Alex Reed', done: 1, tasks: ['Access set up', 'Data collection installed', 'Inventory checked', 'Customer sign-off'],
    log: [['SAMSync', 'Access set up', 'Yesterday 14:30'], ['SAMSync', 'Project started', 'Thursday 10:00']] },
  { c: 'Fourth Coffee', p: 'Xensam', scope: 'Xensam setup', who: 'Alex Reed', done: 1, wait: 'Waiting for the customer to approve the rollout', ask: 'yesterday', tasks: ['Access set up', 'Agents rolled out', 'Data checked', 'Customer sign-off'],
    log: [['SAMSync', 'On hold: waiting for the customer to approve the rollout', 'Yesterday 15:10'], ['SAMSync', 'Access set up', 'Wednesday 13:25']] },
];
/* Dates, days and what we need from the customer. Sample until SAMSync sends them. start and due count days from today (weekends move to the Monday),
   used and sold are consultancy days, owes = [what we need, when we asked] */
const PLANS = {
  'Graphic Design Institute': { start: -25, due: 5, used: 8.5, sold: 10, owes: [['Sign off the project', 'asked today']] },
  'Trey Research': { start: -5, due: 24, used: 3, sold: 10, owes: [['List of servers for the agents', 'asked yesterday']] },
  'Coho Winery': { start: -2, due: 19, used: 1, sold: 5, owes: [] },
  'Fourth Coffee': { start: -11, due: 10, used: 2, sold: 4, owes: [['Approve the rollout', 'asked yesterday']] },
};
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
// No data coming in yet because SAM Technical is still setting them up: a project in SAMSync, or a customer just added in Sources
const inSetup = (c) => !c.th && (!!projOf(c) || !!c.added);
const nextTask = (p) => p.wait || `Next: ${p.tasks[p.done].toLowerCase()}`;
const stage = (p) => `${p.done} of ${p.tasks.length} done`;
/* ============================================================ CONSULTANCY PROJECTS: the consultants' own tab on SAM Technical.
   SAMSync holds the project; this shows where each one is. When every task is ticked and the customer has signed off, the project closes
   and the customer moves across to Customer health, with a score like everyone else. */
// Finished projects, newest first: customer, scope, consultant, the day the customer signed off. Sample until SAMSync is connected
const CLOSED = [{ c: 'Proseware', scope: 'Full Snow Atlas install', who: 'Alex Reed', on: '4 Dec' }, { c: 'Adventure Works', scope: 'Connector setup', who: 'Rob', on: '28 Nov' }];
// The two tabs: Customer health, and Consultancy projects
const techTabs = () => `<div class="seg ttabs reveal" style="--i:1"><button data-tt="" class="${S.tt ? '' : 'on'}">Customer health</button><button data-tt="impl" class="${S.tt ? 'on' : ''}">Consultancy projects<small>${PROJ.length}</small></button></div>`;
function implList() {
  const mine = (p) => !S.pm || p.who === ME.name, open = PROJ.filter(mine).sort((a, b) => (a.tasks.length - a.done) - (b.tasks.length - b.done)), shut = CLOSED.filter(mine);
  const row = (p) => `<button class="irow" data-c="${E(p.c)}" data-open="1"><span class="iname">${custBadge(find(p.c))}<span><b>${E(p.c)}</b><small>${E(p.scope)}</small></span></span><span class="iwho">${E(p.who)}${p.tasks ? `<small>finish ${dayMon(workDay(p.due))}</small>` : ''}</span>
    ${p.tasks ? `<span class="iprog"><span class="sbar"><i style="width:${Math.round((100 * p.done) / p.tasks.length)}%"></i></span><small class="${p.wait ? 'hold' : ''}">${stage(p)} · ${E(nextTask(p).replace(/^\w/, (w) => w.toLowerCase()))}</small></span>` : `<span class="iprog idone"><span class="pk">✓</span><small>Signed off ${E(p.on)}${find(p.c).th ? ' · now in Customer health' : ''}</small></span>`}<span class="chev">›</span></button>`;
  return `<section class="wsec"><h3>Being set up<em>${open.length}</em><small>closest to finishing first</small></h3><div class="card wcard">${open.map(row).join('') || '<p class="tnone">No open projects.</p>'}</div></section>
    ${shut.length ? `<section class="wsec"><h3>Signed off<em>${shut.length}</em><small>closed, and being checked like every other customer</small></h3><div class="card wcard">${shut.map(row).join('')}</div></section>` : ''}`;
}
function implPage(T) {
  return `<div class="teampage" style="--tc:${T.c}"><div class="ph reveal"><div><div class="eyebrow tc">Team${T.k === ME.home ? ' · yours' : ''}</div><h1 class="display">${T.n}</h1><p>Projects your consultants are working on in SAMSync · sample until it's connected</p></div></div>
    <div class="tthead">${techTabs()}<div class="seg mini reveal" style="--i:1"><button data-pm="" class="${S.pm ? '' : 'on'}">Everyone</button><button data-pm="1" class="${S.pm ? 'on' : ''}">Just mine</button></div></div>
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
  const tt = e.target.closest('[data-tt]'), pm = e.target.closest('[data-pm]'), so = e.target.closest('[data-signoff]');
  if (tt) go(() => { S.tt = tt.dataset.tt || null; });
  if (pm) { S.pm = !!pm.dataset.pm; document.querySelectorAll('[data-pm]').forEach((b) => b.classList.toggle('on', b === pm)); document.getElementById('ilist').innerHTML = implList(); }
  if (so) signOff(so.dataset.signoff);
});
