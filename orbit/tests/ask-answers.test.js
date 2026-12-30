// Checks everything the search bar can answer and do (pages/ask-answers.js, ask-customer.js, ask-do.js, my-day.js and search.js). It asks every question on the list, and nothing may be saved, sent or raised.
// All the customers are made up. build.ps1 runs it: node tests/ask-answers.test.js
const assert = require('assert'), fs = require('fs'), path = require('path'), vm = require('vm');

const dir = path.join(__dirname, '..', 'web', 'northstar'), eq = assert.deepStrictEqual, WED = Date.parse('2026-12-23T12:00:00Z');
const FILES = [...fs.readFileSync(path.join(dir, 'index.html'), 'utf8').matchAll(/<script src="([^"?]+)"/g)].map((m) => m[1]);
// The whole page, every file in the order index.html has them, with nothing to draw on. pressed: every button the search bar pressed, and saved: anything that tried to save
function open(now = WED) {
  let at = now; class Fixed extends Date { constructor(...a) { super(...(a.length ? a : [at])); } static now() { return at; } }
  const pressed = [], sent = [];
  const el = () => { const a = {}; return { a, style: { setProperty() {}, removeProperty() {} }, dataset: {}, classList: { add() {}, remove() {}, toggle() {}, contains: () => false }, setAttribute: (k, v) => { a[k] = v; }, getAttribute: (k) => a[k] ?? null, removeAttribute() {}, appendChild() {}, append() {}, prepend() {}, remove() {}, focus() {}, addEventListener() {}, querySelector: () => null, querySelectorAll: () => [], closest: () => null, getContext: () => null, insertAdjacentHTML() {}, animate: () => ({ finished: Promise.resolve(), addEventListener() {} }), children: [], click() { pressed.push(this.href ? { href: this.href } : { ...a }); } }; };
  const body = el(), root = el();
  const page = { console, URL, URLSearchParams, TextEncoder, Date: Fixed, location: { hash: '', pathname: '/', search: '', hostname: 'localhost' }, history: { replaceState() {}, pushState() {}, state: null }, navigator: { userAgent: '', clipboard: { writeText: async () => {} } }, localStorage: { getItem: () => null, setItem() {}, removeItem() {} }, sessionStorage: { getItem: () => null, setItem() {}, removeItem() {} },
    document: { hidden: true, body, documentElement: root, head: el(), readyState: 'complete', createElement: el, createElementNS: el, createDocumentFragment: el, createTreeWalker: () => ({ nextNode: () => null }), querySelector: (s) => (s === 'meta[name="orbit-signin"]' ? { content: 'samsync' } : null), querySelectorAll: () => [], addEventListener() {}, getElementById: (id) => (id === 'root' ? root : null) },
    fetch: (u, o) => { if (o && o.method && o.method !== 'GET') sent.push([u, o.body]); return new Promise(() => {}); }, setTimeout: () => 0, clearTimeout() {}, setInterval: () => 0, clearInterval() {}, requestAnimationFrame: () => 0, cancelAnimationFrame() {}, matchMedia: () => ({ matches: true, addEventListener() {}, addListener() {} }), addEventListener() {}, removeEventListener() {}, innerWidth: 1536, innerHeight: 730, devicePixelRatio: 1, getComputedStyle: () => ({ getPropertyValue: () => '' }),
    MutationObserver: class { observe() {} disconnect() {} }, ResizeObserver: class { observe() {} disconnect() {} }, IntersectionObserver: class { observe() {} disconnect() {} }, Image: class {}, performance: { now: () => 0 }, crypto: { randomUUID: () => 'x' } };
  page.NodeFilter = { SHOW_TEXT: 4 }; page.Node = page.Element = page.HTMLElement = page.Event = class {}; page.window = page.self = page.globalThis = page; vm.createContext(page);
  for (const f of FILES) { if (f === 'start.js') vm.runInContext('draw = quietDraw = outsideEnter = () => {};', page); try { vm.runInContext(fs.readFileSync(path.join(dir, f), 'utf8'), page, { filename: f }); } catch (e) { e.message = `${f}: ${e.message}`; throw e; } }
  const run = (code, more) => { Object.assign(page, more); return JSON.parse(JSON.stringify(vm.runInContext(code, page) ?? null)); };
  const me = (o) => run('Object.assign(ME, m0); 1', { m0: { name: 'Kim Test', team: 'Technical', home: 'tech', areas: ['tech', 'cjt', 'intel', 'deliv'], admin: true, view: false, samsync: 'https://sync.example/', console: 'https://admin.example/', raw: { raise: true, journey: true }, ...o } });
  run('go = (f) => f(); 1'); me({}); sent.length = 0;
  return { page, run, me, pressed, sent, clock: (t) => { at = t; } };
}
const iso = (now, h) => new Date(now - h * 36e5).toISOString(), day = (now, d) => new Date(now + d * 864e5).toISOString().slice(0, 10), wk = (n) => day(WED, n);
let ids = 0; const uid = () => `00000000-0000-4000-a000-${String(++ids).padStart(12, '0')}`;
const kase = (number, title, who, more) => ({ id: number, number, title, state: 'New', who, opened: iso(WED, 30), updated: iso(WED, 3), via: 'ServiceNowCustomer', group: 'Asset Intelligence: SAM Technical', ...more });
const cust = (n, more) => ({ id: uid(), n, active: true, sn: 'a'.repeat(32), plats: ['Snow Atlas'], contacts: [['Pat Lead', 'IT Manager', true]], renews: '2027-09-22', cases: [], meets: [], spoke: [], deals: [], projects: [], sow: [], kept: {}, ...more });
const fix = (key, level, points, more) => ({ key, level, points, title: key, text: key, ...more }), meet = (id, d, time, more) => ({ id, title: 'x', kind: 'Call', status: 'Confirmed', day: wk(d), time, mins: 30, who: '', people: '', note: 'our private note', join: '', at: 'a', ...more });
const deal = (id, end, more) => ({ id, start: wk(end - 365), end: wk(end), svc: 's1', by: wk(end - 30), told: '', toldBy: '', answer: '', answered: '', at: 'a', ...more });
const con = (name, more) => ({ name, type: name, lastSync: iso(WED, 3), ...more });
// Made-up readings, with everything a real one has
const reading = (score, past, fixes = [], more) => ({ checkedAt: iso(WED, 5), devices: 100, reporting: 90, reportingPct: 90, target: 70, days: 7, score, raw: score, band: score >= 75 ? 'green' : score >= 50 ? 'amber' : 'red', serviceNowSysId: 's', latestAgent: '7.2.0', latestExtender: '6.1.0',
  parts: [['coverage', 'Devices', 40], ['connectors', 'SaaS and cloud connectors', 25], ['extenders', 'Extenders', 20], ['agents', 'Agents', 15]].map(([key, name, max]) => ({ key, name, max, got: Math.round(max * score) / 100, note: '' })),
  connectors: [con('Microsoft 365'), con('Azure')], extenders: [{ name: 'EXT-1', status: 'Running', state: 'green', release: '6.1.0', behind: 0, lastHeartbeat: iso(WED, 1) }], agentVersions: [{ version: '7.2.0', devices: 90, support: 'supported', current: 'current' }],
  agentSystems: [{ name: 'Windows 11', family: 'Windows', best: '7.2.0', versions: [{ version: '7.2.0', devices: 90, support: 'supported', at: 'newest' }] }], fixes, past, ...more });
