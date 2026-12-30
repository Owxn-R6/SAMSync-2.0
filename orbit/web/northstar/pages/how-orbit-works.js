// How ORBIT works: everything we use goes into one place, and every team gets what it needs
/* ============================================================ HOW ORBIT WORKS (26 Dec 2026, from the mock-up Rob chose): three sources, ORBIT, six teams.
   Point at a team and the heading says what it gets. Click it and it opens. The line under the picture says which systems ORBIT really reads today, so nobody is told more than is true */
// Softcat's own systems; every other source is a platform SAM Technical implements for customers
const P_OWN = ['snow', 'samsync'];
// [key, name, what ORBIT gets from it, colour, 1 = not built yet]. Change the 1 to nothing when a source's connector is built
const P_SRC = [
  ['atlas', 'Snow Atlas', 'Check-ins, connectors, agents', '#3aa0ff'],
  ['slm', 'Snow License Manager', 'SLM / SPE customers', '#8f9bff', 1],
  ['fxone', 'Flexera One', 'The wider Flexera platform', '#ff6f5e', 1],
  ['itv', 'IT Visibility', 'Hardware and software', '#ffa347', 1],
  ['cco', 'Flexera CCO', 'Cloud costs', '#f2d230', 1],
  ['xensam', 'Xensam', 'Software and licences', '#F0569A', 1],
  ['aternity', 'Riverbed Aternity', 'Devices, apps and DEX', '#20c4b5', 1],
  ['zluri', 'Zluri', 'SaaS applications', '#c58bff', 1],
  ['snow', 'ServiceNow', 'Customer cases', '#62d84e'],
  ['samsync', 'Sync', 'Projects, sign-off and cases', '#A06BFF'],
];
// What has really come across from a connected source so far: [how many, of what]. Shown beside its name once there's something to count
const P_NOW = { atlas: () => [allCust().filter(scored).length, 'customer'], snow: () => [snCases().length, 'open case'], samsync: () => [BESIDE_SAMSYNC ? allCust().length : 0, 'customer'] };
const pNow = (k) => { const [n, w] = P_NOW[k] ? P_NOW[k]() : [0]; return n ? `<span class="now"><b>${n.toLocaleString('en-GB')}</b><small>${w}${n === 1 ? '' : 's'}</small></span>` : ''; };
// The three boxes on the left: [key, name, what's in it, colour, the sources it stands for]
const P_FROM = [['plat', 'The platforms', 'Snow, Flexera, Xensam and Aternity', '#3aa0ff', P_SRC.map((s) => s[0]).filter((k) => !P_OWN.includes(k))], ['snow', 'ServiceNow', "Every customer's cases", '#62d84e', ['snow']], ['samsync', 'Sync', 'Customers, projects and renewals', '#A06BFF', ['samsync']]];
const P_SAYS = 'Everything we use.<br>One place. Every team.';
const P_GLOW = '<i class="gl" aria-hidden="true"></i>';   // lights up when a light gets there
const pList = (l) => (l.length < 2 ? l.join('') : `${l.slice(0, -1).join(', ')} and ${l[l.length - 1]}`);
function platform() {
  const live = P_SRC.filter((s) => !s[4]).map((s) => s[1]), soon = P_SRC.filter((s) => s[4]).map((s) => s[1]);
  return `<h1 class="display flowh reveal" id="flowh">${P_SAYS}</h1>
    <div class="flow reveal" style="--i:1" id="flow"><svg class="wires" id="wires" aria-hidden="true"></svg><div class="lights" id="lights" aria-hidden="true"></div>
      <div class="fcol">${P_FROM.map(([k, n, what, c, keys]) => `<div class="fbox" style="--tc:${c}" data-from="${k}">${P_GLOW}<b>${n}</b><small>${what}</small>${keys.map(pNow).join('')}</div>`).join('')}</div>
      <div class="fcore" id="fcore">${wm(true)}<p><span>Reads it</span><span>Joins it up</span><span>Tells you</span></p></div>
      <div class="fcol">${TEAMS.map((T) => (ME.areas.includes(T.k) ? `<button class="fbox to" style="--tc:${T.c}" data-to="${T.k}" data-team-go="${T.k}" aria-label="${menuName(T)} ${T.how.says}">${P_GLOW}<i class="fdot"></i><b>${menuName(T)}</b></button>` : `<div class="fbox to off" style="--tc:${T.c}" data-to="${T.k}">${P_GLOW}<i class="fdot"></i><span><b>${menuName(T)}</b><small>Not in your access</small></span></div>`)).join('')}</div></div>
    <p class="flown reveal" style="--i:2"><b>Reading now</b> ${pList(live)}${soon.length ? `<i></i><b>Coming</b> ${pList(soon)}` : ''}</p>`;
}

