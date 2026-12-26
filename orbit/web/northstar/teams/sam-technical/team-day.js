// SAM Technical: Team Day, the story of the last 3, 6, 9 or 12 months. Full-screen slides, only for Asset Intelligence Team Days. Started from the Technical health card (book-health.js)
/* ============================================================ TEAM DAY (22 Dec 2026, retold as a story 23 Dec 2026)
   WHO IT'S FOR: about 80 people, senior leadership too. What they should go home thinking: nobody asked this team to build ORBIT, it spots problems before the customer does,
   the team fixes them without being asked, and customers get healthier. One idea on each slide, with one big number or picture, readable from the back of the room.
   It's shown in Present's frame (openPresent in present.js), with three differences:
     1. The people presenting are in control. Only the Back and Next buttons, the arrow keys or a clicker change the slide. Clicking the slide does nothing, and nothing moves on by itself.
     2. The period at the top changes every slide, and they stay on the one they're on.
     3. The numbers are read once, when it opens (teamday in OrbitStore.cs), so they can't change halfway through.
   THE NUMBERS HAVE TO BE FAIR, because the team is judged on them. Each of these has a test in tests/team-day.test.js:
     - "We spotted it first" only counts cases marked that way when they were raised. One with no mark is never counted as ours.
     - "Fixed" and "proven gone" only count once a later reading shows the problem has gone. Customers' cases are only ever "closed", because a cancelled one counts as closed too.
     - Only cases SAM Technical raised count: Customer Journey can raise them too (TeamDay in OrbitStore.cs).
     - A change in health is always the same customers, then and now. Somebody who joined halfway is counted as joined, never as a rise or a drop.
     - When ORBIT's scores don't go back far enough, it starts at the first day it can and says so. It never fills a gap with a guess.
     - A slide with nothing real to show, or too little to be fair (TD_FEW, TD_DAYS), is left out, and the first slide says why.
   SAMPLE: with no SAMSync there's nothing real to read, so the numbers are made up (tdSample), and every slide with one in it says "Sample data". Made-up customers are never mixed with real ones */

/* ============================================================ WORDS TO CHANGE BEFORE THE DAY */
const TD_OPENING = 'Nobody asked us to build this.', TD_ENDING = 'Nobody asked us to.';
// What's coming next: [a few words, one short line], five at most. Only what ORBIT doesn't do yet: writing the case is already on What we've built
const TD_NEXT = [
  ['Straight into ServiceNow', 'One click from the problem to a real case.'],
  ['Cases that raise themselves', 'ORBIT spots it and raises it. We get on with the fix.'],
  ['More platforms', 'The same checks beyond Snow Atlas.'],
  ['Every team in one place', 'All of Asset Intelligence, on ORBIT and Sync.']];
// What else the team has been doing, written the same way. The slide only appears once there's something here
const TD_TEAM = [];
// What we've built, the big one: every tool the team uses, in one picture. The tools are the ones on How ORBIT works (P_SRC in pages/how-orbit-works.js), and one that doesn't send ORBIT anything yet says Coming, so nobody is told more than is true.
// TD_SEE: what that one picture shows for a customer: [a few words, one short line, whose it is: o ORBIT, s SAMSync]. Only what they do today
// TD_BUILT_FOR: what it's all for, on its own line underneath
const TD_BUILT = 'Every tool we use. One picture.', TD_BUILT_FOR = 'A better service for every customer.';
const TD_SEE = [
  ['How healthy they are', 'Checked and scored every day.', 'o'],
  ["What's going wrong", 'Spotted early, with the case already written.', 'o'],
  ['Every case they have', 'Ours and theirs, in one place.', 's'],
  ["Who's doing what", 'Their projects, their people, our team.', 's']];
// What's new in ORBIT, the pages people will find when they open it: [whose, a few words, one short line], six at most. Only what's there today
const TD_NEW = [
  ['o', 'Customers', 'Everybody on one page, with HOT first.'],
  ['o', 'Technical health', 'Devices, Extenders, connectors and agents, together.'],
  ['o', 'Agents by system', 'What each operating system is on, and the newest it can run.'],
  ['b', 'What was agreed', 'The SOW, what was left out, and why.'],
  ['o', 'Service score', 'Who renews next, and what they need first.'],
  ['o', 'Licence positions', 'Which ones are due, and what each one needs.']];
// How long the morning checks took before ORBIT, in hours, for SAM Technical alone (Rob, 23 Dec 2026: opening the Snow Atlas and Flexera customers one by one to make sure everything was running).
// The week and the year on the slide are worked out from it: 5 mornings, and about 252 working days
const TD_HOURS = 2, TD_WORDS = ['No', 'One', 'Two', 'Three', 'Four'];
// The kinds of problem, from the first half of a problem's key (TechHealth.cs): [what it is, what it looks like once it's put right]
const TD_KINDS = { connector: ['Connectors that stopped', 'Connector back'], extender: ['Snow Extenders that stopped', 'Extender running'], 'extender-release': ['Snow Extenders out of date', 'Extender updated'], agents: ['Snow agents out of date', 'Agents updated'],
  coverage: ['Devices not reporting', 'Devices reporting'], arriving: ['No new data coming in', 'Data flowing'], housekeeping: ['Old devices to clear out', 'Old devices cleared'] };

// Fewer than this and it's too few to be fair, so the slide is left out. TD_DAYS: the same, for how many days of scores there are
const TD_FEW = 5, TD_DAYS = 28;
// Slides from files of their own. Each is (d, sums) => [its look, its name along the bottom, what it's called when it's left out, why it's left out ('' when it's in), (step) => the slide, how many steps]
const TD_MORE = [];

// m the period in months · d the numbers (tdRead), null until they're here · miss why they couldn't be read · n goes up each time it's opened, so a late answer is ignored
// k the slide being drawn
const TD = { m: 6, d: null, miss: '', n: 0, k: '' };
const TD_FOR = [[3, '3 months'], [6, '6 months'], [9, '9 months'], [12, '1 year']];
const tdLast = () => (TD.m === 12 ? 'last year' : `last ${TD.m} months`), tdAgo = () => (TD.m === 12 ? 'a year ago' : `${TD.m} months ago`);

/* ============================================================ THE SUMS. Nothing here draws anything, so tests/team-day.test.js can check it. Days are written 2026-12-22 */
// The same day some months earlier. The 31st becomes the last day of a shorter month
function tdBack(day, m) { const [y, mo, d] = day.split('-').map(Number), last = new Date(Date.UTC(y, mo - m, 0)).getUTCDate(); return new Date(Date.UTC(y, mo - 1 - m, Math.min(d, last))).toISOString().slice(0, 10); }
// The months of the period, each ending on today's date in that month, so they're all the same length and add up to the period exactly: [{ from, to }]
const tdMonthly = (m, today) => Array.from({ length: m }, (_, i) => ({ from: dayOn(dayNo(tdBack(today, m - i)) + 1), to: tdBack(today, m - i - 1) }));
const tdIn = (rows, from, to) => rows.filter((x) => x.o >= from && x.o <= to), tdPeriodOf = (m, today) => [dayOn(dayNo(tdBack(today, m)) + 1), today];
// The score somebody was on that day: the last one saved by then. null before their first
const tdAt = (x, day) => { let s = null; for (const p of x.days) { if (p.d > day) break; s = p.s; } return s; };
/* How scores moved. list is [{ n, days: [{ d, s }] }], oldest day first. It starts where they asked, or on the first day at least half of the customers had a score, whichever is later.
   from that day · late true when it isn't the one they asked for · same everyone with a score then and now, biggest rise first · joined how many came later · line their average, a point a week */
function tdScores(list, m, today) {
  const l = list.filter((x) => x.days.length), ask = tdBack(today, m); if (!l.length) return null;
  const half = l.map((x) => x.days[0].d).sort()[Math.ceil(l.length / 2) - 1], from = half > ask ? half : ask; if (from >= today) return null;
  const had = l.filter((x) => x.days[0].d <= from), mean = (day) => had.reduce((t, x) => t + tdAt(x, day), 0) / had.length;
  const same = had.map((x) => { const was = tdAt(x, from), now = tdAt(x, today); return { n: x.n, was, now, by: now - was }; }).sort((a, b) => b.by - a.by || b.now - a.now || a.n.localeCompare(b.n));
  const line = [{ d: today, s: mean(today) }]; for (let n = dayNo(today) - 7; n > dayNo(from); n -= 7) line.unshift({ d: dayOn(n), s: mean(dayOn(n)) }); line.unshift({ d: from, s: mean(from) });
  const was = Math.round(line[0].s), now = Math.round(line[line.length - 1].s);
  return { from, late: from > ask, same, joined: l.length - had.length, line, was, now, by: now - was, up: same.filter((x) => x.by > 0).length, down: same.filter((x) => x.by < 0).length };
}
/* Cases raised in the period, and how many of those are done. rows is [{ o the day it was raised, e the day it was closed or '', ok done?, check }].
   Done is closed for a customer's case, and proven gone for one of ORBIT's. shut: closed, proven or not · still: closed, but the problem is still there · half: half of the done ones took this many days or fewer */
