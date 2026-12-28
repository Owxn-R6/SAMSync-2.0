// Checks SAM Technical's Monday meeting (monday.js and monday-jobs.js): which week it's about, who needs help and why, the jobs that carry over, and that no customer's name or typed words are left when names are hidden.
// It loads the whole page with made-up customers and nothing to draw on. build.ps1 runs it: node tests/monday.test.js
const assert = require('assert'), fs = require('fs'), path = require('path'), vm = require('vm');

const dir = path.join(__dirname, '..', 'web', 'northstar'), eq = assert.deepStrictEqual, MON = Date.parse('2026-12-28T09:00:00Z');
const FILES = [...fs.readFileSync(path.join(dir, 'index.html'), 'utf8').matchAll(/<script src="([^"?]+)"/g)].map((m) => m[1]);
// The whole page, every file in the order index.html has them. sent: everything it saved, as [store, key, value]. heard: what the page listens for
function open(now = MON) {
  let at = now; class Fixed extends Date { constructor(...a) { super(...(a.length ? a : [at])); } static now() { return at; } }
  const sent = [], heard = {};
  const el = () => { const a = {}; return { a, style: { setProperty() {}, removeProperty() {} }, dataset: {}, classList: { add() {}, remove() {}, toggle() {}, contains: () => false }, setAttribute: (k, v) => { a[k] = v; }, getAttribute: (k) => a[k] ?? null, removeAttribute() {}, appendChild() {}, append() {}, prepend() {}, remove() {}, focus() {}, addEventListener() {}, querySelector: () => null, querySelectorAll: () => [], closest: () => null, getContext: () => null, insertAdjacentHTML() {}, animate: () => ({ finished: Promise.resolve(), addEventListener() {} }), children: [], click() {} }; };
  const page = { console, URL, URLSearchParams, TextEncoder, Date: Fixed, location: { hash: '', pathname: '/', search: '', hostname: 'localhost' }, history: { replaceState() {}, pushState() {}, state: null }, navigator: { userAgent: '', clipboard: { writeText: async () => {} } }, localStorage: { getItem: () => null, setItem() {}, removeItem() {} }, sessionStorage: { getItem: () => null, setItem() {}, removeItem() {} },
    document: { hidden: true, body: el(), documentElement: el(), head: el(), readyState: 'complete', createElement: el, createElementNS: el, createDocumentFragment: el, createTreeWalker: () => ({ nextNode: () => null }), querySelector: (s) => (s === 'meta[name="orbit-signin"]' ? { content: 'samsync' } : null), querySelectorAll: () => [], addEventListener: (k, f) => { (heard[k] = heard[k] || []).push(f); }, getElementById: (id) => (id === 'root' ? el() : null) },
    fetch: () => new Promise(() => {}), setTimeout: () => 0, clearTimeout() {}, setInterval: () => 0, clearInterval() {}, requestAnimationFrame: () => 0, cancelAnimationFrame() {}, matchMedia: () => ({ matches: true, addEventListener() {}, addListener() {} }), addEventListener() {}, removeEventListener() {}, innerWidth: 1536, innerHeight: 730, devicePixelRatio: 1, getComputedStyle: () => ({ getPropertyValue: () => '' }),
    MutationObserver: class { observe() {} disconnect() {} }, ResizeObserver: class { observe() {} disconnect() {} }, IntersectionObserver: class { observe() {} disconnect() {} }, Image: class {}, performance: { now: () => 0 }, crypto: { randomUUID: () => 'x' } };
  page.NodeFilter = { SHOW_TEXT: 4 }; page.Node = page.Element = page.HTMLElement = page.Event = class {}; page.window = page.self = page.globalThis = page; vm.createContext(page);
  for (const f of FILES) { if (f === 'start.js') vm.runInContext('draw = quietDraw = outsideEnter = () => {};', page); try { vm.runInContext(fs.readFileSync(path.join(dir, f), 'utf8'), page, { filename: f }); } catch (e) { e.message = `${f}: ${e.message}`; throw e; } }
  const run = (code, more) => { Object.assign(page, more); return JSON.parse(JSON.stringify(vm.runInContext(code, page) ?? null)); };
  const me = (o) => run('Object.assign(ME, m0); 1', { m0: { name: 'Alex Reed', team: 'Technical', home: 'tech', areas: ['tech'], admin: false, view: false, samsync: 'https://sync.example/', raw: { raise: true, journey: true }, ...o } });
  page.kept0 = (a) => sent.push(JSON.parse(a)); run('go = (f) => f(); keep = (...a) => { kept0(JSON.stringify(a)); }; 1'); me({}); sent.length = 0;
  return { page, run, me, sent, heard, clock: (t) => { at = t; } };
}
const day = (n, from = MON) => new Date(from + n * 864e5).toISOString().slice(0, 10), stamp = (n) => new Date(MON + n * 864e5).toISOString();
let ids = 0; const uid = () => `00000000-0000-4000-a000-${String(++ids).padStart(12, '0')}`;
const cust = (n, more) => ({ id: uid(), n, active: true, sn: 'a'.repeat(32), plats: ['Snow Atlas'], contacts: [], renews: '2027-09-22', cases: [], meets: [], spoke: [], deals: [], projects: [], sow: [], kept: {}, ...more });
const step = (name, done, more) => ({ name, done, now: false, who: '', day: '', on: '', ...more });
const proj = (name, who, more) => ({ id: uid(), name, work: 'Implementation', status: 'In Progress', who, open: true, booked: day(-20), due: day(20), wait: '', finished: '', steps: [step('Kick-off', true, { on: day(-15) }), step('Install the agents', false, { now: true, day: day(2) }), step('Sign-off', false)], note: null, ...more });
const call = (d, time, more) => ({ id: uid(), title: 'x', kind: 'Check-in', status: 'Confirmed', day: day(d), time, mins: 30, who: 'Grace Bennett', people: '', note: '', join: '', at: 'a', ...more });
const CUST = [
  cust('Contoso Ltd', { projects: [proj('Fine and dandy', 'Alex Reed')], meets: [call(1, '10:00')] }),
  cust('Litware Inc', { projects: [proj('Held up', 'Alex Reed', { wait: 'the Litware server list', note: { text: 'Litware said Tuesday', at: stamp(-2), who: 'Alex Reed' } })], meets: [call(3, '11:00')] }),
  cust('Fabrikam Inc', { projects: [proj('Late one', 'Jordan Blake', { due: day(-3), steps: [step('Kick-off', true, { on: day(-4) }), step('Upgrade Fabrikam', false, { now: true, day: day(-4) })] })] }),
  cust('Woodgrove Bank', { projects: [proj('Nobody has it', '')], meets: [call(20, '09:00')] }),
  cust('Tailspin Toys', { projects: [proj('All done', 'Priya Nair', { open: false, status: 'Completed', finished: day(-5) })] })];