const services = [{ id: 's1', name: 'Service one', plat: 'Snow Atlas', silent: 'Renews', amount: 30, unit: 'days', reviews: 3, calls: 0, promises: [{ id: 'p1', what: 'A review', team: 'cjt', every: 3, counts: 'QBR' }, { id: 'p2', what: 'A position', team: 'intel', every: 6, counts: '' }] }];
const feed = (customers, recent = [], more) => ({ v: 1, ok: true, at: iso(WED, 0.05), access: { cases: true, projects: true, asked: true, journey: true, sow: true }, customers, recent, services, ...more });
const load = (p, customers, recent, health = {}, more) => p.run('Object.keys(HEALTH).forEach((k) => delete HEALTH[k]); Object.assign(HEALTH, h0); TH = TH || { base: [], customers: [], generatedAt: "" }; TH.base = []; takeSamSync(f0); linkTH(); 1', { f0: feed(customers, recent, more), h0: health });

/* ---------- a book of made-up customers with a bit of everything ---------- */
const L = (kind, type, item, more) => ({ kind, type, item: item || '', n: null, why: '', on: '2026-01-12', by: 'Pat Lead', ...more });
const book = (p) => load(p, [
  cust('Contoso Ltd', { am: 'Kim Test', consultant: 'Priya Nair', cjt: 'Kim Test', intel: 'Marcus Lee', hot: { level: 'Red', since: iso(WED, 90), why: 'Unhappy with reporting' }, cases: [kase('CS0010040', 'Connector stopped', ''), kase('CS2', 'Upgrade agents', 'Kim Test', { state: 'On Hold', updated: iso(WED, 24 * 9), opened: iso(WED, 24 * 30) })], meets: [meet('m1', 0, '15:00', { join: 'https://teams.example/x' }), meet('m2', 6, '', { kind: 'QBR' }), meet('m0', -2, '10:00')],
    spoke: [{ id: 'f1', kind: 'Call', day: wk(-9), summary: 'Went well', outcome: 'Send the plan', next: wk(-1), nextWho: 'Kim', done: false, who: 'Kim Test' }], deals: [deal('d1', 40, { answer: 'Staying', answered: wk(-1) })], renews: wk(40), projects: [{ id: uid(), name: 'Old rollout', status: 'Completed', open: false, finished: wk(-20), who: 'Lee' }],
    sow: [{ id: uid(), name: 'Install', ref: 'SOW-1', lines: [L('Signed', '', ''), L('Agreed', 'Devices', '', { n: 1500 }), L('Agreed', 'Connector', 'Microsoft 365'), L('Agreed', 'Connector', 'Salesforce'), L('Not included', 'Connector', 'Jira')] }] }),
  cust('Northwind Traders', { am: 'Sam Seller', renews: wk(85), deals: [deal('d2', 85)], projects: [{ id: uid(), name: 'Snow rollout', status: 'In Progress', open: true, due: wk(-3), who: 'Priya Nair' }], plats: ['Snow Atlas', 'Aternity'], contacts: [['Robin Vale', 'IT Director', true]] }),
  cust('Fabrikam Inc', { sn: '', renews: '', contacts: [], plats: [] }), cust('Fix Ltd', { deals: [deal('d3', 20, { answer: 'Leaving', answered: wk(-3) })], renews: wk(20) }),
], [{ c: 'Contoso Ltd', title: 'Help', number: 'CS9', day: wk(0), done: '', who: '', via: 'ServiceNowCustomer' }, { c: 'Contoso Ltd', title: 'Sorted', number: 'CS3', day: wk(-9), done: wk(-1), who: 'Lee', via: 'ServiceNowCustomer' }], {
  'Contoso Ltd': reading(40, { day: 60, week: 60, month: 55 }, [fix('connector|Azure', 'red', 25, { title: 'Snow Atlas connector Azure: Secret expired', text: 'Secret expired', since: iso(WED, 200) }), fix('extender|EXT-1', 'amber', 15, { title: 'Snow Extender EXT-1 is 3 releases behind' })], { devices: 1200, reporting: 700, reportingPct: 58.3, old90: 40,
    connectors: [con('Microsoft 365'), con('Azure', { lastSync: iso(WED, 24 * 12) })], extenders: [{ name: 'EXT-1', status: 'Running', state: 'green', release: '5.8.0', behind: 3, lastHeartbeat: iso(WED, 1) }],
    agentSystems: [{ name: 'Windows 11', family: 'Windows', best: '7.2.0', versions: [{ version: '7.2.0', devices: 600, support: 'supported', at: 'newest' }, { version: '6.7.0', devices: 50, support: 'ending', at: 'ending' }] }, { name: 'macOS 15', family: 'Mac', best: '7.2.0', versions: [{ version: '7.0.0', devices: 50, support: 'supported', at: 'behind' }] }, { name: 'Windows Server 2012', family: 'Windows Server', best: '6.7.0', versions: [{ version: '6.7.0', devices: 5, support: 'ending', at: 'limit' }] }] }),
  'Fix Ltd': reading(90, { week: 88, month: 70 }) });

