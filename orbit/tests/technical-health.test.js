// Checks what a customer's own target does to their problems on the page (rescore in web/northstar/teams/sam-technical/technical-health.js). Run it with: node tests/technical-health.test.js
// The scores themselves are checked against the page's answers by OneScore() in tests/Orbit.Tests/StoreTests.cs
const assert = require('assert'), fs = require('fs'), path = require('path'), vm = require('vm');

const page = { console, document: { addEventListener() {} } };
vm.createContext(page);
vm.runInContext(fs.readFileSync(path.join(__dirname, '..', 'web', 'northstar', 'teams', 'sam-technical', 'technical-health.js'), 'utf8'), page, { filename: 'technical-health.js' });
const rescore = (x, target, days = 7) => { Object.assign(page, { x0: x, r0: { target, days } }); return vm.runInContext('rescore(x0, r0)', page); };
const found = '2026-12-01T07:00:00.0000000Z', sync = '2026-12-05T07:00:00.0000000Z', fix = (x, key) => x.fixes.find((f) => f.key === key);
const reading = (since) => ({ devices: 400, reporting: 240, days: 7, target: 70, seen: { 7: 240, 14: 300, 30: 392 }, parts: [{ key: 'coverage', max: 40, got: 20 }, { key: 'connectors', max: 15, got: 5 }],
  fixes: [{ key: 'coverage|inventory', points: 10, text: 'old', ...since }, { key: 'connector|CRM', points: 9, text: 'c', since: sync }] });

const x = reading({ since: found });
assert.strictEqual(fix(rescore(x, 85), 'coverage|inventory').since, found, 'their own target keeps when ORBIT found it');
assert(fix(x, 'coverage|inventory').text.includes('85% target') && fix(x, 'connector|CRM').since === sync, 'the rest of the problem is made again, and the others are left alone');
assert(!('since' in fix(rescore(x, 50), 'coverage|unscanned')), 'a problem the reading never had gets no date made up for it');
assert.strictEqual(fix(rescore(x, 70), 'coverage|inventory').since, found, 'moving the slider past it and back still knows');
assert(!('since' in fix(rescore(reading({}), 85), 'coverage|inventory')), "and one ORBIT hasn't dated stays that way");

