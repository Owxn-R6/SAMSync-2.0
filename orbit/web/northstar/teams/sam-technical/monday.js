// SAM Technical: the Monday meeting. Slides that put themselves together from what Sync and ORBIT know at that moment
/* ============================================================ THE MONDAY MEETING (28 Dec 2026)
   Consultancy comes first: who needs help, what stage every project is at, one consultant at a time, what's in the calendar, and what Customer Journey needs from us.
   Then technical health, what's been raised, and who's doing what. It took the place of the team's old Present slides, and everything they had is in here except Engagement, which its own page presents.
   Nothing on these slides is typed in for the meeting. Projects, steps and calls are Sync's (PROJ in projects.js, jnMeets in journey.js), scores and problems are technical-health.js's, and tickets are technical-actions.js's.
   The one thing that's kept is the jobs people agree to and who's asking for help (MONDAY, in monday-jobs.js). Those carry over until somebody ticks them off, so each meeting starts with what was said at the last one.
   It's shown in Present's frame (openPresent in present.js). Only its buttons and the keys change the slide, because so much on it can be clicked.
   It's for us only: it shows health scores. A customer never sees it.
   TO ADD A SLIDE: write a function that gives back its html, and add a line to mnDeck. Everything starts with mn */

/* ---------- which week. Days are counted from today, the way journey.js does it ---------- */
// The Monday the meeting is on: this week's, or at the weekend the one that's coming, so it can be looked at before the day
const mnMon = () => { const w = new Date(jnNow()).getUTCDay(); return w === 0 ? 1 : w === 6 ? 2 : 1 - w; };
const mnWas = () => mnMon() - 7;                                              // last Monday, when the last meeting was
const mnSinceSay = () => `since ${jnLong(mnWas())}`;
// How far a score has moved since last Monday. Null when there's nothing from back then to compare with.
// past.week is the score just before the Monday of the week it was read in, so once this week's reading is in, it's past.last that goes back far enough (Trend in OrbitStore.cs)
function mnMove(x) {
  if (x.score == null || !x.past) return null; const d = dayOf(x.checkedAt), was = d != null && d < mnWas() ? null : d == null || d >= mnMon() ? x.past.last : x.past.week; return was == null ? null : x.score - was;
}

/* ---------- what's typed by people, and names, when Hide names is on ---------- */
// A step or a note can name the customer, so when names are hidden these are too
const mnSay = (t) => (PR.anon ? 'Hidden with the names' : E(t));
const mnBadge = (n) => { const c = find(n); return PR.anon || !c ? '' : custBadge(c); };
// A customer's name. Pressing it leaves the meeting for their page, with a way back (mnGo in monday-jobs.js)
const mnCust = (n) => (n ? (find(n) ? `<button class="mn-c" data-mngo="${E(n)}">${prWho(n)}</button>` : `<span class="mn-c">${prWho(n)}</span>`) : '');
const mnFace = (n) => `<i class="mn-av ${n ? '' : 'no'}" aria-hidden="true">${n ? E(initials(n)) : '?'}</i>`;
// before: words above the name, like Talk to. small: words under it
const mnWho = (n, small = '', before = '') => `<span class="mn-p">${mnFace(n)}<span>${before ? `<small>${before}</small>` : ''}<b>${n ? E(n) : 'Nobody yet'}</b>${small ? `<small>${small}</small>` : ''}</span></span>`, mnTalk = (n, none = '') => (n ? mnWho(n, '', 'Talk to') : mnWho('', none));
const mnNone = (t, s = '') => `<p class="mn-none"><i>${TA_TICK}</i><span><b>${t}</b>${s ? `<small>${s}</small>` : ''}</span></p>`;
// As many as fit on the screen, and a button for the rest. It never hides just one. more: how many extra fit, for lists with short rows
const mnCut = (l, k, more = 0) => { const few = (innerHeight < 900 ? 5 : 7) + more; return MNS.all === k || l.length <= few + 1 ? l : l.slice(0, few); }, mnMore = (l, k, more = 0) => (mnCut(l, k, more).length < l.length ? `<button class="mn-more" data-mnall="${k}">Show all ${l.length}</button>` : '');

