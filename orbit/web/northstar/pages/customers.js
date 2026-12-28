// Customers: everybody as a card. Search, or pick HOT, a vendor or one of its platforms, and click a card to open them
/* ============================================================ CUSTOMERS (26 Dec 2026, from the mock-up Rob chose)
   One page: the search, a row of filters, and a card for everybody who matches. Choosing a filter or typing changes the cards where they are, so it's never a new page.
   S.cq is what's typed: a customer, a contact, an account manager or a platform. S.call is 1 once Show all has been pressed. S.cp is the filter:
     null or 'all' everyone · one platform's name · 'v:' and a vendor's name, for everybody on any of its platforms · 'hot' the ones Sync has made HOT ·
     'mine' the ones you look after · 'unassigned' Sync customers with nobody set (both briefing.js). Other pages open it on any of these with data-view and data-cp (start.js) */
const onPlat = (p) => allCust().filter((c) => c.plats.includes(p));
// A customer on two of a vendor's platforms counts once
const onVendor = (v) => allCust().filter((c) => c.plats.some((p) => v[3].includes(p)));
const vendorIn = () => VENDORS.find((v) => S.cp === 'v:' + v[0]) || (PLAT[S.cp] && vendorOf(S.cp)) || null;
// What a vendor's button sets: a vendor with one platform is just that platform
const vendorKey = (v) => (v[3].length === 1 ? v[3][0] : 'v:' + v[0]);
// The filter you're on: what it's called, and who's in it. Its name is also what a customer's page says to go back to (backTo)
function custPlace() {
  const v = vendorIn();
  if (S.cp === 'hot') return { n: 'HOT customers', list: hotCust() };
  if (S.cp === 'mine') return { n: 'Your customers', list: mine() };
  if (S.cp === 'unassigned') return { n: 'Unassigned customers', list: unassigned() };
  if (PLAT[S.cp]) return { n: v[3].length === 1 ? v[0] : S.cp, list: onPlat(S.cp) };
  return v ? { n: v[0], list: onVendor(v) } : { n: 'Customers', list: allCust() };
}
// Where the menu opens Customers: the filter you chose yourself, else your own when you have any, else everyone
const custStart = () => S.cpick ?? (mine().length ? 'mine' : null);
// HOT first and the hottest of those at the top, then the lowest score, then anybody with no score yet, with the ones still being set up last
const custRank = (c) => (hotOf(c) ? 0 : scored(c) ? 1 : inSetup(c) ? 3 : 2);
const custOrder = (a, b) => custRank(a) - custRank(b) || (hotOf(a) ? HOT_RANK[hotRag(hotOf(a))] - HOT_RANK[hotRag(hotOf(b))] : 0) || worstFirst(a, b);
// Every word typed has to match something, in any order, so "jones contoso" finds Sarah Jones at Contoso
const custWords = () => (S.cq || '').trim().toLowerCase().split(/\s+/).filter(Boolean);
function custHits() {
  const words = custWords(), has = (c) => { const s = [c.n, ...c.plats, c.am, ...c.contacts.flat(), hotOf(c) ? 'hot' : ''].join(' ').toLowerCase(); return words.every((w) => s.includes(w)); };
  // While you're typing, a match in the name comes before one anywhere else
  const named = (c) => words.some((w) => c.n.toLowerCase().includes(w));
  return custPlace().list.filter(has).sort((a, b) => (words.length ? named(b) - named(a) : 0) || custOrder(a, b));
}
// Their name, with what you typed picked out
function custName(n, words) {
  const low = n.toLowerCase(), w = words.filter((x) => low.includes(x)).sort((a, b) => b.length - a.length)[0]; if (!w) return E(n);
  const i = low.indexOf(w); return `${E(n.slice(0, i))}<mark>${E(n.slice(i, i + w.length))}</mark>${E(n.slice(i + w.length))}`;
}
// The small line under a name: the contact or account manager you searched for, or else the one thing most worth knowing
function custLine(c, words) {
  const far = words.filter((w) => !c.n.toLowerCase().includes(w)), hit = (s) => far.some((w) => (s || '').toLowerCase().includes(w)), p = far.length && c.contacts.find((x) => hit(x[0]));
  if (p) return `${E(p[0])}${p[1] ? `, ${E(p[1])}` : ''}`;
  if (far.length && hit(c.am)) return `Account manager ${E(c.am)}`;
  if (hotOf(c)) return hpHot(c);
  return inSetup(c) ? 'Being set up' : c.plats.length > 1 ? plural(c.plats.length, 'platform') : c.plats.length ? E(c.plats[0]) : 'No platform set';
}
const custRing = (c) => (scored(c) ? miniRing(c.th.score, thBand(c.th)) : '');
const custCard = (c, words) => `<button class="cu ${(scored(c) && thBand(c.th)) || 'n'} ${hotOf(c) ? 'hot' : ''}" style="--av:${avCol(c.n)}" data-c="${E(c.n)}" data-open="1">${custBadge(c)}<span class="cu-t"><b>${custName(c.n, words)}</b><small>${custLine(c, words)}</small></span>${custRing(c)}</button>`;
/* A HOT customer, on the HOT filter: why Sync made them HOT, when they renew, and the biggest things ORBIT can see to fix.
   Anything ORBIT doesn't know is left out, so there's never a dash or a guess */
