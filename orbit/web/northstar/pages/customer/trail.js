// How a customer got here: their score over time, and what happened along the way. The second tab on their page (customer-page.js)
/* ============================================================ HOW IT GOT HERE (22 Dec 2026)
   ORBIT keeps one score a day for each customer, for a year (Trend in OrbitStore.cs). They're only fetched when somebody opens this tab, because it's a lot of numbers most people never look at.
   Only what ORBIT saved is drawn. It never fills a gap with a guess: the line stays level until the next score it has.
   SAMPLE: a made-up customer has no saved scores, so madeUp below draws one, and the page says so */

const ukDate = new Intl.DateTimeFormat('sv-SE', { timeZone: 'Europe/London' });   // Swedish dates are written 2026-12-22, the way the service saves them
const dayNo = (d) => Date.parse(d) / DAY, dayOn = (n) => new Date(n * DAY).toISOString().slice(0, 10);
const dayWords = (d, o = { day: 'numeric', month: 'long' }) => new Date(d).toLocaleDateString('en-GB', { timeZone: 'UTC', ...o });
// Their own target or window? Every day was scored with the standard rules, so that the days can be compared with each other (Trend is called before Rescore in OrbitStore.cs)
const ownRules = (x) => !!x.base && (x.target !== x.base.target || x.days !== x.base.days);

// Each day ORBIT has a score for, oldest first: [{ d: '2026-12-22', s: 72 }]. The last one is always today. hist: their saved scores, when it isn't for the page that's open (Team Day)
function trailDays(c, hist = custView().hist || []) {
  const x = c.th, today = ukDate.format(new Date()), l = hist.filter((h) => h && /^\d{4}-\d\d-\d\d$/.test(h.d) && Number.isFinite(h.s) && h.d < today);
  if (x.samplePast && !l.length) return madeUp(x, today);
  const now = hist.find((h) => h && h.d === today && Number.isFinite(h.s));
  return ownRules(x) ? l.concat(now ? { ...now, d: today } : l.length ? { d: today, s: l[l.length - 1].s } : []) : l.concat({ ...now, d: today, s: x.score });
}
// SAMPLE: a year for a demo customer, the same every time for the same name. It ends in the same week and month as samplePast (book-health.js), so the page never disagrees with itself
const madeUp = (x, today) => madeUpLine(x.name, x.score, x.past.week, x.past.month, today);
// Any made-up score: name picks the line, and it ends at now, by way of week (last Sunday) and month (the last day of last month). Team Day uses it for engagement too
function madeUpLine(name, now, week, month, today) {
  let h = 7; for (const ch of name) h = (h * 31 + ch.charCodeAt(0)) >>> 0;
  const t = new Date(today), n = dayNo(today), first = Date.UTC(t.getUTCFullYear(), t.getUTCMonth(), 1) / DAY, sun = n - ((t.getUTCDay() + 6) % 7) - 1, l = new Map([[n, now], [sun, week]]); if (!l.has(first - 1)) l.set(first - 1, month);
  if (sun - first > 8) l.set(Math.round((sun + first) / 2), Math.round((week + month) / 2));   // halfway, so a month isn't one big jump
  let at = Math.min(...l.keys()), s = l.get(at);
  while (at > n - 366) { h = (Math.imul(h, 1103515245) + 12345) >>> 0; at -= 9 + ((h >>> 8) % 17); s = Math.min(97, Math.max(12, s + ((h >>> 16) % 19) - 10)); l.set(at, s); }
  return [...l].sort((a, b) => a[0] - b[0]).map(([d, v]) => ({ d: dayOn(d), s: v }));
}

