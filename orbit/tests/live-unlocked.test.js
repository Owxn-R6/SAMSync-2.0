// Checks the "live data is unlocked" notice (issue #784): shown on live only, the lock link for admins only, and saves say which data the page shows
// build.ps1 runs it: node tests/live-unlocked.test.js
const assert = require('assert'), fs = require('fs'), path = require('path'), vm = require('vm');

const js = fs.readFileSync(path.join(__dirname, '..', 'web', 'northstar', 'shared', 'saving.js'), 'utf8');
const from = js.indexOf('function showUnlocked'), source = js.slice(from, js.indexOf('// Issue #140', from));
let notice = null;
const page = {
  E: (s) => String(s), document: {
    getElementById: () => notice,
    createElement: () => ({ dataset: {}, setAttribute() {}, remove() { notice = null; } }),
    body: { append: (n) => { notice = n; } },
  },
};
vm.createContext(page);
vm.runInContext(source, page);
const show = (mode) => vm.runInContext(`showUnlocked(${JSON.stringify(mode)})`, page);

show('live');
assert.strictEqual(notice.innerHTML, 'Live data is unlocked', 'no link for someone who is not an admin');
page.ME = { console: 'https://admin.example.test' };
show('live');
assert(notice.innerHTML.includes('href="https://admin.example.test/settings#data-mode"'), 'admins get the way to lock it');
assert(!notice.innerHTML.includes('<button'), 'ORBIT cannot lock it itself');
show('demo');
assert.strictEqual(notice, null, 'gone on demo');
assert(js.includes("'X-Orbit-Data-Mode': DATA_MODE || ''"), 'each request says which data the page shows');
console.log('Live unlocked checks passed');
