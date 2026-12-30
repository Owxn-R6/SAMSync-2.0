// Checks what a customer agreed to is compared fairly with what's there (sow.js). build.ps1 runs it: node tests/sow.test.js
const assert = require('assert'), fs = require('fs'), path = require('path'), vm = require('vm');

const dir = path.join(__dirname, '..', 'web', 'northstar'), eq = (a, b, m) => assert.deepStrictEqual(JSON.parse(JSON.stringify(a)), b, m);
const page = { console, document: { addEventListener() {}, getElementById: () => null, querySelector: () => null, querySelectorAll: () => [] }, S: {}, ME: { samsync: 'https://sync.example/' }, navigator: {}, setTimeout() {},
  E: (t) => String(t).replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/"/g, '&quot;'), plural: (n, w) => `${n} ${w}${n === 1 ? '' : 's'}`, ssOpen: () => '', ssProjOpen: (id) => `<a>${id}</a>`,
  thPart: (x, k) => (x.parts || {})[k] || { got: 1, note: '' } };
vm.createContext(page);
// Only what it needs from the four parts, with the real rules for what's working
vm.runInContext(fs.readFileSync(path.join(dir, 'pages/customer/risk-signals.js'), 'utf8'), page); vm.runInContext(fs.readFileSync(path.join(dir, 'teams/sam-technical/health-parts.js'), 'utf8'), page); vm.runInContext(fs.readFileSync(path.join(dir, 'teams/sam-technical/sow.js'), 'utf8'), page);
const run = (code, c) => { page.c0 = c; return vm.runInContext(code, page); };

const L = (kind, type, item, more) => ({ kind, type, item: item || '', n: null, why: '', on: '2026-01-12', by: 'Pat Lead', ...more }), sow = (id, ref, ...lines) => ({ id, name: 'Install', ref, lines }), signed = (on = '2026-01-12') => L('Signed', '', '', { on });
const con = (name) => ({ name, kind: 'SaaS / cloud' });
const cust = (list, th) => ({ n: 'Alpha', contacts: [], ss: { sow: list }, th: { devices: 1164, extenders: [{ name: 'EXT-1', state: 'green' }], connectors: [con('Microsoft 365 (Prod)'), con('Azure'), con('Jira'), con('AWS (Test)'), con('AWS')], fixes: [{ key: 'connector|Azure', level: 'red' }], ...th } });
const one = sow('p1', 'SOW-1', signed(), L('Agreed', 'Devices', '', { n: 1200 }), L('Agreed', 'Extenders', '', { n: 1 }), L('Agreed', 'Connector', 'Microsoft 365'), L('Agreed', 'Connector', 'azure'), L('Agreed', 'Connector', 'AWS'), L('Agreed', 'Connector', 'Sales<b>force'), L('Agreed', 'Other', 'Training'),
  L('Left out', 'Connector', 'sales<B>FORCE', { on: '2026-03-11', why: 'Still waiting for their details' }), L('Left out', 'Devices', '', { on: '2026-03-11', why: 'Still waiting for their details' }), L('Added', 'Devices', '', { n: 50, on: '2026-04-01' }), L('Not included', 'Other', 'Jira'), L('Signed off', '', '', { on: '2026-03-20' }));
const rows = (c) => run('soRows(c0)', c).map((r) => [r.t, r.want, r.have, r.w]);