/* ---------- the projects ---------- */
const mnOn = (p) => (p.id ? 'proj:' + p.id : ''), mnFirst = (n) => String(n || '').trim().split(/\s+/)[0];
const mnPeople = () => [...new Set(PROJ.map((p) => p.who).filter(Boolean))].sort((a, b) => a.localeCompare(b));
// What's stopping a project, worst first: [colour, words]. Only from what's in Sync, so a project with nothing written on it looks fine
function mnStuck(p) {
  const l = [], due = jnD(p.due), s = stepNow(p), at = s ? jnD(s.day) : null;
  if (p.wait) l.push(['r', `Waiting for ${mnSay(p.wait)}`]);
  if (!p.who) l.push(['r', 'Nobody has this project yet']);
  if (due != null && due < 0) l.push(['r', `Should have finished on ${jnDate(due)}`]);
  if (!p.wait && at != null && at < 0) l.push(['a', `${PR.anon ? 'A step' : E(s.name)} was booked for ${jnDate(at)}, and isn't done`]);
  if (signingOff(p)) l.push(['a', 'Waiting for them to sign it off']);
  return l;
}
// Everybody who needs help: whoever has asked, then the projects that are stuck. One row for each project
function mnNeeds() {
  const asks = mnAsks().map((j) => { const p = PROJ.find((x) => j.on && mnOn(x) === j.on) || null; return { c: j.c, p, lv: 'r', ask: j, t: mnSay(j.t), more: p ? mnStuck(p).map((x) => x[1]) : [], who: (p && p.who) || j.by }; }), had = new Set(asks.map((x) => x.p).filter(Boolean));
  const stuck = PROJ.filter((p) => !had.has(p)).map((p) => { const l = mnStuck(p); return l.length ? { c: p.c, p, lv: l[0][0], t: l[0][1], more: l.slice(1).map((x) => x[1]), who: p.who } : null; }).filter(Boolean);
  return asks.concat(stuck.sort((a, b) => (b.lv === 'r') - (a.lv === 'r') || b.more.length - a.more.length || a.c.localeCompare(b.c)));
}
// Its steps as a row of blocks: done, the one they're on, and what's left
const mnSteps = (p) => (p.steps && p.steps.length ? `<span class="mn-steps ${p.wait ? 'hold' : ''}" role="img" aria-label="${stage(p)}">${p.steps.map((s) => `<i class="${s.done ? 'd' : s === stepNow(p) ? 'n' : ''}"${PR.anon ? '' : ` title="${E(s.name)}"`}></i>`).join('')}</span>` : '');
const mnNext = (p) => { const s = stepNow(p), d = s ? jnD(s.day) : null; return p.wait ? `On hold, waiting for ${mnSay(p.wait)}` : signingOff(p) ? 'Waiting for them to sign it off' : s ? `Next: ${mnSay(s.name)}${d != null && d >= 0 ? `, ${jnDay(d).replace(/^T(?=o)/, 't')}` : ''}` : E(p.status || 'Open'); };
const mnEnds = (p) => { const d = jnD(p.due); return d == null ? 'No finish date yet' : d < 0 ? `Should have finished ${jnShort(d)}` : `Finishes ${jnShort(d)}`; };

/* ---------- this week's calendar ---------- */
// Every call, and every project step with a day on it: { d, time, t what, c customer, who, k whose it is, held }. What's only in somebody's Outlook isn't here, because neither app reads that
function mnWeek() {
  const from = mnMon(), to = from + 6, on = (d) => d != null && d >= from && d <= to, l = [];
  allCust().forEach((c) => jnMeets(c).filter((m) => on(m.d)).forEach((m) => l.push({ d: m.d, time: m.time || '', t: m.kind, c: c.n, who: m.who || jnPerson(c), k: 'cjt', held: m.held })));
  PROJ.forEach((p) => {
    (p.steps || []).filter((s) => !s.done && on(jnD(s.day))).forEach((s) => l.push({ d: jnD(s.day), time: '', t: s.name, typed: true, c: p.c, who: s.who || p.who, k: 'tech' }));
    if (on(jnD(p.booked))) l.push({ d: jnD(p.booked), time: '', t: 'Project starts', c: p.c, who: p.who, k: 'tech' }); if (on(jnD(p.due))) l.push({ d: jnD(p.due), time: '', t: 'Should finish', c: p.c, who: p.who, k: 'tech' });
  });
  return l.sort((a, b) => a.d - b.d || (a.time || '99').localeCompare(b.time || '99') || a.c.localeCompare(b.c));
}

