// Team colours (admins): the colour of each team, and the shape and movement of the light behind its pages
/* ============================================================ TEAM COLOURS (Rob, 22 Dec 2026: "something that no one but the admin can see")
   Opened from Admin in the menu. The panel sits beside the page, and the page and the light behind it change as you choose. Nothing is saved until Save for everyone, and Cancel or Esc puts it all back.
   What's saved is looks in OrbitStore.cs: { c, c2, fl, sp } for each team, by its k. The service checks that the person is an admin and that it's a real colour.
   A team nobody has changed uses c: and c2: from its team.js. Health colours (green, amber, red) can't be changed here, because they mean something */

// LOOKS: what's saved, filled by hydrate (saving.js). LOOK0: how each team started, from its team.js. LOOK_BITS: what makes up a look
const LOOKS = {}, LOOK_BITS = ['c', 'c2', 'fl', 'sp'], LOOK0 = new Map(TEAMS.map((T) => [T.k, { c: T.c, c2: T.c2, fl: 0, sp: 1 }]));
const lookOf = (T) => ({ c: T.c, c2: T.c2, fl: T.fl, sp: T.sp }), sameLook = (a, b) => LOOK_BITS.every((k) => String(a[k]).toLowerCase() === String(b[k]).toLowerCase());
// Checked again here, so something odd in the saved data can never break a page
const goodLook = (v) => !!v && isHex(v.c) && isHex(v.c2) && !!LIGHT_SHAPES[v.fl] && !!LIGHT_MOVES[v.sp];
// Puts what's saved onto the teams. Every page reads T.c, so nothing else has to know
function applyLooks() { TEAMS.forEach((T) => { const v = LOOKS[T.k]; Object.assign(T, LOOK0.get(T.k)); if (goodLook(v)) LOOK_BITS.forEach((k) => (T[k] = v[k])); }); }
applyLooks();

// Colours that work in Dark and Light and go well together: [the team's colour, the second one in its light]
const PAIRS = [['#3aa0ff', '#3b3bff'], ['#20c4b5', '#2b7bff'], ['#5fc36b', '#0fa3a3'], ['#b5d334', '#1fa36b'], ['#f2d230', '#ff7a3c'], ['#e8a33d', '#ff5a3c'], ['#ff6f5e', '#d92a7a'], ['#F06BC8', '#ff7a59'], ['#ff5fa2', '#8a3bff'], ['#e04fd0', '#5b3bff'], ['#A06BFF', '#e04fd0'], ['#8f9bff', '#2b5bd9'], ['#9fb3c8', '#4b5f8a']];
const PAIR_SAYS = ['Blue', 'Teal', 'Green', 'Lime', 'Yellow', 'Amber', 'Coral', 'Pink', 'Rose', 'Magenta', 'Purple', 'Periwinkle', 'Slate'];
/* How different two colours look to a person, from 0. It uses OKLab, where the same distance looks about as big anywhere, which plain red, green and blue don't do. Under 9 is easy to mix up */
const lookLab = (h) => { const [r, g, b] = lightRGB(h).map((v) => (v <= .04045 ? v / 12.92 : ((v + .055) / 1.055) ** 2.4)), l = Math.cbrt(.4122 * r + .5363 * g + .0815 * b), m = Math.cbrt(.2119 * r + .6807 * g + .1074 * b), s = Math.cbrt(.0883 * r + .2817 * g + .63 * b); return [.2105 * l + .7936 * m - .0041 * s, 1.978 * l - 2.4286 * m + .4506 * s, .0259 * l + .7828 * m - .8087 * s]; };
const lookGap = (a, b) => { const x = lookLab(a), y = lookLab(b); return 100 * Math.hypot(x[0] - y[0], x[1] - y[1], x[2] - y[2]); };
// A second colour for one they picked themselves: a bit further round the colour wheel, and a bit darker
function lookTurn(h) {
  const [r, g, b] = lightRGB(h), hi = Math.max(r, g, b), lo = Math.min(r, g, b), l = (hi + lo) / 2, c = hi - lo, s = c ? c / (1 - Math.abs(2 * l - 1)) : 0; let u = !c ? 0 : hi === r ? ((g - b) / c) % 6 : hi === g ? (b - r) / c + 2 : (r - g) / c + 4;
  u = (u * 60 + 398) % 360; const l2 = Math.max(.28, l * .85), a = s * Math.min(l2, 1 - l2), part = (n) => { const k = (n + u / 30) % 12; return Math.round(255 * (l2 - a * Math.max(-1, Math.min(k - 3, 9 - k, 1)))).toString(16).padStart(2, '0'); };
  return `#${part(0)}${part(8)}${part(4)}`;
}
// Advice, never a stop: it's their platform
function lookAdvice(T) {
  const twin = TEAMS.filter((x) => x !== T && lookGap(x.c, T.c) < 9).map((x) => x.n), rag = [['r', 'red'], ['a', 'amber'], ['g', 'green']].find(([k]) => lookGap(LIGHT_HEALTH[k][0], T.c) < 9), L = lookLab(T.c)[0];
  return [twin.length && `This looks very like ${askList(twin)}, so people may mix them up.`, rag && `This is close to the ${rag[1]} used for health scores.`, L > .93 && "This is very pale, so it's hard to see in Light.", L < .42 && "This is very dark, so it's hard to see in Dark."].filter(Boolean);
}