function tdCases(rows, m, today) {
  const all = tdIn(rows, ...tdPeriodOf(m, today)), done = all.filter((x) => x.ok);
  const took = done.filter((x) => x.e).map((x) => Math.max(0, dayNo(x.e) - dayNo(x.o))).sort((a, b) => a - b);
  return { raised: all.length, done: done.length, open: all.filter((x) => !x.e).length, shut: all.filter((x) => x.e).length, still: all.filter((x) => x.check === 'still').length, half: took.length ? took[Math.ceil(took.length / 2) - 1] : null,
    months: tdMonthly(m, today).map(({ from, to }) => { const r = tdIn(all, from, to); return { from, to, raised: r.length, done: r.filter((x) => x.ok).length }; }) };
}
// Who spotted it first, for the cases ORBIT raised in the period. blank: nobody wrote it down, so it counts for neither
function tdFound(rows, m, today) { const l = tdIn(rows, ...tdPeriodOf(m, today)), us = l.filter((x) => x.first === 'us').length, them = l.filter((x) => x.first === 'customer').length; return { all: l.length, us, them, blank: l.length - us - them }; }
/* The tide: out of every case each month, how many did we spot before the customer told us? us: ORBIT's cases marked that way. them: the cases customers raised, and ORBIT's that the customer told us about first */
function tdTide(cust, orbit, m, today) {
  const months = tdMonthly(m, today).map(({ from, to }) => { const r = tdIn(orbit, from, to), us = r.filter((x) => x.first === 'us').length, them = tdIn(cust, from, to).length + r.filter((x) => x.first === 'customer').length; return { from, to, us, them, share: us + them ? us / (us + them) : 0 }; });
  const share = (x) => (x.us + x.them ? tdShare(x.us, x.us + x.them) : null);   // a month with no cases at all has no share, which isn't the same as 0%
  return { months, was: share(months[0]), now: share(months[m - 1]) };
}
// The problems ORBIT found in the period, by kind, most first, and how many of those have gone since. rows is [{ n the customer, kind, o the day it was found, e the day it had gone or '' }]. Past six kinds, the rest go together
function tdKinds(rows, m, today) {
  const l = tdIn(rows, ...tdPeriodOf(m, today)), by = new Map(); l.forEach((x) => { const k = TD_KINDS[x.kind] ? x.kind : 'other', v = by.get(k) || { k, found: 0, gone: 0 }; v.found++; if (x.e) v.gone++; by.set(k, v); });
  let list = [...by.values()].sort((a, b) => (a.k === 'other') - (b.k === 'other') || b.found - a.found || b.gone - a.gone);
  if (list.length > 6) { const rest = list.slice(5); list = [...list.slice(0, 5), { k: 'other', found: rest.reduce((t, x) => t + x.found, 0), gone: rest.reduce((t, x) => t + x.gone, 0) }]; }
  return { found: l.length, gone: l.filter((x) => x.e).length, list };
}
// The biggest turnaround: whoever rose most, their own line, and what was put right along the way. null when nobody rose by 5 or more. marks: up to four of the problems that went, far enough apart to read
function tdStory(health, problems, r, m, today) {
  const top = r && r.same[0], one = top && tdScores([health.find((x) => x.n === top.n)], m, today); if (!one || one.by < 5) return null;
  const theirs = problems.filter((x) => x.n === top.n), here = tdIn(theirs, one.from, today), span = dayNo(today) - dayNo(one.from), marks = [];
  theirs.filter((x) => x.e > one.from && x.e < today && TD_KINDS[x.kind]).sort((a, b) => (a.e < b.e ? 1 : -1)).forEach((x) => { const at = (dayNo(x.e) - dayNo(one.from)) / span; if (marks.length < 4 && at > .1 && at < .86 && marks.every((k) => k.at - at > .19)) marks.push({ at, d: x.e, t: TD_KINDS[x.kind][1] }); });
  return { ...one, n: top.n, found: here.length, gone: here.filter((x) => x.e).length, marks: marks.reverse() };
}
// Customers whose first implementation was booked for a day in the period, newest first. Only consultancy projects of that type in SAMSync count, never a health check, scoping, a migration or an upgrade (BuildYear in SamSyncCustomers.cs)
const tdNew = (list, m, today) => list.filter((x) => x.on > tdBack(today, m) && x.on <= today).sort((a, b) => (a.on < b.on ? 1 : a.on > b.on ? -1 : a.n.localeCompare(b.n)));
// How many improvements What's New announced in the period. They're real in the sample too. since: the day What's New began, when that's inside the period
function tdBuilt(m, today) {
  const day = (x) => x.id.slice(0, 10), [from] = tdPeriodOf(m, today), l = NEWS.filter((x) => day(x) >= from && day(x) <= today), first = NEWS.length ? NEWS.map(day).sort()[0] : '';
  return { n: l.length, since: first > from ? first : '' };
}
// A share as a whole number. It only says 100% when it's all of them, and only 0% when it's none
const tdShare = (part, all) => (!all || !part ? 0 : part >= all ? 100 : Math.min(99, Math.max(1, Math.round((100 * part) / all))));

/* ============================================================ WHERE THE NUMBERS COME FROM
   { today, sample, health [{ n, days }], cust [{ o, e, ok }], orbit [{ o, e, ok, check, first }], problems [{ n, kind, o, e }], first [{ n, what, kind, who, on, done }], undated, why: { part: why ORBIT can't read it } } */
const tdFixed = (check) => check === 'fixed';
function tdRead(r) {
  // An answer from before 23 Dec 2026 has only the first three of these, and no problems. Then nothing says who spotted it first, so nothing claims it
  const today = ukDate.format(new Date()), saved = (n) => (r.scores || {})[n] || []; let orbit = (r.raised || []).map(([o, e, check, , first]) => ({ o, e, check: check || '', ok: tdFixed(check), first: first || '' }));
  if (!SAMFEED && !BESIDE_SAMSYNC) return tdSample(today, orbit, saved);   // next to SAMSync, never anything made up, even before its customers have arrived
  if (r.practice) orbit = [];   // raised in the practice ServiceNow, so not real
  // Only customers who are really there. ORBIT may still have scores and problems it saved for a made-up one, from before SAMSync was beside it
  const why = {}, real = TH.customers.filter((x) => !x.samplePast && find(x.name)), health = real.filter((x) => x.score != null).map((x) => ({ n: x.name, days: trailDays(find(x.name), saved(x.name)) }));
  // Closed cases only come across if the ServiceNow connection lets them through. With a good number raised and not one closed, it doesn't, and "0 closed" would be wrong
  let cust = (r.cases || []).map(([o, e]) => ({ o, e, ok: !!e })); const blind = cust.length >= 10 && !cust.some((x) => x.e), unseen = "Sync isn't getting closed ones from ServiceNow";
  if (!r.cases) why.cust = "ORBIT can't read them from Sync yet"; else if (!cust.length) why.cust = 'Sync has none for SAM Technical yet'; else if (blind) { why.cust = unseen; cust = []; }
  if (blind && !orbit.some((x) => x.e)) orbit = [];   // ORBIT's come the same way
  if (!orbit.length) why.orbit = blind ? unseen : r.sent ? "ORBIT hasn't sent any to ServiceNow yet" : "ORBIT can't read which ones it has sent to ServiceNow yet";
  if (!health.length) why.health = "ORBIT hasn't saved any scores yet";
  if (!r.problems) why.problems = "ORBIT isn't keeping count of them yet";
  // No project at all, ever, means nobody is typing them in, not that nobody is new
  if (!r.projects) why.first = "ORBIT can't read them from Sync yet"; else if (r.withProjects === 0) why.first = 'nobody has put an implementation in Sync yet';
  return { today, sample: false, health, cust, orbit, problems: (r.problems || []).filter(([n]) => real.some((x) => x.name === n)).map(([n, kind, o, e]) => ({ n, kind, o, e: e || '' })), undated: r.undated || 0, why,
    first: why.first ? [] : r.projects.map(([n, what, kind, who, on, done]) => ({ n, what, kind, who, on, done: !!done })) };
}
/* SAMPLE: a year for the made-up customers, the same every time on the same day. Their health is the history on their own page (trail.js). Everything else is made up here:
   about as many customers' cases as the team really gets, and ORBIT finding more each month as it's used more. Delete this, and the test for it, when every place ORBIT runs has SAMSync beside it */
