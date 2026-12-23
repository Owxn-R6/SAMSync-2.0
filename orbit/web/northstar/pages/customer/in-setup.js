// A customer's page while they are being set up, plus the contacts card
// The words on the way back, matching where they came from
const backTo = () => ({ customers: S.cp && S.cp !== 'all' ? custPlace().n : 'Customers', work: 'Team actions', team: (TEAMS.find((x) => x.k === S.team) || {}).n }[S.view] || 'Home');
const techContacts = (c) => `<section class="card reveal" style="--i:3"><div class="card-h"><h3>Contacts</h3></div>${softcatTeam(c)}${custPeople(c)}</section>`;
/* A customer who is still being set up: their project as SAMSync reports it. Read only, and the same for every team */
function setupPage(c) {
  // p is their project in SAMSync, or nothing if they were only just added in Sources
  const p = projOf(c), n = p && p.tasks ? p.tasks.length : 0;
  return `${emberTop(c)}<div class="crumb"><button data-act="back">${backTo()}</button> / ${E(c.n)}</div>
    <div class="chead reveal">${custBadge(c, true)}<div><h1 class="display">${E(c.n)}</h1><div class="meta">${hotPill(c)}${platPills(c)}<span class="pill setup">In setup</span></div></div>
      <div class="acts">${presentBtn(c)}${ssOpen(c)}<button class="btn q" data-act="settings" data-c="${E(c.n)}">${ic('gear')}Settings</button></div></div>
    <div class="two"><div style="display:grid;gap:18px;align-content:start">
      ${p && !p.tasks ? `<section class="card reveal" style="--i:1"><div class="card-h"><h3>${E(p.scope)}</h3>${p.who ? `<small>with ${E(p.who)}</small>` : ''}<span class="sp"><span class="pill">${E(stage(p))}</span></span></div>
        <div class="testrow">${ssOpen(c, 'btn sm q')}<span class="muted">Its tasks are in SAMSync, where consultants work on the project. ORBIT only shows it.</span></div></section>`
      : p ? `<section class="card reveal" style="--i:1"><div class="card-h"><h3>${E(p.scope)}</h3><small>with ${E(p.who)}</small><span class="sp"><span class="pill">${E(stage(p))}</span></span></div>
        <div class="sbar"><i class="fill p" style="width:${Math.round((100 * p.done) / n)}%"></i></div>${projFacts(p)}
        <ol class="stasks">${p.tasks.map((k, i) => `<li class="${i < p.done ? 'done' : i === p.done ? (p.wait ? 'now hold' : 'now') : ''}"><span class="pk">${i < p.done ? '✓' : ''}</span><b>${E(k)}</b><small>${i < p.done ? 'Done' : i === p.done ? E(p.wait || 'Next') : ''}</small></li>`).join('')}</ol>
        <div class="testrow">${ssOpen(c, 'btn sm q')}<span class="muted">Consultants work on the project there. ORBIT only shows it.</span>${p.done === n - 1 ? `<button class="demolink" data-signoff="${E(c.n)}">Demo: customer signs off ›</button>` : ''}</div></section>
      ${owesCard(p)}<section class="card reveal" style="--i:3"><div class="card-h"><h3>Between ORBIT and SAMSync</h3><small>sample until SAMSync is connected</small></div><div class="tl">${p.log.map((m) => `<div class="ev" style="--c:${m[0] === 'ORBIT' ? 'var(--pink)' : '#A06BFF'}"><div class="t"><b>${E(m[1])}</b><small>from ${m[0]}</small></div><time>${m[2]}</time></div>`).join('')}</div></section>`
      : `<section class="card reveal unread" style="--i:1">${ic('plug')}<h3>Being set up</h3><p>No data is coming in yet. Their project will show here once SAMSync sends it, and their health score appears when the data does.</p>${ME.admin ? `<button class="btn" data-act="conn" data-c="${E(c.n)}">Open in Sources</button>` : ''}</section>`}
      ${dujCard(c)}</div><div style="display:grid;gap:18px;align-content:start">${techContacts(c)}${casesCard(c, 4)}</div></div>`;
}
