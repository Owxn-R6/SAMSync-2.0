// Checks Customers: who's on it, in what order, what each card says, the filters and the search (pages/customers.js), and that scores are lit (styles/23-glowing-bars.css). build.ps1 runs it: node tests/customer-list.test.js
const assert = require('assert'), fs = require('fs'), path = require('path'), vm = require('vm'), web = path.join(__dirname, '..', 'web', 'northstar'), read = (f) => fs.readFileSync(path.join(web, f), 'utf8');
const band = (n) => ({ score: n, band: n >= 75 ? 'green' : n >= 50 ? 'amber' : 'red', parts: [], fixes: [] }), who = (n, score, more) => ({ n, plats: ['Snow Atlas'], contacts: [], am: '', th: score == null ? null : band(score), ...more });
const days = (n) => new Date(Date.now() - n * 864e5).toISOString(), on = {};
let all = []; const page = { S: {}, ME: {}, BESIDE_SAMSYNC: true, PLAT: { 'Snow Atlas': '#1', 'Flexera One': '#2', Xensam: '#3' }, VENDORS: [['Flexera', '', '#1', ['Snow Atlas', 'Flexera One']], ['Xensam', '', '#3', ['Xensam']]], avCol: () => '#1', custBadge: () => '', ic: () => '', SPARKS: '<sparks>', FLAME: '', plural: (n, w) => `${n} ${w}${n === 1 ? '' : 's'}`,
  E: (s) => String(s).replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/"/g, '&quot;'), hotOf: (c) => c.hot || null, hotRag: (h) => ({ Green: 'g', Amber: 'a' })[h.level] || 'r', hpHot: () => 'HOT', hotTag: () => '', inSetup: (c) => !!c.setup, mine: () => all.filter((c) => c.mine), unassigned: () => all.filter((c) => c.free), hotCust: () => all.filter((c) => c.hot), allCust: () => all, renewsIn: (c) => (c.ren == null ? null : c.ren), miniRing: (v, k) => `<ring ${k} ${v}>`,
  document: { addEventListener: (k, f) => { (on[k] = on[k] || []).push(f); } } };
page.vendorOf = (p) => page.VENDORS.find((v) => v[3].includes(p)); vm.createContext(page);
const th = read('teams/sam-technical/technical-health.js'); vm.runInContext(['thBand', 'thScore'].map((k) => th.match(new RegExp(`^const ${k} = .*$`, 'm'))[0]).join('\n'), page);
for (const f of ['pages/customer/fixes.js', 'pages/customers.js']) vm.runInContext(read(f), page, { filename: f });
const run = (x) => vm.runInContext(x, page), cards = () => run('custBody()').split('data-c="').slice(1).map((x) => ({ n: x.split('"')[0], ring: (x.match(/<ring (\w \d+)>/) || [])[1], says: (x.match(/<\/b><small>(.*?)<\/small>/) || [])[1] })), names = () => cards().map((x) => x.n), show = (S) => { page.S = S; return names(); };

