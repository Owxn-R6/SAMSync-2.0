// Never lose your place (web/northstar/shared/places.js): Back, Forward, refreshing and links open the right page, never one somebody can't see, and no address has a customer's name in it. build.ps1 runs it: node tests/places.test.js
const assert = require('assert'), fs = require('fs'), path = require('path'), vm = require('vm');
const web = path.join(__dirname, '..', 'web', 'northstar'), read = (f) => fs.readFileSync(path.join(web, f), 'utf8');

// A pretend browser: its history is a list of steps, and Back and Forward move along it
const steps = [{ state: null, hash: '' }]; let at = 0, over = false, toasts = [], escapes = 0;
const listeners = {}, on = (t, f) => (listeners[t] = listeners[t] || []).push(f), id = '831f36f3-cd15-4d11-af60-7363264822b3';
const hashOf = (u) => (u.includes('#') ? u.slice(u.indexOf('#')) : '');
const page = { console, URL, Math, setTimeout: (f) => f(), clearTimeout() {}, IN_APP: false, BESIDE_SAMSYNC: true, SAMFEED: { ok: true }, SRCLIVE: null, CLICK: null, WS: { open: false }, KeyboardEvent: class { constructor(t, o) { Object.assign(this, { t }, o); } },
  location: { protocol: 'https:', origin: 'https://orbit.example', pathname: '/northstar/', search: '', get hash() { return steps[at].hash; } },
  history: { get state() { return steps[at].state; }, pushState(s, _, u) { steps.length = at + 1; steps.push({ state: JSON.parse(JSON.stringify(s)), hash: hashOf(u) }); at++; }, replaceState(s, _, u) { steps[at] = { state: JSON.parse(JSON.stringify(s)), hash: hashOf(u) }; }, go(n) { at += n; pop(); } },
  document: { addEventListener: on, querySelector: () => (over ? {} : null), activeElement: { dispatchEvent: (e) => { assert.strictEqual(e.key, 'Escape'); escapes++; over = false; } } }, navigator: {},
  S: { in: false, view: 'brief', cust: null, ask: null }, ME: { areas: ['tech', 'intel'], admin: false }, toast: (m) => toasts.push(m), adminPages: () => page.ME.admin, svOn: () => false, ic: (k) => k, E: (s) => s,
  PLAT: { 'Snow Atlas': 1 }, VENDORS: [['Flexera', 0, 0, ['Snow Atlas']]], CTABS: [['fix'], ['trail'], ['teams'], ['who']], SV_TABS: [['do']], custTabs: () => page.CTABS,
  teamOf: (k) => ({ tech: { k: 'tech', menu: ['todo', 'eng'] }, intel: { k: 'intel', menu: ['todo'] }, finops: { k: 'finops', menu: ['todo'] } }[k]) };
page.window = { addEventListener: on }; page.CUSTS = [{ n: 'Contoso Ltd', ss: { id: id.toUpperCase() } }, { n: 'Fabrikam & Sons' }]; page.allCust = () => page.CUSTS; page.find = (n) => page.CUSTS.find((c) => c.n === n);
page.custView = () => (page.S.cv && page.S.cv.n === page.S.cust ? page.S.cv : (page.S.cv = { n: page.S.cust, tab: 'fix' })); page.svView = () => ({});
vm.createContext(page); vm.runInContext(read('shared/places.js'), page, { filename: 'places.js' }); const run = (s) => vm.runInContext(s, page), S = page.S;
const pop = () => listeners.popstate.forEach((f) => f({ state: steps[at].state }));
// The parts of go() in motion.js that places need. The check at the end makes sure the real one still has them
page.go = (change) => { const was = S.cust; run('placeLeave()'); change(); if (S.cust !== was) { S.cv = null; S.svcv = null; S.jnv = null; } run('placeMore()'); page.custView(); run('placeKeep(true)'); };
const go = (o) => page.go(() => Object.assign(S, o)), back = () => page.history.go(-1), fwd = () => page.history.go(1);

