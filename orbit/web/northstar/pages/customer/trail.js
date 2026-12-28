// A customer over time: how they got here, and what's coming. The second tab on their page (customer-page.js)
/* ============================================================ OVER TIME (22 Dec 2026, and the slider 28 Dec 2026)
   One slider goes back through every score ORBIT has saved, and forward 90 days: if nobody acts, and with our help. What's coming is worked out in ahead.js.
   ORBIT keeps one score a day for each customer, for a year (Trend in OrbitStore.cs). They're fetched once, when somebody opens a customer, because the line on Technical health that warns them needs them too.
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

// The dates along the bottom of Team Day's line (team-day.js): the start of each month, or a few days when there isn't much history yet
function trailTicks(l) {
  const a = dayNo(l[0].d), b = dayNo(l[l.length - 1].d), out = [];
  if (b - a >= 60) { for (let n = Math.ceil(a); n <= b; n++) if (dayOn(n).endsWith('-01')) out.push([dayOn(n), dayWords(dayOn(n), { month: 'short' })]); return out.length > 7 ? out.filter((_, i) => i % 2 === out.length % 2) : out; }
  const steps = Math.min(4, b - a); for (let i = 0; i <= steps; i++) { const d = dayOn(Math.round(a + ((b - a) * i) / steps)); out.push([d, dayWords(d, { day: 'numeric', month: 'short' })]); } return out;
}

/* ---------- the picture: what has been, and what's coming ---------- */
// One line up to today, then two: if nobody acts (dashed) and with our help. Days are counted from today, so yesterday is -1. A phone gets a narrower picture, so the words on it stay big enough to read
const ovSmall = () => matchMedia('(max-width: 760px)').matches;
// Where a day and a score are in the picture. v.year: looking back a year, not three months
function ovShape(l, a, v = custView()) {
  const W = ovSmall() ? 340 : 960, H = 250, now = dayNo(l[l.length - 1].d), all = now - dayNo(l[0].d), back = Math.min(all, v.year ? 366 : AHEAD.days), seen = l.filter((h, i) => i === l.length - 1 || dayNo(l[i + 1].d) >= now - back);
  const low = Math.min(40, Math.max(0, Math.floor(Math.min(...seen.map((h) => h.s), ...a.none) / 10) * 10 - 10)), L = 30, R = W - 6, T = 22, B = H - 30;
  return { W, H, small: W < 500, L, R, T, B, now, back, all, low, X: (d) => L + ((R - L) * (d + back)) / (back + AHEAD.days), Y: (s) => T + ((100 - s) * (B - T)) / (100 - low) };
}
// The score on a day that's been, or null before the first one. n: the day's number
const ovThen = (l, n) => { let i = l.length - 1; while (i >= 0 && dayNo(l[i].d) > n) i--; return i; };
function ovArt(l, a, g) {
  const at = (d, s) => `${g.X(d).toFixed(1)},${g.Y(s).toFixed(1)}`, days = l.map((h) => [dayNo(h.d) - g.now, h.s]).filter(([d]) => d > -g.back), first = l[Math.max(0, ovThen(l, g.now - g.back))].s;
  const been = `M${at(-g.back, first)}${days.map(([d, s]) => `H${g.X(d).toFixed(1)}V${g.Y(s).toFixed(1)}`).join('')}`, run = (line) => line.map((s, d) => `${d ? 'L' : 'M'}${at(d, s)}`).join(''), last = AHEAD.days, better = a.help[last] > a.none[last], moves = a.none[last] !== a.none[0];
  // Coloured by where it is: green from 75, amber from 50, red under that. KEEP IN STEP: the bands in TechHealth.cs
  const cut = (s) => ((100 - s) / (100 - g.low)).toFixed(4), stops = [['g', 75], ['a', 75], ['a', 50], ['r', 50]].map(([k, s]) => `<stop class="${k}" offset="${cut(s)}" style="stop-color:var(--mid)"/>`).join('');
  // The first of each month, as long as it isn't on top of Today
  const months = []; for (let d = -g.back; d <= last; d++) { const day = dayOn(g.now + d); if (day.endsWith('-01') && Math.abs(g.X(d) - g.X(0)) > 42 && g.X(d) < g.R - 12 && g.X(d) > g.L + 8) months.push([d, dayWords(day, { month: 'short' })]); }
  const some = months.filter((_, i) => months.length <= (g.W < 500 ? 5 : 9) || i % 2 === 0), ren = a.events.find((v) => v.ren), side = (d) => (g.X(d) > g.R - 34 ? 'end' : g.X(d) < g.L + 24 ? 'start' : 'middle');
  return `<svg viewBox="0 0 ${g.W} ${g.H}" role="img" aria-label="Their score: ${l.length > 1 ? `${first} on ${dayWords(dayOn(g.now - g.back))}, ` : ''}${a.none[0]} today. In 90 days, ${a.none[last]} if nobody acts${better ? ` and ${a.help[last]} with our help` : ''}"><defs><linearGradient id="ovg" gradientUnits="userSpaceOnUse" x1="0" x2="0" y1="${g.T}" y2="${g.B}">${stops}</linearGradient></defs>
    ${[[75, 'Healthy', -7], [50, 'Critical', 15]].map(([s, w, y]) => `<line class="ov-grid" x1="${g.L}" x2="${g.R}" y1="${g.Y(s)}" y2="${g.Y(s)}"/><text x="0" y="${g.Y(s) + 4}">${s}</text><text class="ov-band" x="${g.L + 4}" y="${g.Y(s) + y}">${w}</text>`).join('')}
    <line class="ov-now" x1="${g.X(0)}" x2="${g.X(0)}" y1="${g.T - 8}" y2="${g.B}"/><text class="ov-t" x="${g.X(0)}" y="${g.H - 6}" text-anchor="${side(0)}">Today</text>${some.map(([d, t]) => `<text x="${g.X(d).toFixed(1)}" y="${g.H - 6}" text-anchor="middle">${t}</text>`).join('')}
    ${ren ? `<line class="ov-ren" x1="${g.X(ren.day)}" x2="${g.X(ren.day)}" y1="${g.T - 4}" y2="${g.B}"/><text class="ov-t" x="${g.X(ren.day)}" y="${g.T - 10}" text-anchor="${side(ren.day)}">Renews</text>` : ''}
    <path class="ov-been" d="${been}" pathLength="1" stroke="url(#ovg)"/>
    <g class="ov-next">${better ? `<path class="ov-gap" d="${run(a.none)}${a.help.map((s, d) => [d, s]).reverse().map(([d, s]) => `L${at(d, s)}`).join('')}Z"/>` : ''}<path class="ov-none" d="${run(a.none)}" stroke="url(#ovg)"/>${better ? `<path class="ov-help" d="${run(a.help)}" stroke="url(#ovg)"/>` : ''}
      ${a.events.filter((v) => !v.from).map((v) => `<circle class="ov-dot ${v.k}" cx="${g.X(v.day).toFixed(1)}" cy="${g.B}" r="4"/>`).join('')}
      ${better ? `<text class="ov-t" x="${g.R}" y="${(g.Y(a.help[last]) - 10).toFixed(1)}" text-anchor="end">With our help</text>` : ''}<text class="ov-t" x="${g.R}" y="${(g.Y(a.none[last]) + 19).toFixed(1)}" text-anchor="end">${moves || better ? 'If nobody acts' : 'If nothing changes'}</text></g>
    <g class="ov-cur"><line y1="${g.T - 4}" y2="${g.B}"/><circle class="ov-c1" r="6.5"/><circle class="ov-c2" r="6.5"/></g></svg>`;
}