const TD_FIRST = [['Contoso Ltd', 'Full Snow Atlas install', 58, 'Alex Reed'], ['Tailspin Toys', 'Snow Atlas for 2,400 devices', 139, 'Alex Morgan'], ['Proseware', 'Full Snow Atlas install', 236, 'Alex Reed']];   // [customer, project, days ago it started, consultant]
const TD_MADE = { cust: [71, 69, 74, 70, 66, 64, 61, 58, 55, 50, 47, 43], orbit: [0, 0, 0, 2, 3, 5, 7, 10, 14, 17, 21, 25], problems: [0, 0, 2, 5, 8, 12, 15, 19, 22, 24, 27, 29] };   // how many each month, oldest first
function tdSample(today, orbit, saved) {
  const n0 = dayNo(today), ago = (n) => dayOn(n0 - n), started = new Map(TD_FIRST.map(([n, , a]) => [n, ago(a - 21)]));
  let seed = 20261222; const r = () => (seed = (seed * 16807) % 2147483647) / 2147483647, each = (many, make) => many.flatMap((n, i) => Array.from({ length: n }, () => make(Math.floor((11 - i + r()) * 30.4))));
  // Everyone in the sample file, even the ones who aren't in ORBIT's list, so there's a team's worth to look at. A new customer has no scores until three weeks after their project started
  const list = [...new Map(TH.base.concat(TH.customers).map((x) => [x.name, x])).values()].filter((x) => x.score != null), cut = (n, days) => { const at = started.get(n), s = at && tdAt({ days }, at); return at ? [{ d: at, s: s ?? days[0].s }, ...days.filter((p) => p.d > at)] : days; };
  const health = list.map((x) => { const had = saved(x.name).filter((p) => p.d < today); return { n: x.name, days: cut(x.name, x.samplePast || !had.length ? madeUp({ past: { week: x.score, month: x.score }, ...x }, today) : had.concat({ d: today, s: x.score })) }; });
  const ends = (a, days) => { const took = 1 + Math.floor(r() * r() * days); return took <= a ? ago(a - took) : ''; }, kinds = ['connector', 'connector', 'connector', 'agents', 'agents', 'extender', 'extender', 'coverage', 'coverage', 'extender-release', 'arriving', 'housekeeping'];
  const cases = each(TD_MADE.cust, (a) => { const e = ends(a, 52); return { o: ago(a), e, ok: !!e }; });
  const ours = each(TD_MADE.orbit, (a) => { const e = ends(a, 24), check = !e ? '' : dayNo(today) - dayNo(e) < 3 ? 'waiting' : r() < .95 ? 'fixed' : 'still'; return { o: ago(a), e, check, ok: tdFixed(check), first: r() < .83 ? 'us' : 'customer' }; });
  const problems = each(TD_MADE.problems, (a) => { const there = health.filter((x) => x.days[0].d <= ago(a)), n = there.length && there[Math.floor(r() * there.length)].n; return { n, kind: kinds[Math.floor(r() * kinds.length)], o: ago(a), e: r() < .94 ? ends(a, 34) : '' }; }).filter((x) => x.n);
  return { today, sample: true, health, cust: cases, orbit: ours.concat(orbit), problems, undated: 0, why: {}, first: TD_FIRST.map(([n, what, a, who]) => ({ n, what, kind: 'Implementation', who, on: ago(a), done: true })) };
}

/* ============================================================ THE PICTURES
   Panels and pictures that fill the screen, the light moving behind them (tdLight), and everything arriving in turn. Every picture only shows numbers from the sums above. */
const tdN = (v, from) => `<span data-count="${v}"${from ? ` data-from="${from}"` : ''}>0</span>`;
// A change with its sign, counting up
const tdBy = (n) => `${n > 0 ? '+' : n < 0 ? '−' : ''}${tdN(Math.abs(n))}`, tdWay = (n) => (n > 0 ? 'g' : n < 0 ? 'r' : '');
// The one number the slide is about, as big as there's room for (--d is how many characters it has), with what it counts underneath
const tdBig = (v, words, small = '', cls = '') => `<div class="td-big ${cls}"><b class="display" style="--d:${v.toLocaleString('en-GB').length}">${tdN(v)}</b><p>${words}</p>${small ? `<small>${small}</small>` : ''}</div>`;
const TD_R = 84, TD_C = 2 * Math.PI * TD_R;
// ORBIT's ring with the lit tip. v: how full, out of 100. k: g, a or r. from: where it started, a hollow mark on the ring, and it fills from there
function tdDial(v, k, inside = '', from = null) {
  const at = from == null ? 0 : (2 * Math.PI * from) / 100, to = (x) => (TD_C * (1 - x / 100)).toFixed(1);
  return `<div class="td-dial"><svg class="ps-ring ${from == null ? '' : 'from'}" viewBox="0 0 200 200" aria-hidden="true"><circle cx="100" cy="100" r="${TD_R}" class="trk"/>${arc(100, TD_R, k, v, 'val', `style="--len:${TD_C.toFixed(1)};--to:${to(v)};--from:${to(from || 0)};--rc:${col(k)}"`)}${from == null ? '' : `<circle class="td-was" cx="${(100 + TD_R * Math.cos(at)).toFixed(2)}" cy="${(100 + TD_R * Math.sin(at)).toFixed(2)}" r="6.5"/>`}</svg><div>${inside}</div></div>`;
}
// A ring with a piece for every customer: lit if they got better, plain if they stayed the same, red if they dropped. With more than 40, pieces that thin can't be counted, so it's one long piece of each
function tdPieces(r, inside = '') {
  const n = r.same.length, all = [['g', r.up], ['', n - r.up - r.down], ['r', r.down]].filter((x) => x[1]), l = n > 40 ? all : all.flatMap(([k, many]) => Array.from({ length: many }, () => [k, 1])), gap = l.length > 1 ? Math.min(9, (TD_C / l.length) * .2) : 0; let at = 0;
  return `<div class="td-dial"><svg class="td-pieces" viewBox="0 0 200 200" aria-hidden="true">${l.map(([k, many], i) => { const len = (TD_C * many) / n, s = `<circle class="${k}" style="--i:${i}" cx="100" cy="100" r="${TD_R}" stroke-dasharray="${(len - gap).toFixed(2)} ${(TD_C - len + gap).toFixed(2)}" stroke-dashoffset="${(-at - gap / 2).toFixed(2)}"/>`; at += len; return s; }).join('')}</svg><div>${inside}</div></div>`;
}
/* A light for every case, so the room can see how many there are: lit when we spotted it first, a ring when the customer told us, a faint dot when nobody wrote it down.
   SPEED: each glow is a gradient in the dot, not a shadow. Past 300, each one stands for several and the key says so */
function tdLights(f) {
  const per = Math.ceil(f.all / 300), n = (v) => Math.round(v / per), kinds = [['us', n(f.us)], ['them', n(f.them)], ['blank', n(f.blank)]].flatMap(([k, many]) => Array(many).fill(k)), cols = Math.max(1, Math.ceil(Math.sqrt(kinds.length * 1.22))), rows = Math.max(1, Math.ceil(kinds.length / cols));
  const glow = (i) => { const c = `color-mix(in srgb, var(--pink) ${100 - i * 33}%, var(--purple))`; return `<radialGradient id="tdl${i}">${[[0, '#fff', 1], [.27, '#fff', 1], [.4, c, 1], [.52, c, .5], [1, c, 0]].map(([o, s, a]) => `<stop offset="${o}" style="stop-color:${s};stop-opacity:${a}"/>`).join('')}</radialGradient>`; };
  const dot = (k, i) => { const x = (i % cols) * 10 + 5, y = Math.floor(i / cols) * 10 + 5; return `<circle class="${k}" style="--i:${i}" cx="${x}" cy="${y}" r="${k === 'us' ? 5.6 : k === 'them' ? 2.3 : 1.1}"${k === 'us' ? ` fill="url(#tdl${Math.min(3, Math.floor((4 * Math.floor(i / cols)) / rows))})"` : ''}/>`; };
  return `<svg class="td-lights" style="--all:${kinds.length}" viewBox="0 0 ${cols * 10} ${rows * 10}" role="img" aria-label="${f.us} spotted by us first, ${f.them} the customer told us about${f.blank ? `, ${f.blank} not written down` : ''}"><defs>${[0, 1, 2, 3].map(glow).join('')}</defs>${kinds.map(dot).join('')}</svg>
    <p class="td-key"><span class="us"></span>We spotted it first${f.them ? '<span class="them"></span>The customer told us' : ''}${f.blank ? '<span class="blank"></span>Nobody wrote it down' : ''}${per > 1 ? `<em>Each light is ${per} cases.</em>` : '<em>Each light is one case.</em>'}</p>`;
}
/* An average over time, drawn at the size of the space it has (tdFit). The scale zooms in on the scores it has, in tens, so a real change can be seen from the back of the room.
   The line is the health colour at that height, as on a customer's page (trailArt). r.marks: things that happened on the way, each with a light on the line and its words underneath */
