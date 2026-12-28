// The soft moving light behind every page, drawn on the graphics chip. The glass panels that sit on it are in styles/24-new-look.css
/* ============================================================ THE LIGHT (22 Dec 2026)
   One sheet of light behind the whole of ORBIT. Its colour means something:
     ORBIT's pink and purple     Home, Customers and anything that isn't about one team
     a team's two colours        that team's pages: c: and c2: in its team.js, unless an admin has changed them (pages/team-colours.js)
     green, amber or red         a customer's page, by their technical health, or by the score they'd have with the jobs that are ticked
   Pointing at a door on Home or Customers tints it before you click, and opening something sends a ripple out from where you clicked.
   SPEED: it's drawn at under half size, 30 times a second, then stretched. It's soft, so nobody can tell. It stops completely when ORBIT is hidden, when Present or a
   review pack covers it, when nobody has touched ORBIT for two minutes, and for anyone who picks Still in the menu.
   NO GRAPHICS CHIP: a browser with graphics acceleration switched off, or a remote desktop, still gets the light. It's drawn on the processor instead (lightSoft), smaller and less often,
   and it starts as one still picture: the play button beside Light and Dark sets it moving.
   Until 23 Dec 2026 they got a plain picture, and it looked as if the new look had never gone live. A PC that turns out to be slow is switched to Still by itself, which keeps the folds.
   Only a browser that can't draw at all gets the plain picture made by CSS (data-light="css"). If the graphics chip drops out, for example after sleep, the light comes back by itself. */

const LIGHT = { a: '#F06BC8', b: '#7a45ff' };   // ORBIT's own two colours
// What an admin can choose for a team. Shapes stretch the folds [across, down]. Moves are how fast they go. KEEP IN STEP: IsLook in OrbitStore.cs checks fl and sp are one of these, by number
const LIGHT_SHAPES = [['Folds', [1, 1]], ['Silk', [2.1, .5]], ['Waves', [.45, 1.9]], ['Drift', [.55, .6]]], LIGHT_MOVES = [['Still', 0], ['Calm', 1], ['Lively', 3]];
const LIGHT_HEALTH = { g: ['#1fc47a', '#0b8f8f'], a: ['#f7a823', '#e0603a'], r: ['#f4434f', '#a3239b'] };
// The picture: a slow, folded surface lit from the top left. a and b are the two colours, k how strong it is, lit 0 for Dark and 1 for Light, sh which way the folds run, fr how stretched they are,
// w and at the ripple and where it starts. The last line of the mask keeps the left side calm, because that's where the words are
const LIGHT_FS = `precision highp float; uniform vec2 R, fr; uniform float t, k, lit, sh; uniform vec3 a, b, w; uniform vec2 at;
float H(vec2 p){ float c=cos(sh), s=sin(sh); p=mat2(c,-s,s,c)*p*fr; vec2 q=p; q.x+=.42*sin(q.y*1.25+t*.13+sh*3.); q.y+=.30*sin(q.x*1.6-t*.10+sh*5.); q.x+=.17*sin(q.y*2.7+t*.08);
 float h=sin(q.x*2.3+q.y*1.1+1.3*sin(q.y*.9+t*.07)); h+=.42*sin(q.x*4.4-q.y*2.1+t*.09); h+=.12*sin(q.x*9.+q.y*3.-t*.12); return h; }
void main(){ vec2 u=gl_FragCoord.xy/R, p=(u-.5)*vec2(R.x/R.y,1.)*2.; vec2 c=(at-.5)*vec2(R.x/R.y,1.)*2.; float d=length(p-c), wave=w.x*exp(-pow((d-w.y)*3.2,2.)); p+=normalize(p-c+.0001)*wave*.16;
 float e=.012, h=H(p); vec2 g=vec2(H(p+vec2(e,0.))-h, H(p+vec2(0.,e))-h)/e; vec3 n=normalize(vec3(-g*.42,1.)), l=normalize(vec3(-.45,.75,.55)); float df=max(dot(n,l),0.), sp=pow(max(dot(reflect(-l,n),vec3(0.,0.,1.)),0.),22.), rim=pow(1.-n.z,1.6);
 vec3 dk=mix(b*.16,mix(b,a,smoothstep(.25,.9,df)),smoothstep(.08,.8,df))+rim*b*.32+sp*mix(a,vec3(1.),.55)*.75;
 float m=smoothstep(1.12,.08,length((u-vec2(.92,.90))*vec2(1.10,1.02)))+wave*.42; m*=mix(.42,1.,smoothstep(.30,.86,u.x)); float gr=fract(sin(dot(gl_FragCoord.xy,vec2(12.9898,78.233)))*43758.5453)/255.;
 vec3 base=vec3(.043,.039,.063); vec3 D=base+dk*m*k; vec3 paper=vec3(.945,.937,.968), LT=mix(paper,mix(vec3(1.),mix(b,a,df),.62-.42*df)+sp*.25,clamp(m*k*1.05,0.,1.)); gl_FragColor=vec4(mix(D,LT,lit)+gr,1.); }`;

