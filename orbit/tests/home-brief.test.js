// Checks Home's daily brief (web/northstar/pages/home-brief.js): what to do first, today's calls, and what has changed since the last working day. It never says more than ORBIT has saved.
// All the customers are made up. build.ps1 runs it: node tests/home-brief.test.js
const assert = require('assert'), fs = require('fs'), path = require('path'), vm = require('vm');

const dir = path.join(__dirname, '..', 'web', 'northstar'), eq = assert.deepStrictEqual, WED = Date.parse('2026-12-23T12:00:00Z');
function open(now = WED, signin = 'samsync') {
  let at = now; class Fixed extends Date { constructor(...a) { super(...(a.length ? a : [at])); } static now() { return at; } }
  const page = { console, URLSearchParams, Date: Fixed, location: { hash: '', pathname: '/', search: '' }, history: { replaceState() {} }, saved: () => {},
    document: { hidden: true, body: { appendChild() {} }, querySelector: (s) => (s === 'meta[name="orbit-signin"]' && signin ? { content: signin } : null), querySelectorAll: () => [], addEventListener() {}, getElementById: () => null },
    fetch: () => new Promise(() => {}), setTimeout() {}, clearTimeout() {}, matchMedia: () => ({ matches: true }), applyAlign() {}, CSET: {}, ALIGN: {}, SYNCC: [], HEALTH: {}, START: new Map(), S: {}, copy: (o) => JSON.parse(JSON.stringify(o)), linkEng() {}, PR: {}, hasJob: () => false,
    custBadge: () => '', avCol: () => '#fff', softcatTeam: () => '', custPeople: () => '', draw() {}, quietDraw() {}, outsideEnter() {}, api: () => new Promise(() => {}), initials: (n) => n.slice(0, 1), bar: String, alignedTo: () => '', CSET0: {}, isManaged: () => false, RBANDS: ['r', 'a', 'g'], amList: () => [] };
  vm.createContext(page);
  for (const f of ['shared/sample-data.js', 'shared/helpers.js', 'pages/briefing.js', 'pages/home-brief.js', 'pages/ask-rules.js', 'pages/customer/in-setup.js', 'pages/customer/fixes.js', 'shared/platforms.js', 'teams/sam-technical/technical-health.js', 'teams/sam-technical/book-health.js', 'teams/sam-technical/projects.js', 'teams/sam-technical/duj.js',
    'teams/every-team/team-numbers.js', 'teams/every-team/engagement.js', 'shared/samsync.js', 'pages/customer/cases.js', 'pages/team-actions.js', 'teams/sam-technical/team.js', 'teams/sam-intelligence/team.js', 'teams/delivery/team.js', 'teams/aternity-dex/team.js', 'teams/customer-journey/team.js', 'teams/finops/team.js', 'teams/every-team/all-teams.js',
    'teams/sam-technical/raise-case.js', 'teams/sam-technical/ready-to-raise.js', 'pages/customer/trail.js', 'teams/sam-technical/present-customer.js', 'teams/sam-technical/health-parts.js', 'teams/sam-technical/sow.js', 'teams/sam-technical/technical-actions.js', 'teams/customer-journey/journey.js', 'teams/customer-journey/journey-calls.js', 'teams/sam-intelligence/service-score.js', 'start.js'])
    vm.runInContext(fs.readFileSync(path.join(dir, f), 'utf8'), page, { filename: f });
  const run = (code, more) => { Object.assign(page, more); return JSON.parse(JSON.stringify(vm.runInContext(code, page) ?? null)); };
  const me = (o) => run('Object.assign(ME, m0); 1', { m0: { name: 'Kim Test', team: 'Technical', home: 'tech', areas: ['tech', 'cjt'], admin: false, view: false, raw: { raise: true, journey: true }, ...o } }); me({});
  return { page, run, me, clock: (t) => { at = t; } };
}
const iso = (now, h) => new Date(now - h * 36e5).toISOString(), day = (now, d) => new Date(now + d * 864e5).toISOString().slice(0, 10);
const kase = (number, title, who, more) => ({ id: number, number, title, state: 'New', who, opened: iso(WED, 30), updated: iso(WED, 3), via: 'ServiceNowCustomer', group: 'Asset Intelligence: SAM Technical', ...more });
const cust = (n, more) => ({ id: '00000000-0000-4000-a000-000000000001', n, active: true, plats: ['Snow Atlas'], contacts: [['Pat Lead', 'IT Manager', true]], renews: '2027-09-22', cases: [], meets: [], spoke: [], deals: [], projects: [], kept: {}, ...more });
const fix = (key, level, points, more) => ({ key, level, points, title: key, text: key, ...more }), meet = (id, d, time, more) => ({ id, title: 'x', kind: 'Call', status: 'Confirmed', day: day(WED, d), time, mins: 30, who: '', people: '', note: 'our private note', join: '', at: 'a', ...more });
const reading = (score, past, ...fixes) => ({ checkedAt: iso(WED, 5), devices: 100, reporting: 90, reportingPct: 90, target: 70, days: 7, score, raw: score, band: score >= 75 ? 'green' : score >= 50 ? 'amber' : 'red', parts: [], serviceNowSysId: 's', fixes, past });
const feed = (customers, recent = []) => ({ v: 1, ok: true, access: { cases: true, projects: true, asked: true, journey: true }, customers, recent, services: [] });
const load = (p, customers, recent, health = {}) => { Object.keys(p.page.HEALTH).forEach((k) => delete p.page.HEALTH[k]); Object.assign(p.page.HEALTH, health); p.run('takeSamSync(f0); linkTH(); 1', { f0: feed(customers, recent) }); };

