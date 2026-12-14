// Engagement: how well each customer uses the platform they pay for, out of 100, and what would raise it
/* ============================================================ ENGAGEMENT, brought over from the first ORBIT with the same points.
   Each platform is scored its own way, because each can tell us different things. Snow Atlas and SLM / SPE have scores. The rest say "coming soon" until the teams agree what counts.
   A team only sees the platforms in eng: in its team.js. */
// The key is the platform's name (PLAT in shared/platforms.js), or Aternity, which isn't a platform customers can be marked with yet
// TO ADD A SCORE for a platform: write its parts as a function like atlasParts, put it here in place of null, and make up what it measures in sampleUse until it's connected
const ENG_HOW = { 'Snow Atlas': (m, inv) => atlasParts(m, inv), 'SLM / SPE': (m, inv) => slmParts(m, inv), 'IT Visibility': null, 'Flexera CCO': null, Xensam: null, Aternity: null };
const ENG_COL = { ...PLAT, Aternity: '#20c4b5' };
const ENG_WORDS = ['Low engagement', 'Need attention', 'Engaged'];
// The parts of Snow Atlas a customer can own, and what to do when one has no data in it
const ENG_MODULES = [['SAM', 'start a licence import so their compliance position shows'], ['SaaS Management', 'connect their SaaS sources (Microsoft 365, single sign-on, expenses)'], ['Cloud', 'connect their cloud accounts (Azure, AWS) for cloud licensing'], ['Datacenter', 'set up their datacenters and clusters']];

/* The points. Each part is [name, most points, points got, note, what to do], and what to do is a list of [words, points it would add].
   m is what was read: people who signed in, days since the last one, own the share of sign-ins that are the customer's own people, exports of reports, owned and used modules,
   lic licences, agr agreements, saas the share of SaaS apps not reviewed, org organisation set up, extra custom metrics or fields, quar quarantine working.
   inv is the share of devices scanned in 30 days. Shares are 0 to 1 */