function tdLine(r, W = 760, H = 380) {
  const l = r.line, marks = r.marks || [], L = 44, R = W - 26, T = 34, B = H - 38, v = l.map((p) => p.s); let lo = Math.max(0, Math.floor((Math.min(...v) - (marks.length ? 22 : 5)) / 10) * 10), hi = Math.min(100, Math.ceil((Math.max(...v) + 5) / 10) * 10); if (hi - lo < 30) { lo = Math.max(0, lo - 10); hi = Math.min(100, Math.max(hi, lo + 30)); }
  const a = dayNo(l[0].d), span = Math.max(1, dayNo(l[l.length - 1].d) - a), X = (d) => L + ((R - L) * (dayNo(d) - a)) / span, Y = (s) => B - ((B - T) * (s - lo)) / (hi - lo), xy = (p) => `${X(p.d).toFixed(1)},${Y(p.s).toFixed(1)}`, end = l[l.length - 1], step = hi - lo > 50 ? 20 : 10, path = `M${l.map(xy).join('L')}`, near = (i) => l[Math.max(0, Math.min(l.length - 1, i))].s;
  const grid = []; for (let s = lo; s <= hi; s += step) grid.push(`<line x1="${L}" x2="${R}" y1="${Y(s).toFixed(1)}" y2="${Y(s).toFixed(1)}"/><text x="${L - 12}" y="${(Y(s) + 5).toFixed(1)}" text-anchor="end">${s}</text>`);
  const stops = [['g', 75], ['a', 75], ['a', 50], ['r', 50]].map(([k, s]) => `<stop offset="${((Y(s) - Y(100)) / (Y(0) - Y(100))).toFixed(3)}" style="stop-color:var(--td-${k})"/>`).join('');
  const zone = [['g', 75, 100], ['a', 50, 75], ['r', 0, 50]].map(([k, from, to]) => { const top = Y(Math.min(to, hi)), low = Y(Math.max(from, lo)); return low - top > 1 ? `<rect class="${k}" x="${L}" width="${R - L}" y="${top.toFixed(1)}" height="${(low - top).toFixed(1)}"/>` : ''; }).join('');
  const rose = near(3) >= l[0].s, early = l.filter((p) => X(p.d) < L + 64).map((p) => Y(p.s)), up = end.s >= near(l.length - 4), mid = Math.abs(Y(l[0].s) - Y(75)) < 46;   // each label goes on the side the line isn't
  // Where the line is on a day between two of its points, so a mark sits on it exactly
  const on = (d) => { const n = dayNo(d); let i = 1; while (i < l.length - 1 && dayNo(l[i].d) < n) i++; const p = l[i - 1], q = l[i], w = dayNo(q.d) - dayNo(p.d) || 1; return Y(p.s + ((q.s - p.s) * (n - dayNo(p.d))) / w); };
  const mark = (k, i) => { const x = X(k.d).toFixed(1), y = B - 18 - (i % 2) * 30; return `<g style="--i:${i}"><line x1="${x}" x2="${x}" y1="${on(k.d).toFixed(1)}" y2="${y - 22}"/><circle cx="${x}" cy="${on(k.d).toFixed(1)}" r="7"/><text x="${x}" y="${y}" text-anchor="middle">${E(k.t)}</text></g>`; };
  return `<svg class="td-line" viewBox="0 0 ${W} ${H}" role="img" aria-label="From ${r.was} on ${dayWords(r.from)} to ${r.now} today"><defs><linearGradient id="tdg" gradientUnits="userSpaceOnUse" x1="0" x2="0" y1="${Y(100)}" y2="${Y(0)}">${stops}</linearGradient><linearGradient id="tdf" x1="0" x2="0" y1="0" y2="1"><stop offset="0" stop-color="#fff" stop-opacity=".42"/><stop offset="1" stop-color="#fff" stop-opacity="0"/></linearGradient><mask id="tdm"><rect x="0" y="0" width="${W}" height="${H}" fill="url(#tdf)"/></mask></defs>
    <g class="td-zones">${zone}</g><g class="td-grid">${grid.join('')}${trailTicks(l).map(([d, t]) => (X(d) > R - 48 || X(d) < L + 14 ? '' : `<text x="${X(d).toFixed(1)}" y="${B + 28}" text-anchor="middle">${t}</text>`)).join('')}<text x="${R}" y="${B + 28}" text-anchor="end">Today</text></g>
    ${lo < 75 && hi > 75 ? `<g class="td-goal"><line x1="${L}" x2="${R}" y1="${Y(75).toFixed(1)}" y2="${Y(75).toFixed(1)}"/><text x="${mid ? (L + R) / 2 : L + 8}" y="${(Y(75) - 8).toFixed(1)}">Healthy from 75</text></g>` : ''}
    <g mask="url(#tdm)"><path class="td-under" d="${path}L${R},${B}L${L},${B}Z" fill="url(#tdg)"/></g><path class="td-path halo wide" d="${path}" pathLength="1" stroke="url(#tdg)"/><path class="td-path halo" d="${path}" pathLength="1" stroke="url(#tdg)"/><path class="td-path" d="${path}" pathLength="1" stroke="url(#tdg)"/><g class="td-marks">${marks.map(mark).join('')}</g>
    <g class="td-ends"><circle class="was" cx="${L}" cy="${Y(l[0].s).toFixed(1)}" r="6"/><text x="${L + 14}" y="${(rose ? Math.max(...early) + 32 : Math.min(...early) - 18).toFixed(1)}">${r.was}</text><circle class="ping" cx="${R}" cy="${Y(end.s).toFixed(1)}" r="9" style="--c:var(--td-${healthLvl(r.now)})"/><circle class="now" cx="${R}" cy="${Y(end.s).toFixed(1)}" r="8" style="--c:var(--td-${healthLvl(r.now)})"/><text class="big" x="${R - 6}" y="${(Y(end.s) + (up ? -22 : 44)).toFixed(1)}" text-anchor="end">${r.now}</text></g></svg>`;
}
// How many were red, amber and green, then and now
function tdBands(r) {
  const words = { r: 'critical', a: 'need attention', g: 'healthy' }, n = r.same.length, count = (when, k) => r.same.filter((x) => healthLvl(x[when]) === k).length;
  const row = (when, t) => `<div class="td-band"><span>${t}</span><div role="img" aria-label="${t}: ${['g', 'a', 'r'].map((k) => `${count(when, k)} ${words[k]}`).join(', ')}">${['g', 'a', 'r'].map((k) => [k, count(when, k)]).filter((x) => x[1]).map(([k, m]) => `<i class="${k}" style="flex:${m} 1 0"><b>${m}</b>${m / n >= .24 ? ` ${words[k]}` : ''}</i>`).join('')}</div></div>`;
  return `<div class="td-bands">${row('was', r.late ? dayWords(r.from, { day: 'numeric', month: 'short' }) : TD.m === 12 ? 'A year ago' : `${TD.m} months ago`)}${row('now', 'Today')}</div>`;
}
/* Cases as glass tubes, one for each month: as tall as the number raised, and filled with green as far as they're closed.
   CAREFUL: every tube is measured against the same height, with the space for its number taken off first. The first version squashed only the tallest, so 13 looked shorter than 11 */
