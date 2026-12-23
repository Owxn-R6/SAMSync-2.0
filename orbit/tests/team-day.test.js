// Checks Team Day's sums and slides (web/northstar/teams/sam-technical/team-day.js) with a stand-in for the page. build.ps1 runs it: node tests/team-day.test.js
const assert = require('assert'), fs = require('fs'), path = require('path'), vm = require('vm');

const web = path.join(__dirname, '..', 'web', 'northstar'), E = (s) => String(s).replace(/[&<>"]/g, (c) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;' }[c])), lvl = (s) => (s >= 75 ? 'g' : s >= 50 ? 'a' : 'r');
const names = ['Litware Inc', 'Northwind Traders', 'Contoso Ltd', 'Wide World Importers', 'Proseware', 'Tailspin Toys', 'Fabrikam Inc', 'Woodgrove Bank', 'Adventure Works'], scores = [26, 66, 72, 74, 86, 86, 87, 94, 99];
const demo = names.map((name, i) => ({ name, score: scores[i], samplePast: true, past: { week: scores[i] - 2, month: scores[i] - 5 } }));
const page = {
  E, console, DAY: 864e5, S: {}, PR: { deck: [], anon: false }, SAMFEED: null, BESIDE_SAMSYNC: false, TH: { base: demo, customers: [demo[2]] }, custView: () => ({ hist: [] }), document: { addEventListener() {} }, few: (l) => l, raisedFor: () => [], SC: {},
  find: (n) => page.TH.customers.concat(page.TH.base).filter((x) => x.name === n).map((th) => ({ n, th, plats: ['Snow Atlas'] }))[0], healthLvl: lvl, col: (k) => `var(--${k})`, plural: (n, w) => `${n} ${w}${n === 1 ? '' : 's'}`, pill: (v) => `<span class="pill">${v}</span>`,
  psHead: (a, b, more = '') => `<header>${a}<h2>${b}</h2>${more}</header>`, arc: (mid, r, k, v) => `<g class="${k}" data-v="${v}"></g>`, window: { addEventListener() {} }, prWho: (n) => (page.PR.anon ? 'Customer A' : E(n)), prEngPlat: () => 'Snow Atlas', engOf: () => ({ score: 71 }), engPast: () => ({ week: 70, month: 66 }),
};
vm.createContext(page);
for (const f of ['pages/customer/trail.js', 'teams/sam-technical/team-day.js']) vm.runInContext(fs.readFileSync(path.join(web, f), 'utf8'), page, { filename: f });
const run = (code, more) => { Object.assign(page, more); return JSON.parse(JSON.stringify(vm.runInContext(code, page) ?? null)); }, today = '2026-12-22', eq = assert.deepStrictEqual;
const sums = (list, m, t = today) => run('tdScores(l0, m0, t0)', { l0: list, m0: m, t0: t }), cases = (rows, m, t = today) => run('tdCases(l0, m0, t0)', { l0: rows, m0: m, t0: t }), who = (n, ...days) => ({ n, days: days.map(([d, s]) => ({ d, s })) });

/* ---------- the period ---------- */
eq([3, 6, 9, 12].map((m) => run('tdBack(t0, m0)', { t0: today, m0: m })), ['2026-09-22', '2026-06-22', '2026-03-22', '2025-12-22'], 'back by whole months, over a new year too');
eq([['2027-03-31', 1], ['2028-03-31', 1], ['2027-08-31', 6], ['2027-01-31', 12], ['2027-05-31', 0]].map(([t, m]) => run('tdBack(t0, m0)', { t0: t, m0: m })), ['2027-02-28', '2028-02-29', '2027-02-28', '2026-01-31', '2027-05-31'], 'the 31st becomes the last day of a shorter month');

/* ---------- how scores moved ---------- */
{
  const r = sums([who('Up', ['2026-01-10', 40], ['2026-08-01', 60]), who('Down', ['2026-01-10', 90], ['2026-10-01', 80]), who('Same', ['2026-06-22', 70]), who('New', ['2026-09-01', 5], ['2026-12-01', 99])], 6);
  eq([r.up, r.down, r.joined, r.late, r.from], [1, 1, 1, false, '2026-06-22'], 'each customer counted once, and whoever joined later not at all');
  eq(r.same.map((x) => [x.n, x.was, x.now, x.by]), [['Up', 40, 60, 20], ['Same', 70, 70, 0], ['Down', 90, 80, -10]], 'biggest rise first');
  eq([r.was, r.now, r.by], [67, 70, 3], 'the average is of the same customers then and now, so a new one with a low or a high score never moves it');
  eq([r.line[0].d, r.line[r.line.length - 1].d], ['2026-06-22', today], 'the line starts and ends with the period'); assert(r.line.every((p, i) => !i || p.d > r.line[i - 1].d), 'and only goes forwards');
}
{ // ORBIT's scores don't go back that far: it starts at the first day it can, and says so
  const l = [who('A', ['2026-12-15', 50], ['2026-12-20', 60]), who('B', ['2026-12-15', 70]), who('C', ['2026-12-18', 70])], r = sums(l, 6);
  eq([r.late, r.from, r.same.length, r.joined], [true, '2026-12-15', 2, 1], 'from the first day half of them had a score');
  assert.strictEqual(sums([who('A', [today, 50])], 6), null, 'nothing to compare on the first day'); assert.strictEqual(sums([], 6), null); assert.strictEqual(sums([who('A')], 6), null, 'nor with no scores at all');
  // One old customer isn't a trend for the whole team
  eq([sums([who('Old', ['2025-12-01', 50]), ...['B', 'C', 'D', 'E'].map((n) => who(n, ['2026-11-01', 60]))], 12)].map((x) => [x.from, x.same.length]), [['2026-11-01', 5]]);
}

/* ---------- cases ---------- */
{
  const rows = [{ o: '2026-06-22', e: '2026-06-23', ok: true }, { o: '2026-06-23', e: '2026-06-23', ok: true }, { o: '2026-07-22', e: '2026-07-26', ok: true }, { o: '2026-07-23', e: '', ok: false }, { o: today, e: '', ok: false }, { o: '2026-10-01', e: '2026-10-11', ok: true }, { o: '2026-11-01', e: '2026-11-02', ok: false }], c = cases(rows, 6);
  eq([c.raised, c.fixed, c.open, c.half, c.months.length], [6, 3, 2, 4, 6], 'only cases raised in the period, and fixed out of those. Closed without being fixed is neither fixed nor open');
  eq(c.months.map((x) => [x.raised, x.fixed]), [[2, 2], [1, 0], [0, 0], [1, 1], [1, 0], [1, 0]], 'each in one month only');
  eq([c.months[0].from, c.months[0].to, c.months[5].to], ['2026-06-23', '2026-07-22', today]);
  for (const t of ['2026-12-31', '2027-03-31', '2027-02-28', '2028-02-29', '2027-08-30']) for (const m of [3, 6, 9, 12]) { // every day in the period lands in exactly one bar, whatever today is
    const l = Array.from({ length: 366 }, (_, i) => ({ o: run('dayOn(dayNo(t0) - n0)', { t0: t, n0: i }), e: '', ok: false })), k = cases(l, m, t); assert.strictEqual(k.months.reduce((n, x) => n + x.raised, 0), k.raised, `${m} months to ${t}`); assert(k.months.every((x) => x.raised >= 28 && x.raised <= 31), `${m} months to ${t}: every bar is a month`);
  }
  assert.strictEqual(cases([], 6).half, null, 'no cases, no "half of them"');
}
eq(run('tdNew(l0, 6, t0)', { l0: [{ n: 'B', on: '2026-06-22' }, { n: 'A', on: '2026-06-23' }, { n: 'C', on: today }, { n: 'D', on: '2027-01-05' }], t0: today }).map((x) => x.n), ['C', 'A'], "new in the period, newest first, and not somebody booked for next month");

/* ---------- which slides there are ---------- */
const read = (r, more) => { Object.assign(page, more); run('TD.d = tdRead(r0), TD.miss = "", 1', { r0: r }); return run('PR.deck = tdDeck(), PR.deck.map((s) => s.k)'); }, now = run('ukDate.format(new Date())'), ago = (n) => run('dayOn(dayNo(t0) - n0)', { t0: now, n0: n });
const all = ['td-open', 'td-up', 'td-health', 'td-eng', 'td-cust', 'td-orbit', 'td-first', 'td-all'], empty = { scores: {}, raised: [], cases: null, projects: null, undated: 0 };
run('TD.d = null, 1'); eq(run('tdDeck().map((s) => s.k)'), ['td-open'], 'only the first slide until the numbers are here');
eq(read(empty), all, 'the sample has every slide');
{ // Every slide, for every period, with names shown and hidden. A name that tries to be code is only ever words
  const nasty = '<img src=x onerror=alert(1)>'; page.TH.base = demo.concat({ name: nasty, score: 55, samplePast: true, past: { week: 50, month: 50 } }); read(empty);
  for (const m of [3, 6, 9, 12]) for (const anon of [false, true]) { page.PR.anon = anon; run('TD.m = m0, 1', { m0: m });
    run('tdDeck().map((s) => [s.k, s.html(0)])').forEach(([k, html]) => { assert(!/undefined|NaN|\bnull\b|\[object|Invalid Date|Infinity/.test(html), `${k}, ${m} months: nothing is missing`); assert(!html.includes('<img'), `${k}: a name is only ever words`); if (anon) assert(!names.some((n) => html.includes(n)), `${k}: names are hidden`); }); }
  page.PR.anon = false; page.TH.base = demo; read(empty); run('TD.m = 6, 1');
  const s = run('tdSums(TD.d)'); assert(s.health.same.every((x) => scores[names.indexOf(x.n)] === x.now), "the sample ends on each customer's score today"); eq([3, 6, 9, 12].map((m) => run('tdNew(TD.d.first, m0, TD.d.today).length', { m0: m })), [1, 2, 3, 3]);
  assert(s.health.joined === 2 && s.first.length === 2, 'a customer who has just come on board has no earlier score to compare with');
}
{ // Next to SAMSync: only what's real, and it says what was left out and why
  const real = { ...demo[0], name: 'Real Ltd', samplePast: undefined }, feed = { SAMFEED: { customers: [] }, TH: { base: demo, customers: [real, demo[2]] } }, scoresOf = { 'Real Ltd': [{ d: ago(200), s: 10 }, { d: ago(90), s: 20 }], 'Contoso Ltd': [{ d: ago(200), s: 1 }] };
  eq(read({ ...empty, scores: scoresOf }, feed), ['td-open', 'td-up', 'td-health', 'td-all'], "no slide for anything ORBIT can't read"); eq(run('TD.d.out').length, 4); assert(run('tdOpen()').includes('engagement, because'));
  const full = { ...empty, scores: scoresOf, raised: [[ago(9), ago(3), 'fixed'], [ago(8), ago(2), 'still'], [ago(1), '', '']], cases: Array.from({ length: 12 }, (_, i) => [ago(i * 5), i ? ago(i * 5 - 1) : '']), projects: [['Real Ltd', 'Install', 'Upgrade', 'Kim', ago(30), false]], undated: 2 };
  eq(read(full), all.filter((k) => k !== 'td-eng'), 'everything but engagement, which is made up everywhere until ORBIT reads it');
  const s = run('tdSums(TD.d)'); eq(s.health.same.map((x) => [x.n, x.was, x.now]), [['Real Ltd', 10, 26]], 'a made-up customer is never mixed with real ones'); eq([s.orbit.raised, s.orbit.fixed, s.orbit.open], [3, 1, 1], "ORBIT's cases only count as fixed when a reading proved it"); eq([s.cust.raised, s.cust.fixed], [12, 11]);
  assert(run('tdDeck().find((x) => x.k === "td-first").html(0)').includes('2 customers left out')); assert(!run('tdDeck().map((x) => x.html(0)).join("")').includes('Contoso'));
  read({ ...full, practice: true }); assert(!run('PR.deck.map((s) => s.k)').includes('td-orbit'), 'practice cases are never shown as real ones');
  // The ServiceNow connection only asks for open cases, so none ever finishes: "0 fixed" would be wrong
  read({ ...full, cases: full.cases.map(([o]) => [o, '']) }); assert(!run('PR.deck.map((s) => s.k)').includes('td-cust') && run('TD.d.out').some((x) => x.includes("isn't getting finished ones")), "no finished cases at all means ORBIT can't see them, not that nothing was fixed");
  // Nothing at all in SAMSync is left out too, but nobody new in a year when there are older projects is a real answer
  read({ ...full, cases: [], projects: [], withProjects: 0, undated: 0 }); assert(!run('PR.deck.map((s) => s.k)').some((k) => k === 'td-cust' || k === 'td-first')); assert(run('TD.d.out').some((x) => x.includes('nobody has put a consultancy project')) && run('TD.d.out').some((x) => x.includes('SAMSync has none for SAM Technical')));
  read({ ...full, projects: [], withProjects: 3, undated: 0 }); assert(run('PR.deck.map((s) => s.k)').includes('td-first'), 'nobody new is said when there are projects to go by');
  // With no finished cases coming through, ORBIT's can't show as fixed either, so they're left out for the same reason
  read({ ...full, raised: [[ago(9), '', '']], cases: full.cases.map(([o]) => [o, '']) }); assert(!run('PR.deck.map((s) => s.k)').includes('td-orbit') && run('TD.d.out').some((x) => x.startsWith("ORBIT's cases, because SAMSync isn't")));
  // ORBIT says which it is: none sent, or it can't read which ones it sent
  for (const [sent, why] of [[true, "hasn't sent any"], [false, "can't read which ones it has sent"]]) { read({ ...empty, sent }); assert(run('TD.d.out').some((x) => x.startsWith("ORBIT's cases") && x.includes(why)), why); }
  // Next to SAMSync before its customers have arrived: nothing real yet, and still nothing made up
  eq(read(empty, { SAMFEED: null, BESIDE_SAMSYNC: true, TH: { base: [], customers: [] } }), ['td-open', 'td-all'], 'never the sample next to SAMSync'); assert(run('TD.d.sample') === false); page.BESIDE_SAMSYNC = false; Object.assign(page, feed);
  // The very first day
  const first = { ...real, score: 50 }; eq(read({ ...empty, scores: {} }, { TH: { base: [], customers: [first] } }), ['td-open', 'td-up', 'td-all']); assert(run('PR.deck[1].html(0)').includes('only started saving scores today')); assert(!/undefined|NaN/.test(run('PR.deck[2].html(0)')));
}
/* ---------- the pictures ---------- */
{ // A tube twice as tall means twice as many, whatever the tallest is. The first version squashed only the tallest one
  const c = cases([...Array(13).fill('2026-08-01'), ...Array(11).fill('2026-12-01'), ...Array(5).fill('2026-10-01')].map((o, i) => ({ o, e: i % 2 ? today : '', ok: i % 2 === 1 })), 6), html = run('tdTubes(c0, "Still open")', { c0: c }), tall = [...html.matchAll(/--h:calc\(\(100% - 38px\) \* ([\d.]+)\)/g)].map((m) => +m[1]);
  eq(tall.length, 6); assert(tall.every((h, i) => Math.abs(h - c.months[i].raised / 13) < .001), 'every tube is measured against the same height');
}
eq([[0, 0], [0, 9], [9, 9], [499, 500], [1, 500], [48, 53]].map(([a, b]) => run('tdShare(a0, b0)', { a0: a, b0: b })), [0, 0, 100, 99, 1, 91], '100% only when it is all of them, and 0% only when it is none');
{ // The ring has a piece for every customer, and all the pieces make one whole ring
  const ring = (up, same, down) => run('tdPieces({ same: Array(n0).fill(0), up: u0, down: d0 })', { n0: up + same + down, u0: up, d0: down }), count = (html, k) => (html.match(new RegExp(`<circle class="${k}"`, 'g')) || []).length;
  eq([count(ring(6, 1, 2), 'g'), count(ring(6, 1, 2), ''), count(ring(6, 1, 2), 'r')], [6, 1, 2]); eq([count(ring(60, 20, 0), 'g'), count(ring(60, 20, 0), '')], [1, 1], 'past 40, one long piece of each');
}
{ // Cards on the new customers' line never sit on top of each other or hang off the edge, however close together they started
  for (const at of [[], [50], [0, 100], [99, 99.5, 100, 100], [0, 0, 0, 0], [40, 41, 42], [2, 50, 98, 99]]) { const x = run('tdRoom(a0)', { a0: at }), w = run('TD_CARD'); assert(x.length === at.length && x.every((v, i) => v >= w / 2 - .01 && v <= 100 - w / 2 + .01 && (!i || v - x[i - 1] >= w)), JSON.stringify([at, x])); }
  const css = fs.readFileSync(path.join(web, 'teams/sam-technical/styles/team-day.css'), 'utf8'); assert(css.includes(`.td-ren { position: absolute; width: ${run('TD_CARD')}%; margin-left: -${run('TD_CARD') / 2}%`), 'the cards are as wide as the sums think they are');
}
{ // A month's name sits on its 1st, so 6 August comes after Aug. The first version put it on today's date in that month
  const l = run('TD.m = 6, tdMonths({ today: "2026-12-23" })'), day = (x) => (100 * (Date.parse(x) - Date.parse('2026-06-23'))) / (Date.parse('2026-12-23') - Date.parse('2026-06-23'));
  eq(l.length, 7); ['07', '08', '09', '10', '11', '12'].forEach((m, i) => assert(Math.abs(l[i][0] - day(`2026-${m}-01`)) < .01, m)); eq(l[6], [100, 'Today']); eq(run('TD.m = 3, tdMonths({ today: "2026-12-02" }).length'), 3, 'a month that began yesterday is not squeezed in beside Today');
}
{ // The light behind the slides is the team's own: its colours, shape and speed from Team colours
  const mood = (k) => run('PR.deck = [{ k: k0 }], PR.i = 0, tdMood()', { k0: k, teamOf: () => ({ c: '#111111', c2: '#222222', fl: 2, sp: 2 }), LIGHT: { a: '#a', b: '#b' }, LIGHT_HEALTH: { g: ['#g1', '#g2'] }, LIGHT_SHAPES: [['Folds', [1, 1]], ['Silk', [2, 2]], ['Waves', [3, 3]]], LIGHT_MOVES: [['Still', 0], ['Calm', 1], ['Lively', 3]] });
  const m = mood('td-health'); eq([m.a, m.b, m.fr, m.mv], ['#111111', '#222222', [3, 3], 3]); eq([mood('td-up').a, mood('td-orbit').a, mood('td-orbit').mv], ['#g1', '#a', 3]);
}
// Nothing but its own buttons and the keys changes the slide
const present = fs.readFileSync(path.join(web, 'teams/sam-technical/present.js'), 'utf8'), day = fs.readFileSync(path.join(web, 'teams/sam-technical/team-day.js'), 'utf8');
assert(present.includes("if (t.closest('#prstage') && !PR.day) prNext();") && !/setInterval|setTimeout/.test(day), 'clicking the slide does nothing, and nothing moves by itself');
console.log('Team Day checks passed');
