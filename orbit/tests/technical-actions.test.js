// Checks SAM Technical's Team actions (technical-actions.js): each problem in one place, who has what, and what came in this week. build.ps1 runs it: node tests/technical-actions.test.js
const assert = require('assert'), fs = require('fs'), path = require('path'), vm = require('vm');

const dir = path.join(__dirname, '..', 'web', 'northstar'), eq = assert.deepStrictEqual, NOW = Date.parse('2026-12-23T12:00:00Z');   // a Wednesday
class Fixed extends Date { constructor(...a) { super(...(a.length ? a : [NOW])); } static now() { return NOW; } }
function open(signin) {
  const page = { console, Date: Fixed, location: { hash: '', pathname: '/', search: '' }, history: { replaceState() {} }, saved: () => {}, kept: [], shown: [], said: [],
    document: { hidden: true, body: { appendChild() {} }, querySelector: (s) => (s === 'meta[name="orbit-signin"]' && signin ? { content: signin } : null), querySelectorAll: () => [], addEventListener() {}, getElementById: () => null },
    fetch: () => new Promise(() => {}), setTimeout() {}, matchMedia: () => ({ matches: true }), applyAlign() {}, CSET: {}, ALIGN: {}, SYNCC: [], TEAMS: [{ k: 'tech', n: 'SAM Technical' }], HEALTH: {}, START: new Map(), S: {}, copy: (o) => JSON.parse(JSON.stringify(o)), linkEng() {}, PR: {},
    custBadge: () => '', avCol: () => '#fff', softcatTeam: () => '', custPeople: () => '', draw() {}, quietDraw() {}, outsideEnter() {}, api: () => new Promise(() => {}),
    menuHead: () => '<h1>Team actions</h1><p></p>', initials: (n) => n.slice(0, 1), bar: String };
  vm.createContext(page);
  for (const f of ['shared/sample-data.js', 'shared/helpers.js', 'pages/customer/in-setup.js', 'pages/customer/fixes.js', 'shared/platforms.js', 'teams/sam-technical/technical-health.js', 'teams/sam-technical/projects.js', 'teams/sam-technical/duj.js', 'teams/every-team/team-numbers.js', 'teams/every-team/engagement.js', 'shared/samsync.js', 'pages/customer/cases.js', 'pages/team-actions.js',
    'teams/sam-technical/raise-case.js', 'teams/sam-technical/ready-to-raise.js', 'pages/customer/trail.js', 'teams/sam-technical/present-customer.js', 'pages/customer/risk-signals.js', 'teams/sam-technical/health-parts.js', 'teams/sam-technical/sow.js', 'teams/sam-technical/technical-actions.js', 'start.js'])
    vm.runInContext(fs.readFileSync(path.join(dir, f), 'utf8'), page, { filename: f });
  vm.runInContext('toast = (m) => said.push(m); keep = (...a) => kept.push(a); showPeek = (...a) => shown.push(a); closePeek = () => {};'.replace(/(\w+) = /g, 'globalThis.$1 = '), page);
  page.ME = vm.runInContext("Object.assign(ME, { name: 'Kim Test', team: 'Technical', home: 'tech', raw: { raise: true } })", page);   // the page's own, so changing it here changes it there
  return { page, run: (code, more) => { Object.assign(page, more); return JSON.parse(JSON.stringify(vm.runInContext(code, page) ?? null)); } };
}
const ago = (h) => new Date(NOW - h * 36e5).toISOString(), kase = (number, title, who, more) => ({ id: number, number, title, state: 'New', who, opened: ago(30), updated: ago(3), via: 'ServiceNowCustomer', group: 'Asset Intelligence: SAM Technical', ...more });
const cust = (n, more) => ({ n, active: true, plats: ['Snow Atlas'], contacts: [['Pat Lead', 'IT Manager', true]], renews: '2027-01-22', cases: [], ...more }), fix = (key, level, points) => ({ key, level, points, title: key, text: key });
const late = (n) => ({ c: 'Alpha', title: `Case ${n}`, number: `CS00009${n}`, done: '', who: 'Lee', via: 'ServiceNowCustomer', url: '' });
const feed = { v: 1, ok: true, access: { cases: true, projects: true, asked: true }, customers: [
  cust('Alpha', { asked: [{ issue: 'connector|Saved', at: ago(1), auto: false }], cases: [kase('CS0000001', 'Old <b>one</b>', '', { opened: ago(50) }), kase('CS0000002', 'Just in', '', { opened: ago(.5) }), kase('CS0000003', 'Somebody has it', 'Lee Fixer'), kase('CS0000004', 'Not ours', '', { group: 'SAM Support' }), kase('CS0000005', 'Waiting on them', 'Kim Test', { state: 'Awaiting Info' })] }),
  cust('Beta', { hot: { level: 'Red' }, cases: [kase('CS0000006', 'We raised this', '', { via: 'ORBIT', issue: 'connector|Raised', opened: ago(20) })], projects: [{ name: 'Rollout', status: 'On Hold', open: true, wait: 'Their firewall change', who: 'Kim Test' }] }), cust('Gamma'),
], recent: [{ ...late(1), day: '2026-12-21' }, { ...late(2), day: '2026-12-23', who: '' }, { ...late(3), day: '2026-12-20' }, { ...late(4), day: '2026-12-14', done: '2026-12-22' }, { ...late(5), day: '2026-12-13', done: '2026-11-30' }, { ...late(6), day: '2026-12-22', via: 'ORBIT' }, { ...late(7), day: '2026-12-22', via: 'ServiceNowTeam' }, { ...late(8), day: '2026-12-22', via: 'Unknown' }] };
const reading = (score, band, ...fixes) => ({ checkedAt: ago(5), devices: 100, reporting: 90, reportingPct: 90, target: 70, days: 7, score, raw: score, band, parts: [], serviceNowSysId: 's', fixes });

