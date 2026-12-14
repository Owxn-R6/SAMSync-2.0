// A customer's open cases, shown on every version of their page
/* ============================================================ CUSTOMER STORY */
/* Open cases for a customer: ServiceNow (from ORBIT's engine, matched by the customer's ServiceNow ID) and Flexera vendor cases */
function casesCard(c, i) {
  // x has the real case details when their health has been read. Without it, the sample cases are shown
  const x = c.th, fx = CASES.filter((k) => k.cust === c.n && k.src === 'Flexera');
  const sn = x && x.cases ? Object.values(RAISED[c.n] || {}).concat(x.cases) : CASES.filter((k) => k.cust === c.n && k.src !== 'Flexera').map((k) => ({ number: k.id, title: k.title, state: k.state }));
  // Priority colour: 1 is red, 2 is amber
  const pr = (p) => (/^1/.test(p || '') ? 'r' : /^2/.test(p || '') ? 'a' : '');
  return `<section class="card reveal" style="--i:${i}"><div class="card-h"><span class="tdot" style="background:#62d84e"></span><h3>ServiceNow cases</h3><small>${sn.length} open</small></div>
    ${x && x.serviceNowId ? `<p class="snid">Linked to ServiceNow account <b>${E(x.serviceNowId)}</b>${x.serviceNowName ? ` (${E(x.serviceNowName)})` : ''}${x.serviceNowSysId ? `<br>Record ID <code title="${E(x.serviceNowSysId)}">${E(x.serviceNowSysId.slice(0, 8))}…</code>, so cases always match this one account` : ''}${x.serviceNowName && x.serviceNowName.toLowerCase() !== c.n.toLowerCase() ? `<br><span style="color:var(--amber)">ServiceNow calls this account “${E(x.serviceNowName)}”: check it's the right one.</span>` : ''}</p>` : x ? `<p class="snid warn">${E((x.casesError || 'No ServiceNow ID mapped to this customer yet.').replace(/\.$/, ''))}. Add it in Sources to see its cases.</p>` : ''}
    <div class="cases">${sn.map((k) => `<div class="case"><div class="t"><b>${k.url && !(TH && TH.demo) ? `<a href="${E(k.url)}" target="_blank" rel="noopener">${E(k.number)}</a>` : E(k.number)}</b> ${E(k.title || '')}<small>${E(k.state || '')}${k.priority ? ` · <span class="pill ${pr(k.priority)}">${E(k.priority.replace(/^\d - /, ''))}</span>` : ''}${k.assignedTo ? ` · ${E(k.assignedTo)}` : ' · unassigned'}${k.updatedAt ? ` · updated ${ago(k.updatedAt)}` : ''}</small></div></div>`).join('') || '<div class="case"><small>No open cases</small></div>'}</div></section>
    <section class="card reveal" style="--i:${i + 1}"><div class="card-h"><span class="tdot" style="background:#ff8a3d"></span><h3>Flexera cases</h3><small>${fx.length} open</small></div><div class="cases">${fx.map((k) => `<div class="case"><div class="t"><b>Flexera #${k.id}</b> ${E(k.title)}<small>${E(k.state)} · ${k.age}</small></div></div>`).join('') || '<div class="case"><small>No open Flexera cases</small></div>'}</div></section>`;
}