/* ---------- moving through time ---------- */
// What the words, numbers and dots say on one day. d can be part of a day while it plays, so the line glides
function ovRead(c, l, a, d) {
  const n = Math.round(d), now = dayNo(l[l.length - 1].d), i = n < 0 ? Math.max(0, ovThen(l, now + n)) : l.length - 1, none = n < 0 ? l[i].s : a.none[n], help = n > 0 ? a.help[n] : none, done = a.jobs.filter((j) => j.day <= n).length;
  const last = [...a.events].reverse().find((e) => e.day <= n && n > 0), soon = aheadSoon(c, a);
  let say;
  if (n < 0) { let f = i; while (f > 0 && l[f - 1].s === l[i].s) f--; const why = f > 0 ? trailWhy(l, f - 1, f, c.th.parts) : ''; say = `${trailSay(l, i, dayOn(now + n))}${why ? `<small>${E(why)}</small>` : ''}`; }
  else if (!n) say = `<b>Today: ${none}</b> <span>${soon ? `${soon.t}.` : a.events.some((e) => !e.from) ? 'Drag to see what\'s coming.' : 'Nothing is on the way that ORBIT can see.'}</span>`;
  else say = `<b>${last ? (last.day === n ? '' : `${dayWords(dayOn(now + last.day))}: `) + (last.ren ? `${E(last.t)}${help > none ? `, on ${a.none[last.day]} if nobody acts, or ${a.help[last.day]} with our help` : `, on ${none}`}` : E(last.t)) : 'Nothing has changed yet'}.</b>${a.jobs.length ? ` <span>${`${last && last.from ? '' : 'With our help, '}${done === a.jobs.length ? 'every job is done' : `${done} of ${plural(a.jobs.length, 'job')} done`}.`.replace(/^e/, 'E')}</span>` : ''}`;
  return { n, none, help, say, day: dayWords(dayOn(now + n)), rel: !n ? 'Today' : n > 0 ? `In ${plural(n, 'day')}` : `${plural(-n, 'day')} ago`, was: n < 0 ? 'That day' : !n ? 'Now' : a.help[AHEAD.days] > a.none[AHEAD.days] || a.none[AHEAD.days] !== a.none[0] ? 'If nobody acts' : 'If nothing changes', two: n > 0 && a.help[AHEAD.days] > a.none[AHEAD.days] };
}
// Moves to a day. Only the words, numbers and dots change, so it's quick enough to follow a finger
function ovMove(d) {
  const v = custView(), o = v.ov, el = document.getElementById('over'), c = find(S.cust); if (!o || !el || !c) return; const { l, a, g } = o, to = Math.min(AHEAD.days, Math.max(-g.back, d)), r = ovRead(c, l, a, to), put = (k, t) => { const q = el.querySelector(k); if (q.said !== t) { q.said = t; q.innerHTML = t; } };
  const num = (k, s) => { put(`${k} b`, String(s)); const q = el.querySelector(`${k} em`), b = healthLvl(s); if (q.className !== b) { q.className = b; q.textContent = BAND_WORD[b]; } };
  v.day = r.n; put('.ov-when b', r.day); put('.ov-when span', r.rel); put('.ov-no small', r.was); num('.ov-no', r.none); num('.ov-we', r.help); put('.ov-say', r.say); el.classList.toggle('ov-two', r.two);
  const cur = el.querySelector('.ov-cur'), i = el.querySelector('input'), y = (line, s) => g.Y(r.n > 0 ? line[r.n] : s).toFixed(1); cur.setAttribute('transform', `translate(${g.X(to).toFixed(1)} 0)`);
  cur.querySelector('.ov-c1').setAttribute('cy', y(a.none, r.none)); cur.querySelector('.ov-c2').setAttribute('cy', y(a.help, r.none)); if (+i.value !== r.n) i.value = r.n; i.setAttribute('aria-valuetext', `${r.day}, ${r.rel}`); i.style.setProperty('--at', `${((100 * (to + g.back)) / (g.back + AHEAD.days)).toFixed(2)}%`);
  // The light behind the page follows the score they'd have (custBand in customer-page.js)
  const band = r.n ? healthLvl(r.none) : ''; if (v.oband !== band) { v.oband = band; setLight(); }
}
// Play: about two weeks a second, stopping a moment at each thing that happens
let ovRun = 0;
function ovStop() { ovRun++; const el = document.getElementById('over'), b = el && el.querySelector('[data-ovplay]'); if (!b) return; el.classList.remove('ov-live'); b.innerHTML = `${ic('play')}<span>Play</span>`; }
function ovPlay(from, to = AHEAD.days, pace = 14) {
  const v = custView(), el = document.getElementById('over'); if (!v.ov || !el) return; ovStop(); if (calm()) { ovMove(to); return; }
  const run = ovRun, stops = pace === 14 ? [0, ...v.ov.a.events.map((e) => e.day)] : []; let day = from, was = performance.now(), hold = 0; el.classList.add('ov-live'); el.querySelector('[data-ovplay]').innerHTML = `${ic('pause')}<span>Pause</span>`;
  const step = (t) => { if (run !== ovRun) return; if (S.cv !== v || v.tab !== 'trail' || !document.getElementById('over')) { ovRun++; return; }
    const ms = Math.min(60, Math.max(0, t - was)); was = t; if (hold > 0) hold -= ms; else { const next = day + (ms * pace) / 1000, s = stops.filter((x) => x > day && x <= next).sort((x, y) => x - y)[0]; day = s ?? next; if (s != null) hold = 1300; ovMove(Math.min(to, day)); }
    if (day >= to && hold <= 0) ovStop(); else requestAnimationFrame(step); };
  requestAnimationFrame(step);
}
document.addEventListener('input', (e) => { if (e.target.id !== 'ovr') return; ovStop(); ovMove(+e.target.value); });
// Pressing or dragging on the picture is the same as the slider under it. Dragging up and down on a phone still scrolls the page (touch-action in 32-over-time.css)
let ovHeld = null;
const ovAtX = (e, svg) => { const r = svg.getBoundingClientRect(), g = custView().ov.g; return ((((e.clientX - r.left) / r.width) * g.W - g.L) / (g.R - g.L)) * (g.back + AHEAD.days) - g.back; };
document.addEventListener('pointerdown', (e) => { const s = e.target.closest?.('#over svg[role="img"]'); if (!s || e.button || !custView().ov) return; ovHeld = s; try { s.setPointerCapture(e.pointerId); } catch (x) { /* already let go */ } ovStop(); document.getElementById('over').classList.add('ov-live'); ovMove(ovAtX(e, s)); });
document.addEventListener('pointermove', (e) => { if (ovHeld && ovHeld.isConnected) ovMove(ovAtX(e, ovHeld)); }, { passive: true });
// Letting go of the slider also lets go of the keyboard, so ORBIT can carry on refreshing (busy in saving.js)
['pointerup', 'pointercancel'].forEach((k) => document.addEventListener(k, (e) => { if (ovHeld) { ovHeld = null; document.getElementById('over')?.classList.remove('ov-live'); } if (e.target.id === 'ovr') setTimeout(() => e.target.blur(), 0); }));
document.addEventListener('click', (e) => {
  const p = e.target.closest('[data-ovplay]'), go = e.target.closest('[data-ovgo]'), y = e.target.closest('[data-ovyear]'), o = e.target.closest('[data-ovopen]'); if (!p && !go && !y && !o) return; const v = custView();
  if (y) { v.year = y.dataset.ovyear === '1'; ovStop(); ovDraw(); return; }
  if (o) { const to = +o.dataset.ovopen; custTab('trail'); document.querySelector('.main').scrollTop = 0; ovPlay(0, to, Math.max(14, to / 2)); return; }
  if (go) { const at = v.day || 0, to = +go.dataset.ovgo; document.getElementById('over').scrollIntoView({ block: 'nearest', behavior: calm() ? 'auto' : 'smooth' }); ovStop(); if (to > at) ovPlay(at, to, Math.max(30, (to - at) * 1.6)); else ovMove(to); return; }
  if (document.getElementById('over').classList.contains('ov-live')) { ovStop(); return; } const at = v.day || 0; ovPlay(at >= AHEAD.days ? -v.ov.g.back : at);
});
// Draws the tab again in place, on the same day
function ovDraw() { const box = document.getElementById('cpanel'), c = find(S.cust); if (!box || !c || custView().tab !== 'trail') return; box.classList.remove('reveal'); box.innerHTML = trailTab(c); }

