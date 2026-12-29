// Checks Customer Journey (web/northstar/teams/customer-journey): where each customer is, what to do next, and that nothing a customer can read says anything about their score, HOT,
// their renewal or a priority. All the customers are made up. build.ps1 runs it: node tests/customer-journey.test.js
const assert = require('assert'), fs = require('fs'), path = require('path'), vm = require('vm');

const dir = path.join(__dirname, '..', 'web', 'northstar');
const page = {
  console, URLSearchParams, location: { hash: '', pathname: '/', search: '' }, history: { replaceState() {} },
  document: { querySelector: (s) => (s === 'meta[name="orbit-signin"]' ? { content: 'samsync' } : null), querySelectorAll: () => [], addEventListener() {}, getElementById: () => null, activeElement: null },
  fetch: () => new Promise(() => {}), setTimeout() {}, requestAnimationFrame() {},
  applyAlign() {}, CSET: {}, ALIGN: {}, SYNCC: [], S: { view: 'team', team: 'cjt' }, ME: { name: 'Kim Test', home: 'cjt', admin: false, areas: ['tech', 'cjt'], raw: { journey: true } }, OUTSIDE: 'samsync',
  linkBtn: () => '', custBadge: () => '', packBtn: () => '', softcatTeam: () => '', custPeople: () => '', draw() {}, quietDraw() {}, outsideEnter() {}, api: () => new Promise(() => {}), toast() {}, shut() {}, go() {}, keep() {}, saved() {},
  caseSays: (x, f) => ({ wrong: 'Your connector has stopped.' }), fixWrong: () => 'Connector failing', toFix: (x) => x.fixes || [], scored: (c) => !!(c.th && c.th.score != null), topFix: () => null, engOf: () => null, healthLvl: (v) => (v >= 75 ? 'g' : v >= 50 ? 'a' : 'r'),
  plural: (n, w) => `${n} ${w}${n === 1 ? '' : 's'}`, avCol: () => '#123456', initials: (n) => n.split(' ').map((w) => w[0]).join(''), ic: () => '', miniRing: (v) => `<b>${v}</b>`, HUSH: /score/i, teamPpl: () => [], alignedTo: () => '', openRaised: () => [],
};
vm.createContext(page); vm.runInContext('let TH = null;', page);
for (const f of ['shared/sample-data.js', 'shared/helpers.js', 'pages/customer/in-setup.js', 'shared/platforms.js', 'pages/customer/meeting-brief.js', 'teams/sam-technical/projects.js', 'teams/every-team/team-numbers.js', 'teams/customer-journey/team.js',
  'teams/customer-journey/journey.js', 'pages/customer/risk-signals.js', 'teams/customer-journey/journey-pages.js', 'teams/customer-journey/journey-customer.js', 'teams/customer-journey/journey-calls.js', 'teams/customer-journey/journey-report.js', 'shared/samsync.js'])
  vm.runInContext(fs.readFileSync(path.join(dir, f), 'utf8'), page, { filename: f });
vm.runInContext(`var TEAMS = ['tech', 'intel', 'dex', 'cjt', 'finops', 'deliv'].map((k) => (k === 'cjt' ? TEAM_JOURNEY : { k, n: k, c: '#123456', menu: [] })), TEAM_MENU = { cj: 'Journey', todo: 'Team actions', ren: 'Renewals', eng: 'Engagement' };
  var HELP = [], teamOf = (k) => TEAMS.find((T) => T.k === k), menuName = (T) => T.n, menuOn = (T) => S.tt || T.main || '', askList = (l) => l.join(' and ');`, page);
// The page has its own ME. This is somebody in Customer Journey, who isn't an admin, next to Sync
vm.runInContext('Object.assign(ME, me0)', Object.assign(page, { me0: page.ME }));
const run = (code, more) => { Object.assign(page, more); return vm.runInContext(code, page); };

