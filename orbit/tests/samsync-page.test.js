// Checks the page next to SAMSync: no made-up customers, cases or demo health, and SAMSync's projects decide who is "Being set up". build.ps1 runs it: node tests/samsync-page.test.js
const assert = require('assert'), fs = require('fs'), path = require('path'), vm = require('vm');

const dir = path.join(__dirname, '..', 'web', 'northstar');
// The page's files in index.html's order, with a stand-in for the rest of the page. signin is what PageBundle.cs puts in the meta tag ('' on a PC)
function open(signin) {
  const fetched = [], page = {
    console, fetched, location: { hash: '', pathname: '/', search: '' }, history: { replaceState() {} },
    document: { querySelector: (s) => (s === 'meta[name="orbit-signin"]' && signin ? { content: signin } : null), addEventListener() {}, getElementById: () => null },
    fetch: (u) => { fetched.push(u); return new Promise(() => {}); }, setTimeout() {},
    // from files this test doesn't load
    applyAlign() {}, CSET: {}, ALIGN: {}, SYNCC: [['ACC1', '', 'Made-up']], TEAMS: [], S: { view: 'brief' },
    custBadge: () => '', presentBtn: () => '', softcatTeam: () => '', custPeople: () => '', casesCard: () => '', openRaised: () => [],
    draw() {}, outsideEnter() {}, api: () => new Promise(() => {}),
  };
  vm.createContext(page);
  vm.runInContext('let TH = null;', page);   // technical-health.js
  for (const f of ['shared/sample-data.js', 'shared/helpers.js', 'pages/customer/in-setup.js', 'shared/platforms.js', 'teams/sam-technical/projects.js', 'teams/sam-technical/duj.js', 'shared/samsync.js', 'start.js'])
    vm.runInContext(fs.readFileSync(path.join(dir, f), 'utf8'), page, { filename: f });
  return { page, run: (code, more) => { Object.assign(page, more); return vm.runInContext(code, page); } };
}
const feed = { v: 1, ok: true, customers: [
  { n: 'Feed One', active: true, plats: ['Snow Atlas'], contacts: [], projects: [{ name: 'Snow Atlas install', status: 'InProgress', work: 'Install', who: 'Alex <b>Reed</b>', open: true }] },
  { n: 'Feed Two', active: true, plats: ['Xensam'], contacts: [], projects: [{ name: 'Old job', status: 'Complete', who: 'Sam', open: false }] },
  { n: 'Feed Three', active: true, plats: ['SLM / SPE'], contacts: [], am: 'Ann Lee', managed: true, intel: 'Ian Analyst', cjt: 'Cara Jones' },
] };

/* ---------- next to SAMSync ---------- */
{
  const { page, run } = open('samsync');
  run('takeSamSync(f0)', { f0: feed });
  assert.deepStrictEqual([...run('allCust().map((c) => c.n)')], ['Feed One', 'Feed Two', 'Feed Three'], 'only SAMSync customers, no made-up Contoso');
  assert.strictEqual(run('CASES.length'), 0, 'no made-up cases');
  assert.strictEqual(run('SYNCC.length'), 0, 'nothing made-up to pick in Sources');
  assert.deepStrictEqual(page.fetched, [], "the demo health file isn't fetched");
  assert(run('TH && !TH.demo && TH.customers.length === 0 && Array.isArray(TH.base)'), 'TH is empty and not a demo, so real readings still land in it');
  assert(run("!dujOf(find('Feed Three')) && dujSection() === '' && CLOSED.length === 0"), 'no sample DUJ or signed-off project');

  // Being set up: only with an open project in SAMSync
  assert(!run("inSetup(find('Feed Two'))") && !run("inSetup(find('Feed Three'))"), 'no reading and no open project opens the normal page');
  assert(run("inSetup(find('Feed One'))"), 'an open project means being set up');
  assert(!run("(find('Feed One').th = { score: 80 }, inSetup(find('Feed One')))"), 'a reading wins over the project'); run("find('Feed One').th = null");
  const p = run("projOf(find('Feed One'))");
  assert.strictEqual(p.scope, 'Snow Atlas install'); assert.strictEqual(p.status, 'InProgress'); assert(!p.p, "no platform, so linkTH never holds back a real reading");
  assert.strictEqual(run('nextTask(p0)', { p0: p }), 'InProgress in SAMSync'); assert.strictEqual(run('stage(p0)', { p0: p }), 'InProgress');
  const html = run("setupPage(find('Feed One'))");
  assert(html.includes('Snow Atlas install') && html.includes('Alex &lt;b&gt;Reed&lt;/b&gt;') && !/undefined|NaN/.test(html), 'the setup page shows the project, safely, without tasks');
  assert(!run("projOf(find('Feed Two'))"), 'a closed project is not open');
  // Issue #24: the account manager, services, contacts and aligned consultant are only SAMSync's
  assert.strictEqual(run("find('Feed Three').am"), 'Ann Lee', "the account manager is SAMSync's");
  assert.deepStrictEqual({ ...run("CSET['Feed Three']") }, { intel: true, intelName: 'Ian Analyst', cjt: true, cjtName: 'Cara Jones' }, 'the managed service and both contacts come from SAMSync');
  assert.deepStrictEqual({ ...run("CSET['Feed Two']") }, { intel: false, intelName: '', cjt: false, cjtName: '' }, 'nothing in SAMSync means nothing here, whatever was chosen before');
  run("ALIGN['Feed One'] = 'Old Choice'; ALIGN['Feed Two'] = 'Kept'; takeSamSync(f0)", { f0: feed });
  assert(!('Feed One' in page.ALIGN) && page.ALIGN['Feed Two'] === 'Kept', "the open project's consultant wins; with no open project ORBIT's choice stays");
  // Owner decision H(b): their platforms are SAMSync's products. An override ORBIT saved before no longer changes them
  run("SAVED.plats = { 'Feed Two': ['Snow Atlas'] }; takeSamSync(f0)", { f0: { ...feed, v: 3 } });
  assert.deepStrictEqual([...run("find('Feed Two').plats")], ['Xensam'], "the platforms are SAMSync's"); run('SAVED.plats = {}');
  // A second read replaces SAMSync's projects instead of adding them again
  run('takeSamSync(f0)', { f0: { ...feed, v: 2 } }); assert.strictEqual(run('PROJ.length'), 1, 'projects are not joined twice');
  run('takeSamSync(null)'); assert.strictEqual(run('PROJ.length'), 0, 'signing out forgets them');
}

/* ---------- on a PC, the sample stays so ORBIT can be looked around ---------- */
{
  const { page, run } = open('');
  assert(run("allCust().some((c) => c.n === 'Contoso Ltd') && CASES.length > 0"), 'the made-up customer and cases are there');
  assert.deepStrictEqual(page.fetched, ['../data/tech-health.json'], 'the demo health file is fetched');
}
console.log('Next-to-SAMSync page checks passed');
