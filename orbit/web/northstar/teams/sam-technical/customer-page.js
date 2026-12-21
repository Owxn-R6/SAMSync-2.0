// SAM Technical: how this team sees a customer's page
/* The same page for a customer whose technical health ORBIT isn't reading yet */
// c.th is empty here, so this page must not use it
function techUnread(c) {
  return `${emberTop(c)}<div class="crumb"><button data-act="back">${backTo()}</button> / ${E(c.n)}</div>
    <div class="chead reveal">${custBadge(c, true)}<div><h1 class="display">${E(c.n)}</h1><div class="meta">${hotPill(c)}${platPills(c)}<span class="pill">Not measured yet</span></div></div>
      <div class="acts">${presentBtn(c)}${ssOpen(c)}<button class="btn q" data-act="settings" data-c="${E(c.n)}">${ic('gear')}Settings</button></div></div>
    <div class="two"><div style="display:grid;gap:18px;align-content:start">${dujCard(c)}<section class="card reveal unread ${dujOf(c) ? 'short' : ''}" style="--i:2">${ic('plug')}<h3>${dujOf(c) ? 'No health score yet' : 'No technical health yet'}</h3><p>${dujOf(c) ? "ORBIT isn't reading this customer's inventory or agents yet." : "ORBIT isn't reading this customer's check-ins, connectors, Extenders or agents."} ${c.plats.includes('Snow Atlas') ? 'Add their Snow Atlas details in Sources' : 'Add their connections in Sources'} and their score appears here.</p>${ME.admin ? `<button class="btn" data-act="conn" data-c="${E(c.n)}">Open in Sources</button>` : ''}</section></div>
      <div style="display:grid;gap:18px;align-content:start">${techContacts(c)}${casesCard(c, 4)}${packsCard(c)}</div></div>`;
}
/* The customer page as SAM Technical sees it: only technical health, its fixes, contacts and cases. No licences or renewals. */
function techStory(c) {
  // x is their reading: parts is the five scores, fixes what to do. got is null when a part couldn't be measured
  const x = c.th, cov = x.parts.find((p) => p.key === 'coverage') || {}, ag = x.parts.find((p) => p.key === 'agents') || {};
  const s = x.agentSupport || {}, end = (s.ending || 0) + (s.unsupported || 0), todo = (x.fixes || []).filter((f) => f.level !== 'info');
  const ring = (v, label, k, sub) => { const C = 2 * Math.PI * 27; return `<div class="card ring"><svg viewBox="0 0 64 64"><circle class="bg" cx="32" cy="32" r="27"/>${arc(32, 27, k, v, 'fg', `stroke-dasharray="${C}" stroke-dashoffset="${C}" data-off="${C * (1 - Math.max(0, Math.min(100, v)) / 100)}"`)}</svg><div><b class="display">${v}${sub || ''}</b><span>${label}</span></div></div>`; };
  // How much of the agent points they got, as a percentage
  const pctAg = ag.got == null ? null : Math.floor((100 * ag.got) / ag.max);
  return `${emberTop(c)}<div class="crumb"><button data-act="back">${backTo()}</button> / ${E(c.n)}</div>
    <div class="chead reveal">${headBadge(c, thBand(x))}<div><h1 class="display">${E(c.n)}</h1><div class="meta">${hotPill(c)}${platPills(c)}<span class="pill">${(x.devices || 0).toLocaleString('en-GB')} active devices</span><span class="pill">Check-in target ${x.target}% in ${x.days || 7} days</span>${x.serviceNowId ? `<span class="pill">ServiceNow ${E(x.serviceNowId)}</span>` : ''}</div></div>
      <div class="acts">${presentBtn(c)}${ssOpen(c)}<button class="btn q" data-act="settings" data-c="${E(c.n)}">${ic('gear')}Settings</button></div></div>
    ${signedNote(c)}
    <div class="rings">${ring(x.score == null ? 0 : x.score, 'Technical health', x.band === 'green' ? 'g' : x.band === 'amber' ? 'a' : 'r')}
      ${x.reportingPct == null ? '' : ring(Math.floor(x.reportingPct), `reporting · target ${x.target}%`, x.reportingPct >= x.target ? 'g' : x.reportingPct >= x.target / 2 ? 'a' : 'r', '%')}
      ${pctAg == null ? '' : ring(pctAg, 'on a current agent', lvl(pctAg), '%')}
      <div class="card ring"><div><b class="display" style="color:${end ? 'var(--red)' : 'inherit'}">${end.toLocaleString('en-GB')}</b><span>devices on end-of-support agents</span></div></div></div>
    <div class="two">
      <div style="display:grid;gap:18px">${thCard(c)}</div>
      <div style="display:grid;gap:18px;align-content:start">
        ${techContacts(c)}
        ${casesCard(c, 4)}${packsCard(c)}
      </div>
    </div>`;
}
