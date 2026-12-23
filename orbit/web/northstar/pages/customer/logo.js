// Customer logos, or their initials when there is no logo
const AVC = ['#F06BC8', '#A06BFF', '#3aa0ff', '#20c4b5', '#e8a33d', '#ff7a6b'];   // each customer always keeps the same colour
// Turns the name into one of the colours above. The same name always gives the same one, and nothing is saved
const avCol = (n) => AVC[[...n].reduce((s, ch) => (s * 31 + ch.charCodeAt(0)) >>> 0, 7) % AVC.length];
// First letters of the first two words: Harbour Lane Foods is HL
const initials = (n) => n.replace(/[^\p{L}\p{N} ]/gu, '').split(' ').filter(Boolean).map((w) => w[0]).join('').slice(0, 2).toUpperCase();
/* ============================================================ CUSTOMER LOGOS. Uploaded in the customer's settings and shared with everyone.
   ORBIT never looks logos up online, because that would send customer names to another company. No logo, or a broken one: initials. */
const LOGOS = {};          // customer -> picture, or '' when the logo was removed
// A logo chosen in settings wins, even when it's '' (removed on purpose). Otherwise the sample one, if there is one
const logoOf = (c) => LOGOS[c.n] ?? (c.logo ? `../logos/${c.logo}` : '');
// A logo that won't load is taken away, and the initials show instead. Listened for here because the web version doesn't allow code inside the HTML
document.addEventListener('error', (e) => { const i = e.target; if (i.tagName === 'IMG' && i.parentNode && i.parentNode.classList.contains('haslogo')) { i.parentNode.classList.remove('haslogo'); i.remove(); } }, true);
/* ---------- A logo fills its tile (23 Dec 2026). It used to sit in a white square with a gap round it.
   Each picture says how it wants to sit: one with its own background colour fills the tile with it, edge to edge. One on white or on nothing has its empty edges trimmed, so the logo itself is as big as it can be.
   Worked out when the picture loads, never saved, so logos uploaded before this get it too */
const LOGO_ART = .84, LOGO_LONG = .92, LOGO_NEAR = 32;   // how much of the tile the logo itself takes up, and a long one, which stays clear of the rounded corners · how different two colours can be and still count as the same
/* px: the picture's pixels, four numbers each (red, green, blue, how solid). Answers with the square of the picture the tile shows, which can reach past its edges: { x, y, side } in pixels.
   bg: the colour behind it. own: that's the picture's own colour, not one ORBIT chose. null when there's nothing to see. No drawing in here, so tests/logos.test.js can check it */
