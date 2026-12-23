// Customers: a panel for each vendor with its platforms inside, who to look at first in each, the search and the full list
/* ============================================================ other pages */
/* ============================================================ CUSTOMERS: pick a vendor or a platform, and see the few customers to look at first (22 Dec 2026: "clean, not messy").
   Everybody is one click further on, in the address book: search it, or sort any column up or down. The search looks at the customer, its contacts, the account manager and the platform. */
// The columns: [key, heading, what to sort by]. A new one also needs its value in the row below and its width in .crow (styles/17-sources.css)
const CCOLS = [['n', 'Customer', (c) => c.n], ['contact', 'Contact', (c) => (c.contacts[0] || [''])[0]], ['am', 'Account manager', (c) => c.am], ['health', 'Health', (c) => (scored(c) ? String(c.th.score).padStart(3, '0') : '')], ['plat', 'Platforms', (c) => c.plats.join()]];
function custList() {
  // Every word typed has to match something, in any order, so "jones contoso" finds Sarah Jones at Contoso
  const words = (S.cq || '').trim().toLowerCase().split(/\s+/).filter(Boolean), has = (s) => words.some((w) => s.toLowerCase().includes(w));
  const place = custPlace(), here = place && new Set(place.list);
  // Health is only a column where ORBIT has measured somebody. Anybody it hasn't is at the bottom, whichever way it's sorted, so no score never looks like the worst or the best
  const lit = (place ? place.list : allCust()).some(scored), cols = CCOLS.filter(([k]) => k !== 'health' || lit), [key, dir] = S.cs && cols.some(([k]) => k === S.cs[0]) ? S.cs : ['n', 1], val = CCOLS.find((x) => x[0] === key)[2];
  const hit = allCust().filter((c) => { const s = [c.n, ...c.plats, c.am, ...c.contacts.flat(), hotOf(c) ? 'hot' : ''].join(' ').toLowerCase(); return (!here || here.has(c)) && words.every((w) => s.includes(w)); })
    .sort((a, b) => (words.length && !S.cs ? has(b.n) - has(a.n) : 0) || (key === 'health' ? scored(b) - scored(a) : 0) || dir * val(a).localeCompare(val(b)) || a.n.localeCompare(b.n));
  const row = lit ? 'crow lit' : 'crow', way = (k) => { const back = k === key && dir === 1; return k === 'health' ? (back ? 'Best first' : 'Worst first') : `Sort ${back ? 'Z to A' : 'A to Z'}`; }; const head = `<div class="${row} chead2">${cols.map(([k, l]) => `<button data-csort="${k}" class="${k === key ? 'on' : ''}" title="${way(k)}">${l}<i>${k === key ? (dir === 1 ? '↑' : '↓') : '↕'}</i></button>`).join('')}<span></span></div>`;
  if (!hit.length) return `<p class="tnone">${S.cq ? `No ${PLAT[S.cp] || vendorIn() ? place.n + ' ' : ''}customers match that search.` : 'No customers here yet.'}</p>`;
  // Show the contact that matched, or the main one
  return head + hit.map((c) => { const p = (words.length && c.contacts.find((x) => has(x[0]))) || c.contacts[0]; return `<button class="${row}" style="--av:${avCol(c.n)}" data-c="${E(c.n)}" data-open="1"><span class="cname">${custBadge(c)}<b>${E(c.n)}</b>${hotTag(c)}</span><span>${p ? `${E(p[0])}<small>${E(p[1] || '')}</small>` : ''}</span><span>${E(c.am || 'Not set')}</span>${lit ? `<span>${scoreBar(c) || '<small>Not measured</small>'}</span>` : ''}<span class="cplats">${platPills(c)}</span><span class="chev">›</span></button>`; }).join('');
}
/* Customers opens with a panel for each vendor (VENDORS in shared/platforms.js) and a door inside it for each of that vendor's platforms. S.cp is the door you're in:
   null the doors · one platform's name · 'v:' and a vendor's name, for everybody on any of its platforms · 'all' everyone · 'mine' the ones you look after ·
   'unassigned' SAMSync customers with nobody set (both briefing.js) · 'hot' the ones SAMSync has made HOT (samsync.js). Searching from the doors looks through everyone */
