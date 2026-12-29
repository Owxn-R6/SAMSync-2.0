// Checks SAM Technical's Customer health lists every Flexera customer, with a score or without (Rob, 23 Dec 2026). build.ps1 runs it: node tests/customer-health.test.js
const assert = require('assert'), fs = require('fs'), path = require('path'), vm = require('vm');

const dir = path.join(__dirname, '..', 'web', 'northstar');
// Next to SAMSync: the page's files in index.html's order, with a stand-in for the rest of the page
const page = {
  console, location: { hash: '', pathname: '/', search: '' }, history: { replaceState() {} },
  document: { querySelector: (s) => (s === 'meta[name="orbit-signin"]' ? { content: 'samsync' } : null), querySelectorAll: () => [], addEventListener() {}, getElementById: () => null },
  fetch: () => new Promise(() => {}), setTimeout() {}, applyAlign() {}, CSET: {}, ALIGN: {}, SYNCC: [], TEAMS: [], HEALTH: {}, START: new Map(), S: {}, copy: (o) => JSON.parse(JSON.stringify(o)), linkEng() {},
  custBadge: () => '', avCol: () => '#fff', PR: {}, canRaise: () => false, softcatTeam: () => '', custPeople: () => '', draw() {}, outsideEnter() {}, api: () => new Promise(() => {}),
  menuHead: (T, k, line) => `<h1>${line}</h1>`, bar: (v) => String(v), window: { addEventListener() {} },
};
vm.createContext(page);
for (const f of ['shared/sample-data.js', 'shared/helpers.js', 'shared/help-tip.js', 'pages/customer/in-setup.js', 'pages/customer/fixes.js', 'shared/platforms.js', 'teams/sam-technical/technical-health.js', 'teams/sam-technical/projects.js', 'teams/sam-technical/duj.js', 'teams/every-team/engagement.js', 'shared/samsync.js', 'pages/customer/cases.js', 'pages/team-actions.js', 'teams/sam-technical/raise-case.js', 'teams/sam-technical/book-health.js', 'teams/sam-technical/present-customer.js', 'pages/customer/risk-signals.js', 'teams/sam-technical/health-parts.js', 'teams/sam-technical/sow.js', 'teams/sam-technical/team-page.js', 'start.js'])
  vm.runInContext(fs.readFileSync(path.join(dir, f), 'utf8'), page, { filename: f });
const run = (code, more) => { Object.assign(page, more); return vm.runInContext(code, page); };

const cust = (n, plats, more) => ({ n, active: true, plats, contacts: [], ...more });
const feed = { v: 1, ok: true, customers: [
  cust('Atlas Poor', ['Snow Atlas', 'IT Visibility']), cust('Atlas Good', ['Snow Atlas']), cust('Atlas Unread', ['Snow Atlas']), cust('Cloud <b>Only</b>', ['Flexera CCO']), cust('One Only', ['Flexera One', 'Aternity']),
  cust('Itv Only', ['IT Visibility']), cust('Spe Only', ['SLM / SPE']), cust('Install Now', ['Flexera One'], { projects: [{ name: 'Install', status: 'InProgress', open: true }] }),
  cust('Xensam Only', ['Xensam']), cust('Dex Only', ['Aternity']), cust('Nothing Yet', []), cust('Left Us', ['Snow Atlas'], { active: false }),
] };
const reading = (score, band, keys) => ({ checkedAt: '2026-12-23T06:00:00Z', devices: 100, reporting: 90, reportingPct: 90, target: 70, days: 7, score, band, parts: [], fixes: keys.map((key) => ({ key, level: 'red', points: 5, text: key })) });
Object.assign(page.HEALTH, { 'Atlas Poor': { ...reading(40, 'red', ['connector|Microsoft 365']), connectors: [{ name: 'Microsoft 365', kind: 'SaaS / cloud' }], parts: [{ key: 'extenders', name: 'Extenders', max: 15, got: 15 }, { key: 'connectors', name: 'Connectors', max: 15, got: 0 }] }, 'Atlas Good': reading(90, 'green', []), 'Xensam Only': reading(10, 'red', []) });
run('takeSamSync(f0); linkTH()', { f0: feed });

const html = () => run('techList()'), has = (n) => html().includes(`>${n}<`), S = (o) => { for (const k of Object.keys(page.S)) delete page.S[k]; Object.assign(page.S, o); };
const every = ['Atlas Poor', 'Atlas Good', 'Atlas Unread', 'Cloud &lt;b&gt;Only&lt;/b&gt;', 'One Only', 'Itv Only', 'Spe Only', 'Install Now'];

