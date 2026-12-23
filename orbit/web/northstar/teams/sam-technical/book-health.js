// SAM Technical: the Technical health card at the top of the team page (the book at a glance), and the sums Present uses (present.js).
// 15 Dec 2026: brought over from the old ORBIT's Home, redesigned. Engagement and the health map come later, for the other teams.

// A customer's change since this Monday / since the 1st: today's score minus the score saved just before (x.past, from Trend() in OrbitStore.cs).
// null when there's no score or the history doesn't go back that far
const sinceWeek = (x) => (x.score == null || !x.past || x.past.week == null ? null : x.score - x.past.week);
const sinceMonth = (x) => (x.score == null || !x.past || x.past.month == null ? null : x.score - x.past.month);
const BANDRANK = { r: 0, a: 1, g: 2 };
// Moved a band since Monday: 1 up, -1 down, 0 the same, null not known
const bandMove = (x) => { if (x.score == null || !x.past || x.past.week == null) return null; const was = BANDRANK[healthLvl(x.past.week)], now = BANDRANK[thBand(x)]; return now == null ? null : Math.sign(now - was); };

// The numbers behind the card and Present's first slide
function bookSums() {
  const all = TH ? TH.customers.filter((x) => x.score != null) : [], n = (b) => all.filter((x) => x.band === b).length;
  const avg = all.length ? Math.round(all.reduce((s, x) => s + x.score, 0) / all.length) : null;
  const known = all.filter((x) => sinceWeek(x) != null);
  // The average's change: how the same customers' average moved, so a new customer doesn't look like a drop
  const week = known.length ? Math.round(known.reduce((s, x) => s + sinceWeek(x), 0) / known.length) : null;
  return { all, avg, week, red: n('red'), amber: n('amber'), green: n('green'), up: all.filter((x) => bandMove(x) === 1), down: all.filter((x) => bandMove(x) === -1), sample: all.some((x) => x.samplePast) };
}
// The change as words: ▲ 3 this week, No change this week, or nothing to compare with yet
// Uses ORBIT's own pills (15 Dec 2026: stick to the new ORBIT theming for everything)
const deltaChip = (d, when = 'this week') => (d == null ? `<span class="pill">History starting</span>` : d === 0 ? `<span class="pill">No change ${when}</span>` : `<span class="pill ${d > 0 ? 'g' : 'r'}">${d > 0 ? '▲' : '▼'} ${Math.abs(d)} ${when}</span>`);

// The card. The band counts are SAM Technical's filters too (data-tf, start.js)
function bookHealth() {
  if (!TH) return '';
  const b = bookSums(), f = S.tf || 'all';
  const seg = (k, v) => (v ? `<i class="fill ${k}" style="flex:${v}" title="${v} ${k === 'r' ? 'critical' : k === 'a' ? 'need attention' : 'healthy'}"></i>` : '');
  const move = (list, up) => (list.length ? `<span class="${up ? 'up' : 'down'}">${up ? '▲' : '▼'} <b>${list.length}</b> moved ${up ? 'up' : 'down'} a band</span>` : '');
  return `<section class="card bh reveal" style="--i:1">
    <div class="bh-main">
      <div class="eyebrow tc">Technical health · ${b.all.length} customer${b.all.length === 1 ? '' : 's'} scored${b.sample ? smp('sample history') : ''}</div>
      <div class="bh-score">${b.avg == null ? '<b class="display">—</b><span>average</span>' : `<button class="bh-num" data-num="book" title="See which customers"><b class="display">${b.avg}</b><span>average</span>${ic('chev')}</button>`}${deltaChip(b.week)}</div>
      <div class="bh-bar" role="img" aria-label="${b.red} critical, ${b.amber} need attention, ${b.green} healthy">${b.all.length ? seg('r', b.red) + seg('a', b.amber) + seg('g', b.green) : '<i class="none" style="flex:1"></i>'}</div>
      <div class="tsum">${TBANDS.map(([k, l, d]) => `<button data-tf="${k}" class="${f === k ? 'on' : ''}" aria-pressed="${f === k}"><span class="dot ${d}"></span><b class="display">${b[k]}</b><span>${l}</span></button>`).join('')}</div>
    </div>
    <div class="bh-side">
      <div class="bh-moves">${move(b.up, true)}${move(b.down, false) || (b.up.length ? '' : `<span>${b.week == null ? 'Band changes show once a week of scores is saved' : 'Nobody changed band this week'}</span>`)}</div>
      <div class="bh-go"><button class="btn q" data-present="day" title="How the team has done over the last 3 to 12 months, for Asset Intelligence Team Days">Team Day</button><button class="btn" data-present="1">${ic('play')}Present</button></div>
    </div>
  </section>`;
}

// SAMPLE: demo customers have no saved history, so they get a made-up one, the same every time for the same name. Marked samplePast,
// and replaced by ORBIT's own saved scores once there are some (linkTH, technical-health.js)
function samplePast(list) {
  list.forEach((x) => {
    if (x.score == null || x.past != null) return;
    let h = 7; for (const ch of x.name) h = (h * 31 + ch.charCodeAt(0)) >>> 0;
    const pick = (shift, lo, hi) => lo + ((h >>> shift) % (hi - lo + 1)), clamp = (v) => Math.min(100, Math.max(0, v));
    x.past = { week: clamp(x.score - pick(0, -9, 12)), month: clamp(x.score - pick(9, -14, 22)) };
    if (x.trend == null) x.trend = x.score - x.past.week;
    x.samplePast = true;
  });
}
