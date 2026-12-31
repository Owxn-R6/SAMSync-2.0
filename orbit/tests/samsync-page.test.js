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
    linkBtn: () => '', custBadge: () => '', softcatTeam: () => '', custPeople: () => '', casesCard: () => '', openRaised: () => [], jnSwap: () => '', mnHelpBtn: () => '', mnCan: () => false, mnAsks: () => [], mnOn: () => '',
    draw() {}, outsideEnter() {}, api: () => new Promise(() => {}),
  };
  vm.createContext(page);
  vm.runInContext('let TH = null;', page);   // technical-health.js
  for (const f of ['shared/sample-data.js', 'shared/helpers.js', 'pages/customer/in-setup.js', 'shared/platforms.js', 'teams/sam-technical/projects.js', 'teams/sam-technical/duj.js', 'teams/customer-journey/journey.js', 'pages/customer/meeting-brief.js', 'shared/samsync.js', 'start.js'])
    vm.runInContext(fs.readFileSync(path.join(dir, f), 'utf8'), page, { filename: f });
  return { page, run: (code, more) => { Object.assign(page, more); return vm.runInContext(code, page); } };
}
const feed = { v: 1, ok: true, customers: [
  { n: 'Feed One', active: true, plats: ['Snow Atlas'], contacts: [], projects: [{ name: 'Yearly check', status: 'New', work: 'Healthcheck', who: '', open: true },
    { name: 'Snow Atlas install', status: 'In Progress', work: 'Implementation', who: 'Alex <b>Reed</b>', open: true, wait: 'the <i>server</i> list', due: '2027-01-14', steps: [{ name: 'Kick-off', done: true }, { name: 'Install the agents', done: false, now: true }, { name: 'Sign-off', done: false }], note: { text: 'Went <b>well</b>', at: '2026-12-20T09:00:00Z', who: 'Alex' } }] },
  { n: 'Feed Two', active: true, plats: ['Xensam'], contacts: [], projects: [{ name: 'Old job', status: 'Completed', work: 'Implementation', who: 'Sam', open: false, finished: new Date(Date.now() - 5 * 864e5).toISOString().slice(0, 10) }, { name: 'Next year', status: 'New', work: 'Scoping', who: 'Sam', open: true }] },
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
  assert(run("!dujOf(find('Feed Three')) && dujSection() === ''"), 'no sample DUJ');
  assert.deepStrictEqual([...run("justDone().map((p) => p.c + ': ' + p.scope)")], ['Feed Two: Old job'], 'signed off comes from the finished project in SAMSync');
  assert(run("signedNote(find('Feed Two'))").includes('was signed off') && run("signedNote(find('Feed One'))") === '', 'and their page says so for a week');

  // Being set up: only with an open project in SAMSync
  assert(!run("inSetup(find('Feed Two'))") && !run("inSetup(find('Feed Three'))"), 'only an implementation or migration means being set up: scoping, a healthcheck or nothing open is the normal page');
  assert(run("inSetup(find('Feed One'))"), 'an open project means being set up');
  assert(!run("(find('Feed One').th = { score: 80 }, inSetup(find('Feed One')))"), 'a reading wins over the project'); run("find('Feed One').th = null");
  const p = run("projOf(find('Feed One'))");
  assert.strictEqual(p.scope, 'Snow Atlas install'); assert.strictEqual(p.status, 'In Progress'); assert(!p.p, "no platform, so linkTH never holds back a real reading");
  assert.strictEqual(run('nextTask(p0)', { p0: p }), 'Waiting for the <i>server</i> list', 'what we need from them comes first'); assert.strictEqual(run('stage(p0)', { p0: p }), '1 of 3 done');
  assert.strictEqual(run('nextTask(p0)', { p0: { ...p, wait: '' } }), 'Install the agents'); assert.strictEqual(run('nextTask(p0)', { p0: { status: 'New' } }), 'New', 'no steps yet: its status in SAMSync');
  const html = run("setupPage(find('Feed One'))");
  assert(html.includes('Snow Atlas install') && html.includes('Alex &lt;b&gt;Reed&lt;/b&gt;') && html.includes('Install the agents') && html.includes('the &lt;i&gt;server&lt;/i&gt; list') && html.includes('Went &lt;b&gt;well') && !/undefined|NaN|<i>server/.test(html), 'the setup page shows the project, its steps, what we need and the last note, safely');
  assert.strictEqual(run("projOf(find('Feed Two')).scope"), 'Next year', 'a closed project is not open');
  // Issue #24: the account manager, services, contacts and aligned consultant are only SAMSync's
  assert.strictEqual(run("find('Feed Three').am"), 'Ann Lee', "the account manager is SAMSync's");
  assert.deepStrictEqual({ ...run("CSET['Feed Three']") }, { intel: true, intelName: 'Ian Analyst', cjt: true, cjtName: 'Cara Jones' }, 'the managed service and both contacts come from SAMSync');
  assert.deepStrictEqual({ ...run("CSET['Feed Two']") }, { intel: false, intelName: '', cjt: false, cjtName: '' }, 'nothing in SAMSync means nothing here, whatever was chosen before');
  run("ALIGN['Feed One'] = 'Old Choice'; ALIGN['Feed Three'] = 'Kept'; takeSamSync(f0)", { f0: feed });
  assert(!('Feed One' in page.ALIGN) && page.ALIGN['Feed Three'] === 'Kept', "the open project's consultant wins; with no open project ORBIT's choice stays");
  // Owner decision H(b): their platforms are SAMSync's products. An override ORBIT saved before no longer changes them
  run("SAVED.plats = { 'Feed Two': ['Snow Atlas'] }; takeSamSync(f0)", { f0: { ...feed, v: 3 } });
  assert.deepStrictEqual([...run("find('Feed Two').plats")], ['Xensam'], "the platforms are SAMSync's"); run('SAVED.plats = {}');
  // A second read replaces SAMSync's projects instead of adding them again
  run('takeSamSync(f0)', { f0: { ...feed, v: 2 } }); assert.strictEqual(run('PROJ.length'), 3, 'projects are not joined twice');
  run('takeSamSync(null)'); assert.strictEqual(run('PROJ.length'), 0, 'signing out forgets them');
}

/* ---------- on a PC, the sample stays so ORBIT can be looked around ---------- */
{
  const { page, run } = open('');
  assert(run("allCust().some((c) => c.n === 'Contoso Ltd') && CASES.length > 0"), 'the made-up customer and cases are there');
  assert.deepStrictEqual(page.fetched, ['../data/tech-health.json'], 'the demo health file is fetched');
}
// The next step and the time warning under a progress bar each need their own line, or they read as one run-on sentence
assert(/\.iprog small \{ display: block; \}/.test(fs.readFileSync(path.join(__dirname, '..', 'web', 'northstar', 'teams', 'sam-technical', 'styles', 'projects.css'), 'utf8')), 'progress notes are on separate lines');
console.log('Next-to-SAMSync page checks passed');
