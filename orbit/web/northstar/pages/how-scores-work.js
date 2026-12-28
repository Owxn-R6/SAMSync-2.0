// How scores work: what a customer's technical health score is made of, said once here instead of on every customer's page (Rob, 27 Dec 2026)
/* The page is the same for everybody, so it has no customer on it. How one customer is doing is on their own page, in the tiles (teams/sam-technical/health-parts.js).
   KEEP IN STEP: Score() and Judge() in src/Orbit.Core/TechHealth.cs. Nothing here works a score out, it only says how that does it. tests/technical-health.test.js checks the points and the colours against it */
// [its picture (HP_ART in health-parts.js), what it's called, points, what ORBIT looks at, what earns all of them, what loses them]. Most points first
const SW_PARTS = [
  ['dev', 'Devices', 40, 'How many checked in over the last 7 days', 'Every device. Reaching their target, usually 70%, earns 30', 'Being under target. Half of it or less earns nothing'],
  ['con', 'Connectors', 25, 'Whether each one works, and when it last synced', 'Working, and synced in the last 2 days', 'Up to a week ago earns half. Failing or older earns nothing'],
  ['ext', 'Extenders', 20, 'Whether each one is running, and on a recent release', 'Running, and no more than one release behind', 'A warning, an old release, or stopped'],
  ['ag', 'Agents', 10, 'How new the agent on each device is', 'On one of the two newest versions in wide use', 'One version older earns half. Anything older, or losing support, earns nothing'],
  ['new', 'Scans', 5, 'When the newest one arrived', 'In the last 24 hours', 'Up to 3 days ago earns half. Older earns nothing'],
];
// [its colour, the scores, what we call it]
const SW_BANDS = [['g', '75 and over', 'Healthy'], ['a', '50 to 74', 'Needs attention'], ['r', 'Under 50', 'Critical']];
const SW_KNOW = [
  ['Under target is never green', "However good the rest is, they can't go past 74 until enough devices check in."],
  ["What we can't read doesn't count", "The other checks make up the 100 instead. If there's too little to go on, there's no score."],
  ['It\'s for us', 'So we know who to help first. It only reaches a customer in a review pack or a presentation, never in a case or an invite.'],
];
function scoring() {
  return `<div class="swp hp"><div class="ph reveal"><div><h1 class="display">How the score is made up</h1><p>Five checks, adding up to 100. ORBIT does them for every customer it can read.</p></div></div>
    <div class="sw-bar reveal" style="--i:1" aria-hidden="true">${SW_PARTS.map(([k, n, p], i) => `<i data-sw="${k}" style="flex:${p};--n:${i}"><b class="display">${p}</b><span>${n}</span></i>`).join('')}</div>
    <section class="card sw-card reveal" style="--i:2"><table><thead><tr><th scope="col">What we check</th><th scope="col">Full points</th><th scope="col">Loses points</th><th scope="col">Points</th></tr></thead>
      <tbody>${SW_PARTS.map(([k, n, p, what, full, less], i) => `<tr data-sw="${k}" style="--n:${i}"><th scope="row"><div>${hpIc(k)}<span><b>${n}</b><small>${what}</small></span></div></th><td>${full}</td><td>${less}</td><td><b class="display">${p}</b></td></tr>`).join('')}</tbody></table></section>
    <div class="sw-bands reveal" style="--i:3">${SW_BANDS.map(([k, v, t]) => `<div class="card ${k}"><i></i><b class="display">${v}</b><span>${t}</span></div>`).join('')}</div>
    <div class="sw-know reveal" style="--i:4">${SW_KNOW.map(([t, s]) => `<div><b>${t}</b><p>${s}</p></div>`).join('')}</div></div>`;
}
// Pointing at a check lights up its share of the bar, and the other way round
document.addEventListener('pointerover', (e) => {
  const box = document.querySelector('.swp'); if (!box) return; const at = e.target.closest?.('.swp [data-sw]'), k = at ? at.dataset.sw : '';
  if ((box.dataset.on || '') === k) return; box.dataset.on = k; box.querySelectorAll('[data-sw]').forEach((x) => x.classList.toggle('on', x.dataset.sw === k));
});
