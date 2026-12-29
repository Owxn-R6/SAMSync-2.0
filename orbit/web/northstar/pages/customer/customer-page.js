// A customer's page: their name, the main problem, the score, and four tabs. The same page for every team
/* ============================================================ A CUSTOMER'S PAGE (22 Dec 2026: "clean, not messy")
   The top says how they are in one sentence. Everything else is behind four tabs, one job each:
     fix     Technical health: now and with our help, what to fix, what's in the way, and Devices, Extender, Connectors and Agents (teams/sam-technical/health-parts.js)
     trail   Over time: a slider back through every score they've had, and forward to what's coming (trail.js and ahead.js)
     teams   Every team: one line from each team this person can see. TO CHANGE A TEAM'S LINE: sees in that team's team.js
     who     People: at Softcat and at the customer
   Things looked at now and then, such as cases, are folded under the tab they belong to (fold). How the score is made up is said once, on its own page (pages/how-scores-work.js).
   Somebody still being set up has their own page: setupPage in in-setup.js. So does a managed customer opened from SAM Intelligence: svPage in teams/sam-intelligence/service-page.js, and anybody opened from Customer Journey: jnCustPage in teams/customer-journey/journey-customer.js.
   CAREFUL: c.th is empty for a customer ORBIT hasn't measured, and c.th.score can be empty when too little of it could be read. scored(c) checks both */

// What's open on the page: n whose page · tab · ticks the jobs ticked, by key · fix the job that's open · folds the folds that are open
// · hist their saved scores, once they've been fetched, asked and miss while that's happening or didn't work, told everything that happened is showing,
// day the day the slider is on, year looking back a year, oband its colour when it isn't today (all in trail.js).
// It starts again for each customer: go() in motion.js empties it whenever the customer changes
const custView = () => (S.cv && S.cv.n === S.cust ? S.cv : (S.cv = { n: S.cust, tab: 'fix', ticks: [], fix: null, folds: [], hist: null }));
const CTABS = [['fix', 'Technical health', (c) => fixTab(c)], ['trail', 'Over time', (c) => trailTab(c)], ['teams', 'Every team', (c) => teamsTab(c)], ['who', 'People', (c) => whoTab(c)]];
// Every team only makes sense for somebody who can see more than one
const custTabs = () => CTABS.filter(([k]) => k !== 'teams' || seen().length > 1);

function story() {
  const c = find(S.cust); if (jnShown(c)) return jnCustPage(c); if (inSetup(c)) return setupPage(c); if (svOn(c)) return svPage(c);
  const v = custView(), tabs = custTabs(), at = tabs.find((t) => t[0] === v.tab) || tabs[0], x = c.th, dev = x && x.devices ? x.devices : CUST.includes(c) ? c.dev : 0;
  return `${emberTop(c)}<div class="cl-page hp hp-one"><div class="crumb"><button data-act="back">${backTo()}</button> / ${E(c.n)}${linkBtn(c)}</div>${signedNote(c)}
    <div class="cl-top reveal"><div class="cl-say">${logoOf(c) ? custBadge(c, true) : ''}<h1 class="display">${E(c.n)}</h1>${scored(c) ? hpFacts(c) : `<p class="cl-lead">${leadOf(c)}</p>`}
      <div class="meta">${hotPill(c)}${platPills(c)}${dev ? `<span class="pill">${dev.toLocaleString('en-GB')} devices</span>` : ''}</div>
      ${usageNote(c)}
      <div class="acts">${svSwap(c, true)}${jnSwap(c, false)}${scored(c) ? '' : riskBtn(c)}${ssOpen(c)}${briefBtn(c)}${packHealth(c)}<button class="btn q" data-act="settings" data-c="${E(c.n)}">${ic('gear')}Settings</button></div></div></div>
    <div class="cl-tabs reveal" style="--i:1" role="tablist" aria-label="${E(c.n)}">${tabs.map(([k, l]) => `<button role="tab" id="ct-${k}" data-ctab="${k}" aria-selected="${k === at[0]}" aria-controls="cpanel" tabindex="${k === at[0] ? 0 : -1}">${l}</button>`).join('')}</div>
    <div id="cpanel" class="reveal" style="--i:2" role="tabpanel" aria-labelledby="ct-${at[0]}">${at[2](c)}</div></div>`;
}
// The one or two lines under their name: the main problem, and what fixing it is worth
function leadOf(c) {
  const x = c.th; if (!x) return "ORBIT isn't measuring this customer yet, so there's no health score.";
  const f = topFix(x), wrong = f && E(fixWrong(f, x)); if (!scored(c)) return `Too little could be read for a score.${f ? ` ${wrong}.` : ''}`;
  if (!f) return 'Everything is healthy. Nothing to fix.';
  const to = scoreWith(x, [f.key]).score, gain = to > x.score ? ` Fixing it takes the score from ${x.score} to ${to}.` : '';
  return `${x.band === 'green' ? 'Healthy. Next to fix: ' : ''}${wrong}.${gain}`;
}