const tdTall = (n, top) => `calc((100% - 38px) * ${(n / top).toFixed(4)})`, tdMonthName = (x) => dayWords(x.to, { month: 'short' });
function tdTubes(c) {
  const top = Math.max(1, ...c.months.map((x) => x.raised)), w = (d) => dayWords(d, { day: 'numeric', month: 'short' }), says = (x) => `${w(x.from)} to ${w(x.to)}: ${x.raised} raised, ${x.done} closed`;
  return `<div class="td-tubes" role="img" aria-label="${c.months.map(says).join('. ')}">${c.months.map((x, i) => `<div style="--i:${i};--h:${tdTall(x.raised, top)}" title="${says(x)}"><div class="td-well"><b>${x.raised}</b><span class="td-tube">${x.done ? `<i class="g" style="height:${((100 * x.done) / x.raised).toFixed(1)}%"></i>` : ''}</span></div><small>${tdMonthName(x)}</small></div>`).join('')}</div>
    <p class="td-key"><span class="g"></span>Closed<span></span>Still open<em>Each bar is a month. The last one ends today.</em></p>`;
}
// A curve through every point that never goes past one, so the picture can't show a high or a low that didn't happen. p: [[x, y]], left to right
function tdSmooth(p) {
  const k = p.slice(1).map((b, i) => (b[1] - p[i][1]) / (b[0] - p[i][0])), t = p.map((_, i) => (i === 0 ? k[0] : i === p.length - 1 ? k[i - 1] : k[i - 1] * k[i] <= 0 ? 0 : (2 * k[i - 1] * k[i]) / (k[i - 1] + k[i]))), f = (...v) => v.map((x) => x.toFixed(1)).join(',');
  return `M${f(...p[0])}${p.slice(1).map((b, i) => { const a = p[i], h = (b[0] - a[0]) / 3; return `C${f(a[0] + h, a[1] + t[i] * h)} ${f(b[0] - h, b[1] - t[i + 1] * h)} ${f(...b)}`; }).join('')}`;
}
// The tide: the share we spotted first, rising like water, with a point in the middle of each month. Drawn at the size of the space it has (tdFit)
function tdWave(t, W = 960, H = 320) {
  const l = t.months, w = W / l.length, T = 74, most = Math.max(...l.map((x) => x.share)), top = Math.max(.1, Math.min(1, Math.ceil(most * 10.5) / 10)), X = (i) => w * (i + .5), Y = (s) => H - ((H - T) * s) / top, p = l.map((x, i) => [X(i), Y(x.share)]), path = tdSmooth([[0, p[0][1]], ...p, [W, p[p.length - 1][1]]]), step = top > .5 ? .2 : .1, grid = [];
  // A number moves left a little where the water climbs steeply, so the line never runs through it
  for (let s = step; s < top + .001; s += step) grid.push(`<line x1="0" x2="${W}" y1="${Y(s).toFixed(1)}" y2="${Y(s).toFixed(1)}"/>`);
  return `<svg class="td-wave" viewBox="0 0 ${W} ${H}" role="img" aria-label="${l.map((x) => `${tdMonthName(x)}: ${tdShare(x.us, x.us + x.them)}% spotted by us first`).join('. ')}"><defs><linearGradient id="tdw" x1="0" x2="0" y1="0" y2="1"><stop offset="0" style="stop-color:var(--pink);stop-opacity:.72"/><stop offset=".55" style="stop-color:var(--purple);stop-opacity:.42"/><stop offset="1" style="stop-color:var(--purple);stop-opacity:.1"/></linearGradient><linearGradient id="tds" x1="0" x2="1" y1="0" y2="0"><stop offset="0" style="stop-color:var(--purple)"/><stop offset="1" style="stop-color:var(--pink)"/></linearGradient></defs>
    <g class="td-grid">${grid.join('')}</g><g class="td-swell"><path d="${path}V${H}H0Z" fill="url(#tdw)"/><path class="top halo wide" d="${path}" stroke="url(#tds)"/><path class="top halo" d="${path}" stroke="url(#tds)"/><path class="top" d="${path}" stroke="url(#tds)"/></g>
    <g class="td-pts">${p.map(([x, y], i) => `<g style="--i:${i}" class="${i === l.length - 1 ? 'last' : ''}"><circle cx="${x.toFixed(1)}" cy="${y.toFixed(1)}" r="${i === l.length - 1 ? 9 : 6}"/><text x="${(x - (i < l.length - 1 && y - p[i + 1][1] > w * .35 ? 20 : 0)).toFixed(1)}" y="${(y - (i === l.length - 1 ? 24 : 18)).toFixed(1)}" text-anchor="middle">${l[i].us + l[i].them ? `${tdShare(l[i].us, l[i].us + l[i].them)}%` : ''}</text></g>`).join('')}</g></svg>`;
}
// The months of the period, each marked on its 1st, and today. Shared by the first slide and new customers. [how far along, out of 100, its name]. A month that has only just started would sit on top of Today, so it's left out
function tdMonths(d) {
  const from = dayNo(tdBack(d.today, TD.m)), span = dayNo(d.today) - from, l = [];
  for (let i = 1; i < span * .955; i++) { const x = dayOn(from + i); if (x.endsWith('-01')) l.push([(100 * i) / span, dayWords(x, { month: 'short' })]); }
  return [...l, [100, 'Today']];
}
const tdAxis = (d) => `<div class="td-axis"><i></i>${tdMonths(d).map(([x, t], i) => `<span style="left:${x.toFixed(2)}%;--i:${i}" class="${t === 'Today' ? 'now' : ''}">${t}</span>`).join('')}</div>`;

/* ============================================================ THE SLIDES */
// Every slide with a made-up number in it has to say so. real: nothing on this one is made up, even in the sample. over: the small words above the title, when it isn't about the period
const tdSays = () => !!(TD.d && TD.d.sample), tdMade = () => (tdSays() ? '<span class="td-sample">Sample data</span>' : '');
const tdHead = (title, extra = '', real = false, over = `Our ${tdLast()}`) => psHead((tdStep(TD_AT[TD.k]) || over) + tdWhose(TD_WHOSE[TD.k]) + (real ? '' : tdMade()), title, extra);
const tdNotes = (l) => { const t = l.filter(Boolean); return t.length ? `<div class="td-notes">${t.map((x) => `<p>${x}</p>`).join('')}</div>` : ''; };
// What it is on the left, how it got there on the right. tint: g or r
const tdSlide = (title, tint, left, right) => `${tdHead(title)}<div class="td-two"><section class="td-panel td-hero ${tint}">${left}</section><section class="td-panel td-show">${right}</section></div>`;
const tdSince = (r) => (r.late ? `ORBIT has scores from ${dayWords(r.from)}, so this starts there.` : ''), tdJoined = (r) => (r.joined ? `${plural(r.joined, 'customer')} joined since then, so they aren't counted here.` : '');

