// Reads the whole of a customer's health pack, its copy, and every Present slide, for every kind of problem: a customer never sees a score, or a hint that there is one. build.ps1 runs it: node tests/health-pack.test.js
const assert = require('assert'), fs = require('fs'), path = require('path'), vm = require('vm');

const dir = path.join(__dirname, '..', 'web', 'northstar'), shown = [], ls = {};
const page = {
  console, location: { hash: '', pathname: '/', search: '' }, history: { replaceState() {} }, URL,
  document: { querySelector: (s) => (s === 'meta[name="orbit-signin"]' ? { content: 'samsync' } : null), querySelectorAll: () => [], addEventListener(k, f) { (ls[k] = ls[k] || []).push(f); }, getElementById: () => null },
  fetch: () => new Promise(() => {}), setTimeout() {}, applyAlign() {}, CSET: {}, ALIGN: {}, SYNCC: [], HEALTH: {}, START: new Map(), S: {}, copy: (o) => JSON.parse(JSON.stringify(o)), linkEng() {}, custBadge: () => '', avCol: () => '#fff', softcatTeam: () => '', custPeople: () => '', draw() {}, outsideEnter() {}, api: () => new Promise(() => {}),
  menuHead: () => '', bar: (v) => String(v), TEAMS: [{ k: 'tech', n: 'SAM Technical' }], askRenews: () => 41, askDay: () => '4 February', showPack: (...a) => shown.push(a),
  PR: { anon: false }, prWho: (n) => n, psHead: (a, b) => `<h1>${a} ${b}</h1>`, packLast: () => ({ at: '2026-09-01T09:00:00Z', score: 41, plan: [] }), packDay: () => '1 Sep 2026', packSince: () => ({ at: '2026-09-01T09:00:00Z', was: 41, items: [{ what: 'Fix the AWS connector', state: 'done' }, { what: 'Update the Extender', state: 'open' }] }),
};
vm.createContext(page);
for (const f of ['shared/sample-data.js', 'shared/helpers.js', 'pages/customer/in-setup.js', 'pages/customer/fixes.js', 'shared/platforms.js', 'teams/sam-technical/technical-health.js', 'teams/sam-technical/projects.js', 'teams/sam-technical/duj.js', 'teams/every-team/engagement.js', 'shared/samsync.js', 'pages/customer/cases.js', 'pages/team-actions.js', 'teams/sam-technical/raise-case.js', 'teams/sam-technical/book-health.js', 'teams/sam-technical/present-customer.js', 'pages/customer/risk-signals.js', 'teams/sam-technical/health-parts.js', 'teams/sam-technical/sow.js', 'teams/sam-technical/health-pack.js', 'teams/customer-journey/journey-report.js', 'start.js'])
  vm.runInContext(fs.readFileSync(path.join(dir, f), 'utf8'), page, { filename: f });
const run = (code, more) => { Object.assign(page, more); return vm.runInContext(code, page); };
run("Object.assign(ME, { name: 'Alex Tester', home: 'tech', team: 'Technical', samsync: '' })");