/* ---------- what Customer Journey needs from us ---------- */
// Their calls this week and next, with what they'd walk into that's ours to sort out or explain (jnReady in journey.js). Two weeks, because finding an answer takes longer than a day
function mnCalls() {
  return allCust().flatMap((c) => jnMeets(c).filter((m) => !m.held && m.d >= 0 && m.d <= mnMon() + 11).slice(0, 1).map((m) => { const p = projOf(c);
    const l = jnReady(c).l.filter((x) => x.k === 'tech' || (p && x.k === 'them')).map((x) => [x.lv, x.k === 'them' && PR.anon ? 'On hold' : E(x.us)]); if (p && !l.length) l.push(['', `Being set up. ${mnNext(p)}`]);
    return { c: c.n, m, l, lv: l.some((x) => x[0] === 'r') ? 'r' : l.some((x) => x[0] === 'a') ? 'a' : '', who: (p && p.who) || alignedTo(c) || '', cjt: m.who || jnPerson(c) }; })).sort((a, b) => a.m.d - b.m.d || (a.m.time || '99').localeCompare(b.m.time || '99'));
}

/* ---------- since last Monday ---------- */
// What's been finished: { off projects signed off, steps ticked off in Sync, closed cases, jobs from the meeting }
function mnDone() {
  const on = (d) => d != null && d >= mnWas() && d <= 0;
  return { off: allCust().flatMap((c) => ((c.ss && c.ss.projects) || []).filter((p) => !p.open && on(jnD(p.finished))).map((p) => ({ c: c.n, t: p.name || p.work || 'Project' }))), steps: PROJ.flatMap((p) => (p.steps || []).filter((s) => s.done && on(jnD(s.on))).map((s) => ({ c: p.c, t: s.name }))), closed: mnCases(mnWas()).closed, jobs: mnAll().filter((j) => j.done && on(j.dd)) };
}
// Cases raised and closed since a day. The open ones say when they were opened, and Sync sends the finished ones for this month and last week (Recent in SamSyncCustomers.cs)
function mnCases(from) {
  const all = new Map(taRecent().map((k) => [k.no, { o: k.d - taToday(), f: k.done ? jnD(k.done) : null, via: k.via }])); taCases().forEach((k) => { if (!all.has(k.number)) all.set(k.number, { o: dayOf(k.openedAt || k.raisedAt), f: null, via: taVia(k) }); });
  const l = [...all.values()], up = l.filter((k) => k.o != null && k.o >= from); return { raised: up, cust: up.filter((k) => k.via === 'cust').length, closed: l.filter((k) => k.f != null && k.f >= from) };
}

/* ============================================================ THE SLIDES */
// Give it to somebody, or who already has it. on: what the job is about, so the same thing is never given out twice
function mnAct(t, c, on, words = 'Give to somebody') {
  const j = on && mnJobs().find((x) => x.on === on && x.c === c); if (j) return `<button class="mn-has" data-mnedit="${j.key}" ${mnCan() ? '' : 'disabled'}>${mnFace(j.who)}<span><b>${j.who ? E(j.who) : 'Nobody yet'}</b><small>${mnSay(j.t)}</small></span></button>`;
  return mnCan() ? `<button class="btn q sm" data-mnadd="${E(t)}" data-c="${E(c || '')}" data-on="${E(on || '')}">${words}</button>` : '';
}
const mnList = (rows) => `<ol class="mn-l">${rows.join('')}</ol>`, mnTiles = (l) => `<div class="mn-tiles">${l.map(([v, w, s, k, to, pre = ''], i) => `<button class="card mn-tile ${k}" data-mnto="${to}" style="--i:${i}"><b class="display">${pre}<span data-count="${v}">0</span></b><span>${w}</span><small>${s}</small></button>`).join('')}</div>`;