// The opening, with the period drawn under it. The only slide that shows while the numbers are being read. step 1: ORBIT's and SAMSync's logos join together. step 2: they pop open into the eye
function tdOpen(step) {
  if (step) return step === 1 ? tdJoin(tdOpen(0)) : tdEyeOpens(tdJoin('', true));
  const d = TD.d, day = (x, y) => dayWords(x, { day: 'numeric', month: 'long', ...(y ? { year: 'numeric' } : {}) }), from = d && tdPeriodOf(TD.m, d.today)[0], out = d ? tdOut(d) : [], n = out.reduce((t, x) => t + x.names.length, 0);
  return `<div class="td-open"><div class="eyebrow tc">Asset Intelligence Team Day${tdMade()}</div><h2 class="display">${E(TD_OPENING)}</h2><p>${TD.miss ? `ORBIT couldn't read the numbers. ${E(TD.miss)}` : d ? `SAM Technical, ${day(from, from.slice(0, 4) !== d.today.slice(0, 4))} to ${day(d.today, true)}` : 'Getting the numbers…'}</p>
    ${TD.miss ? '<button class="btn" data-tdagain="1">Try again</button>' : ''}${d ? tdAxis(d) : ''}${n ? `<div class="td-out"><button data-tdwhy="1" aria-expanded="false">${plural(n, 'slide')} left out for now</button><small hidden>${out.map((x) => `${x.names.length > 1 ? `${x.names.slice(0, -1).join(', ')} and ${x.names[x.names.length - 1]}` : x.names[0]}, because ${x.why}`).map((x) => x[0].toUpperCase() + x.slice(1) + '.').join(' ')}</small></div>` : ''}</div>`;
}
// How it works: one problem, red when it's spotted and green when it's proven gone, going past the four things we do. o or s: whose part it is
const TD_STEPS = [['Spot', 'M11 4a7 7 0 1 0 0 14 7 7 0 0 0 0-14M20.5 20.5 16 16', 'It reads the platform and finds the problem.', 'o'], ['Raise', 'M6 21V4h12l-2.5 4.5L18 13H6', 'We raise the case. Nobody has to ask us.', 'o'],
  ['Fix', 'M14.5 6.5a4 4 0 0 1 5-3l-2.5 2.5 1 2 2 1L22.5 6.5a4 4 0 0 1-5.5 4.6L8.6 19.5a2.3 2.3 0 0 1-3.2-3.2L13.8 8a4 4 0 0 1 .7-1.5', 'It has the people, the project and the history.', 's'], ['Check', 'M4.5 12.5 10 18 20 6.5', 'The next reading proves it has gone.', 'o']];
const tdHow = () => `${tdHead('How a problem goes away', '', true, 'SAM Technical')}<div class="td-how"><div class="td-track"><i></i><span><b><i></i></b></span></div><ol>${TD_STEPS.map(([t, art, say, k], i) => `<li style="--i:${i}"><span class="td-stop"><svg viewBox="0 0 24 24" aria-hidden="true"><path d="${art}"/></svg></span><b class="display">${t}</b>${tdWhose(k)}<p>${say}</p></li>`).join('')}</ol></div>`;
// Found before they noticed: the slide the whole story is about. gone: how many of ORBIT's cases are proven gone, when no other slide says it
const tdFirstUs = (f, gone) => `${tdHead('Found before they noticed')}<div class="td-pair">${tdBig(f.us, 'problems we spotted before the customer did.', `${tdShare(f.us, f.all)}% of the ${f.all.toLocaleString('en-GB')} cases ORBIT raised.${gone ? ` ${gone.toLocaleString('en-GB')} already proven gone.` : ''}`, 'orbit')}<div class="td-field">${tdLights(f)}</div></div>`;
// Raised by ORBIT, closed, and proven gone, each measured against the first
function tdFlow(c) {
  const wait = c.shut - c.done - c.still, row = ([v, t, say, k], i) => `<li style="--i:${i}" class="${k}"><b class="display">${tdN(v)}</b><div><span>${t}<small>${say}</small></span><i style="--w:${((100 * v) / Math.max(1, c.raised)).toFixed(1)}%"></i></div></li>`;
  return `${tdHead('Raised by ORBIT. Proven gone.')}<ol class="td-flow">${[[c.raised, 'Raised', 'by SAM Technical, from ORBIT', 'up'], [c.shut, 'Closed', '', 'shut'], [c.done, 'Proven gone', 'the next reading shows it', 'g']].map(row).join('')}</ol>
    ${tdNotes([[c.half != null && (c.half ? `Half were closed within ${plural(c.half, 'day')}` : 'Half were closed the same day'), c.open && `${c.open} still open`, wait > 0 && `${wait} waiting for the next reading`, c.still && `${c.still} closed but still there`].filter(Boolean).join(' · ')])}`;
}
// What we've been fixing: the kinds of problem ORBIT found, and how far through them we are
function tdFixes(p) {
  const top = Math.max(1, ...p.list.map((x) => x.found)), name = (k) => (TD_KINDS[k] || ['Other problems'])[0];
  return `${tdHead("What we've been fixing")}<div class="td-pair wide">${tdBig(p.gone, `${p.gone === 1 ? 'problem' : 'problems'} found, and now gone.`, `Out of ${p.found.toLocaleString('en-GB')} ORBIT found.`, 'g')}<ol class="td-panel td-kinds">${p.list.map((x, i) => `<li style="--i:${i}"><span>${name(x.k)}</span><em><b>${x.gone}</b> of ${x.found}</em><div><u style="width:${((100 * x.found) / top).toFixed(1)}%">${x.gone ? `<i class="fill g" style="width:${((100 * x.gone) / x.found).toFixed(1)}%"></i>` : ''}</u></div></li>`).join('')}</ol></div>`;
}
// The tide: month by month, cases customers told us about against the ones we spotted first
function tdTurn(t) {
  const up = t.was != null && t.now > t.was, row = (k, pick) => `<div class="${k}">${t.months.map((x) => `<b>${pick(x)}</b>`).join('')}</div>`;
  return `${tdHead(up ? 'The tide is turning' : 'Who spots it first', `<p class="td-count orbit"><b class="display">${tdN(t.now || 0)}<small>%</small></b><span>of the last month's cases,<br>we spotted first.${up ? ` It was ${t.was}%.` : ''}</span></p>`)}
    <section class="td-panel td-tide" style="--m:${t.months.length}"><div class="td-plot" data-plot="tide">${tdWave(t)}</div><div class="td-table">${row('when', tdMonthName)}${row('us', (x) => x.us)}${row('them', (x) => x.them)}<p class="td-key"><span class="us"></span>We spotted it first<span class="them"></span>The customer told us<em>How many cases, each month.</em></p></div></section>`;
}
// Customers' own cases: raised and closed side by side, the share closed as a ring, and a tube for each month
const tdHalf = (c) => (c.half == null ? '' : c.half ? `Half of them were closed within ${plural(c.half, 'day')}.` : 'Half of them were closed the same day.');
const tdCust = (c) => { const v = tdShare(c.done, c.raised); return tdSlide('When customers need us', '', `<div class="td-kpis"><div><span>Raised</span><b class="display">${tdN(c.raised)}</b></div><div class="g"><span>Closed</span><b class="display">${tdN(c.done)}</b></div></div>${tdDial(v, 'g', `<b class="display">${tdN(v)}<small>%</small></b><span>closed</span>`)}${tdNotes([tdHalf(c), c.open ? `${c.open} still open.` : 'None left open.'])}`, tdTubes(c)); };
// Customers getting healthier: how many improved, by how much, and their average on the way
function tdHealth(r) {
  const same = r.same.length - r.up - r.down;
  return tdSlide(r.by > 0 && r.up > r.down ? 'Our customers are getting healthier' : "Our customers' technical health", tdWay(r.by), `${tdPieces(r, `<b class="display">${tdN(r.up)}</b><span>of ${r.same.length} improved</span>`)}<p class="td-change ${tdWay(r.by)}"><b class="display">${r.by ? tdBy(r.by) : 'No change'}</b>${r.by ? `<span>${Math.abs(r.by) === 1 ? 'point' : 'points'} ${r.by > 0 ? 'healthier' : 'lower'}<br>than ${r.late ? 'it was then' : tdAgo()}</span>` : ''}</p>
    ${tdNotes([`The average score of the same ${plural(r.same.length, 'customer')}, then and now.`, [same && `${same} stayed the same`, r.down && `${r.down} went down`].filter(Boolean).join(' and ') + (same || r.down ? '.' : ''), tdJoined(r), tdSince(r)])}`, `<div class="td-plot" data-plot="health">${tdLine(r)}</div>${tdBands(r)}`);
}
// One customer's story: the biggest turnaround, with what was put right along the way
const tdOne = (r) => tdSlide(`${PR.anon ? 'One customer' : prWho(r.n)}: the turnaround`, 'g', `${tdDial(r.now, healthLvl(r.now), `<b class="display">${tdN(r.now, r.was)}</b><span>was ${r.was}</span>`, r.was)}<p class="td-change g"><b class="display">${tdBy(r.by)}</b><span>points in<br>${plural(Math.max(1, Math.round((dayNo(TD.d.today) - dayNo(r.from)) / 30.4)), 'month')}</span></p>${tdNotes([r.found ? `ORBIT found ${plural(r.found, 'problem')}. ${r.gone === r.found ? (r.found === 1 ? "It's gone" : "They've all gone") : `${r.gone} ${r.gone === 1 ? 'has' : 'have'} gone`}.` : ''])}`, `<div class="td-plot" data-plot="story">${tdLine(r)}</div>`);
/* New customers, on a line from the start of the period to today, and the implementation each of them started with. Each has a light on the day it started, and a card above or below that moves aside if there isn't room.
   With names hidden, a project's name could still give the customer away, so it shows the kind of work */
// What the number counts. It only says completed when every one of them is
const tdImps = (l) => `new ${l.length === 1 ? 'implementation' : 'implementations'}${l.length && l.every((x) => x.done) ? ' completed' : ''}`;
const TD_CARD = 23;   // how wide a card is, out of 100. KEEP IN STEP: .td-ren in team-day.css
// Where the middle of each card goes, as near its own day as there's room for. at: the days, out of 100, in order
function tdRoom(at) {
  const half = TD_CARD / 2, gap = TD_CARD + 1.2, x = at.map((v) => Math.min(100 - half, Math.max(half, v)));
  for (let i = 1; i < x.length; i++) x[i] = Math.max(x[i], x[i - 1] + gap);
  if (x.length && x[x.length - 1] > 100 - half) { x[x.length - 1] = 100 - half; for (let i = x.length - 2; i >= 0; i--) x[i] = Math.min(x[i], x[i + 1] - gap); }
  return x;
}
function tdFirst(l, d) {
  const going = l.filter((x) => !x.done).length, from = dayNo(tdBack(d.today, TD.m)), span = dayNo(d.today) - from, show = l.slice(0, 8).reverse().map((x, i) => ({ ...x, i, at: (100 * (dayNo(x.on) - from)) / span, up: i % 2 === 0 }));
  [true, false].forEach((up) => { const lane = show.filter((x) => x.up === up); tdRoom(lane.map((x) => x.at)).forEach((v, i) => { lane[i].x = v; }); });
  const card = (x) => `<li class="td-panel td-ren ${x.up ? 'above' : 'below'}" style="left:${x.x.toFixed(2)}%;--i:${x.i}"><small>${dayWords(x.on, { day: 'numeric', month: 'long' })}</small><b>${prWho(x.n)}</b><span>${E((PR.anon ? x.kind : x.what) || 'Implementation')}${x.who ? ` with ${E(x.who)}` : ''}</span><span class="pill ${x.done ? 'g' : 'a'}">${x.done ? 'Up and running' : 'Being set up'}</span></li>`;
  const stem = (x) => { const y = x.up ? 36 : 64, m = x.up ? 42 : 58; return `<path style="--i:${x.i}" class="${x.done ? 'g' : 'a'}" pathLength="1" d="M${x.at.toFixed(2)},50C${x.at.toFixed(2)},${m} ${x.x.toFixed(2)},${m} ${x.x.toFixed(2)},${y}"/>`; };
  return `${tdHead('New customers on board', `<p class="td-count g"><b class="display">${tdN(l.length)}</b><span>${tdImps(l).replace(/^new (\S+) /, 'new $1<br>')}</span></p>`)}
    <div class="td-time">${tdAxis(d)}<svg viewBox="0 0 100 100" preserveAspectRatio="none" aria-hidden="true">${show.map(stem).join('')}</svg>${show.map((x) => `<i class="td-pin ${x.done ? 'g' : 'a'}" style="left:${x.at.toFixed(2)}%;--i:${x.i}"></i>`).join('')}<ol>${show.map(card).join('')}</ol></div>
    ${tdNotes([going ? `${l.length > going ? `${l.length - going} completed, ` : ''}${going} being set up now.` : '', l.length > 8 ? `The newest 8 are shown. ${l.length - 8} more started earlier.` : '', d.undated ? `${plural(d.undated, 'customer')} left out, because ${d.undated === 1 ? "their implementation hasn't" : "their implementations haven't"} got a booked date in Sync.` : ''])}`;
}
/* What we've built: every tool on the left, its light running into one picture of a customer on the right. Sync isn't on the left: it's one of the two we built. Real everywhere, so it never says Sample data.
   Each light follows its line exactly: it goes across at a steady speed (.go) while it moves up or down on the same curve the line is drawn with (.dy). KEEP IN STEP: the C in the path and tddown in team-day.css.
   SPEED: only transform and opacity move */
function tdMadeIt(b) {
  const all = P_SRC.filter((s) => s[0] !== 'samsync'), n = all.length, at = (i) => (100 * (i + .5)) / n, on = (s) => !s[4], lit = all.filter(on);
  const wire = (s, i) => `<path class="${on(s) ? '' : 'soon'}" style="--c:${s[3]};--i:${i}" d="M0,${at(i).toFixed(2)}C50,${at(i).toFixed(2)} 50,50 100,50"/>`;
  const light = (s, i) => (on(s) ? `<span class="go" style="--c:${s[3]};--at:${((lit.indexOf(s) * 3.4) / lit.length).toFixed(2)}s"><span class="dy" style="--y:${(at(i) - 50).toFixed(2)}%"><i></i></span></span>` : '');
  return `${tdHead(`${E(TD_BUILT)}<em>${E(TD_BUILT_FOR)}</em>`, b.n ? `<p class="td-count orbit"><b class="display">${tdN(b.n)}</b><span>${b.n === 1 ? 'improvement' : 'improvements'} to ORBIT${b.since ? `<br>since ${dayWords(b.since, { day: 'numeric', month: 'long' })}` : ''}</span></p>` : '', true, "What we've built")}
    <div class="td-one"><ul class="td-tools">${all.map((s, i) => `<li class="${on(s) ? '' : 'soon'}" style="--c:${s[3]};--i:${i}"><b>${E(s[1])}</b>${on(s) ? '' : '<small>Coming</small>'}</li>`).join('')}</ul>
      <div class="td-wires" aria-hidden="true"><svg viewBox="0 0 100 100" preserveAspectRatio="none">${all.map(wire).join('')}</svg>${all.map(light).join('')}</div>
      <section class="td-panel orbit td-see" style="--i:5"><h3>${tdDuo()}</h3><ol>${TD_SEE.map(([w, say, k], i) => `<li style="--i:${i}">${tdMark(k)}<b>${E(w)}</b><span>${E(say)}</span></li>`).join('')}</ol></section></div>`;
}
// The time it gives back. n: how many customers ORBIT checks today, which is why it says Sample data when they're made up
function tdMornings(n) {
  const year = Math.round((TD_HOURS * 252) / 100) * 100, days = Math.floor((TD_HOURS * 252) / 80) * 10, h = TD_HOURS === 1 ? 'hour' : 'hours';
  const l = [[`${TD_HOURS * 5} hours back, every week`, "Five mornings that don't start with checks."], [`About ${year} hours a year`, `That's more than ${days} working days.`], [`${n} customers, already checked`, 'Before the day starts. We only open the ones that need us.'], ['Every case, already written', 'No more gathering it all by hand. We check it and raise it.']];
  return `${tdHead(`${TD_WORDS[TD_HOURS] || TD_HOURS} ${h} back. Every morning.`, '', false, 'What it gives us')}<div class="td-pair wide">${tdBig(TD_HOURS, `${h} of checks, every single morning.`, 'That was before ORBIT, and that was SAM Technical alone.', 'orbit')}
    <section class="td-panel orbit td-see alone" style="--i:3"><h3>${wm()}<span>has already done it.</span></h3><ol>${l.map(([w, say], i) => `<li style="--i:${i}"><b>${E(w)}</b><span>${E(say)}</span></li>`).join('')}</ol></section></div>`;
}
// What's new: a panel for each page
const tdNew6 = () => `${tdHead("What's new in ORBIT", '', true, "What we've built")}<ol class="td-new">${TD_NEW.map(([k, t, say], i) => `<li class="td-panel orbit" style="--i:${i}">${tdMark(k)}<b class="display">${E(t)}</b><span>${E(say)}</span></li>`).join('')}</ol>`;
// A short list, one line each: what's coming next, and what else the team has been doing
const tdPlans = (title, l) => `${tdHead(title, '', true, 'SAM Technical')}<ol class="td-list lines">${l.map(([t, say], i) => `<li style="--i:${i}"><b>${E(t)}</b><span>${E(say)}</span></li>`).join('')}</ol>`;
const TD_IMPROVED = 'improvements we built into ORBIT';
// The finish: the four numbers to go home with, each with whose it is. Clicking one goes back to its slide
function tdAll(s, deck) {
  const n = (v) => ({ v: tdN(v), d: v.toLocaleString('en-GB').length }), by = s.health && { v: tdBy(s.health.by), d: String(Math.abs(s.health.by)).length + 1, sign: s.health.by !== 0 };   // sign: it starts with a + or −
  const l = [['td-found td-tide', () => n(s.found.us), 'problems we spotted before the customer did', 'orbit', 'o'], ['td-cust', () => n(s.cust.done), "customers' cases closed, all in Sync", 'g', 's'], ['td-health', () => by, "points on our customers' average health", s.health && tdWay(s.health.by), 'o'], ['td-back', () => n(TD_HOURS), `${TD_HOURS === 1 ? 'hour' : 'hours'} of checks we get back every morning`, 'orbit', 'o'],
    ['td-orbit', () => n(s.orbit.done), 'of the cases ORBIT raised, proven gone', 'g', 'o'], ['td-built', () => n(s.built.n), TD_IMPROVED, 'orbit', 'o'], ['td-first', () => n(s.first.length), tdImps(s.first), '', 'b']]
    .map(([k, ...x]) => [deck.findIndex((y) => k.split(' ').includes(y.k)), ...x]).filter((x) => x[0] >= 0 && (x[2] !== TD_IMPROVED || s.built.n)).slice(0, 4);
  return `${tdHead(E(TD_ENDING), tdDuo())}<div class="td-all n${l.length}">${l.map(([at, big, words, cls, k], i) => { const b = big(); return `<button class="td-panel td-sum ${cls || ''}" style="--i:${i}" data-prgo="${at}">${tdMark(k)}<b class="display${b.sign ? ' by' : ''}" style="--d:${b.d}">${b.v}</b><em>${words}</em></button>`; }).join('')}</div>`;
}