// Everybody on Flexera, and nobody else
S({ tok: true, tnone: true });
every.forEach((n) => assert(has(n), `${n} is on the page`));
['Xensam Only', 'Dex Only', 'Nothing Yet', 'Left Us'].forEach((n) => assert(!has(n), `${n} isn't a Flexera customer`));
assert(run("techTeam({ c: '#fff' })").includes('8 Flexera customers · 2 with a score'), 'the heading says how many, and how many have a score');
assert(!html().includes('Cloud <b>Only'), 'names are written safely');
assert(html().indexOf('Atlas Poor') < html().indexOf('Atlas Good') && html().indexOf('Atlas Good') < html().indexOf('No score yet'), 'everybody with a score, worst first, then those with none');

// Why there's no score, and never a made-up one
const why = (n) => run('whyNone(find(n0))', { n0: n });
assert.deepStrictEqual(['Atlas Unread', 'Spe Only', 'Itv Only', 'Install Now'].map(why), ['No Snow Atlas reading yet', "Can't be scored yet", "Can't be scored yet", 'Being set up']);
assert.strictEqual(run("TH.customers.length"), 2, 'only real readings have a score');
assert(/data-c="Spe Only" data-open="1"/.test(html()), 'one with no score opens their page, because there is nothing for the side panel to show');

// Only the first few show until asked, and it says how many there are
S({}); assert(html().includes('Show all 6 with no score yet') === false && every.slice(2).every(has), 'six is few enough to show them all');
run('takeSamSync(f0); linkTH()', { f0: { ...feed, v: 2, customers: feed.customers.concat(cust('Itv Two', ['IT Visibility'])) } });
assert(html().includes('Show all 7 with no score yet') && !has('Spe Only'), 'the rest wait behind a button'); S({ tnone: true }); assert(has('Spe Only') && !html().includes('Show all 7'));

// A platform, a search, a filter and the table
S({ tp: 'IT Visibility' }); assert(has('Atlas Poor') && has('Itv Only') && has('Itv Two') && !has('Atlas Unread') && !has('Spe Only'), 'a platform shows everybody on it, with a score or without');
assert(run('techPlats()').includes('All Flexera<small>9</small>') && run('techPlats()').includes('IT Visibility<small>3</small>') && !run('techPlats()').includes('Xensam'), 'the platforms say how many are on each');
S({ tp: 'Snow Atlas' }); assert(/data-tf="con"[^]*?<b>1<\/b> customer needs help/.test(run('techTiles()'))); S({ tp: 'SLM / SPE' }); assert(!run('techTiles()').includes('customer needs help') && !/NaN|undefined/.test(run('techTiles()')), 'problems are counted for the platform picked');
S({ tq: 'spe on' }); assert(has('Spe Only') && !has('Atlas Poor'), 'a search finds somebody with no score');
S({ tq: 'nobody at all' }); assert(html().includes('No customers match'));
S({ tf: 'con' }); assert(has('Atlas Poor') && !html().includes('No score yet'), 'a problem filter is only about those with a reading');
S({ tv: 'table' }); assert(has('Spe Only') && has('Atlas Poor') && html().includes('<th scope="col">Platforms</th>') && !/undefined|NaN/.test(html())); const cells = html().split('<tr').slice(1).map((r) => (r.match(/<t[hd]/g) || []).length); assert(cells.every((n) => n === cells[0]), 'every row has every column');

// "Connectors" on its own said nothing in the score and the table: there it's SaaS and cloud connectors (the old ORBIT's words). The card can say it short, because its picture and "0 of 1" say the rest (the approved design, 25 Dec 2026)
S({}); assert(/title="Connectors: 0 of 1\. 1 not working"/.test(html()));
assert(!/>Connectors</.test(run("(S.tv = 'table', techList())")) && !/"Connectors"/.test(fs.readFileSync(path.join(dir, '..', 'data', 'tech-health.json'), 'utf8')), 'nor in the table or the demo');

assert.deepStrictEqual([...run("find('Atlas Poor').th.parts.map((p) => p.name)")], ['Extenders', 'SaaS and cloud connectors'], 'a reading saved with the old name shows the new one');

// Nobody at all, and one platform only
run('takeSamSync(f0); linkTH()', { f0: { ...feed, v: 3, customers: [cust('Atlas Good', ['Snow Atlas'])] } }); S({}); assert.strictEqual(run('techPlats()'), '', 'nothing to pick when everybody is on one platform');
run('takeSamSync(f0); linkTH()', { f0: { ...feed, v: 4, customers: [] } }); assert(html().includes('No customers match') && run("techTeam({ c: '#fff' })").includes('0 Flexera customers'));