/* ---------- the rings: now, and with our help (hpNow in health-parts.js) ---------- */
const RING_C = 2 * Math.PI * 88;
// full: already filled. Otherwise it starts empty, and ringFill fills it
const ringArt = (v, full) => `<circle class="trk" cx="100" cy="100" r="88"/>${arc(100, 88, healthLvl(v), v, 'fg', `stroke-dasharray="${RING_C}" stroke-dashoffset="${full ? RING_C * (1 - v / 100) : RING_C}" data-off="${RING_C * (1 - v / 100)}"`)}`;
// The score they'd have with what's ticked, or today's. Also gives the light behind the page its colour (lightMood in shared/light.js)
const custScore = (c) => scoreWith(c.th, ticked(c).map((f) => f.key));
// On Over time it's the day the slider is on
const custBand = (c) => (svOn(c) && !S.set ? svRead(c).band : S.cv && S.cv.n === c.n && S.cv.tab === 'trail' && S.cv.oband ? S.cv.oband : ticked(c).length ? healthLvl(custScore(c).score) : thBand(c.th));
// Ticks only count while What to fix is showing: on the other tabs the ring is today's score again. Jobs that have since been fixed don't count as ticked any more
const ticked = (c) => (S.cv && S.cv.n === c.n && S.cv.tab === 'fix' ? toFix(c.th).filter((f) => S.cv.ticks.includes(f.key)) : []);
// Fills the rings that have just been drawn. quiet: straight away
const ringFill = (quiet) => document.querySelectorAll('.cl-ring .fg').forEach((c) => (quiet ? (c.style.strokeDashoffset = c.dataset.off) : requestAnimationFrame(() => setTimeout(() => (c.style.strokeDashoffset = c.dataset.off), 60))));
// Moves the second ring and its number to a new score. SPEED: one small picture redrawn for less than half a second
let ringRun = 0;
function ringTo(v) {
  const el = document.querySelector('.cl-ring.with'); if (!el) return; const svg = el.querySelector('svg'), b = el.querySelector('b'), from = +el.dataset.v, t0 = performance.now(), run = ++ringRun, ms = calm() ? 0 : 460;
  el.classList.add('still');
  const step = (now) => { if (run !== ringRun || !el.isConnected) return; const p = ms ? Math.min(1, Math.max(0, (now - t0) / ms)) : 1, s = from + (v - from) * (1 - Math.pow(1 - p, 3));
    el.dataset.v = p < 1 ? s : v; svg.innerHTML = ringArt(p < 1 ? s : v, true); b.textContent = Math.round(s); if (p < 1) requestAnimationFrame(step); };
  step(t0);
}

/* ---------- something folded away under a tab ---------- */
// side: the few words at the end of its line, so people know what's inside before opening it. Nothing to show: no fold
const fold = (k, title, side, body) => (body ? `<details class="card cl-fold" data-fold="${k}" ${custView().folds.includes(k) ? 'open' : ''}><summary><h3>${title}</h3><span>${side}</span><i class="chev">›</i></summary><div class="cl-in">${body}</div></details>` : '');

