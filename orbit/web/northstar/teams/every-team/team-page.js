// The page every team has. What's on it comes from each team's team.js
// One of the numbers at the top. fmt: '' plain, 'pct' adds %, 'gbp' is money. cls: good green, up red, blank grey. who: the customers behind it, and then it can be clicked (open-numbers.js)
const kpi = (i, l, v, fmt, sub, cls, who) => { const on = who && who.rows.length, tag = on ? 'button' : 'div'; return `<${tag} class="card kpi reveal" style="--i:${2 + i}"${on ? ` data-num="${i}" title="See which customers"` : ''}><span>${l}</span>${on ? ic('chev') : ''}<b class="display" data-count="${v}" data-fmt="${fmt}">0</b><em class="${cls || ''}">${sub}</em></${tag}>`; };
// Counts each number up from 0 when the page opens
function countUp(quiet) {
  document.querySelectorAll('[data-count]').forEach((el) => { const to = +el.dataset.count, fmt = el.dataset.fmt, t0 = performance.now() - (quiet ? 1e4 : 0), d = 800;
    const f = (now) => { const p = Math.min(1, (now - t0) / d), v = to * (1 - Math.pow(1 - p, 3)); el.textContent = fmt === 'gbp' ? gbp(Math.round(v)) : Math.round(v).toLocaleString('en-GB') + (fmt === 'pct' ? '%' : ''); if (p < 1) requestAnimationFrame(f); }; requestAnimationFrame(f); });
}
// The standard page: numbers, any extra card, three lists, then the customer table. A team that needs its own layout can have its own page, the way SAM Technical does on the next lines
function team() {
  const T = TEAMS.find((x) => x.k === S.team);
  // A choice from the team's drop-down has its own page (team-menu.js). Anything else is the team's main page
  const sub = S.tt && T.menu.includes(S.tt) && TEAM_PAGES[S.tt](T); if (sub) return sub;
  if (T.k === 'tech' && TH) return techTeam(T);
  // The table shows the first 12 by that team's own order. The full list is in Customers
  const cols = T.cols, rows = CUST.slice().sort(T.sort).slice(0, 12);
  // A list row. It can be clicked when it names a real customer, as the fifth thing in the row or else the first
  const row = (r) => { const c = r[4] || r[0], link = !!find(c); return `<div class="li ${link ? '' : 'static'}" ${link ? `data-c="${E(c)}" data-open="1"` : ''}><div class="t"><b>${E(r[0])}</b><small>${E(r[1])}</small></div><span class="pill ${r[3] || ''}">${E(r[2])}</span></div>`; };
  return `<div class="teampage" style="--tc:${T.c}"><div class="ph reveal"><div><div class="eyebrow tc">Team${T.k === ME.home ? ' · yours' : ''}</div><h1 class="display">${T.n}</h1><p>${T.job}</p></div></div>
    ${T.note ? `<div class="note reveal" style="--i:1">${ic('plug')}<span>${T.note}</span></div>` : ''}
    <div class="kpis">${T.kpis().map((k, i) => kpi(i, ...k)).join('')}</div>
    ${T.extra ? T.extra() : ''}
    <div class="areas">${T.areas().map((a, i) => `<section class="card reveal" style="--i:${6 + i}"><div class="card-h"><h3>${a[0]}</h3></div><p class="sub">${a[1]}</p><div class="list">${a[2].map(row).join('')}</div></section>`).join('')}</div>
    <section class="card reveal" style="--i:9"><div class="card-h"><h3>Every customer, as ${T.n} sees them</h3><small>click one to open its page</small></div>
      <table class="tbl"><tr><th>Customer</th>${cols.map((c) => `<th>${c[0]}</th>`).join('')}</tr>${rows.map((c) => { const nm = c.n || c.name; return `<tr class="go" data-c="${E(nm)}" data-open="1"><td><b>${E(nm)}</b>${c.platform ? `<br><small style="color:var(--muted)">${c.platform}</small>` : ''}</td>${cols.map((k) => `<td>${k[1](c)}</td>`).join('')}</tr>`; }).join('')}</table></section></div>`;
}