// 1. This week: four numbers, and what's been finished since last Monday
function mnsWeek() {
  const need = mnNeeds().length, asked = mnAsks().length, week = mnWeek().filter((x) => !x.held), calls = week.filter((x) => x.k === 'cjt').length, b = bookSums(), low = b.red + b.amber, d = mnDone(), known = b.all.map(mnMove).filter((v) => v != null), mv = known.length ? Math.round(known.reduce((s, v) => s + v, 0) / known.length) : null;
  const names = (l) => { const n = [...new Set(l.map((x) => x.c).filter(Boolean))]; return n.slice(0, 3).map(prWho).join(', ') + (n.length > 3 ? ` and ${n.length - 3} more` : ''); };
  const got = [[d.off.length, d.off.length === 1 ? 'project signed off' : 'projects signed off', names(d.off)], [d.steps.length, d.steps.length === 1 ? 'project step done' : 'project steps done', names(d.steps)], [d.closed.length, d.closed.length === 1 ? 'case closed' : 'cases closed', ''], [d.jobs.length, d.jobs.length === 1 ? 'job ticked off' : 'jobs ticked off', names(d.jobs)]].filter((x) => x[0]);
  return `${psHead('SAM Technical', `Week of ${jnDate(mnMon())}`)}
    ${mnTiles([[PROJ.length, PROJ.length === 1 ? 'project open' : 'projects open', `with ${plural(mnPeople().length, 'consultant')}`, '', 'mn-proj'], [need, need === 1 ? 'needs help' : 'need help', asked ? `${asked} asked for it` : need ? 'stuck, late or with nobody' : 'nobody is stuck', need ? 'r' : 'g', 'mn-help'], [week.length, 'in the calendar', `${plural(calls, 'call')} and ${plural(week.length - calls, 'project date')}`, '', 'mn-cal'], ...(b.avg == null ? [] : [[b.avg, 'average health', mv == null ? `${plural(low, 'customer')} below healthy` : mv ? `${mv > 0 ? 'up' : 'down'} ${Math.abs(mv)} ${mnSinceSay()}` : 'the same as last Monday', healthLvl(b.avg), 'mn-health']])])}
    <section class="mn-got"><h3>Done ${mnSinceSay()}</h3>${got.length ? `<ul>${got.map(([n, w, s], i) => `<li style="--i:${i + 3}"><b class="display">${n}</b><span>${w}${s ? `<small>${s}</small>` : ''}</span></li>`).join('')}</ul>` : '<p class="ps-none">Nothing has been marked as finished yet.</p>'}</section>`;
}

// 2. What we said we'd do last time. Only there when there's something from before today
function mnsLast() {
  const l = mnTold(), done = l.filter((j) => j.done).length, order = l.slice().sort((a, b) => !!a.done - !!b.done || a.d - b.d);
  return `${psHead('From last time', "What we said we'd do", `<span class="ps-since">${done === l.length ? `All ${l.length} done` : `${done} of ${l.length} done. Tick them off as you go`}</span>`)}
    <div class="mn-prog" role="img" aria-label="${done} of ${l.length} done"><i style="--w:${l.length ? done / l.length : 0}"></i></div><ul class="mn-js">${mnCut(order, 'last', 2).map((j, i) => mnJob(j, i)).join('')}</ul>${mnMore(order, 'last', 2)}`;
}

