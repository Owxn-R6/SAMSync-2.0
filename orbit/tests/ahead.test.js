// Checks what's coming for a customer (ahead.js) and the slider that shows it (trail.js): only a real fall is carried on, a rise never is, and no customer can see any of it. build.ps1 runs it: node tests/ahead.test.js
const assert = require('assert'), fs = require('fs'), path = require('path'), vm = require('vm');

const dir = path.join(__dirname, '..', 'web', 'northstar'), read = (...f) => fs.readFileSync(path.join(...f), 'utf8'), eq = assert.deepStrictEqual, DAY = 864e5, NOW = Date.parse('2026-12-28T12:00:00Z'), TODAY = '2026-12-28';
class Fixed extends Date { constructor(...a) { super(...(a.length ? a : [NOW])); } static now() { return NOW; } }
const page = { console, Date: Fixed, location: { hash: '', pathname: '/', search: '' }, history: { replaceState() {} }, saved: () => {},
  document: { hidden: true, body: { appendChild() {} }, querySelector: () => null, querySelectorAll: () => [], addEventListener() {}, getElementById: () => null },
  fetch: () => new Promise(() => {}), setTimeout() {}, matchMedia: () => ({ matches: false }), applyAlign() {}, CSET: {}, ALIGN: {}, SYNCC: [], TEAMS: [{ k: 'tech', n: 'SAM Technical' }], HEALTH: {}, START: new Map(), S: {}, copy: (v) => JSON.parse(JSON.stringify(v)), linkEng() {}, PR: {}, PACKS: {},
  custBadge: () => '', avCol: () => '#fff', softcatTeam: () => '', custPeople: () => '', draw() {}, quietDraw() {}, outsideEnter() {}, api: () => new Promise(() => {}), menuHead: () => '', initials: (n) => n.slice(0, 1), bar: String, addEventListener() {}, fold: (k, t, s, body) => `<h4>${t}</h4>${body}`, few: (l) => l, packRows: () => '', packBtn: (c) => `<button data-pack="${c.n}">` };
page.window = page; vm.createContext(page);
for (const f of ['shared/sample-data.js', 'shared/helpers.js', 'pages/customer/in-setup.js', 'pages/customer/fixes.js', 'shared/platforms.js', 'teams/sam-technical/technical-health.js', 'teams/sam-technical/projects.js', 'teams/sam-technical/duj.js', 'teams/every-team/team-numbers.js', 'teams/every-team/engagement.js', 'shared/samsync.js', 'pages/customer/cases.js', 'pages/team-actions.js',
  'teams/sam-technical/raise-case.js', 'pages/customer/ahead.js', 'pages/customer/trail.js', 'teams/sam-technical/present-customer.js', 'pages/customer/risk-signals.js', 'teams/sam-technical/health-parts.js'])
  vm.runInContext(read(dir, f), page, { filename: f });
const run = (code, more) => { Object.assign(page, more); const v = vm.runInContext(code, page); return v == null ? v : JSON.parse(JSON.stringify(v)); };
run('globalThis.CV = {}; custView = () => CV; 1'.replace('custView =', 'globalThis.custView ='));

const day = (n) => new Date(Date.parse(TODAY) + n * DAY).toISOString().slice(0, 10), ago = (h) => new Date(NOW - h * 36e5).toISOString();
const part = (key, max, got) => ({ key, name: key, max, got, note: '' }), fix = (key, level, points) => ({ key, level, points, title: key, text: key });
// 60% of 100 devices reporting, and one Extender that isn't: 40 + 5 + 10 + 25 + 10 points are possible, and they have what's here
const cust = (x, more) => ({ n: 'Alpha', ss: {}, th: { name: 'Alpha', checkedAt: ago(1), newestScan: ago(2), devices: 100, reporting: 90, reportingPct: 90, target: 70, days: 7, score: 95, band: 'green', extenders: [], connectors: [], agentVersions: [], fixes: [],
  parts: [part('coverage', 40, 36.7), part('arriving', 5, 5), part('extenders', 20, 18), part('connectors', 25, 25), part('agents', 10, 10)], ...x }, ...more });