/* ---------- which day it looks back to ---------- */
for (const [when, back, since] of [['2026-12-21', 3, 'Friday'], ['2026-12-22', 1, 'yesterday'], ['2026-12-25', 1, 'yesterday'], ['2026-12-26', 1, 'yesterday'], ['2026-12-27', 2, 'Friday']]) {
  const { run } = open(Date.parse(`${when}T09:00:00Z`)); eq(run('[hbBack(), hbSince()]'), [back, since], when);
}
eq(open(Date.parse('2026-07-06T23:30:00Z')).run('[hbNow(), hbBack()]'), [30, 1], 'half past midnight in the UK in summer is already the next day');

/* ---------- 1. do first ---------- */
{
  const p = open(), { run, me } = p;
  load(p, [
    cust('Alpha', { cases: [kase('CS1', 'Waiting <b>long</b>', '', { opened: iso(WED, 100) }), kase('CS2', 'Just in', '', { opened: iso(WED, 1) })] }), cust('Beta', { hot: { level: 'Red', since: iso(WED, 900) } }), cust('Gamma', { am: 'Kim Test' }),
    cust('Delta', { cases: [kase('CS3', 'Mine and quiet', 'Kim Test', { updated: iso(WED, 24 * 9) }), kase('CS4', 'Somebody else has it', 'Lee Fixer', { updated: iso(WED, 24 * 30) })] }), cust('Echo', { cases: [kase('CS5', 'Mine and moving', 'Kim Test')] }), cust('Fine'),
  ], [], { Beta: reading(40, null, fix('connector|One', 'red', 9)), Gamma: reading(60, null, fix('connector|Two', 'amber', 5)), Fine: reading(90, null) });
  const l = run('hbJobs()'); eq(l.map((j) => j.n), ['Beta', 'Alpha', 'Delta', 'Gamma'], 'HOT first, then the longest wait, your own case with no news, and your own customer. Never healthy ones, or cases somebody has');
  eq([l[1].t, l[1].s, l[1].a], ['Waiting <b>long</b>', 'Nobody has this ticket. Waiting 4 days', { tacase: 'CS1' }], 'one row for each customer, their most urgent job, and it opens the ticket');
  eq([l[0].s, l[0].a], ['No case yet. Worth 9 points', { ready: 'Beta', rk: 'connector|One' }], 'it opens the case, ready to check'); eq(l[2].s, 'You have it. No news for 9 days');
  const html = run('hbInside()'); assert(html.includes('Waiting &lt;b&gt;long&lt;/b&gt;') && !html.includes('<b>long'), 'words from outside are only ever words'); assert(html.includes('See all 4') && (html.match(/class="hb-r"/g) || []).length <= 9, 'three rows, then the rest on Team actions');
  me({ view: true }); eq(run('hbJobs()')[0].a, null, 'somebody who can only look opens the customer instead'); me({});
  // The search bar gives the same answer
  const a = run("askAnswer('What should I do first?')"); assert(a.a.startsWith('Start with Beta.') && a.b.endsWith('Then Alpha and Delta.'), a.a + a.b);
  me({ home: 'tech' }); load(p, [cust('Fine')], [], { Fine: reading(90, null) }); assert(run('hbInside()').includes('Nothing is waiting for you')); assert(run("askAnswer('What should I do first?')").a, 'and an answer when there is nothing');
  p.run('takeSamSync(f0); linkTH(); 1', { f0: { ...feed([cust('Fine')]), access: { journey: true }, recent: null } }); assert(run('hbInside()').includes("tickets aren't shared with ORBIT yet"), 'and it never calls it all done when it can not see the tickets');
}
{ // Customer Journey: your own customers first, and one click never finishes a job
  const p = open(), { run, me } = p; me({ home: 'cjt', team: 'Customer Journey' });
  load(p, [cust('Not Mine', { cjt: 'Lee', meets: [meet('m1', -1, '09:00')] }), cust('Promised', { cjt: 'Kim Test', spoke: [{ id: 'f1', kind: 'Call', day: day(WED, -9), summary: 's', outcome: 'Send the plan', next: day(WED, -1), nextWho: 'Kim', done: false, who: 'Kim Test' }] }), cust('Write Up', { cjt: 'Kim Test', meets: [meet('m2', -2, '09:00')] })]);
  const l = run('hbJobs()'); eq(l.map((j) => j.n).sort(), ['Not Mine', 'Promised', 'Write Up']); eq(l[2].n, 'Not Mine', 'yours first');
  eq([l.find((j) => j.n === 'Write Up').a, l.find((j) => j.n === 'Promised').a], [{ jn: 'write', id: 'm2' }, null], 'a box to fill in opens. Ticking something off is never one click from Home');
  assert(!/data-jn="(follow|kept)"/.test(run('hbInside()')));
}
{ // Every other team, and nobody's team
  const p = open(), { run, me } = p; load(p, [cust('Soon', { renews: day(WED, 20) }), cust('Later', { renews: day(WED, 300) })]);
  me({ home: 'deliv', team: 'Delivery' }); eq(run('hbJobs()').map((j) => [j.n, j.t, j.s]), [['Soon', 'ELP due', 'Renews in 20 days']]);
  for (const home of ['dex', 'finops', 'intel']) { me({ home }); eq(run('hbJobs()'), [], home); assert(!/undefined|NaN/.test(run('hbInside()')), home); }
  me({ home: 'dex' }); assert(run('hbInside()').includes("isn't connected yet") && !run('hbInside()').includes('Nothing is waiting'), 'a team with nothing connected is told so');
  me({ home: '' }); eq(run('homeBrief()'), '', 'no team, no brief'); assert(run('brief()').includes("doesn't know which team"));
}