// 3. Who needs help, and who to talk to
function mnsHelp() {
  const l = mnNeeds();
  const row = (x, i) => { const j = x.ask, p = x.p, about = [p ? (PR.anon ? E(p.work || 'Project') : E(p.scope)) : '', ...x.more].filter(Boolean).join('. ');
    return `<li class="${x.lv}" style="--i:${i}">${mnBadge(x.c)}<div class="mn-w"><b>${x.c ? mnCust(x.c) : 'The team'}${j ? '<em>Asked for help</em>' : ''}</b><p>${x.t}</p>${about ? `<small>${about}</small>` : ''}</div>${mnTalk(x.who)}
      <div class="mn-a">${j ? `${j.who ? `<button class="mn-has" data-mnedit="${j.key}" ${mnCan() ? '' : 'disabled'}>${mnFace(j.who)}<span><b>${E(j.who)}</b><small>is helping</small></span></button>` : mnCan() ? `<button class="btn q sm" data-mnedit="${j.key}">Who can help?</button>` : ''}${mnCan() ? `<button class="btn sm" data-mntick="${j.key}">Sorted</button>` : ''}` : mnAct(p.wait ? `Chase ${p.wait}` : !p.who ? `Get a consultant for ${p.scope}` : signingOff(p) ? `Get ${p.scope} signed off` : `Get ${p.scope} moving again`, x.c, mnOn(p))}</div></li>`; };
  return `${psHead('Consultancy', 'Who needs help', mnCan() ? '<div class="mn-top"><button class="btn q" data-mnadd="" data-help="1">Somebody else needs help</button></div>' : '')}${l.length ? mnList(mnCut(l, 'help').map(row)) + mnMore(l, 'help') : mnNone('Nobody is stuck', 'No project is late, on hold or waiting for a consultant, and nobody has asked for help.')}`;
}

// 4. Every project and the stage it's at, then one consultant at a time
function mnsProjects(step) {
  const who = mnPeople(), name = who[step - 1], seg = who.length ? psSeg(['Everyone', ...who.map((n) => (who.filter((x) => mnFirst(x) === mnFirst(n)).length > 1 ? E(n) : E(mnFirst(n))))], step) : '';
  if (!name) {
    const l = PROJ.slice().sort((a, b) => toGo(a) - toGo(b) || a.c.localeCompare(b.c));
    return `${psHead('Consultancy', "What stage we're at", seg)}${l.length ? mnList(mnCut(l, 'proj', 2).map((p, i) => `<li class="${(mnStuck(p)[0] || [''])[0]} mn-pr" style="--i:${i}">${mnBadge(p.c)}<div class="mn-w"><b>${mnCust(p.c)}</b><small>${PR.anon ? E(p.work || 'Project') : E(p.scope)}</small></div><div class="mn-st">${mnSteps(p)}<small>${p.steps && p.steps.length ? `<b>${stage(p)}</b> ` : ''}${mnNext(p)}</small></div>${mnWho(p.who)}<span class="mn-d ${jnD(p.due) < 0 && p.due ? 'r' : ''}">${mnEnds(p)}</span></li>`)) + mnMore(l, 'proj', 2) : mnNone('No open projects', 'A project started in Sync shows here within 5 minutes.')}`;
  }
  const mine = PROJ.filter((p) => p.who === name).sort((a, b) => !!b.wait - !!a.wait || toGo(a) - toGo(b)), week = mnWeek().filter((x) => x.who === name && !x.held), jobs = mnJobs().filter((j) => j.who === name);
  const card = (p, i) => { const asked = mnAsks().find((j) => j.on && j.on === mnOn(p)), bad = mnStuck(p);
    return `<article class="card mn-card ${asked || (bad[0] && bad[0][0] === 'r') ? 'r' : bad.length ? 'a' : ''}" style="--i:${i}"><header>${mnBadge(p.c)}<div><b>${mnCust(p.c)}</b><small>${PR.anon ? E(p.work || 'Project') : E(p.scope)}</small></div><span class="mn-d ${jnD(p.due) < 0 && p.due ? 'r' : ''}">${mnEnds(p)}</span></header>${mnSteps(p)}<p><b>${stage(p)}.</b> ${mnNext(p)}</p>${bad.filter((x) => !/^(?:Waiting for|Should have finished)/.test(x[1])).map((x) => `<p class="mn-bad ${x[0]}">${x[1]}</p>`).join('')}
      ${p.note && p.note.text && !PR.anon ? `<blockquote>${E(p.note.text.length > 180 ? p.note.text.slice(0, 180).trimEnd() + '…' : p.note.text)}<small>${E(p.note.who || p.who)}${p.note.at ? `, ${ago(p.note.at)}` : ''}</small></blockquote>` : ''}
      <footer>${asked ? `<span class="mn-ask"><b>Asked for help</b>${mnSay(asked.t)}</span>` : mnCan() ? `<button class="btn q sm" data-mnadd="" data-help="1" data-c="${E(p.c)}" data-on="${E(mnOn(p))}">${E(mnFirst(name))} needs help</button>` : ''}</footer></article>`; };
  return `${psHead(`${plural(mine.length, 'project')}${week.length ? `, ${week.length} in the calendar this week` : ''}`, E(name), seg)}<div class="mn-cards">${mine.map(card).join('')}</div>
    ${week.length || jobs.length ? `<div class="mn-two">${week.length ? `<section class="card"><h3>This week</h3><ul class="mn-mini">${week.slice(0, 6).map((x) => `<li><b>${jnF(x.d, { weekday: 'short' })}${x.time ? ` ${x.time}` : ''}</b><span>${x.typed ? mnSay(x.t) : E(x.t)}, ${mnCust(x.c)}</span></li>`).join('')}</ul></section>` : ''}${jobs.length ? `<section class="card"><h3>Jobs from the meeting</h3><ul class="mn-js">${jobs.slice(0, 5).map((j) => mnJob(j, 0, true)).join('')}</ul></section>` : ''}</div>` : ''}`;
}