const plural = (n, w) => `${n} ${w}${n === 1 ? '' : 's'}`;
const pctOf = (v) => Math.round(v * 100);
function atlasParts(m, inv) {
  const full = m.people >= 5 ? 25 : m.people >= 3 ? 21 : m.people === 2 ? 16 : m.people === 1 ? 10 : 0, got = m.days > 14 ? Math.min(full, 10) : full, who = [];
  if (full > got) who.push([`Nobody has signed in for ${m.days} days: get them back in this month.`, full - got]);
  if (!m.people) who.push(['Nobody has used Snow Atlas in 30 days: book a check-in and get two of their team signing in.', 16]);
  else if (m.people === 1) who.push(["Only one person uses Snow Atlas: get a second person trained, so it doesn't rest on one person.", 6]);
  else if (m.people < 5) who.push([`${m.people} people use Snow Atlas: offer a session for the wider team (IT, finance, procurement) to reach 5.`, 25 - full]);
  const self = m.people ? Math.round(10 * m.own) : 0, rep = !m.people || !m.exports ? 0 : m.exports >= 4 ? 10 : 6, sent = m.people ? m.exports : 0, each = 30 / m.owned.length, idle = m.owned.filter((k) => !m.used.includes(k));
  const L = licParts(m, 'Snow Atlas');
  // SaaS apps only count for customers with data in SaaS Management
  if (m.used.includes('SaaS Management')) { const g = m.saas <= 0.25 ? 6 : m.saas <= 0.5 ? 3 : 0; L.max += 6; L.got += g; L.note += `, ${pctOf(m.saas)}% of SaaS apps not reviewed`; if (g < 6) L.todo.push([`${pctOf(m.saas)}% of their SaaS apps aren't reviewed: run an approval session to get under 25%.`, 6 - g]); }
  return [
    ['Active people', 25, got, m.people ? `${m.people === 1 ? '1 person' : `${m.people} people`} in 30 days, last signed in ${m.days ? `${plural(m.days, 'day')} ago` : 'today'}` : 'Nobody in 30 days', who],
    ['Self-sufficiency', 10, self, m.people ? `${pctOf(m.own)}% of sign-ins are their own people` : 'No sign-ins in 30 days', m.people && m.own < 0.8 ? [[m.own < 0.5 ? 'Most sign-ins come from outside their company: book a handover so their own team runs it.' : `${pctOf(1 - m.own)}% of sign-ins come from outside their company: hand more of the routine work to their team.`, 10 - self]] : []],
    ['Reports', 10, rep, `${plural(sent, 'report')} exported in 30 days`, rep === 10 ? [] : [[sent ? `They exported ${plural(sent, 'report')} in 30 days: show them which ones to run each month.` : 'Nobody exported a report in 30 days: walk them through the licence position and compliance reports.', 10 - rep]]],
    ['Using what they own', 30, Math.round(each * m.used.length), `${m.used.length} of ${plural(m.owned.length, 'module')} in use (they own ${m.owned.join(', ')})`, idle.map((k) => [`They own ${k} but it has no data: ${ENG_MODULES.find((x) => x[0] === k)[1]}.`, each])],
    ['Licence management', L.max, L.got, L.note, L.todo],
    setParts(m, 'Snow Atlas', 'custom metric'), invPart(inv, 'Snow Atlas'),
  ];
}
// Snow License Manager can't say who signs in, which reports were run, or what the customer owns, so those parts are left out and never count against them
function slmParts(m, inv) { const L = licParts(m, 'Snow License Manager'); return [['Licence management', L.max, L.got, L.note, L.todo], setParts(m, 'Snow License Manager', 'custom field'), invPart(inv, 'Snow License Manager')]; }
function licParts(m, plat) {
  const todo = [], g = m.lic >= 50 ? 8 : m.lic > 0 ? 4 : 0;
  if (g < 8) todo.push([m.lic ? `Only ${plural(m.lic, 'licence')} entered in ${plat}: import the rest of what they own.` : `No licences are entered in ${plat}: start a licence import, biggest vendors first.`, 8 - g]);
  if (!m.agr) todo.push(['No agreements recorded: add their contracts and renewal dates so renewals show up.', 6]);
  return { max: 14, got: g + (m.agr ? 6 : 0), note: `${plural(m.lic, 'licence')}, ${plural(m.agr, 'agreement')}`, todo };
}
function setParts(m, plat, extra) {
  const todo = [];
  if (!m.org) todo.push([`No organisation structure in ${plat}: set up business units or cost centres so costs split by department.`, 5]);
  if (!m.extra) todo.push([extra === 'custom field' ? 'No custom fields added: add one they report on (cost centre, owner or location).' : 'No custom metrics: set one up for a licence they count by something other than installs.', 5]);
  if (!m.quar) todo.push(["Devices that haven't scanned for 90 days still count against their licence: set up Quarantine management.", 5]);
  return ['Set-up depth', 15, (m.org ? 5 : 0) + (m.extra ? 5 : 0) + (m.quar ? 5 : 0), `${m.org ? 'Organisation structure set up' : 'No organisation structure'}, ${plural(m.extra, extra)}`, todo];
}
// Full marks at 70%, the standard check-in target. Without scans the licence position can't be trusted, however much they use the platform
const INV_LINE = 0.7;
function invPart(inv, plat) { const p = Math.floor(inv * 100), g = Math.round(20 * Math.min(1, inv / INV_LINE)); return ['Inventory reporting', 20, g, `${p}% of devices scanned in 30 days`, inv < INV_LINE ? [[`Only ${p}% of devices are reporting into ${plat}: get the Snow agents reporting again (at least 70%).`, 20 - g]] : []]; }

