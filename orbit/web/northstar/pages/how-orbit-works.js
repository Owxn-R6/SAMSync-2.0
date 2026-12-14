// How ORBIT works: the picture of sources, engine and teams
/* ============================================================ HOW ORBIT WORKS: every source -> one engine -> every team */
// Softcat's own systems; every other source is a platform SAM Technical implements for customers
const P_OWN = ['snow', 'samsync'];
// [key, name, what ORBIT gets from it, colour, 1 = not built yet]. Change the 1 to nothing when a source's connector is built
const P_SRC = [
  ['atlas', 'Snow Atlas', 'Check-ins, connectors, agents', '#3aa0ff'],
  ['slm', 'Snow License Manager', 'SLM / SPE customers', '#20c4b5', 1],
  ['fxone', 'Flexera One', 'The wider Flexera platform', '#ff6f5e', 1],
  ['itv', 'IT Visibility', 'Hardware and software', '#ffa347', 1],
  ['cco', 'Flexera CCO', 'Cloud costs', '#f2d230', 1],
  ['xensam', 'Xensam', 'Software and licences', '#F0569A', 1],
  ['aternity', 'Riverbed Aternity', 'Devices, apps and DEX', '#20c4b5', 1],
  ['snow', 'ServiceNow', 'Customer cases', '#62d84e'],
  ['samsync', 'SAMSync', 'Projects, sign-off and cases', '#A06BFF', 1],
];
// What each team's boxes say is in that team's own team.js
const P_TEAM = TEAMS.map((T) => [T.k, T.n, T.how.line, T.how.feeds]);
// What each team does with it. It all feeds back into SAMSync (projects, steps, sign-off), where every team can see the stage. No timings here: how often ORBIT reads isn't decided yet
const P_NEXT = Object.fromEntries(TEAMS.map((T) => [T.k, T.how.does]));
// The engine's steps, in order: [name, what it does]
const P_STAGE = [['Connect', 'Signs in through each API'], ['Collect', 'Reads each API on a schedule'], ['Protect', 'Kept safe, keys encrypted'], ['Match', 'One record per customer'], ['Score', 'Health, engagement, DEX'], ['Flag', 'Shows each team what needs them']];
function platform() {
  const tc = (k) => TEAMS.find((x) => x.k === k).c;
  return `<div class="ph reveal"><div><h1 class="display">How ORBIT works</h1><p>Every source feeds one engine, each team gets just what it needs, and their work feeds back into SAMSync. Point at a team to follow it through. Dashed means coming.</p></div></div>
    <div class="flowwrap reveal" style="--i:1"><div class="flow four" id="flow"><svg class="wires" id="wires"><defs><linearGradient id="wireGrad" x1="0" x2="1"><stop offset="0" stop-color="#F06BC8"/><stop offset="1" stop-color="#A06BFF"/></linearGradient></defs></svg>
      <div class="col" id="srccol"><h5>Platforms<small>implemented by SAM Technical</small></h5>${P_SRC.map((s) => `${s[0] === P_OWN[0] ? '<h5 class="own">Softcat systems</h5>' : ''}<div class="node ${s[4] ? 'soon' : ''}" data-src="${s[0]}"><span class="sw" style="background:${s[3]}"></span><div><b>${s[1]}</b><small>${s[2]}</small></div></div>`).join('')}</div>
      <div class="col"><h5>The engine</h5><div class="engine" id="engine"><div class="hd">${wm(true)}</div>${P_STAGE.map((s, i) => `<div class="stage"><span class="num">${i + 1}</span><div><b>${s[0]}</b><small>${s[1]}</small></div></div>`).join('')}</div></div>
      <div class="col"><h5>Teams<small>click to open</small></h5>${P_TEAM.map((t) => `<button class="node team" style="--tc:${tc(t[0])}" data-team="${t[0]}" data-team-go="${t[0]}"><span class="tdot" style="--c:${tc(t[0])}"></span><div><b>${t[1]}</b><small>${t[2]}</small></div></button>`).join('')}</div>
      <div class="col"><h5>What they do</h5>${P_TEAM.map((t) => `<div class="node out" style="--tc:${tc(t[0])}" data-out="${t[0]}"><div><b>${P_NEXT[t[0]][0]}</b><small>${P_NEXT[t[0]][1]}</small></div></div>`).join('')}</div>
      <div class="again" id="again"><b>Feeds back into SAMSync</b><small>project steps, sign-off and the stage each one is at</small></div>
    </div></div>
    <div class="equation reveal" style="--i:3"><div class="term"><b>What people use</b></div><span class="op">+</span><div class="term"><b>What they own</b></div><span class="op">+</span><div class="term"><b>What it costs</b></div><span class="op">=</span><div class="term"><b class="grad-text">The picture no single tool gives</b></div></div>`;
}
// Draws the lines between the boxes. They're measured from where the boxes really are, so it runs again whenever the window changes size
function drawFlows() {
  const flow = document.getElementById('flow'); if (!flow) return;
  const svg = document.getElementById('wires'), box = flow.getBoundingClientRect(), at = (el) => { const r = el.getBoundingClientRect(); return { l: r.left - box.left, r: r.right - box.left, t: r.top - box.top, b: r.bottom - box.top, x: r.left - box.left + r.width / 2, y: r.top - box.top + r.height / 2 }; };
  [...svg.querySelectorAll('path.wire')].forEach((p) => p.remove());
  const mk = (d, cls, data) => { const p = document.createElementNS('http://www.w3.org/2000/svg', 'path'); p.setAttribute('d', d); p.setAttribute('class', 'wire ' + cls); Object.entries(data).forEach(([k, v]) => p.dataset[k] = v); svg.appendChild(p); };
  const e = at(document.getElementById('engine')), team = (k) => at(flow.querySelector(`[data-team="${k}"]`)), bend = (a, b) => (b - a) * 0.55;
  // Each source joins the engine near the middle, so the lines fan in instead of crossing
  flow.querySelectorAll('[data-src]').forEach((n) => { const s = at(n), ty = e.y + (s.y - e.y) * 0.25, k = bend(s.r, e.l); mk(`M${s.r},${s.y} C${s.r + k},${s.y} ${e.l - k},${ty} ${e.l},${ty}`, '', { s: n.dataset.src }); });
  P_TEAM.forEach(([key]) => { const t = team(key), o = at(flow.querySelector(`[data-out="${key}"]`)), fy = e.y + (t.y - e.y) * 0.25, k = bend(e.r, t.l);
    mk(`M${e.r},${fy} C${e.r + k},${fy} ${t.l - k},${t.y} ${t.l},${t.y}`, '', { t: key }); mk(`M${t.r},${t.y} L${o.l},${o.y}`, '', { t: key }); });
  // Technical's health score goes into Customer Journey's report
  const a = team('tech'), b = team('cjt'), w = (at(flow.querySelector('[data-out="tech"]')).l - a.r) * 0.72;
  mk(`M${a.r},${a.y + 16} C${a.r + w},${a.y + 30} ${a.r + w},${b.y - 30} ${b.r},${b.y - 16}`, 'share', { share: 1 });
  // And round again: what the teams do feeds back into SAMSync, the last box on the left, which holds every project
  const outs = [...flow.querySelectorAll('[data-out]')].map(at), last = outs[outs.length - 1], src = at(flow.querySelector('#srccol .node:last-of-type')), y = at(document.getElementById('again')).y, r = 16;
  mk(`M${last.x},${last.b} L${last.x},${y - r} Q${last.x},${y} ${last.x - r},${y} L${src.x + r},${y} Q${src.x},${y} ${src.x},${y - r} L${src.x},${src.b + 3} M${src.x - 5},${src.b + 9} L${src.x},${src.b + 3} L${src.x + 5},${src.b + 9}`, 'loop', { loop: 1 });
  // Pointing at a team lights up what feeds it. Set up once for each drawing, or every resize would add another copy
  if (!flow.dataset.wired) {
    flow.dataset.wired = 1;
    const key = (el) => { const n = el && el.closest && el.closest('[data-team],[data-out]'); return n && flow.contains(n) ? n.dataset.team || n.dataset.out : null; };
    const show = (k) => { const feeds = (P_TEAM.find((x) => x[0] === k) || [])[3] || [], share = k === 'tech' || k === 'cjt', mate = k === 'tech' ? 'cjt' : k === 'cjt' ? 'tech' : null;
      flow.classList.toggle('dim', !!k);
      flow.querySelectorAll('.node').forEach((n) => n.classList.toggle('hot', !!k && (n.dataset.team === k || n.dataset.out === k || n.dataset.team === mate && !!mate || n.dataset.src === 'samsync' || feeds.includes(n.dataset.src))));
      svg.querySelectorAll('.wire').forEach((p) => p.classList.toggle('live', !!k && (p.dataset.t === k || feeds.includes(p.dataset.s) || !!p.dataset.loop || (!!p.dataset.share && share)))); };
    flow.addEventListener('mouseover', (ev) => { const k = key(ev.target); if (k) show(k); });
    flow.addEventListener('mouseout', (ev) => { if (!key(ev.relatedTarget)) show(null); });
    flow.addEventListener('focusin', (ev) => { const k = key(ev.target); if (k) show(k); });
    flow.addEventListener('focusout', () => show(null));
  }
}
addEventListener('resize', () => drawFlows());