const day = (d) => run('jnIso(n0)', { n0: d }), meet = (id, kind, d, time = '', status = time ? 'Confirmed' : 'Planned') => ({ id, title: 'x', kind, status, day: day(d), time, mins: 30, who: '', people: '', note: 'our private note', join: '', at: 'a' });
const spoke = (id, d, more = {}) => ({ id, kind: 'Call', day: day(d), people: 'Dana', summary: 'our private summary', outcome: 'our private outcome', next: '', nextWho: '', done: false, who: 'Priya', ...more });
const deal = (end, by, more = {}) => ({ id: 'd', start: day(end - 365), end: day(end), svc: 's1', by: by == null ? '' : day(by), told: '', toldBy: '', answer: '', answered: '', at: 'a', ...more });
const cust = (n, more = {}) => ({ id: `00000000-0000-4000-a000-${n.length.toString().padStart(12, '0')}`, n, active: true, plats: ['Snow Atlas'], contacts: [['Dana Miller', 'IT manager', true]], cjt: 'Priya Shah', managed: true, meets: [], spoke: [], deals: [], projects: [], kept: {}, cases: [], tix: [1, 3], hot: null, ...more });
const services = [{ id: 's1', name: 'Service one', plat: 'Snow Atlas', silent: 'Renews', amount: 30, unit: 'days', reviews: 3, calls: 0, promises: [{ id: 'p1', what: 'A review', team: 'cjt', every: 3, counts: 'QBR' }, { id: 'p2', what: 'A position', team: 'intel', every: 6, counts: '' }] }];
const load = (customers) => run('takeSamSync(f0)', { f0: { v: 1, ok: true, access: { journey: true }, services, customers } }), job = (n) => run('jnJob(find(n0))', { n0: n }), at = (n) => run('jnStage(find(n0))', { n0: n });

load([
  cust('Setting Up', { projects: [{ name: 'Atlas', work: 'Implementation', status: 'In Progress', who: 'Alex', open: true, wait: 'the server list', steps: [{ name: 'Kick-off', done: true }, { name: 'Agents', done: false }] }] }),
  cust('Just Finished', { projects: [{ name: 'Atlas', work: 'Implementation', status: 'Completed', who: 'Alex', open: false, finished: day(-10) }], spoke: [spoke('s', -3)] }),
  cust('All Settled', { deals: [deal(180, 150)], spoke: [spoke('s', -5)], meets: [meet('m', 'QBR', 60)] }),
  cust('Renews Soon', { deals: [deal(80, 50)], spoke: [spoke('s', -5)], meets: [meet('m', 'QBR', 20, '10:00')] }),
  cust('Told Already', { deals: [deal(80, 50, { told: day(-2) })], spoke: [spoke('s', -5)] }),
  cust('Never Spoken'), cust('Never Spoken Either', { managed: false }), cust('Not Written Up', { meets: [meet('m1', 'Call', -1, '09:00')] }),
  cust('Promised Something', { spoke: [spoke('f1', -9, { next: day(-1), nextWho: 'Priya' })] }), cust('Hot One', { hot: { level: 'Red', since: new Date(Date.now() - 9 * 864e5).toISOString(), why: 'a secret reason' }, spoke: [spoke('s', -2)] }),
  cust('Other Things', { meets: [{ ...meet('r', 'Reminder', 1, '09:00') }, meet('c', 'Call', 4, '11:00')], spoke: [spoke('s', -40)] }),
]);

/* ---------- where they are ---------- */
assert.deepStrictEqual(['Setting Up', 'Just Finished', 'All Settled', 'Renews Soon', 'Told Already'].map(at), ['set', 'new', 'on', 'ren', 'on'], 'each stage, and somebody who already knows it renews is settled');
assert.strictEqual(run("jnNext(find('Other Things')).id"), 'c', "Sync's reminders aren't meetings");
assert.deepStrictEqual([run("jnNext(find('Never Spoken'))"), run("jnReady(find('Never Spoken')).lv")], [null, 'g'], 'with no call written up, nothing is suggested or marked');
assert(run("jnQuiet(find('Other Things')) && !jnQuiet(find('Never Spoken'))"), 'too long since a call only counts when there was one');

/* ---------- one job each, the one that matters most ---------- */
const did = (n) => { const j = job(n); return j && [j.b[1], j.b[2]].join(' ').trim(); };
assert.deepStrictEqual(['Setting Up', 'Renews Soon', 'Not Written Up', 'Promised Something', 'Never Spoken', 'Never Spoken Either', 'All Settled'].map(did), ['open', 'renew d', 'write m1', 'follow f1', 'book', null, null], 'what each customer needs next');
assert.strictEqual(run("teamTodo0 = TEAM_JOURNEY.actions().todo[0][2].length"), run('jnJobs().length'), 'the menu counts the same jobs as the page');
assert.strictEqual(run("jnOwe(find('All Settled')).find((i) => i.id === 'p2').st"), 'none', "a promise nobody wrote down is said plainly, not called late");
load([cust('Kept Promises', { deals: [deal(300, 270)], kept: { p2: day(-10) }, spoke: [spoke('q', -10, { kind: 'QBR' })] })]);
assert.deepStrictEqual([...run("jnOwe(find('Kept Promises')).map((i) => i.st)")], ['ok', 'ok'], 'a tick or the right kind of call keeps a promise');