const lightRGB = (h) => [1, 3, 5].map((i) => parseInt(h.slice(i, i + 2), 16) / 255), isHex = (h) => /^#[0-9a-f]{6}$/i.test(h || '');
// LN: the light as it is. LG: what it's easing towards. LW: the ripple, t seconds old. mv: how fast it moves
const LN = { a: lightRGB(LIGHT.a), b: lightRGB(LIGHT.b), k: .95, lit: 0, sh: .5, fr: [1, 1], mv: 1 }, LG = { a: LN.a, b: LN.b, k: LN.k, sh: LN.sh, fr: LN.fr, mv: 1 }, LW = { t: 9, x: .5, y: .5 };
let lightGL = null, lightCV = null, lightSoft = false, lightBacks = 0, lightFrom = 0, lightU = {}, lightOn = false, lightLast = 0, lightClock = 20, lightUsed = Date.now();

/* ---------- moving or still ---------- */
// The choice in the menu, kept on this PC like Light and Dark. 'move' or 'still'. Empty: ORBIT decides
let lightPref = localStorage.getItem('orbit-light') || '';
// Found to be slow on this PC, and when. Forgotten after two weeks, in case it was only having a bad day
const LIGHT_SLOW = 'orbit-light-slow', lightSlow = () => Date.now() - (+localStorage.getItem(LIGHT_SLOW) || 0) < 12096e5;
// A PC drawing it on the processor (lightSoft: no graphics chip, a remote desktop) starts still, one picture, until someone presses play
const lightStill = () => lightPref === 'still' || (!lightPref && (lightSoft || lightSlow())) || matchMedia('(prefers-reduced-motion: reduce)').matches;
// The button beside Light, Dark and Auto (shell in menu.js). There's nothing to choose when there's no moving light, or Windows already says less movement
const lightBtn = () => (!lightGL || matchMedia('(prefers-reduced-motion: reduce)').matches ? '' : `<button class="lightb" data-light-set="${lightStill() ? 'move' : 'still'}" title="${lightStill() ? 'Let the background move' : 'Keep the background still'}" aria-label="${lightStill() ? 'Let the background move' : 'Keep the background still'}">${ic(lightStill() ? 'play' : 'pause')}</button>`);
document.addEventListener('click', (e) => { const b = e.target.closest('[data-light-set]'); if (!b) return;
  lightPref = b.dataset.lightSet; localStorage.setItem('orbit-light', lightPref); b.outerHTML = lightBtn(); document.querySelector('.lightb')?.focus(); lightWake(); });