function hotCard(c, words) {
  const h = hotOf(c), days = h.since ? Math.floor((Date.now() - Date.parse(h.since)) / 864e5) : null, d = renewsIn(c), jobs = scored(c) ? toFix(c.th) : [];
  return `<button class="cu-h" style="--av:${avCol(c.n)}" data-c="${E(c.n)}" data-open="1"><span class="cu-hh">${custBadge(c)}<span class="cu-t"><b>${custName(c.n, words)}</b><small>${days > 0 ? `HOT for ${plural(days, 'day')}` : 'HOT'}</small></span>${custRing(c)}</span>
    <span class="cu-w">${E(h.why || 'Made HOT in Sync')}</span>${d != null && d >= 0 ? `<span class="cu-r ${d <= 30 ? 'r' : d <= 60 ? 'a' : ''}"><b class="display">${plural(d, 'day')}</b> until they renew</span>` : ''}
    ${jobs.length ? `<span class="cu-j"><small>To fix <b>${jobs.length}</b></small>${jobs.slice(0, 3).map((f) => `<span><i class="dot ${f.level === 'red' ? 'r' : f.level === 'info' ? 'off' : 'a'}"></i>${E(fixWrong(f, c.th))}</span>`).join('')}</span>` : ''}</button>`;
}
// SPEED: this many cards to start with, so a book of a thousand customers opens and searches as quickly as one of fifty
const CUST_FIRST = 120;
function custBody() {
  const words = custWords(), l = custHits(), hot = S.cp === 'hot', show = S.call ? l : l.slice(0, CUST_FIRST);
  if (!l.length) return `<p class="cu-none" role="status">${words.length ? `No customer matches “${E(S.cq.trim())}”${S.cp && S.cp !== 'all' ? ' here' : ''}.` : hot ? 'Nobody is HOT.' : 'No customers here yet.'}</p>`;
  return `<div class="${hot ? 'cu-hot' : 'cu-g'}">${show.map((c) => (hot ? hotCard : custCard)(c, words)).join('')}</div>${show.length < l.length ? `<button class="cl-more" data-call="1">Show all ${l.length}</button>` : ''}`;
}
// The filters: HOT, then the vendors, then your own and the ones nobody has, when there are any. A vendor with several platforms drops them down in a second row
function custFilters() {
  const at = vendorIn(), cp = S.cp && S.cp !== 'all' ? S.cp : '', hot = hotCust().length, btn = (key, name, n, on) => `<button data-cpick="${E(key)}" class="${on ? 'on' : ''}" aria-pressed="${on}">${E(name)}<small>${n}</small></button>`;
  const own = [['mine', 'Yours', mine().length], ['unassigned', 'Nobody set', unassigned().length]].filter((x) => x[2] || cp === x[0]);
  return `${hot || cp === 'hot' ? `<button class="hot-p ${cp === 'hot' ? 'on' : ''} ${hot ? '' : 'out'}" data-cpick="hot" aria-pressed="${cp === 'hot'}" title="Made HOT in Sync">${hot ? SPARKS : ''}${FLAME}<span>HOT</span><b>${hot}</b></button>` : ''}
    <div class="seg" role="group" aria-label="Vendor">${btn('', 'Everyone', allCust().length, !cp)}${VENDORS.map((v) => btn(vendorKey(v), v[0], onVendor(v).length, at === v)).join('')}</div>
    ${own.length ? `<div class="seg" role="group" aria-label="Who looks after them">${own.map(([k, n, x]) => btn(k, n, x, cp === k)).join('')}</div>` : ''}
    ${at && at[3].length > 1 ? `<div class="seg kids" role="group" aria-label="${at[0]} platforms">${at[3].map((p) => btn(p, p, onPlat(p).length, cp === p)).join('')}</div>` : ''}`;
}
function customers() {
  return `<div class="wpage cpage"><div class="cu-top reveal"><h1 class="display">Customers</h1><label class="csearch">${ic('search')}<input id="cq" type="search" autocomplete="off" spellcheck="false" placeholder="Search for a customer" title="Search for a customer, a contact or an account manager" aria-label="Search for a customer, a contact or an account manager" value="${E(S.cq || '')}"></label>${ME.admin && !BESIDE_SAMSYNC ? '<button class="btn q" data-act="conn">＋ Add a customer</button>' : ''}</div>
    <div id="cfilt" class="cu-v reveal" style="--i:1">${custFilters()}</div>
    <div id="clist" class="reveal" style="--i:2">${custBody()}</div></div>`;
}
/* Only the cards are redrawn while typing, because redrawing the page would move the cursor out of the search box. The cards that stay glide to their new places, and new ones fade in.
   SPEED: only position and see-through-ness move, and only for cards on the screen */
