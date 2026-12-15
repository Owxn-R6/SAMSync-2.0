// A customer's page while they are being set up, plus the contacts card
// The words on the way back, matching where they came from
const backTo = () => ({ customers: PLAT[S.cp] ? S.cp : 'Customers', work: 'Team actions', team: (TEAMS.find((x) => x.k === S.team) || {}).n }[S.view] || 'Home');
const techContacts = (c) => `<section class="card reveal" style="--i:3"><div class="card-h"><h3>Contacts</h3></div>${softcatTeam(c)}<div class="facts">${c.contacts.map((p) => `<div class="person"><span class="av" style="width:30px;height:30px;font-size:11px">${p[0].split(' ').map((w) => w[0]).join('')}</span><div><b>${E(p[0])}</b><small>${E(p[1])}</small></div></div>`).join('')}</div></section>`;
/* A customer who is still being set up: their project as SAMSync reports it. Read only, and the same for every team */
function setupPage(c) {
  // p is their project in SAMSync, or nothing if they were only just added in Sources
  const p = projOf(c), n = p ? p.tasks.length : 0;
  return `<div class="crumb"><button data-act="back">${backTo()}</button> / ${E(c.n)}</div>
    <div class="chead reveal">${custBadge(c, true)}<div><h1 class="display">${E(c.n)}</h1><div class="meta">${platPills(c)}<span class="pill setup">In setup</span></div></div>
      <div class="acts">${ssOpen(c)}<button class="btn q" data-act="settings" data-c="${E(c.n)}">${ic('gear')}Settings</button></div></div>
    <div class="two"><div style="display:grid;gap:18px;align-content:start">
      ${p ? `<section class="card reveal" style="--i:1"><div class="card-h"><h3>${E(p.scope)}</h3><small>with ${E(p.who)}</small><span class="sp"><span class="pill">${stage(p)}</span></span></div>
        <div class="sbar"><i style="width:${Math.round((100 * p.done) / n)}%"></i></div>${projFacts(p)}
        <ol class="stasks">${p.tasks.map((k, i) => `<li class="${i < p.done ? 'done' : i === p.done ? (p.wait ? 'now hold' : 'now') : ''}"><span class="pk">${i < p.done ? '✓' : ''}</span><b>${E(k)}</b><small>${i < p.done ? 'Done' : i === p.done ? E(p.wait || 'Next') : ''}</small></li>`).join('')}</ol>
        <div class="testrow"><button class="btn sm q" data-act="samsync">Open in SAMSync</button><span class="muted">Consultants work on the project there. ORBIT only shows it.</span>${p.done === n - 1 ? `<button class="demolink" data-signoff="${E(c.n)}">Demo: customer signs off ›</button>` : ''}</div></section>
      ${owesCard(p)}<section class="card reveal" style="--i:3"><div class="card-h"><h3>Between ORBIT and SAMSync</h3><small>sample until SAMSync is connected</small></div><div class="tl">${p.log.map((m) => `<div class="ev" style="--c:${m[0] === 'ORBIT' ? 'var(--pink)' : '#A06BFF'}"><div class="t"><b>${E(m[1])}</b><small>from ${m[0]}</small></div><time>${m[2]}</time></div>`).join('')}</div></section>`
      : `<section class="card reveal unread" style="--i:1">${ic('plug')}<h3>Being set up</h3><p>No data is coming in yet. Their project will show here once SAMSync sends it, and their health score appears when the data does.</p>${ME.admin ? `<button class="btn" data-act="conn" data-c="${E(c.n)}">Open in Sources</button>` : ''}</section>`}
      ${dujCard(c)}</div><div style="display:grid;gap:18px;align-content:start">${techContacts(c)}${casesCard(c, 4)}</div></div>`;
}
