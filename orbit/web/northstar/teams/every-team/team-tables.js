// A team's page that is one table of customers: a search beside the heading, one row each, and clicking a row opens them.
// Service score (sam-intelligence/service-page.js) and Licence positions (delivery/licence-positions.js) use it
/* TO ADD ONE: give the team a page (pages: in its team.js) that returns tablePage(T, key, read). key is the page's key in TEAM_MENU. read() gives back:
     line   the line under the heading · note a line about where the numbers come from, or nothing · foot a line under the table, or nothing · none what to say when it's empty
     grid   the columns' widths, the customer's included · cols their headings, after Customer
     rows   { c the customer, ring [score, band] or nothing, cells one for each column (tCell makes them), or off: one line instead of the cells } */
let TTAB = null;
// What's typed in the search, for the page you're on. Another page starts empty
const ttQ = (at) => (S.ttq && S.ttq.at === at ? S.ttq : (S.ttq = { at, q: '' }));
// One cell: the main words, the small words under them, and r, a or g to colour the main ones
const tCell = (b, small, k) => `<span class="${k || ''}"><b>${b}</b>${small ? `<small>${small}</small>` : ''}</span>`;
function tablePage(T, key, read) {
  const t = read(); TTAB = { read, at: `${T.k}|${key}` };
  return `<div class="teampage" style="--tc:${T.c}"><div class="cu-top reveal"><div class="tt-h"><div class="eyebrow tc">${T.n}</div><h1 class="display">${menuWord(T, key)}</h1><p>${t.line}</p></div>${t.rows.length ? `<label class="csearch">${ic('search')}<input id="ttq" type="search" autocomplete="off" spellcheck="false" placeholder="Search for a customer" aria-label="Search for a customer" value="${E(ttQ(TTAB.at).q)}"></label>` : ''}</div>
    ${t.note ? `<div class="note reveal" style="--i:1">${ic('plug')}<span>${t.note}</span></div>` : ''}
    <section class="card tt-card reveal" style="--i:2;--tt:${t.grid}" id="ttlist">${tableRows(t)}</section>${t.foot ? `<p class="tt-foot">${t.foot}</p>` : ''}</div>`;
}
function tableRows(t) {
  const q = ttQ(TTAB.at).q.trim().toLowerCase(), l = t.rows.filter((r) => r.c.n.toLowerCase().includes(q)); if (!l.length) return `<p class="tt-none" role="status">${t.rows.length ? `No customer matches “${E(q)}”.` : t.none}</p>`;
  return `<div class="tt-r tt-hd"><span>Customer</span>${t.cols.map((c) => `<span>${c}</span>`).join('')}</div>${l.map((r) => `<button class="tt-r" style="--av:${avCol(r.c.n)}" data-c="${E(r.c.n)}" data-open="1"><span class="tt-n">${r.ring ? miniRing(...r.ring) : custBadge(r.c)}<span><b>${E(r.c.n)}</b>${hotOf(r.c) ? hpHot(r.c) : ''}</span></span>${r.off ? `<span class="tt-off">${r.off}</span>` : r.cells.join('')}</button>`).join('')}`;
}
const ttDraw = () => { document.getElementById('ttlist').innerHTML = tableRows(TTAB.read()); };
document.addEventListener('input', (e) => { if (e.target.id === 'ttq') { ttQ(TTAB.at).q = e.target.value; ttDraw(); } });
// Enter opens the first one, and Escape clears the search
document.addEventListener('keydown', (e) => {
  if (e.target.id !== 'ttq' || !e.target.value) return;
  if (e.key === 'Enter') document.querySelector('#ttlist [data-open]')?.click(); else if (e.key === 'Escape') { e.preventDefault(); e.target.value = ttQ(TTAB.at).q = ''; ttDraw(); }
});
