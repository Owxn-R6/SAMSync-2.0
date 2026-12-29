// The list that Customer health and Engagement share: three totals to filter by, a search, then every customer with the worst first
/* RANK is the list on screen: rows, words (what red, amber and green are called here) and chips (true = filter buttons made from the rows' tags).
   A row has n customer, show the score as written, band r, a or g, tags the small words beside it (mid, if given, shows in their place), also more filters it answers to without a button of its own, side the words on the right, open the label that says what a click does */
let RANK = null;
const RBANDS = ['r', 'a', 'g'];
// noSum: leave out the three totals, because the page shows them already (Engagement's hero card)
function ranked(rows, words, chips, noSum) {
  RANK = { rows, words, chips };
  const n = (b) => rows.filter((x) => x.band === b).length, count = {}, f = S.lf || 'all';
  if (chips) rows.forEach((x) => x.tags.forEach((t) => { count[t] = (count[t] || 0) + 1; }));
  const btn = (k, inside) => `<button data-lf="${E(k)}" class="${f === k ? 'on' : ''}" aria-pressed="${f === k}">${inside}</button>`;
  return `${noSum ? '' : `<div class="tsum reveal" style="--i:1">${RBANDS.map((b, i) => btn(b, `<span class="dot ${b}"></span><b class="display">${n(b)}</b><span>${words[i]}</span>`)).join('')}</div>`}
    <div class="tbar reveal" style="--i:2"><div class="chips">${chips ? btn('all', 'All customers') : ''}${Object.keys(count).sort((a, b) => count[b] - count[a]).map((t) => btn(t, `${E(t)}<small>${count[t]}</small>`)).join('')}</div>
      <input class="filter" id="lq" placeholder="Find a customer…" aria-label="Find a customer" value="${E(S.lq || '')}"></div>
    <section class="card tcard reveal" style="--i:3" id="ranklist">${rankRows()}</section>`;
}
function rankRows() {
  const f = S.lf || 'all', q = (S.lq || '').trim().toLowerCase();
  const hit = RANK.rows.filter((x) => (!q || x.n.toLowerCase().includes(q)) && (f === 'all' || x.band === f || x.tags.includes(f) || (x.also || []).includes(f)));
  if (!hit.length) return `<p class="tnone">No customers match. Clear the search${RANK.chips ? ' or choose “All customers”' : f === 'all' ? '' : ', or click the total again to see everyone'}.</p>`;
  const row = (x) => `<button class="trow" ${x.open}="${E(x.n)}" data-c="${E(x.n)}"><span class="pill ${x.band} sc">${E(x.show)}</span><b>${E(x.n)}</b>${x.mid != null ? x.mid : `<span class="tags">${x.tags.map((t) => `<i>${E(t)}</i>`).join('')}</span>`}<span class="tpct">${x.side || ''}</span><span class="chev">›</span></button>`;
  // The green ones are folded away unless you searched or picked a filter, the same as SAM Technical's list
  if (f !== 'all' || q) return hit.map(row).join('');
  const ok = hit.filter((x) => x.band === 'g');
  return hit.filter((x) => x.band !== 'g').map(row).join('') + (ok.length ? `<button class="tfold" data-lfold="1" aria-expanded="${!!S.lok}"><span class="dot g"></span>${RANK.words[2]}: ${ok.length} customer${ok.length === 1 ? '' : 's'}<span class="chev ${S.lok ? 'open' : ''}">›</span></button>${S.lok ? ok.map(row).join('') : ''}` : '');
}
// Choosing a filter or searching only redraws the list, so the search box keeps what you're typing
function redrawRank() {
  const el = document.getElementById('ranklist'); if (!el) return; el.innerHTML = rankRows(); const f = S.lf || 'all';
  document.querySelectorAll('[data-lf]').forEach((b) => { b.classList.toggle('on', b.dataset.lf === f); b.setAttribute('aria-pressed', b.dataset.lf === f); });
}
document.addEventListener('input', (e) => { if (e.target.id === 'lq') { S.lq = e.target.value; redrawRank(); } });
document.addEventListener('click', (e) => {
  const lf = e.target.closest('[data-lf]');
  if (lf) { if (lf.closest('.bh')) { S.lq = ''; const q = document.getElementById('lq'); if (q) q.value = ''; } S.lf = S.lf === lf.dataset.lf ? 'all' : lf.dataset.lf; redrawRank(); }
  if (e.target.closest('[data-lfold]')) { S.lok = !S.lok; redrawRank(); }
});

/* ============================================================ CUSTOMER HEALTH, as each team sees it.
   SAM Technical has its own page (sam-technical/team-page.js). Every other team says what health means to it in health: in its team.js:
   line under the heading · words for red, amber and green · score(c), with worst: 'high' when a bigger number is worse · band(c) · show(c) the score as written, if it isn't just the number
   tags(c) what's wrong · side(c) the words on the right */
function healthPage(T) {
  const H = T.health, way = H.worst === 'high' ? -1 : 1;
  // Only those this team has a number for: a real customer has none until their source is connected
  const rows = allCust().filter((c) => H.score(c) != null).sort((a, b) => way * (H.score(a) - H.score(b))).map((c) => ({ n: c.n, show: H.show ? H.show(c) : H.score(c), band: H.band(c), tags: H.tags(c), side: H.side(c), open: 'data-open' }));
  return `<div class="teampage" style="--tc:${T.c}">${menuHead(T, 'health', H.line)}
    ${T.note ? `<div class="note reveal" style="--i:1">${ic('plug')}<span>${T.note}</span></div>` : ''}
    ${rows.length || !T.note ? ranked(rows, H.words) : ''}</div>`;   // the note says why when there is nobody to show yet
}