/* ---------- What to fix ---------- */
function fixTab(c) {
  const x = c.th, v = custView(), n = casesOpen(c), d = dujOf(c);
  const dr = driversOf(c), drivers = dr ? fold('drivers', 'Case drivers', dr.spike || dr.rows.some((r) => r.spike) ? SPIKE : `${dr.now} this month`, driversCard(c)) : '';
  const cases = fold('cases', 'Open cases', n == null ? 'not shared yet' : n || 'None', casesCard(c, 0)) + drivers, duj = d ? fold('duj', 'Data Update Job (DUJ)', `<span class="pill ${d.ok ? 'g' : 'r'}">${d.say}</span>`, dujCard(c)) : '';
  if (!x) return `<section class="card unread cl-panel">${ic('plug')}<h3>No technical health yet</h3><p>ORBIT isn't reading this customer's check-ins, connectors, Extenders or agents. ${ME.admin && adminPages() ? `${c.plats.includes('Snow Atlas') ? 'Add their Snow Atlas details' : 'Add their connections'} in Sources and their score appears here.` : 'Their score appears here once it does.'}</p>${ME.admin && adminPages() ? `<button class="btn" data-act="conn" data-c="${E(c.n)}">Open in Sources</button>` : ''}</section>${duj}${cases}`;
  const jobs = toFix(x), know = toKnow(x), can = scored(c);
  const todo = `<section class="card hp-do"><header><h2>What to fix</h2><span>${jobs.length ? plural(jobs.length, 'job') : ''}${can && jobs.length > 1 ? `<button data-fixall="1">${ticked(c).length === jobs.length ? 'Untick all' : 'Tick all'}</button>` : ''}</span></header>${jobs.length ? `${jobs.map((f, i) => fixRow(c, f, i, can)).join('')}<p class="cl-told" role="status">${toldOf(c)}</p>` : '<p class="cl-none">Everything is healthy. Nothing to fix.</p>'}
    ${know.length ? `<h4 class="cl-sub">Also worth knowing</h4>${know.map((f, i) => fixRow(c, f, 'k' + i, false)).join('')}` : ''}</section>`;
  return `<div class="hp-top">${can ? hpNow(c) : ''}${todo}</div>${hpWay(c)}<div class="hp-g" role="group" aria-label="Their technical health">${hpTabs(c)}</div><div id="hpd">${hpPart(c)}</div>${hpSrc(c)}
    ${duj}${cases}`;
}
// One job: what's wrong, what to do, what it's worth, and who has it or the button to raise it. tick: it's worth points, so ticking it shows the score with it done. Opening it shows the rest
function fixRow(c, f, i, tick) {
  const x = c.th, v = custView(), job = tick || isJob(f), [what, why] = job ? fixJob(f, x) : [String(f.text || f.title).replace(/\.$/, ''), ''], wrong = job && why === fixWrong(f, x), k = caseFor(c, f.key), has = k && !k.closedAt, say = caseNote(c, f.key), open = v.fix === f.key, s = job ? caseSays(x, f) : null;
  const under = has ? `${hpWho(k)}, ${E(k.number)}` : !k && say ? 'Saved for review, not sent yet' : E(wrong ? what : why);
  return `<div class="cl-fix ${f.level === 'red' ? 'r' : f.level === 'amber' ? 'a' : 'no'} ${open ? 'open' : ''}"><div>${tick ? `<input type="checkbox" data-fixtick="${E(f.key)}" aria-label="Fix it: ${E(what)}" title="Tick to see the score with this done" ${v.ticks.includes(f.key) ? 'checked' : ''}>` : '<span class="dot off"></span>'}
      <button data-fixopen="${E(f.key)}" aria-expanded="${open}" aria-controls="fx-${i}"><b>${E(wrong ? why : what)}</b>${under ? `<small>${under}</small>` : ''}</button>${tick && f.points ? `<span class="cl-pts">+${f.points}</span>` : ''}${job ? hpRaise(c, f) : ''}</div>
    <div class="cl-open" id="fx-${i}" ${open ? '' : 'inert'}><div><p>${E(f.text)}</p>${s ? `<dl><dt>What the case tells them</dt><dd>${E(`${s.doing} ${s.need}`)}</dd></dl>` : ''}${f.since ? `<p class="fxcase">Found ${ago(f.since)}</p>` : ''}${say ? `<p class="fxcase ${say[1]}">${say[0]}</p>` : ''}</div></div></div>`;
}
// The line under the jobs once something is ticked
function toldOf(c) {
  if (!scored(c) || !ticked(c).length) return ''; const x = c.th, { score, held } = custScore(c), n = ticked(c).length;
  return held ? `Held at 74 until reporting reaches their ${x.target}% target, however good the rest is.` : score > x.score ? `${n === 1 ? 'That' : 'Those'} would take them from ${x.score} to ${score}.` : `Worth doing, but the score stays at ${x.score}.`;
}
function ticksMoved(c) {
  const all = document.querySelector('[data-fixall]'), told = document.querySelector('.cl-told'); hpMoved(c); setLight();
  if (all) all.textContent = ticked(c).length === toFix(c.th).length ? 'Untick all' : 'Tick all'; if (told) told.textContent = toldOf(c);
}
document.addEventListener('change', (e) => { const k = e.target.dataset && e.target.dataset.fixtick; if (!k) return; const v = custView(); v.ticks = e.target.checked ? v.ticks.concat(k) : v.ticks.filter((t) => t !== k); ticksMoved(find(S.cust)); });
document.addEventListener('click', (e) => {
  const o = e.target.closest('[data-fixopen]'), a = e.target.closest('[data-fixall]'), t = e.target.closest('[data-ctab]');
  if (t) { custTab(t.dataset.ctab); return; }
  if (a) { const c = find(S.cust), v = custView(), jobs = toFix(c.th); v.ticks = ticked(c).length === jobs.length ? [] : jobs.map((f) => f.key); document.querySelectorAll('[data-fixtick]').forEach((b) => (b.checked = v.ticks.includes(b.dataset.fixtick))); ticksMoved(c); return; }
  if (!o) return; const v = custView(); v.fix = v.fix === o.dataset.fixopen ? null : o.dataset.fixopen;
  document.querySelectorAll('.cl-fix').forEach((r) => { const b = r.querySelector('[data-fixopen]'), on = b.dataset.fixopen === v.fix; r.classList.toggle('open', on); b.setAttribute('aria-expanded', on); r.querySelector('.cl-open').inert = !on; });
});

