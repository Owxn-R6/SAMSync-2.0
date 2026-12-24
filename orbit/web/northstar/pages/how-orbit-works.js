// How ORBIT works: the picture of sources, engine and teams
/* ============================================================ HOW ORBIT WORKS: every source -> one engine -> every team */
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
  ['snow', 'ServiceNow', 'Customer cases', '#62d84e'],
  ['samsync', 'SAMSync', 'Projects, sign-off and cases', '#A06BFF'],
];
// What each team's boxes say is in that team's own team.js
const P_TEAM = TEAMS.map((T) => [T.k, T.n, T.how.line, T.how.feeds]);
// What each team does with it. It all feeds back into SAMSync (projects, steps, sign-off), where every team can see the stage. No timings here: how often ORBIT reads isn't decided yet
const P_NEXT = Object.fromEntries(TEAMS.map((T) => [T.k, T.how.does]));
// The engine's steps, in order: [name, what it does]
const P_STAGE = [['Connect', 'Signs in through each API'], ['Collect', 'Reads each API on a schedule'], ['Protect', 'Kept safe, keys encrypted'], ['Match', 'One record per customer'], ['Score', 'Health, engagement, DEX'], ['Flag', 'Shows each team what needs them']];
// What has really come across from a connected source so far: [how many, of what]. Shown beside its name once there's something to count
const P_NOW = { atlas: () => [allCust().filter(scored).length, 'customer'], snow: () => [snCases().length, 'open case'], samsync: () => [BESIDE_SAMSYNC ? allCust().length : 0, 'customer'] };
const pNow = (k) => { const [n, w] = P_NOW[k] ? P_NOW[k]() : [0]; return n ? `<span class="now"><b>${n.toLocaleString('en-GB')}</b><small>${w}${n === 1 ? '' : 's'}</small></span>` : ''; };
const P_GLOW = '<i class="gl" aria-hidden="true"></i>';   // lights up when a light gets there
function platform() {
  const tc = (k) => TEAMS.find((x) => x.k === k).c;
  return `<div class="ph reveal"><div><h1 class="display">How ORBIT works</h1><p>Every source feeds one engine, each team gets just what it needs, and their work feeds back into SAMSync. Point at any of them to follow it. Dashed means coming.</p></div></div>
    <div class="flowwrap reveal" style="--i:1"><div class="flow four" id="flow"><svg class="wires" id="wires" aria-hidden="true"><defs><linearGradient id="wireGrad" x1="0" x2="1"><stop offset="0" stop-color="#F06BC8"/><stop offset="1" stop-color="#A06BFF"/></linearGradient></defs></svg><div class="lights" id="lights" aria-hidden="true"></div>
      <div class="col" id="srccol"><h5>Platforms<small>implemented by SAM Technical</small></h5>${P_SRC.map((s) => `${s[0] === P_OWN[0] ? '<h5 class="own">Softcat systems</h5>' : ''}<div class="node ${s[4] ? 'soon' : ''}" style="--tc:${s[3]}" data-src="${s[0]}">${s[4] ? '' : P_GLOW}<span class="sw" style="background:${s[3]}"></span><div><b>${s[1]}</b><small>${s[2]}</small></div>${s[4] ? '' : pNow(s[0])}</div>`).join('')}</div>
      <div class="col"><h5>The engine</h5><div class="engine" id="engine">${P_GLOW}<div class="hd">${wm(true)}</div>${P_STAGE.map((s, i) => `<div class="stage">${P_GLOW}<span class="num">${i + 1}</span><div><b>${s[0]}</b><small>${s[1]}</small></div></div>`).join('')}</div></div>
      <div class="col"><h5>Teams<small>click to open</small></h5>${P_TEAM.map((t) => `<button class="node team" style="--tc:${tc(t[0])}" data-team="${t[0]}" data-team-go="${t[0]}">${P_GLOW}<span class="tdot" style="--c:${tc(t[0])}"></span><div><b>${t[1]}</b><small>${t[2]}</small></div></button>`).join('')}</div>
      <div class="col"><h5>What they do</h5>${P_TEAM.map((t) => `<div class="node out" style="--tc:${tc(t[0])}" data-out="${t[0]}">${P_GLOW}<div><b>${P_NEXT[t[0]][0]}</b><small>${P_NEXT[t[0]][1]}</small></div></div>`).join('')}</div>
      <div class="again" id="again">${P_GLOW}<b>Feeds back into SAMSync</b><small>project steps, sign-off and the stage each one is at</small></div>
    </div></div>
    <div class="equation reveal" style="--i:3"><div class="term"><b>What people use</b></div><span class="op">+</span><div class="term"><b>What they own</b></div><span class="op">+</span><div class="term"><b>What it costs</b></div><span class="op">=</span><div class="term"><b class="grad-text">The picture no single tool gives</b></div></div>`;
}