/* ---------- 2. today's calls ---------- */
{
  const p = open(), { run, me, clock } = p, says = () => run('hbCalls().today.map((x) => [x.c.n, x.say])');
  load(p, [cust('Early', { meets: [meet('a', 0, '09:00')] }), cust('Now', { meets: [meet('b', 0, '11:45', { join: 'https://teams.example/x' })] }), cust('Soon', { meets: [meet('c', 0, '12:20', { join: 'javascript:alert(1)' })] }), cust('Late', { meets: [meet('d', 0, '16:00'), meet('r', 0, '16:30', { kind: 'Reminder' })] }), cust('Tomorrow', { meets: [meet('e', 1, '10:00'), meet('f', 2, '')] })]);
  eq(says(), [['Early', 'Finished'], ['Now', 'On now'], ['Soon', 'In 20 minutes'], ['Late', 'Good to call']], 'in order, and only meetings'); eq(run('hbCallRows(hbCalls().today).map((x) => x.c.n)'), ['Now', 'Soon', 'Late'], 'finished ones make room');
  const html = run('hbInside()'); assert(html.includes('href="https://teams.example/x"') && !html.includes('javascript:'), 'only a real link can be joined'); assert(!html.includes('our private note'));
  clock(WED + 6 * 36e5); eq(says().map((x) => x[1]), ['Finished', 'Finished', 'Finished', 'Finished'], 'it keeps up with the clock'); clock(WED);
  load(p, [cust('Theirs', { meets: [meet('a', 0, '13:30')] }), cust('Yours', { cjt: 'Kim Test', meets: [meet('b', 0, '15:00')] })]); eq([run('hbCalls().own'), says().map((x) => x[0])], [true, ['Yours']], 'yours, when you have any'); assert(run('hbInside()').includes('Your calls today'));
  load(p, [cust('Tomorrow', { meets: [meet('e', 1, '10:00')] })]); assert(/No calls today.*Tomorrow.*Call, tomorrow/.test(run('hbInside()')), 'none today, so the next one');
  me({ raw: { raise: true } }); eq(run('hbCalls()'), null); assert(!run('hbInside()').includes('No calls today'), "it can't know, so it doesn't say");
}

