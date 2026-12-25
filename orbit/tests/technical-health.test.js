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

console.log('Technical health on the page: all good');