// Adds the parts up: the score, its band, what to do (most points first) and how many steps reach the next band
// KEEP IN STEP: green from 75 and amber from 50, the same as technical health (healthLvl in helpers.js)
function engScore(parts, inv) {
  const max = parts.reduce((s, p) => s + p[1], 0), got = parts.reduce((s, p) => s + p[2], 0);
  // Held down while their inventory is out of date: under 70% scanned can't be green, and under 25% can't be better than red
  const raw = Math.round((100 * got) / max), cap = inv < 0.25 ? 49 : inv < INV_LINE ? 74 : 100, score = Math.min(raw, cap), held = raw > cap;
  let todo = parts.flatMap((p) => p[4].map(([t, n]) => ({ t, part: p[0], n: Math.max(1, Math.round((100 * n) / max)) }))).sort((a, b) => b.n - a.n);
  // While it's held, the inventory comes first, because nothing else can lift the score past it
  if (held) todo = todo.filter((x) => x.part === 'Inventory reporting').concat(todo.filter((x) => x.part !== 'Inventory reporting'));
  const goal = score < 50 ? 50 : 75; let sum = score, steps = 0;
  if (score < 75) while (sum < goal && steps < todo.length) sum += todo[steps++].n;
  return { score, band: healthLvl(score), held, inv, todo, next: score < 75 && sum >= goal ? { goal, steps } : null, parts: parts.map(([name, most, g, note]) => ({ name, max: most, got: g, note })) };
}

/* SAMPLE: from here to the end of sampleUse. Nothing reads sign-ins or reports yet, so what each customer did is made up once, to fit the engagement number they have in sample-data.js.
   The points above are the real ones. When a real reading arrives, hand it to ENG_HOW in place of sampleUse and delete this. */
const ENG_USE = {}, ENG_WAS = {};   // what was made up for each customer and platform, and the number they started with
function sampleUse(c, plat, inv) {
  const key = `${c.n}|${plat}`; if (ENG_USE[key]) return ENG_USE[key];
  if (ENG_WAS[c.n] == null) ENG_WAS[c.n] = c.e;
  // Random numbers that start from the customer's name, so they're the same every time ORBIT opens
  let s = [...c.n].reduce((a, ch) => (a * 31 + ch.charCodeAt(0)) % 2147483647, 7); const r = () => (s = (s * 16807) % 2147483647) / 2147483647, upTo = (n) => Math.floor(r() * (n + 1));
  const good = ENG_WAS[c.n] / 100, yes = () => r() < good;
  let best = null, off = 999;
  for (let i = 0; i < 1500 && off > 0; i++) {
    const owned = ENG_MODULES.map((x) => x[0]).filter((k, j) => j === 0 || r() < 0.5), people = upTo(7);
    const m = { people, days: !people ? 0 : yes() ? upTo(9) : 10 + upTo(18), own: 0.3 + r() * 0.7, exports: upTo(6), owned, used: owned.filter(yes), lic: yes() ? 60 + upTo(340) : upTo(45), agr: yes() ? 1 + upTo(11) : 0, saas: r() * 0.8, org: yes(), extra: yes() ? 1 + upTo(3) : 0, quar: yes() };
    const d = Math.abs(engScore(ENG_HOW[plat](m, inv), inv).score - ENG_WAS[c.n]); if (d < off) { off = d; best = m; }
  }
  return (ENG_USE[key] = best);
}
// One customer's engagement on one platform, or null when there's nothing to score: still being set up, just added, or a platform with no score yet
function engOf(c, plat) {
  if (!ENG_HOW[plat] || !c.plats.includes(plat) || c.added || inSetup(c)) return null;
  // Scanned in 30 days: from their health reading when there is one
  const x = c.th, inv = x && x.seen && x.devices ? x.seen[30] / x.devices : checkin(c) / 100;
  return engScore(ENG_HOW[plat](sampleUse(c, plat, inv), inv), inv);
}
// Puts each customer's score where every other page looks for it (c.e). Called from linkTH, whenever a health reading changes
function linkEng() { CUST.forEach((c) => { const g = engOf(c, c.plat) || Object.keys(ENG_HOW).map((p) => engOf(c, p)).find(Boolean); if (g) c.e = g.score; }); }