const onPlat = (p) => allCust().filter((c) => c.plats.includes(p));
// A customer on two of a vendor's platforms counts once
const onVendor = (v) => allCust().filter((c) => c.plats.some((p) => v[3].includes(p)));
const vendorIn = () => VENDORS.find((v) => S.cp === 'v:' + v[0]);
const custs = (n) => `${n} customer${n === 1 ? '' : 's'}`;
// The door you're in: its name, what's under the heading, who's in it, and its colour. Nothing on the doors themselves
function custPlace() {
  const v = vendorIn(), p = PLAT[S.cp] ? S.cp : ''; let list;
  if (v) { list = onVendor(v); return { n: v[0], list, col: v[2], say: `${v[1]} · ${custs(list.length)}` }; }
  if (p) { list = onPlat(p); const own = vendorOf(p); return { n: own[3].length === 1 ? own[0] : p, list, col: PLAT[p], say: `${PLAT_WHAT[p]} · ${custs(list.length)}` }; }
  if (S.cp === 'mine') { list = mine(); return { n: 'Your customers', list, say: `${custs(list.length)} you look after` }; }
  if (S.cp === 'unassigned') { list = unassigned(); return { n: 'Unassigned customers', list, say: `${custs(list.length)} with nobody set to look after them` }; }
  if (S.cp === 'hot') { list = hotCust(); return { n: 'HOT customers', list, say: `${custs(list.length)} SAMSync has made HOT` }; }
  if (S.cp) { list = allCust(); return { n: 'All customers', list, say: `${custs(list.length)}, on any platform` }; }
  return null;
}
function custDoors() {
  // How many, and how many of those are still being set up. keys: the platforms the door is for, or nothing for everybody
  const num = (list, keys) => { const s = list.filter((c) => inSetup(c) && (!keys || (c.added && !c.ss) || keys.includes((projOf(c) || {}).p || c.plat))).length; return `<span class="dnum"><b class="display">${list.length}</b><small>${list.length === 1 ? 'customer' : 'customers'}${s ? ` · ${s} in setup` : ''}</small></span>`; };
  const door = (key, name, what, list, col, cls, keys) => `<button class="door ${cls || ''}" style="--tc:${col}" data-cp="${E(key)}">${key === 'hot' ? SPARKS : '<u></u>'}<span class="dn"><b class="display">${E(name)}</b><small>${what}</small></span>${num(list, keys)}${cls === 'kid' ? '' : '<span class="chev">›</span>'}</button>`;
  const vendor = (v) => (v[3].length === 1 ? door(v[3][0], v[0], v[1], onPlat(v[3][0]), v[2], '', v[3])
    : `<section class="vendor" style="--tc:${v[2]}" aria-label="${v[0]}"><button class="vhead" style="--tc:${v[2]}" data-cp="v:${v[0]}" title="Everyone on any ${v[0]} platform"><span class="dn"><b class="display">${v[0]}</b><small>${v[1]}</small></span>${num(onVendor(v), v[3])}<span class="chev">›</span></button>
      <div class="vkids">${v[3].map((p) => door(p, p, PLAT_WHAT[p], onPlat(p), PLAT[p], 'kid', [p])).join('')}</div></section>`);
  const more = [['all', 'All customers', 'Everyone, on any platform', allCust(), '#F06BC8'], ['mine', 'Your customers', 'The ones you look after', mine(), '#A06BFF'], ['unassigned', 'Unassigned customers', 'Nobody set to look after them yet', unassigned(), '#7d8499']].filter(([k, , , l]) => k === 'all' || l.length);
  return `${hotCust().length ? `<div class="vendors">${door('hot', 'HOT customers', 'Made HOT in SAMSync: the ones to watch closest', hotCust(), 'var(--red)', 'wide hotdoor')}</div>` : ''}<div class="vendors">${VENDORS.map(vendor).join('')}</div>
    <div class="vendors">${more.map((m, i) => door(...m, more.length % 2 && i === more.length - 1 ? 'wide' : '')).join('')}</div>`;
}
// The doors that start with a short list. The others are lists somebody looks things up in, so they open in full
const custShort = () => !!(PLAT[S.cp] || vendorIn() || S.cp === 'mine' || S.cp === 'hot');
/* Who to look at first: about five customers, each with one reason and one number, worst first (lookFirst in pages/customer/fixes.js).
   Gives back nothing when ORBIT hasn't measured anybody here and nobody is HOT. It would only be guessing, so the full list opens instead */
