// SAM Technical: its own team page, with the customer list and the panel that slides in
/* ============================================================ SAM TECHNICAL: one calm list, one row per customer, worst first.
   Rows only say WHICH areas need work. The actual fixes are shown for one customer at a time, in the panel that slides in. */
// The areas a problem can belong to: [key, words, how its problem keys start]. The keys come from TechHealth.cs ("connector|Microsoft 365"), so a new kind of problem there needs a line here
const TAREAS = [['target', 'Below target', /^coverage\|inventory/], ['extender', 'Extenders', /^extender/], ['connector', 'Connectors', /^connector/], ['agents', 'Agents', /^agents/], ['data', 'No new data', /^arriving/]];
// The areas this customer needs work in. Problems marked info are only for noting, so they don't count
const tAreas = (x) => TAREAS.filter(([, , re]) => (x.fixes || []).some((f) => f.level !== 'info' && re.test(f.key || '')));
// [band, words, colour]. Bands come with the score: 75 and over green, 50 and over amber, under that red
const TBANDS = [['red', 'Critical', 'r'], ['amber', 'Need attention', 'a'], ['green', 'Healthy', 'g']];
// The page. TH is the health data, and S.tf is the filter: all, a band, or an area
function techTeam(T) {
  const a = (k) => TH.customers.filter((x) => tAreas(x).some((t) => t[0] === k)).length;
  const at = new Date(TH.generatedAt), when = isNaN(at) ? 'no readings yet' : 'last reading ' + at.toLocaleString('en-GB', { day: 'numeric', month: 'short', hour: '2-digit', minute: '2-digit' });
  const f = S.tf || 'all';
  // Customers counts everyone on the platform, this page only those with a reading: say both when they differ
  const read = TH.customers.length, on = onPlat('Snow Atlas').length;
  return `<div class="teampage" style="--tc:${T.c}">${menuHead(T, 'health', `${on > read ? `${read} of ${on} Snow Atlas customers set up` : plural(TH.customers.length, 'Snow Atlas customer')} · ${when}${TH.demo ? smp('demo data') : ''}`)}
    ${dujStrip()}
    ${bookHealth()}
    ${readyCard()}
    <div class="tbar reveal" style="--i:2"><div class="chips"><button data-tf="all" class="${f === 'all' ? 'on' : ''}" aria-pressed="${f === 'all'}">All customers</button>${TAREAS.filter(([k]) => a(k)).map(([k, l]) => `<button data-tf="${k}" class="${f === k ? 'on' : ''}" aria-pressed="${f === k}">${l}<small>${a(k)}</small></button>`).join('')}</div>
      <input class="filter" id="tq" placeholder="Find a customer…" aria-label="Find a customer" value="${E(S.tq || '')}">
      <span class="seg mini"><button data-tv="list" class="${S.tv !== 'table' ? 'on' : ''}">List</button><button data-tv="table" class="${S.tv === 'table' ? 'on' : ''}">Table</button></span></div>
    <section class="card tcard reveal" style="--i:3" id="tlist">${techList()}</section>${dujSection()}</div>`;
}
// The list or the table, whichever is chosen. Changing a filter or searching only redraws this
function techList() {
  const f = S.tf || 'all', q = (S.tq || '').trim().toLowerCase();
  const hit = TH.customers.filter((x) => (!q || x.name.toLowerCase().includes(q)) && (f === 'all' || x.band === f || tAreas(x).some((t) => t[0] === f)));
  if (!hit.length) return '<p class="tnone">No customers match. Clear the search or choose “All customers”.</p>';
  if (S.tv === 'table') return `<div class="tscroll"><table class="tbl"><tr><th>Customer</th>${thCols.map((c) => `<th>${c[0]}</th>`).join('')}</tr>${hit.map((x) => `<tr class="go" data-peek="${E(x.name)}"><td><b>${E(x.name)}</b></td>${thCols.map((k) => `<td>${k[1](x)}</td>`).join('')}</tr>`).join('')}</table></div>`;
  const row = (x) => `<button class="trow" data-peek="${E(x.name)}">${thScore(x)}<b>${E(x.name)}</b><span class="tags">${tAreas(x).map((t) => `<i>${t[1]}</i>`).join('')}</span><span class="tpct">${x.reportingPct == null ? '' : `<b class="${x.reportingPct < x.target ? 'low' : ''}">${Math.floor(x.reportingPct)}%</b> checking in`}</span><span class="chev">›</span></button>`;
  // The first few, worst first, then a button for the rest (few in pages/customer/fixes.js). It's cut short again when the filter or the search changes
  const some = (l, who) => { const a = S.tall ? l : few(l); return a.map(row).join('') + (a.length < l.length ? `<button class="cl-more" data-tmore="1">Show all ${l.length}${who}</button>` : ''); };
  // Healthy customers are folded away unless you searched or picked a filter
  if (f !== 'all' || q) return some(hit, '');
  const ok = hit.filter((x) => x.band === 'green'), todo = hit.filter((x) => x.band !== 'green');
  return some(todo, ' who need attention') + (ok.length ? `<button class="tfold" data-tfold="1" aria-expanded="${!!S.tok}"><span class="dot g"></span>${ok.length} healthy customer${ok.length === 1 ? '' : 's'}<small>${ok.filter((x) => tAreas(x).length).length ? `${ok.filter((x) => tAreas(x).length).length} with something to fix` : ''}</small><span class="chev ${S.tok ? 'open' : ''}">›</span></button>${S.tok ? ok.map(row).join('') : ''}` : '');
}
function redrawTech() {
  const el = document.getElementById('tlist'); if (!el) return; el.innerHTML = techList(); const f = S.tf || 'all';
  document.querySelectorAll('[data-tf]').forEach((b) => { b.classList.toggle('on', b.dataset.tf === f); b.setAttribute('aria-pressed', b.dataset.tf === f); });
  document.querySelectorAll('[data-tv]').forEach((b) => b.classList.toggle('on', b.dataset.tv === (S.tv || 'list')));
}
// The panel: this customer only. Score, the five parts, its own fixes (each with its own case), and the way to the full page.
function peekBody(c) {
  const x = c.th, cs = openSn(c).length;
  return `<header>${custBadge(c)}<div><h2 class="display">${E(c.n)}${hotTag(c)}</h2><p>${(x.devices || 0).toLocaleString('en-GB')} devices · ${cs} open ServiceNow case${cs === 1 ? '' : 's'}</p></div>${thScore(x)}<button class="px" data-act="peekclose" aria-label="Close">${ic('x')}</button></header>
    <div class="pscroll"><div class="thparts">${x.parts.map(thBar).join('')}</div>${fixList(c)}</div>
    <footer><button class="btn q" data-act="settings" data-c="${E(c.n)}">${ic('gear')}Settings</button><button class="btn" data-act="story" data-c="${E(c.n)}">Open full page</button></footer>`;
}
function openPeek(name) {
  const c = find(name); if (c && c.th) showPeek(name, peekBody(c), 'tech');
}
// Slides a panel in. kind says which one it is: 'tech' is the one above, 'eng' is Engagement's (every-team/engagement.js)
function showPeek(name, body, kind) {
  closePeek(true);
  const el = document.createElement('div'); el.id = 'peek'; el.dataset.c = name; el.dataset.kind = kind;
  el.innerHTML = `<div class="pscrim" data-act="peekclose"></div><aside role="dialog" aria-modal="true" aria-label="${E(name)}">${body}</aside>`;
  document.body.appendChild(el); el.querySelector('.px').focus({ preventScroll: true });
}
// Closes the panel and puts the keyboard back on the row it came from
// now: straight away, when the page behind it is changing too
function closePeek(now) {
  const el = document.getElementById('peek'); if (!el) return; const n = el.dataset.c; shut('peek', now); if (now) return;
  [...document.querySelectorAll('button[data-peek], button[data-eng]')].find((b) => (b.dataset.peek || b.dataset.eng) === n)?.focus({ preventScroll: true });
}
function redrawPeek() { const el = document.getElementById('peek'); if (el && el.dataset.kind === 'tech') el.querySelector('aside').innerHTML = peekBody(find(el.dataset.c)); }
document.addEventListener('input', (e) => { if (e.target.id === 'tq') { S.tq = e.target.value; S.tall = false; redrawTech(); } });
// One part of the score as a bar, and one customer's fixes: used by the panel and the full customer page
const thBar = (p) => `<div class="thp ${p.got == null ? 'na' : ''}"><div class="thl"><b>${p.name}</b><span>${p.got == null ? 'not counted' : `${p.got} / ${p.max}`}</span></div><div class="thbar">${p.got == null ? '' : `<i class="fill ${lvl((100 * p.got) / p.max)}" style="width:${(100 * p.got) / p.max}%"></i>`}</div><small>${E(p.note || '')}</small></div>`;
// What to fix, most points first. Each problem shows its case, or a button to raise one. Problems marked info can't be raised
function fixList(c) {
  const fx = c.th.fixes || []; if (!fx.length) return '';
  return `<div class="thfix"><h4>What to fix${canRaise() ? ' · one case per problem' : ''}</h4>${fx.map((f) => { const k = caseFor(c, f.key), say = k && caseLine(k);
    return `<div class="fx ${f.level}"><span class="dot ${f.level === 'red' ? 'r' : f.level === 'amber' ? 'a' : 'p'}"></span><span>${E(f.text)}${say ? `<small class="fxcase ${say[1]}">${caseSay(k, say)}</small>` : ''}</span>${f.points ? `<b>+${f.points}</b>` : ''}${canRaise() && f.key && mayRaise(c, f.key) ? `<button class="btn sm q fxraise" data-act="raisefix" data-c="${E(c.n)}" data-k="${E(f.key)}">${k ? 'Raise again' : 'Raise case'}</button>` : ''}</div>`; }).join('')}</div>`;
}
