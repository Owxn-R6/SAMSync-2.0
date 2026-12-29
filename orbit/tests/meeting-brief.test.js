// The page to read before a meeting (meeting-brief.js): what's on it, what's carried forward from the last review, and that nothing typed gets through unsafely. build.ps1 runs it: node tests/meeting-brief.test.js
const assert = require('assert'), fs = require('fs'), path = require('path'), vm = require('vm');

const dir = path.join(__dirname, '..', 'web', 'northstar');
const clicks = [], page = { console, document: { addEventListener: (t, f) => t === 'click' && clicks.push(f), querySelector: () => null, querySelectorAll: () => [], getElementById: () => null },
  location: { hash: '', pathname: '/', search: '' }, history: { replaceState() {} }, fetch: () => new Promise(() => {}), setTimeout() {}, matchMedia: () => ({ matches: false }) };
page.window = page; page.window.addEventListener = () => {}; vm.createContext(page);
const load = (f) => vm.runInContext(fs.readFileSync(path.join(dir, f), 'utf8'), page, { filename: f });
load('shared/sample-data.js'); load('shared/helpers.js');
// Stand-ins for what other files work out: the brief only has to put it on the page
vm.runInContext(`var PROJ = [], SAMFEED = { access: { projects: true, cases: true } };
  const jnNow = () => Date.parse('2026-12-29T00:00:00Z'), jnD = (s) => (s ? Math.round((Date.parse(s.slice(0, 10)) - jnNow()) / 864e5) : null), jnYear = (d) => 'day' + d, jnLong = jnYear;
  const jnMeets = (c) => (c.ss.meets || []).map((m) => ({ ...m, d: jnD(m.day), held: m.status === 'Completed' })), jnSpoke = (c) => (c.ss.spoke || []).map((s) => ({ ...s, d: jnD(s.day) }));
  const whyWeek = () => 'Down 4 since last week.', BAND_WORD = { g: 'Healthy', a: 'Needs attention', r: 'Critical' };
  const casesOpen = (c) => (SAMFEED.access.cases ? c.ss.cases.length : null), ssOpenSn = (c) => c.ss.cases;
  const stage = () => '2 of 5 done', projDay = (d) => d, plural = (n, w) => n + ' ' + w + (n === 1 ? '' : 's');`, page);
load('pages/customer/review-pack.js'); load('pages/customer/meeting-brief.js');
const run = (code, more) => { Object.assign(page, more); return vm.runInContext(code, page); };

const kase = (number, priority, opened) => ({ number, priority, opened, title: `<img> ${number}`, state: 'Open' });
const c = { n: 'Contoso <Ltd>', th: { score: 62, fixes: [{ key: 'connector|M365' }], parts: [{ key: 'connectors', got: 0 }, { key: 'agents', got: 9 }] }, ss: {
  renews: '2027-03-01', meets: [{ kind: 'Call', day: '2027-01-20' }, { kind: 'QBR', day: '2027-01-05', time: '10:00' }, { kind: 'QBR', day: '2026-09-01', status: 'Completed' }],
  cases: [kase('CS3', '3 - Moderate', '2026-10-01'), kase('CS2', '1 - Critical', '2026-12-20'), kase('CS1', '1 - Critical', '2026-11-01'), ...[4, 5, 6].map((i) => kase('CS' + i, '4 - Low', '2026-12-01'))],
  spoke: [{ kind: 'QBR', day: '2026-09-01', outcome: 'Agreed <the> plan', next: '2026-10-01', nextWho: 'Sam', done: false }, { kind: 'Call', day: '2026-12-01', outcome: 'Sent it', next: '2026-12-02', done: true }] } };
run(`PROJ.push({ c: 'Contoso <Ltd>', scope: 'Upgrade', who: 'Alex', wait: 'a server' }, { c: 'Other', scope: 'Not theirs' });
  PACKS['Contoso <Ltd>'] = [{ id: '1', at: '2026-09-01T09:00:00Z', plan: [{ key: 'connector|M365', part: 'connectors', what: 'Fix M365' }, { key: 'agents|older', part: 'agents', what: 'Upgrade agents' }] }]`);
const html = () => run('briefHtml(c0, {})', { c0: c }), h = html();

assert(h.includes('<b>QBR</b>, day7 at 10:00'), 'the soonest meeting still to come, not one already held');
assert(h.includes('62 out of 100') && h.includes('Down 4 since last week.'));
assert(h.includes('6 open cases') && h.includes('The 5 to know about'));
assert(h.indexOf('CS1') < h.indexOf('CS2') && h.indexOf('CS2') < h.indexOf('CS3') && !h.includes('CS6'), 'highest priority first, then oldest, five of them');
assert(h.includes('Upgrade</b>: 2 of 5 done') && h.includes('waiting for a server') && !h.includes('Not theirs'));
assert(h.includes('day62</b>, in 62 days'), 'the renewal date');
assert(/Still to do<\/h3><ul><li>Fix M365<\/li><\/ul><h3>Done since<\/h3><ul><li>Upgrade agents/.test(h), 'what is still wrong is carried forward');
assert(h.includes('Follow-ups not finished') && h.includes('Agreed &lt;the&gt; plan') && !h.includes('Sent it'), 'an unfinished follow-up is carried forward, a finished one is not');
assert(!h.includes('<img>') && !h.includes('<Ltd>') && !/undefined|NaN|\[object/.test(h), 'safe, with nothing missing');
assert.deepStrictEqual(run("briefBtn(c0).match(/data-brief=\"[^\"]*\"/)[0]"), 'data-brief="Contoso &lt;Ltd&gt;"');

// Nothing to go on says so, and never counts a job as done without a reading
const bare = { n: 'Contoso <Ltd>', ss: { cases: [] } };
const b = run('briefHtml(c0, {})', { c0: bare });
assert(b.includes("Fix M365 (couldn't check)") && b.includes("Upgrade agents (couldn't check)") && !b.includes('Done since'));
assert(b.includes('No meeting booked') && b.includes('No health score yet') && b.includes('0 open cases') && b.includes('no renewal date'));
assert.strictEqual(run('briefBtn(c0)', { c0: bare }), '', 'no button without a meeting');
run('SAMFEED.access = {}; delete PACKS["Contoso <Ltd>"]');
const n = run('briefHtml(c0, {})', { c0: bare });
assert(n.includes("isn't sharing cases") && n.includes("can't see consultancy projects") && n.includes('No review pack saved yet'));
console.log('Meeting brief checks passed');