function redrawCust() {
  const box = document.getElementById('clist'), cards = () => [...box.querySelectorAll('[data-c]')].slice(0, 40), was = calm() ? null : new Map(cards().map((el) => [el.dataset.c, el.getBoundingClientRect()]));
  box.classList.remove('reveal'); box.innerHTML = custBody(); if (!was) return;
  // Every place is read before anything moves, so the browser works the layout out once
  cards().map((el) => [el, was.get(el.dataset.c), el.getBoundingClientRect()]).forEach(([el, a, b]) => {
    if (b.top > innerHeight || b.bottom < 0) return;
    if (!a || a.width !== b.width) el.animate([{ opacity: 0, transform: 'scale(.97)' }, { opacity: 1, transform: 'none' }], { duration: 200, easing: 'ease-out' });
    else if (Math.abs(a.top - b.top) + Math.abs(a.left - b.left) > 1) el.animate([{ transform: `translate(${a.left - b.left}px, ${a.top - b.top}px)` }, { transform: 'none' }], { duration: 280, easing: EASE });
  });
}
document.addEventListener('input', (e) => { if (e.target.id === 'cq') { S.cq = e.target.value; S.call = false; redrawCust(); } });
document.addEventListener('click', (e) => {
  const p = e.target.closest('[data-cpick]');
  if (p) {
    // Choosing the one you're on lets it go: a platform goes back to its vendor, and anything else to everyone
    const k = p.dataset.cpick, v = vendorIn(); S.cp = k !== S.cp ? k || null : v && v[3].length > 1 && PLAT[k] ? 'v:' + v[0] : null; S.call = false; S.cpick = S.cp || 'all';
    document.getElementById('cfilt').innerHTML = custFilters(); redrawCust(); document.querySelector(`[data-cpick="${CSS.escape(k)}"]`)?.focus({ preventScroll: true }); return;
  }
  if (e.target.closest('[data-call]')) { S.call = true; redrawCust(); document.querySelectorAll('#clist [data-c]')[CUST_FIRST]?.focus({ preventScroll: true }); }
});
// Enter opens the first one, the arrows move through them, and Escape clears the search. Escape again lets go of the filter (stepBack in motion.js)
document.addEventListener('keydown', (e) => {
  const q = e.target.id === 'cq' ? e.target : null, card = !q && e.target.closest && e.target.closest('#clist [data-c]'); if (!q && !card) return;
  const l = [...document.querySelectorAll('#clist [data-c]')];
  if (q) {
    if (e.key === 'Enter' && q.value.trim()) l[0]?.click();
    else if (e.key === 'ArrowDown' && l[0]) { e.preventDefault(); l[0].focus(); }
    else if (e.key === 'Escape' && q.value) { e.preventDefault(); S.cq = q.value = ''; redrawCust(); }
    return;
  }
  const wide = l.filter((x) => x.offsetTop === l[0].offsetTop).length, d = { ArrowRight: 1, ArrowLeft: -1, ArrowDown: wide, ArrowUp: -wide }[e.key]; if (!d) return;
  e.preventDefault(); const i = l.indexOf(card) + d; if (i < 0) document.getElementById('cq').focus(); else l[i]?.focus();
});
