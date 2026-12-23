// Checks the page next to SAMSync uses SAMSync's real cases and renewals, shows nothing made up on the teams with no source yet, and reads Source health
// from the admin console's connections (issue #24). build.ps1 runs it: node tests/real-data.test.js
const assert = require('assert'), fs = require('fs'), path = require('path'), vm = require('vm');

const dir = path.join(__dirname, '..', 'web', 'northstar');
// The page's files in index.html's order, with a stand-in for the rest of the page. signin is what PageBundle.cs puts in the meta tag ('' on a PC)
function open(signin) {
  const asked = [], page = {
    console, asked, location: { hash: '', pathname: '/', search: '' }, history: { replaceState() {} },
    document: { querySelector: (s) => (s === 'meta[name="orbit-signin"]' && signin ? { content: signin } : null), addEventListener() {}, getElementById: () => null },
    fetch: () => new Promise(() => {}), setTimeout() {}, requestAnimationFrame() {},
    // from files this test doesn't load
    applyAlign() {}, CSET: {}, S: { view: 'brief' }, ME: { name: 'Kim Test', home: 'tech', areas: [] }, OUTSIDE: signin,
    custBadge: () => '', presentBtn: () => '', softcatTeam: () => '', custPeople: () => '', draw() {}, quietDraw() {}, outsideEnter() {},
    api: (q) => { asked.push(q.op); return new Promise(() => {}); }, toast() {}, shut() {},
  };
  vm.createContext(page);
  vm.runInContext('let TH = null;', page);   // technical-health.js
  for (const f of ['shared/sample-data.js', 'shared/helpers.js', 'pages/customer/cases.js', 'teams/sam-technical/raise-case.js', 'pages/customer/in-setup.js', 'pages/sources/find-customer.js',
    'shared/platforms.js', 'teams/sam-technical/projects.js', 'pages/team-actions.js', 'pages/sources/sources.js', 'teams/every-team/team-numbers.js', 'teams/every-team/open-numbers.js',
    'teams/sam-technical/team.js', 'teams/delivery/team.js', 'teams/aternity-dex/team.js', 'teams/customer-journey/team.js', 'teams/finops/team.js', 'teams/sam-technical/duj.js', 'teams/every-team/engagement.js', 'shared/samsync.js', 'pages/briefing.js', 'start.js'])
    vm.runInContext(fs.readFileSync(path.join(dir, f), 'utf8'), page, { filename: f });
  return { page, run: (code, more) => { Object.assign(page, more); return vm.runInContext(code, page); } };
}
const inDays = (d) => new Date(Date.now() + d * 864e5).toISOString().slice(0, 10);
const feed = { v: 1, ok: true, access: { cases: true, projects: true }, customers: [
  { n: 'Feed One', active: true, plats: ['Snow Atlas'], contacts: [], renews: inDays(20), cases: [
    { id: 'c1', number: 'CS0000001', title: 'Connector failing', state: 'New', priority: '2 - High', who: '', updated: '2026-12-22T09:00:00Z', opened: '2026-12-20T09:00:00Z' },
    { id: 'c2', number: 'CS0000002', title: 'Extender offline', state: 'In Progress', priority: '3 - Moderate', who: 'Alex Reed', updated: '2026-12-21T09:00:00Z', opened: '2026-12-19T09:00:00Z', issue: 'extender|EXT-01' }] },
  { n: 'Feed Two', active: true, plats: ['Aternity', 'Flexera CCO'], contacts: [], renews: inDays(100) },
  { n: 'Feed Three', active: true, plats: ['Xensam'], contacts: [] },
] };

