// A customer's page while they are being set up, plus the contacts card
// The words on the way back, matching where they came from
const backTo = () => ({ customers: S.cp && S.cp !== 'all' ? custPlace().n : 'Customers', team: (TEAMS.find((x) => x.k === S.team) || {}).n }[S.view] || 'Home');
const techContacts = (c) => `<section class="card reveal" style="--i:3"><div class="card-h"><h3>Contacts</h3></div>${softcatTeam(c)}${custPeople(c)}</section>`;
// What was last written about their project, by whoever is working on it. Ours: it never goes in anything the customer gets
const projNote = (p) => (p.note && p.note.text ? `<section class="card reveal" style="--i:3"><div class="card-h"><h3>Last note</h3><small>${[p.note.who && E(p.note.who), ago(p.note.at)].filter(Boolean).join(', ')}</small></div><p class="hint last">${E(p.note.text)}</p></section>` : '');
/* A customer who is still being set up: their project as Sync has it. Read only, and the same for every team */
function setupPage(c) {
  // p is their project in Sync, or nothing if they were only just added in Sources
  const p = projOf(c), day = (t, v) => `<div><small>${t}</small><b>${v}</b></div>`;
  return `${emberTop(c)}<div class="crumb"><button data-act="back">${backTo()}</button> / ${E(c.n)}${linkBtn(c)}</div>
    <div class="chead reveal">${custBadge(c, true)}<div><h1 class="display">${E(c.n)}</h1><div class="meta">${hotPill(c)}${platPills(c)}<span class="pill setup">Being set up</span></div></div>
      <div class="acts">${jnSwap(c, false)}${ssOpen(c)}${briefBtn(c)}<button class="btn q" data-act="settings" data-c="${E(c.n)}">${ic('gear')}Settings</button></div></div>
    <div class="two"><div style="display:grid;gap:18px;align-content:start">
      ${p ? `<section class="card reveal" style="--i:1"><div class="card-h"><h3>${E(p.scope)}</h3><span class="sp"><span class="pill">${E(stage(p))}</span></span></div>${projBar(p)}
        <div class="dujf pfacts">${day('SAM Technical consultant aligned', p.who ? E(p.who) + needsNew('consultant', p.whoGone) : 'Nobody yet')}${day('CJT', p.cjt ? E(p.cjt) + needsNew('CJT', p.cjtGone) : 'Needs a CJT')}${day('Started', projDay(p.booked) || 'No date yet')}${day('Finishes', projDay(p.due) || 'No date yet')}</div>${timeWarn(p) ? `<div class="note"><span>${timeWarn(p)}</span></div>` : ''}${projSteps(p)}${mnHelpBtn(p)}</section>
      ${p.wait ? `<section class="card reveal" style="--i:2"><div class="card-h"><h3>What we need from them</h3></div><ul class="owes"><li><span class="dot a"></span><b>${E(p.wait)}</b></li></ul></section>` : ''}${projNote(p)}`
      : `<section class="card reveal unread" style="--i:1">${ic('plug')}<h3>Being set up</h3><p>No data is coming in yet. Their project will show here once Sync sends it, and their health score appears when the data does.</p>${ME.admin ? `<button class="btn" data-act="conn" data-c="${E(c.n)}">Open in Sources</button>` : ''}</section>`}
      ${dujCard(c)}</div><div style="display:grid;gap:18px;align-content:start">${techContacts(c)}${casesCard(c, 4)}</div></div>`;
}