/* ---------- which day it looks back to ---------- */
for (const [when, back, since] of [['2026-12-21', 3, 'Friday'], ['2026-12-22', 1, 'yesterday'], ['2026-12-25', 1, 'yesterday'], ['2026-12-26', 1, 'yesterday'], ['2026-12-27', 2, 'Friday']]) {
  const { run } = open(Date.parse(`${when}T09:00:00Z`)); eq(run('[dayBack(), daySince()]'), [back, since], when);
}
eq(open(Date.parse('2026-07-06T23:30:00Z')).run('[dayNow(), dayBack()]'), [30, 1], 'half past midnight in the UK in summer is already the next day');

const ask = (p, q) => p.run('(() => { const r = askReply(q0); return r && { ...r, l: (r.l || []).map((c) => c.n), num: 0, why: 0 }; })()', { q0: q });
const strip = (h) => String(h || '').replace(/<[^>]+>/g, ' ').replace(/\s+/g, ' ').trim(), all = (r) => JSON.stringify([r.a, r.b, r.rows, r.acts]);
const clean = (r, q) => { assert(r && r.a, `no answer: ${q}`); assert(!/undefined|NaN|\[object|>null|"null"/.test(all(r)), `${q}: ${all(r).slice(0, 300)}`); return r; };

/* ---------- every question on the list ---------- */
{
  const p = open(), { run } = p; book(p); const list = run('askAll()'), qs = list.flatMap((g) => g[1]); assert(qs.length >= 150, `only ${qs.length} things to ask`); eq(new Set(qs).size, qs.length, 'nothing is listed twice');
  for (const q of qs) for (const n of q.includes('…') ? ['Contoso Ltd', 'Northwind Traders', 'Fabrikam Inc'] : ['']) { const s = q.replace('…', n), r = clean(ask(p, s), s); assert(r.id !== 'rules' || r.l.length || /^(No|Every|Nobody|Nothing|My|We)|^\d|are|is/.test(r.a), s); if (n) assert(run('S.ask = q0; S.askAll = true; askBody()', { q0: s }).length > 40, s); }
  // The answers are the right ones
  for (const [q, id, a] of [['My cases', 'tixwho', 'You have 1 open case.'], ['Cases about connectors', 'tixabout', '1 open case mentions “connectors”.'], ['Projects waiting for sign-off', 'projsign'], ["Who isn't sure?", 'answers'], ['Who has to decide this month?', 'notice'], ["What's missing from their SOWs?", 'sowgaps'], ['What do our services promise?', 'services', 'We have 1 service.'], ['Connectors with an expired secret', 'consecret', '1 connector needs its sign-in sorting out.'],
    ['Quickest win', 'wins', 'Fix the Azure connector at Contoso Ltd.'], ['What should we fix at Contoso Ltd?', 'c.fix', 'Fix the Azure connector.'], ['Is Contoso Ltd staying?', 'c.renew', 'Contoso Ltd is staying.'], ['How many devices at Contoso Ltd?', 'c.device', 'Contoso Ltd has 1,200 devices, and 700 have reported in the last 7 days.'], ['Has Sync got a renewal date for Contoso Ltd?', 'c.sync', 'Yes. Renewal date: 1 February 2027.'], ['Has Sync got a contact for Fabrikam Inc?', 'c.sync', 'No. Sync has nothing under contacts for Fabrikam Inc.'], ["What's missing in Sync?", 's.gaps']])
  { const r = ask(p, q); eq([q, r.id], [q, id]); if (a) eq(strip(r.a), a); }
  eq(p.sent, [], 'asking never sends anything'); eq(p.pressed, [], 'and never presses anything');
}

/* ---------- the way people really type ---------- */
{
  const p = open(), { run } = p; book(p);
  for (const [q, id] of [['has sync got contoso', 'c.sync'], ['does sync have a contact for northwind', 'c.sync'], ['can sync get me contosos contacts', 'c.contact|c.sync'], ['can sync create a new customer', 'do.customer'], ['new customer Globex Holdings', 'do.customer'], ['has sync got globex', 's.not'], ['pull contoso’s tickets', 'c.ticket'], ['pull everything on northwind', 'c.all'], ['contoso', 'c.all'], ['whats wrong with contoso', 'c.why'], ['generate a health report for contoso', 'do.hpack'], ['make a qbr for contoso', 'do.qbr'],
    ['start the monday meeting', 'do.monday'], ['monday morning meeting', 'do.monday'], ['open the weekly presentation', 'do.monday'], ['stand-up', 'do.monday'], ['team day', 'do.day'], ['presentation', 'do.day'], ['play the trailer', 'do.trailer'], ['show me the sync and orbit video', 'do.trailer'], ['play the orbit & sync trailer', 'do.trailer'], ['trailer', 'do.trailer'], ["present the team's slides", 'do.monday'], ['present our numbers', 'do.slides'], ['ask for help with contoso', 'do.needhelp'], ["i'm stuck on northwind", 'do.needhelp'], ['does northwind need help', 'c.fix'],
    ['create slides for contoso', 'do.present'], ['book me a call with contoso tomorrow at 2', 'do.book'], ['log a call with northwind', 'do.write'], ["northwind said they're staying", 'do.renew'], ['has northwind said they are staying?', 'c.renew'], ['email contoso', 'do.email'], ['raise a ticket for contoso', 'c.raise'], ['close ticket CS0010040', 'do.close'], ['take cs0010040', 'do.take'], ['who has CS0010040', 'ticket'], ['what does priya nair have', 'person'], ['make it dark', 'do.dark'], ['make northwind hot', 'do.hot'],
    ["change contoso's account manager", 'do.edit'], ['delete contoso', 'do.retire'], ['what can i ask', 'help'], ['what can sync do', 's.what'], ['can sync do my washing', 's.unsure'], ['open sync', 'do.sync'], ['team actions', 'do.team'], ['go to customers', 'do.customers'], ['morning', 'catch'], ['anything new', 'since'], ['thank you', 'thanks'], ['when did sync last update', 's.read'], ['have we spoken to northwind', 'c.lastspoke'], ['is contoso ok', 'c.all']])
  { const r = clean(ask(p, q), q); assert(id.split('|').includes(r.id), `${q}: ${r.id}, not ${id}`); }
  for (const q of ['asdfgh', 'who won the football', '', '   ', '<script>', '…']) { const r = ask(p, q); assert(!r || r.id === 'help' || !/<script>/i.test(r.a), q); }
  eq(ask(p, 'the weather'), null, "it says so when it doesn't know, and never makes something up"); assert(run("S.ask = 'the weather'; askBody()").includes("I don't know that one yet."));
  // A command with no customer asks which one, and picking carries straight on. Somebody ORBIT hasn't got is never swapped for somebody it has
  const w = ask(p, 'book a call'); eq(w.a, 'Which customer?'); assert(w.rows[0].includes('data-ask="Book a call with Contoso Ltd"'), w.rows[0]); eq(w.rows.length, 4);
  for (const q of ['book a call with globex', 'raise a case for initech', 'add a contact to Globex Holdings']) assert(/ORBIT can&#39;t find|ORBIT can't find/.test(ask(p, q).a), q);
}

/* ---------- names that are words too, and names with code in them ---------- */
{
  const p = open(), { run } = p; load(p, [cust('Fix Ltd'), cust('Book People Ltd'), cust('Open <b>Doors</b>', { contacts: [['<img src=x>', '"><i>', true]] }), cust('Contoso Retail'), cust('Contoso Bank')], [], { 'Fix Ltd': reading(90, null), 'Open <b>Doors</b>': reading(40, null, [fix('connector|<u>x</u>', 'red', 9)]) });
  eq(run("askDo('Open Book People Ltd').t"), 'Open Book People Ltd', 'it opens them, and books nothing'); eq(ask(p, 'Fix Ltd').id, 'c.all', "a customer called Fix isn't a job to do");
  for (const q of run('askAll().flatMap((g) => g[1]).filter((q) => q.includes("…"))')) { const r = ask(p, q.replace('…', 'Open <b>Doors</b>')); assert(!/<b>Doors|<img src=x|<u>x/.test(all(r)), `${q}: ${all(r)}`); run('S.ask = q0; askBody()', { q0: q.replace('…', 'Open <b>Doors</b>') }); }
  const two = ask(p, 'Book a call with Contoso'); eq([two.a, two.rows.length], ['Which customer?', 2], 'two customers with that name, so it asks which');
}

/* ---------- doing things ---------- */
{
  const p = open(), { run, me, pressed, sent } = p; book(p); const does = (q) => { pressed.length = 0; run('askRun(askDo(q0)); 1', { q0: q }); return pressed[0] || null; }, act = (q) => run('(() => { const a = askDo(q0); return a && { ...a, c: a.c && a.c.n, fn: !!a.fn }; })()', { q0: q });
  // It presses the page's own buttons, so each thing is checked the same way as it is there
  eq(does('Book a QBR with Contoso Ltd next Tuesday at 2pm'), { 'data-jn': 'book', 'data-c': 'Contoso Ltd', 'data-id': 'm2' }); eq(act('Book a QBR with Contoso Ltd next Tuesday at 2pm').fill, [['jkind', 'QBR'], ['jday', '2026-12-29'], ['jtime', '14:00']], 'with what they said filled in');
  eq(does('Write up a call with Contoso Ltd'), { 'data-jn': 'write', 'data-c': 'Contoso Ltd', 'data-id': 'm0' }); eq(does('Health pack for Contoso Ltd'), { 'data-hpack': 'Contoso Ltd' }); eq(does('Start the Monday meeting'), { 'data-present': 'mon' }); eq(does('Ask for help with Contoso Ltd'), { 'data-mnadd': '', 'data-help': '1', 'data-c': 'Contoso Ltd' }); eq(does('Present to Contoso Ltd'), { 'data-present': 'customer', 'data-c': 'Contoso Ltd' }); eq(does('Take CS0010040'), { 'data-tacase': 'CS0010040' }); eq(does('Dark mode'), { 'data-theme-set': 'dark' }); eq(does('Settings for Contoso Ltd'), { 'data-act': 'settings', 'data-c': 'Contoso Ltd' });
  assert(does('Cancel the call with Contoso Ltd')['data-jn'] === 'book', 'cancelling opens the call. The person cancels it there');
  // Sync's own forms. The name goes after the #, so it's never sent to a server or kept in a log
  const id = run("find('Contoso Ltd').ss.id"); eq(does('Create a customer called Acme & Sons'), { href: 'https://sync.example/accounts?new=1#Acme%20%26%20Sons' }); eq(does('Add a contact to Contoso Ltd'), { href: `https://sync.example/accounts/${id}?tab=summary&new=contact` }); eq(does('Start a project for Contoso Ltd'), { href: `https://sync.example/consultancy?new=1&account=${id}` });
  assert(run("askDo('Create a customer called contoso ltd').t") === 'Open Contoso Ltd', "somebody who's already here isn't added twice"); eq(ask(p, 'Create a customer called <b>X</b>').a, 'Create &lt;b&gt;X&lt;/b&gt; in Sync.');
  eq(sent, [], 'nothing is saved, sent or raised'); const src = fs.readFileSync(path.join(dir, 'pages/ask-do.js'), 'utf8'); assert(!/jn: '(?:follow|kept)'/.test(src) && !/\bapi\(|\bfetch\(|jnSave|keep\(/.test(src), "and nothing in the file can: 'follow' and 'kept' save with one click, so they're never offered");
  // Days and times
  for (const [t, d, time] of [['tomorrow at 2', 1, '14:00'], ['friday 10am', 2, '10:00'], ['next wednesday at 9:30', 7, '09:30'], ['at 5pm', null, '17:00'], ['next month', null, ''], ['at 12am', null, '00:00'], ['at 25:00', null, '']]) eq(run('askSlot(t0)', { t0: t }), { d, time }, t);

  // Who can do what
  me({ view: true }); for (const q of ['Book a call with Contoso Ltd', 'Create a customer called Acme', 'Add a contact to Contoso Ltd', 'Write up a call with Contoso Ltd']) { const a = act(q); assert(a.no && !does(q), `somebody who can only look: ${q}`); } assert(!run('askAll().flatMap((g) => g[1])').some((q) => /^Create a customer|^Add a/.test(q)));
  assert(!/data-ready|new=/.test(all(ask(p, 'What can we raise for Contoso Ltd?')) + all(ask(p, 'Has Sync got a contact for Fabrikam Inc?'))), 'and no answer offers it either');
  me({ raw: { raise: true } }); assert(act('Book a call with Contoso Ltd').no && ask(p, 'Calls today').rows === undefined | !(ask(p, 'Calls today').rows || []).length, "no Customer Journey, so it says it can't"); assert(!run('askAll().flatMap((g) => g[1])').includes('Calls today'));
  me({ admin: false, areas: ['deliv'], console: '' }); for (const q of ['Team Day', 'Sources', 'People & access', 'Admin console']) { const a = act(q); assert(!a || a.no, q); } assert(!ask(p, "What's in the SOW for Contoso Ltd?").rows?.length, 'SOWs are only for the Technical pages');
  me({ samsync: '' }); eq(act('Create a customer called Acme').d, { act: 'conn' }, 'with no Sync, an admin adds them in ORBIT'); me({ samsync: '', admin: false }); assert(act('Create a customer called Acme').no && act('Open Contoso Ltd in Sync').no, 'no Sync, no link'); for (const s of ['javascript:alert(1)', 'http://evil.example/', 'nonsense']) { me({ samsync: s }); eq(run("syncUrl('/accounts')"), '', s); }
}

/* ---------- what it suggests while they type ---------- */
{
  const p = open(), { run, me } = p; book(p); const g = (t, at) => run('askGuess(t0, at0).map((x) => ({ ...x, act: x.act && x.act.id, x: 0 }))', { t0: t, at0: at ?? t.length });
  eq(g('con')[0].c, 'Contoso Ltd', 'a customer first'); eq(g('Dark mode')[0], { t: 'Switch to dark', s: 'Do', act: 'do.dark', x: 0 }, 'something it can do, so Enter does it');
  eq(g('Book a call with con')[0].act, 'do.book', 'it finishes the name'); assert(g('Book a call with con').some((x) => x.t === 'Book a call with Contoso Ltd')); assert(g('Cases for ').some((x) => x.ask === 'Cases for Contoso Ltd'), 'and offers yours when there is none yet');
  assert(g('who is').some((x) => x.ask === 'Who is critical?')); assert(g('health p').some((x) => x.fill === 'Health pack for …'), 'and a line that needs a customer goes in the bar'); assert(g('Health pack for …', 16).every((x) => !x.t.includes('…')), 'ready to pick one');
  for (const t of ['a', 'con', 'who', 'book', 'Book a call with ', 'zzz', 'sync', 'renew', '<b>', 'What should I do first?']) { const l = g(t); assert(l.length >= 1 && l.length <= 6, `${t}: ${l.length}`); eq(new Set(l.map((x) => x.t.toLowerCase())).size, l.length, t); assert(l.every((x) => x.c || x.go || x.act || x.ask || x.fill), t); }
  assert(!g('sign').some((x) => x.act), 'half a word never does anything'); assert.strictEqual(g('Who is leaving?')[0].ask, 'Who is leaving?', 'a question it knows goes first');
  // Typing never works a whole answer out, so it stays quick with hundreds of customers
  run('askAnswer = askEverybody = askAbout = () => { throw Error("too slow"); }; 1'); for (const t of ['book a call w', 'who needs a call', 'Tickets for con', 'what do we owe', 'why is contoso ltd red']) assert(g(t).length, t);
}

/* ---------- unusual device and licence changes (usage-alerts.js) ---------- */
{
  const p = open(), { run, me } = p;
  load(p, [cust('Contoso Ltd', { alerts: [{ id: 'a1', metric: 'devices_reporting', source: 'SnowAtlas', value: 60, usual: 100, day: wk(0) }] })], [], {}, { access: { journey: true } }); me({});
  const says = 'Reporting devices (Snow Atlas) fell to 60 from a usual 100 (down 40, 40%).';
  assert(all(ask(p, 'My day')).includes(says), 'My day lists it');
  const note = run("usageNote(find('Contoso Ltd'))"); assert(note.includes(says) && /data-usage="alertack"/.test(note) && /data-days="7"/.test(note), 'the note beside the score has its buttons');
  me({ view: true }); assert(!/data-usage/.test(run("usageNote(find('Contoso Ltd'))")), 'but not for somebody who can only look');
}

/* ---------- before Sync has been read, and with less shared ---------- */
{
  const p = open(), { run } = p; for (const q of run('askAll().flatMap((g) => g[1])')) { const r = ask(p, q); if (r) clean(r, q); }
  load(p, [cust('Alpha')], [], {}, { access: { journey: true }, recent: null }); for (const q of ['How many tickets are open?', 'Tickets finished this week', 'Tickets for Alpha', 'Which tickets has nobody got?']) assert(/shar|see/.test(ask(p, q).a + ask(p, q).b) && !/^No |has no /.test(ask(p, q).a), `${q} never says none when it can't see: ${ask(p, q).a}`);
}
console.log('Search bar answers and actions checks passed');