/* ---------- the line ---------- */
// Where a day and a score are in the picture, which is 960 wide and 206 high
const trailX = (l, d) => 34 + (920 * (dayNo(d) - dayNo(l[0].d))) / Math.max(1, dayNo(l[l.length - 1].d) - dayNo(l[0].d)), trailY = (s) => 12 + (100 - s) * 1.7;
// The dates along the bottom: the start of each month, or a few days when there isn't much history yet
function trailTicks(l) {
  const a = dayNo(l[0].d), b = dayNo(l[l.length - 1].d), out = [];
  if (b - a >= 60) { for (let n = Math.ceil(a); n <= b; n++) if (dayOn(n).endsWith('-01')) out.push([dayOn(n), dayWords(dayOn(n), { month: 'short' })]); return out.length > 7 ? out.filter((_, i) => i % 2 === out.length % 2) : out; }
  const steps = Math.min(4, b - a); for (let i = 0; i <= steps; i++) { const d = dayOn(Math.round(a + ((b - a) * i) / steps)); out.push([d, dayWords(d, { day: 'numeric', month: 'short' })]); } return out;
}
function trailArt(l) {
  const line = l.map((p, i) => (i ? `H${trailX(l, p.d).toFixed(1)}V${trailY(p.s).toFixed(1)}` : `M34,${trailY(p.s).toFixed(1)}`)).join(''), end = l[l.length - 1], low = trailY(0);
  // The line is coloured by where it is: green from 75, amber from 50, red under that. KEEP IN STEP: the bands in TechHealth.cs
  const stops = [['g', .25], ['a', .25], ['a', .5], ['r', .5]].map(([k, at]) => `<stop class="${k}" offset="${at}" style="stop-color:var(--mid)"/>`).join('');
  const word = (d, t) => { const at = trailX(l, d); return `<text x="${at.toFixed(1)}" y="203" text-anchor="${at < 60 ? 'start' : at > 930 ? 'end' : 'middle'}">${t}</text>`; };
  return `<svg viewBox="0 0 960 206" role="img" aria-label="Score from ${dayWords(l[0].d)} to today: from ${l[0].s} to ${end.s}"><defs><linearGradient id="trailg" gradientUnits="userSpaceOnUse" x1="0" x2="0" y1="${trailY(100)}" y2="${low}">${stops}</linearGradient></defs>
    ${[100, 50, 0].map((v) => `<line class="cl-grid" x1="34" x2="954" y1="${trailY(v)}" y2="${trailY(v)}"/><text x="0" y="${trailY(v) + 4}">${v}</text>`).join('')}
    <path class="cl-under" d="${line}V${low}H34Z"/><path class="cl-line" d="${line}" pathLength="1" stroke="url(#trailg)"/>
    ${trailTicks(l).map(([d, t]) => word(d, t)).join('')}<g class="cl-pt" transform="translate(${trailX(l, end.d).toFixed(1)} 0)"><line y1="12" y2="${low}"/><circle cy="${trailY(end.s).toFixed(1)}" r="6.5"/></g></svg>`;
}
// The words above the line for one day: its score, and how it got there
function trailSay(l, i, d) {
  const p = l[i], today = d === l[l.length - 1].d; let from = i; while (from > 0 && l[from - 1].s === p.s) from--;   // the day it first became this score
  const up = from > 0 ? p.s - l[from - 1].s : 0;
  return `<b>${today ? 'Today' : dayWords(d)}: ${p.s}</b> <span>${from > 0 ? `${up > 0 ? 'up' : 'down'} ${Math.abs(up)} ${l[from].d === l[l.length - 1].d ? 'today' : `on ${dayWords(l[from].d)}`}, from ${l[from - 1].s}` : `the same since ${dayWords(l[0].d)}, the first score ORBIT has`}</span>`;
}
// Following the pointer along the line. Off the line, it goes back to today
function trailAt(svg, x) {
  const c = find(S.cust), l = c && scored(c) ? trailDays(c) : [], a = l.length && dayNo(l[0].d), b = l.length && dayNo(l[l.length - 1].d); if (l.length < 2) return;
  const n = x == null ? b : Math.round(a + ((b - a) * Math.min(920, Math.max(0, x - 34))) / 920); let i = l.length - 1; while (i > 0 && dayNo(l[i].d) > n) i--;
  svg.querySelector('.cl-pt').setAttribute('transform', `translate(${trailX(l, dayOn(n)).toFixed(1)} 0)`); svg.querySelector('.cl-pt circle').setAttribute('cy', trailY(l[i].s).toFixed(1));
  svg.closest('.cl-trail').querySelector('.cl-read').innerHTML = trailSay(l, i, dayOn(n));
}
document.addEventListener('pointermove', (e) => { const v = e.target.closest?.('.cl-trail svg'); if (!v) return; const r = v.getBoundingClientRect(); trailAt(v, ((e.clientX - r.left) / r.width) * 960); }, { passive: true });
document.addEventListener('pointerout', (e) => { const v = e.target.closest?.('.cl-trail svg'); if (v && !v.contains(e.relatedTarget)) trailAt(v, null); });

