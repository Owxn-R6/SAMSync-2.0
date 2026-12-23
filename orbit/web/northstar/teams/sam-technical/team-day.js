// SAM Technical: Team Day, how the team has done over the last 3, 6, 9 or 12 months. Full-screen slides, only for Asset Intelligence Team Days. Started from the Technical health card (book-health.js)
/* ============================================================ TEAM DAY (22 Dec 2026)
   It's shown in Present's frame (openPresent in present.js), with three differences:
     1. The people presenting are in control. Only the Back and Next buttons, the arrow keys or a clicker change the slide. Clicking the slide does nothing, and nothing moves by itself.
     2. The period at the top changes every slide, and they stay on the one they're on.
     3. The numbers are read once, when it opens (teamday in OrbitStore.cs), so they can't change halfway through.
   THE NUMBERS HAVE TO BE FAIR, because the team is judged on them:
     - A change in health is always the same customers, then and now. Somebody who joined halfway is counted as joined, never as a rise or a drop.
     - When ORBIT's scores don't go back far enough, it starts at the first day it can and says so. It never fills a gap with a guess.
     - "Fixed" is out of the cases raised in that period, so the two always go together. ORBIT's own only count once a reading shows the problem has gone,
       and only the ones SAM Technical raised: Customer Journey can raise them too (TeamDay in OrbitStore.cs).
     - A slide with nothing real to show is left out, and the first slide says why.
   SAMPLE: with no SAMSync there's nothing real to read, so the numbers are made up (tdSample) and every slide says so. Made-up customers are never mixed with real ones */

// m the period in months · d the numbers (tdRead), null until they're here · miss why they couldn't be read · n goes up each time it's opened, so a late answer is ignored
const TD = { m: 6, d: null, miss: '', n: 0 };
const TD_FOR = [[3, '3 months'], [6, '6 months'], [9, '9 months'], [12, '1 year']];
const tdLast = () => (TD.m === 12 ? 'last year' : `last ${TD.m} months`), tdAgo = () => (TD.m === 12 ? 'a year ago' : `${TD.m} months ago`);

/* ============================================================ THE SUMS. Nothing here draws anything, so tests/team-day.test.js can check it. Days are written 2026-12-22 */
// The same day some months earlier. The 31st becomes the last day of a shorter month
function tdBack(day, m) { const [y, mo, d] = day.split('-').map(Number), last = new Date(Date.UTC(y, mo - m, 0)).getUTCDate(); return new Date(Date.UTC(y, mo - 1 - m, Math.min(d, last))).toISOString().slice(0, 10); }
// The score somebody was on that day: the last one saved by then. null before their first
const tdAt = (x, day) => { let s = null; for (const p of x.days) { if (p.d > day) break; s = p.s; } return s; };
/* How scores moved. list is [{ n, days: [{ d, s }] }], oldest day first. It starts where they asked, or on the first day at least half of the customers had a score, whichever is later.
   from that day · late true when it isn't the one they asked for · same everyone with a score then and now, biggest rise first · joined how many came later · line their average, a point a week */
function tdScores(list, m, today) {
  const l = list.filter((x) => x.days.length), ask = tdBack(today, m); if (!l.length) return null;
  const half = l.map((x) => x.days[0].d).sort()[Math.ceil(l.length / 2) - 1], from = half > ask ? half : ask; if (from >= today) return null;
  const had = l.filter((x) => x.days[0].d <= from), mean = (day) => had.reduce((t, x) => t + tdAt(x, day), 0) / had.length;
  const same = had.map((x) => { const was = tdAt(x, from), now = tdAt(x, today); return { n: x.n, was, now, by: now - was }; }).sort((a, b) => b.by - a.by || b.now - a.now || a.n.localeCompare(b.n));
  const line = [{ d: today, s: mean(today) }]; for (let n = dayNo(today) - 7; n > dayNo(from); n -= 7) line.unshift({ d: dayOn(n), s: mean(dayOn(n)) }); line.unshift({ d: from, s: mean(from) });
  const was = Math.round(line[0].s), now = Math.round(line[line.length - 1].s);
  return { from, late: from > ask, same, joined: l.length - had.length, line, was, now, by: now - was, up: same.filter((x) => x.by > 0).length, down: same.filter((x) => x.by < 0).length };
}
/* Cases raised in the period, and how many of those are fixed. rows is [{ o the day it was raised, e the day it was finished or '', ok fixed? }].
   Each bar is a month ending on today's date, so they're all the same length and they add up to the period exactly. half: half of them were fixed within this many days */
function tdCases(rows, m, today) {
  const edge = Array.from({ length: m + 1 }, (_, i) => tdBack(today, m - i)), all = rows.filter((x) => x.o > edge[0] && x.o <= today), done = all.filter((x) => x.ok);
  const took = done.filter((x) => x.e).map((x) => Math.max(0, dayNo(x.e) - dayNo(x.o))).sort((a, b) => a - b);
  return { raised: all.length, fixed: done.length, open: all.filter((x) => !x.e).length, half: took.length ? took[Math.ceil(took.length / 2) - 1] : null,
    months: edge.slice(1).map((to, i) => { const r = all.filter((x) => x.o > edge[i] && x.o <= to); return { from: dayOn(dayNo(edge[i]) + 1), to, raised: r.length, fixed: r.filter((x) => x.ok).length }; }) };
}
// Customers whose first consultancy project was booked for a day in the period, newest first
const tdNew = (list, m, today) => list.filter((x) => x.on > tdBack(today, m) && x.on <= today).sort((a, b) => (a.on < b.on ? 1 : a.on > b.on ? -1 : a.n.localeCompare(b.n)));