/* ---------- moving between the tabs ---------- */
// Only the panel is redrawn, so the top of the page stays as it is, and what's ticked is still ticked when they come back
function custTab(k) {
  const v = custView(), was = CTABS.findIndex((t) => t[0] === v.tab), at = CTABS.findIndex((t) => t[0] === k), box = document.getElementById('cpanel'); if (!box || v.tab === k) return; v.tab = k;
  document.querySelectorAll('[data-ctab]').forEach((b) => { const on = b.dataset.ctab === k; b.setAttribute('aria-selected', on); b.tabIndex = on ? 0 : -1; });
  box.classList.remove('reveal'); box.setAttribute('aria-labelledby', 'ct-' + k); box.innerHTML = CTABS[at][2](find(S.cust)); trailLoad(); ringFill(calm()); placeKeep(); if (v.ticks.length || v.oband) setLight();
  if (!calm()) box.animate([{ opacity: 0, transform: `translateX(${at > was ? 18 : -18}px)` }, { opacity: 1, transform: 'none' }], { duration: 240, easing: EASE });
}
document.addEventListener('keydown', (e) => {
  // The same for the tabs on a team's page (every-team/team-page.js)
  const t = e.target.closest?.('.cl-tabs [role="tab"]'); if (!t || !['ArrowLeft', 'ArrowRight', 'Home', 'End'].includes(e.key)) return; e.preventDefault();
  const all = [...t.parentElement.children], i = all.indexOf(t), to = e.key === 'Home' ? 0 : e.key === 'End' ? all.length - 1 : (i + (e.key === 'ArrowRight' ? 1 : -1) + all.length) % all.length; all[to].focus(); all[to].click();
});
// Turning a phone on its side, or making the window narrow: the picture on Over time is drawn again to fit
window.addEventListener('resize', () => { const g = S.cv && S.cv.ov && S.cv.ov.g; if (g && S.cv.tab === 'trail' && g.small !== ovSmall()) ovDraw(); });
// toggle doesn't travel up the page the way a click does, so this listens on the way down
document.addEventListener('toggle', (e) => { const k = e.target.dataset && e.target.dataset.fold; if (!k || !S.cust) return; const v = custView(); v.folds = v.folds.filter((f) => f !== k).concat(e.target.open ? k : []); }, true);

/* ---------- Every team, and People ---------- */
// A tile for each team this person can see. sees gives [the big number or word, what it is, made up?]. An empty first one means ORBIT has nothing from that team yet
function teamsTab(c) {
  const tile = (T) => { const [big, what, sample] = T.sees(c); return `<button class="cl-team" style="--tc:${T.c}" data-team-go="${T.k}" title="Open ${E(T.n)}'s page"><i></i><span><b>${E(T.n)}</b><small>${E(what)}${sample ? smp() : ''}</small></span>${big === '' ? '' : `<strong class="display">${E(big)}</strong>`}</button>`; };
  // SAMPLE: licences, for the made-up customer. Real ones will come from SAM Intelligence's reading of what each customer owns
  const own = CUST.includes(c) && ME.areas.includes('intel') && [['Microsoft', c.n === 'Contoso Ltd' ? 'Shortfall 120' : 'Compliant'], ['Adobe', c.rd < 60 ? 'Contracts missing' : 'Compliant'], ['Oracle', 'Surplus 4']];
  return `<section class="card cl-panel cl-teams">${seen().map(tile).join('')}</section>${own ? fold('lic', 'Licences', '<span class="smp">sample</span>', `<div class="facts">${own.map(([n, s]) => `<div class="fact"><span>${n}</span><b ${/Short|missing/.test(s) ? 'style="color:var(--red)"' : ''}>${s}</b></div>`).join('')}</div>`) : ''}`;
}
const whoTab = (c) => `<section class="card cl-panel cl-who"><div>${softcatTeam(c, true)}</div><div><div class="steam"><h4>At ${E(c.n)}</h4></div>${custPeople(c)}</div></section>`;