/* ---------- every page draws, with nobody, somebody, and before Sync's database is updated ---------- */
const raw = (html) => ['<img src', '<b>X', '<i>Y', '<script', '<u>a', '<em>w'].some((tag) => html.toLowerCase().includes(tag.toLowerCase()));   // anything a person typed that came out as a real tag
const nasty = cust('Bad <img src=x>', { contacts: [['Eve <b>X</b>', 'Boss', true]], cjt: 'Al <i>Y</i>', deals: [deal(60, 30)], spoke: [spoke('s', -40, { outcome: '<script>1</script>', summary: '<u>a</u>' })], meets: [meet('m', 'QBR', 0, '09:00')], projects: [], hot: { level: 'Red', since: '', why: '<em>w</em>' } });
const pages = () => ['cj', 'todo', 'ren', 'eng'].map((k) => run('TEAM_JOURNEY.pages[k0](TEAM_JOURNEY)', { k0: k })).join('');
for (const [say, l] of [['nobody', []], ['somebody', [nasty, cust('Plain', { cjt: '' })]], ['no journey fields yet', [{ id: 'x', n: 'Old Feed', active: true, plats: ['Snow Atlas'], contacts: [] }]]]) {
  load(l); for (const v of ['', 'q']) { run('S.jn = { who: "", q: "", v: v0, all: "", mon: "", more: {} }', { v0: v }); const html = pages(); assert(!/undefined|NaN|\[object|>null</.test(html), `the pages draw with ${say}`); assert(!raw(html), 'what people typed is made safe'); }
  l.forEach((c) => { const html = run('jnCustPage(find(n0))', { n0: c.n }); assert(!/undefined|NaN|\[object|>null</.test(html) && !raw(html), `a customer's page draws safely with ${say}`); });
}

/* ---------- who gets which buttons. The service checks it again (JourneyTests.cs) ---------- */
load([nasty]); const btn = (o) => run("Object.assign(ME, o0); ['book', 'renew', 'write', 'services'].map((w) => jnMay(w)).join()", { o0: { view: false, admin: false, home: 'cjt', raw: { journey: true }, ...o } });
assert.deepStrictEqual([btn({}), btn({ home: 'tech' }), btn({ admin: true, home: 'tech' }), btn({ view: true, admin: true }), btn({ raw: {} })], ['true,true,true,false', 'false,false,true,false', 'true,true,true,true', 'false,false,false,false', 'false,false,false,false']);
btn({});

/* ---------- See all: narrowed by vendor, ready or not, and when we last spoke ---------- */
load([cust('New Talk', { spoke: [spoke('s', -30)] }), cust('Older Talk', { plats: ['Xensam'], spoke: [spoke('s', -90)] }), cust('Oldest Talk', { spoke: [spoke('s', -91)] }), cust('No Talk')]);
const fits = (f) => run("allCust().filter((c) => jnFits(c, f0)).map((c) => c.n).join()", { f0: f });
assert.deepStrictEqual([{}, { last: 'm' }, { last: 'q' }, { last: 'o' }, { last: 'n' }, { ven: 'Xensam' }, { ven: 'Xensam', last: 'm' }].map(fits), ['New Talk,Older Talk,Oldest Talk,No Talk', 'New Talk', 'Older Talk', 'Oldest Talk', 'No Talk', 'Older Talk', '']);
assert.strictEqual(['r', 'a', 'g'].map((call) => fits({ call }).split(',').filter(Boolean).length).reduce((a, b) => a + b), 4, 'everybody is ready, nearly ready or not');
load(Array.from({ length: 60 }, (_, i) => ({ ...cust(`Many ${i}`), id: `00000000-0000-4000-b000-${String(i).padStart(12, '0')}` })));
run("S.jn = { who: '', q: '', v: '', all: 'on', f: {}, mon: '', more: {} }"); const seen = () => (run('jnInside("cj")').match(/data-open="1"/g) || []).length;
assert.strictEqual(seen(), 25, '25 at a time'); run('S.jn.more = { all: 1 }'); assert.strictEqual(seen(), 60); run('S.jn = null');

/* ---------- you can leave every page. Its Engagement has no tabs, unlike the other teams' ---------- */
run(fs.readFileSync(path.join(dir, 'shared/motion.js'), 'utf8').match(/^const tabPos = .*$/m)[0].replace('const', 'var'));
for (const k of run('TEAM_JOURNEY.menu')) assert.strictEqual(run("Object.assign(S, { view: 'team', team: 'cjt', tt: k0 }), tabPos()", { k0: k }), 0, k);

/* ---------- the invite, in UK time all year, with no email address in the link ---------- */
const link = (d) => new URL(run("jnTeamsLink('A & B', d0, '14:00', 30)", { d0: d })).searchParams;
assert.strictEqual(link('2027-01-12').get('startTime'), '2027-01-12T14:00:00+00:00'); assert.strictEqual(link('2027-07-12').get('startTime'), '2027-07-12T13:00:00+00:00', 'summer time');
assert.deepStrictEqual([...link('2027-01-12').keys()], ['subject', 'startTime', 'endTime'], 'only the title and the time'); assert.strictEqual(link('2027-01-12').get('subject'), 'A & B');

/* ---------- CAREFUL: what a customer can read ---------- */
const tickets = { opened: 6, closed: 7, openStart: 4, openEnd: 3, byOrbit: 0, byCustomer: 4, byTeam: 2, notKnown: 0, timed: 7, mean: 4.2, median: 3, age: 6.5 }, SECRET = /health (?:is|score)|\bscore|\b37\b|\bHOT\b|secret|renew|priorit|private|last day to decide|\bP[1-5]\b|no reading/i;
const told = [cust('Acme', { plats: ['Snow Atlas', 'Aternity'], hot: { level: 'Red', since: '2026-12-01T00:00:00Z', why: 'a secret reason' }, tix: [9, 9], deals: [deal(60, 30)], spoke: [spoke('s', -60)], meets: [meet('m', 'QBR', 1, '10:00')], cases: [{ number: 'CS1', title: 'Their health score is low', state: 'New', priority: '1 - Critical', who: '' }, { number: 'CS2', title: 'Agent question', state: 'New', priority: '1 - Critical', who: '' }] }),
  cust('Being Built', { projects: [{ name: 'Atlas', work: 'Implementation', status: 'In Progress', who: 'Alex', open: true, wait: 'the server list', steps: [{ name: 'Kick-off', done: true }, { name: 'Agents', done: false }], note: { text: 'our private words', at: '2026-12-20T09:00:00Z', who: 'Alex' } }] })];
load(told); run("find('Acme').th = { score: 37, trend: -12, past: { month: 40 }, devices: 411, reporting: 156, reportingPct: 38, days: 7, target: 70, fixes: [{ key: 'connector|a', level: 'red' }], connectors: [{}], extenders: [] }");
for (const n of ['Acme', 'Being Built']) {
  const c = `find('${n}')`;
  for (const k of run(`jnRepKinds(${c})`)) {
    const sheet = (us) => run(`jnSheet(${c}, k0, { from: jnIso(-29), to: jnIso(0), tickets: t0, before: t0, spoke: sp0 }, us0)`, { k0: k, t0: tickets, us0: us, sp0: us ? [spoke('s', -10)] : [{ kind: 'Call', day: day(-10) }] }).replace(/<style>.*?<\/style>/s, '');
    const them = sheet(false), us = sheet(true); assert(!SECRET.test(them), `the customer's ${k} report says ${(them.match(SECRET) || [])[0]}`); assert(!/undefined|NaN|\[object|>null</.test(them + us), `the ${k} report has no gaps`); assert(us.includes('For Softcat only') && !them.includes('Softcat only'), 'ours says so');
  }
  for (const f of ['jnBeforeThem(c0, jnNext(c0))', 'jnHeadsThem(c0)', 'jnAgendaThem(c0, jnNext(c0))']) { const said = run(`(c0 = ${c}, jnNext(c0) || !/jnNext/.test(${JSON.stringify(f)}) ? JSON.stringify(${f}) : '')`) || ''; assert(!SECRET.test(said), `${f} says ${(said.match(SECRET) || [])[0]}`); }
}
assert(run("jnHeadsThem(find('Acme')).b").includes('Your connector has stopped.'), 'they hear about the problem from us');
run('JN_SHOPS').forEach((s) => assert(!SECRET.test(`${s.t} ${s.d}`), s.t));
assert(run("jnShops(find('Acme')).every((s) => s.plats.every((p) => find('Acme').plats.includes(p)))"), "nobody is offered something they don't own");
assert.strictEqual(run("JN_KINDS.concat(jnTitle({ n: 'X' }, 'Healthcheck')).some((k) => /score/i.test(k))"), false);
console.log('Customer Journey checks passed');
