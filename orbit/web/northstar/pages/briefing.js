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
    ${newsCard()}</div>`;   // What's New, under the teams (shared/whats-new.js)
}
const hello = () => { const h = new Date().getHours(); return h < 12 ? 'Good morning' : h < 18 ? 'Good afternoon' : 'Good evening'; };