go({ in: true }); assert.strictEqual(steps.length, 1, 'signing in is not a step'); assert.strictEqual(page.location.hash, '', 'Home has no address');
go({ view: 'customers' }); go({ cust: 'Contoso Ltd' }); assert.strictEqual(page.location.hash, `#/customer/${id}`); assert.strictEqual(steps.length, 3);
S.cv.tab = 'trail'; listeners.click.forEach((f) => f({ target: { closest: () => null } })); assert.strictEqual(page.location.hash, `#/customer/${id}/trail`); assert.strictEqual(steps.length, 3, 'a tab is not a step, but the address knows it');
go({ view: 'team', team: 'tech', tt: 'todo', cust: null }); assert.strictEqual(page.location.hash, '#/team/tech/todo');
back(); assert(S.cust === 'Contoso Ltd' && S.view === 'customers' && S.cv.tab === 'trail', 'Back opens the customer again, on the tab they were on'); back(); assert(S.view === 'customers' && !S.cust); fwd(); fwd(); assert(S.view === 'team' && S.tt === 'todo' && !S.cust);

// Questions are steps too, but only in memory: they can have a customer's name in them
go({ view: 'brief', tt: null, ask: 'Tell me everything about Contoso Ltd', askt: 'x' }); go({ ask: 'Who is HOT?' }); back(); assert.strictEqual(S.ask, 'Tell me everything about Contoso Ltd'); assert.strictEqual(S.askt, S.ask, 'and nothing half typed comes back');
go({ view: 'customers', ask: null, cust: 'Fabrikam & Sons' }); assert(/^#\/customer\/n[0-9a-z]{6,14}$/.test(page.location.hash), 'a customer Sync has no id for gets letters'); const letters = page.location.hash;
assert(!/contoso|fabrikam|everything/i.test(JSON.stringify(steps)), "no name and no question is in any address, or in the browser's history"); assert(!/contoso|fabrikam/i.test(run('CUSTS.map(custLink).join() + CUSTS.map(linkBtn).join()')), 'or in a link');
assert.strictEqual(run('nameKey(" fabrikam & sons ")'), run('nameKey("Fabrikam & Sons")')); const many = new Set(Array.from({ length: 20000 }, (_, i) => run('nameKey')(`Customer ${i}`))); assert.strictEqual(many.size, 20000, 'no two customers share letters');

// A box on top: Back closes it, and the page stays
over = true; const here = at; back(); assert(escapes === 1 && at === here && S.cust === 'Fabrikam & Sons', 'Back closes what is on top first');
go({ set: 'Fabrikam & Sons' }); back(); assert(!S.set && S.cust === 'Fabrikam & Sons', 'Back from settings is their page');

// Signing in again and refreshing: the same page. An address with no step of ours is a link somebody sent
const start = (hash, state = null, me = {}) => { steps.length = 0; steps.push({ state, hash }); at = 0; toasts = []; Object.keys(S).forEach((k) => delete S[k]); Object.assign(S, { in: false, view: 'brief', cust: null }); Object.assign(page.ME, { areas: ['tech', 'intel'], admin: false }, me); run('PLACE.late = null'); page.go(() => { S.in = true; run('placeFirst()'); }); };
start(letters); assert(S.cust === 'Fabrikam & Sons' && S.view === 'customers', 'a link opens the customer'); start(`#/customer/${id}/who`); assert(S.cust === 'Contoso Ltd' && S.cv.tab === 'who');
start(`#/customer/${id}/trail`, { orbit: { v: 'team', t: 'tech', tt: 'todo', c: id, tab: 'trail' }, i: 4, top: 260 }); assert(S.view === 'team' && S.tt === 'todo' && S.cust === 'Contoso Ltd' && S.cv.tab === 'trail' && run('PLACE.i') === 4 && run('PLACE.top') === 260, 'refreshing keeps everything');
start('#/customers', { orbit: { v: 'team', t: 'tech' }, i: 1 }); assert.strictEqual(S.view, 'customers', 'an address typed over an old step wins'); start('#/customers/v%3AFlexera'); assert.strictEqual(S.cp, 'v:Flexera'); start('#/customers/<b>'); assert.strictEqual(S.cp, null);
start('#/how-scores-work'); assert.strictEqual(S.view, 'scoring');

// Never a page they can't see, and nothing breaks on nonsense
for (const h of ['#/people', '#/sources/src', '#/team/finops/todo', '#/team/nope', '#/team/__proto__']) { start(h); assert(S.view === 'brief' && !S.cust && page.location.hash === '', `${h} is Home for somebody who can't see it`); assert(toasts[0].includes("can't open that page")); }
start('#/sources/src', null, { admin: true }); assert(S.view === 'sources' && S.srcv === 'src'); start('#/people', null, { admin: true }); assert.strictEqual(S.view, 'people');
for (const h of ['#/', '#/%E0%A4%A', '#/nonsense', '#/customer/', '#/customer/Contoso Ltd', '#x']) { start(h); assert(S.view === 'brief' && !S.cust, `${h} is just Home`); }
start('#/team/tech/<img>'); assert(S.view === 'team' && S.tt === null, "a page that isn't one of theirs is the team's main page");

// Sync's customers can arrive after signing in: the link waits, and the address with it. Somebody who has moved on isn't pulled back
page.SAMFEED = null; const all = page.CUSTS; page.CUSTS = []; start(`#/customer/${id}/who`); assert(!S.cust && page.location.hash === `#/customer/${id}/who` && !toasts.length, 'it waits'); assert.strictEqual(run('placeLate()'), '');
page.SAMFEED = { ok: true }; page.CUSTS = all; assert.strictEqual(run('placeLate()'), 'Contoso Ltd'); S.cust = 'Contoso Ltd'; S.cv = null; run('placeMore()'); assert.strictEqual(S.cv.tab, 'who'); assert.strictEqual(run('placeLate()'), '', 'only once');
page.SAMFEED = null; page.CUSTS = []; start(`#/customer/${id}`); go({ view: 'platform' }); page.SAMFEED = { ok: true }; page.CUSTS = all; assert.strictEqual(run('placeLate()'), '', 'they clicked somewhere else first');
start('#/customer/nzzzzzzz'); assert(!S.cust && toasts[0].includes("isn't in ORBIT"), 'somebody who has been removed says so');

// Signing out: nothing of theirs is left for the next person
go({ cust: 'Contoso Ltd' }); go({ cust: null, view: 'platform' }); S.in = false; run('placeForget()'); assert(page.location.hash === '' && page.history.state === null); back(); assert(page.location.hash === '' && !S.cust, 'and Back shows nothing');
assert(!/<button/.test((page.IN_APP = true, run('linkBtn(CUSTS[0])'))), "the desktop app's address is no use to anybody else, so no link there");

// The real pages use it
const motion = read('shared/motion.js'), enter = read('pages/sign-in.js'); for (const s of ['placeLeave();', 'placeMore(); draw(); placeKeep(true);', "k === 'out' || PLACE.pop"]) assert(motion.includes(s), `go() has ${s}`);
assert(enter.includes('else placeFirst();') && enter.includes('if (!msg) placeForget();') && read('shared/saving.js').includes('wanted() || placeLate()') && read('pages/search.js').includes('placeKeep(true)'));
const named = Object.keys(run('PLACE_NAMES')), menu = [...read('shared/menu.js').matchAll(/nav\('(\w+)', '/g)].map((m) => m[1]).filter((v) => v !== 'brief'); assert.deepStrictEqual(menu.filter((v) => !named.includes(v)), [], 'every page in the menu has an address');
for (const f of ['pages/customer/customer-page.js', 'pages/customer/in-setup.js', 'teams/customer-journey/journey-customer.js', 'teams/sam-intelligence/service-page.js']) assert(read(f).includes('${linkBtn(c)}'), `${f} has Copy link`);

console.log('Never lose your place: all good');
