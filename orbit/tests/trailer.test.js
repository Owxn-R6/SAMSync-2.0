// Checks the trailer (shared/trailer.js) and the film itself (web/trailer.mp4). build.ps1 runs it: node tests/trailer.test.js
const assert = require('assert'), fs = require('fs'), path = require('path'), vm = require('vm');
const web = path.join(__dirname, '..', 'web'), read = (f) => fs.readFileSync(path.join(web, 'northstar', f), 'utf8');

/* ---------- the film ---------- */
{
  const f = path.join(web, 'trailer.mp4'), film = fs.readFileSync(f), at = {}, order = [];
  for (let p = 0; p < film.length;) { let n = film.readUInt32BE(p); const t = film.toString('latin1', p + 4, p + 8); if (n === 1) n = Number(film.readBigUInt64BE(p + 8)); assert(n >= 8, 'a whole film'); at[t] = [p, n]; order.push(t); p += n; }
  assert(film.length < 95 * 1024 * 1024, 'GitHub refuses a file over 100 MB'); assert.strictEqual(order[0], 'ftyp');
  assert(order.indexOf('moov') < order.indexOf('mdat'), 'its index comes first, so it starts playing while it downloads');
  const index = film.toString('latin1', at.moov[0], at.moov[0] + at.moov[1]); assert(index.includes('avc1') && index.includes('mp4a'), 'H.264 pictures and AAC sound, which every browser plays');
}

/* ---------- opening and closing it ---------- */
const page = () => {
  const on = {}, log = [], body = new Set(), el = (tag) => {
    const kids = [], heard = {}, cls = new Set();
    return { tag, kids, heard, isConnected: false, paused: true, duration: 148, currentTime: 0, attrs: {}, classList: { add: (c) => cls.add(c), remove: (c) => cls.delete(c), contains: (c) => cls.has(c) },
      setAttribute(k, v) { this.attrs[k] = v; }, removeAttribute(k) { log.push(`no ${k}`); }, addEventListener: (k, f) => { heard[k] = f; }, prepend(x) { kids.unshift(x); }, p: { hidden: true },
      querySelector(q) { return q === 'video' ? kids[0] : this.p; }, focus() { log.push(`focus ${tag}`); p.document.activeElement = this; }, getClientRects: () => [1], load() { log.push('load'); }, closest: () => null,
      play() { this.paused = false; log.push('play'); heard.play?.(); return Promise.resolve(); }, pause() { this.paused = true; log.push('pause'); heard.pause?.(); }, remove() { this.isConnected = false; p.now = null; },
      requestFullscreen() { log.push('full'); p.document.fullscreenElement = this; return Promise.resolve(); } };
  };
  const p = { log, body, now: null, PR: { open: false }, ic: () => '', root: { inert: false }, setTimeout: (f) => { p.later = f; return 1; }, clearTimeout() { p.later = null; }, name: el('name'), el };
  p.document = { createElement: el, activeElement: null, fullscreenElement: null, getElementById: () => p.now, querySelector: (q) => (q === '.mebox summary' ? p.name : null), addEventListener: (k, f) => { on[k] = f; },
    exitFullscreen() { log.push('leave full'); p.document.fullscreenElement = null; return Promise.resolve(); }, body: { append(w) { w.isConnected = true; p.now = w; }, classList: { add: (c) => body.add(c), remove: (c) => body.delete(c) } } };
  vm.createContext(p); vm.runInContext(read('shared/trailer.js'), p, { filename: 'trailer.js' });
  p.click = (what) => on.click({ target: { closest: (q) => (q === `[${what}]` ? {} : null) } });
  p.key = (key, target = { closest: () => null }) => { const e = { key, target, stopped: false, stop: false, stopImmediatePropagation() { this.stopped = true; }, preventDefault() { this.stop = true; } }; on.keydown(e); return e; };
  p.fullChange = () => on.fullscreenchange(); return p;
};
const soon = () => new Promise((ok) => setImmediate(ok));
(async () => {
  { // One press fills the screen and plays it with sound, and the page behind can't be reached
    const p = page(), from = p.el('from'); from.isConnected = true; p.document.activeElement = from; p.click('data-trailer'); await soon(); const v = p.now.kids[0];
    assert.strictEqual(v.src, '../trailer.mp4'); assert(!v.paused && !v.muted && v.controls && p.log.includes('full') && p.root.inert && p.body.has('pr-open')); assert.strictEqual(p.now.attrs.role, 'dialog');
    p.click('data-trailer'); assert.strictEqual(p.log.filter((x) => x === 'play').length, 1, 'never two at once');
    // The cross and pointer go while it plays, and come back when it's paused
    p.later(); assert(p.now.classList.contains('still')); const e = p.key(' '); assert(v.paused && e.stop && e.stopped); assert(!p.now.classList.contains('still')); p.later(); assert(!p.now.classList.contains('still'), 'not while it is paused'); p.key(' '); assert(!v.paused);
    p.key('ArrowRight'); assert.strictEqual(v.currentTime, 5); p.key('ArrowLeft'); p.key('ArrowLeft'); assert.strictEqual(v.currentTime, 0); v.currentTime = 146; p.key('ArrowRight'); assert.strictEqual(v.currentTime, 148);
    const g = p.key('g'); assert(g.stopped && !g.stop, 'no shortcut reaches the page behind');
    p.key('Escape'); assert(!p.now && v.paused && !p.root.inert && !p.body.has('pr-open') && p.log.includes('no src') && p.log.includes('leave full')); assert.strictEqual(p.document.activeElement, from, 'back where they were');
    assert(!p.key('Escape').stopped, "once it's shut the keyboard is the page's again");
  }
  for (const how of ['ended', 'cross', 'left full screen']) { // Every way out. From the menu, which has closed, they land on their name
    const p = page(), shut = p.el('in a closed list'); shut.isConnected = true; shut.focus = () => {}; p.document.activeElement = shut; p.click('data-trailer'); await soon(); const v = p.now.kids[0];
    if (how === 'ended') v.heard.ended(); else if (how === 'cross') p.click('data-trailershut'); else { p.document.fullscreenElement = null; p.fullChange(); }
    assert(!p.now && !p.root.inert && v.paused, how); assert.strictEqual(p.document.activeElement, p.name, how);
  }
  { // It says so if the film doesn't load, and never opens over slides
    const p = page(); p.click('data-trailer'); assert(p.now.p.hidden); p.now.kids[0].heard.error(); assert(!p.now.p.hidden);
    const q = page(); q.PR.open = true; q.click('data-trailer'); assert(!q.now);
  }
  // Back closes it, the phone's menu closes when it opens, and the web version's rules let ORBIT's own film play
  assert(read('shared/places.js').includes('#present, #trailer,') && read('start.js').includes('#present, #trailer,') && read('shared/phone.js').includes('[data-trailer]'));
  assert(fs.readFileSync(path.join(__dirname, '..', 'src', 'Orbit.Web', 'OrbitWeb.cs'), 'utf8').includes("; media-src 'self';"));
  console.log('Trailer checks passed');
})().catch((e) => { console.error(e); process.exit(1); });