/* ============================================================ WHERE THE NUMBERS COME FROM
   { today, sample, health and eng [{ n, days }], cust and orbit [{ o, e, ok }], first [{ n, what, kind, who, on, done }], undated, out: why anything was left out }. A part is null when there's nothing to show */
const tdFixed = (check) => check === 'fixed';
function tdRead(r) {
  const today = ukDate.format(new Date()), orbit = (r.raised || []).map(([o, e, check]) => ({ o, e, ok: tdFixed(check) })), saved = (n) => (r.scores || {})[n] || [];
  if (!SAMFEED && !BESIDE_SAMSYNC) return tdSample(today, orbit, saved);   // next to SAMSync, never anything made up, even before its customers have arrived
  if (r.practice) orbit.length = 0;   // raised in the practice ServiceNow, so not real
  const out = [], health = TH.customers.filter((x) => x.score != null && !x.samplePast && find(x.name)).map((x) => ({ n: x.name, days: trailDays(find(x.name), saved(x.name)) }));
  // Finished cases only come across if the ServiceNow connection lets them through. With a good number raised and not one finished, it doesn't, and "0 fixed" would be wrong
  const cust = r.cases && r.cases.map(([o, e]) => ({ o, e, ok: !!e })), blind = cust && cust.length >= 10 && !cust.some((x) => x.e);
  if (blind && !orbit.some((x) => x.e)) orbit.length = 0;   // ORBIT's come the same way
  // Nothing at all in over a year means it isn't being filled in, so "0 raised" or "nobody new" would be wrong too
  const bare = cust && !cust.length, unused = r.withProjects === 0;
  // TO MAKE IT REAL: engagement is made up everywhere until ORBIT reads it (sampleUse in engagement.js), so with real customers it stays out. Once it's saved every day, give eng the same shape as health
  out.push("engagement, because ORBIT doesn't measure it yet");
  if (!health.length) out.push("health, because ORBIT hasn't saved any scores yet");
  if (!cust || blind || bare) out.push(bare ? "customers' cases, because SAMSync has none for SAM Technical yet" : blind ? "customers' cases, because SAMSync isn't getting finished ones from ServiceNow" : "customers' cases, because ORBIT can't read them from SAMSync yet");
  if (!orbit.length) out.push(`ORBIT's cases, because ${blind ? "SAMSync isn't getting finished ones from ServiceNow" : r.sent ? "it hasn't sent any to ServiceNow yet" : "it can't read which ones it has sent to ServiceNow yet"}`);
  if (!r.projects || unused) out.push(unused ? 'new customers, because nobody has put a consultancy project in SAMSync yet' : "new customers, because ORBIT can't read consultancy projects from SAMSync yet");
  return { today, sample: false, health: health.length ? health : null, eng: null, cust: blind || bare ? null : cust || null, orbit: orbit.length ? orbit : null, undated: r.undated || 0, out,
    first: r.projects && !unused ? r.projects.map(([n, what, kind, who, on, done]) => ({ n, what, kind, who, on, done: !!done })) : null };
}
/* SAMPLE: a year for the made-up customers, the same every time on the same day. Their health is the history on their own page (trail.js). Everything else is made up here.
   Delete this, and the test for it, when every place ORBIT runs has SAMSync beside it */
const TD_FIRST = [['Contoso Ltd', 'Full Snow Atlas install', 58, 'Alex Reed'], ['Tailspin Toys', 'Move from SLM to Snow Atlas', 139, 'Alex Morgan'], ['Proseware', 'Full Snow Atlas install', 236, 'Alex Reed']];   // [customer, project, days ago it started, consultant]
function tdSample(today, orbit, saved) {
  const n0 = dayNo(today), ago = (n) => dayOn(n0 - n), started = new Map(TD_FIRST.map(([n, , a]) => [n, ago(a - 21)]));
  let seed = 20261222; const r = () => (seed = (seed * 16807) % 2147483647) / 2147483647;
  // Everyone in the sample file, even the ones who aren't in ORBIT's list, so there's a team's worth to look at. A new customer has no scores until three weeks after their project started
  const list = [...new Map(TH.base.concat(TH.customers).map((x) => [x.name, x])).values()].filter((x) => x.score != null), cut = (n, days) => { const at = started.get(n), s = at && tdAt({ days }, at); return at ? [{ d: at, s: s ?? days[0].s }, ...days.filter((p) => p.d > at)] : days; };
  const health = list.map((x) => { const had = saved(x.name).filter((p) => p.d < today); return { n: x.name, days: cut(x.name, x.samplePast || !had.length ? madeUp({ past: { week: x.score, month: x.score }, ...x }, today) : had.concat({ d: today, s: x.score })) }; });
  const plat = prEngPlat(), eng = list.map((x) => { const c = find(x.name), g = c && engOf(c, plat), now = g ? g.score : 42 + ((x.name.length * 37) % 49), was = g ? engPast(c, plat, g) : { week: now - 1, month: now - 4 }; return { n: x.name, days: cut(x.name, madeUpLine(x.name + plat, now, was.week, was.month, today)) }; });
  const cases = (many, late, days, works) => Array.from({ length: many }, () => { const a = Math.floor(365 * (late ? r() * r() : r())), took = 1 + Math.floor(r() * r() * days), e = took <= a ? ago(a - took) : ''; return { o: ago(a), e, ok: !!e && r() < works }; });
  return { today, sample: true, health, eng, cust: cases(118, false, 24, 1), orbit: cases(64, true, 18, .92).concat(orbit), undated: 0, out: [], first: TD_FIRST.map(([n, what, a, who]) => ({ n, what, kind: 'Install', who, on: ago(a), done: true })) };
}

