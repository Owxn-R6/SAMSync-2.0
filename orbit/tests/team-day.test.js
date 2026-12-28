// Checks Team Day's sums and slides (the four team-day files in web/northstar/teams/sam-technical) with a stand-in for the page. build.ps1 runs it: node tests/team-day.test.js
const assert = require('assert'), fs = require('fs'), path = require('path'), vm = require('vm');

const web = path.join(__dirname, '..', 'web', 'northstar'), E = (s) => String(s).replace(/[&<>"]/g, (c) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;' }[c])), lvl = (s) => (s >= 75 ? 'g' : s >= 50 ? 'a' : 'r');
const names = ['Litware Inc', 'Northwind Traders', 'Contoso Ltd', 'Wide World Importers', 'Proseware', 'Tailspin Toys', 'Fabrikam Inc', 'Woodgrove Bank', 'Adventure Works'], scores = [26, 66, 72, 74, 86, 86, 87, 94, 99];
const demo = names.map((name, i) => ({ name, score: scores[i], samplePast: true, past: { week: scores[i] - 2, month: scores[i] - 5 } }));
// The tools, from the page that lists them, so this checks the real ones
const SRC = vm.runInNewContext(fs.readFileSync(path.join(web, 'pages/how-orbit-works.js'), 'utf8').match(/const P_SRC = (\[[\s\S]*?\n\]);/)[1]);
const page = {
  E, console, DAY: 864e5, S: {}, PR: { deck: [], anon: false }, SAMFEED: null, BESIDE_SAMSYNC: false, TH: { base: demo, customers: [demo[2]] }, custView: () => ({ hist: [] }), document: { addEventListener() {} }, few: (l) => l, raisedFor: () => [], SC: {},
  find: (n) => page.TH.customers.concat(page.TH.base).filter((x) => x.name === n).map((th) => ({ n, th, plats: ['Snow Atlas'] }))[0], healthLvl: lvl, col: (k) => `var(--${k})`, plural: (n, w) => `${n} ${w}${n === 1 ? '' : 's'}`, pill: (v) => `<span class="pill">${v}</span>`,
  wm: () => '<span class="wm">ORBIT</span>', P_SRC: SRC, psHead: (a, b, more = '') => `<header>${a}<h2>${b}</h2>${more}</header>`, arc: (mid, r, k, v) => `<g class="${k}" data-v="${v}"></g>`, window: { addEventListener() {} }, prWho: (n) => (page.PR.anon ? 'Customer A' : E(n)), prEngPlat: () => 'Snow Atlas', engOf: () => ({ score: 71 }), engPast: () => ({ week: 70, month: 66 }),
};
vm.createContext(page);
const DAY_FILES = ['team-day.js', 'team-day-samsync.js', 'team-day-cases.js', 'team-day-then-now.js'], DAY_STYLES = ['team-day.css', 'team-day-samsync.css', 'team-day-cases.css', 'team-day-then-now.css'];
for (const f of ['pages/customer/trail.js', ...DAY_FILES.map((x) => `teams/sam-technical/${x}`)]) vm.runInContext(fs.readFileSync(path.join(web, f), 'utf8'), page, { filename: f });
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

/* ---------- what moved a customer's score (#546, trailWhy and trailMoves in trail.js) ---------- */
{
  const parts = [{ key: 'coverage', name: 'Inventory coverage', max: 40 }, { key: 'arriving', name: 'Data arriving', max: 10 }];
  const l = [{ d: '2026-12-20', s: 80, p: { coverage: 30, arriving: 10 }, n: { coverage: '80% reporting', arriving: 'Newest scan 2 hours ago' } }, { d: '2026-12-21', s: 74, p: { coverage: 30, arriving: 5 }, n: { arriving: 'Newest scan 2 days ago' } },
    { d: '2026-12-22', s: 60, p: { coverage: 22, arriving: null }, n: { coverage: '64% reporting', arriving: 'Not known yet' } }];
  const why = (a, b) => run('trailWhy(l0, a0, b0, p0)', { l0: l, a0: a, b0: b, p0: parts });
  eq(why(0, 1), 'Data arriving 10 → 5 of 10 points: Newest scan 2 days ago', 'the part that moved, from what to what, and why');
  eq(why(1, 2), 'Inventory coverage 30 → 22 of 40 points: 64% reporting; Data arriving 5 → not measured of 10 points: Not known yet', 'biggest first, and a part that could not be measured says so');
  eq(why(0, 2), 'Data arriving 10 → not measured of 10 points: Not known yet; Inventory coverage 30 → 22 of 40 points: 64% reporting', 'over several days, from the first to the last');
  eq(run('trailWhy(l0, 0, 1)', { l0: [{ d: '2026-12-20', s: 80 }, l[1]] }), '', 'a day saved before points were kept says nothing');
  const moves = run('trailMoves(l0, p0)', { l0: l, p0: parts, BAND_WORD: { g: 'Healthy', a: 'Needs attention', r: 'Critical' } });
  eq(moves.map((m) => m.s), ['Now needs attention. Data arriving 10 → 5 of 10 points: Newest scan 2 days ago', 'Inventory coverage 30 → 22 of 40 points: 64% reporting; Data arriving 5 → not measured of 10 points: Not known yet'], 'What happened says what moved each change');
}

/* ---------- cases ---------- */
{
  const rows = [{ o: '2026-06-22', e: '2026-06-23', ok: true }, { o: '2026-06-23', e: '2026-06-23', ok: true }, { o: '2026-07-22', e: '2026-07-26', ok: true }, { o: '2026-07-23', e: '', ok: false }, { o: today, e: '', ok: false }, { o: '2026-10-01', e: '2026-10-11', ok: true }, { o: '2026-11-01', e: '2026-11-02', ok: false, check: 'still' }], c = cases(rows, 6);
  eq([c.raised, c.done, c.open, c.shut, c.still, c.half, c.months.length], [6, 3, 2, 4, 1, 4, 6], 'only cases raised in the period, and done out of those. Closed with the problem still there is neither done nor open');
  eq(c.months.map((x) => [x.raised, x.done]), [[2, 2], [1, 0], [0, 0], [1, 1], [1, 0], [1, 0]], 'each in one month only');
  eq([c.months[0].from, c.months[0].to, c.months[5].to], ['2026-06-23', '2026-07-22', today]);
  for (const t of ['2026-12-31', '2027-03-31', '2027-02-28', '2028-02-29', '2027-08-30']) for (const m of [3, 6, 9, 12]) { // every day in the period lands in exactly one bar, whatever today is
    const l = Array.from({ length: 366 }, (_, i) => ({ o: run('dayOn(dayNo(t0) - n0)', { t0: t, n0: i }), e: '', ok: false })), k = cases(l, m, t); assert.strictEqual(k.months.reduce((n, x) => n + x.raised, 0), k.raised, `${m} months to ${t}`); assert(k.months.every((x) => x.raised >= 28 && x.raised <= 31), `${m} months to ${t}: every bar is a month`);
  }
  assert.strictEqual(cases([], 6).half, null, 'no cases, no "half of them"');
}
{ // "We spotted it first" is only ever what somebody marked when they raised it
  const l = [['2026-12-01', 'us'], ['2026-12-02', 'us'], ['2026-12-03', 'customer'], ['2026-12-04', ''], ['2026-12-05', undefined], ['2026-12-06', 'Us'], ['2025-12-01', 'us']].map(([o, first]) => ({ o, e: '', first })), f = run('tdFound(l0, 6, t0)', { l0: l, t0: today });
  eq(f, { all: 6, us: 2, them: 1, blank: 3 }, 'no mark, or one it does not know, is never counted as ours');
  // The tide counts the customers' own cases, and ORBIT's that the customer told us about first, against ours
  const t = run('tdTide(c0, l0, 3, t0)', { c0: [{ o: '2026-12-01', e: '' }, { o: '2026-10-01', e: '' }, { o: '2026-10-02', e: '' }, { o: '2025-10-02', e: '' }], l0: l, t0: today });
  eq(t.months.map((x) => [x.us, x.them]), [[0, 2], [0, 0], [2, 2]], 'one with no mark counts for neither'); eq([t.was, t.now], [0, 50]);
  assert.strictEqual(run('tdTide([], l0, 6, t0)', { l0: l, t0: today }).was, null, 'a month with no cases at all is not 0%');
}
{ // What went wrong, by kind. One ORBIT has no name for, and anything past six kinds, goes under Other problems, and nothing is lost
  const rows = [['connector', 4, 3], ['agents', 3, 3], ['extender', 2, 0], ['coverage', 1, 1], ['arriving', 1, 0], ['extender-release', 1, 1], ['housekeeping', 1, 0], ['brand-new', 5, 2]].flatMap(([kind, n, gone]) => Array.from({ length: n }, (_, i) => ({ n: 'A', kind, o: '2026-12-01', e: i < gone ? '2026-12-05' : '' }))).concat({ n: 'A', kind: 'connector', o: '2026-01-01', e: '2026-12-05' });
  const k = run('tdKinds(l0, 6, t0)', { l0: rows, t0: today }); eq([k.found, k.gone, k.list.length], [18, 10, 6]); eq([k.list[0], k.list[5].k], [{ k: 'connector', found: 4, gone: 3 }, 'other']); eq([k.list.reduce((n, x) => n + x.found, 0), k.list.reduce((n, x) => n + x.gone, 0)], [18, 10], 'the bars add up to the big number');
  // KEEP IN STEP: every kind of problem ORBIT can find has words for this slide
  const found = [...new Set([...fs.readFileSync(path.join(__dirname, '..', 'src', 'Orbit.Core', 'TechHealth.cs'), 'utf8').matchAll(/(?<!Has\([^"]*)"([a-z-]+)\|/g)].map((x) => x[1]))]; assert(found.length >= 6); found.forEach((x) => assert(run('!!TD_KINDS[k0]', { k0: x }), `${x} needs words in TD_KINDS`));
}
{ // One customer's story: only their own problems, and only somebody who really rose
  const l = [who('Star', ['2026-01-10', 30], ['2026-09-01', 70]), who('Other', ['2026-01-10', 60], ['2026-09-01', 65])], p = [{ n: 'Star', kind: 'connector', o: '2026-07-01', e: '2026-08-20' }, { n: 'Star', kind: 'agents', o: '2026-07-02', e: '' }, { n: 'Other', kind: 'extender', o: '2026-07-03', e: '2026-09-20' }], tell = (h) => run('tdStory(h0, p0, tdScores(h0, 6, t0), 6, t0)', { h0: h, p0: p, t0: today }), s = tell(l);
  eq([s.n, s.was, s.now, s.found, s.gone, s.marks.map((x) => x.t)], ['Star', 30, 70, 2, 1, ['Connector back']]); assert.strictEqual(tell([who('Flat', ['2026-01-10', 60], ['2026-09-01', 64])]), null, 'four points is not a turnaround');
}
eq(run('tdNew(l0, 6, t0)', { l0: [{ n: 'B', on: '2026-06-22' }, { n: 'A', on: '2026-06-23' }, { n: 'C', on: today }, { n: 'D', on: '2027-01-05' }], t0: today }).map((x) => x.n), ['C', 'A'], "new in the period, newest first, and not somebody booked for next month");

/* ---------- which slides there are ---------- */
const read = (r, more) => { Object.assign(page, more); run('TD.d = tdRead(r0), TD.miss = "", 1', { r0: r }); return run('PR.deck = tdDeck(), PR.deck.map((s) => s.k)'); }, now = run('ukDate.format(new Date())'), ago = (n) => run('dayOn(dayNo(t0) - n0)', { t0: now, n0: n });
// Every slide but the journey, the three spare ones too, so they still work if somebody puts one back. The story as it's told is checked further down
const STORY = run('TD_STORY'), tell = (l) => run('TD_STORY.splice(0, 99, ...l0), 1', { l0: l }), every = ['td-how', 'td-found', 'td-orbit', 'td-kinds', 'td-tide', 'td-cust', 'td-health', 'td-story', 'td-first', 'td-built', 'td-back', 'td-next']; tell(every);
const all = ['td-open', 'td-how', 'td-found', 'td-orbit', 'td-kinds', 'td-tide', 'td-cust', 'td-health', 'td-story', 'td-first', 'td-built', 'td-back', 'td-next', 'td-all'], empty = { scores: {}, raised: [], cases: null, projects: null, undated: 0 };
const html = (k) => run('tdDeck().find((s) => s.k === k0).html(0)', { k0: k }), out = () => run('tdOut(TD.d)'), why = (name) => (out().find((x) => x.names.includes(name)) || {}).why, has = (k) => run('tdDeck().map((s) => s.k)').includes(k);
page.NEWS = [{ id: `${ago(2)}-01-new`, title: 'Newest' }, { id: `${ago(40)}-01-mid`, title: 'Middle' }, { id: `${ago(400)}-01-old`, title: 'Too old' }];
run('TD.d = null, 1'); eq(run('tdDeck().map((s) => s.k)'), ['td-open'], 'only the first slide until the numbers are here');
eq(read(empty), all, 'the sample tells the whole story'); eq(out(), [], 'with nothing left out');
{ // Every slide, for every period, with names shown and hidden. A name that tries to be code is only ever words
  const nasty = '<img src=x onerror=alert(1)>', real = ['td-how', 'td-built', 'td-next']; page.TH.base = demo.concat({ name: nasty, score: 55, samplePast: true, past: { week: 50, month: 50 } }); read(empty);
  for (const m of [3, 6, 9, 12]) for (const anon of [false, true]) { page.PR.anon = anon; run('TD.m = m0, 1', { m0: m });
    run('tdDeck().map((s) => [s.k, s.html(0)])').forEach(([k, h]) => { assert(!/undefined|NaN|\bnull\b|\[object|Invalid Date|Infinity/.test(h), `${k}, ${m} months: nothing is missing`); assert(!h.includes('<img'), `${k}: a name is only ever words`); if (anon) assert(!names.some((n) => h.includes(n)), `${k}: names are hidden`);
      assert.strictEqual(h.includes('Sample data'), !real.includes(k), `${k}: a slide with a made-up number says so, and only those`); }); }
  page.PR.anon = false; page.TH.base = demo; read(empty); run('TD.m = 6, 1');
  const s = run('tdSums(TD.d)'); assert(s.health.same.every((x) => scores[names.indexOf(x.n)] === x.now), "the sample ends on each customer's score today"); eq([3, 6, 9, 12].map((m) => run('tdNew(TD.d.first, m0, TD.d.today).length', { m0: m })), [1, 2, 3, 3]);
  assert(s.health.joined === 2 && s.first.length === 2, 'a customer who has just come on board has no earlier score to compare with');
}
{ // Another period keeps them on the same slide, or the nearest one before it when that one isn't in the new period
  eq(run('PR.deck = tdDeck(), PR.i = 8, tdPick(3), [TD.m, PR.deck[PR.i].k]'), [3, 'td-story']); run('tdPick(6), 1');
  run('TD.d.first = TD.d.first.filter((x) => x.on < dayOn(dayNo(TD.d.today) - 200)), TD.m = 12, PR.deck = tdDeck(), PR.i = PR.deck.findIndex((x) => x.k === "td-first"), 1'); eq(run('tdPick(3), PR.deck[PR.i].k'), 'td-story'); run('TD.m = 6, 1');
}
{ // The story as it's told: one customer's journey, with where we were before ORBIT and every case in it since 24 December 2026. Every slide says whose it is, but the one about before ORBIT, which says so in its own words
  tell(STORY); read(empty); eq(run('tdDeck().map((s) => s.k)'), ['td-open', 'td-before', 'td-path', 'td-first', 'td-built', 'td-new', 'td-made', 'td-found', 'td-kinds', 'td-year', 'td-speed', 'td-queue', 'td-cust', 'td-health', 'td-story', 'td-back', 'td-next', 'td-all']); eq(out(), []);
  // Whose each step is came from Rob: setting them up and being there for them are both of theirs. A slide about a step is whoever's the step is
  eq(run('TD_PATH.map((x) => [x[1], x[0]])'), [['They join us', 's'], ['We set them up', 'b'], ['We watch over them', 'o'], ['We spot it first', 'o'], ["We're there for them", 'b'], ['They renew', 's']]);
  const path = html('td-path'), step = (t) => path.split('<li ').find((x) => x.includes(`>${t}</b>`)); assert(step('We set them up').includes('td-mk b') && step('We set them up').includes('<small>ORBIT and Sync</small>') && step('They renew').includes('<small>Sync</small>') && step('We spot it first').includes('<small>ORBIT</small>'));
  run('Object.entries(TD_AT).filter(([k]) => TD_WHOSE[k]).map(([k, n]) => [k, TD_WHOSE[k], TD_PATH[n - 1][0]])').forEach(([k, slide, its]) => assert.strictEqual(slide, its, `${k}: the slide and its step are the same one's`));
  const real = ['td-path', 'td-built', 'td-new', 'td-made', 'td-next'], noNumber = (k, i) => k === 'td-open' && i === 2;   // the eye has no number in it, made up or not
  for (const m of [3, 6, 9, 12]) for (const anon of [false, true]) { page.PR.anon = anon; run('TD.m = m0, 1', { m0: m }); // every part of every slide
    run('tdDeck().flatMap((s) => Array.from({ length: s.steps }, (_, i) => [s.k, i, s.html(i)]))').forEach(([k, i, h]) => { const at = `${k} ${i}, ${m} months`; assert(!/undefined|NaN|\bnull\b|\[object|Invalid Date|Infinity/.test(h), `${at}: nothing is missing`); if (anon) assert(!names.some((n) => h.includes(n)), `${at}: names are hidden`);
      assert.strictEqual(h.includes('Sample data'), !real.includes(k) && !noNumber(k, i), `${at}: a slide with a made-up number says so, and only those`); if (!real.includes(k) && !['td-open', 'td-all', 'td-before'].includes(k)) assert(h.includes('class="td-by"'), `${at}: it says whose it is`); }); }
  page.PR.anon = false; run('TD.m = 6, 1'); const end = html('td-all'); assert(end.includes("customers' cases closed, all in Sync") && end.includes('td-mk s') && end.includes('td-mk o'), 'the finish has both of them in it'); assert.strictEqual((end.match(/<b class="display by"/g) || []).length, 1, 'only the change in health has a sign in front of it'); assert(/<b class="display by"[^>]*>[+−]</.test(end)); assert.strictEqual((end.match(/data-prgo/g) || []).length, 4);
  assert(run('tdDeck()[0].steps') === 3 && run('tdDeck()[0].html(1)').includes('class="tdj "') && run('tdDeck()[0].html(1)').includes('ORBIT <i>and</i> Sync'), 'the second part of the first slide is the two logos'); assert(run('tdDeck()[0].html(2)').includes('class="td-eye"') && run('tdDeck()[0].html(2)').includes('We see everything.'), 'and the last part is the eye they open into'); tell(every); read(empty);
}
{ // It's Sync on every slide (Rob, 23 Dec 2026), whatever there is to show and whatever is left out. Only the notes in the code still say SAMSync, because the code itself does
  for (const f of DAY_FILES) { const src = fs.readFileSync(path.join(web, 'teams/sam-technical', f), 'utf8').replace(/\/\*[\s\S]*?\*\//g, '').replace(/(^|\s)\/\/ ?.*$/gm, ''); assert(!src.includes('SAMSync'), `${f}: ${(src.match(/.{40}SAMSync.{20}/) || [])[0]}`); }
}
{ // SAMSync's logo here is SAMSync's own. KEEP IN STEP: frontend/src/components/SamSyncLogo.tsx
  const logo = fs.readFileSync(path.join(__dirname, '..', '..', 'frontend/src/components/SamSyncLogo.tsx'), 'utf8'); ['M 7 17.5 V 11 A 4 4 0 0 1 11 7 H 17.5', 'M 33 22.5 V 29 A 4 4 0 0 1 29 33 H 22.5', 'x="21.5" y="6" width="12.5" height="12.5" rx="6.25"', 'x="6" y="21.5" width="12.5" height="12.5" rx="3.2"'].forEach((p) => assert(logo.includes(p) && run('tdSync40').includes(p), p));
  for (const f of DAY_STYLES.slice(1)) { const css = fs.readFileSync(path.join(web, 'teams/sam-technical/styles', f), 'utf8'); assert(!/backdrop-filter|blur\(/.test(css), 'nothing that made an ordinary laptop lag'); for (const [, frames] of css.matchAll(/@keyframes [\w-]+ \{((?:[^{}]|\{[^{}]*\})*)\}/g)) assert(!/[{;]\s*(?!transform|opacity|animation-timing-function)[a-z-]+:/.test(frames), 'only moves and fades: ' + frames.slice(0, 80)); }
}
{ // Every case as a dot: the sums behind the three slides, on made-up rows small enough to count by hand
  const day = (n) => run('dayOn(dayNo(t0) - n0)', { t0: today, n0: n }), rows = [[200, 190], [100, 95], [100, 60], [50, 45], [40, 0], [10, 8], [5, 0]].map(([o, e]) => ({ o: day(o), e: e ? day(e) : '' })), sum = (f, m) => run(f + '(l0, m0, t0)', { l0: rows, m0: m, t0: today });
  const y = sum('tdcYear', 6); eq([y.all, y.done, y.open], [6, 4, 2], 'only the cases opened in the period, and every one is finished or open'); assert.strictEqual(y.months.reduce((n, x) => n + x.list.length, 0), y.all, 'and each is in one month');
  const s = run('tdcSpeed(l0, 12, t0)', { l0: Array.from({ length: 30 }, (_, i) => ({ o: day(40 + i), e: i % 2 ? day(35 + i) : '' })).concat({ o: today, e: '' }), t0: today }); eq([s.old, s.marks.map((x) => [x.k, x.share])], [30, [[14, 50], [30, 50]]], 'one opened today is too new to count as slow, and a mark with too few old enough cases is left out');
  const q = run('tdcQueue(l0, t0)', { l0: Array.from({ length: 400 }, (_, i) => ({ o: day(400 - i), e: 400 - i > 30 ? day(400 - i - 30) : '' })), t0: today }); assert(q.ends.length > 3 && q.ends.slice(0, -1).every((x) => x.n === 30) && q.now === 30 && q.by === 0, 'one a day that each take 30 days means 30 open, at every month end'); assert(run('dayNo(a0) - dayNo(b0)', { a0: q.ends[0].d, b0: q.first }) >= run('TDC_BACK'), "and it starts once the cases it can't see have stopped mattering");
}
{ // Before ORBIT, and now: ORBIT's own numbers, never typed in, and only once there are enough of them. Nothing here comes from our service descriptions, because this code is public
  const now = (health, problems = [], why = {}) => run('tdtNow(d0)', { d0: { health: health.map((s, i) => ({ n: 'Customer ' + i, days: [{ d: today, s: 1 }, { d: today, s }] })), problems, why } });
  eq(now([50, 90, 70, 80, 60], [{ e: '' }, { e: today }, { e: '' }]), { scores: [90, 80, 70, 60, 50], toFix: 2 }, "today's score for each, best first, and only the problems that are still there"); assert.strictEqual(now([50, 90, 70, 80]), null, 'four customers is too few'); assert.strictEqual(now([50, 90, 70, 80, 60], [], { problems: 'nobody is counting' }), null, 'and it never says how many problems there are when nobody is counting');
  assert(run('tdtBefore({ scores: [90, 80, 70, 60, 50], toFix: 0 }, 1)').includes('Nothing to fix')); assert(run('TDT_NOW === null && !TDT_PROMISES.length') && !run('tdPlan(TD.d).map((x) => x[0])').includes('td-promise'), 'no real numbers or promises in the code');
  const b = run('TDT_BUILD'); assert(b.days.length > 0 && b.days.every((x) => Number.isInteger(x) && x >= 0) && b.days[b.days.length - 1] > 0, 'the calendar ends on a day we worked');
}
{ // Next to SAMSync: only what's real, and it says what was left out and why
  const team = [1, 2, 3, 4, 5, 6].map((i) => ({ name: `Real ${i} Ltd`, score: 60 + i })), feed = { SAMFEED: { customers: [] }, TH: { base: demo, customers: team.concat(demo[2]) } }, scoresOf = { 'Contoso Ltd': [{ d: ago(200), s: 1 }] }; team.forEach((x, i) => { scoresOf[x.name] = [{ d: ago(200), s: 30 + i }, { d: ago(90), s: 50 }]; });
  eq(read({ ...empty, scores: scoresOf }, feed), ['td-open', 'td-how', 'td-health', 'td-story', 'td-built', 'td-back', 'td-next', 'td-all'], "no slide for anything ORBIT can't read"); assert(html('td-open').includes('left out for now') && html('td-open').includes("Customers' cases and new implementations, because ORBIT can't read them from Sync yet.")); eq(out().flatMap((x) => x.names).sort(), ['cases ORBIT raised', "customers' cases", 'new implementations', 'problems ORBIT found', 'the turning tide', 'who spotted it first']);
  const raised = [['fixed', 'us'], ['fixed', 'us'], ['fixed', 'us'], ['still', 'us'], ['waiting', 'us'], ['fixed', 'customer'], ['fixed', ''], ['', '']].map(([check, first], i) => [ago(20 + i), check ? ago(5) : '', check, '', first]);
  const full = { ...empty, scores: scoresOf, raised, cases: Array.from({ length: 12 }, (_, i) => [ago(i * 5), i ? ago(i * 5 - 1) : '']), projects: [['Real 1 Ltd', 'Install', 'Upgrade', 'Kim', ago(30), false]], undated: 2, problems: [0, 1, 2, 3, 4, 5].map((i) => [team[i].name, 'connector|x'.split('|')[0], ago(60 + i), i < 4 ? ago(50) : '']).concat([['Contoso Ltd', 'agents', ago(60), ago(50)], ['Somebody made up', 'agents', ago(60), ago(50)]]) };
  eq(read(full), all, 'the whole story, once it is all real'); const s = run('tdSums(TD.d)');
  eq([s.health.same.length, s.health.same.some((x) => x.n === 'Contoso Ltd'), s.health.same[0].now], [6, false, 66], 'a made-up customer is never mixed with real ones'); eq([s.kinds.found, s.kinds.gone], [6, 4], "nor are the problems ORBIT saved for one");
  eq([s.found.us, s.found.all], [5, 8]); eq([s.orbit.raised, s.orbit.shut, s.orbit.done, s.orbit.still], [8, 7, 5, 1], "ORBIT's cases are only proven gone when a reading proved it, not because they were closed"); eq([s.cust.raised, s.cust.done], [12, 11]);
  assert(html('td-found').includes('data-count="5"') && html('td-found').includes('63% of the 8') && html('td-found').includes('Nobody wrote it down'), 'the ones with no mark are shown, not hidden');
  assert(html('td-orbit').includes('1 waiting for the next reading') && html('td-orbit').includes('1 closed but still there')); assert(!/fixed/i.test(html('td-cust')), "customers' cases are closed, never fixed: a cancelled one counts as closed too");
  const said = run('tdDeck().map((x) => x.html(0)).join("")'); assert(!said.includes('Contoso') && !said.includes('Sample data') && run('TD.d.sample') === false, 'nothing made up, so nothing says it is'); assert(!/consultancy/i.test(said), 'the room hears about implementations');
  // An answer from before anybody marked who spotted it first, or counted problems: nothing claims it
  const old = { ...full, raised: raised.map((x) => x.slice(0, 3)) }; delete old.problems; read(old); eq(['td-found', 'td-tide', 'td-kinds', 'td-orbit'].map(has), [false, false, false, true]); assert(why('who spotted it first').includes('none are marked') && why('problems ORBIT found').includes("isn't keeping count"));
  // Too few to be fair
  read({ ...full, raised: raised.slice(1) }); assert(!has('td-found') && why('who spotted it first') === 'only 4 are marked as spotted by us first'); read({ ...full, cases: full.cases.slice(0, 3) }); assert(!has('td-cust') && !has('td-tide') && why("customers' cases").includes('only 3'));
  read({ ...full, raised: raised.slice(0, 4), problems: full.problems.slice(0, 1) }); eq(['td-orbit', 'td-kinds'].map(has), [false, false]);
  read(full, { TH: { base: demo, customers: team.slice(0, 4) } }); assert(!has('td-health') && !has('td-story') && why('customer health') === 'only 4 customers have enough scores to compare', 'four customers is too few to say anything about health');
  const short = {}; team.forEach((x) => { short[x.name] = [{ d: ago(20), s: 10 }]; }); read({ ...full, scores: short }, feed); assert(!has('td-health') && !has('td-story') && why('customer health').startsWith('ORBIT only has scores from'), 'nor is 20 days long enough'); assert(!html('td-all').includes('average health'));
  read({ ...full, scores: {} }); assert(!has('td-health') && !/undefined|NaN/.test(html('td-open')), 'the very first day');
  read({ ...full, practice: true }); eq(['td-orbit', 'td-found', 'td-tide'].map(has), [false, false, false], 'practice cases are never shown as real ones');
  // The ServiceNow connection only asks for open cases, so none ever closes: "0 closed" would be wrong
  read({ ...full, cases: full.cases.map(([o]) => [o, '']) }); assert(!has('td-cust') && why("customers' cases").includes("isn't getting closed ones"), "no closed cases at all means ORBIT can't see them, not that nothing was closed");
  read({ ...full, raised: [[ago(9), '', '']], cases: full.cases.map(([o]) => [o, '']) }); assert(!has('td-orbit') && why('cases ORBIT raised').startsWith("Sync isn't"), "ORBIT's can't show as closed either, so they're left out for the same reason");
  // Nothing at all in SAMSync is left out, and says so
  read({ ...full, cases: [], projects: [], withProjects: 0, undated: 0 }); assert(!has('td-cust') && !has('td-first') && why('new implementations') === 'nobody has put an implementation in Sync yet' && why("customers' cases").includes('has none for SAM Technical')); read({ ...full, projects: [], withProjects: 3 }); assert.strictEqual(why('new implementations'), 'there are none in this period');
  // ORBIT says which it is: none sent, or it can't read which ones it sent
  for (const [sent, says] of [[true, "hasn't sent any"], [false, "can't read which ones it has sent"]]) { read({ ...empty, sent }); assert(why('cases ORBIT raised').includes(says), says); }
  // New implementations: it only says completed when every one of them is
  const jobs = (...done) => { read({ ...full, undated: 0, projects: done.map((x, i) => [team[i].name, '', '', 'Kim', ago(10 + i), x]) }); return html('td-first').replace(/<br>/g, ' '); };
  let j = jobs(true, true, true); assert(j.includes('New customers on board') && j.includes('new implementations completed') && j.includes('Implementation with Kim') && !j.includes('being set up')); assert(jobs(true).includes('new implementation completed'), 'one is an implementation');
  j = jobs(true, true, false); assert(j.includes('>new implementations</span>') && j.includes('2 completed, 1 being set up now.') && !j.includes('implementations completed'), 'never completed while one is still going'); j = jobs(false); assert(j.includes('>new implementation</span>') && j.includes('1 being set up now.') && !/completed/.test(j));
  for (const [done, says] of [[true, 'new implementations completed'], [false, 'new implementations']]) assert(run('tdAll({ found: { us: 0 }, orbit: {}, built: {}, cust: {}, first: l0 }, [{ k: "td-first" }])', { l0: [{ done: true }, { done }] }).includes(`<em>${says}</em>`), 'the finish says the same');
  read(full); assert(html('td-first').includes("2 customers left out, because their implementations haven't got a booked date"));
  // Next to SAMSync before its customers have arrived: nothing real yet, and still nothing made up
  eq(read(empty, { SAMFEED: null, BESIDE_SAMSYNC: true, TH: { base: [], customers: [] } }), ['td-open', 'td-how', 'td-built', 'td-next', 'td-all'], 'never the sample next to SAMSync'); assert(run('TD.d.sample') === false && !run('tdDeck().map((x) => x.html(0)).join("")').includes('Sample data')); page.BESIDE_SAMSYNC = false; Object.assign(page, feed);
}
{ // What we've built: every tool on How ORBIT works, and one that doesn't send anything yet says so.
  eq(run('tdBuilt(3, t0)', { t0: now }), { n: 2, since: '' }); eq(run('tdBuilt(3, t0)', { t0: now, NEWS: page.NEWS.slice(0, 2) }).since, ago(40), 'it says when the list began, when that is inside the period'); assert.strictEqual(run('tdBuilt(3, t0)', { t0: now, NEWS: [] }).n, 0);
  const h = run('tdMadeIt({ n: 30, since: "" })'), many = (s, re) => (s.match(re) || []).length, tools = SRC.filter((s) => s[0] !== 'samsync'), on = tools.filter((s) => !s[4]).length; assert(tools.length === SRC.length - 1 && tools.length >= 8 && on >= 2 && tools.every((s) => h.includes(`<b>${E(s[1])}</b>`)), 'every tool is on it'); assert(h.includes('<h2>Every tool we use. One picture.<em>A better service for every customer.</em></h2>'), 'and what it is for');
  eq([many(h, /<small>Coming<\/small>/g), many(h, /class="go"/g), many(h, /<path class=""/g), many(h, /<path class="soon"/g)], [tools.length - on, on, on, tools.length - on], 'only a tool that sends data is lit, and the others say Coming');
  const lit = run('tdMadeIt({ n: 0, since: "" })', { P_SRC: SRC.map((s) => s.slice(0, 4)) }); assert(!lit.includes('Coming') && !lit.includes('improvement'), 'nothing says Coming once they all do, and no count of nothing'); page.P_SRC = SRC;
  const end = (n) => run('tdAll({ found: { us: 0 }, orbit: {}, built: { n: n0 }, cust: {}, first: [] }, [{ k: "td-built" }])', { n0: n }); assert(end(4).includes('improvements we built into ORBIT') && !end(0).includes('improvements we built'), 'and the finish never says 0 improvements');
}
{ // The time it gives back: sums from the one number at the top, and only once ORBIT really checks enough customers to say so
  const h = run('tdMornings(12)'); assert(h.includes('Two hours back. Every morning.') && h.includes('10 hours back, every week') && h.includes('About 500 hours a year') && h.includes('more than 60 working days') && h.includes('12 customers, already checked'));
  const some = (n) => { const team = Array.from({ length: n }, (_, i) => ({ name: `Real ${i} Ltd`, score: 60 })); return read(empty, { SAMFEED: { customers: [] }, TH: { base: [], customers: team } }); };
  assert(some(5).includes('td-back') && html('td-back').includes('5 customers, already checked') && html('td-all').includes('hours of checks we get back every morning'), 'and the finish says it too');
  assert(!some(4).includes('td-back') && why('the time we get back every morning') === 'ORBIT only checks 4 customers so far'); some(0); assert.strictEqual(why('the time we get back every morning'), "ORBIT isn't checking any customers yet"); Object.assign(page, { SAMFEED: null, TH: { base: demo, customers: [demo[2]] } });
  assert(run('tdPlans("Next", TD_NEXT)').includes('Cases that raise themselves') && run('TD_NEXT.length') <= 5);
}
{ // A slide is only ever for the room: no note to ourselves on one, whatever it's about. On 23 Dec 2026 "Draft, for Rob to confirm" was still on What's coming next when it went live
  const src = DAY_FILES.map((f) => fs.readFileSync(path.join(web, 'teams/sam-technical', f), 'utf8')).join('\n').replace(/\/\*[\s\S]*?\*\//g, '').replace(/^\s*\/\/.*$/gm, ''); assert(!/\bto confirm\b|\bfor Rob\b|\bdraft,|\bTBC\b|\bTODO\b/i.test(src));
}
/* ---------- the pictures ---------- */
{ // A tube twice as tall means twice as many, whatever the tallest is. The first version squashed only the tallest one
  const c = cases([...Array(13).fill('2026-08-01'), ...Array(11).fill('2026-12-01'), ...Array(5).fill('2026-10-01')].map((o, i) => ({ o, e: i % 2 ? today : '', ok: i % 2 === 1 })), 6), tubes = run('tdTubes(c0)', { c0: c }), tall = [...tubes.matchAll(/--h:calc\(\(100% - 38px\) \* ([\d.]+)\)/g)].map((m) => +m[1]);
  eq(tall.length, 6); assert(tall.every((h, i) => Math.abs(h - c.months[i].raised / 13) < .001), 'every tube is measured against the same height');
}
eq([[0, 0], [0, 9], [9, 9], [499, 500], [1, 500], [48, 53]].map(([a, b]) => run('tdShare(a0, b0)', { a0: a, b0: b })), [0, 0, 100, 99, 1, 91], '100% only when it is all of them, and 0% only when it is none');
{ // The ring has a piece for every customer, and all the pieces make one whole ring
  const ring = (up, same, down) => run('tdPieces({ same: Array(n0).fill(0), up: u0, down: d0 })', { n0: up + same + down, u0: up, d0: down }), count = (html, k) => (html.match(new RegExp(`<circle class="${k}"`, 'g')) || []).length;
  eq([count(ring(6, 1, 2), 'g'), count(ring(6, 1, 2), ''), count(ring(6, 1, 2), 'r')], [6, 1, 2]); eq([count(ring(60, 20, 0), 'g'), count(ring(60, 20, 0), '')], [1, 1], 'past 40, one long piece of each');
}
{ // Cards on the new customers' line never sit on top of each other or hang off the edge, however close together they started
  for (const at of [[], [50], [0, 100], [99, 99.5, 100, 100], [0, 0, 0, 0], [40, 41, 42], [2, 50, 98, 99]]) { const x = run('tdRoom(a0)', { a0: at }), w = run('TD_CARD'); assert(x.length === at.length && x.every((v, i) => v >= w / 2 - .01 && v <= 100 - w / 2 + .01 && (!i || v - x[i - 1] >= w)), JSON.stringify([at, x])); }
  const css = fs.readFileSync(path.join(web, 'teams/sam-technical/styles/team-day.css'), 'utf8'); assert(css.includes(`.td-ren { position: absolute; width: ${run('TD_CARD')}%; margin-left: -${run('TD_CARD') / 2}%`), 'the cards are as wide as the sums think they are'); assert(!/backdrop-filter|blur\(/.test(css) && css.includes('prefers-reduced-motion: reduce) { .td *, .td *::before, .td *::after { animation: none !important'), 'nothing that made an ordinary laptop lag, and everything stands still for less movement');
}
{ // A month's name sits on its 1st, so 6 August comes after Aug. The first version put it on today's date in that month
  const l = run('TD.m = 6, tdMonths({ today: "2026-12-23" })'), day = (x) => (100 * (Date.parse(x) - Date.parse('2026-06-23'))) / (Date.parse('2026-12-23') - Date.parse('2026-06-23'));
  eq(l.length, 7); ['07', '08', '09', '10', '11', '12'].forEach((m, i) => assert(Math.abs(l[i][0] - day(`2026-${m}-01`)) < .01, m)); eq(l[6], [100, 'Today']); eq(run('TD.m = 3, tdMonths({ today: "2026-12-02" }).length'), 3, 'a month that began yesterday is not squeezed in beside Today');
}
{ // The light behind the slides is the team's own: its colours, shape and speed from Team colours
  const mood = (k) => run('PR.day = true, PR.deck = [{ k: k0 }], PR.i = 0, tdMood()', { k0: k, teamOf: () => ({ c: '#111111', c2: '#222222', fl: 2, sp: 2 }), LIGHT: { a: '#a', b: '#b' }, LIGHT_HEALTH: { g: ['#g1', '#g2'] }, LIGHT_SHAPES: [['Folds', [1, 1]], ['Silk', [2, 2]], ['Waves', [3, 3]]], LIGHT_MOVES: [['Still', 0], ['Calm', 1], ['Lively', 3]] });
  const m = mood('td-next'), sam = mood('td-cust'); eq([m.a, m.b, m.fr, m.mv], ['#111111', '#222222', [3, 3], 3]); eq([sam.a, sam.b, sam.mv], ['#7d4dff', '#e052b3', 3], "SAMSync's own colours behind its slides, at the team's speed"); eq([mood('td-health').a, mood('td-found').a, mood('td-found').mv], ['#g1', '#a', 3]);
}
{ // A light for every case. Past 300, each stands for several, and it says so
  const lit = (us, them, blank) => { const h = run('tdLights(f0)', { f0: { all: us + them + blank, us, them, blank } }), n = (k) => (h.match(new RegExp(`<circle class="${k}"`, 'g')) || []).length; return [n('us'), n('them'), n('blank'), (h.match(/Each light is [^.]*/) || [])[0]]; };
  eq(lit(75, 19, 0), [75, 19, 0, 'Each light is one case']); eq(lit(5, 0, 2), [5, 0, 2, 'Each light is one case']); eq(lit(400, 200, 0), [200, 100, 0, 'Each light is 2 cases']);
}
// Nothing but its own buttons and the keys changes the slide
const present = fs.readFileSync(path.join(web, 'teams/sam-technical/present.js'), 'utf8'), day = DAY_FILES.map((f) => fs.readFileSync(path.join(web, 'teams/sam-technical', f), 'utf8')).join('\n');
assert(present.includes("if (t.closest('#prstage') && !PR.day && !PR.mon) prNext();") && !/setInterval|setTimeout/.test(day), 'clicking the slide does nothing, and nothing moves by itself');
console.log('Team Day checks passed');