// Their saved days: pct(k) is the % reporting k days ago
const days = (n, pct, score = 95) => Array.from({ length: n }, (_, i) => n - 1 - i).map((k) => { const p = pct(k), cov = p < 70 ? 30 * Math.max(0, (p - 35) / 35) : 30 + (10 * (p - 70)) / 30; return { d: day(-k), s: score, p: { coverage: Math.round(cov * 10) / 10, arriving: 5, extenders: 18, connectors: 25, agents: 10 } }; });
const ahead = (c, l) => run('aheadOf(c1, l1)', { c1: c, l1: l }), flat = (l, v) => l.every((s) => s === v), steady = days(40, () => 90);

/* ---------- a fall is only carried on when it's real ---------- */
{
  const falling = days(40, (k) => 90 + k * 0.3), a = ahead(cust(), falling);
  assert(a.falls && Math.abs(a.fall.day - 0.3) < 0.03, 'half a point here and there: it finds the pace');
  assert(a.none[0] === 95 && a.none[39] < 95 && a.none.every((s, i) => !i || s <= a.none[i - 1]), 'today is today\'s score, and it only goes down');
  assert(flat(a.none.slice(39), a.none[39]), 'carried on for as long as it was seen, 39 days, then held level');
  assert(a.jobs.some((j) => j.key === 'devices') && a.help[90] > a.none[90], 'and our help is getting those devices back');

  for (const [why, l] of [['nothing has changed', steady], ['one bad day', days(40, (k) => (k === 0 ? 60 : 90))], ['one odd day in the middle', days(40, (k) => (k === 12 ? 40 : 90))], ['a rise', days(40, (k) => 90 - k * 0.3)], ['a fall that stopped two weeks ago', days(40, (k) => (k < 15 ? 90 : 90 + (k - 15) * 0.3))], ['a wobble', days(40, (k) => 90 + (k % 2))]]) {
    const b = ahead(cust(), l); assert(!b.falls && flat(b.none, 95), `not a fall: ${why}`); }
  const short = ahead(cust(), falling.slice(-13)); assert(short.fall.short && !short.falls && flat(short.none, 95), 'under two weeks of readings: it says so, and carries nothing on');
  assert(!ahead(cust(), falling.map((h) => ({ d: h.d, s: h.s }))).falls, 'days saved before ORBIT kept points say nothing');
  assert(!ahead(cust({ base: { target: 70, days: 7 }, days: 30 }), falling).falls, "their own window isn't the one the days were saved with");
}

/* ---------- dates that are already set ---------- */
{
  const at = (a, re) => (a.events.find((e) => re.test(e.t)) || {}).day, all = (x, more) => ahead(cust(x, more), steady);
  const c = all({ agentVersions: [{ version: '6.8', devices: 1200, support: 'ending', supportLabel: 'Support ends 31 Dec 2026 (in 3 days)' }, { version: '6.4', devices: 40, support: 'ending', supportLabel: 'Support ends 31 Dec 2026 (in 3 days)' }, { version: '7.5', devices: 9, support: 'supported', supportLabel: 'Supported' }] }, { ss: { renews: day(41) } });
  eq([at(c, /^Flexera stops supporting the agent on 1,240 devices$/), at(c, /^They renew$/)], [3, 41], 'agents losing support, added up, and their renewal'); assert(flat(c.none, 95), 'neither changes the score by itself');
  eq([all({}, { ss: { renews: day(120) } }).events, all({}, { ss: { renews: day(-4) } }).events], [[], []], 'nothing past 90 days, and nothing that has been');

  const con = (lastSync, level, more) => all({ connectors: [{ name: 'AWS', kind: 'SaaS / cloud', lastSync, ...more }, { name: 'M365', kind: 'SaaS / cloud', lastSync: ago(3) }], parts: [part('coverage', 40, 36.7), part('arriving', 5, 5), part('extenders', 20, 18), part('connectors', 25, 18.75), part('agents', 10, 10)], score: 88, fixes: level ? [fix('connector|AWS', level, 6)] : [] });
  const q = con(ago(96), 'amber'); eq([at(q, /^AWS connector: a week with nothing new/), q.none[2], q.none[3], q.none[90]], [3, 88, 82, 82], 'a connector that has gone quiet loses its other half a week after it last worked'); eq(q.jobs[0].key, 'connector|AWS', 'so it comes first');
  assert(con(ago(10)).none[90] === 88 && con(ago(200), 'red').none[90] === 88 && con(ago(96), 'red').none[90] === 88, 'one that works has nothing to lose, and one that earns nothing can\'t lose it twice');
  eq(all({ checkedAt: ago(90), newestScan: ago(91), connectors: [{ name: 'AWS', lastSync: ago(92) }], fixes: [fix('connector|AWS', 'amber', 6)] }).events, [], 'a late reading never makes a customer look quiet');

  const late = all({ newestScan: ago(30), parts: [part('coverage', 40, 36.7), part('arriving', 5, 2.5), part('extenders', 20, 18), part('connectors', 25, 25), part('agents', 10, 10)], score: 92, fixes: [fix('arriving|scans', 'amber', 3)] });
  eq([at(late, /^No new scans for 3 days/), late.none[90], late.jobs[0].key], [2, 90, 'arriving|scans'], 'scans that have slowed down stop counting after 3 days');
  const gone = all({ newestScan: ago(97), parts: [part('coverage', 40, 36.7), part('arriving', 5, 0), part('extenders', 20, 18), part('connectors', 25, 25), part('agents', 10, 10)], score: 90, fixes: [fix('arriving|scans', 'red', 5)] });
  eq(at(gone, /^No new scans for 7 days, so no device counts as reporting/), 3, 'and after 7 days with none, nothing is reporting'); assert(gone.none[3] <= 60 && gone.help[7] >= 90, 'which is a big drop, and starting them again brings it all back');
  assert(flat(ahead(cust({ newestScan: undefined }), steady).none, 95), 'an older reading doesn\'t say when, so it says nothing');
}

