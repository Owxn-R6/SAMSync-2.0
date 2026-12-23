// Checks SAM Intelligence's service score and workshop (web/northstar/teams/sam-intelligence), with its sample customers and a stand-in for the page. build.ps1 runs it: node tests/service-score.test.js
const assert = require('assert'), fs = require('fs'), path = require('path'), vm = require('vm');

const E = (s) => String(s).replace(/[&<>"]/g, (c) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;' }[c]));
const names = ['Fabrikam Inc', 'Contoso Ltd', 'Proseware', 'Woodgrove Bank', 'Tailspin Toys', 'Northwind Traders', 'Wide World Importers', 'Adventure Works'];
const all = names.map((n) => ({ n, th: { devices: 200, reporting: 180, reportingPct: 90 }, contacts: [['Lee Lead', 'IT Manager', true]] }));
const page = {
  E, S: {}, ME: { name: 'Marcus Lee', home: 'intel', areas: ['intel'], admin: false, view: false }, CSET: {}, CSET0: {}, RBANDS: ['r', 'a', 'g'], EASE: '', console,
  allCust: () => all, isManaged: (c) => !!(page.CSET[c.n] || {}).intel, healthLvl: (s) => (s >= 75 ? 'g' : s >= 50 ? 'a' : 'r'), plural: (n, w) => `${n} ${w}${n === 1 ? '' : 's'}`, ic: () => '',
  copy: (o) => JSON.parse(JSON.stringify(o)), find: (n) => all.find((c) => c.n === n), psHead: (a, b, c = '') => `<header>${a}<h2>${b}</h2>${c}</header>`, document: { addEventListener() {} },
};
vm.createContext(page);
for (const f of ['service-score.js', 'service-page.js', 'workshop.js']) vm.runInContext(fs.readFileSync(path.join(__dirname, '..', 'web', 'northstar', 'teams', 'sam-intelligence', f), 'utf8'), page, { filename: f });
const run = (code, more) => { Object.assign(page, more); return vm.runInContext(code, page); };
const read = (n, kept) => run('svRead(c0, k0)', { c0: page.find(n), k0: kept || run('svKept(n0)', { n0: n }) });
const today = run('svIso()'), before = '2020-01', plain = (o) => JSON.parse(JSON.stringify(o));

/* ---------- the points ---------- */
for (const n of names) {
  const r = read(n); assert(r.score >= 0 && r.score <= 100, `${n} is out of 100`);
  assert(r.items.every((x) => x.na || (x.got >= -1e-9 && x.got <= x.max + 1e-9)), `${n}: no item is worth more than its most, or less than nothing`);
  const did = Object.fromEntries(r.jobs.filter((j) => j.tick).map((j) => [j.k, today])), own = Object.fromEntries(r.finds.map((f) => [f.what, { left: today }])), full = read(n, { did, own });
  assert(Math.abs(full.got + full.open.reduce((t, j) => t + j.add, 0) - full.max) < 1e-6, `${n}: every point that's missing has a job that wins it back`);
  r.jobs.filter((j) => j.tick).forEach((j) => assert.strictEqual(read(n, { did: { [j.k]: today }, own: {} }).score, r.score + j.gain, `${n}: "${j.t}" is worth what it says`));
}
const fab = read('Fabrikam Inc');
assert.strictEqual(fab.score, 73, "Fabrikam's score");
assert.strictEqual(read('Tailspin Toys').items.filter((x) => x.na === 'not in their agreement').length, 2, "what isn't in their agreement isn't counted");
{ // What's found never lowers it. Nobody having it does
  const s = run('SERVICE')['Fabrikam Inc'], finds = s.finds;
  s.finds = finds.concat([['New shortfall', 'short', 900, 'Marcus Lee', 20]]); assert(read('Fabrikam Inc').score >= fab.score, 'finding something never lowers the score');
  s.finds = finds.map((f) => f.slice(0, 3)); assert(read('Fabrikam Inc').score < fab.score, 'leaving it with nobody does'); s.finds = finds;
}
{ // Too few devices reporting: the report waits, and the score stops one below green
  const c = page.find('Woodgrove Bank'), th = c.th; c.th = { devices: 200, reporting: 139, reportingPct: 69.9 }; const r = read(c.n);
  assert(r.hold && r.score === 74 && r.items.find((x) => x.k === 'report').na, 'the report is on hold and the score stops at 74');
  c.th = { ...th, reportingPct: 70 }; assert(!read(c.n).hold, '70% is enough'); c.th = null; assert(!read(c.n).hold, "a customer ORBIT hasn't measured still opens"); c.th = th;
}
{ // Asked the customer: left out for 30 days, then it counts again
  const wait = (d) => read('Contoso Ltd', { did: { 'buy.wait': run('svIso(svIn(-d0))', { d0: d }) }, own: {} }), none = read('Contoso Ltd').score;
  assert(wait(0).items[0].na && wait(29).items[0].na && wait(0).score > none, 'waiting on the customer is left out');
  assert(!wait(30).items[0].na && wait(30).score === none, "after 30 days it counts again, so asking once can't hide it");
}

/* ---------- what's kept, and who can change it ---------- */
{
  const kept = run('SVKEPT'), old = '2020-01-05'; kept['Fabrikam Inc'] = { m: before, did: { call: old, buy: old, 'buy.none': old, 'buy.wait': old, 'elp|Adobe': old, 'ren|X': old }, own: { X: { left: old } }, next: '', ws: { held: true } };
  const k = plain(run("svKept('Fabrikam Inc')")); assert.deepStrictEqual(Object.keys(k.did).sort(), ['buy.wait', 'elp|Adobe', 'ren|X'], "a new month starts with nothing ticked, except what isn't monthly");
  assert(k.own.X && k.ws === null && k.m === today.slice(0, 7), "owners stay, and last month's workshop goes"); delete kept['Fabrikam Inc'];
}
{ // Somebody unticks the managed service in settings: their score goes
  const set = page.CSET['Fabrikam Inc']; page.CSET['Fabrikam Inc'] = { intel: false };
  assert(!run('svAll()').some((r) => r.c.n === 'Fabrikam Inc') && !run("wsHas(find('Fabrikam Inc'))"), 'not managed, no score and no workshop'); page.CSET['Fabrikam Inc'] = set;
}
{ // Only SAM Intelligence and admins can change it. The service decides (SaveEntry), and the page doesn't offer
  const button = () => run("wsBtn(find('Fabrikam Inc'))"); assert(button().includes('Start the workshop')); page.ME.home = 'tech'; assert.strictEqual(button(), '');
  page.ME.admin = true; assert(button()); page.ME.view = true; assert.strictEqual(button(), ''); Object.assign(page.ME, { home: 'cjt', admin: false, view: false });
  assert(button(), 'CJT can change it too'); page.ME.home = 'intel';
}

/* ---------- every slide, for every customer who has a workshop ---------- */
// Before anything's decided, half decided, decided with a name that tries to be code, and all left. Then again with too few devices reporting
const nasty = '<img src=x onerror=alert(1)>', open = names.filter((n) => run('wsHas(find(n0))', { n0: n })); assert.strictEqual(open.length, 5, 'five of them have a workshop');
for (const low of [false, true]) for (const n of open) {
  const c = page.find(n), th = c.th; if (low) c.th = { devices: 200, reporting: 100, reportingPct: 50 };
  assert(run('SERVICE')[n].ends.every((e) => run('WS_DATA')[n].cost[e[0]] > 0), `${n}: every agreement that's ending has a cost`);
  for (const pick of [null, { yes: true, who: '', when: '' }, { yes: true, who: nasty, when: today }, { yes: false }]) {
    const w = { list: null, picks: {}, next: '', held: false, i: 0, step: 0 }, deck = run('wsDeck(c0, w0)', { c0: c, w0: w }); if (pick) w.list.forEach((x) => (w.picks[x.k] = { ...pick })); if (pick && pick.when) w.next = today;
    for (const s of deck) for (let i = 0; i < s.steps; i++) {
      const html = s.html(i), words = html.replace(/<[^>]*>/g, ' ');
      assert(!/undefined|NaN|\bnull\b|\[object|Invalid Date/.test(html), `${n}, ${s.k}: nothing is missing`); assert(!html.includes('<img'), `${n}, ${s.k}: a typed name is only ever words`);
      assert(!/\bscore\b|Falling behind|Nearly there|On track|\blate\b|overdue|was due|nobody has it/i.test(words), `${n}, ${s.k}: the customer never sees the score, or how Softcat is doing`);
    }
    assert(!low || (w.list.length === 1 && !deck.some((s) => s.k === 'risk') && deck.some((s) => s.k === 'trust')), `${n}: no licence numbers while too few devices are reporting`);
  }
  c.th = th;
}
{ // Who can be given a job: the customer's own contacts (SAMSync's, F0) and the analyst, never made-up people
  const c = page.find(open[0]), w = { list: null, picks: {}, next: '', held: false, i: 0, step: 0 }, d = run('wsDeck(c0, w0)', { c0: c, w0: w }).find((s) => s.k === 'decide');
  w.picks[w.list[0].k] = { yes: true, who: '', when: '' }; const html = d.html(0);
  assert(html.includes('data-v="Lee Lead"') && !html.includes('Priya Shah'), "the workshop offers the customer's contacts");
}
// Settled only with a name and a date, or a no
for (const [p, want] of [[undefined, false], [{ yes: true, who: 'A', when: '' }, false], [{ yes: true, who: '', when: today }, false], [{ yes: true, who: 'A', when: today }, true], [{ yes: false }, true]]) assert.strictEqual(run('wsSet(p0)', { p0: p }), want);
{ const by = plain(run('wsBy()')), meet = plain(run('wsMeet()')), day = (d) => new Date(d + 'T12:00:00').getDay(); assert(by.concat(meet).every((d) => d > today && day(d) >= 1 && day(d) <= 5), 'every date offered is a weekday to come'); assert.deepStrictEqual(meet.map(day), [2, 3, 4]); }
console.log('Service score and workshop checks passed');
