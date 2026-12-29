// Engagement, made to be the best page in ORBIT (15 Dec 2026: "the WOW factor"): the hero card, the renewal radar, the biggest wins,
// each customer's parts as small glowing bars, and the panel with its ring, spider and path to Engaged. Present uses the same pieces (present.js).
// The scoring itself is in engagement.js. Everything is ORBIT's own look and theme colours (cards, eyebrow, pills, btn); red, amber and green glow.

// SAMPLE: nothing saves engagement scores yet, so where each customer was on Monday and on the 1st is made up from their name, the same every time.
// TO MAKE IT REAL: save one engagement score a day, the way OrbitStore.Trend() does for technical health, and read it here
function engPast(c, p, g) {
  let h = 11; for (const ch of c.n + p) h = (h * 31 + ch.charCodeAt(0)) >>> 0;
  const pick = (shift, lo, hi) => lo + ((h >>> shift) % (hi - lo + 1)), clamp = (v) => Math.min(100, Math.max(0, v));
  return { week: clamp(g.score - pick(0, -7, 9)), month: clamp(g.score - pick(9, -12, 16)) };
}
// Every scored customer on one platform: c the customer, g their score (engOf), past where they were
const engRows = (p) => CUST.filter((c) => c.plats.includes(p)).map((c) => { const g = engOf(c, p); return g && { c, g, past: engPast(c, p, g) }; }).filter(Boolean);
// Moved a band since Monday: 1 up, -1 down, 0 the same
const engMove = (r) => Math.sign(BANDRANK[r.g.band] - BANDRANK[healthLvl(r.past.week)]);
// At risk: renewing within 90 days and not yet Engaged. In the danger zone: that, and in the red
const engRisk = (r) => r.c.ren <= 90 && r.g.band !== 'g', engDanger = (r) => r.c.ren <= 90 && r.g.band === 'r';
// What to call the renewals at risk. "At risk" only when somebody is in the radar's danger zone. If they're all in its Watch zone, they're "to watch", so the two never disagree
const engRiskWord = (b) => (b.risk.length && !b.danger.length ? 'to watch' : 'at risk');
// The sums for the hero card and Present's Engagement slide
function engSums(rows) {
  const n = (b) => rows.filter((r) => r.g.band === b).length;
  return { rows, r: n('r'), a: n('a'), g: n('g'), avg: rows.length ? Math.round(rows.reduce((s, r) => s + r.g.score, 0) / rows.length) : null,
    week: rows.length ? Math.round(rows.reduce((s, r) => s + r.g.score - r.past.week, 0) / rows.length) : null,
    up: rows.filter((r) => engMove(r) > 0), down: rows.filter((r) => engMove(r) < 0), risk: rows.filter(engRisk), danger: rows.filter(engDanger) };
}
const ENG_SHORT = { 'Active people': 'People', 'Self-sufficiency': 'Self-sufficiency', Reports: 'Reports', 'Using what they own': 'Modules', 'Licence management': 'Licences', 'Set-up depth': 'Set-up', 'Inventory reporting': 'Inventory' };
// The work behind each part, as the headline of a "biggest win"
const ENG_WIN = { 'Active people': 'Get more of their people signing in', 'Self-sufficiency': 'Hand the routine work to their own team', Reports: 'Get their monthly reports running',
  'Using what they own': 'Switch on the modules they already own', 'Licence management': 'Finish their licence and agreement imports', 'Set-up depth': 'Set up organisation, custom fields and quarantine', 'Inventory reporting': 'Get their Snow agents reporting again' };
const bandWord = (b) => ENG_WORDS[BANDRANK[b]];
// A score's ceiling while their inventory is out of date (the same rule as engScore)
const engCap = (g) => (g.inv < 0.25 ? 49 : g.inv < INV_LINE ? 74 : 100);
// Doing the to-do list in order: the score after each step. Until the inventory is fixed, nothing lifts it past the ceiling
function engPath(g) {
  let s = g.score, open = !g.held; const cap = engCap(g);
  return g.todo.map((t) => { if (t.part === 'Inventory reporting') open = true; s = Math.min(open ? 100 : cap, s + t.n); return { ...t, to: s }; });
}

