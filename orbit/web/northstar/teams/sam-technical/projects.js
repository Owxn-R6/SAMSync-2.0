// SAM Technical: consultancy implementations, from start to sign-off
/* Consultants run their projects in Sync, and ORBIT shows what's there: the steps, who has them, what's holding them up and when they finish. Nothing here can be ticked or changed.
   When a project is signed off in Sync, the customer moves across to Customer health by themselves. Customer Journey's pages read the same projects, so both teams always see the same thing */
// Every open project, filled by joinSamSync (shared/samsync.js): c customer, scope its name, work the type (Implementation, Upgrade...), who the consultant, status, booked and due (yyyy-MM-dd),
// wait what we need from the customer, cjt who in Customer Journey manages it, steps [{ name, done, now, who, day }], note { text, at, who } the last one written, or no steps when ORBIT can't read them. All of it is typed by people: always E()
const PROJ = [];
// These aren't setting a customer up, so they never hide somebody's health page. KEEP IN STEP: ConsultancyWorkTypes in backend/SamSync.Api/Models/AccountFieldOptions.cs
const NOT_SETUP = /^(healthcheck|scoping|upgrade)$/i;
// A customer's open project. With two or more, the one setting them up comes first
const projOf = (c) => PROJ.find((p) => p.c === c.n);
// Run now, so the consultants are right before anything is drawn. hydrate() runs it again when saved choices arrive
applyAlign();
// No data coming in yet because SAM Technical is still setting them up: an open project, or a customer just added in Sources.
// Sync's customers are made with newCust too (added: true), so for them only an open project counts, or every one without a reading would be "In setup"
const inSetup = (c) => { const p = !c.th && projOf(c); return !!p && !NOT_SETUP.test(p.work || '') || (!c.th && !!c.added && !c.ss); };
// Days in a project, as people say them. A date is yyyy-MM-dd
const projDay = (d) => (d ? new Date(d + 'T00:00:00Z').toLocaleDateString('en-GB', { day: 'numeric', month: 'short', timeZone: 'UTC' }) : '');
const stepsDone = (p) => p.steps.filter((s) => s.done).length;
// The step they're on: the one being worked on, or the first that isn't done
const stepNow = (p) => p.steps && (p.steps.find((s) => s.now && !s.done) || p.steps.find((s) => !s.done));
const signingOff = (p) => /sign/i.test(p.status || '');
const nextTask = (p) => (p.wait ? `Waiting for ${p.wait}` : signingOff(p) ? 'Waiting for them to sign it off' : stepNow(p) ? stepNow(p).name : p.status || 'Open');
const stage = (p) => (p.steps && p.steps.length ? `${stepsDone(p)} of ${p.steps.length} done` : p.status || 'Open');
const toGo = (p) => (p.steps && p.steps.length ? p.steps.length - stepsDone(p) : 999);   // steps left, for closest-to-finishing-first
// Implementations signed off in the last 90 days, newest first: { c, scope, who, day }
const justDone = () => allCust().flatMap((c) => ((c.ss && c.ss.projects) || []).filter((p) => !p.open && p.finished && !NOT_SETUP.test(p.work || '') && Date.now() - Date.parse(p.finished) < 91 * 864e5).map((p) => ({ c: c.n, scope: p.name || p.work, who: p.who || '', cjt: p.cjt || '', day: p.finished }))).sort((a, b) => b.day.localeCompare(a.day));
const projBar = (p) => (p.steps && p.steps.length ? `<span class="sbar"><i class="fill p" style="width:${Math.max(3, Math.round((100 * stepsDone(p)) / p.steps.length))}%"></i></span>` : '');
// Their consultant or CJT has left or moved team, as Sync flags it: whoGone and cjtGone are '', 'Left' or 'Moved team'. Said in words, beside the name
const goneWords = (why) => (why === 'Left' ? 'has left' : 'has moved team');
const needsNew = (role, why) => (why ? ` <i class="none">Needs a new ${role}: ${goneWords(why)}</i>` : '');
const projCjt = (p) => (p.cjt ? `CJT: ${E(p.cjt)}${needsNew('CJT', p.cjtGone)}` : '<i class="none">Needs a CJT</i>');
// Time they may run out of, or have. p.time is what Sync works out: { budget, used, forecast, state }
const timeWarn = (p) => (!p.time ? '' : p.time.state === 'AtRisk' ? `May run out of time: likely ${p.time.forecast} h against ${p.time.budget} h planned.` : p.time.state === 'Over' ? `Over its time: ${p.time.used} h used against ${p.time.budget} h planned.` : '');
// The steps as a list, on the customer's page
const projSteps = (p) => (p.steps && p.steps.length ? `<ol class="stasks">${p.steps.map((s) => { const on = s === stepNow(p); return `<li class="${s.done ? 'done' : on ? (p.wait ? 'now hold' : 'now') : ''}"><span class="pk">${s.done ? '✓' : ''}</span><b>${E(s.name)}</b><small>${s.done ? 'Done' : on ? (p.wait ? 'On hold' : 'Next') : ''}${!s.done && s.who && s.who !== p.who ? ` ${E(s.who)}` : ''}${!s.done && s.day ? ` ${projDay(s.day)}` : ''}</small></li>`; }).join('')}</ol>` : '<p class="hint last">No steps have been added to it in Sync yet.</p>');

