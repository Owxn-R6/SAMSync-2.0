// SAMSync's customers, joined into ORBIT's own list
/* ============================================================ SAMSYNC CUSTOMERS
   In Azure, ORBIT's service reads every customer from SAMSync every 5 minutes (src\Orbit.Web\SamSyncCustomers.cs) and sends the latest read with sync.
   Each one shows in Customers on its own, with its ServiceNow ID, account manager, contacts, platforms and Intelligence analyst, marked as coming from SAMSync.
   A customer already in ORBIT with the same name or ServiceNow ID isn't added twice: SAMSync's details are added to them instead.
   Only active customers come across. Lapsed ones are counted on the Data check page under Sources. On a PC there's no feed, so nothing here changes. */
// SAMFEED: the latest read (null when there's none) · SREV: its number, so the service only sends a newer one · SAVED: what hydrate last laid over the customers
let SAMFEED = null, SREV = 0, SAVED = {};
// The read as the service sent it, or null to forget it (signing out)
function takeSamSync(f) {
  if (f === null) { SAMFEED = null; SREV = 0; }
  else if (f && Array.isArray(f.customers)) { SAMFEED = f; SREV = f.v || 0; }
  else return;
  joinSamSync();
}
// A ServiceNow sys_id is 32 letters and numbers. Anything else is the account number (ACC…)
const snFrom = (id, name) => (id ? { id, sys: /^[0-9a-f]{32}$/i.test(id) ? id : '', name, cases: 0 } : null);
// A SAMSync customer's contacts as ORBIT keeps them: [name, job, main contact?, from ServiceNow?, backup contact?], the main contact first, then the backup
const ssPeople = (r) => (r.contacts || []).filter((p) => p[0]).map((p) => [p[0], p[1] || '', !!p[2], !!p[3], !!p[4]]);
/* HOT: a customer SAMSync has made HOT, with its level, since when and why (SamSyncCustomers.cs). Made and ended in SAMSync only; ORBIT just shows it.
   KEEP IN STEP with ragColour in frontend/src/data/hotCustomers.ts: Green and Amber as they are, anything else (or no level) is Red */
const hotOf = (c) => (c && c.ss && c.ss.hot) || null;
const hotRag = (h) => (h.level === 'Green' ? 'g' : h.level === 'Amber' ? 'a' : 'r');
const hotSays = (h) => `HOT in Sync${h.level ? ` (${h.level})` : ''}${h.since ? ` since ${new Date(h.since).toLocaleDateString('en-GB', { day: 'numeric', month: 'short', year: 'numeric' })}` : ''}${h.why ? `: ${h.why}` : ''}`;
// The small HOT mark next to a customer's name in lists, and the bigger one on their page with how long it's been
const hotTag = (c) => { const h = hotOf(c); return h ? `<span class="hottag ${hotRag(h)}" title="${E(hotSays(h))}">HOT</span>` : ''; };
const FLAME = '<svg viewBox="0 0 16 16" aria-hidden="true"><path fill="#ffd36b" d="M8 .6c.5 2.3 2.3 3.6 3.4 5.3 1.4 2.1 1.4 4.6-.1 6.4A4.6 4.6 0 0 1 3.4 11c-.6-1.9.1-3.6 1.4-4.8-.1 1.3.4 2.3 1.3 2.8C5.5 6.3 6.6 3.4 8 .6Z"/><path class="core" fill="#fff6d8" d="M8.3 7.6c1.6 1.4 2.2 3 1.4 4.4a2.1 2.1 0 0 1-3.6-.3c-.3-.9.1-1.7.7-2.3.1.6.4 1 .9 1.2-.2-1.1.1-2.1.6-3Z"/></svg>';
const hotPill = (c) => { const h = hotOf(c); return h ? `<span class="hotbadge ${hotRag(h)}" title="${E(hotSays(h))}">${FLAME}HOT${h.since ? `<small>${ago(h.since).replace(' ago', '')}</small>` : ''}</span>` : ''; };
// The ember glow along the top of a HOT customer's page, in SAMSync's colour. Nothing for everybody else
const emberTop = (c) => { const h = hotOf(c); return h ? `<div class="ember ${hotRag(h)}" aria-hidden="true"></div>` : ''; };
// The sparks drifting up the HOT button on Customers. Where each one starts, and when, is in styles/14-customer-page.css
const SPARKS = `<span class="sparks" aria-hidden="true">${'<i></i>'.repeat(9)}</span>`;
const hotCust = () => allCust().filter(hotOf);
const samActive = () => (SAMFEED ? SAMFEED.customers.filter((r) => r.active && r.n) : []);
// Builds SAMC again from the latest read. hydrate runs this too, after it has reset the other customers, so nothing is joined twice
function joinSamSync() {
  // Back to their own contacts first (contacts0), in case they're no longer in SAMSync
  CUST.concat(NEWC).forEach((c) => { delete c.ss; if (c.contacts0) { c.contacts = c.contacts0; delete c.contacts0; } });
  const list = [];
  samActive().forEach((r) => {
    const key = r.n.toLowerCase(), have = CUST.concat(NEWC).find((c) => c.n.toLowerCase() === key || (r.sn && c.sn && (c.sn.id === r.sn || c.sn.sys === r.sn)));
    if (have) { have.ss = r; if (!have.sn && r.sn) have.sn = snFrom(r.sn, r.n); have.am = r.am || '';
      if (ssPeople(r).length) { have.contacts0 = have.contacts; have.contacts = ssPeople(r); }   // SAMSync's list wins while it has one, so changes there show here
      return; }
    if (list.some((c) => c.n.toLowerCase() === key)) return;   // two SAMSync accounts with one name: the first one only
    const c = newCust({ n: r.n, am: r.am, plats: r.plats || [], sn: snFrom(r.sn, r.n) });
    c.plats = c.plats.filter((p) => PLAT[p]); c.contacts = ssPeople(r); c.ss = r;
    // Their platforms and account manager are only SAMSync's (issue #24, owner decision H(b)): what's changed here is saved there as their products
    list.push(c);
  });
  SAMC.splice(0, SAMC.length, ...list);
  // Next to SAMSync their services and contacts are only SAMSync's (issue #24): the Intelligence service is its managed service, the contacts its Intelligence
  // analyst and CJT contact, and the aligned consultant its open project's. What's chosen here is saved there, and comes back with the next read
  allCust().forEach((c) => { const s = c.ss; if (!s) return;
    CSET[c.n] = { intel: !!s.managed, intelName: s.intel || '', cjt: !!s.cjt, cjtName: s.cjt || '' };
    if ((s.projects || []).some((x) => x.open && x.who)) delete ALIGN[c.n]; });   // the same project as ssProject (services-and-people.js)
  // Every SAMSync customer arrives by itself, so the made-up ones to pick from in Sources are no longer needed
  if (SAMFEED) SYNCC.splice(0, SYNCC.length);
  // Each SAMSync customer's open projects, the one setting them up first (projOf takes the first). Every team reads these, so they all see the same steps.
  // No platform (p), so linkTH never holds back a real health reading because of one
  const open = allCust().flatMap((c) => ((c.ss && c.ss.projects) || []).filter((x) => x.open).sort((a, b) => NOT_SETUP.test(a.work || '') - NOT_SETUP.test(b.work || '')).map((p) => ({ ...p, c: c.n, scope: p.name || p.work || 'Consultancy project', who: p.who || '', status: p.status || '', ss: true })));
  PROJ.splice(0, PROJ.length, ...PROJ.filter((p) => !p.ss), ...open);
}
const fromSamSync = (c) => !!(c && c.ss);

