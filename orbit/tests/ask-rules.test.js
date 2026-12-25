// Checks what the Ask box understands (web/northstar/pages/ask-rules.js), with made-up customers standing in for the page. build.ps1 runs it: node tests/ask-rules.test.js
const assert = require('assert'), fs = require('fs'), path = require('path'), vm = require('vm');

const cust = (n, am, contact) => ({ n, am, contacts: [[contact]], plats: [] });
const all = [cust('Acme Ltd', 'Jane Doe', 'Sam Field'), cust('Birch Ltd', 'Ravi Shah', 'Lee Stone')];
const page = {
  E: (s) => String(s).replace(/[&<>"]/g, (c) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;' }[c])),
  allCust: () => all, amList: () => all.map((c) => c.am), alignedTo: () => '', myRoles: (c) => (c.n === 'Acme Ltd' ? ['am'] : []),
  TEAMS: [], VENDORS: [], CUST: [], ME: { areas: [] }, NOAM: '', SAMFEED: null, DAY: 864e5,
  scored: () => false, hotOf: () => null, jnPerson: () => '', jnOn: () => false, renewsIn: () => null, worstFirst: () => 0, plural: (n, w) => `${n} ${w}${n === 1 ? '' : 's'}`,
};
vm.createContext(page);
vm.runInContext(fs.readFileSync(path.join(__dirname, '../web/northstar/pages/ask-rules.js'), 'utf8'), page);
const ask = (q) => { page.q = q; return vm.runInContext('askAnswer(q)', page); };
const names = (q) => ask(q).l.map((c) => c.n).join();

for (const [q, want] of [
  ['customers for Jane Doe', 'Acme Ltd'], ['customers without Jane Doe', 'Birch Ltd'], ['not Jane', 'Birch Ltd'],
  ['Sam Field', 'Acme Ltd'], ['customers except Sam Field', 'Birch Ltd'],
  ['my customers', 'Acme Ltd'], ['not mine', 'Birch Ltd'],
]) assert.strictEqual(names(q), want, q);

// Names are put into the page as words, also in the sentence for nobody
all.forEach((c) => (c.am = 'A <b> C'));
assert(!ask('without A <b> C').a.includes('<b>'), 'the sentence for nobody is escaped');
console.log('Ask box checks passed');