/* ---------- what happened ---------- */
const MOVED = 3;   // a smaller change than this isn't news, unless it takes them into another colour
// Each thing that happened: { d the day, t what, s a second line, c its colour }
function trailMoves(l, parts) {
  const out = []; let last = l[0];   // the last score there was news about, so several small changes still add up to something
  l.slice(1).forEach((p, i) => { const was = Math.abs(p.s - l[i].s) >= MOVED ? l[i] : last, by = p.s - was.s, band = healthLvl(p.s); if (Math.abs(by) < MOVED && band === healthLvl(was.s)) return;
    out.push({ d: p.d, t: `Score ${by > 0 ? 'up' : 'down'} ${Math.abs(by)}, from ${was.s} to ${p.s}`, s: [band === healthLvl(was.s) ? '' : `Now ${BAND_WORD[band].toLowerCase()}`, trailWhy(l, l.indexOf(was), i + 1, parts)].filter(Boolean).join('. '), c: col(band) }); last = p; });
  return out;
}
// What moved the score between two days (#546): each part whose points changed, from what to what, biggest first, with the newest note ORBIT saved for it on the way.
// Days saved before 25 Dec 2026 have no points (p), so they say nothing. parts: today's, for their names. KEEP IN STEP: Reasons in OrbitStore.cs
function trailWhy(l, a, b, parts = []) {
  const from = l[a].p, to = l[b].p; if (!from || !to) return '';
  const pt = (v) => (v == null ? 'not measured' : `${+v}`), name = (k) => (parts.find((x) => x.key === k) || {}).name || k;
  return Object.keys(to).filter((k) => k in from && from[k] !== to[k]).sort((m, n) => Math.abs((to[n] || 0) - (from[n] || 0)) - Math.abs((to[m] || 0) - (from[m] || 0))).map((k) => {
    let note = ''; for (let i = b; i > a && !note; i--) note = (l[i].n || {})[k] || '';
    const max = (parts.find((x) => x.key === k) || {}).max;
    return `${name(k)} ${pt(from[k])} → ${pt(to[k])}${max ? ` of ${max}` : ''} points${note ? `: ${note}` : ''}`;
  }).join('; ');
}
// SAMPLE: what happened at the made-up customer: [days ago, what, a second line, where it came from]
const TOLD = { 'Contoso Ltd': [[0, 'Customer replied on INC0019252', '“We restarted the service but the connector still isn\'t reporting.”', 'ServiceNow'], [0, 'Flexera case #03518455 updated', 'Renewal keys request, waiting on our reply', 'Flexera'], [1, 'Case INC0019252 raised', 'Connector sync failing', 'ServiceNow'],
  [5, 'Licence position read', 'Microsoft, Adobe and Oracle', 'Snow Atlas'], [7, 'Health check call', 'Sarah Jones wants a view on Microsoft before they renew', 'Engagement']] };
