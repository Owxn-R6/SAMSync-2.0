// Checks the customer list, and that scores there are lit (pages/customers.js, scoreBar in pages/customer/fixes.js, styles/23-glowing-bars.css). build.ps1 runs it: node tests/customer-list.test.js
const assert = require('assert'), fs = require('fs'), path = require('path'), vm = require('vm'), web = path.join(__dirname, '..', 'web', 'northstar'), read = (f) => fs.readFileSync(path.join(web, f), 'utf8');
const band = (n) => ({ score: n, band: n >= 75 ? 'green' : n >= 50 ? 'amber' : 'red', parts: [] }), who = (n, score, more) => ({ n, plats: ['Snow Atlas'], contacts: [], am: '', th: score == null ? null : band(score), ...more });
let all = []; const page = { S: {}, ME: {}, BESIDE_SAMSYNC: true, PLAT: { 'Snow Atlas': '#1', Xensam: '#2' }, PLAT_WHAT: {}, VENDORS: [['Flexera', '', '#1', ['Snow Atlas']], ['Xensam', '', '#2', ['Xensam']]], E: String, avCol: () => '#1', custBadge: () => '', platPills: () => '', ic: () => '', SPARKS: '',
  hotOf: (c) => c.hot || null, hotTag: (c) => (c.hot ? 'HOT' : ''), hotRag: () => 'r', inSetup: () => false, mine: () => [], unassigned: () => [], hotCust: () => all.filter((c) => c.hot), allCust: () => all, few: (l) => l.slice(0, 5), document: { addEventListener() {} } };
page.vendorOf = (p) => page.VENDORS.find((v) => v[3].includes(p)); vm.createContext(page);
const th = read('teams/sam-technical/technical-health.js'); vm.runInContext(['thBand', 'thScore'].map((k) => th.match(new RegExp(`^const ${k} = .*$`, 'm'))[0]).join('\n'), page);
for (const f of ['pages/customer/fixes.js', 'pages/customers.js']) vm.runInContext(read(f), page, { filename: f });
const run = (x) => vm.runInContext(x, page), rows = () => run('custList()').split('data-c="').slice(1).map((x) => ({ n: x.split('"')[0], score: (x.match(/ sc">(\d+)</) || [])[1], bar: (x.match(/class="fill (\w)" style="width:(\d+)%"/) || []).slice(1).join(), pill: (x.match(/pill (\w) sc/) || [])[1], says: x.includes('Not measured') }));

all = [who('Beta', 81), who('Alpha', null), who('Delta', 26), who('Gamma', 60)]; page.S = { cp: 'all' };
{ // Everybody measured has a glowing bar and a lit pill that agree with each other, healthy ones too: on 23 Dec 2026 every real customer was green, so nothing on Customers was lit at all
  const r = rows(); assert.deepStrictEqual(r.map((x) => x.n), ['Alpha', 'Beta', 'Delta', 'Gamma']);
  assert.deepStrictEqual(r.map((x) => [x.score, x.bar, x.pill, x.says]), [[undefined, '', undefined, true], ['81', 'g,81', 'g', false], ['26', 'r,26', 'r', false], ['60', 'a,60', 'a', false]]);
}
{ // Sorted by health: worst first, then best first. Somebody with no score is last both ways, so they never look like the worst or the best
  page.S.cs = ['health', 1]; assert.deepStrictEqual(rows().map((x) => x.n), ['Delta', 'Gamma', 'Beta', 'Alpha']); assert(run('custList()').includes('title="Best first"'));
  page.S.cs = ['health', -1]; assert.deepStrictEqual(rows().map((x) => x.n), ['Beta', 'Gamma', 'Delta', 'Alpha']); assert(run('custList()').includes('title="Worst first"'));
  all.push(who('Omega', 100)); page.S.cs = ['health', 1]; assert.strictEqual(rows()[3].n, 'Omega', '100 is better than 81, though it starts with a 1'); all.pop();
}
{ // Where nobody has been measured there's no column of blanks, and a sort by health left over from another list doesn't break this one
  const was = all; all = [who('Zed', null, { plats: ['Xensam'] }), who('Yan', null, { plats: ['Xensam'] })]; page.S = { cp: 'Xensam', cs: ['health', 1] };
  const html = run('custList()'); assert(!html.includes('data-csort="health"') && !html.includes('Not measured')); assert.deepStrictEqual(rows().map((x) => x.n), ['Yan', 'Zed']); all = was;
}
{ // The short list and HOT customers show it too, and somebody HOT with no score still has their row
  all.push(who('Hot one', null, { hot: { why: 'Escalated' } })); page.S = { cp: 'all' }; const l = run("S.cp = 'Snow Atlas'; custFirst()"); assert(l.includes('fill r" style="width:26%') && l.includes('Escalated') && l.includes('HOT')); all.pop();
}
{ // Nobody needs a look: it says so, and still shows the healthy ones, lowest first
  const was = all; all = [who('Best', 99), who('Good', 80), who('New', null)]; page.S = { cp: 'Snow Atlas' }; const l = run('custFirst()'); assert(l.includes('Nothing needs you here') && l.includes('data-call="1">Show all 3')); assert.deepStrictEqual(l.split('data-c="').slice(1).map((x) => x.split('"')[0]), ['Good', 'Best']); assert(l.includes('fill g" style="width:80%')); all = was;
}
{ // How a lit pill looks is in one file only, so another can't quietly turn it off again. How the score is made up starts open, or its bars couldn't be seen
  const glow = read('styles/23-glowing-bars.css'), lit = glow.match(/^\.pill\.sc:is\(\.r, \.a, \.g\) \{.*$/m); assert(lit && /box-shadow: [^;]*var\(--glow\)[^;]*var\(--mid\)/.test(lit[0]), 'a score pill gives off its own colour');
  for (const f of ['styles/28-clean-pages.css', 'teams/sam-technical/styles/technical-health.css']) for (const rule of read(f).match(/[^{}]*\.sc\b[^{}]*\{[^}]*\}/g) || []) assert(!/background|box-shadow/.test(rule), `${f} changes how a score pill is lit: ${rule.trim()}`);
  assert(read('pages/customer/customer-page.js').includes("folds: ['made']"));
}
console.log('Customer list checks passed');