// 5. What's in the calendar this week, a column for each day. The weekend only shows when there's something on it
function mnsCalendar() {
  const l = mnWeek(), days = [0, 1, 2, 3, 4, ...[5, 6].filter((d) => l.some((x) => x.d === mnMon() + d))].map((d) => mnMon() + d), col = (k) => `--k:${teamOf(k).c}`;
  const cell = (x) => `<li class="${x.held ? 'done' : ''}" style="${col(x.k)}">${x.time ? `<time>${x.time}</time>` : ''}<b>${x.typed ? mnSay(x.t) : E(x.t)}</b>${mnCust(x.c)}<small>${x.who ? E(x.who) : 'Nobody yet'}</small></li>`;
  return `${psHead('This week', "What's booked", `<p class="mn-key"><span style="${col('tech')}"><i></i>Project work</span><span style="${col('cjt')}"><i></i>Calls with customers</span></p>`)}
    <div class="mn-cal" style="--n:${days.length}">${days.map((d, i) => { const on = l.filter((x) => x.d === d), show = MNS.all === 'cal' || on.length <= 6 ? on : on.slice(0, 5); return `<section class="card ${d === 0 ? 'now' : d < 0 ? 'gone' : ''}" style="--i:${i}"><h3>${jnF(d, { weekday: 'long' })}<small>${d === 0 ? 'Today' : jnShort(d)}</small></h3>${on.length ? `<ul>${show.map(cell).join('')}</ul>${show.length < on.length ? `<button class="mn-more" data-mnall="cal">${on.length - show.length} more</button>` : ''}` : '<p class="ps-none">Nothing booked</p>'}</section>`; }).join('')}</div>
    <p class="mn-foot">${jnOn() ? "From Sync's calendar and the dates on each project. Anything that's only in Outlook isn't here." : 'Calls show here when ORBIT is next to Sync.'}</p>`;
}