function trailStory(c, l) {
  const day = (t) => ukDate.format(new Date(t)), n = dayNo(day(Date.now())), cases = raisedFor(c.n).flatMap((k) => [k.raisedAt && { d: day(k.raisedAt), t: `Case ${k.number} raised`, s: k.title, c: SC.ServiceNow }, k.closedAt && { d: day(k.closedAt), t: `Case ${k.number} closed`, s: k.check === 'fixed' ? 'The problem has gone' : k.check === 'still' ? 'The problem is still there' : '', c: SC.ServiceNow }]).filter(Boolean);
  const told = CUST.includes(c) ? (TOLD[c.n] || []).map(([ago, t, s, src]) => ({ d: dayOn(n - ago), t, s, c: SC[src] })) : [];
  return { all: told.concat(cases, l.length > 1 ? trailMoves(l, c.th && c.th.parts) : []).sort((a, b) => (a.d < b.d ? 1 : a.d > b.d ? -1 : 0)), sample: !!told.length || !!(c.th && c.th.samplePast && l.length > 1) };
}
function storyCard(c, l) {
  const { all, sample } = trailStory(c, l), show = custView().told ? all : few(all), today = ukDate.format(new Date()); if (!all.length) return '';
  return `<section class="card cl-panel cl-story" id="told"><h4 class="cl-sub">What happened${sample ? smp() : ''}</h4><div class="tl">${show.map((e) => `<div class="ev" style="--c:${e.c || 'var(--purple)'}"><div class="t"><b>${E(e.t)}</b>${e.s ? `<small>${E(e.s)}</small>` : ''}</div><time>${e.d === today ? 'Today' : dayWords(e.d, { day: 'numeric', month: 'short' })}</time></div>`).join('')}</div>${all.length > show.length ? `<button class="cl-more" data-toldall="1">Show all ${all.length}</button>` : ''}</section>`;
}

/* ---------- the tab ---------- */
function trailTab(c) {
  const v = custView(), x = c.th, n = (PACKS[c.n] || []).length, packs = fold('packs', 'Review packs', `${n} saved`, packRows(c));
  if (!scored(c)) return `<section class="card cl-panel"><p class="cl-none">No score yet, so there's no line to draw. It starts the day ORBIT first measures them.</p></section>${storyCard(c, [])}${packs}`;
  if (!v.hist) return `<section class="card cl-panel cl-trail" aria-busy="${!v.miss}"><p class="cl-read"><span>${v.miss ? `ORBIT couldn't read their earlier scores. ${E(v.miss)}` : 'Reading their scores…'}</span></p></section>${packs}`;
  const l = trailDays(c), first = l[0], days = l.length > 1 && dayNo(l[l.length - 1].d) > dayNo(first.d);
  const note = x.samplePast && !v.hist.length ? 'Sample: this history is made up. A real customer\'s line is the score ORBIT saved each day.' : ownRules(x) ? `Every day here uses the standard ${x.base.target}% target, so they can be compared. With their own (${x.target}% in ${x.days} days) they're on ${x.score} today.` : '';
  return `${days ? `<section class="card cl-panel cl-trail"><p class="cl-read">${trailSay(l, l.length - 1, l[l.length - 1].d)}</p>${trailArt(l)}${note ? `<p class="cl-note">${note}</p>` : ''}</section>` : '<section class="card cl-panel"><p class="cl-none">Today is the first day ORBIT has a score for them. The line fills in day by day from here.</p></section>'}${storyCard(c, l)}${packs}`;
}
// Fetches their saved scores, once, when the tab is on screen. Called after every draw (after in start.js) and when the tab is clicked
async function trailLoad() {
  if (!S.cust || S.set) return; const v = custView(), c = find(S.cust); if (v.tab !== 'trail' || v.hist || v.asked || !c || inSetup(c) || !scored(c)) return;
  v.asked = true; const r = await api({ op: 'history', key: c.n }); if (r.ok) v.hist = r.days || []; else v.miss = r.error || 'Try again in a moment.';
  const box = document.getElementById('cpanel'), now = find(S.cust); if (S.cv === v && v.tab === 'trail' && !S.set && box && now) { box.classList.remove('reveal'); box.innerHTML = trailTab(now); }
}
document.addEventListener('click', (e) => { if (!e.target.closest('[data-toldall]')) return; const c = find(S.cust); custView().told = true; document.getElementById('told').outerHTML = storyCard(c, scored(c) ? trailDays(c) : []); });