/* ---------- drawing it ---------- */
// How big it's drawn, as a share of the window, and the wait before the next picture in thousandths of a second: [on the graphics chip, on the processor]
const LIGHT_SIZE = [.45, .2], LIGHT_WAIT = [26, 60];
function lightStart() {
  const doc = document.documentElement, cv = document.createElement('canvas'); cv.id = 'light'; cv.setAttribute('aria-hidden', 'true');
  // Ask for the graphics chip first. With failIfMajorPerformanceCaveat the browser says no if it would have to use the processor, so then it's asked again without, and drawn the lighter way
  const how = { antialias: false, alpha: false, depth: false, stencil: false, powerPreference: 'low-power' }; let gl = cv.getContext('webgl', { ...how, failIfMajorPerformanceCaveat: true }); lightSoft = !gl; if (lightSoft) gl = cv.getContext('webgl', how);
  const make = (kind, code) => { const s = gl.createShader(kind); gl.shaderSource(s, code); gl.compileShader(s); return s; };
  const P = gl && gl.createProgram();
  if (P) { gl.attachShader(P, make(gl.VERTEX_SHADER, 'attribute vec2 p; void main(){ gl_Position=vec4(p,0.,1.); }')); gl.attachShader(P, make(gl.FRAGMENT_SHADER, LIGHT_FS)); gl.linkProgram(P); }
  if (!P || !gl.getProgramParameter(P, gl.LINK_STATUS)) { doc.dataset.light = 'css'; return; }
  gl.useProgram(P); gl.bindBuffer(gl.ARRAY_BUFFER, gl.createBuffer()); gl.bufferData(gl.ARRAY_BUFFER, new Float32Array([-1, -1, 3, -1, -1, 3]), gl.STATIC_DRAW);   // one triangle bigger than the screen
  const p = gl.getAttribLocation(P, 'p'); gl.enableVertexAttribArray(p); gl.vertexAttribPointer(p, 2, gl.FLOAT, false, 0, 0);
  ['R', 'fr', 't', 'k', 'lit', 'sh', 'a', 'b', 'w', 'at'].forEach((n) => { lightU[n] = gl.getUniformLocation(P, n); });
  // The graphics chip can be taken away, for example after sleep or a driver update. The CSS picture takes over until the light is back
  cv.addEventListener('webglcontextlost', () => { lightGL = null; cv.remove(); doc.dataset.light = 'css'; document.querySelector('.lightb')?.remove(); lightBacks = Date.now() - lightFrom > 6e5 ? 1 : lightBacks + 1; if (lightBacks < 6) setTimeout(lightBack, 1500); });
  lightGL = gl; lightCV = cv; lightFrom = Date.now(); (document.body.matches('.td-on') && document.getElementById('present') || document.body).prepend(cv); doc.dataset.light = 'on'; lightFit();
}
// Tries again after it was taken away. Five times, so a graphics chip that keeps failing is left alone, and the count starts again once the light has lasted ten minutes. On Team Day it goes back behind the slides (tdLight in team-day.js)
function lightBack() { if (lightGL) return; lightStart(); if (!lightGL) return; if (!document.querySelector('.lightb')) document.querySelector('.theme')?.insertAdjacentHTML('beforeend', lightBtn()); setLight(); }
function lightFit() { if (!lightGL) return; const size = LIGHT_SIZE[+lightSoft]; lightCV.width = Math.max(1, Math.round(innerWidth * size)); lightCV.height = Math.max(1, Math.round(innerHeight * size)); lightGL.viewport(0, 0, lightCV.width, lightCV.height); }
// Is there anybody to see it? The sign-in page has it too, but not the blank page before it (S.wait). A review pack and workshop mode cover the whole screen, but Present and Team Day have the light behind them (tdLight in team-day.js)
const lightSeen = () => !!lightGL && !S.wait && !document.hidden && (!document.body.matches('.pr-open, .pack-open') || document.body.matches('.td-on'));
// Starts it again after anything that stopped it. Safe to call as often as you like
function lightWake() { lightUsed = Date.now(); if (lightOn || !lightSeen()) return; lightOn = true; lightLast = 0; requestAnimationFrame(lightDraw); }
function lightDraw(ms) {
  if (!lightSeen()) { lightOn = false; return; }
  const still = lightStill(), dt = lightLast ? Math.min(.1, (ms - lightLast) / 1000) : .033, e = still ? 1 : 1 - Math.pow(.02, dt); lightLast = ms;
  for (const n of ['a', 'b', 'fr']) LN[n] = LN[n].map((v, i) => v + (LG[n][i] - v) * e);
  LN.k += (LG.k - LN.k) * e; LN.mv += (LG.mv - LN.mv) * e; LN.sh += (LG.sh - LN.sh) * e * (still ? 1 : .6);
  LN.lit = document.documentElement.dataset.theme === 'light' ? 1 : 0;   // straight away, or the words would sit on the wrong colour for a moment
  if (!still) lightClock += dt * 1.5 * LN.mv; LW.t += dt;
  const gl = lightGL, U = lightU;
  gl.uniform2f(U.R, lightCV.width, lightCV.height); gl.uniform1f(U.t, lightClock); gl.uniform1f(U.k, LN.k); gl.uniform1f(U.lit, LN.lit); gl.uniform1f(U.sh, LN.sh); gl.uniform2fv(U.fr, LN.fr); gl.uniform3fv(U.a, LN.a); gl.uniform3fv(U.b, LN.b);
  gl.uniform3f(U.w, still ? 0 : Math.max(0, 1 - LW.t / 1.5), LW.t * 1.9, 0); gl.uniform2f(U.at, LW.x, 1 - LW.y); gl.drawArrays(gl.TRIANGLES, 0, 3);
  // Still, nobody here, or a team set to Still that has finished changing: that was the last picture until something changes
  const rests = !LG.mv && LW.t > 1.6 && Math.abs(LN.mv) + Math.abs(LG.sh - LN.sh) + Math.abs(LG.k - LN.k) + ['a', 'b', 'fr'].reduce((s, n) => s + LN[n].reduce((x, v, i) => x + Math.abs(LG[n][i] - v), 0), 0) < .01;
  if (still || rests || Date.now() - lightUsed > 12e4) { lightOn = false; return; }
  setTimeout(() => requestAnimationFrame(lightDraw), LIGHT_WAIT[+lightSoft]);
}