// The words above the line for one day: its score, and how it got there
function trailSay(l, i, d) {
  const p = l[i], today = d === l[l.length - 1].d; let from = i; while (from > 0 && l[from - 1].s === p.s) from--;   // the day it first became this score
  const up = from > 0 ? p.s - l[from - 1].s : 0;
  return `<b>${today ? 'Today' : dayWords(d)}: ${p.s}</b> <span>${from > 0 ? `${up > 0 ? 'up' : 'down'} ${Math.abs(up)} ${l[from].d === l[l.length - 1].d ? 'today' : `on ${dayWords(l[from].d)}`}, from ${l[from - 1].s}` : `the same since ${dayWords(l[0].d)}, the first score ORBIT has`}</span>`;
}
// The slider itself. It opens on the day they were looking at, which is today to start with
function overCard(c, l) {
  const v = custView(), a = aheadOf(c), g = ovShape(l, a), at = Math.min(AHEAD.days, Math.max(-g.back, v.day || 0)), r = ovRead(c, l, a, at); v.ov = { l, a, g }; v.day = at; const b1 = healthLvl(r.none), b2 = healthLvl(r.help), y = (s) => g.Y(s).toFixed(1);
  const art = ovArt(l, a, g).replace('<g class="ov-cur">', `<g class="ov-cur" transform="translate(${g.X(at).toFixed(1)} 0)">`).replace('class="ov-c1"', `class="ov-c1" cy="${y(r.none)}"`).replace('class="ov-c2"', `class="ov-c2" cy="${y(r.help)}"`);
  return `<section class="card cl-panel ov ${r.two ? 'ov-two' : ''}" id="over" style="--l:${((100 * g.L) / g.W).toFixed(3)}%;--w:${((100 * (g.R - g.L)) / g.W).toFixed(3)}%"><div class="ov-top"><p class="ov-when"><b class="display">${r.day}</b><span>${r.rel}</span></p>
      <div class="ov-no"><small>${r.was}</small><b class="display">${r.none}</b><em class="${b1}">${BAND_WORD[b1]}</em></div><div class="ov-we"><small>With our help</small><b class="display">${r.help}</b><em class="${b2}">${BAND_WORD[b2]}</em></div></div>
    ${art}<div class="ov-in"><input type="range" id="ovr" min="${-g.back}" max="${AHEAD.days}" step="1" value="${at}" style="--at:${((100 * (at + g.back)) / (g.back + AHEAD.days)).toFixed(2)}%" aria-label="Move through time" aria-valuetext="${r.day}, ${r.rel}"></div>
    <div class="ov-foot"><button class="btn q" data-ovplay="1">${ic('play')}<span>Play</span></button><p class="ov-say" aria-live="polite">${r.say}</p>${g.all > AHEAD.days + 14 ? `<span class="seg ov-yr" role="group" aria-label="How far back">${[['0', '3 months'], ['1', 'Year']].map(([k, t]) => `<button data-ovyear="${k}" class="${!!v.year === (k === '1') ? 'on' : ''}" aria-pressed="${!!v.year === (k === '1')}">${t}</button>`).join('')}</span>` : ''}</div></section>`;
}
// What's on the way, soonest first. Pressing one moves the slider to that day
function comingCard(c, a) {
  const l = a.events, now = dayNo(ukDate.format(new Date())); if (!l.length) return '';
  return `<section class="card cl-panel cl-story ov-next-l"><h4 class="cl-sub">What's coming</h4><div class="tl">${l.slice(0, 7).map((e) => `<button class="ev" data-ovgo="${e.day}" style="--c:${e.k === 'p' ? 'var(--purple)' : col(e.k)}"><div class="t"><b>${E(e.t)}</b></div><time>${e.day ? dayWords(dayOn(now + e.day), { day: 'numeric', month: 'short' }) : 'Today'}</time></button>`).join('')}</div></section>`;
}
// How it's worked out, folded away: nobody should have to trust a line they can't check
function aheadHow(c, a) {
  const x = c.th, f = a.fall, ok = aheadCheck(c), week = (f.day * 7).toFixed(1).replace(/\.0$/, '');
  const say = [ok ? `Two weeks ago, this would have said ${ok.said} for today. They're on ${ok.is}.` : '',
    a.falls ? `If nobody acts: devices have been dropping off for ${plural(f.span, 'day')}, by about ${week}% a week. ORBIT carries that on for ${plural(f.span, 'day')} more, then holds it level. A rise is never carried on.` : f.short ? `ORBIT needs ${plural(AHEAD.seen, 'day')} of readings before it can say whether devices are dropping off. It has ${plural(f.span + 1, 'day')} so far.` : "Devices aren't dropping off, so nothing is carried on.",
    'Connectors and scans that have stopped are counted the way the score counts them: they earn less on a set day. Renewals and support dates are the real ones.', a.jobs.length ? `With our help: ${a.every === AHEAD.job ? 'one job a week' : `one job every ${Math.max(1, Math.round(a.every))} days`}, whatever gets worse soonest first, then the biggest gain. The jobs are the ones on Technical health.` : ''].filter(Boolean);
  return fold('ahead', 'How ORBIT works this out', x.samplePast ? '<span class="smp">sample</span>' : '', say.map((s) => `<p class="cl-about">${E(s)}</p>`).join(''));
}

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
// Their review packs, and the button that makes today's. Nothing shows when there's neither
const packFold = (c) => { const n = (PACKS[c.n] || []).length, save = packBtn(c); return fold('packs', 'Review packs', n ? `${n} saved` : 'None yet', packRows(c) + (save && `<div class="cl-pack">${save}</div>`)); };
function trailTab(c) {
  const v = custView(), x = c.th, packs = packFold(c);
  if (!scored(c)) return `<section class="card cl-panel"><p class="cl-none">No score yet, so there's no line to draw. It starts the day ORBIT first measures them.</p></section>${storyCard(c, [])}${packs}`;
  if (!v.hist) return `<section class="card cl-panel" aria-busy="${!v.miss}"><p class="cl-none">${v.miss ? `ORBIT couldn't read their earlier scores. ${E(v.miss)}` : 'Reading their scores…'}</p></section>${packs}`;
  const l = trailDays(c), over = overCard(c, l), note = x.samplePast && !v.hist.length ? 'Sample: this history is made up. A real customer\'s line is the score ORBIT saved each day.' : ownRules(x) ? `Every day that's been uses the standard ${x.base.target}% target, so they can be compared. With their own (${x.target}% in ${x.days} days) they're on ${x.score} today.` : '';
  return `${over}${note ? `<p class="cl-note ov-note">${note}</p>` : ''}${comingCard(c, v.ov.a)}${storyCard(c, l)}${aheadHow(c, v.ov.a)}${packs}`;
}
// The line on Technical health that says what's coming, and opens this tab on that day. Empty until their saved scores are here, and when there's nothing to say
const soonLine = (c) => { const s = scored(c) && custView().hist && aheadSoon(c); return s ? `<button class="hp-soon" data-ovopen="${s.day}">${E(s.t)}<span class="chev">›</span></button>` : ''; };
// Fetches their saved scores, once, for this tab and for the line above. Called after every draw (after in start.js) and when a tab is clicked
async function trailLoad() {
  if (!S.cust || S.set) return; const v = custView(), c = find(S.cust); if ((v.tab !== 'trail' && !document.getElementById('hpsoon')) || v.hist || v.asked || !c || inSetup(c) || !scored(c)) return;
  v.asked = true; const r = await api({ op: 'history', key: c.n }); if (r.ok) v.hist = r.days || []; else v.miss = r.error || 'Try again in a moment.';
  if (S.cv !== v || S.set || !find(S.cust)) return; const why = document.getElementById('why-week'); if (why) why.textContent = whyWeek(find(S.cust)); if (v.tab === 'trail') { ovDraw(); return; }
  const box = document.getElementById('hpsoon'); if (box) box.innerHTML = soonLine(find(S.cust));
}
document.addEventListener('click', (e) => { if (!e.target.closest('[data-toldall]')) return; const c = find(S.cust); custView().told = true; document.getElementById('told').outerHTML = storyCard(c, scored(c) ? trailDays(c) : []); });