/* ---------- next to Sync ---------- */
{
  const { page, run } = open('samsync');
  Object.assign(page.HEALTH, { Alpha: reading(60, 'amber', fix('connector|One', 'amber', 5), fix('connector|Saved', 'red', 9)), Beta: reading(40, 'red', fix('connector|Raised', 'red', 9), fix('connector|Two', 'red', 8), fix('connector|Three', 'amber', 7)) });
  run('takeSamSync(f0); linkTH(); 1', { f0: feed });
  eq(run('taQueue().map((x) => [x.no, x.via])'), [['CS0000002', 'cust'], ['CS0000006', 'orbit'], ['CS0000001', 'cust']], 'tickets nobody has, newest first, and never another team\'s');
  const top = run('taQueueBox()'); assert(top.includes('Longest wait <b>2 days</b>') && (top.match(/<em>New<\/em>/g) || []).length === 1 && top.includes('Old &lt;b&gt;one&lt;/b&gt;'), 'the longest wait, what has only just come in, and titles written safely');
  eq(run("taIn('raise').map((x) => x.key)"), ['connector|Two', 'connector|Three', 'connector|One'], 'only problems with no case and nothing saved for review, worst customer first');
  eq(run("taIn('going').map((x) => x.no)"), ['CS0000003'], 'somebody has these'); eq(run("taIn('wait').map((x) => [x.n, x.s.split(/[, ]/)[0]])"), [['Alpha', 'Awaiting'], ['Alpha', 'Saved'], ['Beta', 'On']], 'on the customer, on whoever reviews it, or on hold');
  const places = run("taQueue().map((x) => x.no).concat(['going', 'wait'].flatMap((t) => taIn(t).map((x) => x.no)).filter(Boolean))"); assert.strictEqual(new Set(places).size, places.length, 'a case is only ever in one place');

  // Taking one
  run("taTake('CS0000001'); 1"); eq(page.kept.map((a) => [...a]), [['takes', 'CS0000001', true]], 'the page only says which ticket. The service says who');
  assert(!run('taQueue().map((x) => x.no)').includes('CS0000001'), 'it leaves the queue');
  const mine = run("taIn('going').find((x) => x.no === 'CS0000001')"); assert(mine.took && mine.s === 'You have it. Not in ServiceNow yet', 'and it never claims ServiceNow knows');
  run("taCaseBox('CS0000001'); 1"); assert(page.shown[0][1].includes('Put your name on it in ServiceNow too') && page.shown[0][1].includes('The customer') && page.shown[0][1].includes('Pat Lead, IT Manager'), 'the panel says what to do next and who to talk to');
  run("TAKES['CS0000003'] = { who: 'Kim Test' }; 1"); eq(run("taIn('going').find((x) => x.no === 'CS0000003').who"), 'Lee Fixer', "ServiceNow's own name always wins");
  run("taTake('CS0000001', true); 1"); eq([run('taQueue().length'), [...page.kept[1]]], [3, ['takes', 'CS0000001', null]], 'and it can be put back');

  // This week, from Monday
  eq(run("[taMonday(), taToday()].map((n) => new Date(n * 864e5).toISOString().slice(0, 10))"), ['2026-12-21', '2026-12-23'], 'a week starts on the Monday');
  const week = run('taWeekBox()'); assert(/data-tawk="cust"><b class="display">2<\/b>.*?2 last week/.test(week) && /data-tawk="orbit"><b class="display">1<\/b>.*?0 last week/.test(week), 'this week and last week, by customers and by ORBIT');
  assert(week.includes('<b>2</b> raised another way') && week.includes('Monday: 1 by customers, 0 by ORBIT'), 'the rest are said too, so nothing is hidden');
  run("taWeekList('cust'); 1"); assert(page.shown[1][1].indexOf('Today') < page.shown[1][1].indexOf('Monday') && page.shown[1][1].includes('Nobody yet') && page.shown[1][2] === 'list', 'newest first, by day');
  eq(run("taIn('done').map((x) => x.no)"), ['CS000094'], 'finished this month, and not last month');

  // The cards
  const cards = () => run('taCards()'); let h = cards(); assert(h.indexOf('data-tac="Beta"') < h.indexOf('data-tac="Alpha"') && h.includes('Check 2 cases') && h.includes('Renews in 30 days'), 'a card for each customer, worst first');
  assert(!/raise all/i.test(h) && (h.match(/class="btn sm "/g) || []).length === 1, 'no way to raise them all at once, and one main button');
  run("S.taq = 'alp'; 1"); h = cards(); assert(h.includes('data-tac="Alpha"') && !h.includes('data-tac="Beta"'), 'finding a customer'); run("S.taq = ''; S.tat = 'wait'; S.tamine = true; 1"); h = cards(); assert(h.includes('CS0000005') && h.includes('Their firewall change') && !h.includes('Saved for review'), 'just mine'); run("S.tat = 'raise'; S.tamine = false; 1");

  // Looking without being able to act
  Object.assign(page.ME, { team: 'Delivery', home: 'deliv' }); const look = run("taPage({ n: 'SAM Technical', c: '#fff' })"); assert(!look.includes('data-tatake') && !look.includes('data-ready') && look.includes('Only SAM Technical can act on it') && look.includes('data-tac="Beta"'), 'another team sees it all and can not act on any of it');
  Object.assign(page.ME, { team: 'Technical', home: 'tech' });

  // A new ticket while you're here
  run('taNews(); 1'); eq([...page.said], [], 'what is there already is not news'); const more = JSON.parse(JSON.stringify(feed)); more.customers[2].cases = [kase('CS0000009', 'Help', '', { opened: ago(.1) })];
  run('takeSamSync(f0); taNews(); taNews(); 1', { f0: more }); eq([...page.said], ['New case from Gamma'], 'said once');

  // Sync's cases not shared yet: it says so, instead of saying nothing came in
  run('takeSamSync(f0); 1', { f0: { v: 3, ok: true, access: {}, recent: null, customers: [cust('Alpha', { cases: undefined })] } });
  assert(run('taQueueBox()').includes("aren't shared with ORBIT yet") && run('taWeekBox()').includes("aren't shared with ORBIT yet") && !run('taQueueBox()').includes('somebody on it'), 'no made-up good news');
}

/* ---------- on a PC, where only ORBIT's own cases are known ---------- */
{
  const { page, run } = open('');
  run("RAISED[allCust()[0].n] = { 'connector|A': { id: 'i', number: 'CS1', title: 'One', issue: 'connector|A', raisedAt: '2026-12-22T09:00:00Z', assignedTo: 'Kim Test', closedAt: '', check: '' } }; 1");
  const week = run('taWeekBox()'); assert(week.includes('Only known next to Sync') && /data-tawk="orbit"><b class="display">1</.test(week), 'who raised the rest is not guessed');
  assert(!/undefined|NaN|null/.test(run("['raise', 'going', 'wait', 'done'].map((t) => { S.tat = t; return taPage({ n: 'SAM Technical', c: '#fff' }); }).join('')")), 'nothing missing on any tab');
}
console.log("SAM Technical's Team actions checks passed");
