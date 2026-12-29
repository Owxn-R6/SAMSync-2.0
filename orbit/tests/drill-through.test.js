// Issue #677: a number on a team page and the list it opens have to agree. build.ps1 runs it: node tests/drill-through.test.js
const assert = require('assert'), fs = require('fs'), path = require('path'), vm = require('vm'), web = path.join(__dirname, '..', 'web', 'northstar'), read = (f) => fs.readFileSync(path.join(web, f), 'utf8');
const base = (more) => vm.createContext({ console, document: { addEventListener() {}, getElementById: () => null }, S: {}, E: (s) => String(s), ic: () => '', plural: (n, w) => `${n} ${w}${n === 1 ? '' : 's'}`, ...more });
const load = (page, ...files) => files.forEach((f) => vm.runInContext(read(f), page, { filename: f }));
const num = (html, re) => +html.match(re)[1], listed = (html) => [...html.matchAll(/\[(\w+)\]/g)].map((m) => m[1]).sort().join();

{ // SAM Technical: who moved up or down a band since Monday
  const x = (name, score, was) => ({ name, score, band: 'green', past: { week: was } }), customers = [x('Up', 80, 60), x('Down', 40, 90), x('Same', 90, 90), x('Also', 60, 20)];
  const page = base({ TH: { customers }, find: (n) => ({ n, plats: [], th: customers.find((c) => c.name === n) }), healthLvl: (v) => (v >= 75 ? 'g' : v >= 50 ? 'a' : 'r'), thBand: (c) => (c.score >= 75 ? 'g' : c.score >= 50 ? 'a' : 'r'), HP_PARTS: [], hpCard: (c) => `[${c.n}]`, few: (l) => l, allCust: () => [], VENDORS: [['Flexera', 0, 0, []]] });
  load(page, 'teams/sam-technical/book-health.js', 'teams/sam-technical/team-page.js');
  const card = vm.runInContext('bookHealth()', page);
  for (const [k, who] of [['up', 'Also,Up'], ['down', 'Down']]) {
    page.S.tf = k; const list = listed(vm.runInContext('techList()', page)); assert.strictEqual(list, who);
    assert.strictEqual(num(card, new RegExp(`data-tf="${k}"[^>]*>. <b>(\\d+)</b>`)), list.split(',').length);
  }
}
{ // Engagement: the same, on the list under the card
  const scores = { Alpha: 80, Bravo: 40, Charlie: 77, Delta: 55, Echo: 74 };
  const page = base({ CUST: Object.keys(scores).map((n) => ({ n, plats: ['P'], ren: 400 })), engOf: (c) => ({ score: scores[c.n], band: scores[c.n] >= 75 ? 'g' : scores[c.n] >= 50 ? 'a' : 'r', parts: [], todo: [], inv: 1 }),
    healthLvl: (v) => (v >= 75 ? 'g' : v >= 50 ? 'a' : 'r'), BANDRANK: { r: 0, a: 1, g: 2 }, RBANDS: ['r', 'a', 'g'], ENG_WORDS: ['Low', 'Attention', 'Engaged'], deltaChip: () => '', smp: () => '' });
  load(page, 'teams/every-team/customer-health.js', 'teams/every-team/eng-view.js');
  const html = vm.runInContext("engView({ k: 'x' }, 'P')", page), moved = ['up', 'down'].filter((k) => html.includes(`data-lf="${k}"`));
  assert(moved.length, 'somebody moved in the sample history');
  for (const k of moved) { page.S.lf = k; assert.strictEqual(vm.runInContext('rankRows()', page).split('class="trow"').length - 1, num(html, new RegExp(`data-lf="${k}"[^>]*>. <b>(\\d+)</b>`))); }
}
{ // Customer Journey: a stage's ring, who needs you, and who's gone quiet
  const all = [{ n: 'A', plats: [], by: 1, quiet: true, spoke: null }, { n: 'B', plats: [], by: 30, quiet: true, spoke: { d: -200, kind: 'Call' } }, { n: 'C', plats: [], by: 2, quiet: false, spoke: null }];
  const page = base({ allCust: () => all, jnPerson: () => '', jnMain: () => null, jnJob: (c) => ({ by: c.by, lv: 'a' }), jnNext: () => null, hotOf: () => null, jnStage: () => 's', JN_STAGES: [['s', 'Stage']], jnWith: () => ({ k: 'none' }), jnWhen: () => '', jnMeets: () => [], jnManaged: () => false, inSetup: () => false,
    jnQuiet: (c) => c.quiet, jnLast: (c) => c.spoke, engOf: () => null, jnShops: () => [], jnBack: () => 'x', jnMay: () => false, askList: () => '', VENDORS: [], JN_READY: {}, teamOf: () => ({ c: '#1' }), arc: () => '', healthLvl: () => 'g', TEAM_MENU: {}, initials: (n) => n, avCol: () => '#1', FLAME: '' });
  load(page, 'pages/customer/risk-signals.js', 'teams/customer-journey/journey-pages.js');
  const run = (s) => vm.runInContext(s, page), rows = (h) => (h.match(/class="jn-r" data-c=/g) || []).length;
  const stages = run('jnJourney()')[1];
  assert.strictEqual(num(stages, /aria-label="(\d+) at Stage — show them"/), 3); assert.strictEqual(num(stages, /aria-label="(\d+) need you at Stage/), 2);
  run("jnV().all = 's'"); assert.strictEqual(rows(run('jnJourney()')[1]), 3); run("jnV().eq = 'needs'"); assert.strictEqual(rows(run('jnJourney()')[1]), 2);
  run("jnV().all = ''; jnV().eq = ''"); const eng = run('jnEngage()')[1];
  for (const k of ['quiet', 'never']) { run(`jnV().eq = '${k}'`); assert.strictEqual(rows(run('jnEngage()')[1]), num(eng, new RegExp(`data-jneq="${k}"[^>]*aria-label="(\\d+) `)), k); }
}
console.log('Drill-through checks passed');