/* ============================================================ THE DECK, AND MOVING THROUGH IT */
// Every number for the period they've picked
function tdSums(d) {
  const t = d.today, m = TD.m, health = tdScores(d.health, m, t);
  return { health, found: tdFound(d.orbit, m, t), orbit: tdCases(d.orbit, m, t), kinds: tdKinds(d.problems, m, t), tide: tdTide(d.cust, d.orbit, m, t), cust: tdCases(d.cust, m, t), story: tdStory(d.health, d.problems, health, m, t), first: tdNew(d.first, m, t), built: tdBuilt(m, t) };
}
/* Every slide there could be, in the order of the story being told (TD_STORY): [its look, its name along the bottom, what it's called when it's left out, why it's left out ('' when it's in), the slide].
   Whether there's enough to be fair depends on the period, so this is worked out again when that changes. Average engagement isn't here (23 Dec 2026): ORBIT doesn't measure it yet, and it isn't part of this story */
function tdPlan(d) {
  const s = tdSums(d), h = s.health, few = (n) => (n >= TD_FEW ? '' : n ? `there ${n === 1 ? 'is' : 'are'} only ${n} in this period` : 'there are none in this period'), orbit = d.why.orbit || few(s.orbit.raised), cust = d.why.cust || few(s.cust.raised);
  const found = orbit || (s.found.us >= TD_FEW ? '' : s.found.us ? `only ${s.found.us} ${s.found.us === 1 ? 'is' : 'are'} marked as spotted by us first` : 'none are marked as spotted by us first');
  const first = d.why.first || (s.first.length ? '' : 'there are none in this period');
  const health = d.why.health || (!h || h.same.length < TD_FEW ? `only ${plural(h ? h.same.length : d.health.length, 'customer')} ${(h ? h.same.length : d.health.length) === 1 ? 'has' : 'have'} enough scores to compare` : dayNo(d.today) - dayNo(h.from) < TD_DAYS ? `ORBIT only has scores from ${dayWords(h.from)}` : '');
  const all = [['td-how', 'How it works', '', '', tdHow], ['td-path', 'The journey', '', '', tdJourney],
    ['td-found', 'Found first', 'who spotted it first', found, () => tdFirstUs(s.found, TD_STORY.includes('td-orbit') ? 0 : s.orbit.done)], ['td-orbit', 'Raised and gone', 'cases ORBIT raised', orbit, () => tdFlow(s.orbit)], ['td-kinds', 'What we fixed', 'problems ORBIT found', d.why.problems || few(s.kinds.found), () => tdFixes(s.kinds)],
    ['td-tide', 'The tide', 'the turning tide', found || cust, () => tdTurn(s.tide)], ['td-cust', "Customers' cases", "customers' cases", cust, () => tdCust(s.cust)], ['td-health', 'Healthier', 'customer health', health, () => tdHealth(h)], ['td-story', 'One story', "one customer's turnaround", health || (s.story ? '' : "nobody's score has gone up by 5 or more"), () => tdOne(s.story)],
    ['td-first', 'Implementations', 'new implementations', first, () => tdFirst(s.first, d)],
    ['td-built', "What we've built", '', '', () => tdMadeIt(s.built)], ['td-new', "What's new", '', '', tdNew6],
    // Only true once ORBIT really does the checks, so it waits for enough customers to have a score
    ['td-back', 'Time back', 'the time we get back every morning', d.health.length >= TD_FEW ? '' : d.health.length ? `ORBIT only checks ${plural(d.health.length, 'customer')} so far` : "ORBIT isn't checking any customers yet", () => tdMornings(d.health.length)], ['td-next', "What's next", '', '', () => (TD_NEXT.length ? tdPlans("What's coming next", TD_NEXT) : '')]];
  all.push(...TD_MORE.map((f) => f(d, s)));
  const l = TD_STORY.map((k) => all.find((x) => x[0] === k)).filter((x) => x).filter((x) => x[0] !== 'td-next' || TD_NEXT.length);
  if (TD_TEAM.length) l.splice(l.length - (TD_NEXT.length ? 1 : 0), 0, ['td-team', 'The team', '', '', () => tdPlans("What else we've been doing", TD_TEAM)]); return l;
}
// What was left out, together when it's for the same reason: [{ why, names }]
function tdOut(d) { const by = new Map(); tdPlan(d).filter((x) => x[3]).forEach(([, , name, why]) => by.set(why, (by.get(why) || []).concat(name))); return [...by].map(([why, names]) => ({ why, names })); }
function tdDeck() {
  const slide = (k, t, html, steps = 1) => ({ k, t, steps, html: (step) => { TD.k = k; return html(step); } }), open = slide('td-open', 'Start', tdOpen, TD.d ? 3 : 1); if (!TD.d) return [open];
  const deck = [open, ...tdPlan(TD.d).filter((x) => !x[3]).map(([k, t, , , html, steps]) => slide(k, t, (step) => html(step), steps || 1))], end = deck.some((x) => ['td-found', 'td-tide', 'td-orbit', 'td-health', 'td-cust', 'td-first', 'td-built', 'td-back'].includes(x.k));
  if (end) deck.push(slide('td-all', 'The finish', () => tdAll(tdSums(TD.d), deck))); return deck;
}
// Another period: the same slide, or the nearest one before it when that one has too little in the new period
function tdPick(m) {
  const before = PR.deck.slice(0, PR.i + 1).map((x) => x.k).reverse(); TD.m = m; PR.deck = tdDeck(); PR.i = Math.max(0, PR.deck.findIndex((x) => x.k === before.find((k) => PR.deck.some((y) => y.k === k)))); if (PR.deck[PR.i].k !== before[0]) PR.step = 0;
}
// What Present's frame has that's only for Team Day: the period at the top, how far through they are, and the two buttons that change the slide
const tdPeriod = () => `<div class="seg td-for" role="group" aria-label="Period">${TD_FOR.map(([m, t]) => `<button data-tdfor="${m}" aria-pressed="${m === TD.m}" class="${m === TD.m ? 'on' : ''}">${t}</button>`).join('')}</div>`;
const tdFoot = () => '<nav class="td-steps" id="tdnav" aria-label="Slides"></nav><span class="pr-n" id="prn"></span><button class="btn q td-go" data-tdback="1">Back</button><button class="btn td-go" data-tdnext="1">Next</button>';
/* The light behind ORBIT (shared/light.js) comes along behind the slides: the team's colours, ORBIT's own for what ORBIT found, SAMSync's for what it has a part in, green for what got better. Its folds turn a little with every slide, in the shape and at the speed an admin picked for the team (pages/team-colours.js).
   Full screen only shows what's inside Present, so the light itself moves in there, and back again when it closes */
