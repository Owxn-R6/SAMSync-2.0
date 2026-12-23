// Checks SAM Technical's Customer health lists every Flexera customer, with a score or without (Rob, 23 Dec 2026). build.ps1 runs it: node tests/customer-health.test.js
const assert = require('assert'), fs = require('fs'), path = require('path'), vm = require('vm');

const dir = path.join(__dirname, '..', 'web', 'northstar');
// Next to SAMSync: the page's files in index.html's order, with a stand-in for the rest of the page
const page = {
  console, location: { hash: '', pathname: '/', search: '' }, history: { replaceState() {} },
  document: { querySelector: (s) => (s === 'meta[name="orbit-signin"]' ? { content: 'samsync' } : null), querySelectorAll: () => [], addEventListener() {}, getElementById: () => null },
  fetch: () => new Promise(() => {}), setTimeout() {}, applyAlign() {}, CSET: {}, ALIGN: {}, SYNCC: [], TEAMS: [], HEALTH: {}, START: new Map(), S: {}, copy: (o) => JSON.parse(JSON.stringify(o)), linkEng() {},
  custBadge: () => '', presentBtn: () => '', softcatTeam: () => '', custPeople: () => '', casesCard: () => '', openRaised: () => [], draw() {}, outsideEnter() {}, api: () => new Promise(() => {}),
  menuHead: (T, k, line) => `<h1>${line}</h1>`, bookHealth: () => '', readyCard: () => '', bar: (v) => String(v),
};
vm.createContext(page);
for (const f of ['shared/sample-data.js', 'shared/helpers.js', 'pages/customer/in-setup.js', 'pages/customer/fixes.js', 'shared/platforms.js', 'teams/sam-technical/technical-health.js', 'teams/sam-technical/projects.js', 'teams/sam-technical/duj.js', 'teams/every-team/engagement.js', 'shared/samsync.js', 'teams/sam-technical/team-page.js', 'start.js'])
  vm.runInContext(fs.readFileSync(path.join(dir, f), 'utf8'), page, { filename: f });
const run = (code, more) => { Object.assign(page, more); return vm.runInContext(code, page); };

const cust = (n, plats, more) => ({ n, active: true, plats, contacts: [], ...more });
const feed = { v: 1, ok: true, customers: [
  cust('Atlas Poor', ['Snow Atlas', 'IT Visibility']), cust('Atlas Good', ['Snow Atlas']), cust('Atlas Unread', ['Snow Atlas']), cust('Cloud <b>Only</b>', ['Flexera CCO']), cust('One Only', ['Flexera One', 'Aternity']),
  cust('Itv Only', ['IT Visibility']), cust('Spe Only', ['SLM / SPE']), cust('Install Now', ['Flexera One'], { projects: [{ name: 'Install', status: 'InProgress', open: true }] }),
  cust('Xensam Only', ['Xensam']), cust('Dex Only', ['Aternity']), cust('Nothing Yet', []), cust('Left Us', ['Snow Atlas'], { active: false }),
] };
const reading = (score, band, keys) => ({ checkedAt: '2026-12-23T06:00:00Z', devices: 100, reporting: 90, reportingPct: 90, target: 70, days: 7, score, band, parts: [], fixes: keys.map((key) => ({ key, level: 'red', points: 5, text: key })) });
Object.assign(page.HEALTH, { 'Atlas Poor': { ...reading(40, 'red', ['connector|Microsoft 365']), parts: [{ key: 'extenders', name: 'Extenders', max: 15, got: 15 }, { key: 'connectors', name: 'Connectors', max: 15, got: 0 }] }, 'Atlas Good': reading(90, 'green', []), 'Xensam Only': reading(10, 'red', []) });
run('takeSamSync(f0); linkTH()', { f0: feed });

const html = () => run('techList()'), has = (n) => html().includes(`>${n}<`), S = (o) => { for (const k of Object.keys(page.S)) delete page.S[k]; Object.assign(page.S, o); };
const every = ['Atlas Poor', 'Atlas Good', 'Atlas Unread', 'Cloud &lt;b&gt;Only&lt;/b&gt;', 'One Only', 'Itv Only', 'Spe Only', 'Install Now'];

// Everybody on Flexera, and nobody else
S({ tok: true, tnone: true });
every.forEach((n) => assert(has(n), `${n} is on the page`));
['Xensam Only', 'Dex Only', 'Nothing Yet', 'Left Us'].forEach((n) => assert(!has(n), `${n} isn't a Flexera customer`));
assert(run("techTeam({ c: '#fff' })").includes('8 Flexera customers · 2 with a score'), 'the heading says how many, and how many have a score');
assert(!html().includes('Cloud <b>Only'), 'names are written safely');
assert(html().indexOf('Atlas Poor') < html().indexOf('No score yet') && html().indexOf('Spe Only') < html().indexOf('healthy customer'), 'who needs somebody first, then no score, then the healthy ones');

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
S({ tp: 'Snow Atlas' }); assert(run('techChips()').includes('Extenders &amp; connectors<small>1</small>')); S({ tp: 'SLM / SPE' }); assert(!run('techChips()').includes('connectors'), 'problems are counted for the platform picked');
S({ tq: 'spe on' }); assert(has('Spe Only') && !has('Atlas Poor'), 'a search finds somebody with no score');
S({ tq: 'nobody at all' }); assert(html().includes('No customers match'));
S({ tf: 'links' }); assert(has('Atlas Poor') && !html().includes('No score yet'), 'a problem filter is only about those with a reading');
S({ tv: 'table' }); assert(has('Spe Only') && has('Atlas Poor') && html().includes('<th>Platforms</th>') && !/undefined|NaN/.test(html())); const cells = html().split('<tr').slice(1).map((r) => (r.match(/<t[hd]/g) || []).length); assert(cells.every((n) => n === cells[0]), 'every row has every column');

// "Connectors" on its own said nothing: it's Extenders & connectors here, and SaaS and cloud connectors in the score (the old ORBIT's words)
S({ tok: true, tnone: true }); assert(html().includes('<i>Extenders &amp; connectors</i>') && !/>Connectors</.test(html() + run('techChips()')));
assert(!/>Connectors</.test(run("(S.tv = 'table', techList())")) && !/"Connectors"/.test(fs.readFileSync(path.join(dir, '..', 'data', 'tech-health.json'), 'utf8')), 'nor in the table or the demo');

assert.deepStrictEqual([...run("find('Atlas Poor').th.parts.map((p) => p.name)")], ['Extenders', 'SaaS and cloud connectors'], 'a reading saved with the old name shows the new one');

// Nobody at all, and one platform only
run('takeSamSync(f0); linkTH()', { f0: { ...feed, v: 3, customers: [cust('Atlas Good', ['Snow Atlas'])] } }); S({}); assert.strictEqual(run('techPlats()'), '', 'nothing to pick when everybody is on one platform');
run('takeSamSync(f0); linkTH()', { f0: { ...feed, v: 4, customers: [] } }); assert(html().includes('No customers match') && run("techTeam({ c: '#fff' })").includes('0 Flexera customers'));
console.log('Customer health checks passed');