{
  const c = cust([one]);
  eq(rows(c), [['Devices', '1,250', '1,164', '86 short'], ['Extender', '1', '1', 'Done'], ['Microsoft 365', 'Yes', 'Yes', 'Done'], ['azure', 'Yes', 'Yes', 'Set up, not working'], ['AWS', 'Yes', 'Yes', 'Done'], ['Sales<b>force', 'Yes', 'No', 'Not set up'], ['Training', 'Yes', '', 'Signed off'], ['Jira', 'No', 'Yes', 'Extra']],
    'everything agreed, with what was agreed later added on, against what is there. A second AWS is still AWS, so it is not called an extra');
  eq(run('soRows(c0)', c).filter((r) => r.y).map((r) => [r.t, r.y]), [['Devices', 'Still waiting for their details'], ['Sales<b>force', 'Still waiting for their details'], ['Jira', "The SOW says this isn't included"]], 'the reason written down at the time, and an extra the SOW ruled out says so');
  eq(run('((t) => [t.k, t.v, t.s])(soTile(c0))', c), ['a', '4 of 6', '2 not done'], 'training is never counted, because ORBIT can not check it. Something set up and broken was still set up');
  const stop = run('soStop(c0)', c); assert(stop.length === 1 && stop[0][1] === '1 connector agreed, not set up' && stop[0][2] === 'Sales&lt;b>force: Still waiting for their details', 'and it says what is stopping them, written safely');
  const html = run('soBox(c0)', c); assert(!html.includes('Sales<b>') && html.includes('SOW-1') && html.includes('<a>p1</a>') && !html.includes('data-soat'), 'names are written safely, it opens that project in Sync, and one SOW needs no picker');
  eq(run('soPast(c0)', c).map((l) => [l[0], l[1], l[3]]), [['2026-01-12', 'SOW signed', 'Pat Lead'], ['2026-03-11', 'Left out: sales<B>FORCE and some of the devices', 'Pat Lead'], ['2026-03-20', 'Work signed off', 'Pat Lead'], ['2026-04-01', 'Added: 50 devices', 'Pat Lead']], 'the history, oldest first, with the same day and reason as one line');
  const txt = run('soTxt(c0)', c); assert(txt.includes('- Devices: 1,250 agreed, 1,164 there now. 86 short. Still waiting for their details.') && txt.includes('Agreed by Pat Lead') && !/score|undefined|null/i.test(txt), 'the copy has no score in it');
}
// What wasn't read is never called missing
{
  const blind = cust([one], { connectors: [], extenders: [], parts: { connectors: { got: null, note: 'Not allowed to read connectors' }, extenders: { got: null, note: 'Not allowed to read Extenders' } } });
  eq(run('soRows(c0)', blind).filter((r) => r.miss).map((r) => r.t), ['Devices'], 'nothing ORBIT could not read is called missing'); eq(run('soTile(c0).v', blind), '0 of 1');
  const none = cust([one], { connectors: [], parts: { connectors: { got: null, note: 'None set up, so not counted' } } }); eq(run('soRows(c0)', none).filter((r) => r.miss && r.con).length, 4, 'but really having none is');
  const noHealth = cust([one]); delete noHealth.th; eq(run('((t) => [t.k, t.v])(soTile(c0))', noHealth), ['no', 'Signed'], 'and with no reading at all it only says it was signed');
}
// No SOW, no right to read them, and more than one
{
  eq([run('soList(c0)', { n: 'A', ss: {} }), run('soList(c0)', { n: 'A' })], [null, null], 'until ORBIT can read them there is nothing to show, not an empty one'); const bare = cust([]);
  eq(run('((t) => [t.v, t.s])(soTile(c0))', bare), ['None', 'No SOW in Sync']); assert(run('soBox(c0)', bare).includes('No SOW in Sync for Alpha')); eq(run('soStop(c0)', bare), []);
  const two = cust([one, sow('p2', 'SOW-2', signed('2026-06-01'), L('Agreed', 'Connector', 'Jira', { on: '2026-06-01' })), sow('p3', 'Not signed', L('Agreed', 'Connector', 'Ghost'))]);
  eq(run('soList(c0)', two).map((s) => s.ref), ['SOW-2', 'SOW-1'], 'newest first, and only signed ones'); eq(rows(two), [['Jira', 'Yes', 'Yes', 'Done']], 'what is in their other SOW is not an extra in this one'); assert(run('soBox(c0)', two).includes('data-soat="p1"'));
  assert(/^1 connector agreed/.test(run('soStop(c0)', two)[0][1]), 'and what an older SOW is still waiting for is still stopping them');
}
// Written down but not signed yet, and the platform and single sign-on, which can't be checked
{
  const unsigned = cust([sow('p4', 'SOW-4', L('Agreed', 'Connector', 'Jira'))]);
  eq([run('soList(c0)', unsigned), run('((t) => [t.v, t.s])(soTile(c0))', unsigned)], [[], ['Not signed', "The SOW in Sync isn't signed"]]); assert(run('soBox(c0)', unsigned).includes("The SOW for Alpha isn't signed"));
  const c = cust([sow('p5', 'SOW-5', signed(), L('Agreed', 'Platform', 'Snow Atlas'), L('Agreed', 'SSO', 'Okta'))]);
  eq(rows(c).slice(0, 2), [['Snow Atlas', 'Yes', '', 'In the SOW'], ['Single sign-on (Okta)', 'Yes', '', 'In the SOW']]); eq(run('soPast(c0)', c)[0][2], 'Snow Atlas and Single sign-on (Okta)');
}
console.log('SOW checks passed');
