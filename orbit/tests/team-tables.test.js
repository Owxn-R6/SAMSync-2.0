// Checks the two pages that are one table of customers: Service score (sam-intelligence) and Licence positions (delivery), and what each team's pages are called. build.ps1 runs it: node tests/team-tables.test.js
const assert = require('assert'), fs = require('fs'), path = require('path'), vm = require('vm'), web = path.join(__dirname, '..', 'web', 'northstar'), read = (f) => fs.readFileSync(path.join(web, f), 'utf8');
const text = (h) => h.replace(/<[^>]+>/g, ' ').replace(/\s+/g, ' ').trim(), many = (n, w) => `${n} ${w}${n === 1 ? '' : 's'}`;
const base = (more) => vm.createContext({ console, document: { addEventListener() {} }, S: {}, ME: {}, E: (s) => String(s).replace(/&/g, '&amp;').replace(/</g, '&lt;'), ic: () => '', avCol: () => '#1', custBadge: () => '', miniRing: (v, k) => `<ring ${k} ${v}>`, hotOf: (c) => c.hot, hpHot: () => 'HOT', plural: many, andList: (l) => (l.length < 2 ? l.join('') : `${l.slice(0, -1).join(', ')} and ${l[l.length - 1]}`), ...more });

{ // Licence positions: real customers go by Sync's renewal date, soonest first, and are never said to be ready when ORBIT can't read their licences
  let all = []; const page = base({ allCust: () => all, renewsIn: (c) => c.ren, repPct: (x) => x.reportingPct, hpDevK: () => 'a', hpBar: (v, k, at) => `<bar ${k} ${v} ${at}>` }); for (const f of ['every-team/team-tables', 'delivery/licence-positions']) vm.runInContext(read(`teams/${f}.js`), page);
  const run = () => vm.runInContext('positions()', page), rows = () => run().rows.map((r) => [r.c.n, ...r.cells.map(text)]);
  const c = (n, ren, more) => ({ n, ren, am: 'Priya', err: [], ...more });
  all = [c('Later', 200), c('Soon', 12, { th: { reportingPct: 63, target: 70 } }), c('Nobody', null), c('Today', 0, { am: '' }), c('Edge', 60), c('Just over', 61), c('Gone', -4)];
  const l = rows(); assert.deepStrictEqual(l.map((x) => x[0]), ['Today', 'Soon', 'Edge', 'Just over', 'Later']); assert.deepStrictEqual(l.map((x) => x[2]), ['Due now', 'Due now', 'Due now', 'Not due yet due in 1 day', 'Not due yet due in 140 days']);
  assert(l[0][1].startsWith('Today ')); assert(l[1][1].startsWith('12 days ')); assert.strictEqual(l[0][4], 'Not set'); assert.strictEqual(l[1][3], '63% target 70%'); assert.strictEqual(l[0][3], 'Not measured');
  assert.strictEqual(run().line, '3 licence positions due, soonest renewal first'); assert.strictEqual(run().foot, "1 customer has no renewal date in Sync and 1 customer has one that's passed, so they aren't here.", 'and it says who is missing');
  all = [c('Ready', 20, { rd: 82 }), c('Waiting', 25, { rd: 40, err: ['No Oracle licences'] })]; assert.deepStrictEqual(rows().map((x) => x[2]), ['Ready to create licence data 82 out of 100', 'Waiting on data No Oracle licences']); assert.strictEqual(run().foot, '');
  all = []; assert.strictEqual(run().rows.length, 0); assert(run().none);
  // KEEP IN STEP: 60 days is also in Delivery's numbers and Team actions
  assert.strictEqual(vm.runInContext('POS_DUE', page), 60); assert(read('teams/delivery/team.js').includes('renewing(60)'));
}
{ // Service score: every managed customer, lowest first, and one ORBIT has nothing for says so instead of getting a nought
  const mk = (n, th, managed = true) => ({ n, managed, th: th == null ? null : { reportingPct: th } }), all = [mk('Contoso Ltd', 63), mk('Adventure Works', 98), mk('Fabrikam Inc', 80), mk('Tailspin Toys', 88), mk('Real Customer', 90), mk('Not managed', 90, false)];
  const page = base({ allCust: () => all, isManaged: (c) => c.managed, CSET: {}, CSET0: {}, healthLvl: (v) => (v >= 75 ? 'g' : v >= 50 ? 'a' : 'r'), RBANDS: ['r', 'a', 'g'], keep() {}, saved() {}, find: (n) => all.find((c) => c.n === n) }); delete page.andList;
  for (const f of ['every-team/team-tables', 'sam-intelligence/service-score', 'sam-intelligence/service-page']) vm.runInContext(read(`teams/${f}.js`), page, { filename: f });
  const t = vm.runInContext('svTablePage()', page), by = Object.fromEntries(t.rows.map((r) => [r.c.n, r])), cells = (n) => Array.from(by[n].cells, text); assert.strictEqual(t.rows.length, 5); assert(!by['Not managed']);
  const s = t.rows.filter((r) => r.ring).map((r) => r.ring[0]); assert.deepStrictEqual([...s], [...s].sort((a, b) => a - b)); assert.strictEqual(t.rows[4].c.n, 'Real Customer'); assert.strictEqual(by['Real Customer'].off, 'No score yet'); assert(t.note.startsWith('Sample numbers'));
  assert.strictEqual(cells('Contoso Ltd')[0], 'On hold only 63% of devices reporting'); assert.strictEqual(cells('Contoso Ltd')[2], '4 months old 1 of 2 in date'); assert.strictEqual(cells('Contoso Ltd')[3], '£18,400 120 licences short');
  assert.deepStrictEqual(cells('Adventure Works').slice(0, 3), ['Sent', 'Held', '3 months old 2 of 2 in date']); assert(cells('Fabrikam Inc')[1].startsWith('Missed')); assert.strictEqual(cells('Tailspin Toys')[3], '£4,900');
  for (const r of t.rows) assert(!/undefined|NaN|Infinity|null/.test((r.cells || []).join('')), r.c.n);
  // Ticking the report off shows here straight away
  vm.runInContext("SVKEPT['Fabrikam Inc'] = { m: svIso().slice(0, 7), did: { call: svIso(), 'elp|Adobe': svIso() }, own: {} }", page); const after = vm.runInContext('svTablePage()', page).rows.find((r) => r.c.n === 'Fabrikam Inc').cells; assert.strictEqual(text(after[1]), 'Held'); assert.strictEqual(text(after[2]), 'New this month 3 of 3 in date');
  all.splice(0, 4); const none = vm.runInContext('svTablePage()', page); assert(none.note.startsWith("ORBIT doesn't read licences yet")); assert.strictEqual(none.rows.length, 1);
}
{ // The table itself: the search only looks at names, an empty one says why, and another page starts with an empty search
  const page = base({ menuWord: () => 'A page' }); vm.runInContext(read('teams/every-team/team-tables.js'), page); page.rows = [{ c: { n: 'R&D <Labs>' }, cells: ['<span>1</span>'] }, { c: { n: 'Beta', hot: 1 }, off: 'No score yet' }];
  const draw = (k) => { page.k = k; return vm.runInContext("tablePage({ k: 'x', c: '#1', n: 'Team' }, k, () => ({ line: 'l', grid: '1fr 1fr', cols: ['One'], none: 'Nobody yet.', rows }))", page); };
  const h = draw('a'); assert(h.includes('R&amp;D &lt;Labs>') && !h.includes('<Labs>') && h.includes('HOT') && h.includes('No score yet')); page.S.ttq.q = 'bet'; const f = draw('a'); assert(f.includes('data-c="Beta"') && !f.includes('data-c="R&amp;D')); page.S.ttq.q = 'zz'; assert(draw('a').includes('No customer matches “zz”.'));
  assert(draw('b').includes('data-c="Beta"'), 'another page starts with nothing typed'); page.rows = []; assert(draw('b').includes('Nobody yet.') && !draw('b').includes('id="ttq"'));
}
{ // The menu, team by team, in the order and the words Rob chose on 26 Dec 2026, and the Monday meeting he asked for on 28 Dec. Every page in it has something that draws it, and every new file is on the page
  const words = vm.runInNewContext(`(${read('teams/every-team/team-menu.js').match(/const TEAM_MENU = (\{.*?\});/)[1]})`), shared = read('teams/every-team/team-menu.js').match(/const TEAM_PAGES = \{(.*)\};/)[1], menu = (f) => { const t = read(`teams/${f}/team.js`), own = vm.runInNewContext(`(${(t.match(/words: (\{[^}]*\})/) || [0, '{}'])[1]})`); return JSON.parse(t.match(/menu: (\[[^\]]*\])/)[1].replace(/'/g, '"')).map((k) => { assert(shared.includes(`${k}: (T)`) || new RegExp(`pages: \\{[^\\n]*\\b${k}: `).test(t), `${f}: nothing draws ${k}`); return own[k] || words[k]; }); };
  assert.deepStrictEqual(menu('sam-technical'), ['Technical health', 'Team actions', 'Engagement', 'Consultancy implementations', 'Monday meeting']); assert.deepStrictEqual(menu('sam-intelligence'), ['Service score', 'Team actions', 'Engagement', 'Overview']); assert.deepStrictEqual(menu('delivery'), ['Licence positions', 'Team actions', 'Engagement', 'Overview']);
  assert.deepStrictEqual(menu('aternity-dex'), ['Device experience', 'Team actions', 'Engagement', 'Overview']); assert.deepStrictEqual(menu('finops'), ['Cloud spend', 'Team actions', 'Engagement', 'Overview']);
  // Every team opens on a named first page, which is the first in its list
  for (const f of ['sam-technical', 'sam-intelligence', 'delivery', 'aternity-dex', 'finops', 'customer-journey']) { const t = read(`teams/${f}/team.js`); assert.strictEqual(t.match(/main: '(\w+)'/)[1], t.match(/menu: \['(\w+)'/)[1], f); }
  for (const f of ['teams/every-team/team-tables.js', 'teams/delivery/licence-positions.js']) assert(read('index.html').includes(`src="${f}"`));
}
console.log('Team table checks passed');