/* ============================================================ THE PICTURES (23 Dec 2026: "everything was so much better visually on the old presentation").
   What the old one did well, in ORBIT's new look: panels that fill the screen, the light moving behind them (tdLight), raised and fixed side by side, and everything arriving in turn.
   Every picture only shows numbers from the sums above. The words are first drafts */
const tdN = (v, from) => `<span data-count="${v}"${from ? ` data-from="${from}"` : ''}>0</span>`;
// A change with its sign, counting up
const tdBy = (n) => `${n > 0 ? '+' : n < 0 ? '−' : ''}${tdN(Math.abs(n))}`, tdWay = (n) => (n > 0 ? 'g' : n < 0 ? 'r' : '');
// A share as a whole number. It only says 100% when it's all of them, and only 0% when it's none
const tdShare = (part, all) => (!all || !part ? 0 : part >= all ? 100 : Math.min(99, Math.max(1, Math.round((100 * part) / all))));
const TD_R = 84, TD_C = 2 * Math.PI * TD_R;
// ORBIT's ring with the lit tip. v: how full, out of 100. k: g, a or r. from: where it started, a hollow mark on the ring, and it fills from there
function tdDial(v, k, inside = '', from = null) {
  const at = from == null ? 0 : (2 * Math.PI * from) / 100, to = (x) => (TD_C * (1 - x / 100)).toFixed(1);
  return `<div class="td-dial"><svg class="ps-ring ${from == null ? '' : 'from'}" viewBox="0 0 200 200" aria-hidden="true"><circle cx="100" cy="100" r="${TD_R}" class="trk"/>${arc(100, TD_R, k, v, 'val', `style="--len:${TD_C.toFixed(1)};--to:${to(v)};--from:${to(from || 0)};--rc:${col(k)}"`)}${from == null ? '' : `<circle class="td-was" cx="${(100 + TD_R * Math.cos(at)).toFixed(2)}" cy="${(100 + TD_R * Math.sin(at)).toFixed(2)}" r="6.5"/>`}</svg><div>${inside}</div></div>`;
}
// A ring with a piece for every customer: lit if they got better, plain if they stayed the same, red if they dropped. With more than 40, pieces that thin can't be counted, so it's one long piece of each
function tdPieces(r, inside = '') {
  const n = r.same.length, all = [['g', r.up], ['', n - r.up - r.down], ['r', r.down]].filter((x) => x[1]), l = n > 40 ? all : all.flatMap(([k, many]) => Array.from({ length: many }, () => [k, 1])), gap = l.length > 1 ? Math.min(9, (TD_C / l.length) * .2) : 0; let at = 0;
  return `<div class="td-dial"><svg class="td-pieces" viewBox="0 0 200 200" aria-hidden="true">${l.map(([k, many], i) => { const len = (TD_C * many) / n, s = `<circle class="${k}" style="--i:${i}" cx="100" cy="100" r="${TD_R}" stroke-dasharray="${(len - gap).toFixed(2)} ${(TD_C - len + gap).toFixed(2)}" stroke-dashoffset="${(-at - gap / 2).toFixed(2)}"/>`; at += len; return s; }).join('')}</svg><div>${inside}</div></div>`;
}
/* An average over time, drawn at the size of the space it has (tdFit). The scale zooms in on the scores it has, in tens, so a real change can be seen from the back of the room.
   The line is the health colour at that height, as on a customer's page (trailArt) */
