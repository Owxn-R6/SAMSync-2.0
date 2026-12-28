// Checks How ORBIT works: what the page says, and the lights on it (flowPlan and flowSteps in web/northstar/pages/how-orbit-works.js). build.ps1 runs it: node tests/how-it-flows.test.js
const assert = require('assert'), fs = require('fs'), path = require('path'), vm = require('vm'), web = path.join(__dirname, '..', 'web', 'northstar'), read = (f) => fs.readFileSync(path.join(web, f), 'utf8');

// The real teams, with only the parts this page reads
const TEAMS = ['sam-technical', 'sam-intelligence', 'delivery', 'aternity-dex', 'customer-journey', 'finops'].map((f) => { const t = read(`teams/${f}/team.js`); return { k: t.match(/\{ k: '(\w+)'/)[1], n: t.match(/, n: '([^']+)'/)[1], c: t.match(/, c: '([^']+)'/)[1], how: vm.runInNewContext(`(${t.match(/\n  how: (\{.*\}),/)[1]})`) }; });
// A line made of straight pieces, which measures itself the way the browser's do
const line = () => { let pts = []; const len = (i) => Math.hypot(pts[i + 1][0] - pts[i][0], pts[i + 1][1] - pts[i][1]);
  return { setAttribute: (k, d) => { pts = d.slice(1).split('L').map((p) => p.split(',').map(Number)); }, getTotalLength: () => pts.slice(1).reduce((sum, p, i) => sum + len(i), 0),
    getPointAtLength: (at) => { let i = 0; while (i < pts.length - 2 && at > len(i)) { at -= len(i); i++; } const k = Math.max(0, Math.min(1, at / len(i))); return { x: pts[i][0] + (pts[i + 1][0] - pts[i][0]) * k, y: pts[i][1] + (pts[i + 1][1] - pts[i][1]) * k }; } }; };
let customers = [], cases = [];
const ME = { areas: TEAMS.map((T) => T.k) };
const page = { ME, TEAMS, BESIDE_SAMSYNC: true, wm: () => 'ORBIT', menuName: (T) => T.n, allCust: () => customers, scored: (c) => c.score != null, snCases: () => cases, lightGL: {}, lightSoft: false, lightStill: () => false, addEventListener() {}, document: { addEventListener() {}, createElementNS: line } };
vm.createContext(page); vm.runInContext(read('pages/how-orbit-works.js'), page, { filename: 'how-orbit-works.js' });
const get = (x) => vm.runInContext(x, page), copy = (x) => JSON.parse(JSON.stringify(x)), SRC = copy(get('P_SRC')), FROM = copy(get('P_FROM')), TURN = get('FLOW_MS'), N = get('FLOW_N'), plan = (srcs) => { page.l = srcs; return copy(get('flowPlan(P_FROM, TEAMS, l)')); }, boxes = (p, side) => [...new Set(p.filter((x) => x.side === side).map((x) => x.k))];
const only = (...on) => SRC.map((s) => [s[0], s[1], s[2], s[3], on.includes(s[0]) ? undefined : 1]);

{ // Every source is in one of the three boxes, once, and every team says what it gets and is fed by sources that exist
  assert.deepStrictEqual(FROM.flatMap((f) => f[4]).sort(), SRC.map((s) => s[0]).sort());
  for (const T of TEAMS) { assert(/^(sees|gets) [^.]+$/.test(T.how.says), `${T.n} finishes the sentence, with no full stop of its own`); for (const k of T.how.feeds) assert(SRC.some((s) => s[0] === k), `${T.n} is fed by ${k}, which isn't on the page`); }
}
{ // A team you can't open is shown muted with a note, and can't be clicked
  ME.areas = [TEAMS[0].k]; const html = get('platform()'); assert.strictEqual((html.match(/data-team-go=/g) || []).length, 1); assert.strictEqual((html.match(/Not in your access/g) || []).length, TEAMS.length - 1); assert.strictEqual((html.match(/data-to=/g) || []).length, TEAMS.length, 'every team still has its line'); ME.areas = TEAMS.map((T) => T.k);
}
{ // It never says more than is true: what's read today and what's still coming are both named, and a count only shows once something has come across
  customers = []; cases = []; const words = (h) => h.replace(/<[^>]+>/g, ' ').replace(/\s+/g, ' ').trim(), foot = words(get('platform()').split('class="flown')[1].split('>').slice(1).join('>')), [now, soon] = foot.split('Coming');
  for (const s of SRC) assert((s[4] ? soon : now).includes(s[1]) && !(s[4] ? now : soon).includes(s[1]), `${s[1]} is in the right half of: ${foot}`);
  assert(!get('platform()').includes('class="now"'), 'nothing has come across yet, so nothing is claimed'); customers = [{ score: 80 }, { score: 41 }, {}]; cases = [{}]; const html = get('platform()'), box = (k) => words(html.split(`data-from="${k}">`)[1].split('</div>')[0]);
  assert(box('plat').endsWith('2 customers')); assert(box('snow').endsWith('1 open case')); assert(box('samsync').endsWith('3 customers')); assert.strictEqual(html.split('data-team-go=').length - 1, TEAMS.length, 'every team opens');
  page.BESIDE_SAMSYNC = false; assert(!get("pNow('samsync')"), "on a PC nothing comes from Sync, so it doesn't say so"); page.BESIDE_SAMSYNC = true;
}
{ // Only a box ORBIT really reads something from sends lights, and only a team fed by one gets them
  assert.deepStrictEqual(boxes(plan(only('cco')), 'from'), ['plat']); assert.deepStrictEqual(boxes(plan(only('cco')), 'to').sort(), TEAMS.filter((T) => T.how.feeds.includes('cco')).map((T) => T.k).sort()); assert.deepStrictEqual(plan(only()), []);
  assert.deepStrictEqual(boxes(plan(SRC), 'from'), FROM.filter((f) => f[4].some((k) => !SRC.find((s) => s[0] === k)[4])).map((f) => f[0]));
}
{ // The lights on a line are spread through the turn, never bunched together, and always start the same way, so the page looks the same each time
  const p = plan(SRC); assert.deepStrictEqual(p, plan(SRC));
  for (const id of new Set(p.map((x) => `${x.side}-${x.k}`))) { const l = p.filter((x) => `${x.side}-${x.k}` === id).map((x) => x.at % TURN).sort((a, b) => a - b), n = N[id.split('-')[0]]; assert.strictEqual(l.length, n); l.forEach((at, i) => { const gap = (l[(i + 1) % n] - at + TURN) % TURN; assert(gap > TURN / n * 0.3 && gap < TURN / n * 1.7, `${id}: ${l}`); }); }
  assert(p.length <= 60, 'few enough for any laptop');
}
{ // Along a line that turns corners: it starts and ends where the line does, never spins the long way round, fades in and out, and only moves what a graphics chip can move by itself
  page.d = 'M300,0L300,80L0,80L0,20'; page.ms = 2600; const s = copy(get('flowSteps(d, ms)')), turn = s.map((x) => +x.transform.match(/rotate\((-?[\d.]+)deg/)[1]);
  assert(s[0].transform.startsWith('translate(300.0px, 0.0px)') && s[s.length - 1].transform.startsWith('translate(0.0px, 20.0px)')); assert.strictEqual(s[0].opacity, 0); assert.strictEqual(s[s.length - 1].opacity, 0);
  assert(s.every((x, i) => !i || x.offset >= s[i - 1].offset)); assert.strictEqual(s[0].offset, 0); assert.strictEqual(s[s.length - 1].offset, 1); assert(turn.every((x, i) => !i || Math.abs(x - turn[i - 1]) <= 90), `it never spins: ${turn}`);
  assert.deepStrictEqual([...new Set(s.flatMap(Object.keys))].sort(), ['offset', 'opacity', 'transform']);
}
{ // It's still when the menu says Still, and when there's no graphics chip, because then the menu has no Still button to stop it with
  assert.strictEqual(get('flowStill()'), false); page.lightStill = () => true; assert.strictEqual(get('flowStill()'), true); page.lightStill = () => false; page.lightGL = null; assert.strictEqual(get('flowStill()'), true);
  page.lightGL = {}; page.lightSoft = true; assert.strictEqual(get('flowStill()'), true, 'never on the processor, even after play (#430)'); page.lightSoft = false;
}
{ // KEEP IN STEP: the length of a light's tail
  const css = read('styles/18-how-orbit-works-loop.css'), tail = get('TAIL'); assert(css.includes(`width: ${tail}px; height: 4px; margin: -2px 0 0 -${tail}px;`), 'the tail is as long in the stylesheet as in the code');
}
console.log('How ORBIT works checks passed');