all = [who('Beta', 81), who('Alpha', null), who('Delta', 26), who('Gamma', 60), who('New start', null, { setup: 1 }), who('Kappa', 90, { hot: { level: 'Amber' } }), who('Omega', null, { hot: { level: 'Red', why: 'Escalated', since: days(12.5) }, ren: 24 })];
{ // HOT first, the hottest at the top even with no score, then the lowest score, then no score yet, then the ones being set up. Nobody without a score is shown as a nought or a dash
  assert.deepStrictEqual(show({}), ['Omega', 'Kappa', 'Delta', 'Gamma', 'Beta', 'Alpha', 'New start']); assert.deepStrictEqual(cards().map((x) => x.ring), [undefined, 'g 90', 'r 26', 'a 60', 'g 81', undefined, undefined]);
  assert.deepStrictEqual(cards().slice(3).map((x) => x.says), ['Snow Atlas', 'Snow Atlas', 'Snow Atlas', 'Being set up']); assert.deepStrictEqual(show({ cp: 'all' }).length, 7);
}
{ // The search looks at names, contacts, account managers and platforms, every word has to match, a name comes before anything else, and the card says why it matched
  all[0].contacts = [['Sam Hill', 'IT Manager'], ['Delta Jones', 'Buyer']]; all[3].am = 'Priya Shah';
  assert.deepStrictEqual(show({ cq: 'delta' }), ['Delta', 'Beta']); assert.strictEqual(cards()[1].says, 'Delta Jones, Buyer'); assert(run('custBody()').includes('<b><mark>Delta</mark></b>'), 'what you typed is picked out');
  assert.deepStrictEqual(show({ cq: 'shah GAMMA' }), ['Gamma']); assert.strictEqual(cards()[0].says, 'Account manager Priya Shah'); assert.deepStrictEqual(show({ cq: ' hill beta ' }), ['Beta']); assert.deepStrictEqual(show({ cq: 'xensam' }), []);
  page.S = { cq: '<b>' }; assert(run('custBody()').includes('No customer matches “&lt;b>”'), 'and what you typed is never treated as part of the page');
  all.push(who('R&D <Labs>', null)); page.S = { cq: 'labs' }; assert(run('custBody()').includes('R&amp;D &lt;<mark>Labs</mark>>')); all.pop();
}
{ // The filters: the counts are right, somebody on two of a vendor's platforms counts once, and a vendor's platforms only drop down when it has several
  all[2].plats = ['Snow Atlas', 'Flexera One']; all[3].plats = ['Xensam']; all[0].mine = 1;
  const f = (S) => { page.S = S; return run('custFilters()').replace(/<sparks>/, '').split('data-cpick="').slice(1).map((x) => [x.split('"')[0], x.match(/aria-pressed="(\w+)"/)[1] === 'true', +x.match(/<(?:small|b)>(\d+)</)[1]]); };
  assert.deepStrictEqual(f({}), [['hot', false, 2], ['', true, 7], ['v:Flexera', false, 6], ['Xensam', false, 1], ['mine', false, 1]]);
  assert.deepStrictEqual(f({ cp: 'v:Flexera' }).slice(-2), [['Snow Atlas', false, 6], ['Flexera One', false, 1]]); const one = f({ cp: 'Flexera One' }); assert.deepStrictEqual(one.filter((x) => x[1]).map((x) => x[0]), ['v:Flexera', 'Flexera One'], 'its vendor stays lit'); assert.strictEqual(f({ cp: 'Xensam' }).length, 5, 'one platform needs no second row');
  assert.deepStrictEqual(show({ cp: 'Flexera One' }), ['Delta']); assert.strictEqual(cards()[0].says, '2 platforms'); assert.strictEqual(run('custPlace().n'), 'Flexera One'); assert.deepStrictEqual(show({ cp: 'mine' }), ['Beta']); assert.deepStrictEqual(show({ cp: 'v:Flexera', cq: 'gamma' }), []); assert(run('custBody()').includes('” here.'));
}
{ // The HOT filter says why, for how long and when they renew, and leaves out anything ORBIT doesn't know
  const w = show({ cp: 'hot' }), html = run('custBody()'), [a, b] = html.split('data-c="').slice(1); assert.deepStrictEqual(w, ['Omega', 'Kappa']);
  assert(a.includes('Escalated') && a.includes('HOT for 12 days') && a.includes('24 days</b> until they renew') && !a.includes('To fix')); assert(b.includes('Made HOT in Sync') && !b.includes('renew') && !/undefined|null|NaN/.test(html));
  all[5].th.fixes = [{ key: 'coverage', level: 'red', points: 9, title: 'Too few' }, { key: 'connector|A', level: 'amber', points: 4, title: 'Stopped' }]; all[5].th.reportingPct = 41.2; all[5].th.target = 70; const c = run('custBody()'); assert(c.includes('To fix <b>2</b>') && c.includes('% of devices are reporting (target 70%)') && c.includes('dot r') && c.includes('dot a'));
  const was = all; all = [who('Fine', 99)]; page.S = { cp: 'hot' }; assert(run('custBody()').includes('Nobody is HOT.')); page.S = {}; assert(!run('custFilters()').includes('data-cpick="hot"'), 'no HOT button when nobody is'); all = []; assert(run('custBody()').includes('No customers here yet.')); all = was;
}
{ // A big book starts with the first 120 cards, and one click shows everybody
  const was = all; all = Array.from({ length: 300 }, (_, i) => who(`C${i}`, i % 101)); assert.strictEqual(show({}).length, 120); assert(run('custBody()').includes('Show all 300')); assert.strictEqual(show({ call: true }).length, 300); assert(!run('custBody()').includes('Show all')); assert.strictEqual(show({ cq: 'c29' }).length, 11, 'searching looks through everybody, not just the first ones'); all = was;
}
{ // Choosing the filter you're on lets it go: a platform goes back to its vendor, anything else to everyone. It never opens a new page
  const box = { classList: { remove() {} }, querySelectorAll: () => [] }; Object.assign(page.document, { getElementById: () => box, querySelector: () => null, querySelectorAll: () => [] }); page.calm = () => true; page.CSS = { escape: String }; page.go = () => assert.fail('a filter is not a new page');
  const pick = (k) => { on.click.forEach((f) => f({ target: { closest: (q) => (q === '[data-cpick]' ? { dataset: { cpick: k } } : null) } })); return page.S.cp; };
  page.S = { call: true }; assert.strictEqual(pick('v:Flexera'), 'v:Flexera'); assert.strictEqual(page.S.call, false); assert.strictEqual(pick('Snow Atlas'), 'Snow Atlas'); assert.strictEqual(pick('Snow Atlas'), 'v:Flexera'); assert.strictEqual(pick('v:Flexera'), null); assert.strictEqual(pick('hot'), 'hot'); assert.strictEqual(pick('hot'), null); assert.strictEqual(pick('Xensam'), 'Xensam'); assert.strictEqual(pick(''), null);
}
{ // How a lit pill looks is in one file only, so another can't quietly turn it off again. How the score is made up starts open, or its bars couldn't be seen
  const glow = read('styles/23-glowing-bars.css'), lit = glow.match(/^\.pill\.sc:is\(\.r, \.a, \.g\) \{.*$/m); assert(lit && /box-shadow: [^;]*var\(--glow\)[^;]*var\(--mid\)/.test(lit[0]), 'a score pill gives off its own colour');
  for (const f of ['styles/28-clean-pages.css', 'teams/sam-technical/styles/technical-health.css']) for (const rule of read(f).match(/[^{}]*\.sc\b[^{}]*\{[^}]*\}/g) || []) assert(!/background|box-shadow/.test(rule), `${f} changes how a score pill is lit: ${rule.trim()}`);
  assert(read('pages/customer/customer-page.js').includes("folds: ['made']"));
}
console.log('Customer list checks passed');
