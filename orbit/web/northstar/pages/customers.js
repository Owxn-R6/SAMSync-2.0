// Customers: the doors for each platform, the search and the list
/* ============================================================ other pages */
/* ============================================================ CUSTOMERS: the address book. Search, filter by platform, sort any column up or down.
   No scores here: each team's page has its own. The search looks at the customer, its contacts, the account manager and the platform. */
// The columns: [key, heading, what to sort by]. A new one also needs its value in the row below and its width in .crow (styles/17-sources.css)
const CCOLS = [['n', 'Customer', (c) => c.n], ['contact', 'Contact', (c) => (c.contacts[0] || [''])[0]], ['am', 'Account manager', (c) => c.am], ['plat', 'Platforms', (c) => c.plats.join()]];
function custList() {
  // Every word typed has to match something, in any order, so "jones contoso" finds Sarah Jones at Contoso
  const words = (S.cq || '').trim().toLowerCase().split(/\s+/).filter(Boolean), has = (s) => words.some((w) => s.toLowerCase().includes(w));
  const [key, dir] = S.cs || ['n', 1], val = CCOLS.find((x) => x[0] === key)[2];
  const hit = allCust().filter((c) => { const s = [c.n, ...c.plats, c.am, ...c.contacts.flat(), hotOf(c) ? 'hot' : ''].join(' ').toLowerCase(); return (!PLAT[S.cp] || c.plats.includes(S.cp)) && (S.cp !== 'mine' || myRoles(c).length) && (S.cp !== 'unassigned' || unassigned().includes(c)) && (S.cp !== 'hot' || hotOf(c)) && words.every((w) => s.includes(w)); })
    .sort((a, b) => (words.length && !S.cs ? has(b.n) - has(a.n) : 0) || dir * val(a).localeCompare(val(b)) || a.n.localeCompare(b.n));
  const head = `<div class="crow chead2">${CCOLS.map(([k, l]) => `<button data-csort="${k}" class="${k === key ? 'on' : ''}" title="Sort ${k === key && dir === 1 ? 'Z to A' : 'A to Z'}">${l}<i>${k === key ? (dir === 1 ? '↑' : '↓') : '↕'}</i></button>`).join('')}<span></span></div>`;
  if (!hit.length) return `<p class="tnone">${S.cq ? `No ${PLAT[S.cp] ? S.cp + ' ' : ''}customers match that search.` : 'No customers here yet.'}</p>`;
  // Show the contact that matched, or the main one
  return head + hit.map((c) => { const p = (words.length && c.contacts.find((x) => has(x[0]))) || c.contacts[0]; return `<button class="crow" style="--av:${avCol(c.n)}" data-c="${E(c.n)}" data-open="1"><span class="cname">${custBadge(c)}<b>${E(c.n)}</b>${hotTag(c)}</span><span>${p ? `${E(p[0])}<small>${E(p[1] || '')}</small>` : ''}</span><span>${E(c.am || 'Not set')}</span><span class="cplats">${platPills(c)}</span><span class="chev">›</span></button>`; }).join('');
}
/* Customers opens with a door for each platform (S.cp: null = the doors, 'all' = everyone, 'mine' = the ones you look after, 'unassigned' = SAMSync customers with nobody set (both briefing.js), 'hot' = the ones SAMSync has made HOT (samsync.js), or one platform). Searching from the doors looks through everyone */
const onPlat = (p) => allCust().filter((c) => c.plats.includes(p));
const custs = (n) => `${n} customer${n === 1 ? '' : 's'}`;
function custDoors() {
  // One door: how many customers are on that platform, and how many of those are still being set up
  const door = (key, name, what, list, col, cls) => { const s = list.filter((c) => inSetup(c) && (key === 'all' || c.added || projOf(c).p === key)).length;
    return `<button class="door ${cls || ''}" style="--tc:${col}" data-cp="${key}">${key === 'hot' ? SPARKS : ''}<span class="tdot" style="--c:${col}"></span><span class="dn"><b class="display">${name}</b><small>${what}</small></span><span class="dnum"><b class="display">${list.length}</b><small>${list.length === 1 ? 'customer' : 'customers'}${s ? ` · ${s} in setup` : ''}</small></span><span class="chev">›</span></button>`; };
  return `<div class="doors">${hotCust().length ? door('hot', 'HOT customers', 'Made HOT in SAMSync: the ones to watch closest', hotCust(), 'var(--red)', 'wide hotdoor') : ''}${Object.keys(PLAT).map((p) => door(p, p, PLAT_WHAT[p], onPlat(p), PLAT[p])).join('')}${door('all', 'All customers', 'Everyone, on any platform', allCust(), 'var(--pink)', 'wide')}${mine().length ? door('mine', 'Your customers', 'The ones you look after', mine(), 'var(--purple)', 'wide') : ''}${unassigned().length ? door('unassigned', 'Unassigned customers', 'Nobody set to look after them yet', unassigned(), 'var(--muted)', 'wide') : ''}</div>`;
}
// Doors when nothing is chosen or typed, otherwise the list
const custBody = () => (S.cp || (S.cq || '').trim() ? `<div class="card wcard">${custList()}</div>` : custDoors());
// Only the list is redrawn while typing. Redrawing the whole page would move the cursor out of the search box
const redrawCust = () => { document.getElementById('clist').innerHTML = custBody(); };
function customers() {
  const p = PLAT[S.cp] ? S.cp : '', inside = !!S.cp, add = ME.admin ? `<button class="btn q sp" data-act="conn">＋ Add a customer</button>` : '';
  return `<div class="wpage cpage">${inside ? `<div class="crumb"><button data-cp="">Customers</button> / ${p || (S.cp === 'mine' ? 'Your customers' : S.cp === 'unassigned' ? 'Unassigned customers' : S.cp === 'hot' ? 'HOT customers' : 'All customers')}</div>` : ''}
    <div class="ph reveal"><div><h1 class="display">${p ? `<span class="tdot big" style="--c:${PLAT[p]}"></span>${p}` : S.cp === 'mine' ? 'Your customers' : S.cp === 'unassigned' ? 'Unassigned customers' : S.cp === 'hot' ? 'HOT customers' : inside ? 'All customers' : 'Customers'}</h1><p>${p ? `${PLAT_WHAT[p]} · ${custs(onPlat(p).length)}` : S.cp === 'mine' ? `${custs(mine().length)} you look after` : S.cp === 'unassigned' ? `${custs(unassigned().length)} with nobody set to look after them` : S.cp === 'hot' ? `${custs(hotCust().length)} SAMSync has made HOT` : inside ? `${custs(allCust().length)}, on any platform` : 'Choose a platform, or search everyone'}</p></div>${add}</div>
    <label class="csearch reveal" style="--i:1">${ic('search')}<input id="cq" type="search" autocomplete="off" spellcheck="false" placeholder="${p ? `Search ${p} customers…` : 'Customer, contact or account manager…'}" aria-label="Find a customer" value="${E(S.cq || '')}"></label>
    <div id="clist" class="reveal" style="--i:2">${custBody()}</div></div>`;
}document.addEventListener('input', (e) => { if (e.target.id === 'cq') { S.cq = e.target.value; redrawCust(); } });
document.addEventListener('click', (e) => {
  const s = e.target.closest('[data-csort]'), p = e.target.closest('[data-cp]');
  if (s) { const [k, d] = S.cs || ['n', 1]; S.cs = [s.dataset.csort, k === s.dataset.csort ? -d : 1]; redrawCust(); document.querySelector(`[data-csort="${S.cs[0]}"]`)?.focus({ preventScroll: true }); }
  if (p) go(() => { S.cp = p.dataset.cp || null; S.cq = ''; S.cs = null; });
});
// Enter opens the top match
document.addEventListener('keydown', (e) => { if (e.target.id === 'cq' && e.key === 'Enter' && S.cq && S.cq.trim()) document.querySelector('#clist .crow[data-open]')?.click(); });