function tdLine(r, W = 760, H = 380) {
  const l = r.line, L = 44, R = W - 26, T = 34, B = H - 38, v = l.map((p) => p.s); let lo = Math.max(0, Math.floor((Math.min(...v) - 5) / 10) * 10), hi = Math.min(100, Math.ceil((Math.max(...v) + 5) / 10) * 10); if (hi - lo < 30) { lo = Math.max(0, lo - 10); hi = Math.min(100, Math.max(hi, lo + 30)); }
  const a = dayNo(l[0].d), span = Math.max(1, dayNo(l[l.length - 1].d) - a), X = (d) => L + ((R - L) * (dayNo(d) - a)) / span, Y = (s) => B - ((B - T) * (s - lo)) / (hi - lo), xy = (p) => `${X(p.d).toFixed(1)},${Y(p.s).toFixed(1)}`, end = l[l.length - 1], step = hi - lo > 50 ? 20 : 10, path = `M${l.map(xy).join('L')}`, near = (i) => l[Math.max(0, Math.min(l.length - 1, i))].s;
  const grid = []; for (let s = lo; s <= hi; s += step) grid.push(`<line x1="${L}" x2="${R}" y1="${Y(s).toFixed(1)}" y2="${Y(s).toFixed(1)}"/><text x="${L - 12}" y="${(Y(s) + 5).toFixed(1)}" text-anchor="end">${s}</text>`);
  const stops = [['g', 75], ['a', 75], ['a', 50], ['r', 50]].map(([k, s]) => `<stop offset="${((Y(s) - Y(100)) / (Y(0) - Y(100))).toFixed(3)}" style="stop-color:var(--td-${k})"/>`).join('');
  const zone = [['g', 75, 100], ['a', 50, 75], ['r', 0, 50]].map(([k, from, to]) => { const top = Y(Math.min(to, hi)), low = Y(Math.max(from, lo)); return low - top > 1 ? `<rect class="${k}" x="${L}" width="${R - L}" y="${top.toFixed(1)}" height="${(low - top).toFixed(1)}"/>` : ''; }).join('');
  const rose = near(3) >= l[0].s, early = l.filter((p) => X(p.d) < L + 64).map((p) => Y(p.s)), up = end.s >= near(l.length - 4), mid = Math.abs(Y(l[0].s) - Y(75)) < 46;   // each label goes on the side the line isn't
  return `<svg class="td-line" viewBox="0 0 ${W} ${H}" role="img" aria-label="From ${r.was} on ${dayWords(r.from)} to ${r.now} today"><defs><linearGradient id="tdg" gradientUnits="userSpaceOnUse" x1="0" x2="0" y1="${Y(100)}" y2="${Y(0)}">${stops}</linearGradient><linearGradient id="tdf" x1="0" x2="0" y1="0" y2="1"><stop offset="0" stop-color="#fff" stop-opacity=".42"/><stop offset="1" stop-color="#fff" stop-opacity="0"/></linearGradient><mask id="tdm"><rect x="0" y="0" width="${W}" height="${H}" fill="url(#tdf)"/></mask></defs>
    <g class="td-zones">${zone}</g><g class="td-grid">${grid.join('')}${trailTicks(l).map(([d, t]) => (X(d) > R - 48 || X(d) < L + 14 ? '' : `<text x="${X(d).toFixed(1)}" y="${B + 28}" text-anchor="middle">${t}</text>`)).join('')}<text x="${R}" y="${B + 28}" text-anchor="end">Today</text></g>
    ${lo < 75 && hi > 75 ? `<g class="td-goal"><line x1="${L}" x2="${R}" y1="${Y(75).toFixed(1)}" y2="${Y(75).toFixed(1)}"/><text x="${mid ? (L + R) / 2 : L + 8}" y="${(Y(75) - 8).toFixed(1)}">Healthy from 75</text></g>` : ''}
    <g mask="url(#tdm)"><path class="td-under" d="${path}L${R},${B}L${L},${B}Z" fill="url(#tdg)"/></g><path class="td-path halo" d="${path}" pathLength="1" stroke="url(#tdg)"/><path class="td-path" d="${path}" pathLength="1" stroke="url(#tdg)"/>
    <g class="td-ends"><circle class="was" cx="${L}" cy="${Y(l[0].s).toFixed(1)}" r="6"/><text x="${L + 14}" y="${(rose ? Math.max(...early) + 32 : Math.min(...early) - 18).toFixed(1)}">${r.was}</text><circle class="ping" cx="${R}" cy="${Y(end.s).toFixed(1)}" r="9" style="--c:var(--td-${healthLvl(r.now)})"/><circle class="now" cx="${R}" cy="${Y(end.s).toFixed(1)}" r="8" style="--c:var(--td-${healthLvl(r.now)})"/><text class="big" x="${R - 6}" y="${(Y(end.s) + (up ? -22 : 44)).toFixed(1)}" text-anchor="end">${r.now}</text></g></svg>`;
}
// The same line with nothing round it, for the last slide
function tdSpark(r) {
  const v = r.line.map((p) => p.s), lo = Math.min(...v), hi = Math.max(...v, lo + 8), a = dayNo(r.line[0].d), span = Math.max(1, dayNo(r.line[r.line.length - 1].d) - a), at = r.line.map((p) => `${(4 + (188 * (dayNo(p.d) - a)) / span).toFixed(1)},${(62 - (50 * (p.s - lo)) / (hi - lo)).toFixed(1)}`), [x, y] = at[at.length - 1].split(',');
  return `<svg class="td-spark" viewBox="0 0 204 72" aria-hidden="true" style="--c:var(--td-${healthLvl(r.now)})"><path class="td-path halo" d="M${at.join('L')}" pathLength="1"/><path class="td-path" d="M${at.join('L')}" pathLength="1"/><circle class="now" cx="${x}" cy="${y}" r="5"/></svg>`;
}
// How many were red, amber and green, then and now
function tdBands(r) {
  const words = { r: 'critical', a: 'need attention', g: 'healthy' }, n = r.same.length, count = (when, k) => r.same.filter((x) => healthLvl(x[when]) === k).length;
  const row = (when, t) => `<div class="td-band"><span>${t}</span><div role="img" aria-label="${t}: ${['g', 'a', 'r'].map((k) => `${count(when, k)} ${words[k]}`).join(', ')}">${['g', 'a', 'r'].map((k) => [k, count(when, k)]).filter((x) => x[1]).map(([k, m]) => `<i class="${k}" style="flex:${m} 1 0"><b>${m}</b>${m / n >= .24 ? ` ${words[k]}` : ''}</i>`).join('')}</div></div>`;
  return `<div class="td-bands">${row('was', r.late ? dayWords(r.from, { day: 'numeric', month: 'short' }) : TD.m === 12 ? 'A year ago' : `${TD.m} months ago`)}${row('now', 'Today')}</div>`;
}
/* Cases as glass tubes, one for each month: as tall as the number raised, and filled with green as far as they're fixed.
   CAREFUL: every tube is measured against the same height, with the space for its number taken off first. The first version squashed only the tallest, so 13 looked shorter than 11 */
