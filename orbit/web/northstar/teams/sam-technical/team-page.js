// SAM Technical: its own team page, with the customer list and the panel that slides in
/* ============================================================ SAM TECHNICAL: the four parts of technical health across everybody, then a card for each customer, worst first.
   Pressing one of the four, a band or a platform shows only those. A card opens the customer, at the part that was picked. The pictures are in health-parts.js */
// [band, words, colour]. Bands come with the score: 75 and over green, 50 and over amber, under that red
const TBANDS = [['red', 'Critical', 'r'], ['amber', 'Need attention', 'a'], ['green', 'Healthy', 'g']];
/* EVERY FLEXERA CUSTOMER IS ON THIS PAGE, with a score or without, the way the old ORBIT had them (Rob, 23 Dec 2026): one that isn't here looks like one nobody looks after.
   Flexera's platforms are in VENDORS (shared/platforms.js), and Snow is part of Flexera. Which platforms a customer is on comes from SAMSync and the admin console's connections (SamSyncCustomers.cs) */
const flexPlats = () => VENDORS.find((v) => v[0] === 'Flexera')[3];
const flexCust = () => allCust().filter((c) => c.plats.some((p) => flexPlats().includes(p)));
// Why somebody has no score. Only a Snow Atlas reading has what a score needs, so ORBIT says so for the others instead of making one up
const whyNone = (c) => (inSetup(c) ? 'Being set up' : c.plats.includes('Snow Atlas') ? 'No Snow Atlas reading yet' : "Can't be scored yet");
// On the platform picked at the top (S.tp), or on any of them
const onTp = (c) => !S.tp || S.tp === 'all' || c.plats.includes(S.tp);
// The platforms to pick from: only those somebody is on, and none at all while everybody is on the same one
function techPlats() {
  const all = flexCust(), on = flexPlats().filter((p) => all.some((c) => c.plats.includes(p))), now = S.tp || 'all'; if (on.length < 2) return '';
  const btn = (k, l, n, col) => `<button data-tp="${E(k)}" class="${now === k ? 'on' : ''}" aria-pressed="${now === k}" style="--pc:${col}"><span class="cdot"></span>${E(l)}<small>${n}</small></button>`;
  return `<div class="engp reveal" style="--i:2" role="group" aria-label="Platform">${btn('all', 'All Flexera', all.length, 'var(--tc)')}${on.map((p) => btn(p, p, all.filter((c) => c.plats.includes(p)).length, PLAT[p])).join('')}</div>`;
}
// The four at the top, counted for the platform picked. Each is a filter too
const techTiles = () => hpTiles(TH.customers.filter((x) => onTp(find(x.name))), S.tf || 'all');
// The page. TH is the health data, S.tf is the filter (all, a band, or one of the four parts) and S.tp the platform
function techTeam(T) {
  const at = new Date(TH.generatedAt), when = isNaN(at) ? 'no readings yet' : 'last reading ' + at.toLocaleString('en-GB', { day: 'numeric', month: 'short', hour: '2-digit', minute: '2-digit' });
  const all = flexCust().length, read = TH.customers.filter((x) => x.score != null).length;
  return `<div class="teampage hp" style="--tc:${T.c}">${menuHead(T, 'health', `${plural(all, 'Flexera customer')}${read < all ? ` · ${read} with a score` : ''} · ${when}${TH.demo ? smp('demo data') : ''}`)}
    ${dujStrip()}
    <div class="hp-g reveal" style="--i:1" id="ttiles" role="group" aria-label="Show who needs help with">${techTiles()}</div>
    ${bookHealth()}
    <div class="tbar reveal" style="--i:2">${techPlats()}<span class="sp"></span>
      <input class="filter" id="tq" placeholder="Find a customer…" aria-label="Find a customer" value="${E(S.tq || '')}">
      <span class="seg mini"><button data-tv="list" class="${S.tv !== 'table' ? 'on' : ''}">Cards</button><button data-tv="table" class="${S.tv === 'table' ? 'on' : ''}">Table</button></span></div>
    <div class="reveal" style="--i:3" id="tlist">${techList()}</div>${dujSection()}</div>`;
}
// How many cards show before "Show all"
const TCARDS = 12;
// The cards or the table, whichever is chosen. Changing a filter or searching only redraws this
function techList() {
  const f = S.tf || 'all', q = (S.tq || '').trim().toLowerCase();
  const here = (c) => onTp(c) && (!q || c.n.toLowerCase().includes(q));
  const hit = TH.customers.filter((x) => here(find(x.name)) && (f === 'all' || x.band === f || (f === 'up' && bandMove(x) === 1) || (f === 'down' && bandMove(x) === -1) || (HP_PARTS.some((p) => p[0] === f) && hpNeeds(hpParts(x)[f]))));
  // Everybody else on Flexera. A filter is about a score or a problem, so they're left out of those
  const none = f === 'all' ? flexCust().filter((c) => !c.th && here(c)).sort((a, b) => a.n.localeCompare(b.n)) : [];
  if (!hit.length && !none.length) return `<section class="card tcard"><p class="tnone">${f === 'all' ? 'No customers match. Clear the search, or pick another platform.' : q ? 'No customers match. Clear the search.' : 'Nobody here needs help with this.'}</p>${f === 'all' ? '' : '<button class="cl-more" data-tf="all">Show everyone</button>'}</section>`;
  if (S.tv === 'table') return `<section class="card tcard"><div class="tscroll"><table class="tbl"><tr><th scope="col">Customer</th><th scope="col">Platforms</th>${thCols.map((c) => `<th scope="col">${c[0]}</th>`).join('')}</tr>${hit.map((x) => `<tr class="go" data-peek="${E(x.name)}"><td><b>${E(x.name)}</b></td><td>${platPills(find(x.name))}</td>${thCols.map((k) => `<td>${k[1](x)}</td>`).join('')}</tr>`).join('')}${none.map((c) => `<tr class="go" data-c="${E(c.n)}" data-open="1"><td><b>${E(c.n)}</b></td><td>${platPills(c)}</td><td><span class="pill">${whyNone(c)}</span></td>${'<td>—</td>'.repeat(thCols.length - 1)}</tr>`).join('')}</table></div></section>`;
  // The first few, worst first, then a button for the rest. It's cut short again when the filter or the search changes
  const all = S.tall || hit.length <= TCARDS + 3 ? hit : hit.slice(0, TCARDS), part = HP_PARTS.some((p) => p[0] === f) ? f : '';
  const cards = hit.length ? `<div class="hp-cs">${all.map((x) => hpCard(find(x.name), part)).join('')}</div>${all.length < hit.length ? `<button class="hp-more" data-tmore="1">Show all ${hit.length} customers</button>` : ''}` : '';
  // Those with no score come after: their platforms, why there's no score, and a click opens their page
  const bare = (c) => `<button class="trow" data-c="${E(c.n)}" data-open="1"><span class="pill sc" title="No score yet">–</span><b>${E(c.n)}</b><span class="tags">${platPills(c)}</span><span class="tpct">${whyNone(c)}</span><span class="chev">›</span></button>`, a = S.tnone ? none : few(none);
  return cards + (none.length ? `<section class="card tcard ${hit.length ? 'hp-rest' : ''}"><h4 class="tgroup">No score yet <small>Scores come from a customer's Snow Atlas readings</small></h4>${a.map(bare).join('')}${a.length < none.length ? `<button class="cl-more" data-tmore="none">Show all ${none.length} with no score yet</button>` : ''}</section>` : '');
}
function redrawTech() {
  const el = document.getElementById('tlist'); if (!el) return; el.innerHTML = techList(); const f = S.tf || 'all', p = S.tp || 'all', tiles = document.getElementById('ttiles'); if (tiles) tiles.innerHTML = techTiles();
  document.querySelectorAll('[data-tp]').forEach((b) => { b.classList.toggle('on', b.dataset.tp === p); b.setAttribute('aria-pressed', b.dataset.tp === p); });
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
// Slides a panel in. kind says which one it is: 'tech' is the one above, 'eng' is Engagement's (every-team/engagement.js), 'case' and 'list' are Team actions' (technical-actions.js)
function showPeek(name, body, kind) {
  closePeek(true);
  const el = document.createElement('div'); el.id = 'peek'; el.dataset.c = name; el.dataset.kind = kind;
  el.back = document.activeElement;   // where the keyboard goes when it shuts, for a panel that wasn't opened from a customer's row
  el.innerHTML = `<div class="pscrim" data-act="peekclose"></div><aside role="dialog" aria-modal="true" aria-label="${E(name)}">${body}</aside>`;
  document.body.appendChild(el); el.querySelector('.px').focus({ preventScroll: true });
}
// Closes the panel and puts the keyboard back on the row it came from
// now: straight away, when the page behind it is changing too
function closePeek(now) {
  const el = document.getElementById('peek'); if (!el) return; const n = el.dataset.c; shut('peek', now); if (now) return;
  ([...document.querySelectorAll('button[data-peek], button[data-eng]')].find((b) => (b.dataset.peek || b.dataset.eng) === n) || (el.back && el.back.isConnected && el.back !== document.body ? el.back : null))?.focus({ preventScroll: true });
}
function redrawPeek() { const el = document.getElementById('peek'); if (el && el.dataset.kind === 'tech') el.querySelector('aside').innerHTML = peekBody(find(el.dataset.c)); }
document.addEventListener('input', (e) => { if (e.target.id === 'tq') { S.tq = e.target.value; S.tall = S.tnone = false; redrawTech(); } });
// One part of the score as a bar, and one customer's fixes: used by the panel and the full customer page
const thBar = (p) => `<div class="thp ${p.got == null ? 'na' : ''}"><div class="thl"><b>${p.name}</b><span>${p.got == null ? 'not counted' : `${p.got} / ${p.max}`}</span></div><div class="thbar">${p.got == null ? '' : `<i class="fill ${lvl((100 * p.got) / p.max)}" style="width:${(100 * p.got) / p.max}%"></i>`}</div><small>${E(p.note || '')}</small></div>`;
// What to fix, most points first. Each problem shows its case, or a button to raise one. Problems marked info can't be raised
function fixList(c) {
  const fx = c.th.fixes || []; if (!fx.length) return '';
  return `<div class="thfix"><h4>What to fix${canRaise() ? ' · one case per problem' : ''}</h4>${fx.map((f) => { const k = caseFor(c, f.key), say = caseNote(c, f.key);
    return `<div class="fx ${f.level}"><span class="dot ${f.level === 'red' ? 'r' : f.level === 'amber' ? 'a' : 'p'}"></span><span>${E(f.text)}${say ? `<small class="fxcase ${say[1]}">${say[0]}</small>` : ''}</span>${f.points ? `<b>+${f.points}</b>` : ''}${canRaise() && f.key && mayRaise(c, f.key) ? `<button class="btn sm q fxraise" data-act="raisefix" data-c="${E(c.n)}" data-k="${E(f.key)}">${k ? 'Raise again' : 'Raise case'}</button>` : ''}</div>`; }).join('')}</div>`;
}
