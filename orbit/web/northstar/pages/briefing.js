// Briefing, shown to people as "Home" (Rob, 15 Dec 2026; the view is still 'brief' so saved places keep working): the page people land on. Each door's line comes from that team's own team.js
/* ============================================================ BRIEFING (home) */
// The front door: greeting, search, and one door into each team. The detail lives on the team pages, never here.
// Each door has one quiet line, counted the same way as that team's own page: [number, words, sample data?]
function brief() {
  // mine: your own team's door comes first and stands out. TO CHANGE A DOOR'S LINE: edit door: in that team's team.js, not here
  const door = (T, i) => { const [n, words, sample] = T.door(), mine = T.k === ME.home;
    return `<button class="door reveal ${mine ? 'mine' : ''}" style="--tc:${T.c};--i:${2 + i}" data-team-go="${T.k}"><span class="tdot" style="--c:${T.c}"></span><span class="dn"><b class="display">${T.n}</b>${mine ? '<em>Your team</em>' : ''}<small>${n ? `<strong>${n}</strong> ${words}` : 'Nothing needs attention'}${sample ? ' · sample' : ''}</small></span><span class="chev">›</span></button>`; };
  const order = seen().sort((a, b) => (b.k === ME.home) - (a.k === ME.home));
  return `<div class="front"><div class="reveal"><div class="eyebrow">${new Date().toLocaleDateString('en-GB', { weekday: 'long', day: 'numeric', month: 'long' })}</div>
      <h1 class="hello display">${hello()}, ${E(ME.name.split(' ')[0])}.</h1></div>
    <div class="askbar reveal" style="--i:1"><button class="field" data-ask="">${ic('spark')}Find a customer, or ask ORBIT anything…</button></div>
    ${ME.home ? '' : `<div class="note reveal" style="--i:1">${ic('users')}<span>ORBIT doesn't know which team you're in. Ask whoever looks after the admin console to set it, and this page will lead with your team.</span></div>`}
    <div class="doors">${order.map(door).join('')}</div>
    ${myCard()}${unassignedCard()}${newsCard()}</div>`;   // What's New, under the teams (shared/whats-new.js)
}
/* Your customers: the ones you look after, matched by your name (as the admin console has it) against each customer's people.
   Those people come from SAMSync (account manager, Intelligence analyst, support, consultant) and from each customer's settings in ORBIT */
const sameName = (a) => !!(a && ME.name && a.trim().toLowerCase() === ME.name.trim().toLowerCase());
// What you are to this customer, in words: [] when you're nobody to them
function myRoles(c) {
  const s = c.ss || {}, v = CSET[c.n] || {}, r = [];
  if (sameName(c.am)) r.push('Account manager');
  if ((v.intel && sameName(v.intelName)) || sameName(s.intel)) r.push('Intelligence');
  if (v.cjt && sameName(v.cjtName)) r.push('Customer Journey');
  if (sameName(alignedTo(c)) || (s.projects || []).some((p) => p.open && sameName(p.who))) r.push('Consultant');
  if (sameName(s.support)) r.push('SAM support'); if (sameName(s.l3)) r.push('L3'); if (sameName(s.itxm)) r.push('ITXM');
  return r;
}
const mine = () => allCust().filter((c) => myRoles(c).length);
// Worst first: measured and lowest score, then being set up, then the rest
const myRank = (c) => (c.th && c.th.score != null ? c.th.score : inSetup(c) ? 200 : 300);
const myState = (c) => (c.th && c.th.score != null ? thScore(c.th) : inSetup(c) ? '<span class="pill">Being set up</span>' : '<span class="pill">No reading yet</span>');
function myCard() {
  const all = mine().sort((a, b) => myRank(a) - myRank(b) || a.n.localeCompare(b.n)), top = all.slice(0, 6);
  if (!all.length) return '';
  return `<section class="mycard reveal" style="--i:9"><div class="my-head"><h2>Your customers <span class="wn-count">${all.length}</span></h2>${all.length > top.length ? `<button class="btn sm q" data-view="customers" data-cp="mine">See all ${all.length}</button>` : ''}</div>
    ${top.map((c) => `<button class="myrow" style="--av:${avCol(c.n)}" data-c="${E(c.n)}" data-open="1"><span class="cname">${custBadge(c)}<b>${E(c.n)}</b></span><small>${myRoles(c).join(' · ')}</small>${myState(c)}<span class="chev">›</span></button>`).join('')}</section>`;
}
/* Unassigned: SAMSync customers nobody looks after yet (Owen, 16 Dec 2026). A new SAMSync account starts with its people empty,
   so it's in nobody's "Your customers" until someone is set; this list shows them on everyone's Home so they aren't missed.
   KEEP IN STEP with myRoles above: the same people, matched to anybody instead of to you */
const hasPeople = (c) => { const s = c.ss || {}, v = CSET[c.n] || {}, set = (x) => !!(x && String(x).trim());
  return set(c.am) || set(s.intel) || set(s.support) || set(s.l3) || set(s.itxm) || (v.intel && set(v.intelName)) || (v.cjt && set(v.cjtName))
    || set(alignedTo(c)) || (s.projects || []).some((p) => p.open && set(p.who)); };
const unassigned = () => allCust().filter((c) => fromSamSync(c) && c.ss.active && !hasPeople(c));
function unassignedCard() {
  const all = unassigned().sort((a, b) => a.n.localeCompare(b.n)), top = all.slice(0, 6);
  if (!all.length) return '';
  return `<section class="mycard reveal" style="--i:10" data-testid="unassigned"><div class="my-head"><h2>Unassigned customers <span class="wn-count">${all.length}</span></h2>${all.length > top.length ? `<button class="btn sm q" data-view="customers" data-cp="unassigned">See all ${all.length}</button>` : ''}</div>
    ${top.map((c) => `<button class="myrow" style="--av:${avCol(c.n)}" data-c="${E(c.n)}" data-open="1"><span class="cname">${custBadge(c)}<b>${E(c.n)}</b></span><small>Nobody set yet: add their people in SAMSync</small>${myState(c)}<span class="chev">›</span></button>`).join('')}</section>`;
}
const hello = () => { const h = new Date().getHours(); return h < 12 ? 'Good morning' : h < 18 ? 'Good afternoon' : 'Good evening'; };