/* ---------- the hero card: the platform's average, its week, the bands (they filter the list), who moved, and renewals at risk ---------- */
function engHero(T, p, b) {
  const f = S.lf || 'all';
  const seg = (k, v) => (v ? `<i class="fill ${k}" style="flex:${v}" title="${v} ${bandWord(k).toLowerCase()}"></i>` : '');
  const move = (list, up) => { const k = up ? 'up' : 'down'; return list.length ? `<button class="${k}" data-lf="${k}" aria-pressed="${f === k}" aria-label="${list.length} moved ${k} a band — show ${list.length === 1 ? 'it' : 'them'}">${up ? '▲' : '▼'} <b>${list.length}</b> moved ${k} a band</button>` : ''; };
  return `<section class="card bh eh reveal" style="--i:1">
    <div class="bh-main">
      <div class="eyebrow tc">${E(p)} engagement · ${plural(b.rows.length, 'customer')} scored${smp('sample history')}</div>
      <div class="bh-score"><b class="display">${b.avg == null ? '—' : b.avg}</b><span>average engagement</span>${deltaChip(b.week)}</div>
      <div class="bh-bar" role="img" aria-label="${b.r} low engagement, ${b.a} need attention, ${b.g} engaged">${b.rows.length ? seg('r', b.r) + seg('a', b.a) + seg('g', b.g) : '<i class="none" style="flex:1"></i>'}</div>
      <div class="tsum">${RBANDS.map((k, i) => `<button data-lf="${k}" class="${f === k ? 'on' : ''}" aria-pressed="${f === k}"><span class="dot ${k}"></span><b class="display">${b[k]}</b><span>${ENG_WORDS[i]}</span></button>`).join('')}</div>
    </div>
    <div class="bh-side">
      <div class="bh-moves">${move(b.up, true)}${move(b.down, false) || (b.up.length ? '' : '<span>Nobody changed band this week</span>')}</div>
      <button class="eh-risk ${b.danger.length ? '' : b.risk.length ? 'watch' : 'ok'}" data-engradar="1"><b class="display">${b.risk.length}</b><span>${b.risk.length === 1 ? 'renewal' : 'renewals'} ${engRiskWord(b)}<small>renewing in 90 days, not yet engaged</small></span></button>
      ${T.k === 'tech' ? `<button class="btn" data-present="eng">${ic('play')}Present</button>` : ''}
    </div>
  </section>`;
}

/* ---------- the renewal radar: every customer by engagement (left to right) and how soon they renew (top is soonest).
   Top left is the danger zone: renewing soon and not using what they pay for. Bigger dot, bigger contract ---------- */
