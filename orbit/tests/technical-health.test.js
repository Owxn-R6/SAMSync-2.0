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

console.log('Technical health on the page: all good');