const tdTall = (n, top) => `calc((100% - 38px) * ${(n / top).toFixed(4)})`;
function tdTubes(c, rest) {
  const top = Math.max(1, ...c.months.map((x) => x.raised)), w = (d) => dayWords(d, { day: 'numeric', month: 'short' }), says = (x) => `${w(x.from)} to ${w(x.to)}: ${x.raised} raised, ${x.fixed} fixed`;
  return `<div class="td-tubes" role="img" aria-label="${c.months.map(says).join('. ')}">${c.months.map((x, i) => `<div style="--i:${i};--h:${tdTall(x.raised, top)}" title="${says(x)}"><div class="td-well"><b>${x.raised}</b><span class="td-tube">${x.fixed ? `<i class="g" style="height:${((100 * x.fixed) / x.raised).toFixed(1)}%"></i>` : ''}</span></div><small>${dayWords(x.to, { month: 'short' })}</small></div>`).join('')}</div>
    <p class="td-key"><span class="g"></span>Fixed<span></span>${rest}<em>Each bar is a month. The last one ends today.</em></p>`;
}
// The months of the period, each marked on its 1st, and today. Shared by the first slide and new customers. [how far along, out of 100, its name]. A month that has only just started would sit on top of Today, so it's left out
function tdMonths(d) {
  const from = dayNo(tdBack(d.today, TD.m)), span = dayNo(d.today) - from, l = [];
  for (let i = 1; i < span * .955; i++) { const x = dayOn(from + i); if (x.endsWith('-01')) l.push([(100 * i) / span, dayWords(x, { month: 'short' })]); }
  return [...l, [100, 'Today']];
}
const tdAxis = (d) => `<div class="td-axis"><i></i>${tdMonths(d).map(([x, t], i) => `<span style="left:${x.toFixed(2)}%;--i:${i}" class="${t === 'Today' ? 'now' : ''}">${t}</span>`).join('')}</div>`;

/* ============================================================ THE SLIDES */
const tdHead = (title, extra) => psHead(`Our ${tdLast()}`, title, extra);
const tdNotes = (l) => { const t = l.filter(Boolean); return t.length ? `<div class="td-notes">${t.map((x) => `<p>${x}</p>`).join('')}</div>` : ''; };
// Every slide with a number has the same shape: what it is on the left, how it got there on the right. tint: g, r or orbit
const tdSlide = (title, tint, left, right) => `${tdHead(title)}<div class="td-two"><section class="td-panel td-hero ${tint}">${left}</section><section class="td-panel td-show">${right}</section></div>`;
const tdSince = (r) => (r.late ? `ORBIT has scores from ${dayWords(r.from)}, so this starts there.` : ''), tdJoined = (r) => (r.joined ? `${plural(r.joined, 'customer')} joined since then, so they aren't counted here.` : '');