/* ---------- the panel ---------- */
// PAINT: nothing while it's closed. Open: { k the team being changed, was how every team looked before, at the team page behind it }
let PAINT = null;
const canPaint = () => ME.admin && !ME.view;
const paintNav = () => `<button class="nav ${PAINT ? 'on' : ''}" data-paint="open" aria-expanded="${!!PAINT}">${ic('drop')}Team colours</button>`;
function paintPanel() {
  const T = teamOf(PAINT.k), at = PAIRS.findIndex((p) => sameLook({ ...lookOf(T), c: p[0], c2: p[1] }, lookOf(T))), advice = lookAdvice(T), changed = TEAMS.some((x) => !sameLook(lookOf(x), PAINT.was.get(x.k)));
  const pick = (what, list, on) => `<div class="seg" role="group" aria-label="${what === 'fl' ? 'Shape of the light' : 'Movement'}">${list.map(([n], i) => `<button data-paint="${what}:${i}" class="${i === on ? 'on' : ''}" aria-pressed="${i === on}">${n}</button>`).join('')}</div>`;
  return `<h2 class="display">Team colours</h2><p>Only admins see this. Nobody else sees a change until you save it.</p>
    <div class="pt-teams">${TEAMS.map((x) => `<button data-paint="team:${x.k}" class="${x === T ? 'on' : ''}" style="--tc:${x.c};--t2:${x.c2}" aria-pressed="${x === T}"><i></i>${E(x.n)}</button>`).join('')}</div>
    <h3>Colour</h3><div class="pt-sw">${PAIRS.map((p, i) => `<button data-paint="pair:${i}" class="${i === at ? 'on' : ''}" style="--tc:${p[0]};--t2:${p[1]}" title="${PAIR_SAYS[i]}" aria-label="${PAIR_SAYS[i]}" aria-pressed="${i === at}"></button>`).join('')}<label class="${at < 0 ? 'on' : ''}" title="Any colour"><input type="color" id="paintany" value="${T.c.toLowerCase()}" aria-label="Any colour"></label></div>
    <h3>Shape of the light</h3>${pick('fl', LIGHT_SHAPES, T.fl)}<h3>Movement</h3>${pick('sp', LIGHT_MOVES, T.sp)}
    <div role="status">${advice.length ? `<p class="pt-say">${advice.join(' ')}</p>` : ''}</div>
    <footer><button class="btn q" data-paint="reset" ${sameLook(lookOf(T), LOOK0.get(T.k)) ? 'disabled' : ''} title="Back to the colours ${E(T.n)} started with">Reset</button><span></span><button class="btn q" data-paint="cancel">Cancel</button><button class="btn" data-paint="save" ${changed ? '' : 'disabled'}>Save for everyone</button></footer>`;
}
// Draws the panel again, and puts the keyboard back on the same button
function paintDraw() { const el = document.getElementById('paint'), on = el && el.contains(document.activeElement) && document.activeElement.dataset.paint; if (!el) return; el.innerHTML = paintPanel(); if (on) (el.querySelector(`[data-paint="${on}"]:not(:disabled)`) || el.querySelector('.pt-teams .on')).focus({ preventScroll: true }); }
// The page behind is drawn again in the new colours. Called after every change
const paintShow = () => { paintDraw(); quietDraw(); };
// The team's page opens behind the panel, when it's one they can see. The light changes either way (lightMood in shared/light.js)
function paintTeam(k) { PAINT.k = k; if (ME.areas.includes(k) && !(S.view === 'team' && S.team === k && !S.cust && !S.set)) { PAINT.at = k; go(() => { S.home = false; S.view = 'team'; S.team = k; S.tt = null; S.cust = null; S.set = null; }); } else setLight(); paintDraw(); }
function openPaint() {
  if (PAINT || !canPaint()) return; const k = S.view === 'team' ? S.team : ME.areas.includes(ME.home) ? ME.home : TEAMS[0].k;
  PAINT = { k, was: new Map(TEAMS.map((T) => [T.k, lookOf(T)])), at: S.team }; document.body.classList.add('painting');
  const el = document.createElement('aside'); el.id = 'paint'; el.setAttribute('role', 'dialog'); el.setAttribute('aria-label', 'Team colours'); el.innerHTML = paintPanel(); document.body.appendChild(el);
  paintTeam(k); quietDraw(); el.querySelector('.pt-teams .on').focus({ preventScroll: true }); if (!calm()) el.animate([{ transform: 'translateX(40px)', opacity: 0 }, { transform: 'none', opacity: 1 }], { duration: 320, easing: EASE });
}
// save: keep the changes, for everyone. Otherwise every team goes back to how it was
function closePaint(save) {
  if (!PAINT) return; const { was } = PAINT, changed = TEAMS.filter((T) => !sameLook(lookOf(T), was.get(T.k))); PAINT = null; document.getElementById('paint')?.remove(); document.body.classList.remove('painting');
  if (save) changed.forEach((T) => { const v = sameLook(lookOf(T), LOOK0.get(T.k)) ? null : lookOf(T); if (v) LOOKS[T.k] = v; else delete LOOKS[T.k]; keep('looks', T.k, v); });
  else changed.forEach((T) => Object.assign(T, was.get(T.k)));
  if (S.in) { quietDraw(); root.querySelector('[data-paint="open"]')?.focus({ preventScroll: true }); if (save && changed.length) saved('Team colours saved for everyone'); }
}
// Went to another team's page while it's open: change that team instead. Called after every draw (after in start.js)
function paintFollow() { if (PAINT && S.view === 'team' && S.team !== PAINT.at) { PAINT.at = S.team; PAINT.k = S.team; paintDraw(); } }