function custFirst() {
  const { list } = custPlace(), l = lookFirst(list), hot = S.cp === 'hot', show = few(l.rows), n = list.length;
  const all = n > show.length ? `<button class="cl-more" data-call="1">Show all ${n}</button>` : '';
  if (!l.rows.length) return l.ok ? `<section class="card cl-list cl-calm"><h2>Nothing needs you here</h2><p>${l.ok === n ? (n === 1 ? 'This customer is healthy' : `All ${n} customers are healthy`) : `${l.ok === 1 ? 'The one customer' : `All ${l.ok} customers`} ORBIT has measured ${l.ok === 1 ? 'is' : 'are'} healthy. ${l.rest} ${l.rest === 1 ? "isn't" : "aren't"} measured yet`}.</p>${few(list.filter(scored).sort(worstFirst)).map((c) => fewRow(c)).join('')}${all}</section>` : '';   // the healthy ones, lowest first: who to keep an eye on, and proof they've been looked at
  // Said out loud, so nobody thinks a short list means everybody else was checked and is fine
  const say = hot ? '' : [l.bad.length && `${l.bad.length} need${l.bad.length === 1 ? 's' : ''} attention`, l.hot.length && `${l.hot.length} ${l.bad.length ? 'more ' : ''}${l.hot.length === 1 ? 'is' : 'are'} HOT`, l.rest && `${l.rest} not measured yet`].filter(Boolean).join(' · ');
  return `<section class="card cl-list"><header><h2>${hot && show.length === n ? 'Hottest first' : 'Look at these first'}</h2><small>${say}</small></header>${show.map((c) => fewRow(c, whyThem(c, hot))).join('')}${all}</section>`;
}
// The doors when nothing is chosen or typed, then the short list, then everybody. S.call: "Show all" has been pressed
function custBody() {
  const typed = !!(S.cq || '').trim(); if (!S.cp && !typed) return custDoors();
  const first = !typed && custShort() ? custFirst() : ''; if (first && !S.call) return first;
  return `<div class="card wcard">${first ? '<button class="cl-back" data-call="">‹ Just the ones to look at first</button>' : ''}${custList()}</div>`;
}
// Only the list is redrawn while typing. Redrawing the whole page would move the cursor out of the search box
const redrawCust = () => { document.getElementById('clist').innerHTML = custBody(); };
// Inside a vendor with several platforms, or one of its platforms: a pill for each, so you can hop between them
function vendorPills() {
  const v = vendorIn() || (PLAT[S.cp] && vendorOf(S.cp)); if (!v || v[3].length < 2) return '';
  const pill = (key, name, n, col) => `<button data-cp="${E(key)}" class="${S.cp === key ? 'on' : ''}" aria-pressed="${S.cp === key}" style="--pc:${col}"><i></i>${E(name)}<small>${n}</small></button>`;
  return `<div class="vpills reveal" style="--i:1" role="group" aria-label="${v[0]} platforms">${pill('v:' + v[0], 'All ' + v[0], onVendor(v).length, v[2])}${v[3].map((p) => pill(p, p, onPlat(p).length, PLAT[p])).join('')}</div>`;
}
function customers() {
  const at = custPlace(), p = PLAT[S.cp] ? S.cp : '', v = p && vendorOf(p), add = ME.admin && !BESIDE_SAMSYNC ? `<button class="btn q sp" data-act="conn">＋ Add a customer</button>` : '';
  return `<div class="wpage cpage">${at ? `<div class="crumb"><button data-cp="">Customers</button> / ${v && v[3].length > 1 ? `<button data-cp="v:${v[0]}">${v[0]}</button> / ` : ''}${E(at.n)}</div>` : ''}
    <div class="ph reveal"><div><h1 class="display">${at ? E(at.n) : 'Customers'}</h1><p>${at ? at.say : 'Choose a vendor or one of its platforms, or search everyone'}</p></div>${add}</div>${vendorPills()}
    <label class="csearch reveal" style="--i:1">${ic('search')}<input id="cq" type="search" autocomplete="off" spellcheck="false" placeholder="${at && at.col ? `Search ${E(at.n)} customers…` : 'Customer, contact or account manager…'}" aria-label="Find a customer" value="${E(S.cq || '')}"></label>
    <div id="clist" class="reveal" style="--i:2">${custBody()}</div></div>`;
}
document.addEventListener('input', (e) => { if (e.target.id === 'cq') { S.cq = e.target.value; redrawCust(); } });
document.addEventListener('click', (e) => {
  const s = e.target.closest('[data-csort]'), p = e.target.closest('[data-cp]'), a = e.target.closest('[data-call]');
  if (s) { const [k, d] = S.cs || ['n', 1]; S.cs = [s.dataset.csort, k === s.dataset.csort ? -d : 1]; redrawCust(); document.querySelector(`[data-csort="${S.cs[0]}"]`)?.focus({ preventScroll: true }); }
  if (a) { S.call = !!a.dataset.call; redrawCust(); document.querySelector(S.call ? '.cl-back' : '.cl-more')?.focus({ preventScroll: true }); }
  // A door from another page (data-view, start.js) brings its own cp with it
  if (p && !p.dataset.view) go(() => { S.cp = p.dataset.cp || null; S.cq = ''; S.cs = null; S.call = false; });
});
// Enter opens the top match
document.addEventListener('keydown', (e) => { if (e.target.id === 'cq' && e.key === 'Enter' && S.cq && S.cq.trim()) document.querySelector('#clist .crow[data-open]')?.click(); });
