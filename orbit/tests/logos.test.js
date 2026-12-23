// Checks how a customer's logo fills its tile (logoFit in web/northstar/pages/customer/logo.js), on made-up pictures. build.ps1 runs it: node tests/logos.test.js
const assert = require('assert'), fs = require('fs'), path = require('path'), vm = require('vm');

const page = { document: { addEventListener() {} }, E: String, S: {} }; vm.createContext(page);
vm.runInContext(fs.readFileSync(path.join(__dirname, '..', 'web', 'northstar', 'pages', 'customer', 'logo.js'), 'utf8'), page, { filename: 'logo.js' });
// A picture w by h, asked for its colour at every point: [red, green, blue], with how solid it is as a fourth, or null for nothing there
const NONE = [0, 0, 0, 0], WHITE = [255, 255, 255], BLUE = [0, 150, 220], BLACK = [15, 15, 15];
const draw = (w, h, at) => { const px = new Uint8ClampedArray(w * h * 4); for (let y = 0; y < h; y++) for (let x = 0; x < w; x++) { const c = at(x, y) || NONE; px.set([c[0], c[1], c[2], c[3] ?? 255], (y * w + x) * 4); } return { px, w, h }; };
const fit = (p) => { page.p0 = p; return JSON.parse(JSON.stringify(vm.runInContext('logoFit(p0.px, p0.w, p0.h)', page))); }, within = (x, y, l, t, w, h) => x >= l && x < l + w && y >= t && y < t + h;
const close = (a, b, why) => assert(Math.abs(a - b) <= 1.5, `${why}: ${a} should be about ${b}`), is = (f, x, y, side, why) => { close(f.x, x, why); close(f.y, y, why); close(f.side, side, why); };
const rgb = (c) => `rgb(${c.join(', ')})`, [ART, LONG] = vm.runInContext('[LOGO_ART, LOGO_LONG]', page);