// 6. The calls Customer Journey have coming up, and what they need to know from us first
function mnsJourney() {
  const l = mnCalls(), need = l.filter((x) => x.l.length), rest = l.filter((x) => !x.l.length);
  const row = (x, i) => `<li class="${x.lv}" style="--i:${i}"><time class="mn-t"><b>${jnDay(x.m.d)}</b><small>${x.m.time || 'No time yet'}</small></time><div class="mn-w"><b>${mnCust(x.c)}</b><small>${E(x.m.kind)}${x.cjt ? ` with ${E(x.cjt)}` : ''}</small>${x.l.slice(0, 2).map((v) => `<p>${v[1]}</p>`).join('')}</div>${mnTalk(x.who, 'no consultant')}<div class="mn-a">${mnAct(`Give ${x.cjt || 'Customer Journey'} an update before the ${jnKind(x.m.kind)}`, x.c, 'call:' + x.m.id)}</div></li>`;
  return `${psHead('Customer Journey', 'What they need from us', `<span class="ps-since">${l.length ? `${plural(l.length, 'call')} this week and next${need.length ? `, and ${need.length === l.length ? 'all of them need' : need.length === 1 ? 'one needs' : `${need.length} need`} something from us first` : ''}` : ''}</span>`)}
    ${need.length ? mnList(mnCut(need, 'cjt').map(row)) + mnMore(need, 'cjt') : mnNone(l.length ? 'Nothing needed from us' : 'No calls booked', l.length ? 'Every customer they are calling is in good shape.' : 'Nothing is in the calendar for this week or next.')}
    ${rest.length && need.length ? `<p class="mn-foot">Good to go: ${rest.slice(0, 6).map((x) => mnCust(x.c)).join(', ')}${rest.length > 6 ? ` and ${rest.length - 6} more` : ''}</p>` : ''}`;
}

// 7. Technical health: who needs help first, what moved, problems a lot of customers share, and agents
const MN_HEALTH = ['Who needs help', 'What moved', 'One fix, many customers', 'Agents'];
function mnsHealth(step) {
  const head = (extra = '') => psHead('Technical health', MN_HEALTH[step], psSeg(MN_HEALTH, step) + extra);
  if (step === 1) return head(`<span class="ps-since">${mnSinceSay().replace(/^s/, 'S')}</span>`) + psMoved(); if (step === 2) return head() + psFix(); if (step === 3) return head(psAgentsSay()) + psAgents();
  const b = bookSums(), l = b.all.filter((x) => x.band !== 'green').sort((x, y) => x.score - y.score);
  const row = (x, i) => { const c = find(x.name), f = toFix(x)[0], k = f && caseFor(c, f.key), mv = mnMove(x);
    return `<li class="${thBand(x) === 'r' ? 'r' : 'a'}" style="--i:${i}"><span class="mn-sc">${pill(x.score)}<small>${mv == null ? '' : mv ? `${mv > 0 ? '▲' : '▼'} ${Math.abs(mv)}` : 'same'}</small></span><div class="mn-w"><b>${mnCust(x.name)}${c && hotOf(c) ? '<em>HOT</em>' : ''}</b>${f ? `<p>${E(fixWrong(f, x))}</p><small>${E(fixJob(f, x)[0])}${toFix(x).length > 1 ? `. ${plural(toFix(x).length - 1, 'more thing')} to fix` : ''}</small>` : ''}</div>${k ? mnWho(k.assignedTo || '', E(k.number || 'case raised')) : mnWho(c ? alignedTo(c) || '' : '', 'no case yet')}<div class="mn-a">${f ? mnAct(fixJob(f, x)[0], x.name, `fix:${f.key}`.slice(0, 160)) : ''}</div></li>`; };
  return `${head(b.all.length ? `<div class="mn-band">${TBANDS.map(([k, w, d]) => `<span><i class="dot ${d}"></i><b>${b[k]}</b> ${w.toLowerCase()}</span>`).join('')}</div>` : '')}${l.length ? mnList(mnCut(l, 'low').map(row)) + mnMore(l, 'low') : b.all.length ? mnNone('Everybody is healthy', `All ${b.all.length} customers score 75 or more.`) : '<p class="ps-none">No customer has a health score yet.</p>'}`;
}