/* ---------- the four parts (health-parts.js) ---------- */
const plain = (v) => JSON.parse(JSON.stringify(v)), ext = (o) => plain(run('hpExt(e0)', { e0: { name: 'A', status: 'Running', state: 'green', ...o } }));
assert.deepStrictEqual([{}, { behind: 1 }, { behind: 2 }, { state: 'red', status: 'Stopped with error', behind: 3 }, { state: 'red' }, { state: 'amber', behind: 4 }, { disabled: true }].map((o) => { const { k, say } = ext(o); return [k, say]; }),
  [['g', 'Running'], ['g', 'Running'], ['a', '2 behind'], ['r', 'Stopped'], ['r', 'Gone quiet'], ['a', 'Warning'], ['no', 'Switched off']], 'an Extender that has stopped matters more than an old one, and one release behind is fine');
const full = { devices: 1000, reporting: 379, reportingPct: 38, target: 70, days: 7, seen: { 7: 379, 14: 500, 30: 700 }, old90: 5, checkedAt: '2026-12-25T06:00:00Z', score: 40, band: 'red', latestAgent: '26.2', latestExtender: '26.2.0', extenderReleases: [{ release: '26.2', day: '2026-09-21' }, { release: '26.1', day: '2026-03-31' }, { release: '2.8', day: '2025-12-18' }],
  parts: [{ key: 'coverage', name: 'Coverage', max: 40, got: 3 }, { key: 'arriving', name: 'Arriving', max: 10, got: 10, note: 'Newest scan arrived 1 hour ago' }, { key: 'extenders', name: 'Extenders', max: 15, got: 9 }, { key: 'connectors', name: 'Connectors', max: 15, got: 0 }, { key: 'agents', name: 'Agents', max: 20, got: 8 }],
  extenders: [{ name: 'EXT <1>', status: 'Running', state: 'green', release: '2.8.0', behind: 2, lastHeartbeat: '2026-12-25T05:00:00Z' }], connectors: [{ name: 'Old one', archived: true }, { name: 'M365', kind: 'SaaS / cloud', message: 'The <secret> expired' }],
  agentSystems: [{ name: 'Windows 11', family: 'Windows', devices: 60, best: '26.2', versions: [{ version: '26.2', devices: 20, at: 'newest', support: 'supported' }, { version: '7.4', devices: 30, at: 'behind', support: 'supported' }, { version: '6.8', devices: 10, at: 'ending', support: 'ending' }] }, { name: 'Windows 7', family: 'Windows', devices: 40, best: '7.5', versions: [{ version: '7.5', devices: 40, at: 'limit', support: 'supported' }] }, { name: 'Mystery', family: 'Other', devices: 5, versions: [{ version: '7.5', devices: 5, at: 'current', support: 'supported' }] }], agentVersions: [], agentsChecked: 105,
  fixes: [{ key: 'coverage|inventory', level: 'red', points: 20, text: 'Too few' }, { key: 'connector|M365', level: 'red', points: 9, text: 'It failed' }, { key: 'agents|older', level: 'amber', points: 4, text: '30 devices' }] };