/* ---------- next to SAMSync ---------- */
{
  const { page, run } = open('samsync');
  run('takeSamSync(f0)', { f0: feed });

  // C: real cases everywhere
  assert.deepStrictEqual([...run("snCases().map((k) => k.cust + ' ' + k.number)")], ['Feed One CS0000001', 'Feed One CS0000002'], "Team actions sees SAMSync's two open cases");
  const rows = run("const a = TEAM_TECHNICAL.actions(), at = (l, h) => l.find((x) => x[0] === h)[2]; at(a.todo, 'Pick up').concat(at(a.now, 'Cases in progress'))");
  assert.deepStrictEqual([...rows.map((r) => r.s)], ['ServiceNow CS0000001 · High', 'ServiceNow CS0000002 · In Progress'], 'one row each: unassigned to pick up, assigned in progress');
  assert.strictEqual(rows[1].who, 'Alex Reed'); assert.strictEqual(rows[0].when, run("ago('2026-12-22T09:00:00Z')"), "who has it and when it was updated come from SAMSync's names");
  assert.strictEqual(run("TEAM_TECHNICAL.actions().todo.find((x) => x[0] === 'Reply')[2].length"), 0, 'no made-up "customer replied" case');
  assert.strictEqual(run("caseFor(find('Feed One'), 'extender|EXT-01').number"), 'CS0000002', "a problem's case is found among SAMSync's cases");
  assert.strictEqual(run("snOf(find('Feed One'))"), null, 'no ServiceNow ID, nothing to match');
  assert.strictEqual(run("casesOpen(find('Feed One'))"), 2);

  // E: renewals from SAMSync, and nothing made up on the teams with no source
  assert.strictEqual(run("renewsIn(find('Feed One'))"), 20);
  assert.deepStrictEqual([...run('TEAM_DELIVERY.door()')], [1, 'ELP due in the next 60 days'], 'Delivery counts the SAMSync renewal');
  assert.deepStrictEqual([...run("TEAM_DELIVERY.areas()[0][2].map((r) => r[0] + ' ' + r[2])")], ['Feed One 20 days']);
  assert.strictEqual(run("TEAM_DELIVERY.actions().todo[0][2][0].t"), 'ELP due', "a real customer's due ELP is on Delivery's list, without a made-up readiness");
  assert.strictEqual(run('TEAM_JOURNEY.door()[0]'), 1, 'Customer Journey counts the QBR due from the SAMSync renewal');
  assert.strictEqual(run("TEAM_JOURNEY.kpis()[1][3]"), '1 customer', 'renewing in 90 days');
  assert(!/undefined|NaN|null/.test(run("allCust().map((c) => TEAM_DELIVERY.cols.concat(TEAM_JOURNEY.cols, TEAM_DEX.cols, TEAM_FINOPS.cols).map((k) => k[1](c)).join('|')).join('/')")), 'the team tables show blanks, not undefined, for what SAMSync has no number for');
  assert.deepStrictEqual([...run("allCust().slice().sort(TEAM_DELIVERY.sort).map((c) => c.n)")], ['Feed One', 'Feed Two', 'Feed Three'], 'soonest renewal first, no date last');
  assert(run("dx(find('Feed Two')) === null && cloud(find('Feed Two')) === null"), 'no made-up DEX score or cloud spend for a real customer');
  assert(run("TEAM_DEX.kpis().length === 0 && TEAM_FINOPS.kpis().length === 0 && TEAM_DEX.areas().every((a) => !a[2].length) && TEAM_FINOPS.areas().every((a) => !a[2].length)"), 'DEX and FinOps show nothing made up');
  assert(run("!TEAM_FINOPS.door()[2] && !TEAM_DEX.door()[2]"), 'and their doors are not marked as sample');
  assert.deepStrictEqual([...run("[TEAM_DEX, TEAM_FINOPS, TEAM_DELIVERY].map((T) => doorLine(T.door()))")], ['Not connected yet', 'Not connected yet', '<strong>1</strong> ELP due in the next 60 days'],
    'Home says DEX and FinOps have no source, not that nothing needs attention (#346)');
  assert.strictEqual(run("doorLine([0, 'ELPs due'])"), 'Nothing needs attention', 'a connected team with nothing open');

  // Source health from the admin console's connections
  assert.strictEqual(run('srcTiles()'), null, 'nothing until the connections are read');
  run("S.view = 'sources'; S.srcv = 'src'; srcHealth()"); assert.deepStrictEqual(page.asked, ['sources'], 'opening Source health asks the service');
  run("SRCLIVE = { ok: true, read: true, sources: [{ type: 'ServiceNow', on: 1, off: 0, failing: 0, last: '2026-12-23T07:00:00Z' }, { type: 'SnowAtlas', on: 2, off: 0, failing: 1, last: '' }, { type: 'Aternity', on: 0, off: 1, failing: 0, last: '' }, { type: 'MicrosoftGraph', on: 1, off: 0, failing: 0, last: '' }] }");
  const t = run('srcTiles()');
  assert.deepStrictEqual([...t.map((x) => `${x.n} ${x.state}`)], ['ServiceNow g', 'Snow Atlas a', 'Aternity off', 'Microsoft 365 w'], 'working, failing, turned off and never synced, by name');
  assert(!run('srcTile(srcTiles()[3], 0)').includes('Healthy') && t[3].what === 'Connected, not synced yet.', 'on but never synced is not called healthy');
  assert.strictEqual(t[0].k[1][0], run("ago('2026-12-23T07:00:00Z')")); assert.strictEqual(t[1].k[1][0], 'never');
  assert(!run('srcHealth()').includes('Flexera'), 'no made-up sources');
  run('SRCLIVE = { ok: true, read: false, sources: [] }'); assert(run('srcHealth()').includes("isn't allowed"), "says so when ORBIT can't read them yet");
}

/* ---------- on a PC, the made-up customer keeps its sample numbers ---------- */
{
  const { run } = open('');
  assert(run("typeof dx(find('Contoso Ltd')) === 'number' && TEAM_DEX.kpis().length === 4 && TEAM_FINOPS.door()[0] === 6"), 'sample numbers stay for the made-up customer');
  assert(run("TEAM_DEX.door()[2] && doorLine(TEAM_DEX.door()) !== 'Not connected yet'"), 'the sample DEX door still counts');
  assert.strictEqual(run("srcTiles().length"), run('SOURCES.length'), 'Source health is the sample');
  assert.strictEqual(run("TEAM_DELIVERY.door()[0]"), 1, "Contoso's made-up renewal still counts");
}
console.log('Real cases, renewals and Source health checks passed');