/* ---------- with our help ---------- */
{
  const x = { reportingPct: 60, reporting: 60, score: 63, band: 'amber', parts: [part('coverage', 40, 21.4), part('arriving', 5, 5), part('extenders', 20, 10), part('connectors', 25, 18.75), part('agents', 10, 8)], fixes: [fix('coverage|inventory', 'red', 9), fix('extender|EXT-1', 'red', 10), fix('connector|AWS', 'amber', 6), fix('agents|older', 'amber', 2)] };
  const c = cust(x), a = ahead(c, steady), reach = run('reachOf(c1.th).score');
  eq([a.none[0], a.help[0], a.help[90]], [63, 63, reach], 'it starts at today\'s score and ends at the one Technical health promises'); assert(reach > 63);
  eq(a.jobs.map((j) => j.day), a.jobs.map((_, i) => (i + 1) * 7), 'one job a week'); assert(a.jobs.length > 2 && a.jobs.every((j, i) => !i || j.pts <= a.jobs[i - 1].pts), 'the biggest gain first');
  assert(a.help.every((s, i) => s >= a.none[i] && s <= reach && Number.isInteger(s)) && a.none.every(Number.isInteger), 'help never looks worse than doing nothing, or better than the promise');
  const many = ahead(cust({ ...x, fixes: Array.from({ length: 20 }, (_, i) => fix(`extender|EXT-${i}`, 'red', 1)) }), steady); assert(many.jobs.length === 20 && many.jobs[19].day <= 84, 'a long list still fits in the 90 days');
  const none = ahead(cust({ parts: [part('coverage', 40, null), part('arriving', 5, null), part('extenders', 20, 20), part('connectors', 25, null), part('agents', 10, null)], reportingPct: null, score: 100 }), steady); assert(flat(none.none, 100) && flat(none.help, 100), 'nothing measured, nothing guessed');
}