const TD_GREEN = ['td-kinds', 'td-health', 'td-story'], TD_OURS = ['td-found', 'td-orbit', 'td-tide', 'td-built', 'td-new', 'td-back'], TD_THEIRS = ['td-path', 'td-first', 'td-cust'];
const tdMood = () => { if (!PR.day) return prMood(); const T = teamOf('tech'), k = (PR.deck[PR.i] || {}).k, [a, b] = TD_GREEN.includes(k) ? LIGHT_HEALTH.g : TD_OURS.includes(k) ? [LIGHT.a, LIGHT.b] : TD_THEIRS.includes(k) ? ['#7d4dff', '#e052b3'] : [T.c, T.c2]; return { a, b, k: k === 'td-open' || k === 'td-all' ? .9 : k === 'td-found' ? .78 : .62, sh: .5 + PR.i * .42, fr: LIGHT_SHAPES[T.fl][1], mv: LIGHT_MOVES[T.sp][1] }; };
function tdLight(on) { const w = on ? document.getElementById('present') : document.body; document.body.classList.toggle('td-on', on); if (lightGL && w && lightCV.parentNode !== w) w.prepend(lightCV); setLight(); }
// Draws a line or the tide at the size of the space it has, so its words and its line are never stretched. quiet: without drawing it in again, when only the window changed
function tdFit(quiet) {
  const box = PR.open && PR.day && TD.d && document.querySelector('#prstage [data-plot]'); if (!box || !box.clientWidth) return;
  const k = box.dataset.plot; box.innerHTML = (k === 'tide' ? tdWave : tdLine)(tdSums(TD.d)[k], box.clientWidth, Math.max(180, box.clientHeight)); if (quiet) box.classList.add('still');
}
window.addEventListener('resize', () => tdFit(true));
// After every slide: which buttons can be pressed, which part they're on, and the light. dir: 1 forwards, -1 back, 0 the same slide again. Called from prDraw
function tdDrawn(dir) {
  const w = document.getElementById('present'), nav = document.getElementById('tdnav'), sub = w.querySelector('.pr-t small'), [back, next] = ['[data-tdback]', '[data-tdnext]'].map((x) => w.querySelector(x)), at = document.activeElement, has = PR.deck.map((s) => s.k).join();
  if (nav.dataset.has !== has) { nav.dataset.has = has; nav.innerHTML = PR.deck.length > 1 ? PR.deck.map((s, i) => `<button data-prgo="${i}" title="${E(s.t)}" class="${i === PR.i ? 'on' : ''}">${s.t}</button>`).join('') : ''; }
  [...nav.children].forEach((b, i) => { b.classList.toggle('done', i < PR.i); if (i === PR.i) b.setAttribute('aria-current', 'step'); else b.removeAttribute('aria-current'); });
  sub.textContent = `Team Day${tdSays() ? ' · sample data' : ''}`; back.disabled = !PR.i && !PR.step; next.disabled = PR.i === PR.deck.length - 1 && PR.step === PR.deck[PR.i].steps - 1;
  if (!dir) w.querySelector('.tdj')?.classList.add('still');   // the same slide again, so the logos don't come in twice
  if (at === w || at.disabled) (next.disabled ? (back.disabled ? w : back) : next).focus();   // Enter and Space keep working when the button they were on can't be pressed any more
  tdFit(); tdLight(true); if (dir && TD.d) { const r = (dir > 0 ? next : back).getBoundingClientRect(); lightRipple(r.left + r.width / 2, r.top); }
}
async function tdLoad() {
  const n = ++TD.n; TD.d = null; TD.miss = ''; const r = await api({ op: 'teamday' }); if (n !== TD.n || !PR.open || !PR.day) return;   // closed, or opened again, while it was on its way
  if (r.ok) TD.d = tdRead(r); else TD.miss = r.error || 'Try again in a moment.';
  PR.deck = tdDeck(); prDraw(0);
}
document.addEventListener('click', (e) => {
  const t = e.target; if (!PR.open || !PR.day || !t.closest) return;
  const p = t.closest('[data-tdfor]'); if (p) { document.querySelectorAll('[data-tdfor]').forEach((b) => { const on = b === p; b.classList.toggle('on', on); b.setAttribute('aria-pressed', on); }); tdPick(+p.dataset.tdfor); prDraw(0); return; }
  const y = t.closest('[data-tdwhy]'); if (y) { const say = y.nextElementSibling; say.hidden = !say.hidden; y.setAttribute('aria-expanded', !say.hidden); return; }
  if (t.closest('[data-tdnext]')) prNext(); else if (t.closest('[data-tdback]')) prPrev(); else if (t.closest('[data-tdagain]')) { tdLoad(); prDraw(0); }
});
