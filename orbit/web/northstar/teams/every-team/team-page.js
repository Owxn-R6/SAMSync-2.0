// The page every team has. What's on it comes from each team's team.js
// One of the numbers at the top. fmt: '' plain, 'pct' adds %, 'gbp' is money. cls: good green, up red, blank grey. who: the customers behind it, and then it can be clicked (open-numbers.js)
const kpi = (i, l, v, fmt, sub, cls, who) => { const on = who && who.rows.length, tag = on ? 'button' : 'div'; return `<${tag} class="card kpi reveal" style="--i:${2 + i}"${on ? ` data-num="${i}" title="See which customers"` : ''}><span>${l}</span>${on ? ic('chev') : ''}<b class="display" data-count="${v}" data-fmt="${fmt}">0</b><em class="${cls || ''}">${sub}</em></${tag}>`; };
// Counts each number up from 0 when the page opens
function countUp(quiet) {
  document.querySelectorAll('[data-count]').forEach((el) => { const to = +el.dataset.count, fmt = el.dataset.fmt, t0 = performance.now() - (quiet ? 1e4 : 0), d = 800;
    const f = (now) => { const p = Math.min(1, (now - t0) / d), v = to * (1 - Math.pow(1 - p, 3)); el.textContent = fmt === 'gbp' ? gbp(Math.round(v)) : Math.round(v).toLocaleString('en-GB') + (fmt === 'pct' ? '%' : ''); if (p < 1) requestAnimationFrame(f); }; requestAnimationFrame(f); });
}
// The standard page: numbers, any extra card, three lists, then the customer table. A team that needs its own layout can have its own page, the way SAM Technical and SAM Intelligence do on the next lines
function team() {
  const T = TEAMS.find((x) => x.k === S.team);
  // A choice from the team's drop-down has its own page (team-menu.js), and with none chosen it's the team's first page (main: in team.js).
  // Overview, and SAM Technical's Technical health, draw below
  const at = S.tt && T.menu.includes(S.tt) ? S.tt : T.main, sub = at && teamSub(T, at); if (sub) return sub;
  if (T.k === 'tech' && TH) return techTeam(T);
  if (T.page) return T.page(T);
  // The table shows the first 12 by that team's own order. The full list is in Customers
  const cols = T.cols, everyone = allCust(), rows = everyone.slice().sort(T.sort).slice(0, 12);
  return `<div class="teampage" style="--tc:${T.c}"><div class="ph reveal"><div><div class="eyebrow tc">Team${T.k === ME.home ? ' · yours' : ''}</div><h1 class="display">${T.n}</h1><p>${T.job}</p></div></div>
    ${T.note ? `<div class="note reveal" style="--i:1">${ic('plug')}<span>${T.note}</span></div>` : ''}
    <div class="kpis">${T.kpis().map((k, i) => kpi(i, ...k)).join('')}</div>
    ${T.extra ? T.extra() : ''}
    ${teamLists(T)}
    <details class="card cl-fold reveal" style="--i:8" data-ttable="1" ${teamView().all ? 'open' : ''}><summary><h3>Every customer, as ${T.n} sees them</h3><span>${rows.length < everyone.length ? `the first ${rows.length} of ${everyone.length}` : rows.length}</span><i class="chev">›</i></summary><div class="cl-in">
      <table class="tbl"><tr><th scope="col">Customer</th>${cols.map((c) => `<th scope="col">${c[0]}</th>`).join('')}</tr>${rows.map((c) => { const nm = c.n || c.name; return `<tr class="go" data-c="${E(nm)}" data-open="1"><td><b>${E(nm)}</b>${c.platform ? `<br><small style="color:var(--muted)">${c.platform}</small>` : ''}</td>${cols.map((k) => `<td>${k[1](c)}</td>`).join('')}</tr>`; }).join('')}</table>${rows.length < everyone.length ? '<button class="cl-more" data-view="customers" data-cp="all">See all in Customers</button>' : ''}</div></details></div>`;
}

/* ---------- its three lists, one at a time (22 Dec 2026: "clean, not messy") ---------- */
// at: the list that's showing · all: the customer table is unfolded, more: the list shows everybody, not just the first few. It starts again for each team
const teamView = () => (S.tw && S.tw.k === S.team ? S.tw : (S.tw = { k: S.team, at: null, all: false }));
// Until somebody chooses, it's the first list with anything in it
const teamAt = (L) => { const v = teamView(); return v.at == null ? Math.max(0, L.findIndex((a) => a[2].length)) : v.at; };
// The small number on each tab is how many are in that list, so nobody has to open an empty one to find out
function teamLists(T) {
  const L = T.areas(), at = teamAt(L);
  return `<div class="cl-tabs reveal" style="--i:6" role="tablist" aria-label="${E(T.n)}">${L.map((a, i) => `<button role="tab" id="tt-${i}" data-ttab="${i}" aria-selected="${i === at}" aria-controls="tpanel" tabindex="${i === at ? 0 : -1}">${a[0]}<small>${a[2].length}</small></button>`).join('')}</div>
    <section class="card cl-list reveal" style="--i:7" id="tpanel" role="tabpanel" aria-labelledby="tt-${at}">${teamRows(L[at])}</section>`;
}
// A row can be clicked when it names a real customer, as the fifth thing in the row or else the first
function teamRows([, what, rows]) {
  const { more } = teamView();
  const row = (r) => { const c = find(r[4] || r[0]), tag = c ? 'button' : 'div'; return `<${tag} class="cl-row ${c ? '' : 'static'}" ${c ? `data-c="${E(c.n)}" data-open="1"` : ''}>${c && c.n === r[0] ? custBadge(c) : ''}<span class="cl-why"><b>${E(r[0])}</b><small>${E(r[1])}</small></span><span class="pill ${r[3] || ''}">${E(r[2])}</span>${c ? '<span class="chev">›</span>' : ''}</${tag}>`; };
  return `<header><small>${what[0].toUpperCase()}${what.slice(1)}</small></header>${(more ? rows : few(rows)).map(row).join('') || '<p class="cl-none">Nothing here right now.</p>'}${!more && few(rows).length < rows.length ? `<button class="cl-more" data-tmoreall="1">Show all ${rows.length}</button>` : ''}`;
}
document.addEventListener('click', (e) => {
  const b = e.target.closest('[data-ttab]'), box = document.getElementById('tpanel'); if (!b || !box) return; const L = teamOf(S.team).areas(), was = teamAt(L), at = +b.dataset.ttab; if (at === was) return; Object.assign(teamView(), { at, more: false });
  document.querySelectorAll('[data-ttab]').forEach((x) => { x.setAttribute('aria-selected', x === b); x.tabIndex = x === b ? 0 : -1; }); box.classList.remove('reveal'); box.setAttribute('aria-labelledby', b.id); box.innerHTML = teamRows(L[at]);
  if (!calm()) box.animate([{ opacity: 0, transform: `translateX(${at > was ? 18 : -18}px)` }, { opacity: 1, transform: 'none' }], { duration: 240, easing: EASE });
});
document.addEventListener('click', (e) => { if (!e.target.closest('[data-tmoreall]')) return; teamView().more = true; const L = teamOf(S.team).areas(), box = document.getElementById('tpanel'); box.innerHTML = teamRows(L[teamAt(L)]); box.querySelectorAll('.cl-row')[FEW]?.focus({ preventScroll: true }); });
document.addEventListener('toggle', (e) => { if (e.target.dataset && e.target.dataset.ttable) teamView().all = e.target.open; }, true);
