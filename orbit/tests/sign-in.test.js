// Checks the sign-in page (web/northstar/pages/sign-in.js): every way of signing in has its boxes, and it asks for the same password the service does. build.ps1 runs it: node tests/sign-in.test.js
const assert = require('assert'), fs = require('fs'), path = require('path'), vm = require('vm');
const read = (...p) => fs.readFileSync(path.join(__dirname, '..', ...p), 'utf8');

const kept = {}, page = {
  console, OUTSIDE: '', IN_APP: false, S: { in: false }, localStorage: { getItem: (k) => kept[k] ?? null, setItem: (k, v) => { kept[k] = v; } },
  document: { addEventListener() {}, getElementById: () => null, querySelector: () => null, querySelectorAll: () => [] }, wm: () => '<span class="wm"></span>',
  E: (s) => String(s).replace(/[&<>"']/g, (c) => `&#${c.charCodeAt(0)};`),
};
vm.createContext(page); vm.runInContext(read('web', 'northstar', 'pages', 'sign-in.js'), page, { filename: 'sign-in.js' });
const run = (x) => vm.runInContext(x, page), show = (gate, more = {}) => { page.S = { in: false, gate, ...more }; return run('signin()'); }, boxes = (html) => [...html.matchAll(/<input id="(\w+)"/g)].map((m) => m[1]).join();

// Every gate has the boxes gateGo reads, one button, somewhere to say what's wrong, and ORBIT's name for the launch to pick up
for (const [gate, want] of Object.entries({ in: 'u,p', samsync: 'u,p', setup: 'nm,u,p,p2', change: 'p,p2', samchange: 'p,p2', microsoft: '' })) {
  const html = show(gate); assert.strictEqual(boxes(html), want, gate);
  assert(html.includes('<form id="signin"') && html.includes('id="gerr" class="gerr" role="alert"') && html.includes('class="hero-logo"') && html.match(/type="submit"/g).length === 1, gate);
  assert.strictEqual((html.match(/type="password"/g) || []).length, want.split(',').filter((x) => x[0] === 'p').length, `${gate}: a password starts as dots`);
  for (const [, id] of html.matchAll(/<label for="(\w+)"/g)) assert(html.includes(`id="${id}"`), `${gate}: ${id} has its box`);
}
// The design Rob agreed on 24 Dec 2026. It was left out of the first release of the new look, and nobody noticed until he looked for it
for (const gate of ['in', 'samsync', 'microsoft']) assert(show(gate).includes('We see everything.') && show(gate).includes('So nothing gets missed.') && !show(gate).includes('One view'), gate);
assert(show('samsync').includes('Forgotten it? Reset it on the Sync sign-in page.') && show('in').includes('Ask your ORBIT admin'), 'and what to do about a forgotten password');
assert(show('samchange').includes('data-pp="cancelgate"') && show('change').includes('data-pp="cancelgate"') && !show('samsync').includes('cancelgate'), 'choosing a password has a way back');

// Until ORBIT knows whether they're signed in already, the page is blank rather than a flash of the form
assert(show('samsync', { wait: true }).includes('class="opening"') && !show('samsync', { wait: true }).includes('<form'));

// A remembered name or a message can't add anything to the page
kept['orbit-user'] = '"><script>x</script>'; assert(!show('samsync', { gmsg: '<img src=x>' }).match(/<script|<img src=x/)); delete kept['orbit-user'];

// KEEP IN STEP: what the page says a password needs is word for word what the service says (PasswordRules.cs), in the same order, with a tick for each
const cs = read('src', 'Orbit.Web', 'PasswordRules.cs'), min = cs.match(/MinLength = (\d+)/)[1], says = [...cs.matchAll(/missing\.Add\(\$?"([^"]+)"\)/g)].map((m) => m[1].replace('{MinLength}', min));
assert.strictEqual(says.length, 5); assert.deepStrictEqual([...run('PW_NEEDS.map(([say]) => say)')], says);
assert.strictEqual(show('samchange').match(/<li>/g).length, says.length);
assert.strictEqual(run("pwRules('short')"), 'Your password needs at least 12 characters, a capital letter, a number and a special character (like ! ? # or £).');
assert.strictEqual(run("pwRules('Purple-Kettle-42')"), ''); assert.strictEqual(run("pwRules('purple-kettle-42')"), 'Your password needs a capital letter.');
assert.strictEqual(run("pwRules('Purple Kettle 42')"), 'Your password needs a special character (like ! ? # or £).', "a space isn't a special character");

console.log('Sign-in checks passed');