/* ---------- Moving between the two apps on the same customer. Both use the customer's id from shared.accounts
   ORBIT → SAMSync: the button on a customer's page opens their account there (SAMSync's /accounts/<id> page), in a new tab
   SAMSync → ORBIT: SAMSync links to ORBIT's index.html#account=<id>, and ORBIT opens that customer once you're signed in (enter, in sign-in.js) */
function samsyncLink(c) {
  if (!c || !c.ss || !/^[0-9a-f-]{36}$/i.test(c.ss.id || '') || !ME.samsync) return '';
  try { const u = new URL('/accounts/' + c.ss.id, ME.samsync); return u.protocol === 'https:' || u.hostname === 'localhost' ? u.href : ''; } catch (e) { return ''; }
}
// A case's page in SAMSync (/cases/<id>), the same way: only an id, only https or this PC
function samsyncCase(id) {
  if (!/^[0-9a-f-]{36}$/i.test(id || '') || !ME.samsync) return '';
  try { const u = new URL('/cases/' + id, ME.samsync); return u.protocol === 'https:' || u.hostname === 'localhost' ? u.href : ''; } catch (e) { return ''; }
}
// A project's page in Sync, by its id
const ssProjOpen = (id, cls = 'btn q') => {
  if (!/^[0-9a-f-]{36}$/i.test(id || '') || !ME.samsync) return '';
  try { const u = new URL('/consultancy/' + id, ME.samsync); return u.protocol === 'https:' || u.hostname === 'localhost' ? `<a class="${cls}" href="${E(u.href)}" target="_blank" rel="noopener noreferrer">Open in Sync ↗</a>` : ''; } catch (e) { return ''; }
};
const ssOpen = (c, cls = 'btn q') => { const h = samsyncLink(c); return h ? `<a class="${cls}" href="${E(h)}" target="_blank" rel="noopener noreferrer" title="Opens ${E(c.n)} in Sync, in a new tab">Open in Sync ↗</a>` : ''; };
// The customer SAMSync's link asked for, read once when the page opens. Only an id: nothing else from the address is used
let WANT = (/[#&]account=([0-9a-f-]{36})(?:&|$)/i.exec(location.hash) || [])[1] || '';
// Their name, once, if they're in ORBIT. The address is tidied so a refresh doesn't open them again
// CAREFUL: SAMSync's customers can arrive after sign-in (the service reads them 5 seconds after it wakes up), so until the first read is here
// the request is kept, and sync() asks again when it arrives. Giving up at sign-in left people on Home instead of the customer
function wanted() {
  if (!WANT) return '';
  const c = allCust().find((x) => x.ss && x.ss.id.toLowerCase() === WANT.toLowerCase());
  if (!c && !SAMFEED) return '';
  WANT = '';
  try { history.replaceState(null, '', location.pathname + location.search); } catch (e) { /* not allowed for a local file: harmless */ }
  return c ? c.n : '';
}

/* ---------- The Data check page (Sources): what came across from SAMSync for each customer, and what's missing */
// [heading, what it reads for a customer, which part of the read it needs]. needs: '' always readable, 'profiles' or 'projects' only once the database grant is in,
// 'none' for something SAMSync doesn't hold yet
const DCOLS = [['ServiceNow ID', (r) => r.sn, ''], ['Account manager', (r) => r.am, ''], ['Main contact', (r) => ((r.contacts || []).find((p) => p[2]) || (r.contacts || [])[0] || [])[0], ''],
  ['Platforms', (r) => (r.plats || []).join(', '), ''], ['Renews', (r) => r.renews, ''], ['Customer type', (r) => r.type, 'profiles'], ['Intelligence', (r) => r.intel, 'profiles'],
  ['Consultant', (r) => ((r.projects || []).find((p) => p.open && p.who) || {}).who, 'projects'], ['Customer Journey', (r) => r.cjt, 'profiles'], ['Delivery', () => '', 'none']];
function dataCheck() {
  const head = `<div class="crumb"><button data-srcv="">Sources</button> / Data check</div><div class="ph reveal"><div><h1 class="display">Data check</h1><p>What ORBIT has read from Sync for each customer, and what's missing</p></div></div>`;
  if (!SAMFEED) return `<div class="wpage cpage">${head}<section class="card reveal" style="--i:1"><p class="hint">This copy of ORBIT isn't next to Sync, so it has no Sync customers to check. In Azure, ORBIT reads them every 5 minutes.</p></section></div>`;
  const f = SAMFEED, acc = f.access || {}, all = f.customers || [], on = all.filter((r) => r.active), when = f.at ? new Date(f.at) : null;
  const can = (n) => !n || !!acc[n], got = (r, [, get, n]) => (n === 'none' ? 'none' : !can(n) ? 'wait' : get(r) ? 'ok' : 'miss');
  const cell = (r, d) => { const k = got(r, d), v = d[1](r); return k === 'ok' ? `<td title="${E(v)}">${E(v)}</td>` : `<td class="dmiss ${k}">${{ miss: 'Missing', wait: 'No access yet', none: 'Not in Sync' }[k]}</td>`; };
  const missing = (d) => on.filter((r) => got(r, d) === 'miss').length;
  const notes = [!f.ok && `The last read didn't work (${f.error === 'offline' ? "the database couldn't be reached" : 'something went wrong'}). These are from the read before.`,
    (!acc.profiles || !acc.projects) && "ORBIT isn't allowed to read Sync's customer profiles and projects yet, so their type, Intelligence analyst and consultant can't come across. That needs a read permission added on Sync's side.",
    'Sync has nowhere to record each customer\'s Delivery person yet.'].filter(Boolean);
  return `<div class="wpage cpage">${head}
    <div class="dsum reveal" style="--i:1"><div><b class="display">${on.length}</b><small>active customers</small></div><div><b class="display">${all.length - on.length}</b><small>lapsed, not shown</small></div><div><b class="display">${when ? when.toLocaleTimeString('en-GB', { hour: '2-digit', minute: '2-digit' }) : '—'}</b><small>last read · every 5 minutes</small></div>
      <div><b class="display">${DCOLS.filter((d) => d[2] !== 'none' && can(d[2])).reduce((n, d) => n + missing(d), 0)}</b><small>gaps to fill in Sync</small></div></div>
    ${notes.map((n) => `<p class="mline reveal" style="--i:2">${n}</p>`).join('')}
    <div class="card wcard reveal dcheck" style="--i:3">${on.length ? `<table><thead><tr><th scope="col">Customer</th>${DCOLS.map((d) => `<th scope="col">${d[0]}${can(d[2]) && d[2] !== 'none' && missing(d) ? `<small>${missing(d)} missing</small>` : ''}</th>`).join('')}</tr></thead>
      <tbody>${on.slice().sort((a, b) => a.n.localeCompare(b.n)).map((r) => `<tr><th><button class="plink" data-act="conn" data-c="${E((allCust().find((c) => c.ss === r) || r).n)}">${E(r.n)}</button></th>${DCOLS.map((d) => cell(r, d)).join('')}</tr>`).join('')}</tbody></table>` : '<p class="tnone">Sync has no active customers yet.</p>'}</div></div>`;
}