/* ============================================================ THE FLOW: lights that go all the way round, for as long as the page is open
   Each connected source sends a light into the engine, the engine's steps light up in turn, each team gets a light in its own colour and passes it on to what they do, and the last one goes
   round into SAMSync, just as SAMSync's next light leaves. A source that isn't built yet has a dashed line and no light, because nothing comes from it.
   SPEED: only transform and opacity move, so the graphics chip does it all and a laptop hardly notices. Browsers stop it by themselves when ORBIT is hidden.
   The Still button in the menu stops it too. So does having no graphics chip, because then there is no Still button to stop it with. */
const FLOW_MS = 3800;   // one light every this often on each line. To make everything calmer or busier, change this
const FLOW_IN = 1500, FLOW_STEP = 230, FLOW_OUT = 1900, FLOW_BACK = [1800, 3000], FLOW_GAP = 260, FLOW_FAN = 110;   // how long a light takes in, each step, out to what a team does, and back (the least and the most); and how far apart lights leave from the sources, and the teams
// When each light leaves (at) and how long it takes (ms), from the start of a turn. srcs and teams are lists like P_SRC and P_TEAM
function flowPlan(srcs, teams) {
  const live = srcs.filter((s) => !s[4]).map((s) => s[0]), out = FLOW_IN + P_STAGE.length * FLOW_STEP, fed = teams.filter((t) => t[3].some((k) => live.includes(k))).map((t) => t[0]);
  const plan = { src: live.map((k, i) => ({ k, at: i * FLOW_GAP, ms: FLOW_IN })), step: P_STAGE.map((s, i) => ({ k: i, at: FLOW_IN + i * FLOW_STEP })), team: fed.map((k, i) => ({ k, at: out + i * FLOW_FAN, ms: FLOW_OUT })), share: null, back: null };
  const tech = plan.team.find((t) => t.k === 'tech'); if (tech && fed.includes('cjt')) plan.share = { at: tech.at + FLOW_OUT * .5, ms: 1300 };
  // Round again: it lands as SAMSync's next light leaves, however many sources are connected by then
  const sam = plan.src.find((s) => s.k === 'samsync'), done = out + FLOW_OUT + fed.length * FLOW_FAN;
  if (sam && fed.length) { let gap = sam.at - done; while (gap < FLOW_BACK[0]) gap += FLOW_MS; const ms = Math.min(gap, FLOW_BACK[1]); plan.back = { at: done + gap - ms, ms }; }
  return plan;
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
let FLOWING = [], flowFrom = 0;   // every light and glow that's running, and when this turn of the picture began, so a page that refreshes itself carries on from where it was
// Never on a PC without a graphics chip (lightSoft), even after play: dozens of lights would load the processor (#430)
const flowStill = () => !lightGL || lightSoft || lightStill(), flowStop = () => { FLOWING.forEach((a) => a.cancel()); FLOWING = []; };
// Starts every light. ways: the lines they follow (drawFlows works them out)
function flowRun(flow, ways) {
  const box = document.getElementById('lights'), plan = flowPlan(P_SRC, P_TEAM); flowStop(); box.textContent = ''; if (flowStill()) return;
  const loop = (el, steps, at) => { const a = el.animate(steps, { duration: FLOW_MS, delay: at, iterations: Infinity, fill: 'backwards' }); a.startTime = flowFrom; FLOWING.push(a); };
  const light = (way, c, x, tag) => { const el = document.createElement('i'); el.className = 'flit'; el.style.setProperty('--c', c); Object.assign(el.dataset, tag); box.append(el); loop(el, flowSteps(way, x.ms), x.at); };
  const glow = (el, at, ms = 900) => loop(el.querySelector('.gl'), [{ opacity: 0 }, { opacity: 1, offset: 130 / FLOW_MS }, { opacity: 0, offset: (130 + ms) / FLOW_MS }, { opacity: 0 }], at), node = (k, v) => flow.querySelector(`[data-${k}="${v}"]`), teamC = (k) => node('team', k).style.getPropertyValue('--tc');
  plan.src.forEach((x) => { light(ways.src[x.k], node('src', x.k).style.getPropertyValue('--tc'), x, { s: x.k }); glow(node('src', x.k), x.at); });
  glow(flow.querySelector('#engine'), FLOW_IN - 130, FLOW_STEP * P_STAGE.length + 500); const steps = flow.querySelectorAll('.stage'); plan.step.forEach((x) => glow(steps[x.k], x.at, 700));
  plan.team.forEach((x) => { light(ways.team[x.k].d, teamC(x.k), x, { t: x.k }); glow(node('team', x.k), x.at + FLOW_OUT * ways.team[x.k].box); glow(node('out', x.k), x.at + FLOW_OUT - 130); });
  if (plan.share) light(ways.share, teamC('tech'), plan.share, { share: 1 });
  if (plan.back) { light(ways.back, '#F06BC8', plan.back, { loop: 1 }); glow(document.getElementById('again'), plan.back.at + plan.back.ms * .4); }
}
// Draws the lines between the boxes, and sets the lights going along them. They're measured from where the boxes really are, so it runs again whenever the window changes size
function drawFlows() {
  const flow = document.getElementById('flow'); if (!flow) { flowStop(); return; }
  // offsetLeft and the rest, not getBoundingClientRect, so it's right even while the page is still gliding in
  const svg = document.getElementById('wires'), at = (el) => { const l = el.offsetLeft, t = el.offsetTop, w = el.offsetWidth, h = el.offsetHeight; return { l, r: l + w, t, b: t + h, x: l + w / 2, y: t + h / 2 }; };
  const first = !flow.dataset.wired; let moved = first;
  // k is the line's own name: one that's there already is moved, not drawn again. wait: when it draws itself in, in milliseconds
  const mk = (k, d, cls, c, wait, data) => { let p = svg.querySelector(`[data-w="${k}"]`);
    if (!p) { p = document.createElementNS('http://www.w3.org/2000/svg', 'path'); p.setAttribute('class', `wire ${cls}`); if (!/soon|share/.test(cls)) p.setAttribute('pathLength', 1); p.style.cssText = `--c:${c};--wait:${wait}ms`; Object.assign(p.dataset, { w: k, ...data }); svg.appendChild(p); }
    if (p.getAttribute('d') !== d) { p.setAttribute('d', d); moved = true; } };
  const e = at(document.getElementById('engine')), team = (k) => at(flow.querySelector(`[data-team="${k}"]`)), bend = (a, b) => (b - a) * 0.55, ways = { src: {}, team: {} };
  // Each source joins the engine near the middle, so the lines fan in instead of crossing
  P_SRC.forEach(([key, , , c, soon], i) => { const s = at(flow.querySelector(`[data-src="${key}"]`)), ty = e.y + (s.y - e.y) * 0.25, k = bend(s.r, e.l); mk(`s-${key}`, ways.src[key] = `M${s.r},${s.y} C${s.r + k},${s.y} ${e.l - k},${ty} ${e.l},${ty}`, soon ? 'soon' : '', c, 80 + i * 30, { s: key }); });
  P_TEAM.forEach(([key], i) => { const t = team(key), o = at(flow.querySelector(`[data-out="${key}"]`)), fy = e.y + (t.y - e.y) * 0.25, k = bend(e.r, t.l), c = flow.querySelector(`[data-team="${key}"]`).style.getPropertyValue('--tc'), d = `M${e.r},${fy} C${e.r + k},${fy} ${t.l - k},${t.y} ${t.l},${t.y}`;
    mk(`t-${key}`, d, '', c, 480 + i * 40, { t: key }); mk(`o-${key}`, `M${t.r},${t.y} L${o.l},${o.y}`, '', c, 800 + i * 40, { t: key });
    // The light goes on behind the team's box and out the other side. box: how far along it is when it gets to the box
    const near = Math.hypot(t.l - e.r, t.y - fy) * 1.1; ways.team[key] = { d: `${d} L${o.l},${o.y}`, box: near / (near + o.l - t.l) }; });
  // Technical's health score goes into Customer Journey's report
  const a = team('tech'), b = team('cjt'), w = (at(flow.querySelector('[data-out="tech"]')).l - a.r) * 0.72;
  mk('share', ways.share = `M${a.r},${a.y + 16} C${a.r + w},${a.y + 30} ${a.r + w},${b.y - 30} ${b.r},${b.y - 16}`, 'share', 'var(--pink)', 1000, { share: 1 });
  // And round again: what the teams do feeds back into SAMSync, the last box on the left, which holds every project
  const outs = [...flow.querySelectorAll('[data-out]')].map(at), last = outs[outs.length - 1], src = at(flow.querySelector('#srccol .node:last-of-type')), y = at(document.getElementById('again')).y, r = 16;
  ways.back = `M${last.x},${last.b} L${last.x},${y - r} Q${last.x},${y} ${last.x - r},${y} L${src.x + r},${y} Q${src.x},${y} ${src.x},${y - r} L${src.x},${src.b + 3}`;
  mk('loop', `${ways.back} M${src.x - 5},${src.b + 9} L${src.x},${src.b + 3} L${src.x + 5},${src.b + 9}`, 'loop', 'var(--pink)', 900, { loop: 1 });
  // A page that has just been opened starts its lights once the lines are in. One that's only refreshed itself carries on
  if (first && !flow.closest('.still')) flowFrom = (document.timeline.currentTime || 0) + 750;
  const still = String(flowStill()); if (moved || flow.dataset.stopped !== still) { flow.dataset.stopped = still; flowRun(flow, ways); }
  // Pointing at a team lights up what feeds it, and pointing at a source shows who gets it. Set up once for each drawing, or every resize would add another copy
  if (first) {
    flow.dataset.wired = 1;
    const pick = (el) => { const n = el && el.closest && el.closest('[data-team],[data-out],[data-src]'); return n && flow.contains(n) ? n : null; };
    const show = (n) => { const s = n && n.dataset.src, k = n && (n.dataset.team || n.dataset.out), feeds = s ? [s] : (P_TEAM.find((x) => x[0] === k) || [])[3] || [], teams = s ? P_TEAM.filter((x) => x[3].includes(s)).map((x) => x[0]) : [k], mate = k === 'tech' ? 'cjt' : k === 'cjt' ? 'tech' : null;
      flow.classList.toggle('dim', !!n);
      flow.querySelectorAll('.node').forEach(({ classList, dataset: d }) => classList.toggle('hot', !!n && (teams.includes(d.team) || teams.includes(d.out) || (!!mate && d.team === mate) || d.src === 'samsync' || feeds.includes(d.src))));
      flow.querySelectorAll('.wire, .flit').forEach(({ classList, dataset: d }) => classList.toggle('live', !!n && (teams.includes(d.t) || feeds.includes(d.s) || !!d.loop || (!!d.share && !!mate)))); };
    flow.addEventListener('mouseover', (ev) => { const n = pick(ev.target); if (n) show(n); });
    flow.addEventListener('mouseout', (ev) => { if (!pick(ev.relatedTarget)) show(null); });
    flow.addEventListener('focusin', (ev) => { const n = pick(ev.target); if (n) show(n); });
    flow.addEventListener('focusout', () => show(null));
  }
}
addEventListener('resize', () => drawFlows());
document.addEventListener('click', (e) => { if (e.target.closest('[data-light-set]')) drawFlows(); });   // Still, or moving again (light.js has already taken the choice)
