// Keyboard shortcuts (web/northstar/shared/keys.js): G then a letter presses the menu's own button, never while typing or with something on top, and they can be switched off. build.ps1 runs it: node tests/keys.test.js
const assert = require('assert'), fs = require('fs'), path = require('path'), vm = require('vm');
const read = (f) => fs.readFileSync(path.join(__dirname, '..', 'web', 'northstar', f), 'utf8');

let box = null, over = false, now = 1000, clicked = [], store = {}, focused = [], html = '';
const listeners = {}, menu = new Set(['[data-view="brief"]', '[data-ask="My day"]', '[data-view="customers"]', '[data-team-go="tech"]:not([data-tt])']);
const el = (name) => ({ isConnected: true, getClientRects: () => [1], focus: () => focused.push(name), click: () => clicked.push(name), setAttribute() {}, classList: { toggle() {} } });
const parts = { close: el('close'), keyq: el('keyq'), sw: el('switch') }, opener = el('opener');
const page = { console, Date: { now: () => now }, ME: { home: 'tech' }, S: { in: true }, WS: { open: false }, ic: () => '', E: (s) => s,
  localStorage: { getItem: (k) => store[k] ?? null, setItem: (k, v) => { store[k] = v; } },
  document: { activeElement: opener, addEventListener: (t, f) => (listeners[t] = listeners[t] || []).push(f),
    body: { matches: () => false, insertAdjacentHTML: (_, h) => { html = h; box = { remove: () => { box = null; }, querySelectorAll: () => [parts.close, parts.keyq, parts.sw] }; } },
    getElementById: (id) => (id === 'keys' ? box : id === 'keyq' ? parts.keyq : null), querySelectorAll: () => [],
    querySelector: (q) => (q === '#keys [data-keyswitch]' ? parts.sw : q.startsWith('.side ') ? (menu.has(q.slice(6)) ? el(q.slice(6)) : null) : over ? {} : null) } };
vm.createContext(page); vm.runInContext(read('shared/keys.js'), page, { filename: 'keys.js' });
const press = (key, typing = false, more = {}) => { const e = { key, target: { closest: () => (typing ? {} : null) }, stopped: false, preventDefault() { this.defaultPrevented = true; }, stopImmediatePropagation() { this.stopped = true; }, ...more }; listeners.keydown.forEach((f) => f(e)); return e; };
const jump = (k) => { clicked = []; press('g'); press(k); return clicked.join(); };

assert.strictEqual(jump('h'), '[data-view="brief"]'); assert.strictEqual(jump('m'), '[data-ask="My day"]'); assert.strictEqual(jump('c'), '[data-view="customers"]'); assert.strictEqual(jump('t'), '[data-team-go="tech"]:not([data-tt])');
clicked = []; press('g'); now += 1501; press('c'); press('g'); press('x'); press('c'); assert.strictEqual(clicked.length, 0, 'too slow, or another key in between');

// Only where the menu offers
page.ME.home = ''; assert.strictEqual(jump('t'), '', 'no home team, no jump'); page.ME.home = 'finops'; assert.strictEqual(jump('t'), '', 'a team they can\'t see is not in the menu'); page.ME.home = 'tech';

// Never while typing, with something on top, signed out or with Ctrl
clicked = []; press('g', true); press('c', true); press('?', true); over = true; press('g'); press('c'); press('?'); over = false; page.S.in = false; press('g'); press('c'); page.S.in = true; press('g', false, { ctrlKey: true }); press('c');
assert(!clicked.length && !box);

// The list: opens on ?, has what this person can do, holds Tab, and Escape closes it, only it, and gives focus back
press('?', false, { shiftKey: true }); assert(box && html.includes('Ctrl K') && html.includes('Go to your team') && html.includes('type="search"') && focused.at(-1) === 'keyq');
page.document.activeElement = parts.sw; press('Tab'); assert.strictEqual(focused.at(-1), 'close');
clicked = []; press('g'); press('c'); assert.strictEqual(clicked.length, 0, 'nothing behind it moves');
const esc = press('Escape'); assert(!box && esc.stopped && focused.at(-1) === 'opener');

// Switched off: no "?", no jumps, and "/" in search.js looks at the same setting
press('?'); listeners.click.forEach((f) => f({ target: { closest: (q) => (q === '[data-keyswitch]' ? {} : null) } })); assert.strictEqual(store['orbit-ns-keys'], '0'); press('Escape');
assert.strictEqual(jump('c'), ''); press('?'); assert(!box);
assert(read('pages/search.js').includes("localStorage.getItem('orbit-ns-keys') !== '0'") && read('shared/menu.js').includes('data-keys'), 'and the menu can still open the list');
console.log('keys: ok');
