// Checks the renewal risk signals (pages/customer/risk-signals.js, issue #682): each factor shows and doesn't, a known one is hidden until its facts change,
// and the dialog. All made up. build.ps1 runs it: node tests/risk-signals.test.js
// KEEP IN STEP with RiskSignalsTests.cs in Sync: the same facts give the same words
const assert = require('assert'), fs = require('fs'), path = require('path'), vm = require('vm');

const page = {
  URL, document: { addEventListener() {} }, ukDate: new Intl.DateTimeFormat('en-CA', { timeZone: 'Europe/London' }), ME: { samsync: 'https://sync.example' },
  E: (s) => String(s).replace(/[&<>"]/g, (c) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;' })[c]), plural: (n, w) => `${n} ${w}${n === 1 ? '' : 's'}`, jnMay: () => true,
  samsyncLink: (c) => `https://sync.example/accounts/${c.ss.id}`,
};
vm.createContext(page);
vm.runInContext(fs.readFileSync(path.join(__dirname, '..', 'web', 'northstar', 'pages', 'customer', 'risk-signals.js'), 'utf8'), page);
const run = (code, c) => { page.c0 = c; return vm.runInContext(code, page); };
const day = (ago) => new Date(Date.parse(page.ukDate.format(new Date())) - ago * 864e5).toISOString().slice(0, 10);
const keys = (c) => Array.from(run('riskFactors(c0)', c), (f) => f.key);

const quiet = () => ({ n: 'Fabrikam <Ltd>', th: { score: 62, trend: -8, licenceDrift: [{ publisher: 'Adobe', shortfall: 3, was: 1 }, { publisher: 'Microsoft', shortfall: 12, was: 7 }], surveys: { npsAnswers: 2, nps: -50, csatAnswers: 1, csat: 2, last: '2026-03-01' } },
  ss: { id: 'a1', renews: '2027-01-01', drivers: { month: '2026-03', now: 4, avg: 4 / 3, spike: true }, risk: { last: day(70), champion: day(95), quietDays: 60, championDays: 90, scoreDrop: 5, known: [] } } });
const calm = () => ({ n: 'Calm', th: { score: 90, trend: -4, licenceDrift: [], surveys: { npsAnswers: 1, nps: 0, csatAnswers: 1, csat: 3, last: '2026-03-01' } },
  ss: { id: 'a2', renews: '2027-01-01', drivers: { month: '2026-03', now: 2, avg: 2, spike: false }, risk: { last: day(59), champion: day(89), quietDays: 60, championDays: 90, scoreDrop: 5, known: [] } } });

assert.deepStrictEqual(Array.from(run('riskFactors(c0)', quiet()), (f) => f.label), ['Cases up 200% on the 90-day average', 'No activity for 70 days', 'Champion quiet for 95 days',
  'Licence shortfall growing: Microsoft +5, Adobe +2', 'Low survey score: NPS -50, CSAT 2.0 of 5', 'ORBIT score down 8 since last week'], 'every factor, in words');
assert.deepStrictEqual(Array.from(run('riskFactors(c0)', quiet()), (f) => f.facts).slice(0, 1).concat(Array.from(run('riskFactors(c0)', quiet()), (f) => f.facts).slice(3)), ['2026-03:4', 'Adobe:3,Microsoft:12', '2026-03-01|-50|2.0', '62'], 'the facts Sync states too');
assert.deepStrictEqual(keys(calm()), [], 'and none when nothing is wrong');

const never = calm(); never.ss.risk.last = ''; never.ss.risk.champion = ''; assert.deepStrictEqual(keys(never), ['noActivity'], 'nothing ever logged counts, an unknown champion date does not');
never.ss.risk.last = null; assert.deepStrictEqual(keys(never), [], "activities ORBIT can't read aren't a lack of them");
assert.deepStrictEqual(keys({ n: 'Old', ss: { id: 'a3' } }), [], 'before there is anything to read, nothing is said');

const known = quiet(); known.ss.risk.known = [['noActivity', day(70)], ['scoreFalling', '70']];
assert(!keys(known).includes('noActivity') && keys(known).includes('scoreFalling'), 'a known factor is hidden only while its facts are the same');

assert(run('riskBtn(c0)', quiet()).includes('6 risk signals'));
const none = quiet(); delete none.ss.renews; assert.strictEqual(run('riskBtn(c0)', none), '', 'no renewal, no button');
const body = run('riskBody(c0)', quiet());
assert(body.includes('https://sync.example/accounts/a1?tab=cases') && body.includes('data-risk-mark="noActivity"') && body.includes('Fabrikam &lt;Ltd&gt;') && !body.includes('<Ltd>'), 'records linked, markable, written safely');
assert(run("riskBody(c0, 'noActivity')", quiet()).includes('name="reason" maxlength="500" required'), 'marking asks why');
page.jnMay = () => false; assert(!run('riskBody(c0)', quiet()).includes('Mark as known'), 'somebody who can only look cannot mark');
console.log('Risk signals: all checks passed');
