// Checks the lights on How ORBIT works (flowPlan and flowSteps in web/northstar/pages/how-orbit-works.js). build.ps1 runs it: node tests/how-it-flows.test.js
const assert = require('assert'), fs = require('fs'), path = require('path'), vm = require('vm'), web = path.join(__dirname, '..', 'web', 'northstar'), read = (f) => fs.readFileSync(path.join(web, f), 'utf8');

// The real teams, with only the parts this page reads
const TEAMS = ['sam-technical', 'sam-intelligence', 'delivery', 'aternity-dex', 'customer-journey', 'finops'].map((f) => { const t = read(`teams/${f}/team.js`); return { k: t.match(/\{ k: '(\w+)'/)[1], n: t.match(/, n: '([^']+)'/)[1], c: t.match(/, c: '([^']+)'/)[1], how: vm.runInNewContext(`(${t.match(/\n  how: (\{.*\}),/)[1]})`) }; });
// A line made of straight pieces, which measures itself the way the browser's do
const line = () => { let pts = []; const len = (i) => Math.hypot(pts[i + 1][0] - pts[i][0], pts[i + 1][1] - pts[i][1]);
  return { setAttribute: (k, d) => { pts = d.slice(1).split('L').map((p) => p.split(',').map(Number)); }, getTotalLength: () => pts.slice(1).reduce((sum, p, i) => sum + len(i), 0),
    getPointAtLength: (at) => { let i = 0; while (i < pts.length - 2 && at > len(i)) { at -= len(i); i++; } const k = Math.max(0, Math.min(1, at / len(i))); return { x: pts[i][0] + (pts[i + 1][0] - pts[i][0]) * k, y: pts[i][1] + (pts[i + 1][1] - pts[i][1]) * k }; } }; };
let customers = [], cases = [];
const page = { TEAMS, BESIDE_SAMSYNC: true, wm: () => 'ORBIT', allCust: () => customers, scored: (c) => c.score != null, snCases: () => cases, lightGL: {}, lightSoft: false, lightStill: () => false, addEventListener() {}, document: { addEventListener() {}, createElementNS: line } };
vm.createContext(page); vm.runInContext(read('pages/how-orbit-works.js'), page, { filename: 'how-orbit-works.js' });
const get = (x) => vm.runInContext(x, page), copy = (x) => JSON.parse(JSON.stringify(x)), SRC = copy(get('P_SRC')), TEAM = copy(get('P_TEAM')), TURN = get('FLOW_MS'), [LEAST, MOST] = get('FLOW_BACK'), plan = (srcs) => { page.l = srcs; return JSON.parse(JSON.stringify(get('flowPlan(l, P_TEAM)'))); };
const only = (...on) => SRC.map((s) => [s[0], s[1], s[2], s[3], on.includes(s[0]) ? undefined : 1]);

{ // Every source a team says it's fed by is on the page, or its line would light up from nowhere
  for (const t of TEAM) for (const k of t[3]) assert(SRC.some((s) => s[0] === k), `${t[1]} is fed by ${k}, which isn't on the page`);
}
{ // Only a source that's connected sends a light, and only it can glow or show how much has come across
  const live = SRC.filter((s) => !s[4]).map((s) => s[0]); assert.deepStrictEqual(plan(SRC).src.map((x) => x.k), live);
  customers = [{ score: 80 }, { score: 41 }, {}]; cases = [{}]; const box = Object.fromEntries(get('platform()').split('data-src="').slice(1).map((x) => [x.split('"')[0], x.split('</div></div>')[0] + x.split('</div>').slice(1, 2)]));
  for (const s of SRC) assert.strictEqual(box[s[0]].includes('class="gl"'), live.includes(s[0]), `${s[1]} glows only when it's connected`);
  const now = (k) => get(`pNow('${k}')`).replace(/<[^>]+>/g, ' ').replace(/\s+/g, ' ').trim();
  assert.strictEqual(now('atlas'), '2 customers'); assert.strictEqual(now('snow'), '1 open case'); assert.strictEqual(now('samsync'), '3 customers'); assert.strictEqual(now('cco'), '');
  customers = []; cases = []; for (const k of live) assert.strictEqual(now(k), '', 'nothing has come across yet, so nothing is claimed');
  page.BESIDE_SAMSYNC = false; customers = [{ score: 80 }]; assert.strictEqual(now('samsync'), '', "on a PC nothing comes from SAMSync, so it doesn't say so"); page.BESIDE_SAMSYNC = true;
}
{ // However many sources are connected: each light is home before the next one leaves on the same line, the engine starts as the first lands, teams follow the last step, and the light going back
  // lands exactly as SAMSync's next one leaves, after every team has finished
  for (let more = 0; more <= SRC.length; more++) {
    const srcs = SRC.map((s, i) => [s[0], s[1], s[2], s[3], s[4] && i >= more ? 1 : undefined]), p = plan(srcs), sam = p.src.find((x) => x.k === 'samsync');
    for (const x of [...p.src, ...p.team, p.share, p.back]) assert(x.ms > 0 && x.ms <= TURN, 'a light takes no longer than one turn');
    assert.strictEqual(p.step[0].at, p.src[0].at + p.src[0].ms); assert(p.team[0].at > p.step[p.step.length - 1].at); assert.strictEqual(p.team.length, TEAMS.length);
    assert.strictEqual((p.back.at + p.back.ms - sam.at) % TURN, 0, 'round again without a gap'); assert(p.back.ms >= LEAST && p.back.ms <= MOST); assert(p.back.at >= Math.max(...p.team.map((x) => x.at + x.ms)));
  }
}
{ // A team nothing reaches yet gets no light, and nothing goes back round to a SAMSync that isn't connected
  const p = plan(only('cco')); assert.deepStrictEqual(p.team.map((x) => x.k), ['tech', 'finops']); assert.strictEqual(p.share, null, "Customer Journey has nothing yet, so there's no score to share with it"); assert.strictEqual(p.back, null);
  const none = plan(only()); assert.deepStrictEqual([none.src, none.team, none.share, none.back], [[], [], null, null]);
}
{ // Along a line that turns corners: it starts and ends where the line does, never spins the long way round, fades in and out, and only moves what a graphics chip can move by itself
  page.d = 'M300,0L300,80L0,80L0,20'; page.ms = 2600; const s = JSON.parse(JSON.stringify(get('flowSteps(d, ms)'))), turn = s.map((x) => +x.transform.match(/rotate\((-?[\d.]+)deg/)[1]);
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
