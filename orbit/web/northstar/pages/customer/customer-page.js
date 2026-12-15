// A customer's page as every other team sees it, and choosing which version to show
// Which version of the page to show, tried in this order: still being set up, SAM Technical's own version, a new customer with nothing read yet, then everyone else's
function story() {
  const c = find(S.cust), cs = CASES.filter((k) => k.cust === c.n);
  if (inSetup(c)) return setupPage(c);
  if ((S.view === 'team' && S.team === 'tech') || techView()) return c.th ? techStory(c) : techUnread(c);
  if (c.added) return `<div class="crumb"><button data-act="back">${backTo()}</button> / ${E(c.n)}</div>
    <div class="chead reveal">${custBadge(c, true)}<div><h1 class="display">${E(c.n)}</h1><div class="meta">${platPills(c)}<span class="pill">${(c.th.devices || 0).toLocaleString('en-GB')} active devices</span><span class="pill">Account manager: ${E(c.am || NOAM)}</span></div></div>
      <div class="acts">${ssOpen(c)}<button class="btn q" data-act="settings" data-c="${E(c.n)}">${ic('gear')}Settings</button></div></div>
    <div class="two"><div style="display:grid;gap:18px">${thCard(c)}</div><div style="display:grid;gap:18px;align-content:start">${techContacts(c)}${casesCard(c, 4)}</div></div>`;
  // SAMPLE: the story. Contoso has its own, and the rest are built from their numbers. Each line is [source, what happened, detail, when]
  const tl = c.n === 'Contoso Ltd' ? [
    ['Today', [['ServiceNow', 'Customer replied on INC0019252', '"We restarted the service but the connector still isn\'t reporting."', '09:47'], ['Flexera', 'Flexera case #03518455 updated', 'Renewal keys request · waiting on our reply', '05:12']]],
    ['Monday', [['Snow Atlas', 'Two connectors stopped reporting', 'Last data received 08:02 from CON-01 and CON-03', '08:02'], ['ServiceNow', 'Case INC0019252 raised', 'P2 · Connector sync failing · raised by Rob in ORBIT', '10:15']]],
    ['Last week', [['Snow Atlas', 'Licence position read', 'Microsoft, Adobe and Oracle · report readiness 74/100', 'Thu'], ['Engagement', 'Health check call', 'Sarah Jones · wants a view on Microsoft true-up before renewal', 'Tue']]],
    ['November', [['Renewals', 'Renewal date confirmed', `Renews in ${c.ren} days · ${gbp(c.val)}`, '18 Nov']]],
  ] : [
    ['Today', c.err.map((e) => ['Snow Atlas', e, c.plat, '08:00']).concat(cs.map((k) => [k.src, `${k.src === 'Flexera' ? 'Flexera #' : ''}${k.id}: ${k.state}`, k.title, k.age]))],
    ['This month', [['Snow Atlas', 'Licence position read', `Report readiness ${c.rd}/100`, '2 Dec'], ['Renewals', 'Renewal date confirmed', `Renews in ${c.ren} days · ${gbp(c.val)}`, '1 Dec']]],
  ];
  // What to do next, worked out from their numbers. Each step only appears when it's true, so a healthy customer gets "Nothing urgent".
  // TO ADD ONE: copy a line. [what to do, why, button words, what the button does]
  const steps = [];
  if (c.err.length) steps.push(['Fix: ' + c.err[0], cs.length ? `Case ${cs[0].id} is open: ${cs[0].state.toLowerCase()}` : 'No case raised yet', cs.length ? 'Reply' : '', cs.length ? 'reply' : '']);
  if (c.rd < 70) steps.push([`Unblock the licence report (${c.rd}/100)`, 'Needs fresh inventory before the next read', 'Re-read', 'elp']);
  if (c.ren <= 60) steps.push([`Prepare the renewal pack: ${c.ren} days to go`, `${gbp(c.val)} renewal · account manager ${c.am}`, 'Make pack', 'pack']);
  if (!steps.length) steps.push(['Nothing urgent. Everything ORBIT can see is healthy', `Next renewal in ${c.ren} days`, 'Make QBR pack', 'pack']);
  // A score as a ring. C is the distance round the circle; after() in start.js fills it in
  const ring = (v, label, k) => { const C = 2 * Math.PI * 27; return `<div class="card ring"><svg viewBox="0 0 64 64"><circle class="bg" cx="32" cy="32" r="27"/><circle class="fg" cx="32" cy="32" r="27" stroke="${col(k)}" stroke-dasharray="${C}" stroke-dashoffset="${C}" data-off="${C * (1 - v / 100)}"/></svg><div><b class="display">${v}</b><span>${label}</span></div></div>`; };
  return `<div class="crumb"><button data-act="back">${backTo()}</button> / ${E(c.n)}</div>
    <div class="chead reveal">${custBadge(c, true)}<div><h1 class="display">${E(c.n)}</h1><div class="meta">${platPills(c)}<span class="pill">${c.dev.toLocaleString('en-GB')} devices</span><span class="pill ${c.ren <= 30 ? 'r' : c.ren <= 60 ? 'a' : ''}">Renews in ${c.ren} days · ${gbp(c.val)}</span><span class="pill">Account manager: ${E(c.am || NOAM)}</span></div></div>
      <div class="acts">${ssOpen(c)}<button class="btn q" data-act="settings" data-c="${E(c.n)}">${ic('gear')}Settings</button><button class="btn q" data-act="pack" data-c="${E(c.n)}">Make renewal pack</button></div></div>
    <div class="rings">${ring(c.t, 'Technical health', healthLvl(c.t))}${ring(c.e, 'Engagement', healthLvl(c.e))}${ring(c.rd, 'Report readiness', lvl(c.rd))}<div class="card ring"><div><b class="display grad-text">${gbp(c.save)}</b><span>could come off at renewal</span></div></div></div>
    <div class="two">
      <div style="display:grid;gap:18px">
        ${thCard(c)}
        <section class="card reveal" style="--i:2"><div class="card-h">${ic('spark')}<h3>What to do next</h3><small>ORBIT's suggestion, from every source</small></div><div class="next">${steps.map((s, i) => `<div class="step"><span class="n">${i + 1}</span><div class="t"><b>${E(s[0])}</b><small>${E(s[1])}</small></div>${s[2] ? `<button class="btn sm ${i ? 'q' : ''}" data-act="${s[3]}" data-c="${E(c.n)}">${s[2]}</button>` : ''}</div>`).join('')}</div></section>
        <section class="card reveal" style="--i:3"><div class="card-h"><h3>The story</h3><small>every source, one timeline</small></div><div class="tl">${tl.map(([d, evs]) => `<div class="day">${d}</div>${evs.map((e) => `<div class="ev" style="--c:${SC[e[0]] || 'var(--purple)'}"><div class="t"><b>${E(e[1])}</b><small>${E(e[2])}</small></div>${srcTag(e[0])}<time style="margin-left:10px">${e[3]}</time></div>`).join('')}`).join('')}</div></section>
      </div>
      <div style="display:grid;gap:18px;align-content:start">
        <section class="card reveal" style="--i:4"><div class="card-h"><h3>Contacts</h3></div>${softcatTeam(c)}<div class="facts">${c.contacts.map((p) => `<div class="person"><span class="av" style="width:30px;height:30px;font-size:11px">${p[0].split(' ').map((w) => w[0]).join('')}</span><div><b>${E(p[0])}</b><small>${E(p[1])}</small></div></div>`).join('')}</div></section>
        ${casesCard(c, 5)}
        <section class="card reveal" style="--i:6"><div class="card-h"><h3>Licences</h3><small>last read this week</small></div><div class="facts">${[['Microsoft', c.n === 'Contoso Ltd' ? 'Shortfall 120' : 'Compliant'], ['Adobe', c.rd < 60 ? 'Contracts missing' : 'Compliant'], ['Oracle', 'Surplus 4']].map((f) => `<div class="fact"><span>${f[0]}</span><b class="${/Short|missing/.test(f[1]) ? '' : ''}" style="color:${/Short|missing/.test(f[1]) ? 'var(--red)' : 'inherit'}">${f[1]}</b></div>`).join('')}</div></section>
      </div>
    </div>`;
}