/* ---------- what it says ---------- */
{
  const l = days(40, (k) => 90 + k * 0.3), low = (pct, score, x) => cust({ reportingPct: pct, reporting: pct, score, parts: [part('coverage', 40, pct < 70 ? 30 * (pct - 35) / 35 : 30 + (pct - 70) / 3), part('arriving', 5, 5), part('extenders', 20, 18), part('connectors', 25, 25), part('agents', 10, 10)], ...x }), warn = (c, m) => { run('l2 = l1; 1', { c1: c, l1: m }); return run('aheadSoon(c1, aheadOf(c1, l1))'); };
  const c = cust();
  // 75% reporting, losing 0.6% a day: under the 70% target on the 9th day, 6 January
  eq(warn(low(75, 90), days(30, (k) => 75 + k * 0.6)), { t: 'No longer healthy by 6 January if nobody acts', day: 9 }, 'the warning on Technical health, with the day');
  const deep = warn(low(65, 74, { capped: true }), days(30, (k) => 65 + k * 0.6)); assert(/^Down to \d\d by \d+ January if nobody acts$/.test(deep.t) && deep.day > 20, 'a fall of 5 or more that stays the same colour'); eq(warn(cust(), l), null, 'a small one that changes nothing isn\'t worth a warning'); assert.strictEqual(run('aheadSoon(c1, aheadOf(c1, l1))', { c1: c, l1: steady }), null, 'and none when nothing is wrong');
  page.CV = { hist: l, tab: 'trail' }; page.CUSTX = c; run('globalThis.CV = CV; HEALTH.Alpha = CUSTX.th; 1');
  const html = vm.runInContext('trailTab(CUSTX)', page), words = html.replace(/<path[^>]*>/g, '');
  assert(!/undefined|NaN|null|\[object/.test(words) && /id="ovr" min="-39" max="90"/.test(html) && html.includes('How ORBIT works this out') && /devices have been dropping off for 39 days/i.test(html), 'the whole tab, and how it was worked out');
  assert(html.includes('<div class="cl-pack"><button data-pack="Alpha">') && html.includes('Review packs'), 'Save review pack is here, now their page has no Present button (28 Dec 2026)');
  for (let d = -39; d <= 90; d++) assert(!/undefined|NaN|null/.test(JSON.stringify(run('ovRead(CUSTX, CV.ov.l, CV.ov.a, d1)', { d1: d }))), `every day has words: ${d}`);
  eq([run('ovRead(CUSTX, CV.ov.l, CV.ov.a, 0).rel'), run('ovRead(CUSTX, CV.ov.l, CV.ov.a, 1).rel'), run('ovRead(CUSTX, CV.ov.l, CV.ov.a, -1).rel'), run('ovRead(CUSTX, CV.ov.l, CV.ov.a, -5).two')], ['Today', 'In 1 day', '1 day ago', false]);
  page.CV.hist = []; const first = vm.runInContext('trailTab(CUSTX)', page); assert(/id="ovr" min="0" max="90"/.test(first) && first.includes('It has 1 day so far'), 'a customer\'s first day still has a future, and says what ORBIT is waiting for');
  c.n = '<b>Alpha'; page.CV.hist = steady; c.th.connectors = [{ name: '<img src=x>', lastSync: ago(96) }]; c.th.fixes = [fix('connector|<img src=x>', 'amber', 6)]; assert(!vm.runInContext('trailTab(CUSTX)', page).includes('<img src=x>'), 'a name from Snow Atlas is written safely');
}

/* ---------- was it right? ---------- */
{
  const check = (l) => run('aheadCheck(c1, l1)', { c1: cust({ score: l[l.length - 1].s }), l1: l }), l = days(60, (k) => 90 + k * 0.15).map((h, i, m) => ({ ...h, s: Math.round((100 * Object.values(h.p).reduce((s, v) => s + v, 0)) / 100) })), r = check(l);
  assert(r && Math.abs(r.said - r.is) <= 1, 'a steady fall: what it would have said two weeks ago is what happened'); assert.strictEqual(check(steady), null, 'nothing to check when nothing was falling');
}

/* ---------- rules that must not drift ---------- */
{
  const cs = read(__dirname, '..', 'src', 'Orbit.Core', 'TechHealth.cs'), A = run('AHEAD');
  assert(cs.includes(`last > ${A.conGone} ? 0`) && cs.includes(`last <= ${A.conQuiet} ? 1 : 0.5`) && cs.includes(`age <= ${A.scanLate} ? ArrivingMax : age <= ${A.scanGone} ? ArrivingMax / 2 : 0`), 'KEEP IN STEP: the hours are the ones the score uses');
  assert(cs.includes('"newestScan", Json.Str(snap, "newestScan")'), 'and the reading says when the newest scan was');
  // Customers never see a score, or a guess at one: nothing they're shown uses this
  for (const f of ['teams/sam-technical/present-customer.js', 'teams/sam-technical/health-pack.js', 'teams/sam-technical/team-day.js', 'teams/customer-journey/journey-report.js', 'pages/present.js']) if (fs.existsSync(path.join(dir, f))) assert(!/ahead(?:Of|Soon|Check|Days)|trailTab|overCard|soonLine|With our help, they're/.test(read(dir, f)), `${f} never uses what's coming`);
  const html = read(dir, 'index.html'); assert(html.indexOf('pages/customer/ahead.js') > 0 && html.indexOf('pages/customer/ahead.js') < html.indexOf('pages/customer/trail.js') && html.includes('styles/32-over-time.css'), 'and it\'s on the page');
}
console.log('ahead: ok');