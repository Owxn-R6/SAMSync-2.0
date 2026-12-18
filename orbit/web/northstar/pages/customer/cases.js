// A customer's open cases, shown on every version of their page
/* ============================================================ CUSTOMER STORY */
/* Open cases for a customer: ServiceNow (from ORBIT's engine, matched by the customer's ServiceNow ID) and Flexera vendor cases */
function casesCard(c, i) {
  if (c.ss && SAMFEED) return ssCasesCard(c, i);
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

/* A SAMSync customer's open cases, as SAMSync has them: ServiceNow's (the admin console's ServiceNow sync) and Flexera's (the Flexera case job).
   They come with SAMSync's customers every 5 minutes (src\Orbit.Web\SamSyncCustomers.cs). Each one opens on SAMSync's case page, in a new tab */
const casePri = (p) => { const m = /^(\d)/.exec(p || ''); return m ? +m[1] : 9; };
function ssCaseLink(k, text) { const h = samsyncCase(k.id); return h ? `<a href="${E(h)}" target="_blank" rel="noopener noreferrer" title="Opens this case in SAMSync, in a new tab">${text}</a>` : text; }
function ssCaseRow(k, vendor) {
  const p = casePri(k.priority), pill = p === 1 ? 'r' : p === 2 ? 'a' : '';
  const ref = !vendor && k.ref ? `<span class="cref" title="The Flexera case this one is waiting on">Flexera ${k.refId ? ssCaseLink({ id: k.refId }, E(k.ref)) : E(k.ref)}</span>` : '';
  return `<div class="case${p === 1 ? ' p1' : ''}"><div class="t"><b>${ssCaseLink(k, E(vendor ? `Flexera #${k.number}` : k.number))}</b> ${E(k.title || '')}${k.hot ? ' <span class="pill r">HOT</span>' : ''}`
    + `<small>${E(k.state || 'Open')}${k.priority ? ` · <span class="pill ${pill}">${E(k.priority.replace(/^\d\s*-\s*/, ''))}</span>` : ''}${vendor ? '' : ` · ${k.who ? E(k.who) : 'unassigned'}`}${k.updated ? ` · updated ${ago(k.updated)}` : ''}${ref ? ` · ${ref}` : ''}</small></div></div>`;
}
function ssCasesCard(c, i) {
  const shared = SAMFEED.access && SAMFEED.access.cases;
  const sn = (c.ss.cases || []).slice().sort((a, b) => casePri(a.priority) - casePri(b.priority) || (b.updated || '').localeCompare(a.updated || ''));
  const fx = c.ss.vcases || [], read = SAMFEED.at ? ` · read ${ago(SAMFEED.at)}` : '';
  const none = (what) => `<div class="case"><small>${shared ? `No open ${what} cases in SAMSync` : "SAMSync's cases aren't shared with ORBIT yet"}</small></div>`;
  return `<section class="card reveal" style="--i:${i}"><div class="card-h"><span class="tdot" style="background:#62d84e"></span><h3>ServiceNow cases</h3><small>${shared ? `${sn.length} open${read}` : 'not shared yet'}</small></div>
    ${c.sn && c.sn.id ? `<p class="snid">ServiceNow account <b>${E(c.sn.id)}</b>, through SAMSync</p>` : `<p class="snid warn">No ServiceNow account on this customer in SAMSync yet, so no cases can be matched to them.</p>`}
    <div class="cases">${sn.map((k) => ssCaseRow(k, false)).join('') || none('ServiceNow')}</div></section>
    <section class="card reveal" style="--i:${i + 1}"><div class="card-h"><span class="tdot" style="background:#ff8a3d"></span><h3>Flexera cases</h3><small>${shared ? `${fx.length} open` : 'not shared yet'}</small></div>
    <div class="cases">${fx.map((k) => ssCaseRow(k, true)).join('') || none('Flexera')}</div></section>`;
}