run('takeSamSync(f0); linkTH()', { f0: { ...feed, v: 5, customers: [cust('Full <b>', ['Snow Atlas'])] } }); page.HEALTH['Full <b>'] = full; run('linkTH()'); S({ cust: 'Full <b>' });
const p = plain(run("hpParts(find('Full <b>').th)"));
assert.deepStrictEqual([p.dev.v, p.dev.k, p.dev.s], ['37%', 'r', '321 more to reach 70%'], '37.9% is never called 38%, and it says how many more they need');
assert.deepStrictEqual([p.ext.v, p.con.v, p.con.k], ['2 behind', '0 of 1', 'r'], 'an archived connector is not counted');
const ag = plain(run("(({ n, move, good, lose, stuck }) => ({ n, move, good, lose, stuck }))(hpAgents(find('Full <b>').th))"));
assert.deepStrictEqual(ag, { n: 105, move: 40, good: 65, lose: 10, stuck: 40 }, 'a device on the newest agent its system can run is where it should be');
const panel = (k) => run("(HP_AT_PART = { n: 'Full <b>', p: p0 }, hpPart(find('Full <b>')))", { p0: k });
for (const k of ['dev', 'ext', 'con', 'ag']) assert(panel(k) && !/undefined|NaN|<secret>|EXT <1>|\[object/.test(panel(k)), k + ' is written safely with nothing missing');
assert(panel('ext').includes("They're here") && panel('ext').includes('Should be here') && panel('ext').includes('2 behind'), 'where they are, where they should be, and how far that is');
assert(/<dt>Version<\/dt><dd>Not given/.test(panel('con')), 'Snow Atlas gives no connector version, so none is made up');
assert(/Windows 7[^]*?7\.5<\/b><small>the newest it can run/.test(panel('ag')) && /Mystery[^]*?>\?<\/b><small>check which it can run/.test(panel('ag')), 'the right agent for each system, and it says so when it cannot tell');
assert([...panel('dev').matchAll(/flex:(\d+)/g)].reduce((s, m) => s + +m[1], 0) === 1000, 'every device is in exactly one part of the bar');
assert(run("hpStops(find('Full <b>')).map((l) => l[1]).join('; ')").includes("40 devices can't go any further"), "what's in the way comes from what was read");
// Nothing read at all, and a reading from before the systems were known
page.HEALTH['Full <b>'] = { ...full, reportingPct: null, reporting: null, parts: full.parts.map((q) => ({ ...q, got: null, note: 'Not permitted' })), extenders: [], connectors: [], agentSystems: [], agentVersions: [], fixes: [], score: null, band: 'unknown' }; run('linkTH()');
assert.deepStrictEqual(plain(run("Object.values(hpParts(find('Full <b>').th)).map((q) => q.v)")), ['Not read', 'Not read', 'Not read', 'Not read'], 'nothing read is said, never shown as nought'); assert(!/undefined|NaN/.test(html() + run('techTiles()') + ['dev', 'ext', 'con', 'ag'].map(panel).join('')));
page.HEALTH['Full <b>'] = { ...full, agentSystems: undefined, agentVersions: [{ version: '26.2', devices: 9, support: 'supported', current: 'current' }, { version: '7.2', devices: 1, support: 'supported', current: 'old' }] }; run('linkTH()'); assert.strictEqual(run("hpParts(find('Full <b>').th).ag.v"), '90%');
// Issue #640: read, with no devices, is never "not read"
const gone = 'Snow Atlas has no devices for this customer (read 28 Dec 2026)';
page.HEALTH['Full <b>'] = { ...full, devices: 0, reporting: null, reportingPct: null, parts: full.parts.map((q) => ({ ...q, got: null, note: gone })), extenders: [], connectors: [], agentSystems: [], agentVersions: [], fixes: [], score: null, band: 'unknown' }; run('linkTH()');
assert.deepStrictEqual(plain(run("(({ dev, ag }) => [dev.v, ag.v, ag.s])(hpParts(find('Full <b>').th))")), ['No devices', 'No devices', gone]);
assert(panel('ag').includes(gone) && panel('dev').includes(gone) && !/couldn't be read/.test(run("JSON.stringify(hpStops(find('Full <b>')))")));
/* ---------- why this score ---------- */
vm.runInContext(fs.readFileSync(path.join(dir, 'pages/customer/trail.js'), 'utf8'), page, { filename: 'trail.js' });
page.view = {}; run('custView = () => view; 1');
const dayAgo = (n) => new Date(Date.now() - n * 86400000).toISOString().slice(0, 10), was = { coverage: 40, connectors: 5, agents: null };
const scored = { n: 'Why <b>', th: { name: 'Why <b>', score: 82, target: 70, parts: [{ key: 'coverage', name: 'Inventory coverage', max: 40, got: 40 }, { key: 'connectors', name: 'SaaS and cloud connectors', max: 25, got: 13, note: '1 of 2 <broken>' }, { key: 'agents', name: 'Agents', max: 10, got: null }] } };
const week = () => run('whyWeek(w0)', { w0: scored });
assert.strictEqual(week(), 'Reading their saved scores…');
page.view.miss = 'No connection'; assert.strictEqual(week(), 'No connection');
page.view.hist = []; assert.strictEqual(week(), 'Nothing saved from before this week to compare with.');
page.view.hist = [{ d: dayAgo(9), s: 69, p: was }, { d: dayAgo(0), s: 82, p: { ...was, connectors: 13 }, n: { connectors: 'One fixed' } }];
assert.strictEqual(week(), 'Up 13 since last week because SaaS and cloud connectors 5 → 13 of 25 points: One fixed.');
page.view.hist = [{ d: dayAgo(9), s: 82 }]; assert.strictEqual(week(), 'Same score as last week.');
const body = run('whyBody(w0)', { w0: scored });
assert(body.includes('53 of the 65 points measured, scaled up to 100') && body.includes('40 of 40 points · 62% of the score') && body.includes('Worth 10 points, left out'), 'points and weight of each check');
assert(/>Met<[^]*>Not met<[^]*>Not counted</.test(body) && body.includes('data-why-at="con"') && body.includes('1 of 2 &lt;broken&gt;') && !body.includes('<b></b>') && !body.includes('Why <b>'), 'met or not, a link to the section behind it, written safely');
// Issue #678: the score and each check say what they are
assert(body.includes('aria-label="What is Inventory coverage?"') && body.includes('check-in target'), 'each check has its help');
assert(run('hpNow.toString()').includes("helpTip('the health score', HEALTH_HELP)"), 'and so do the score bands');
console.log('Customer health checks passed');