/* ---------- 3. since yesterday ---------- */
{
  const p = open(), { run, me } = p, news = () => run('hbNews().map((x) => [x.n, x.t])'), of = (n) => run('hbNews().find((x) => x.n === n0)', { n0: n });
  const names = ['Dropped', 'Better', 'A Little', 'New Colour', 'No Score Then', 'First Reading', 'Old News', 'New Problem'];
  load(p, [...names.map((n) => cust(n)), cust('Hot', { hot: { level: 'Red', since: iso(WED, 20), why: 'Their call' } }), cust('Going', { deals: [{ id: 'd', end: day(WED, 40), answer: 'Leaving', answered: day(WED, -1) }] }), cust('Spoke', { spoke: [{ id: 's', kind: 'QBR', day: day(WED, -1), outcome: 'All agreed', who: 'Lee' }] }), cust('Live', { projects: [{ name: 'Rollout', status: 'Completed', open: false, finished: day(WED, 0), who: 'Lee' }] })],
    [{ c: 'Dropped', title: 'Help', number: 'CS1', day: day(WED, 0), done: '', who: '', via: 'ServiceNowCustomer' }, { c: 'Spoke', title: 'Ages ago', number: 'CS2', day: day(WED, -5), done: '', who: '', via: 'ServiceNowCustomer' }, { c: 'Old News', title: 'Sorted', number: 'CS3', day: day(WED, -9), done: day(WED, -1), who: 'Lee', via: 'ServiceNowCustomer' }],
    { Dropped: reading(40, { day: 60, week: 60 }, fix('connector|One', 'red', 9, { since: iso(WED, 5) })), Better: reading(80, { day: 70 }), 'A Little': reading(80, { day: 79 }), 'New Colour': reading(74, { day: 75 }), 'No Score Then': reading(20, { day: null, week: 90 }), 'First Reading': reading(20, { day: null, week: null }, fix('connector|One', 'red', 9, { since: iso(WED, 5) })),
      'Old News': { ...reading(20, { day: 90 }), checkedAt: iso(WED, 100) }, 'New Problem': reading(60, { day: 61 }, fix('connector|Two', 'red', 9, { since: iso(WED, 5) }), fix('connector|Three', 'red', 9, { since: iso(WED, 500) })) });
  eq(news(), [['Going', "They're leaving"], ['Dropped', 'Health down 20, from 60 to 40'], ['Hot', 'Made HOT'], ['New Colour', 'Health down 1, from 75 to 74'], ['New Problem', 'connector|Two'], ['Live', 'Rollout finished'], ['Spoke', 'QBR written up by Lee'], ['Better', 'Health up 10, from 70 to 80'], ['Old News', 'Finished: Sorted']]
    .sort((a, b) => of(b[0]).w - of(a[0]).w || of(b[0]).d - of(a[0]).d || a[0].localeCompare(b[0])), 'what changed, the most serious first. Not a small change, a day with no score, a first reading or an old one');
  eq([of('Dropped').s, of('Dropped').more, of('Better').s], ['connector|One', 1, 'Back to healthy'], 'why, and how many other things'); assert(run('hbInside()').includes('Since yesterday<em>9</em>'));
  const a = run("askAnswer('what changed since yesterday?')"); assert(a && a.a.startsWith('9 customers have news since yesterday'), JSON.stringify(a && a.a));
  me({ home: 'cjt' }); eq(news().length, 9, 'looking after nobody, it is everybody'); load(p, [cust('Mine', { cjt: 'Kim Test' }), cust('Other', { hot: { level: 'Red', since: iso(WED, 2) } })]); eq(news(), [], 'only the ones you look after'); assert(run('hbInside()').includes('Nothing has changed'));
}

/* ---------- before Sync has been read, and on a PC ---------- */
{
  const p = open(); p.run('HB_MIN = -1; 1'); const html = p.run('hbInside()'); assert(html.includes('Reading your day from Sync') && !/Nothing|No calls/.test(html), 'nothing is known yet, so nothing is claimed');
  const pc = open(WED, ''); const h = pc.run('hbInside()'); assert(!/undefined|NaN|null/.test(h) && /Do first<span class="smp"> · sample/.test(h) && !h.includes('Reading your day'), 'a PC has only the sample, and says so');
}
console.log("Home's daily brief checks passed");