// 1. The title, with the period drawn under it. The only slide that shows while the numbers are being read
function tdOpen() {
  const d = TD.d, day = (x, y) => dayWords(x, { day: 'numeric', month: 'long', ...(y ? { year: 'numeric' } : {}) }), from = d && dayOn(dayNo(tdBack(d.today, TD.m)) + 1);
  return `<div class="td-open"><div class="eyebrow tc">Asset Intelligence Team Day</div><h2 class="display">Our ${tdLast()}</h2><p>${TD.miss ? `ORBIT couldn't read the numbers. ${E(TD.miss)}` : d ? `SAM Technical, ${day(from, from.slice(0, 4) !== d.today.slice(0, 4))} to ${day(d.today, true)}` : 'Getting the numbers…'}</p>
    ${TD.miss ? '<button class="btn" data-tdagain="1">Try again</button>' : ''}${d ? tdAxis(d) : ''}${d && d.out.length ? `<small>Left out for now: ${d.out.join('; ')}.</small>` : ''}</div>`;
}
// 2. Who improved: a piece of the ring for every customer, and where each one started and ended
function tdImproved(r) {
  const many = r.same.length > 7, l = many ? r.same.slice(0, 6) : r.same, same = r.same.length - r.up - r.down, ups = r.same.filter((x) => x.by > 0), band = { r: 0, a: 1, g: 2 }, rose = (x) => band[healthLvl(x.now)] > band[healthLvl(x.was)], moved = r.same.filter(rose).length;
  const badge = (x) => { const k = healthLvl(x.now); return rose(x) ? `<span class="pill ${k}">Into ${k === 'g' ? 'green' : 'amber'}</span>` : ''; };
  const row = (x, i) => `<li style="--i:${i}"><span class="td-rk">${i + 1}</span><span class="td-who"><b>${prWho(x.n)}</b>${badge(x)}</span><span class="td-to">${x.was}<i>→</i>${pill(x.now)}</span><span class="td-by ${tdWay(x.by)}">${x.by > 0 ? '+' : x.by < 0 ? '−' : ''}${Math.abs(x.by)}</span>
    <span class="td-bar"><i class="old" style="width:${Math.min(x.was, x.now)}%"></i>${x.by ? `<span class="${x.by < 0 ? 'back' : ''}" style="left:${Math.min(x.was, x.now)}%;width:${Math.abs(x.by)}%"><i class="fill ${tdWay(x.by)}"></i></span>` : ''}<u style="left:50%"></u><u style="left:75%"></u></span></li>`;
  return tdSlide('Customers improved', r.up ? 'g' : '', `${tdPieces(r, `<b class="display">${tdN(r.up)}</b><span>of ${r.same.length}</span>`)}<p class="td-says">${r.same.length === 1 ? 'customer has' : 'customers have'} better technical health than ${r.late ? 'they did then' : tdAgo()}.</p>
    ${r.up ? `<div class="td-tiles"><div><b>${tdN(moved)}</b><span>moved up a colour</span></div><div><b>${tdBy(Math.round(ups.reduce((t, x) => t + x.by, 0) / ups.length))}</b><span>points, on average, for those who improved</span></div></div>` : ''}${tdNotes([[same && `${same} stayed the same`, r.down && `${r.down} went down`].filter(Boolean).join(' and ') + (same || r.down ? '.' : ''), tdJoined(r), tdSince(r)])}`,
    `<ol class="td-rows">${l.map(row).join('')}</ol><p class="td-key"><span class="old"></span>Where they started<span class="g"></span>What they gained<em>${many ? `The ${l.length} biggest, out of ${r.same.length}. ` : ''}Lines at 50 and 75.</em></p>`);
}
// 3 and 4. An average over time. what: the words for it. key: which one it is, so tdFit can draw it to size
function tdAverage(r, title, what, key) {
  return tdSlide(title, tdWay(r.by), `${tdDial(r.now, healthLvl(r.now), `<b class="display">${tdN(r.now, r.was)}</b><span>out of 100</span>`, r.was)}<p class="td-change ${tdWay(r.by)}"><b class="display">${r.by ? tdBy(r.by) : 'No change'}</b>${r.by ? `<span>${Math.abs(r.by) === 1 ? 'point' : 'points'} ${r.by > 0 ? 'better' : 'lower'}<br>than ${r.late ? 'it was then' : tdAgo()}</span>` : ''}</p>
    ${tdNotes([`The average ${what} of the same ${plural(r.same.length, 'customer')}, then and now.`, tdJoined(r), tdSince(r)])}`, `<div class="td-plot" data-plot="${key}">${tdLine(r)}</div>${tdBands(r)}`);
}
// 5 and 6. Cases: raised and fixed side by side, the share fixed as a ring, and a tube for each month
const tdHalf = (c) => (c.half == null ? '' : c.half ? `Half of them were fixed within ${plural(c.half, 'day')}.` : 'Half of them were fixed the same day.');
const tdKpis = (c) => `<div class="td-kpis"><div><span>Raised</span><b class="display">${tdN(c.raised)}</b></div><div class="g"><span>Fixed</span><b class="display">${tdN(c.fixed)}</b></div></div>`;
const tdFixedDial = (c) => { const v = tdShare(c.fixed, c.raised); return tdDial(v, 'g', `<b class="display">${tdN(v)}<small>%</small></b><span>fixed</span>`); };
const tdCust = (c) => tdSlide('Cases raised by customers', '', `${tdKpis(c)}${tdFixedDial(c)}${tdNotes([tdHalf(c), c.open ? `${c.open} still open.` : c.raised ? 'None left open.' : ''])}`, tdTubes(c, 'Still open'));
function tdOrbit(c) {
  const shut = c.raised - c.fixed - c.open;
  return tdSlide('Cases raised by ORBIT', 'orbit', `${tdKpis(c)}${tdFixedDial(c)}${tdNotes(['Problems ORBIT found by itself. It only calls one fixed once the next reading shows the problem has gone.', [c.open && `${c.open} still open`, shut && `${shut} closed but not proven fixed`].filter(Boolean).join(', ') + (c.open || shut ? '.' : '')])}`, tdTubes(c, 'Not fixed yet'));
}
/* 7. New consultancy customers, on a line from the start of the period to today. Each has a light on the day it started, and a card above or below that moves aside if there isn't room.
   With names hidden, a project's name could still give the customer away, so it shows the kind of work */
const TD_CARD = 23;   // how wide a card is, out of 100. KEEP IN STEP: .td-ren in team-day.css
// Where the middle of each card goes, as near its own day as there's room for. at: the days, out of 100, in order
function tdRoom(at) {
  const half = TD_CARD / 2, gap = TD_CARD + 1.2, x = at.map((v) => Math.min(100 - half, Math.max(half, v)));
  for (let i = 1; i < x.length; i++) x[i] = Math.max(x[i], x[i - 1] + gap);
  if (x.length && x[x.length - 1] > 100 - half) { x[x.length - 1] = 100 - half; for (let i = x.length - 2; i >= 0; i--) x[i] = Math.min(x[i], x[i + 1] - gap); }
  return x;
}
function tdFirst(l, d) {
  const going = l.filter((x) => !x.done).length, from = dayNo(tdBack(d.today, TD.m)), span = dayNo(d.today) - from, show = l.slice(0, 8).reverse().map((x, i) => ({ ...x, i, at: (100 * (dayNo(x.on) - from)) / span, up: i % 2 === 0 }));
  [true, false].forEach((up) => { const lane = show.filter((x) => x.up === up); tdRoom(lane.map((x) => x.at)).forEach((v, i) => { lane[i].x = v; }); });
  const card = (x) => `<li class="td-panel td-ren ${x.up ? 'above' : 'below'}" style="left:${x.x.toFixed(2)}%;--i:${x.i}"><small>${dayWords(x.on, { day: 'numeric', month: 'long' })}</small><b>${prWho(x.n)}</b><span>${E((PR.anon ? x.kind : x.what) || 'Consultancy')}${x.who ? ` with ${E(x.who)}` : ''}</span><span class="pill ${x.done ? 'g' : 'a'}">${x.done ? 'Up and running' : 'Being set up'}</span></li>`;
  const stem = (x) => { const y = x.up ? 36 : 64, m = x.up ? 42 : 58; return `<path style="--i:${x.i}" class="${x.done ? 'g' : 'a'}" pathLength="1" d="M${x.at.toFixed(2)},50C${x.at.toFixed(2)},${m} ${x.x.toFixed(2)},${m} ${x.x.toFixed(2)},${y}"/>`; };
  return `${tdHead('New consultancy customers', `<p class="td-count ${l.length ? 'g' : ''}"><b class="display">${tdN(l.length)}</b><span>new ${l.length === 1 ? 'customer' : 'customers'}<br>brought on board</span></p>`)}
    <div class="td-time">${tdAxis(d)}${show.length ? `<svg viewBox="0 0 100 100" preserveAspectRatio="none" aria-hidden="true">${show.map(stem).join('')}</svg>${show.map((x) => `<i class="td-pin ${x.done ? 'g' : 'a'}" style="left:${x.at.toFixed(2)}%;--i:${x.i}"></i>`).join('')}<ol>${show.map(card).join('')}</ol>` : `<p class="td-says">Nobody new in the ${tdLast()}.</p>`}</div>
    ${tdNotes([going ? `${l.length - going} up and running, ${going} being set up now.` : '', l.length > 8 ? `The newest 8 are shown. ${l.length - 8} more started earlier.` : '', d.undated ? `${plural(d.undated, 'customer')} left out: ${d.undated === 1 ? 'their' : 'they have a'} project ${d.undated === 1 ? 'has' : 'with'} no booked date in SAMSync.` : ''])}`;
}
// 8. All of it on one slide, each with a small version of its own picture. Clicking one goes to its slide
function tdAll(s) {
  const at = (k) => PR.deck.findIndex((x) => x.k === k), of = (c) => `${tdN(c.fixed)}<small>of ${c.raised}</small>`, ring = (c) => tdDial(tdShare(c.fixed, c.raised), 'g');
  const card = ([k, big, words, cls, art], i) => (at(k) < 0 ? '' : `<button class="td-panel td-sum ${cls}" style="--i:${i}" data-prgo="${at(k)}"><span><b class="display">${big}</b><em>${words}</em></span>${art}</button>`);
  return `${tdHead('How we did')}<div class="td-all">${[s.health && ['td-up', `${tdN(s.health.up)}<small>of ${s.health.same.length}</small>`, 'customers improved', s.health.up ? 'g' : '', tdPieces(s.health)], s.health && ['td-health', tdBy(s.health.by), `average technical health, now ${s.health.now}`, tdWay(s.health.by), tdSpark(s.health)], s.eng && ['td-eng', tdBy(s.eng.by), `average engagement, now ${s.eng.now}`, tdWay(s.eng.by), tdSpark(s.eng)],
    s.cust && ['td-cust', of(s.cust), "customers' cases fixed", '', ring(s.cust)], s.orbit && ['td-orbit', of(s.orbit), "ORBIT's cases fixed", 'orbit', ring(s.orbit)], s.first && ['td-first', tdN(s.first.length), 'new consultancy customers', '', `<div class="td-dots" aria-hidden="true">${s.first.slice(0, 12).map((x, i) => `<i class="${x.done ? 'g' : 'a'}" style="--i:${i}"></i>`).join('')}</div>`]].filter(Boolean).map(card).join('')}</div>`;
}

/* ============================================================ THE DECK, AND MOVING THROUGH IT */
// Every number for the period they've picked
function tdSums(d) { const t = d.today, m = TD.m; return { health: d.health && tdScores(d.health, m, t), eng: d.eng && tdScores(d.eng, m, t), cust: d.cust && tdCases(d.cust, m, t), orbit: d.orbit && tdCases(d.orbit, m, t), first: d.first && tdNew(d.first, m, t) }; }
function tdDeck() {
  const d = TD.d, slide = (k, t, html) => ({ k, t, steps: 1, html }), open = slide('td-open', 'Start', tdOpen); if (!d) return [open];
  // Worked out again for each slide, so changing the period changes all of them. Which slides there are doesn't depend on the period: only on what ORBIT can read
  const s = () => tdSums(d), any = tdScores(d.health || [], 1200, d.today), starts = 'ORBIT only started saving scores today. This fills in from tomorrow.';
  return [open, d.health && slide('td-up', 'Improved', () => (any ? tdImproved(s().health) : tdHead('Customers improved') + `<p class="td-says">${starts}</p>`)), d.health && any && slide('td-health', 'Health', () => tdAverage(s().health, 'Average technical health', 'score', 'health')),
    d.eng && slide('td-eng', 'Engagement', () => tdAverage(s().eng, 'Average engagement', `${E(prEngPlat())} engagement`, 'eng')), d.cust && slide('td-cust', "Customers' cases", () => tdCust(s().cust)), d.orbit && slide('td-orbit', "ORBIT's cases", () => tdOrbit(s().orbit)),
    d.first && slide('td-first', 'New customers', () => tdFirst(s().first, d)), slide('td-all', 'How we did', () => tdAll(s()))].filter(Boolean);
}
// What Present's frame has that's only for Team Day: the period at the top, how far through they are, and the two buttons that change the slide
const tdPeriod = () => `<div class="seg td-for" role="group" aria-label="Period">${TD_FOR.map(([m, t]) => `<button data-tdfor="${m}" aria-pressed="${m === TD.m}" class="${m === TD.m ? 'on' : ''}">${t}</button>`).join('')}</div>`;
const tdFoot = () => '<nav class="td-steps" id="tdnav" aria-label="Slides"></nav><span class="pr-n" id="prn"></span><button class="btn q td-go" data-tdback="1">Back</button><button class="btn td-go" data-tdnext="1">Next</button>';
/* The light behind ORBIT (shared/light.js) comes along behind the slides: the team's colours, green for who improved, ORBIT's own for ORBIT's cases. Its folds turn a little with every slide, in the shape and at the speed an admin picked for the team (pages/team-colours.js).
   Full screen only shows what's inside Present, so the light itself moves in there, and back again when it closes */
const tdMood = () => { const T = teamOf('tech'), k = (PR.deck[PR.i] || {}).k, [a, b] = k === 'td-up' ? LIGHT_HEALTH.g : k === 'td-orbit' ? [LIGHT.a, LIGHT.b] : [T.c, T.c2]; return { a, b, k: k === 'td-open' ? .95 : .62, sh: .5 + PR.i * .42, fr: LIGHT_SHAPES[T.fl][1], mv: LIGHT_MOVES[T.sp][1] }; };
function tdLight(on) { const w = on ? document.getElementById('present') : document.body; document.body.classList.toggle('td-on', on); if (lightGL && w && lightCV.parentNode !== w) w.prepend(lightCV); setLight(); }
// Draws the line at the size of the space it has, so its words and its line are never stretched. quiet: without drawing it in again, when only the window changed
function tdFit(quiet) {
  const box = PR.open && PR.day && TD.d && document.querySelector('#prstage [data-plot]'); if (!box || !box.clientWidth) return;
  box.innerHTML = tdLine(tdSums(TD.d)[box.dataset.plot], box.clientWidth, Math.max(180, box.clientHeight)); if (quiet) box.classList.add('still');
}
window.addEventListener('resize', () => tdFit(true));
// After every slide: which buttons can be pressed, which part they're on, and the light. dir: 1 forwards, -1 back, 0 the same slide again. Called from prDraw
function tdDrawn(dir) {
  const w = document.getElementById('present'), nav = document.getElementById('tdnav'), sub = w.querySelector('.pr-t small'), [back, next] = ['[data-tdback]', '[data-tdnext]'].map((x) => w.querySelector(x)), at = document.activeElement;
  if (nav.children.length !== PR.deck.length) nav.innerHTML = PR.deck.length > 1 ? PR.deck.map((s, i) => `<button data-prgo="${i}" class="${i === PR.i ? 'on' : ''}">${s.t}</button>`).join('') : '';
  [...nav.children].forEach((b, i) => { b.classList.toggle('done', i < PR.i); if (i === PR.i) b.setAttribute('aria-current', 'step'); else b.removeAttribute('aria-current'); });
  sub.textContent = `Team Day${TD.d && TD.d.sample ? ' · sample numbers' : ''}`; back.disabled = PR.i === 0; next.disabled = PR.i === PR.deck.length - 1;
  if (at === w || at.disabled) (next.disabled ? (back.disabled ? w : back) : next).focus();   // Enter and Space keep working when the button they were on can't be pressed any more
  tdFit(); tdLight(true); if (dir && TD.d) { const r = (dir > 0 ? next : back).getBoundingClientRect(); lightRipple(r.left + r.width / 2, r.top); }
}
async function tdLoad() {
  const n = ++TD.n; TD.d = null; TD.miss = ''; const r = await api({ op: 'teamday' }); if (n !== TD.n || !PR.open || !PR.day) return;   // closed, or opened again, while it was on its way
  if (r.ok) TD.d = tdRead(r); else TD.miss = r.error || 'Try again in a moment.';
  PR.deck = tdDeck(); prDraw(0);
}
document.addEventListener('click', (e) => {
  const t = e.target; if (!PR.open || !PR.day || !t.closest) return;
  const p = t.closest('[data-tdfor]'); if (p) { TD.m = +p.dataset.tdfor; document.querySelectorAll('[data-tdfor]').forEach((b) => { const on = b === p; b.classList.toggle('on', on); b.setAttribute('aria-pressed', on); }); prDraw(0); return; }
  if (t.closest('[data-tdnext]')) prNext(); else if (t.closest('[data-tdback]')) prPrev(); else if (t.closest('[data-tdagain]')) { tdLoad(); prDraw(0); }
});
