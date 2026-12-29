// A customer's open cases, shown on every version of their page
/* ============================================================ CUSTOMER STORY */
/* Open cases for a customer: ServiceNow (from ORBIT's engine, matched by the customer's ServiceNow ID) and Flexera vendor cases */
// The open ones: ServiceNow's, then Flexera's. x.cases has the real details when their health has been read. Without it, the sample ones are used
const snOpen = (c) => { const x = c.th; return x && x.cases ? openRaised(c.n, x.cases).concat(x.cases) : CASES.filter((k) => k.cust === c.n && k.src !== 'Flexera').map((k) => ({ number: k.id, title: k.title, state: k.state })); };
const fxOpen = (c) => CASES.filter((k) => k.cust === c.n && k.src === 'Flexera');
// A case ORBIT has just raised shows straight away, until SAMSync has read it from ServiceNow too
const ssOpenSn = (c) => (c.ss.cases || []).concat(openRaised(c.n, c.ss.cases).map((k) => ({ ...k, id: '', who: k.assignedTo, updated: k.updatedAt })));
const casesShared = () => !!(SAMFEED && SAMFEED.access && SAMFEED.access.cases);
// How many are open, or null when SAMSync doesn't share its cases with ORBIT, because then nobody knows
function casesOpen(c) {
  if (!c.ss || !SAMFEED) return snOpen(c).length + fxOpen(c).length;
  const mine = openRaised(c.n, c.ss.cases).length; return casesShared() ? ssOpenSn(c).length + (c.ss.vcases || []).length : mine || null;
}
// A ServiceNow case number, as a link when there's a page to open. Made-up cases have none, so clicking one says so
const snLink = (k) => (TH && TH.demo ? `<button type="button" data-act="samplecase">${E(k.number)}</button>` : /^https:/.test(k.url || '') ? `<a href="${E(k.url)}" target="_blank" rel="noopener noreferrer" title="Opens this case in ServiceNow, in a new tab">${E(k.number)}</a>` : E(k.number));
// A case line from What to fix (caseLine in raise-case.js) with its number clickable
const caseSay = (k, say) => E(say[0]).replace(E(k.number), () => snLink(k));
function casesCard(c, i) {
  if (c.ss && SAMFEED) return ssCasesCard(c, i);
  const x = c.th, fx = fxOpen(c), sn = snOpen(c);
  // Priority colour: 1 is red, 2 is amber
  const pr = (p) => (/^1/.test(p || '') ? 'r' : /^2/.test(p || '') ? 'a' : '');
  // Just the cases (18 Dec 2026). The account they're matched to is only mentioned when something looks wrong with it
  const odd = x && x.serviceNowId && x.serviceNowName && x.serviceNowName.toLowerCase() !== c.n.toLowerCase();
  return `<section class="card reveal" style="--i:${i}"><div class="card-h"><span class="tdot" style="background:#62d84e"></span><h3>ServiceNow cases</h3><small>${sn.length} open</small></div>
    ${odd ? `<p class="snid warn">ServiceNow calls this account “${E(x.serviceNowName)}”: check it's the right one.</p>` : x && !x.serviceNowId ? `<p class="snid warn">${E((x.casesError || 'No ServiceNow ID mapped to this customer yet.').replace(/\.$/, ''))}. Add it in Sources to see its cases.</p>` : ''}
    <div class="cases">${sn.map((k) => `<div class="case"><div class="t"><b>${snLink(k)}</b> ${E(k.title || '')}<small>${E(k.state || '')}${k.priority ? ` · <span class="pill ${pr(k.priority)}">${E(k.priority.replace(/^\d - /, ''))}</span>` : ''}${k.assignedTo ? ` · ${E(k.assignedTo)}` : ' · unassigned'}${k.updatedAt ? ` · updated ${ago(k.updatedAt)}` : ''}${k.gone ? ' · <span class="pill g">Problem gone: ready to close</span>' : ''}</small></div></div>`).join('') || '<div class="case"><small>No open cases</small></div>'}</div>${doneCases(c)}</section>
    <section class="card reveal" style="--i:${i + 1}"><div class="card-h"><span class="tdot" style="background:#ff8a3d"></span><h3>Flexera cases</h3><small>${fx.length} open</small></div><div class="cases">${fx.map((k) => `<div class="case"><div class="t"><b>Flexera #${k.id}</b> ${E(k.title)}<small>${E(k.state)} · ${k.age}</small></div></div>`).join('') || '<div class="case"><small>No open Flexera cases</small></div>'}</div></section>`;
}

/* A Sync customer's open cases, as Sync has them: ServiceNow's (the admin console's ServiceNow sync) and Flexera's (the Flexera case job).
   They come with Sync's customers every 5 minutes (src\Orbit.Web\SamSyncCustomers.cs). Each one opens in a new tab: see ssCaseLink */
const casePri = (p) => { const m = /^(\d)/.exec(p || ''); return m ? +m[1] : 9; };
// A ServiceNow case opens in ServiceNow itself. Flexera's cases, and any whose ServiceNow address isn't known, open in Sync
function ssCaseLink(k, text) { const sn = /^https:\/\//.test(k.url || ''), h = sn ? k.url : samsyncCase(k.id); return h ? `<a href="${E(h)}" target="_blank" rel="noopener noreferrer" title="Opens this case in ${sn ? 'ServiceNow' : 'Sync'}, in a new tab">${text}</a>` : text; }
// Each case shows only what the team asked for: number and title, state and who has it, when it was updated, and the Flexera cases it's waiting on.
// A Flexera case shows the customer cases it's for (issue #484). Priority isn't shown, but the most urgent still come first
function ssCaseRow(k, vendor) {
  const vl = k.vlinks || [], fr = k.for || [];
  const ref = vendor ? (fr.length ? `<span class="cref" title="The customer cases this one is for">For ${fr.map((x) => ssCaseLink(x, E(x.number))).join(', ')}</span>` : '')
    : vl.length ? `<span class="cref" title="The Flexera cases this one is waiting on">Flexera ${vl.map((x) => ssCaseLink({ id: x.id }, E(x.number))).join(', ')}</span>`
    : k.ref ? `<span class="cref" title="The Flexera case this one is waiting on">Flexera ${E(k.ref)}</span>` : '';
  return `<div class="case"><div class="t"><b>${ssCaseLink(k, E(vendor ? `Flexera #${k.number}` : k.number))}</b> ${E(k.title || '')}${k.hot ? ' <span class="pill r">HOT</span>' : ''}`
    + `<small>${E(k.state || 'Open')}${vendor ? '' : ` · ${k.who ? E(k.who) : 'unassigned'}`}${k.updated ? ` · updated ${ago(k.updated)}` : ''}${k.auto ? ` · ${raisedBy(k)}` : ''}${ref ? ` · ${ref}` : ''}</small></div></div>`;
}
/* Case drivers (issue #682): what's behind this month's cases, against the usual month of the 90 days before. Sync's cases, worked out by ORBIT's service (SamSyncCustomers.cs) */
const driversOf = (c) => (SAMFEED && c.ss && c.ss.drivers) || null;
const usualMonth = (n) => Math.round(n * 10) / 10;
const SPIKE = '<span class="pill r">Spike</span>';
function driversCard(c) {
  const d = driversOf(c); if (!d) return '';
  const row = (r) => `<div class="case"><div class="t"><b>${E(r.kind)}: ${E(r.name)}</b> ${r.spike ? SPIKE : ''}<small>${r.now} this month, usually ${usualMonth(r.avg)}</small>`
    + `${r.cases.map((k) => `<small>${ssCaseLink(k, E(k.number))} ${E(k.title || '')}</small>`).join('')}</div></div>`;
  return `<div class="cases"><div class="case"><small>${plural(d.now, 'case')} so far this month, against ${usualMonth(d.avg)} a month over the 90 days before. ${d.spike ? SPIKE : ''} A spike is at least ${d.min} cases and ${d.percent}% of the usual month. Product is known only for cases linked to a problem.</small></div>`
    + `${d.rows.map(row).join('') || '<div class="case"><small>Nothing has changed against the usual month.</small></div>'}</div>`;
}
function ssCasesCard(c, i) {
  const shared = casesShared(), sn = ssOpenSn(c).sort((a, b) => casePri(a.priority) - casePri(b.priority) || (b.updated || '').localeCompare(a.updated || ''));
  const fx = c.ss.vcases || [], read = SAMFEED.at ? ` · read ${ago(SAMFEED.at)}` : '';
  const none = (what) => `<div class="case"><small>${shared ? `No open ${what} cases in Sync` : "Sync's cases aren't shared with ORBIT yet"}</small></div>`;
  return `<section class="card reveal" style="--i:${i}"><div class="card-h"><span class="tdot" style="background:#62d84e"></span><h3>ServiceNow cases</h3><small>${shared ? `${sn.length} open${read}` : 'not shared yet'}</small></div>
    <div class="cases">${sn.map((k) => ssCaseRow(k, false)).join('') || none('ServiceNow')}</div>${doneCases(c)}</section>
    <section class="card reveal" style="--i:${i + 1}"><div class="card-h"><span class="tdot" style="background:#ff8a3d"></span><h3>Flexera cases</h3><small>${shared ? `${fx.length} open` : 'not shared yet'}</small></div>
    <div class="cases">${fx.map((k) => ssCaseRow(k, true)).join('') || none('Flexera')}</div></section>`;
}