const L = (kind, type, item, more) => ({ kind, type, item: item || '', n: null, why: '', on: '2026-01-12', by: 'Pat Lead', ...more });
const at = '2026-12-23T06:00:00Z', part = (key, name, max, got) => ({ key, name, max, got, note: `${name} note` }), fix = (key, level, points, text) => ({ key, level, points, text });
const reading = { checkedAt: at, platform: 'Snow Atlas', devices: 1258, reporting: 793, reportingPct: 63, target: 70, days: 7, score: 57, band: 'amber', old90: 41, latestAgent: '7.5', latestExtender: '26.2.0', past: { week: 58, month: 61 }, seen: { 7: 793, 14: 900, 30: 1000 },
  parts: [part('coverage', 'Devices reporting', 40, 24), part('arriving', 'New scans', 10, 4), part('extenders', 'Extenders', 15, 5), part('connectors', 'Connectors', 15, 5), part('agents', 'Agents', 20, 14)],
  extenders: [{ name: 'EXT-1', status: 'Running', state: 'green', release: '26.2.0', behind: 0, lastHeartbeat: at }, { name: 'EXT-2', status: 'Stopped', state: 'red', release: '25.1.0', behind: 5, lastHeartbeat: '2026-12-01T06:00:00Z' }, { name: 'EXT-3', status: 'Running', state: 'green', release: '25.1.0', behind: 5, lastHeartbeat: at }],
  connectors: [{ name: 'Microsoft <b>365', kind: 'SaaS / cloud', settings: 'Failed', message: 'Sign in failed. Health score 57' }, { name: 'AWS', kind: 'SaaS / cloud', lastSync: at }],
  agentVersions: [{ version: '7.5', devices: 900, support: 'supported', current: 'current' }, { version: '6.7', devices: 358, support: 'ending', supportLabel: 'Ends 31 Jan 2027' }],
  agentSystems: [{ name: 'Windows 11', family: 'Windows', best: '7.5', versions: [{ version: '7.5', devices: 900, at: 'newest', support: 'supported' }, { version: '6.7', devices: 358, at: 'ending', support: 'ending' }] }],
  fixes: [fix('coverage|7d', 'amber', 6, 'Only 63% of devices are reporting (target 70%)'), fix('arriving|48', 'red', 6, 'No new scans for 3 days: check the Extenders'), fix('extender|EXT-2', 'red', 5, 'Snow Extender EXT-2 has stopped'), fix('extender-release|EXT-3', 'amber', 5, 'Snow Extender EXT-3 is 5 releases behind'), fix('connector|Microsoft <b>365', 'red', 10, 'Snow Atlas connector Microsoft <b>365: sign in failed'), fix('agents|6.x', 'red', 4, '358 devices are on 6.x, losing support'), fix('agents|older', 'amber', 2, '10 devices are on an older agent'), fix('housekeeping|90d', 'info', 0, '41 devices not seen for 90 days'), fix('coverage|unscanned', 'info', 10, 'Every device could report')] };
page.HEALTH.Alpha = reading; page.HEALTH.Zed = { ...reading, score: 92, band: 'green', reportingPct: 95, reporting: 1195, fixes: [], extenders: [reading.extenders[0]], connectors: [], parts: reading.parts.map((p) => (p.key === 'connectors' ? { ...p, got: null, note: 'None set up, so not counted' } : { ...p, got: p.max })) };
const sow = [{ id: 'p1', name: 'Install', ref: 'SOW-1', lines: [L('Signed'), L('Agreed', 'Devices', '', { n: 1300 }), L('Agreed', 'Connector', 'Salesforce'), L('Left out', 'Connector', 'Salesforce', { why: 'They are waiting for their sign-in details' }), L('Left out', 'Devices', '', { why: 'Their health score was too low' })] }];
run('takeSamSync(f0); linkTH()', { f0: { v: 1, ok: true, access: { cases: true, sow: true }, customers: [
  { n: 'Alpha', active: true, plats: ['Snow Atlas', 'IT Visibility'], am: 'Sam Hill', contacts: [['Pat Lead', 'IT manager']], sow, hot: { level: 'Red', since: at, why: 'Renewal is at risk' }, cases: [{ id: '1', number: 'CS001', title: 'EXT-2 stopped', state: 'Open', who: 'Kim Test', issue: 'extender|EXT-2', opened: at, updated: at }, { id: '2', number: 'CS002', title: 'Their health score question', state: 'Open', who: '', issue: '', opened: at, updated: at }, { id: '3', number: 'CS003', title: 'New report please', state: 'Open', who: '', issue: '', opened: at, updated: at }] },
  { n: 'Zed', active: true, plats: ['Snow Atlas'], contacts: [], sow: [], cases: [] }, { n: 'Nobody yet', active: true, plats: ['Snow Atlas'], contacts: [] }] } });