/* ---------- its colour ---------- */
// The two colours for the place on screen, how strong (softer away from Home, where there are small words over it), the way the folds run, so every team has its own, and their shape and speed.
// While an admin is choosing Team colours it's the team they're choosing for, wherever they are
function lightMood() {
  if (document.body.matches('.td-on')) return tdMood();
  if (!S.in) return { a: LIGHT.a, b: LIGHT.b, k: .72, sh: .5, fr: LIGHT_SHAPES[0][1], mv: LIGHT_MOVES[1][1] };   // signing in: ORBIT's own colours, a little softer than Home
  const c = find(S.set || S.cust || ''), band = c && scored(c) && custBand(c), T = PAINT ? teamOf(PAINT.k) : S.view === 'team' ? teamOf(S.team) : null;
  const own = !band && !c && T, [a, b] = band ? LIGHT_HEALTH[band] : own ? [T.c, T.c2] : [LIGHT.a, LIGHT.b];
  return { a, b, k: S.view === 'brief' && !c ? .95 : .44, sh: band ? 1.1 : own ? .5 + TEAMS.indexOf(T) * .28 : .5, fr: LIGHT_SHAPES[own ? T.fl : 0][1], mv: LIGHT_MOVES[own ? T.sp : 1][1] };
}
// Called after every draw (after in start.js), and by the doors below. Only eases towards the new colours, so it can be called at any time
function setLight(m = lightMood()) {
  LG.a = lightRGB(m.a); LG.b = lightRGB(m.b); LG.k = m.k; LG.sh = m.sh; LG.fr = m.fr; LG.mv = m.mv;
  if (S.in && !lightTested) { lightTested = true; setTimeout(() => lightTest(), 4000); }
  const st = document.documentElement.style; st.setProperty('--l1', m.a); st.setProperty('--l2', m.b); lightWake();
}
// The ripple when something opens, from where it was clicked
function lightRipple(x, y) { LW.t = 0; LW.x = x / innerWidth; LW.y = y / innerHeight; lightWake(); }

/* ---------- following the pointer ---------- */
// The edge of a panel lights up under the pointer. TO ADD A PANEL THAT LIGHTS UP: put its class here and in .lit in styles/24-new-look.css
const LIT = '.door, button.kpi';
let lightDoor = null, litAt = null;
document.addEventListener('pointermove', (e) => {
  lightWake(); const el = e.target.closest?.(LIT);
  // SPEED: at most once for each picture drawn, however fast the mouse is
  if (el && !litAt) { litAt = [el, e.clientX, e.clientY]; requestAnimationFrame(() => { const [p, x, y] = litAt, r = p.getBoundingClientRect(); litAt = null; p.style.setProperty('--mx', `${x - r.left}px`); p.style.setProperty('--my', `${y - r.top}px`); }); } else if (el) { litAt = [el, e.clientX, e.clientY]; }
  // A door tints the room before you've clicked it
  const d = S.in && !S.cust && !S.set && S.view === 'brief' && e.target.closest?.('.canvas .door') || null; if (d === lightDoor) return; lightDoor = d;
  const T = d && d.dataset.teamGo && teamOf(d.dataset.teamGo), tc = d && d.style.getPropertyValue('--tc').trim();
  setLight(T ? { ...lightMood(), a: T.c, b: T.c2 } : isHex(tc) ? { ...lightMood(), a: tc, b: LIGHT.b } : undefined);
}, { passive: true });
document.addEventListener('keydown', lightWake); document.addEventListener('visibilitychange', lightWake);
window.addEventListener('resize', () => { lightFit(); lightWake(); });

/* ---------- is this PC fast enough? ---------- */
// Counts how long the screen takes between pictures, twice, a few seconds after signing in. Slow means under 22 a second: a laptop saving its battery holds at 30, and a window behind
// another one drops to about 1, and neither of those is a slow PC. If it's slow both times ORBIT goes still by itself and says nothing: the page looks the same.
// The button in the menu brings the movement back, and ORBIT doesn't argue with it
let lightTested = false;
function lightTest(slowBefore) {
  if (!lightSeen() || lightStill() || lightPref) return; const gaps = []; let last = 0;
  const f = (ms) => { if (last) gaps.push(ms - last); last = ms; if (document.hidden) return; if (gaps.length < 60) { requestAnimationFrame(f); return; }
    const mid = gaps.sort((a, b) => a - b)[30], slow = mid > 45 && mid < 250; if (slow && slowBefore) { localStorage.setItem(LIGHT_SLOW, Date.now()); document.querySelector('.lightb')?.replaceWith(document.createRange().createContextualFragment(lightBtn())); } else if (slow) setTimeout(() => lightTest(true), 6000); };
  requestAnimationFrame(f);
}
lightStart();