document.addEventListener('click', (e) => {
  const b = e.target.closest('[data-paint]'); if (!b) return; const [what, x] = b.dataset.paint.split(':'); if (what === 'open') { if (PAINT) closePaint(); else openPaint(); return; } if (!PAINT) return; const T = teamOf(PAINT.k);
  if (what === 'save' || what === 'cancel') { closePaint(what === 'save'); return; }
  if (what === 'team') { paintTeam(x); return; }
  if (what === 'pair') [T.c, T.c2] = PAIRS[+x]; else if (what === 'reset') Object.assign(T, LOOK0.get(T.k)); else T[what] = +x;
  paintShow(); if (what !== 'sp') lightRipple(innerWidth * .6, innerHeight * .3);
});
// Any colour. SPEED: while they're still dragging only the light and the menu change, and the page is drawn again when they let go
document.addEventListener('input', (e) => { if (e.target.id !== 'paintany' || !PAINT) return; const T = teamOf(PAINT.k); T.c = e.target.value; T.c2 = lookTurn(T.c); setLight(); root.querySelectorAll('.teampage, .subnav').forEach((x) => x.style.setProperty('--tc', T.c)); root.querySelector('.tnav.open .tdot')?.style.setProperty('--c', T.c); });
document.addEventListener('change', (e) => { if (e.target.id === 'paintany' && PAINT) paintShow(); });
// Escape is the same as Cancel, unless something else is open on top of it
document.addEventListener('keydown', (e) => { if (e.key === 'Escape' && PAINT && !document.querySelector('#askwrap, #peek, #raisewrap, #pmodal, #ideawrap, #packview, #present, .openup, .look, details.plat-switch[open]')) { e.stopImmediatePropagation(); closePaint(); } });