// Issue #548: licence drift shows next to the score in words, escaped, and only where there is some
page.E = (s) => String(s).replace(/[&<>"]/g, (c) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;' }[c]));
page.x1 = { licenceDrift: [{ publisher: '<b>Contoso</b>', shortfall: 30, was: 5, since: '2026-11-17' }] };
const pill = vm.runInContext('thDrift(x1)', page);
assert(pill.includes('Licence drift: &lt;b&gt;Contoso&lt;/b&gt; +25') && pill.includes('30 licences short, up 25 since 17 Nov') && !pill.includes('<b>'), 'the drift pill says what changed, escaped');
assert.strictEqual(vm.runInContext('thDrift({})', page), '', 'no drift, no pill');

// Issue #553: customer feedback shows next to the score, coloured and in words, and only where there is some
page.x2 = { surveys: { npsAnswers: 3, nps: -20, csatAnswers: 2, csat: 4.5, last: '2026-12-01' } };
const felt = vm.runInContext('thSurvey(x2)', page);
assert(felt.includes('pill r') && felt.includes('>NPS -20<') && felt.includes('NPS -20 from 3 answers, CSAT 4.5 of 5 from 2 answers in the last 12 months') && felt.includes('Not part of the score'), 'the feedback pill says the NPS and CSAT');
page.x3 = { surveys: { npsAnswers: 0, nps: null, csatAnswers: 1, csat: 5, last: '2026-12-01' } };
assert(vm.runInContext('thSurvey(x3)', page).includes('>CSAT 5.0<'), 'CSAT alone when there is no NPS');
assert.strictEqual(vm.runInContext('thSurvey({})', page), '', 'no feedback, no pill');

// Issue #172: the Snow Atlas line says what the reading measured in TechHealth's own words, marked only by the problems TechHealth raised, escaped, and never moves the score
page.x4 = { score: 61, band: 'amber', old90: 12,
  parts: [{ key: 'coverage', max: 40, got: 20, note: '60% of 400 active devices reporting (target 70%)' }, { key: 'arriving', max: 10, got: 10, note: 'Newest scan arrived 3 hours ago' },
    { key: 'extenders', max: 20, got: null, note: 'No Extenders: not counted' }, { key: 'connectors', max: 15, got: 7.5, note: '1 of 2 not working fully' }, { key: 'agents', max: 15, got: 15, note: '100% on a current agent (<i>10.1</i>)' }],
  fixes: [{ key: 'coverage|inventory', level: 'red' }, { key: 'connector|<CRM>', level: 'amber' }, { key: 'agents|older', level: 'info' }, { key: 'housekeeping|old90', level: 'info' }] };
const atlas = vm.runInContext('thAtlasPill(x4)', page), says = vm.runInContext('thAtlasSays(thAtlas(x4))', page);
assert.strictEqual(says, '60% of 400 active devices reporting (target 70%): attention; Newest scan arrived 3 hours ago: OK; No Extenders: not counted: not measured; '
  + '1 of 2 not working fully: attention; 100% on a current agent (<i>10.1</i>): noted; 12 devices not seen for 90+ days: noted', 'each item in words, marked from the problems TechHealth raised');
assert(atlas.includes('pill a') && atlas.includes('>Snow Atlas: 2 to look at<') && atlas.includes('&lt;i&gt;10.1&lt;/i&gt;') && !atlas.includes('<i>') && atlas.includes('Not part of the score'), 'the pill counts what needs attention, escaped');
assert(vm.runInContext("thAtlasPill({ parts: [{ key: 'arriving', max: 10, got: 10, note: 'Newest scan arrived 3 hours ago' }], fixes: [] })", page).includes('>Snow Atlas: OK<'), 'all fine says OK');
assert.strictEqual(vm.runInContext('thAtlasPill({})', page), '', 'no reading, no pill');
assert(page.x4.score === 61 && page.x4.band === 'amber' && page.x4.fixes.length === 4, 'showing it leaves the score alone');

// How scores work (27 Dec 2026) says what TechHealth.cs really does, and it's said there only, not on every customer's page
const web = path.join(__dirname, '..', 'web', 'northstar'), read = (f) => fs.readFileSync(path.join(web, f), 'utf8'), engine = fs.readFileSync(path.join(__dirname, '..', 'src', 'Orbit.Core', 'TechHealth.cs'), 'utf8');
page.hpIc = (k) => `<svg ${k}>`; vm.runInContext(read('pages/how-scores-work.js'), page); const parts = vm.runInContext('SW_PARTS.map((p) => [p[0], p[2]])', page), max = (n) => +engine.match(new RegExp(`\\b${n}Max = (\\d+)`))[1];
assert.deepStrictEqual(JSON.parse(JSON.stringify(parts)), [['dev', max('Coverage')], ['con', max('Connectors')], ['ext', max('Extenders')], ['ag', max('Agents')], ['new', max('Arriving')]], 'the points on the page are the ones the score uses');
assert.strictEqual(parts.map((p) => p[1]).join(), '40,25,20,10,5', 'Rob, 27 Dec 2026: connectors matter more than Extenders'); assert.strictEqual(parts.reduce((s, p) => s + p[1], 0), 100); const [, green, amber] = engine.match(/Green = (\d+), Amber = (\d+)/), made = vm.runInContext('scoring()', page);
assert(made.includes(`>${green} and over<`) && made.includes(`>${amber} to ${green - 1}<`) && made.includes(`>Under ${amber}<`) && made.includes(`go past ${green - 1} until`), 'and so are the colours');
assert(engine.includes('last > 168 ? 0') && engine.includes('last <= 48 ? 1 : 0.5') && engine.includes('age <= 24 ? ArrivingMax : age <= 72 ? ArrivingMax / 2 : 0') && engine.includes('gap <= 1 ? 1 : gap == 2 ? 0.5 : 0') && engine.includes('wide.Take(2)'), 'if one of these changes, change the words in how-scores-work.js too');
assert(!/undefined|NaN/.test(made) && !/made up|thMade/.test(read('pages/customer/customer-page.js').replace(/^\s*(?:\/\/|\/?\*).*$|^   .*How the score.*$/gm, '')), "it isn't on a customer's page as well");
for (const v of ["nav('scoring'", 'platform, scoring, team']) assert(read('shared/menu.js').includes(v)); assert(read('shared/menu.js').indexOf("nav('platform'") < read('shared/menu.js').indexOf("nav('scoring'"), 'under How ORBIT works');
// What isn't in the score still says so on their page, in words
assert.strictEqual(vm.runInContext('thAside(x1)', page)[0], '<b>Contoso</b>: 30 licences short, up 25 since 17 Nov'); assert(vm.runInContext('thAside(x2)', page)[0].startsWith('NPS -20 from 3 answers')); assert.strictEqual(vm.runInContext('thAside({})', page).length, 0);
assert(read('teams/sam-technical/health-parts.js').includes('thAside(x).map((s) => `<span>${E(s)}</span>`)'), 'and it is written safely');

// Every number that opens (data-num) is inside a box open-numbers.js can fill. The average on Technical health wasn't, so pressing it did nothing (28 Dec 2026)
{
  const files = (d) => fs.readdirSync(path.join(web, d), { withFileTypes: true }).flatMap((f) => (f.isDirectory() ? files(d + '/' + f.name) : f.name.endsWith('.js') ? [d + '/' + f.name] : [])), boxes = read('teams/every-team/open-numbers.js').match(/box = el\.closest\('([^']+)'\)/)[1].split(', ').map((b) => b.slice(1));
  const has = files('teams').concat(files('pages')).filter((f) => !f.endsWith('open-numbers.js') && read(f).includes('data-num="')); assert(has.length >= 3 && has.some((f) => f.endsWith('book-health.js')), 'the pages with numbers that open');
  for (const f of has) assert(boxes.some((b) => new RegExp(`class="[^"]*\\b${b}\\b[^"]*"`).test(read(f))), `${f}: its number is in a box that opens (${boxes.join(', ')})`);
  assert(read('styles/27-open-numbers.css').includes(boxes.map((b) => '.' + b).join(', ') + ' { position: relative; }'), 'and the panel fills that box, not the whole page');
}

console.log('Technical health on the page: all good');