function logoFit(px, w, h) {
  const at = (x, y) => (y * w + x) * 4, solid = (i) => px[i + 3] > 40, near = (i, c) => solid(i) && Math.max(Math.abs(px[i] - c[0]), Math.abs(px[i + 1] - c[1]), Math.abs(px[i + 2] - c[2])) <= LOGO_NEAR;
  const rgb = (c) => `rgb(${c.join(', ')})`, white = (c) => Math.min(...c) >= 236;
  // The smallest box round every pixel that passes, or null
  const box = (is) => { let l = w, t = h, r = -1, b = -1; for (let y = 0; y < h; y++) for (let x = 0; x < w; x++) if (is(at(x, y))) { if (x < l) l = x; if (x > r) r = x; if (y < t) t = y; if (y > b) b = y; } return r < 0 ? null : { l, t, w: r - l + 1, h: b - t + 1 }; };
  // The commonest colour of some pixels, and how much of them it is
  const main = (list) => { const n = new Map(); let top = null; for (const i of list) { if (!solid(i)) continue; const k = (px[i] >> 4) * 256 + (px[i + 1] >> 4) * 16 + (px[i + 2] >> 4), v = n.get(k) || { n: 0, c: [px[i], px[i + 1], px[i + 2]] }; v.n++; n.set(k, v); if (!top || v.n > top.n) top = v; } return top && { c: top.c, share: list.filter((i) => near(i, top.c)).length / list.length }; };
  // The pixels along each side of a box, from one part of the way along to another
  const sides = (o, from, to) => { const up = [], down = [], left = [], right = []; for (let x = Math.floor(o.w * from); x < Math.ceil(o.w * to); x++) { up.push(at(o.l + x, o.t)); down.push(at(o.l + x, o.t + o.h - 1)); } for (let y = Math.floor(o.h * from); y < Math.ceil(o.h * to); y++) { left.push(at(o.l, o.t + y)); right.push(at(o.l + o.w - 1, o.t + y)); } return [up, down, left, right]; };
  // Is this box a block of one colour, such as an app icon? The middle of every side has to be it, so rounded corners don't matter, and so does a third of the whole, so a thin frame round a logo isn't one
  const block = (o) => { const s = sides(o, .25, .75), m = main(s.flat()); if (!m || !s.every((side) => side.filter((i) => near(i, m.c)).length >= side.length * .94)) return null; const same = []; for (let y = 0; y < o.h; y++) for (let x = 0; x < o.w; x++) if (near(at(o.l + x, o.t + y), m.c)) same.push(at(o.l + x, o.t + y)); return same.length >= o.w * o.h / 3 ? main(same).c : null; };   // its colour is read from all of it, because its edge is a blend with whatever was behind
  const room = (a) => Math.max(a.w, a.h) / (Math.max(a.w, a.h) > 1.6 * Math.min(a.w, a.h) ? LOGO_LONG : LOGO_ART);
  const square = (cx, cy, side) => ({ x: cx - side / 2, y: cy - side / 2, side });
  // A block keeps the room its designer gave it. Only a long one is brought in, as far as its art, so it isn't a thin line across the tile
  const fill = (o, c) => { const a = box((i) => { const p = i / 4, x = p % w, y = (p - x) / w; return x >= o.l && x < o.l + o.w && y >= o.t && y < o.t + o.h && solid(i) && !near(i, c); }) || o, side = Math.min(Math.max(o.w, o.h), Math.max(Math.min(o.w, o.h), room(a)));
    const mid = (start, len, art) => (side >= len ? start + len / 2 : Math.min(start + len - side / 2, Math.max(start + side / 2, art))); return { ...square(mid(o.l, o.w, a.l + a.w / 2), mid(o.t, o.h, a.t + a.h / 2), side), bg: rgb(c), own: true }; };
  const cut = (o) => (Math.min(o.w, o.h) > 20 ? { l: o.l + 1, t: o.t + 1, w: o.w - 2, h: o.h - 2 } : o);   // and that blended edge goes with the margin
  const trim = (a, bg, own) => ({ ...square(a.l + a.w / 2, a.t + a.h / 2, room(a)), bg, own });
  const seen = box(solid); if (!seen) return null;
  const all = { l: 0, t: 0, w, h }, edge = main(sides(all, 0, 1).flat());
  if (edge && edge.share >= .9) { // one colour all the way round
    if (!white(edge.c)) return fill(all, edge.c);
    const a = box((i) => solid(i) && !near(i, edge.c)); if (!a) return null; const c = block(a); return c ? fill(cut(a), c) : trim(a, rgb(edge.c), true);
  }
  const c = block(seen); if (c && !white(c)) return fill(seen.w < w || seen.h < h ? cut(seen) : seen, c);
  // Cut out so tightly that the logo touches the edges, but still on white: it needs a little room, or the tile's round corners would clip it
  if (edge && white(edge.c) && edge.share >= .4) { const a = box((i) => solid(i) && !near(i, edge.c)); let n = 0; for (let i = 0; i < px.length; i += 4) if (near(i, edge.c)) n++; if (n >= .35 * w * h) return trim(a, rgb(edge.c), true); }
  // A photo, or art that runs off every edge: fill the tile with it, and with a long one show all of it on its commonest edge colour
  if (edge && !sides(all, 0, 1).flat().some((i) => !solid(i))) return { ...square(w / 2, h / 2, Math.max(w, h) / Math.min(w, h) <= 1.3 ? Math.min(w, h) : Math.max(w, h)), bg: rgb(edge.c), own: true };
  // Nothing behind it: white, unless the logo itself is white, which would vanish
  let n = 0, light = 0, dark = 0; for (let i = 0; i < px.length; i += 4) if (solid(i)) { const v = .299 * px[i] + .587 * px[i + 1] + .114 * px[i + 2]; n++; if (v > 215) light++; else if (v < 80) dark++; }
  return trim(seen, light > n * .4 && dark < n * .2 ? 'rgb(28, 24, 38)' : 'rgb(255, 255, 255)', false);
}
// The same, for a picture on the page. Small is enough to find the edges, and quick: about a thousandth of a second
function fitPicture(img) {
  const W = img.naturalWidth || 160, H = img.naturalHeight || 160, k = Math.min(1, 200 / Math.max(W, H)), cv = document.createElement('canvas'), w = cv.width = Math.max(1, Math.round(W * k)), h = cv.height = Math.max(1, Math.round(H * k));
  const g = cv.getContext('2d', { willReadFrequently: true }); g.imageSmoothingQuality = 'high'; g.drawImage(img, 0, 0, w, h);
  const f = logoFit(g.getImageData(0, 0, w, h).data, w, h) || { x: Math.min(0, (w - h) / 2), y: Math.min(0, (h - w) / 2), side: Math.max(w, h), bg: 'rgb(255, 255, 255)' };
  return { ...f, x: f.x / f.side, y: f.y / f.side, w: w / f.side, h: h / f.side };   // as shares of the tile
}
const FITS = new Map();   // picture -> how it sits, so it's only worked out once, and the next time it's drawn right straight away
const fitStyle = (f) => { const pc = (v) => `${(100 * v).toFixed(2)}%`; return `--lb:${f.bg};--lx:${pc(-f.x)};--ly:${pc(-f.y)};--lw:${pc(f.w)};--lh:${pc(f.h)}`; };
document.addEventListener('load', (e) => {
  const i = e.target, t = i.tagName === 'IMG' && i.parentNode; if (!t || !t.classList || !t.classList.contains('haslogo') || t.classList.contains('fit')) return;
  const src = i.getAttribute('src'); let f = FITS.get(src); if (!f) { try { f = fitPicture(i); } catch { f = { bg: 'rgb(255, 255, 255)', x: 0, y: 0, w: 1, h: 1 }; } FITS.set(src, f); }
  t.style.cssText += `;${fitStyle(f)}`; t.classList.add('fit');
}, true);
const badge = (n, src, big) => `<i class="cav ${src ? 'haslogo' : ''} ${src && FITS.has(src) ? 'fit' : ''} ${big ? 'big' : ''}" style="--av:${avCol(n)}${src && FITS.has(src) ? `;${fitStyle(FITS.get(src))}` : ''}">${E(initials(n) || '?')}${src ? `<img src="${E(src)}" alt="">` : ''}</i>`;
const custBadge = (c, big) => badge(c.n, logoOf(c), big);
// The box in settings. S.logo is the unsaved choice: undefined = no change, '' = remove, otherwise the new picture
function logoBox(c) {
  const src = S.logo ?? (c ? logoOf(c) : ''), unsaved = S.logo !== undefined;
  return `${badge(c ? c.n : 'New', src, true)}<div><div class="lbtns"><button type="button" class="btn sm ${src ? 'q' : ''}" data-logo="pick">${src ? 'Change logo' : 'Upload logo'}</button>${src ? '<button type="button" class="btn sm q" data-logo="remove">Remove</button>' : ''}</div><small id="logomsg">${unsaved ? 'Not saved yet: press Save to keep it.' : 'PNG, JPG, WebP or SVG, up to 5 MB. ORBIT trims the empty edges and fills the tile.'}</small></div><input type="file" id="logofile" accept=".png,.jpg,.jpeg,.webp,.svg" hidden>`;
}
const redrawLogo = () => { document.getElementById('logobox').innerHTML = logoBox(S.set === '__new' ? null : find(S.set)); };
// Every upload is redrawn as a small square PNG, already trimmed so none of it is wasted on empty edges: quick to load, and nothing else hidden in the file is kept
// 160 pixels at most, so a logo stays far below the service's limit on one save. The service also refuses anything that isn't a PNG (SaveEntry in OrbitStore.cs)
async function readLogo(file) {
  const fail = (m) => { const el = document.getElementById('logomsg'); if (el) { el.textContent = m; el.className = 'bad'; } };
  if (!/^image\/(png|jpeg|webp|svg\+xml)$/.test(file.type)) return fail('That isn\'t a PNG, JPG, WebP or SVG picture.');
  if (file.size > 5 * 1024 * 1024) return fail('That picture is over 5 MB. Try a smaller one.');
  const url = URL.createObjectURL(file), set = S.set, img = new Image();
  try {
    img.src = url; await img.decode();
    const f = fitPicture(img), cv = document.createElement('canvas'), g = cv.getContext('2d'); cv.width = cv.height = 160;
    if (f.own) { g.fillStyle = f.bg; g.fillRect(0, 0, 160, 160); }   // a colour ORBIT chose isn't saved as part of their logo
    g.imageSmoothingQuality = 'high'; g.drawImage(img, -f.x * 160, -f.y * 160, f.w * 160, f.h * 160);
    // They may have opened another customer while this was loading
    if (S.set !== set) return; S.logo = cv.toDataURL('image/png'); redrawLogo();
  } catch { fail('ORBIT couldn\'t open that picture. Try another file.'); } finally { URL.revokeObjectURL(url); }
}
function saveLogo() {
  const name = S.set; if (S.logo === undefined || !name || name === '__new') return;
  LOGOS[name] = S.logo; keep('logos', name, S.logo);
}
document.addEventListener('click', (e) => { const b = e.target.closest('[data-logo]'); if (!b) return; if (b.dataset.logo === 'pick') document.getElementById('logofile').click(); else { S.logo = ''; redrawLogo(); } });
document.addEventListener('change', (e) => { if (e.target.id === 'logofile' && e.target.files[0]) readLogo(e.target.files[0]); });