{ // Its own background colour: the tile is that colour, edge to edge, and the room round the words is the designer's
  const f = fit(draw(100, 100, (x, y) => (within(x, y, 25, 40, 50, 20) ? WHITE : BLUE))); is(f, 0, 0, 100, 'a coloured square'); assert.strictEqual(f.bg, rgb(BLUE)); assert(f.own);
}
{ // The same square with a white margin, or with rounded corners, on white or on nothing: the margin goes, and there's no white square round it
  const words = (x, y) => within(x, y, 45, 55, 50, 20), corner = (x, y, l, t, s, r) => { const dx = Math.max(l + r - x, x - (l + s - 1 - r), 0), dy = Math.max(t + r - y, y - (t + s - 1 - r), 0); return dx * dx + dy * dy > r * r; };
  for (const back of [WHITE, null]) { const f = fit(draw(140, 140, (x, y) => (words(x, y) ? WHITE : within(x, y, 20, 20, 100, 100) ? BLUE : back))); is(f, 21, 21, 98, 'a coloured square with a margin'); assert.strictEqual(f.bg, rgb(BLUE)); }
  for (const back of [WHITE, null]) { const f = fit(draw(140, 140, (x, y) => (words(x, y) ? WHITE : within(x, y, 20, 20, 100, 100) && !corner(x, y, 20, 20, 100, 20) ? BLUE : back))); is(f, 21, 21, 98, 'an app icon with rounded corners'); assert.strictEqual(f.bg, rgb(BLUE)); }
}
{ // Its colour is its own, not the blend with the margin along its edge
  const f = fit(draw(140, 140, (x, y) => (within(x, y, 21, 21, 98, 98) ? BLUE : within(x, y, 20, 20, 100, 100) ? [16, 155, 222] : WHITE))); assert.strictEqual(f.bg, rgb(BLUE));
}
{ // On white, or on nothing: the empty edges go, so the logo is as big as it can be, in the middle
  for (const [back, own] of [[WHITE, true], [null, false]]) { const f = fit(draw(200, 200, (x, y) => (within(x, y, 90, 30, 60, 30) && (x + y) % 3 ? BLACK : back))); is(f, 120 - 30 / LONG, 45 - 30 / LONG, 60 / LONG, 'a black logo off to one side'); assert.strictEqual(f.bg, 'rgb(255, 255, 255)'); assert.strictEqual(f.own, own, "white ORBIT chose isn't the picture's own"); }
}
{ // A white logo on nothing would vanish on white
  const f = fit(draw(120, 60, (x, y) => (within(x, y, 10, 20, 100, 20) && (x + y) % 3 ? WHITE : null))); assert.strictEqual(f.bg, 'rgb(28, 24, 38)'); assert(!f.own);
  assert.strictEqual(fit(draw(120, 60, (x, y) => (within(x, y, 10, 20, 100, 20) ? (x % 10 < 5 ? WHITE : BLACK) : null))).bg, 'rgb(255, 255, 255)', 'black and white: the black would vanish on the dark one');
}
{ // A thin frame, or thick letters, is part of the logo and not a background
  const f = fit(draw(120, 120, (x, y) => (within(x, y, 10, 10, 100, 100) && !within(x, y, 14, 14, 92, 92) ? [220, 30, 40] : within(x, y, 40, 50, 40, 20) ? BLACK : WHITE))); is(f, 60 - 50 / ART, 60 - 50 / ART, 100 / ART, 'a frame is kept'); assert.strictEqual(f.bg, 'rgb(255, 255, 255)');
  const m = fit(draw(120, 60, (x, y) => (within(x, y, 10, 10, 100, 40) && (x - 10) % 25 < 17 ? BLACK : WHITE))); assert.strictEqual(m.bg, 'rgb(255, 255, 255)', 'thick black letters stay black on white');
}
{ // Cut out tightly, so the letters touch the edges: they get a little room, or the round corners would clip them
  const f = fit(draw(100, 100, (x, y) => (within(x, y, 0, 15, 100, 70) && x % 40 < 18 ? BLACK : WHITE))); is(f, 49 - 49 / ART, 50 - 49 / ART, 98 / ART, 'letters to the edge'); assert.strictEqual(f.bg, 'rgb(255, 255, 255)');
}
{ // A long banner is brought in as far as its words, and never cuts them
  const f = fit(draw(300, 60, (x, y) => (within(x, y, 100, 20, 100, 20) ? WHITE : BLUE))); is(f, 150 - 50 / LONG, 30 - 50 / LONG, 100 / LONG, 'a banner'); assert(f.x <= 100 && f.x + f.side >= 200); assert.strictEqual(f.bg, rgb(BLUE));
  const wide = fit(draw(300, 60, (x, y) => (within(x, y, 5, 20, 290, 20) && x % 7 ? WHITE : BLUE))); is(wide, 0, -120, 300, 'one full of words shows all of it');
}
{ // A photo fills the tile. A long one is all there
  const noise = (x, y) => [(x * 37 + y * 91) % 256, (x * 53 + y * 17) % 256, (x * 11 + y * 71) % 256]; is(fit(draw(110, 100, noise)), 5, 0, 100, 'a photo'); is(fit(draw(200, 100, noise)), 0, -50, 200, 'a long photo');
}
assert.strictEqual(fit(draw(40, 40, () => null)), null, 'an empty picture'); assert.strictEqual(fit(draw(40, 40, () => WHITE)), null, 'a white one'); is(fit(draw(1, 1, () => BLUE)), 0, 0, 1, 'one pixel');
{ // A blurry edge, as a JPG has, changes nothing
  const f = fit(draw(140, 140, (x, y) => { const j = (x * 7 + y * 13) % 11; return within(x, y, 20, 20, 100, 100) ? [j, 145 + j, 214 + j] : [244 + j, 244 + j, 244 + j]; })); is(f, 21, 21, 98, 'a JPG');
}
{ // Fitted once and saved, it's fitted the same way when it's shown: an upload never shrinks or grows by itself
  for (const at of [(x, y) => (within(x, y, 25, 40, 50, 20) ? WHITE : BLUE), (x, y) => (within(x, y, 30, 35, 40, 30) && (x + y) % 3 ? BLACK : WHITE), (x, y) => (within(x, y, 30, 35, 40, 30) && (x + y) % 3 ? BLACK : null)]) {
    const f = fit(draw(100, 100, at)), bg = f.own ? f.bg.match(/\d+/g).map(Number) : null, saved = draw(160, 160, (x, y) => { const a = Math.floor(f.x + ((x + .5) * f.side) / 160), b = Math.floor(f.y + ((y + .5) * f.side) / 160); return within(a, b, 0, 0, 100, 100) ? at(a, b) || bg : bg; });
    const g = fit(saved); assert(Math.abs(g.side - 160) < 5 && Math.abs(g.x) < 3 && Math.abs(g.y) < 3, JSON.stringify(g)); assert.strictEqual(g.bg, f.bg);
  }
}
{ // The tile: right straight away the second time, and nothing but numbers and a colour goes into its style
  vm.runInContext("FITS.set('a.png', { x: -.1, y: 0, w: 1.2, h: 1, bg: 'rgb(1, 2, 3)' })", page); const html = (src) => { page.s0 = src; return vm.runInContext("badge('Litware Inc', s0)", page); };
  assert(html('a.png').includes('haslogo fit') && html('a.png').includes('--lb:rgb(1, 2, 3);--lx:10.00%;--ly:0.00%;--lw:120.00%;--lh:100.00%')); assert(html('b.png').includes('haslogo') && !/\bfit\b|--lb/.test(html('b.png'))); assert(!/haslogo|<img/.test(html('')) && html('').includes('LI'));
}
console.log('Customer logo checks passed');