const RADAR_DAYS = 365;
function engRadar(rows, who = E, big = false) {
  const y = (d) => (Math.min(Math.max(d, 0), RADAR_DAYS) / RADAR_DAYS) * 100, top = Math.max(1, ...rows.map((r) => r.c.val || 0));
  const ordered = rows.slice().sort((a, b) => (b.c.val || 0) - (a.c.val || 0));   // big dots first, so small ones sit on top and can still be clicked
  const size = (r) => Math.round((big ? 18 : 13) + (big ? 26 : 17) * Math.sqrt((r.c.val || 0) / top));
  // Names show beside the dots at risk. Each tries the right, then the left, then a little higher or lower, until it's clear of the names already placed.
  // Worked out in pixels on a typical plot (the page's, or Present's bigger one), which is close enough at other widths
  const W = big ? 1180 : 860, H = big ? 520 : 340, ch = big ? 8.2 : 6.8, lh = big ? 19 : 15, put = [], spot = new Map();
  rows.filter(engRisk).sort((a, b) => a.c.ren - b.c.ren || a.g.score - b.g.score).forEach((r) => {
    const cx = (r.g.score / 100) * W, cy = (y(r.c.ren) / 100) * H, w = who(r.c.n).length * ch, gap = size(r) / 2 + 7;
    const tries = [0, -lh, lh, -2 * lh, 2 * lh].flatMap((dy) => [[1, dy], [-1, dy]]).filter(([side]) => !(side === 1 && cx + gap + w > W));
    const box = ([side, dy]) => ({ l: side === 1 ? cx + gap : cx - gap - w, r: side === 1 ? cx + gap + w : cx - gap, t: cy + dy - lh / 2, b: cy + dy + lh / 2 });
    const fit = tries.find((t) => { const b = box(t); return b.l >= 0 && !put.some((o) => b.l < o.r && b.r > o.l && b.t < o.b && b.b > o.t); }) || tries[0] || [-1, 0];
    put.push(box(fit)); spot.set(r, fit);
  });
  const dot = (r, i) => { const d = r.c.ren, s = size(r), name = who(r.c.n), at = spot.get(r);
    return `<button class="er-dot ${r.g.band}${engDanger(r) ? ' hot' : ''}${at && at[0] < 0 ? ' right' : ''}" ${big ? '' : `data-eng="${E(r.c.n)}"`} style="left:${r.g.score}%;top:${y(d)}%;--s:${s}px;--i:${i}${at ? `;--ly:${at[1]}px` : ''}" aria-label="${name}: engagement ${r.g.score}, renews in ${plural(d, 'day')}">
      <span class="er-tip"><b>${name}</b><span>Engagement ${r.g.score} · ${bandWord(r.g.band)}</span><span>Renews in ${plural(d, 'day')}${r.c.val ? ` · £${Math.round(r.c.val / 1000)}k contract` : ''}</span></span>${engRisk(r) ? `<em>${name}</em>` : ''}</button>`; };
  const gy = [[30, '30 days'], [90, '90 days'], [182, '6 months']];
  const danger = rows.filter(engDanger).length, watch = rows.filter(engRisk).length - danger;
  return `<section class="card er reveal${big ? ' big' : ''}" style="--i:2" id="engradar">
    <div class="er-h"><div><div class="eyebrow tc">Renewal radar</div><h3 class="display">Who to call before they renew</h3></div>
      <div class="er-key">${danger ? `<span class="pill r">${plural(danger, 'customer')} in the danger zone</span>` : ''}${watch ? `<span class="pill a">${plural(watch, 'customer')} to watch</span>` : ''}${danger || watch ? '' : '<span class="pill g">Nobody to worry about</span>'}<span>Bigger dot, bigger contract</span></div></div>
    <div class="er-wrap"><div class="er-y"><span style="top:0">Now</span>${gy.map(([d, l]) => `<span style="top:${y(d)}%">${l}</span>`).join('')}<span style="top:100%">A year+</span></div>
      <div class="er-plot">
        <div class="er-zone danger" style="left:0;width:50%;top:0;height:${y(90)}%"><em>Danger zone</em></div>
        <div class="er-zone watch" style="left:50%;width:25%;top:0;height:${y(90)}%"><em>Watch</em></div>
        ${[50, 75].map((v) => `<i class="er-gx" style="left:${v}%"></i>`).join('')}${gy.map(([d]) => `<i class="er-gy" style="top:${y(d)}%"></i>`).join('')}
        ${ordered.map(dot).join('')}
      </div></div>
    <div class="er-x"><span style="left:0">0</span><span style="left:50%">50</span><span style="left:75%">75</span><span style="left:100%">100</span><span class="er-axis">Engagement score →</span></div>
  </section>`;
}

/* ---------- the biggest wins: the kinds of work that would lift the most customers into a better band ---------- */
// The top three, each with who: the customers it names (those who'd move up a band, or else everyone it helps)
function engWinList(rows) {
  const m = new Map();
  rows.forEach((r) => {
    const by = {}; r.g.todo.forEach((t) => { by[t.part] = (by[t.part] || 0) + t.n; });
    Object.entries(by).forEach(([part, n]) => {
      const to = Math.min(part === 'Inventory reporting' ? 100 : engCap(r.g), r.g.score + n), gain = to - r.g.score; if (gain <= 0) return;
      const e = m.get(part) || { part, who: [], up: [], pts: 0 }; e.who.push(r.c.n); e.pts += gain;
      if (BANDRANK[healthLvl(to)] > BANDRANK[r.g.band]) e.up.push(r.c.n); m.set(part, e);
    });
  });
  return [...m.values()].filter((e) => ENG_WIN[e.part]).sort((a, b) => b.up.length - a.up.length || b.who.length - a.who.length || b.pts - a.pts).slice(0, 3)
    .map((e) => ({ ...e, key: 'win:' + e.part, names: e.up.length ? e.up : e.who }));
}
// Clicking one filters the list to exactly the customers it names (the rows carry its key in also)
function engWins(top) {
  if (!top.length) return '';
  const names = (l) => l.slice(0, 3).map(E).join(' · ') + (l.length > 3 ? ` +${l.length - 3} more` : '');
  const f = S.lf || 'all';
  return `<section class="ews reveal" style="--i:3"><h3 class="ews-h">Biggest wins<small>one kind of work, many customers better off. Click one to see who</small></h3><div class="ews-grid">${top.map((e) => {
    const n = e.names.length;
    return `<button class="card ew ${f === e.key ? 'on' : ''}" data-lf="${E(e.key)}" aria-pressed="${f === e.key}"><b class="display ew-n">${n}</b><small>${e.up.length ? `customer${n === 1 ? '' : 's'} move up a band` : `customer${n === 1 ? '' : 's'} gain points`}</small>
      <h4>${E(ENG_WIN[e.part])}</h4><span class="ew-who">${names(e.names)}</span><span class="pill g">+${Math.round(e.pts / e.who.length)} points each, on average</span></button>`; }).join('')}</div></section>`;
}