/* ---------- the page ---------- */
function implList() {
  const mine = (p) => !S.pm || p.who === ME.name, open = PROJ.filter(mine).sort((a, b) => toGo(a) - toGo(b)), shut = justDone().filter(mine);
  const row = (p, end) => `<button class="irow" data-c="${E(p.c)}" data-open="1"><span class="iname">${custBadge(find(p.c))}<span><b>${E(p.c)}</b><small>${E(p.scope)}</small>${p.id && mnAsks().some((j) => j.on === mnOn(p)) ? '<small class="mn-hlp">Asked for help</small>' : ''}</span></span><span class="iwho">${p.who ? E(p.who) : '<i class="none">Nobody yet</i>'}${needsNew('consultant', p.whoGone)}<small>${projCjt(p)}</small></span>${end}<span class="chev">›</span></button>`;
  const head = '<div class="irow ihd"><span>Customer</span><span>SAM Technical consultant aligned and CJT</span><span>Progress</span><span>Finishes</span><span></span></div>';
  return `<section class="wsec"><h3>In progress<em>${open.length}</em><small>closest to finishing first</small></h3><div class="card wcard">${open.length ? head + open.map((p) => row(p, `<span class="iprog">${projBar(p)}<small class="${p.wait || signingOff(p) ? 'hold' : ''}">${p.steps && p.steps.length ? `${stage(p)}, ${signingOff(p) || p.wait ? 'w' + E(nextTask(p)).slice(1) : 'next: ' + E(nextTask(p))}` : E(nextTask(p))}</small>${timeWarn(p) ? `<br><small class="hold">${timeWarn(p)}</small>` : ''}</span><span class="iwho ${p.due && Date.parse(p.due) < Date.now() - 864e5 ? 'late' : ''}">${projDay(p.due) || 'No date yet'}</span>`)).join('') : '<p class="tnone">No open projects.</p>'}</div></section>
    ${shut.length ? `<section class="wsec"><h3>Signed off<em>${shut.length}</em><small>in the last 90 days, and looked after like everybody else now</small></h3><div class="card wcard">${shut.map((p) => row(p, `<span class="iprog idone"><span class="pk">✓</span><small>Signed off</small></span><span class="iwho">${projDay(p.day)}</span>`)).join('')}</div></section>` : ''}`;
}
function implPage(T) {
  return `<div class="teampage" style="--tc:${T.c}">${menuHead(T, 'impl', "What your consultants are working on. It's the same as Sync")}
    <div class="tthead mn-imp"><div class="seg mini reveal" style="--i:1"><button data-pm="" class="${S.pm ? '' : 'on'}">Everyone</button><button data-pm="1" class="${S.pm ? 'on' : ''}">Just mine</button></div>${mnCan() ? '<button class="btn q sm" data-mnadd="" data-help="1">Ask for help</button>' : ''}</div>
    <div id="ilist" class="reveal" style="--i:2">${implList()}</div></div>`;
}
// A line at the top of their page for the first week after sign-off
const signedNote = (c) => { const p = justDone().find((x) => x.c === c.n && Date.now() - Date.parse(x.day) < 8 * 864e5); return p ? `<div class="note ok reveal"><span class="pk ok">✓</span><span>${E(p.scope)} was signed off on ${projDay(p.day)}, so they're up and running.</span></div>` : ''; };
document.addEventListener('click', (e) => {
  const pm = e.target.closest('[data-pm]'); if (!pm) return;
  S.pm = !!pm.dataset.pm; document.querySelectorAll('[data-pm]').forEach((b) => b.classList.toggle('on', b === pm)); document.getElementById('ilist').innerHTML = implList();
});