// Every word somebody would read, without the look or what the colours are called
const words = (h) => h.replace(/<style>[\s\S]*?<\/style>/g, ' ').replace(/<[^>]*>/g, ' ').replace(/\s+/g, ' ');
const never = [/\bscor(e|es|ed|ing)\b/i, /\bpoints?\b/i, /\btarget\b/i, /\bHOT\b/, /\brenew/i, /technical health/i, /\b(healthy|critical|needs attention)\b/i, /\b57\b/, /for softcat only/i, /undefined|null|NaN|\[object/];
const clean = (h, what) => { const t = words(h); never.forEach((r) => assert(!r.test(t), `${what} must never say ${r}: …${t.slice(Math.max(0, t.search(r) - 70), t.search(r) + 70)}…`)); return t; };

for (const n of ['Alpha', 'Zed']) for (const s of [false, true]) { clean(run('hkSheet(find(n0), false, s0)', { n0: n, s0: s }), `${n}'s pack`); clean(run('hkTxt(find(n0), false, s0)'), `${n}'s copy`); }
for (const anon of [false, true]) for (const n of ['Alpha', 'Zed', 'Nobody yet']) { page.PR.anon = anon; for (const d of run('customerDeck(n0)', { n0: n })) clean(d.html(), `${n}'s slide ${d.k}`); } page.PR.anon = false;

// The customer's: what's there, what isn't, and in whose words
const them = run("hkSheet(find('Alpha'), false, false)"), t = words(them);
assert(['793', '1,258', 'Windows 11', '358 on 6.7', 'EXT-2', 'Case CS001, with Kim Test', 'What we need from you', 'CS003', 'Alex Tester, SAM Technical, Softcat', "IT Visibility isn't included", 'Pat Lead'].every((v) => t.includes(v)), "everything ORBIT read is in it, who has what's open, and what isn't covered");
assert(!t.includes('CS002') && !t.includes('SOW-1') && !them.includes('Microsoft <b>365') && them.includes('Microsoft &lt;b&gt;365'), 'a case that talks about their score is left out, so is the SOW until it is ticked, and names are written safely');
const withSow = words(run("hkSheet(find('Alpha'), false, true)")); assert(withSow.includes('SOW-1') && withSow.includes('You are waiting for your sign-in details') && !withSow.includes('too low'), "ticked, the SOW is in it, in words to them. A reason that mentions their score isn't");
assert(run("hkTxt(find('Alpha'), false, false)").startsWith('Hi Pat,') && !run("hkTxt(find('Alpha'), false, false)").includes('WHAT WAS AGREED') && run("hkTxt(find('Alpha'), false, true)").includes('WHAT WAS AGREED'), 'the copy follows the tick too');
assert(words(run("hkSheet(find('Zed'), false, false)")).includes('Nothing needs doing.') && words(run("hkSheet(find('Zed'), false, false)")).includes('Nothing set up.'), 'a healthy one says so, and a part with nothing set up says that');
// Ours: the score, where the points are, and who it's for
const us = words(run("hkSheet(find('Alpha'), true, false)"));
assert(["For Softcat only. Don't send this one to the customer.", 'Health score', '57', 'HOT', 'in 41 days', 'Where the points are', 'Score then', 'CS001. Kim Test', 'No case yet', 'CS002', 'SOW-1', 'too low'].every((v) => us.includes(v)) && !/undefined|null|NaN/.test(us), 'ours has all of it');
assert(run("hkTxt(find('Alpha'), true, false)").startsWith('For Softcat only.'), 'and so does its copy, saying it is ours first');
// Everybody, worst first
const all = words(run('hkAll()')); assert(all.indexOf('1. Alpha') > 0 && all.indexOf('1. Alpha') < all.indexOf('1. Zed') && all.includes('For Softcat only') && all.includes('Start with Alpha.'), 'the report on everybody has who needs help first');
// Opening one: ours first, with the SOW never ticked for you. Nobody without a reading has one
run("hkOpen('Alpha')"); assert(shown.at(-1)[2] === 'Technical health pack (Softcat only)' && !shown.at(-1)[3].includes('Include the SOW'), "the file's name says it's ours"); run("hkOpen('Alpha', false)"); assert(shown.at(-1)[2] === 'Health pack' && /data-hksow="1" >Include the SOW/.test(shown.at(-1)[3]));
run("hkOpen('Zed', false)"); assert(!shown.at(-1)[3].includes('Include the SOW'), 'and there is nothing to tick when there is no SOW'); assert.strictEqual(run("packHealth({ n: 'X', th: null })"), '');
// Present shows what they can check for themselves, and where it gets them
assert.deepStrictEqual(JSON.parse(JSON.stringify(run("pcLines(find('Alpha').th)"))), [['Devices checking in', '63%', 63, '70%', 70], ['Connectors working', '1 of 2', 50, '2 of 2', 100], ['Agents where they should be', '71%', 71, '100%', 100], ['Extenders up to date', '1 of 3', 33, '3 of 3', 100]]);
const plan = words(run("customerDeck('Alpha').find((d) => d.k === 'cplan').html()")); assert(plan.includes('What we need from you') && !/\b(their|them|they)\b/i.test(plan) && plan.includes('EXT-2') && plan.includes('1 of 2 jobs done') === false); page.PR.anon = true; assert(!words(run("customerDeck('Alpha').find((d) => d.k === 'cplan').html()")).includes('EXT-2'), 'with names hidden, their servers are too');
console.log('Health pack checks passed');