/* ---------- each row in the list: the parts as small bars, and their quickest win ---------- */
const engBars = (g) => `<span class="ebars" aria-hidden="true">${g.parts.map((p) => { const v = p.got / p.max; return `<i class="${lvl(100 * v)}" style="--v:${v.toFixed(2)}" title="${E(p.name)}: ${p.got} of ${p.max}"></i>`; }).join('')}</span>`;
const engWinText = (t) => { const s = t.t.split(': ').pop(); return s.charAt(0).toUpperCase() + s.slice(1); };
const engMid = (g) => `<span class="emid">${engBars(g)}${g.todo.length ? `<span class="ewin"><b>+${g.todo[0].n}</b>${E(engWinText(g.todo[0]))}</span>` : '<span class="ewin done">Using everything they pay for</span>'}</span>`;

/* ---------- the page ---------- */
function engView(T, p) {
  const all = CUST.filter((c) => c.plats.includes(p)), rows = engRows(p).sort((a, b) => a.g.score - b.g.score), wait = all.length - rows.length, b = engSums(rows), wins = engWinList(rows);
  if (S.lf && S.lf.startsWith('win:') && !wins.some((w) => w.key === S.lf)) S.lf = null;   // a win from another platform
  const row = (r) => ({ n: r.c.n, show: r.g.score, band: r.g.band, tags: r.g.parts.filter((x) => x.got / x.max < 0.5).map((x) => x.name), mid: engMid(r.g), also: wins.filter((w) => w.names.includes(r.c.n)).map((w) => w.key).concat(engMove(r) > 0 ? 'up' : engMove(r) < 0 ? 'down' : []),
    side: r.c.ren <= 90 ? `renews in <b class="${r.c.ren <= 30 ? 'low' : ''}">${plural(r.c.ren, 'day')}</b>` : '', open: 'data-eng' });
  return `${engHero(T, p, b)}${rows.length ? engRadar(rows) : ''}${engWins(wins)}
    <p class="engnote reveal" style="--i:4">Sample numbers until ORBIT is connected.${wait ? ` ${plural(wait, 'customer')} still being set up ${wait === 1 ? "isn't" : "aren't"} scored yet.` : ''}</p>
    ${ranked(rows.map(row), ENG_WORDS, true, true)}`;
}