// 8. What's been raised: step 0 since last Monday, step 1 this month
function mnsRaised(step) {
  const from = step ? 1 - +ukDate.format(new Date()).slice(8) : mnWas(), r = mnCases(from), to = taIn('raise').length, open = taCases(), p1 = open.filter((k) => /^1/.test(k.priority || '')).length, q = taQueue().slice().reverse(), few = innerHeight < 900 ? 4 : 5, when = step ? 'this month' : 'since last Monday';
  const stat = (v, w, s, k = '') => `<div class="card ps-stat ${k}"><b class="display" data-count="${v}">0</b><span>${w}</span><small>${s}</small></div>`, old = open.slice().sort((a, b) => String(a.openedAt || a.raisedAt).localeCompare(String(b.openedAt || b.raisedAt))).slice(0, few);
  const row = (no, n, t, h, who, i) => `<li class="${who ? '' : 'a'}" style="--i:${i}">${mnBadge(n)}<div class="mn-w"><b>${mnCust(n)}</b><small>${mnSay(t)}. ${E(no)}${h == null ? '' : `, waiting ${taFor(h)}`}</small></div>${mnWho(who)}<div class="mn-a">${who ? '' : mnAct(`Pick up ${no}`, n, `case:${no}`)}</div></li>`;
  return `${psHead('ServiceNow', "What's raised", psSeg(['Since last Monday', 'This month'], step))}
    <div class="ps-stats mn-four">${stat(to, 'Still to raise', 'problems with no case yet', to ? 'r' : 'g')}${stat(r.raised.length, 'Raised', taKnown() ? `${r.cust} by customers, ${when}` : when)}${stat(r.closed.length, 'Closed', when, 'g')}${stat(open.length, 'Open now', p1 ? `${p1} critical` : 'none critical', p1 ? 'r' : '')}</div>
    ${q.length ? `<h3 class="mn-h">Tickets nobody has</h3>${mnList(q.slice(0, few).map((x, i) => row(x.no, x.n, x.t, x.h, '', i)))}${q.length > few ? `<p class="mn-foot">and ${q.length - few} more on Team actions</p>` : ''}` : old.length ? `<h3 class="mn-h">Every ticket has somebody. These have waited longest</h3>${mnList(old.map((k, i) => row(k.number, k.cust, k.title || k.number, taHours(k), taWho(k), i)))}` : mnNone('No open tickets')}`;
}

// 9. Who's doing what: everything that's been agreed, by person
function mnsJobs() {
  const l = mnJobs(), who = [...new Set(l.map((j) => j.who))].sort((a, b) => !a - !b || a.localeCompare(b));
  return `${psHead('Before next Monday', "Who's doing what", mnCan() ? '<div class="mn-top"><button class="btn" data-mnadd="">Add a job</button></div>' : '')}
    ${l.length ? `<div class="mn-cards">${who.map((n, i) => `<section class="card mn-card" style="--i:${i}"><header>${mnFace(n)}<div><b>${n ? E(n) : 'Nobody yet'}</b><small>${plural(l.filter((j) => j.who === n).length, 'job')}</small></div></header><ul class="mn-js">${l.filter((j) => j.who === n).map((j) => mnJob(j, 0, true)).join('')}</ul></section>`).join('')}</div>` : '<p class="ps-none">Nothing has been agreed yet. "Give to somebody" on any slide puts it here, and so does Add a job.</p>'}`;
}

// The slides, in order. The last meeting's jobs only have a slide when there are some
const mnDeck = () => [
  { k: 'mn-week', t: 'This week', steps: 1, html: mnsWeek },
  ...(mnTold().length ? [{ k: 'mn-last', t: 'Last time', steps: 1, html: mnsLast }] : []),
  { k: 'mn-help', t: 'Needs help', steps: 1, html: mnsHelp },
  { k: 'mn-proj', t: 'Projects', get steps() { return 1 + mnPeople().length; }, html: mnsProjects },
  { k: 'mn-cal', t: 'Calendar', steps: 1, html: mnsCalendar },
  { k: 'mn-cjt', t: 'Customer Journey', steps: 1, html: mnsJourney },
  { k: 'mn-health', t: 'Health', steps: 4, html: mnsHealth },
  { k: 'mn-raised', t: 'Raised', steps: 2, html: mnsRaised },
  { k: 'mn-jobs', t: "Who's doing what", steps: 1, html: mnsJobs }];