/* ============================================================ THE FLOW: lights that run along the lines for as long as the page is open
   A box sends lights once ORBIT really reads something in it, and a team gets them once something that feeds it is read. Until then its line is dashed and still.
   SPEED: only transform and opacity move, so the graphics chip does it all and a laptop hardly notices. Browsers stop it by themselves when ORBIT is hidden.
   The Still button in the menu stops it too. So does having no graphics chip, because then there is no Still button to stop it with. */
const FLOW_MS = 4200;   // how long a light takes along its line. To make everything calmer or busier, change this
const FLOW_N = { from: 6, to: 4 };   // how many lights are on each line at once, on the left and on the right
// Every light: { side, k the box it goes from or to, at when it leaves, in milliseconds from the start of a turn }. A little uneven, the same way every time, so they don't march in step
function flowPlan(from, teams, srcs) {
  const live = srcs.filter((s) => !s[4]).map((s) => s[0]), some = (keys) => keys.some((k) => live.includes(k)), out = [];
  const add = (side, k, i) => { const n = FLOW_N[side], gap = FLOW_MS / n; for (let j = 0; j < n; j++) out.push({ side, k, at: Math.round(j * gap + ((i * 5 + j * 3) % 7) * gap * 0.09) }); };
  from.forEach((f, i) => some(f[4]) && add('from', f[0], i)); teams.forEach((T, i) => some(T.how.feeds) && add('to', T.k, i)); return out;
}
const TAIL = 20;   // how long a light's tail is. KEEP IN STEP: .flit in styles/18-how-orbit-works-loop.css
// A line, turned into the steps a light takes along it: where it is, which way it points, and fading in and out at the ends
function flowSteps(d, ms) {
  const p = document.createElementNS('http://www.w3.org/2000/svg', 'path'); p.setAttribute('d', d);
  const long = p.getTotalLength(), n = Math.max(12, Math.min(180, Math.ceil(long / 9))), out = []; let turn = 0;
  for (let i = 0; i <= n; i++) {
    const at = (long * i) / n, a = p.getPointAtLength(at), from = p.getPointAtLength(Math.max(0, at - TAIL)), to = at < 2 ? p.getPointAtLength(2) : a; let deg = (Math.atan2(to.y - from.y, to.x - from.x) * 180) / Math.PI;   // pointing away from where its tail is, so the tail lies along the bends
    while (deg - turn > 180) deg -= 360; while (deg - turn < -180) deg += 360; turn = deg;   // the short way round a corner
    out.push({ offset: ((ms / FLOW_MS) * i) / n, opacity: Math.min(1, (at / long) * 9, ((long - at) / long) * 14), transform: `translate(${a.x.toFixed(1)}px, ${a.y.toFixed(1)}px) rotate(${deg.toFixed(1)}deg)` });
  }
  return ms < FLOW_MS ? [...out, { ...out[n], offset: 1 }] : out;
}
let FLOWING = [], flowFrom = 0;   // every light and glow that's running, and when they began, so a page that refreshes itself carries on from where it was
// Never on a PC without a graphics chip (lightSoft), even after play: dozens of lights would load the processor (#430)
const flowStill = () => !lightGL || lightSoft || lightStill(), flowStop = () => { FLOWING.forEach((a) => a.cancel()); FLOWING = []; };
// Starts every light. ways: the lines they follow (drawFlows works them out)
function flowRun(flow, ways) {
  const box = document.getElementById('lights'); flowStop(); box.textContent = ''; if (flowStill()) return;
  const loop = (el, steps, at) => { const a = el.animate(steps, { duration: FLOW_MS, delay: at, iterations: Infinity, fill: 'backwards' }); a.startTime = flowFrom; FLOWING.push(a); }, done = {}, lit = new Set();
  flowPlan(P_FROM, TEAMS, P_SRC).forEach((x) => {
    const id = `${x.side}-${x.k}`, end = flow.querySelector(`[data-${x.side}="${x.k}"]`), el = document.createElement('i'); el.className = 'flit'; el.style.setProperty('--c', end.style.getPropertyValue('--tc')); el.dataset.w = id; box.append(el);
    loop(el, (done[id] = done[id] || flowSteps(ways[id], FLOW_MS)), x.at);
    // Each box glows once a turn: a source as its first light leaves, and a team as its first one lands
    if (!lit.has(id)) { lit.add(id); loop(end.querySelector('.gl'), [{ opacity: 0 }, { opacity: 1, offset: 0.05 }, { opacity: 0, offset: 0.3 }, { opacity: 0 }], x.at + (x.side === 'to' ? FLOW_MS * 0.95 : 0)); }
  });
}
// Draws the lines between the boxes, and sets the lights going along them. They're measured from where the boxes really are, so it runs again whenever the window changes size
function drawFlows() {
  const flow = document.getElementById('flow'); if (!flow) { flowStop(); return; }
  // offsetLeft and the rest, not getBoundingClientRect, so it's right even while the page is still gliding in
  const svg = document.getElementById('wires'), at = (el) => { const l = el.offsetLeft, h = el.offsetHeight; return { l, r: l + el.offsetWidth, x: l + el.offsetWidth / 2, t: el.offsetTop, b: el.offsetTop + h, y: el.offsetTop + h / 2 }; };
  const first = !flow.dataset.wired, core = at(document.getElementById('fcore')), lit = new Set(flowPlan(P_FROM, TEAMS, P_SRC).map((x) => `${x.side}-${x.k}`)), ways = {}; let moved = first;
  // One that's there already is moved, not drawn again. gap: how far apart they are where they meet ORBIT
  // On a phone the picture runs down the screen: the sources above ORBIT, the teams in two columns under it, and their lines down the middle and out to each side (33-phone.css)
  const tall = PHONE.matches && innerWidth <= 760, down = (side, b, i, n) => { const x = core.x + (i - (n - 1) / 2) * (side === 'from' ? 44 : 5); if (side === 'from') { const k = (core.t - b.b) * 0.55; return `M${b.x},${b.b} C${b.x},${b.b + k} ${x},${core.t - k} ${x},${core.t}`; }
    const to = b.x < core.x ? b.r : b.l, turn = Math.min(26, b.y - core.b); return `M${x},${core.b} L${x},${b.y - turn} Q${x},${b.y} ${to},${b.y}`; };
  const lines = (side, gap) => { const l = [...flow.querySelectorAll(`[data-${side}]`)]; l.forEach((el, i) => {
    const b = at(el), id = `${side}-${el.dataset[side]}`, y = core.y + (i - (l.length - 1) / 2) * gap, [x0, y0, x1, y1] = side === 'from' ? [b.r, b.y, core.l, y] : [core.r, y, b.l, b.y], k = (x1 - x0) * 0.55, d = tall ? down(side, b, i, l.length) : `M${x0},${y0} C${x0 + k},${y0} ${x1 - k},${y1} ${x1},${y1}`; ways[id] = d;
    let p = svg.querySelector(`[data-w="${id}"]`);
    if (!p) { p = document.createElementNS('http://www.w3.org/2000/svg', 'path'); p.setAttribute('class', `wire ${lit.has(id) ? '' : 'soon'}`); if (lit.has(id)) p.setAttribute('pathLength', 1); p.style.cssText = `--c:${el.style.getPropertyValue('--tc')};--wait:${(side === 'from' ? 80 : 420) + i * 50}ms`; p.dataset.w = id; svg.append(p); }
    if (p.getAttribute('d') !== d) { p.setAttribute('d', d); moved = true; } }); };
  lines('from', 38); lines('to', 26);
  // A page that has just been opened starts its lights once the lines are in. One that's only refreshed itself carries on
  if (first && !flow.closest('.still')) flowFrom = (document.timeline.currentTime || 0) + 650;
  const still = String(flowStill()); if (moved || flow.dataset.stopped !== still) { flow.dataset.stopped = still; flowRun(flow, ways); }
  if (!first) return; flow.dataset.wired = 1;
  // Pointing at a team, or moving to it with the keyboard, says what it gets and follows its line. Set up once for each drawing, or every resize would add another copy
  let on = null; const h = document.getElementById('flowh'), team = (el) => { const b = el && el.closest && el.closest('[data-to]'); return b && flow.contains(b) ? b : null; };
  const show = (b) => {
    const k = b ? b.dataset.to : null; if (k === on) return; on = k; const T = k && teamOf(k);
    h.innerHTML = T ? `${menuName(T)}<br><span>${T.how.says}.</span>` : P_SAYS; flow.classList.toggle('dim', !!T); setLight(T ? { ...lightMood(), a: T.c, b: T.c2 } : undefined);
    flow.querySelectorAll('[data-to]').forEach((x) => x.classList.toggle('on', x === b)); flow.querySelectorAll('.wire, .flit').forEach((x) => x.classList.toggle('live', !!T && (x.dataset.w === `to-${k}` || x.dataset.w.startsWith('from-'))));
    if (!calm()) h.animate([{ opacity: 0, transform: 'translateY(10px)' }, { opacity: 1, transform: 'none' }], { duration: 300, easing: EASE });
  };
  // Between two teams the heading stays on the last one, so it doesn't flash back in the gaps. Leaving the teams puts it back
  flow.addEventListener('mouseover', (e) => { const b = team(e.target); if (b) show(b); else if (!e.target.closest('.fcol:last-child')) show(null); }); flow.addEventListener('mouseleave', () => show(null));
  flow.addEventListener('focusin', (e) => { const b = team(e.target); if (b && b.matches(':focus-visible')) show(b); }); flow.addEventListener('focusout', () => show(null));
}
addEventListener('resize', () => drawFlows());
document.addEventListener('click', (e) => { if (e.target.closest('[data-light-set]')) drawFlows(); });   // Still, or moving again (light.js has already taken the choice)