/* ---------- the page ---------- */
// The platform you're on: the one you picked, or the team's first with scores
const engAt = (T) => (T.eng.includes(S.ep) ? S.ep : T.eng.find((p) => ENG_HOW[p]) || T.eng[0]);
function engPage(T) {
  const p = engAt(T), all = CUST.filter((c) => c.plats.includes(p)), rows = all.map((c) => [c, engOf(c, p)]).filter((r) => r[1]).sort((a, b) => a[1].score - b[1].score), wait = all.length - rows.length;
  const pick = T.eng.length > 1 ? `<div class="engp reveal" style="--i:1" role="group" aria-label="Platform">${T.eng.map((k) => `<button data-ep="${E(k)}" class="${k === p ? 'on' : ''}" aria-pressed="${k === p}" style="--pc:${ENG_COL[k]}"><span class="cdot"></span>${E(k)}${ENG_HOW[k] ? '' : '<small>Soon</small>'}</button>`).join('')}</div>` : '';
  // The tags are the parts where they got under half the points
  const row = ([c, g]) => ({ n: c.n, show: g.score, band: g.band, tags: g.parts.filter((x) => x.got / x.max < 0.5).map((x) => x.name), side: c.ren <= 90 ? `renews in <b class="${c.ren <= 30 ? 'low' : ''}">${c.ren} days</b>` : '', open: 'data-eng' });
  return `<div class="teampage" style="--tc:${T.c}">${menuHead(T, 'eng', 'How well each customer uses what they pay for, out of 100')}${pick}
    ${ENG_HOW[p] ? `<p class="engnote reveal" style="--i:1">Sample numbers until ORBIT is connected.${wait ? ` ${plural(wait, 'customer')} still being set up ${wait === 1 ? "isn't" : "aren't"} scored yet.` : ''}</p>${ranked(rows.map(row), ENG_WORDS, true)}` : engSoon(p, all)}</div>`;
}
// A platform with no score yet: says so, and lists who will get one
function engSoon(p, all) {
  return `<section class="card engsoon reveal" style="--i:2;--pc:${ENG_COL[p]}"><span class="cdot"></span><h2 class="display">${E(p)} is coming soon</h2>
    <p>There's no engagement score for ${E(p)} yet. First the teams need to agree what using it well looks like.</p>
    ${all.length ? `<h4>${all.length === 1 ? 'This customer' : `These ${all.length} customers`} will get a score here</h4><div class="engwho">${all.map((c) => `<button data-c="${E(c.n)}" data-open="1">${E(c.n)}</button>`).join('')}</div>` : ''}</section>`;
}
// The panel that slides in: one customer's score, the parts behind it, and what would raise it
function engBody(c, p) {
  const g = engOf(c, p), n = g.next;
  return `<header>${custBadge(c)}<div><h2 class="display">${E(c.n)}</h2><p>${E(p)} engagement · renews in ${c.ren} days</p></div><span class="pill ${g.band} sc">${g.score}</span><button class="px" data-act="peekclose" aria-label="Close">${ic('x')}</button></header>
    <div class="pscroll">${g.held ? `<p class="engheld">Held down because only ${Math.floor(g.inv * 100)}% of their devices are reporting. Fix that first.</p>` : ''}
      <div class="thparts">${g.parts.map(thBar).join('')}</div>
      ${g.todo.length ? `<div class="thfix"><h4>What would raise it</h4>${n && !g.held ? `<p class="engnext">${n.steps === 1 ? 'The first one gets' : `The first ${n.steps} get`} them to ${n.goal === 75 ? 'green' : 'amber'}.</p>` : ''}${g.todo.map((x) => `<div class="fx"><span class="dot ${g.band}"></span><span>${E(x.t)}</span><b>+${x.n}</b></div>`).join('')}</div>` : '<p class="hint engdone">Nothing to do. They use everything they pay for.</p>'}</div>
    <footer><button class="btn" data-act="story" data-c="${E(c.n)}">Open full page</button></footer>`;
}
document.addEventListener('click', (e) => {
  const ep = e.target.closest('[data-ep]'), en = e.target.closest('[data-eng]');
  if (ep) go(() => { S.ep = ep.dataset.ep; S.lf = null; S.lok = false; });
  if (en) { const c = find(en.dataset.eng), p = engAt(teamOf(S.team)); if (c && engOf(c, p)) showPeek(c.n, engBody(c, p), 'eng'); }
});
