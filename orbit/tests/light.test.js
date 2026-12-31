// Checks the light behind ORBIT gets drawn in every browser that can draw it (web/northstar/shared/light.js) with a stand-in for the browser. build.ps1 runs it: node tests/light.test.js
const assert = require('assert'), fs = require('fs'), path = require('path'), vm = require('vm'), code = fs.readFileSync(path.join(__dirname, '..', 'web', 'northstar', 'shared', 'light.js'), 'utf8');
// chip: 'yes' a graphics chip · 'soft' the browser would use the processor (graphics acceleration switched off, a remote desktop) · 'none' it can't draw at all
function open(chip, { day = false, saved = {} } = {}) {
  const w = { chip, asked: [], later: [], frames: [], drawn: 0, now: 1e12, buttons: 0, home: [] }, gl = () => new Proxy({}, { get: (_, k) => (k === 'getProgramParameter' ? () => true : k === 'drawArrays' ? () => { w.drawn++; } : typeof k === 'string' && /^[A-Z_]+$/.test(k) ? 1 : () => ({})) });
  const place = (name) => ({ prepend: (c) => { c.at = name; w.home.push(name); }, matches: (s) => day && s.includes('.td-on') }), body = place('body'), present = place('present'), root = { dataset: { theme: 'dark' }, style: { setProperty() {} } };
  const canvas = () => ({ setAttribute() {}, on: {}, addEventListener(k, f) { this.on[k] = f; }, remove() { this.at = null; }, getContext(kind, o) { w.asked.push(!!o.failIfMajorPerformanceCaveat); return w.chip === 'yes' || (w.chip === 'soft' && !o.failIfMajorPerformanceCaveat) ? gl() : null; } });
  const page = { S: { in: true, view: 'brief' }, PAINT: null, TEAMS: [], find: () => null, scored: () => false, teamOf: () => ({ c: '#111111', c2: '#222222', fl: 0, sp: 1 }), tdMood: () => ({ a: '#111111', b: '#222222', k: .9, sh: 1, fr: [1, 1], mv: 1 }), ic: () => '', innerWidth: 1000, innerHeight: 500, console, Date: { now: () => w.now },
    localStorage: { getItem: (k) => saved[k] ?? null, setItem: (k, v) => { saved[k] = v; } }, matchMedia: () => ({ matches: false }), setTimeout: (f, ms) => { w.later.push([ms, f]); }, requestAnimationFrame: (f) => { w.frames.push(f); }, window: { addEventListener() {} },
    document: { documentElement: root, body, hidden: false, createElement: canvas, getElementById: () => present, addEventListener() {}, querySelector: (s) => (s === '.lightb' ? (w.buttons ? { remove() { w.buttons = 0; } } : null) : s === '.theme' ? { insertAdjacentHTML: (_, h) => { if (h) w.buttons++; } } : null) } };
  vm.createContext(page); vm.runInContext(code, page, { filename: 'light.js' });
  w.run = (x) => vm.runInContext(x, page); w.look = () => root.dataset.light; w.size = () => w.run('[lightCV.width, lightCV.height].join()'); w.lose = () => { w.later = []; w.run('lightCV').on.webglcontextlost(); return w.later.map((x) => x[0]).join(); }; w.back = () => w.later.splice(0).forEach(([, f]) => f()); return w;
}
{ // With a graphics chip: asked for once, drawn at just under half size
  const w = open('yes'); assert.deepStrictEqual([w.look(), w.asked.join(), w.size(), w.run('lightSoft')], ['on', 'true', '450,225', false]); assert(w.run('lightBtn()').includes('Keep the background still'));
}
{ // Without one it's still the same light, only smaller and less often. On 23 Dec 2026 Rob's own Chrome had graphics acceleration off, got a plain picture, and it looked as if the new look had never gone live
  const w = open('soft'); assert.deepStrictEqual([w.look(), w.asked.join(), w.size(), w.run('lightSoft')], ['on', 'true,false', '200,100', true]);
  // It starts still (owner, 24 Dec 2026): one picture, then nothing, and the play button sets it moving
  assert(w.run('lightBtn()').includes('Let the background move'), 'starts still, with play'); w.run('setLight()'); w.later = []; w.frames.splice(0).forEach((f) => f(1000)); assert.deepStrictEqual([w.drawn, w.later.length], [1, 0]);
  w.run("lightPref = 'move'"); w.drawn = 0;
  assert(w.run('lightBtn()').includes('Keep the background still'), 'and once moving it can be paused');
  w.run('setLight()'); w.later = []; w.frames.splice(0).forEach((f) => f(1000)); assert.strictEqual(w.drawn, 1); assert.deepStrictEqual(w.later.map((x) => x[0]), [w.run('LIGHT_WAIT[1]')]); assert(w.run('LIGHT_WAIT[1] > LIGHT_WAIT[0] && LIGHT_SIZE[1] < LIGHT_SIZE[0]'));
  // Still, or found to be slow: one picture with the folds in it, then nothing more to work out
  for (const saved of [{ 'orbit-light': 'still' }, { 'orbit-light-slow': String(1e12 - 1000) }]) { const s = open('soft', { saved }); s.run('setLight()'); s.later = []; s.frames.splice(0).forEach((f) => f(1000)); assert.deepStrictEqual([s.look(), s.drawn, s.later.length], ['on', 1, 0]); }
}
{ // A browser that can't draw at all gets the plain picture and no pause button
  const w = open('none'); assert.deepStrictEqual([w.look(), w.run('lightBtn()')], ['css', '']); w.run('setLight()'); assert.strictEqual(w.frames.length, 0);
}
{ // The graphics chip drops out, for example after sleep: the plain picture straight away, then the light comes back with its button, by itself. If only the processor is left, it comes back the lighter way
  const w = open('yes'); w.buttons = 1; assert.strictEqual(w.lose(), '1500'); assert.deepStrictEqual([w.look(), w.buttons, w.run('!!lightGL')], ['css', 0, false]); w.chip = 'soft'; w.back(); assert.deepStrictEqual([w.look(), w.buttons, w.run('lightSoft'), w.size()], ['on', 1, true, '200,100']);
  // One that keeps failing is left alone after five, and the count starts again once it has lasted
  const x = open('yes'); for (let i = 0; i < 5; i++) { assert.strictEqual(x.lose(), '1500'); x.back(); } assert.strictEqual(x.lose(), ''); assert.strictEqual(x.look(), 'css');
  const y = open('yes'); for (let i = 0; i < 8; i++) { y.now += 7e5; assert.strictEqual(y.lose(), '1500'); y.back(); } assert.strictEqual(y.look(), 'on');
  // In the middle of Team Day it goes back behind the slides, not behind the page they cover
  const t = open('yes', { day: true }); t.home = []; t.lose(); t.back(); assert.deepStrictEqual(t.home, ['present']);
}
{ // The light through R B I T at the top of the menu is the colour of the letters, never a second copy of them that can sit out of line (Rob, 27 Dec 2026), and both files agree how often
  const web = path.join(__dirname, '..', 'web', 'northstar'), src = fs.readFileSync(path.join(web, 'shared', 'helpers.js'), 'utf8'), css = fs.readFileSync(path.join(web, 'styles', '15-page-parts.css'), 'utf8'), page = { performance: { now: () => 9500 } };
  vm.createContext(page); vm.runInContext(src.split(/\r?\n/).filter((l) => /^const (wm |WM_EVERY)/.test(l)).join('\n'), page); const made = vm.runInContext('wmLive()', page);
  assert.strictEqual(made.replace(/ style="[^"]*"| wm-live/g, ''), vm.runInContext('wm()', page), 'the same logo, only lit'); assert(made.includes('--go:-2.50s'), 'and it carries on where it was when the page is drawn again');
  assert(css.includes(`wm-lit ${vm.runInContext('WM_EVERY', page)}s `) && !/\.wm-live[^{]*::(before|after)/.test(css));
}
{ // The sign-in page has the light too, in ORBIT's own colours and moving, but the blank page before it (S.wait) doesn't
  const w = open('yes'); w.run('S = { in: false, view: "brief", wait: true }; lightOn = false'); w.frames = []; w.run('setLight()'); assert.strictEqual(w.frames.length, 0);
  w.run('S.wait = false; setLight()'); assert.strictEqual(w.frames.length, 1); assert.deepStrictEqual([w.run('LG.k'), w.run('LG.mv'), w.run('lightMood().a')], [.72, 1, w.run('LIGHT.a')]);
}
{ // Under the demo banner the light starts below it, or with no graphics chip the bottom of the page is black (seen recording the tutorial video, 31 Dec 2026)
  assert(fs.readFileSync(path.join(__dirname, '..', 'web', 'northstar', 'styles', '01-base.css'), 'utf8').includes('body:has(#demo-banner) #light { top: 29px; height: calc(100% - 29px); }'));
  assert(fs.readFileSync(path.join(__dirname, '..', 'web', 'northstar', 'styles', '01-base.css'), 'utf8').includes('body:has(#demo-banner) .pr { top: 29px; }'));
}
console.log('Light checks passed');