/* ---------- the panel: a glowing ring, the spider of their parts, the path to Engaged, then the parts in full ---------- */
function engSpider(g) {
  const n = g.parts.length, R = 74, cx = 110, cy = 100, at = (i, k) => { const a = -Math.PI / 2 + (2 * Math.PI * i) / n; return [cx + Math.cos(a) * R * k, cy + Math.sin(a) * R * k]; };
  const ring = (k) => g.parts.map((_, i) => at(i, k).map((v) => v.toFixed(1)).join(',')).join(' ');
  const shape = g.parts.map((p, i) => at(i, Math.max(0.06, p.got / p.max)).map((v) => v.toFixed(1)).join(',')).join(' ');
  return `<svg viewBox="0 0 220 200" role="img" aria-label="Their score by part">${[1, 0.66, 0.33].map((k) => `<polygon class="web" points="${ring(k)}"/>`).join('')}
    ${g.parts.map((_, i) => { const [x, y] = at(i, 1); return `<line class="web" x1="${cx}" y1="${cy}" x2="${x.toFixed(1)}" y2="${y.toFixed(1)}"/>`; }).join('')}
    <polygon class="shape" points="${shape}"/>
    ${g.parts.map((p, i) => { const [x, y] = at(i, 1.2); return `<text x="${x.toFixed(1)}" y="${(y + 3).toFixed(1)}" text-anchor="${Math.abs(x - cx) < 8 ? 'middle' : x < cx ? 'end' : 'start'}">${E(ENG_SHORT[p.name] || p.name)}</text>`; }).join('')}</svg>`;
}
function engBody(c, p) {
  const g = engOf(c, p), past = engPast(c, p, g), r = 58, len = 2 * Math.PI * r, path = engPath(g), steps = path.slice(0, 6);
  const goal = g.score < 50 ? 50 : 75, cross = g.score < 75 ? path.findIndex((s) => s.to >= goal) : -1;
  let from = g.score;
  const segs = steps.map((s, i) => { const w = s.to - from, l = from; from = s.to; return w > 0 ? `<i class="ep-step" style="left:${l}%;width:${w}%;--i:${i}" title="Step ${i + 1}: +${w}"></i>` : ''; }).join('');
  return `<header>${custBadge(c)}<div><h2 class="display">${E(c.n)}${hotTag(c)}</h2><p>${E(p)} engagement · renews in ${plural(c.ren, 'day')}</p></div><span class="pill ${g.band} sc">${g.score}</span><button class="px" data-act="peekclose" aria-label="Close">${ic('x')}</button></header>
    <div class="pscroll ep" style="--c:${col(g.band)}">
      <div class="ep-hero">
        <div class="ep-ring"><svg viewBox="0 0 140 140" aria-hidden="true"><circle cx="70" cy="70" r="${r}" class="trk"/>${arc(70, r, g.band, g.score, 'val', `style="--len:${len};--to:${len * (1 - g.score / 100)}"`)}</svg>
          <div><b class="display">${g.score}</b><small>${bandWord(g.band)}</small>${deltaChip(g.score - past.week)}</div></div>
        <div class="ep-spider">${engSpider(g)}</div>
      </div>
      ${g.held ? `<p class="engheld">Held down because only ${Math.floor(g.inv * 100)}% of their devices are reporting. Fix that first.</p>` : ''}
      ${steps.length ? `<div class="ep-path"><h4>The path to ${goal === 75 ? 'Engaged' : 'amber'}</h4>
        <div class="ep-track"><i class="ep-now fill ${g.band}" style="width:${g.score}%"></i>${segs}<i class="ep-mark" style="left:50%"></i><i class="ep-mark g" style="left:75%"></i></div>
        <div class="ep-scale"><span style="left:50%">50</span><span style="left:75%">75 Engaged</span></div>
        <ol class="ep-steps">${steps.map((s, i) => `<li class="${i === cross ? 'cross' : ''}" style="--i:${i}"><span class="ep-num">${i + 1}</span><span class="ep-t">${E(s.t)}</span><span class="ep-pts"><b>+${s.n}</b><small>→ ${s.to}</small></span>${i === cross ? `<span class="pill ${goal === 75 ? 'g' : 'a'} ep-reach">Reaches ${goal === 75 ? 'Engaged' : 'amber'}</span>` : ''}</li>`).join('')}</ol>
        ${path.length > steps.length ? `<p class="hint">and ${plural(path.length - steps.length, 'smaller step')} after that</p>` : ''}</div>` : '<p class="hint engdone">Nothing to do. They use everything they pay for.</p>'}
      <div class="ep-parts"><h4>Where the points come from</h4><div class="thparts">${g.parts.map(thBar).join('')}</div></div>
    </div>
    <footer><button class="btn" data-act="story" data-c="${E(c.n)}">Open full page</button></footer>`;
}
document.addEventListener('click', (e) => { if (e.target.closest('[data-engradar]')) document.getElementById('engradar')?.scrollIntoView({ behavior: 'smooth', block: 'start' }); });