function meeting(now) { const p = open(now); p.run('TH = TH || { base: [], customers: [], generatedAt: "" }; TH.base = []; takeSamSync(f0); linkTH(); 1', { f0: { v: 1, ok: true, at: new Date(MON).toISOString(), customers: CUST, people: [['Alex Reed', 'SAM Technical'], ['Jordan Blake', 'SAM Technical'], ['Grace Bennett', 'Customer Journey']] } }); return p; }
const job = (t, more) => ({ t, c: '', on: '', who: '', help: false, done: false, by: 'Priya Nair', at: stamp(-7), ...more });

{ // Which week: this week's Monday, and at the weekend the one that's coming
  const p = open(), at = (d) => { p.clock(Date.parse(d + 'T09:00:00Z')); return [p.run('mnMon()'), p.run('mnWas()')]; };
  eq([at('2026-12-28'), at('2026-12-29'), at('2027-01-01'), at('2027-01-02'), at('2027-01-03'), at('2027-01-04')], [[0, -7], [-1, -8], [-4, -11], [2, -5], [1, -6], [0, -7]]);
}
{ // How far a score has moved since last Monday. Once this week's reading is in, "week" is only since yesterday, so it uses "last"
  const p = open(), mv = (x) => p.run('mnMove(x0)', { x0: { score: 70, past: { week: 60, last: 50 }, ...x } });
  eq([mv({ checkedAt: stamp(0) }), mv({ checkedAt: stamp(-3) }), mv({ checkedAt: stamp(-9) }), mv({ checkedAt: stamp(0), past: { week: 60 } }), mv({ checkedAt: stamp(0), past: null }), mv({ score: null })], [20, 10, null, null, null, null], 'and with nothing to compare with, it says nothing');
}
{ // Who needs help, worst first, and only for a reason that's in Sync
  const p = meeting(); eq(p.run('PROJ.map((x) => x.c).sort()'), ['Contoso Ltd', 'Fabrikam Inc', 'Litware Inc', 'Woodgrove Bank']);
  const need = () => p.run('mnNeeds().map((x) => [x.c, x.t, x.who])'); const l = need();
  eq(l.map((x) => x[0]).sort(), ['Fabrikam Inc', 'Litware Inc', 'Woodgrove Bank'], 'a project with nothing wrong is left alone'); const of = (n) => l.find((x) => x[0] === n);
  eq([of('Litware Inc')[1], of('Woodgrove Bank')[1], of('Fabrikam Inc')[1]], ['Waiting for the Litware server list', 'Nobody has this project yet', 'Should have finished on 25 December']); eq(of('Litware Inc')[2], 'Alex Reed', 'and who to talk to');
  // Somebody who asks goes to the top, once, even when their project is stuck too
  p.run('MONDAY.mask0000001 = j0; 1', { j0: job('Need a hand with their proxy', { c: 'Litware Inc', on: p.run("mnOn(PROJ.find((x) => x.c === 'Litware Inc'))"), help: true, by: 'Alex Reed' }) });
  eq([need()[0], need().length], [['Litware Inc', 'Need a hand with their proxy', 'Alex Reed'], 3]); p.run('MONDAY.mask0000001.done = true; 1'); eq(need().find((x) => x[0] === 'Litware Inc')[1], 'Waiting for the Litware server list', 'once it is sorted, what is in Sync shows again');
}
{ // This week's calendar: calls and project dates, in order, and nothing from another week
  const p = meeting(), l = p.run("mnWeek().map((x) => [x.d, x.time, x.c, x.k])"); assert(l.every((x) => x[0] >= 0 && x[0] <= 6)); eq(l.filter((x) => x[3] === 'cjt').map((x) => [x[0], x[1], x[2]]), [[1, '10:00', 'Contoso Ltd'], [3, '11:00', 'Litware Inc']]); assert(l.some((x) => x[3] === 'tech' && x[0] === 2)); eq(l.map((x) => x[0]), l.map((x) => x[0]).sort((a, b) => a - b));
  // Customer Journey's calls say what we have to sort out first, and who knows
  const c = p.run('mnCalls().map((x) => [x.c, x.lv, x.who, x.l.length > 0])'); eq(c.map((x) => x[0]), ['Contoso Ltd', 'Litware Inc'], 'this week and next, soonest first'); eq(c[1][2], 'Alex Reed'); assert(c[1][3]);
  // Done since last Monday: a step from before that isn't counted
  eq(p.run('(() => { const d = mnDone(); return [d.off.map((x) => x.c), d.steps.map((x) => x.c)]; })()'), [['Tailspin Toys'], ['Fabrikam Inc']]);
}
{ // Jobs carry over until they're ticked off
  const p = meeting(); p.run('Object.assign(MONDAY, j0); 1', { j0: { mold0000001: job('Still to do', { at: stamp(-14), who: 'Alex Reed' }), mold0000002: job('Done on Wednesday', { done: true, doneAt: stamp(-5), doneBy: 'Priya Nair' }), mold0000003: job('Done weeks ago', { at: stamp(-30), done: true, doneAt: stamp(-20) }), mnew0000001: job('Agreed today', { at: stamp(0) }), mask0000002: job('A question', { help: true }) } });
  eq(p.run('mnTold().map((j) => j.t)'), ['Still to do', 'Done on Wednesday'], "last time's: still to do, or done since. Not today's, and not somebody asking for help"); eq(p.run('mnJobs().map((j) => j.t)'), ['Still to do', 'Agreed today']); eq(p.run('mnAsks().map((j) => j.t)'), ['A question']); eq(p.run('mnMine().length'), 1);
  eq(p.run('mnDeck().map((s) => s.k)'), ['mn-week', 'mn-last', 'mn-help', 'mn-proj', 'mn-cal', 'mn-cjt', 'mn-health', 'mn-raised', 'mn-jobs']); eq(open().run('mnDeck().map((s) => s.k)').includes('mn-last'), false, 'the first meeting has nothing to look back on');
  assert(p.run('mnsLast()').includes('Alex Reed'), 'it says who has it');
  // Ticking one off saves just the six things the service takes, and it's shown straight away
  p.sent.length = 0; p.run("mnTick('mold0000001'); 1"); eq([p.run('MONDAY.mold0000001.done'), p.run('MONDAY.mold0000001.doneBy')], [true, 'Alex Reed']); eq(p.sent.map((x) => x.slice(0, 2)), [['monday', 'mold0000001']], 'saved once');
  eq(Object.keys(p.sent[0][2]).sort(), ['c', 'done', 'help', 'on', 't', 'who'], 'who ticked it, and when, is for the service to say');
  assert(/^[a-z0-9]{10,24}$/.test(p.run('mnKey()')) && p.run('mnKey()') !== p.run('mnKey()')); assert(p.run('[mnKey()].concat(MN_HAS).length') === 7);
  // Only SAM Technical, Customer Journey and admins can change anything
  const can = (o) => { p.me(o); return p.run('mnCan()'); }; eq([can({}), can({ home: 'cjt' }), can({ home: 'deliv' }), can({ home: 'deliv', admin: true }), can({ view: true, admin: false, home: 'tech' })], [true, true, false, true, false]);
  p.me({ home: 'deliv', admin: false }); p.sent.length = 0; p.run("mnTick('mnew0000001'); 1"); eq([p.sent.length, p.run('MONDAY.mnew0000001.done')], [0, false]); for (const s of ['mnsHelp()', 'mnsJobs()', "mnPage(teamOf('tech'))"]) assert(!/data-mnadd|<button class="mn-ed"/.test(p.run(s)), s);
}
{ // Every slide and step draws, with nothing missing, and what people typed is never read as code
  const p = meeting(); p.run('Object.assign(MONDAY, j0); 1', { j0: { mbad0000001: job('<img src=x onerror=alert(1)>', { c: 'Contoso Ltd', who: '<b>Bad</b>' }), mbad0000002: job('Ring Litware about "it"', { c: 'Litware Inc', help: true, by: '<i>Me</i>' }) } });
  const all = () => p.run('(() => { const l = []; mnDeck().forEach((s) => { for (let i = 0; i < s.steps; i++) l.push([s.k + i, s.html(i)]); }); l.push(["page", PR.anon ? "" : mnPage(teamOf("tech"))]); return l; })()');
  const shown = all(); assert(shown.length > 15); for (const [k, h] of shown) assert(!/undefined|NaN|\[object|<img src=x|<b>Bad|<i>Me/.test(h), `${k}: ${(h.match(/.{60}(?:undefined|NaN|\[object|<img src=x|<b>Bad|<i>Me).{40}/) || [])[0]}`);
  // Hide names: no customer's name, and nothing anybody typed, because it could say who it is. A button may still know which customer it opens
  p.run('PR.anon = true; 1'); const words = CUST.map((c) => c.n).concat(['Litware', 'server list', 'Upgrade Fabrikam', 'Late one', 'Held up', 'about &quot;it']);
  for (const [k, h] of all()) { const seen = h.replace(/<[^>]*>/g, ' ') + [...h.matchAll(/(?:title|aria-label)="([^"]*)"/g)].map((m) => m[1]).join(' '); for (const w of words) assert(!seen.includes(w), `${k} still shows ${w} when names are hidden`); }
}
{ // With no projects, calls or readings it still opens, and says so
  const p = open(); for (const [k, h] of p.run('mnDeck().map((s) => [s.k, s.html(0)])')) assert(h && !/undefined|NaN/.test(h), k); assert(p.run('mnsHelp()').includes('Nobody is stuck') && p.run('mnsProjects(0)').includes('No open projects'));
}
{ // A click never moves the meeting on, the box has the keyboard while it's open. Starting it from the search bar is in ask-answers.test.js
  const read = (f) => fs.readFileSync(path.join(dir, f), 'utf8'), present = read('teams/sam-technical/present.js'), css = read('teams/sam-technical/styles/monday.css');
  assert(present.includes('!PR.day && !PR.mon) prNext();') && present.includes("if (!PR.open || document.getElementById('mnbox')) return;") && read('shared/saving.js').includes('#mnbox') && read('shared/places.js').includes('#mnbox')); assert(!/PR_SLIDES|psToday/.test(FILES.map(read).join('\n')), "the team's old slides are gone");
  assert(css.includes('prefers-reduced-motion: no-preference') && !/#[0-9a-f]{6}/i.test(css.replace(/color: #fff/g, '')), "it uses ORBIT's own colours, so light and dark both work");
}
console.log('Monday meeting checks passed');