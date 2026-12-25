// SAM Technical: Team Day, every case as a dot (24 Dec 2026): a year of cases, how fast we finish, and the queue. The rest of Team Day is team-day.js, loaded first.
/* Three slides about the same dots. Each dot is one ServiceNow case, and it's in the place its own dates put it: nothing here is drawn to look right.
   They follow on. The year's dots fly off to the day they were finished, so the room can see they're the same ones.
   WHAT THEY CAN'T SAY, because the numbers don't: that cases are getting faster, that ORBIT caused any of it, that customers raised them all, or that every finished one was fixed (a cancelled one is finished too).
   So the words are "cases", "finished" and "open". KEEP THEM.
   Every sum is checked in the first part, which draws nothing. */

/* ============================================================ THE SUMS. rows is [{ o the day it was opened, e the day it was finished or '' }] */
// TDC_OLD: fewer cases than this old enough to count, and a share of them isn't fair. TDC_BACK: how many days of cases there have to be before a month end for how many were open to be right.
// Cases opened before the first one we can see are missing, and nearly all of them (97 in 100) are finished in 150 days
const TDC_OLD = 20, TDC_BACK = 150, TDC_DAYS = [14, 30, 90];
// The last day anything happened to a case. Nobody knows what happened after it, so nothing is measured past it
const tdcKnown = (rows, today) => rows.reduce((l, x) => [x.o, x.e].reduce((a, d) => (d > a && d <= today ? d : a), l), '') || today;
const tdcOpenOn = (rows, day) => rows.filter((x) => x.o <= day && (!x.e || x.e > day)).sort((a, b) => (a.o < b.o ? -1 : a.o > b.o ? 1 : 0));
// The period's cases, in the month each was opened. The months are the ones the bars use (tdMonthly). week: about how many a week
function tdcYear(rows, m, today) {
  const [from] = tdPeriodOf(m, today), months = tdMonthly(m, today).map((x) => ({ ...x, list: tdIn(rows, x.from, x.to).sort((a, b) => (a.o < b.o ? -1 : a.o > b.o ? 1 : 0)) })), list = months.flatMap((x) => x.list), open = list.filter((x) => !x.e).length;
  const first = rows.reduce((l, x) => (x.o < l ? x.o : l), today), start = first > from ? first : from;
  return { from, today, months, list, all: list.length, done: list.length - open, open, week: Math.round((7 * list.length) / Math.max(7, dayNo(today) - dayNo(start) + 1)) };
}
/* How many days each case took, or how old it is so far if it's still open. marks: the share finished within 14, 30 and 90 days, out of ONLY the cases opened at least that long ago.
   Without that, one opened yesterday would count as slow, and the ones still going would be left out as if they'd never happened */
function tdcSpeed(rows, m, today) {
  const known = tdcKnown(rows, today), list = tdIn(rows, ...tdPeriodOf(m, today)).map((x) => ({ ...x, was: x, n: Math.max(0, dayNo(x.e || known) - dayNo(x.o)) }));
  const marks = TDC_DAYS.map((k) => { const old = list.filter((x) => dayNo(known) - dayNo(x.o) >= k), yes = old.filter((x) => x.e && x.n <= k); return { k, old: old.length, yes: yes.length, share: tdShare(yes.length, old.length), days: yes.map((x) => x.n) }; });
  return { known, list, old: marks[0].old, marks: marks.filter((x) => x.old >= TDC_OLD) };
}
// How many were open at the end of each month it can be sure of, then on the last day it knows about. The same whatever period is picked. steady: the first month end since when it has never been over the next ten up
function tdcQueue(rows, today) {
  const known = tdcKnown(rows, today), first = rows.reduce((l, x) => (x.o < l ? x.o : l), today), ends = [], [y, mo] = first.split('-').map(Number);
  for (let i = 0; ; i++) { const d = new Date(Date.UTC(y, mo + i, 0)).toISOString().slice(0, 10); if (d >= known) break; if (dayNo(d) - dayNo(first) >= TDC_BACK) ends.push(d); }
  const l = ends.concat(known).map((d) => { const list = tdcOpenOn(rows, d); return { d, list, n: list.length }; }), was = l[0].n, now = l[l.length - 1].n, top = Math.ceil(now / 10) * 10; let i = l.length - 1; while (i > 0 && l[i - 1].n <= top) i--;
  return { first, known, ends: l, was, now, by: was - now, top, steady: i > 0 && i < l.length - 2 ? l[i].d : '' };
}

/* ============================================================ THE SLIDES */
const TDC_MONTHS = { 3: 'Three', 6: 'Six', 9: 'Nine' };
const tdcTitle = () => (TD.m === 12 ? 'A year of cases' : `${TDC_MONTHS[TD.m]} months of cases`), tdcMonth = (d) => dayWords(d, { month: 'long' }), tdcN = (v) => v.toLocaleString('en-GB');
// Only when it stops well before today: a copy of the numbers, or nobody has read them for a while
const tdcTo = (known, today) => (dayNo(today) - dayNo(known) > 4 ? ` Up to ${dayWords(known)}.` : ''), tdcEach = () => `Every dot is one ${TD.d.sample ? '' : 'real '}case.`;
function tdcYearSlide(d) {
  const s = tdcYear(d.cust, TD.m, d.today);
  return `${tdHead(tdcTitle(), `<p class="td-count tdc-count"><b class="display" data-tdc="all">${tdcN(s.all)}</b><span>cases.<br>About ${s.week} every week.</span></p>`)}
    <td-dots data-k="year" role="img" aria-label="${s.months.map((x) => `${tdMonthName(x)} ${x.list.length}`).join(', ')}. ${s.done} finished, ${s.open} still open."></td-dots>
    <p class="td-key tdc-key"><span class="g"></span><b data-tdc="done">${tdcN(s.done)}</b>finished<span class="a"></span><b data-tdc="open">${tdcN(s.open)}</b>still open<em>${tdcEach()}${tdcTo(tdcKnown(d.cust, d.today), d.today)}</em></p>`;
}
function tdcSpeedSlide(d) {
  const s = tdcSpeed(d.cust, TD.m, d.today), out = s.marks.map((x) => `${tdcN(x.old)} for ${x.k} days`);
  return `${tdHead('How fast we finish')}
    <td-dots data-k="speed" role="img" aria-label="${s.marks.map((x) => `${x.share}% finished within ${x.k} days`).join(', ')}.">${s.marks.map((x, i) => `<div class="tdc-mark ${i ? '' : 'big'} ${x.k === 90 ? 'end' : ''}" data-day="${x.k}"><p><b class="display"><i data-share="${x.k}">${x.share}</i><small>%</small></b><span>${i ? `within<br>${x.k} days` : `finished<br>within ${x.k} days`}</span></p></div>`).join('')}</td-dots>
    <p class="td-key tdc-key"><span class="g"></span>Finished after this many days<span class="a"></span>Still open after this many days<em>Only counts cases old enough: ${out.length > 1 ? `${out.slice(0, -1).join(', ')} and ${out[out.length - 1]}` : out[0]}.${tdcTo(s.known, d.today)}</em></p>`;
}
function tdcQueueSlide(d) {
  const s = tdcQueue(d.cust, d.today), from = tdcMonth(s.ends[0].d);
  return `${tdHead(s.by > 0 ? 'The queue is smaller' : 'How many are open', '', false, `Since ${from}`)}
    <div class="td-pair tdc-pair"><div class="td-big tdc-open"><b class="display" style="--d:${tdcN(Math.max(...s.ends.map((x) => x.n))).length}" data-tdc="now">${tdcN(s.now)}</b><p>cases open <i data-tdc="when">now</i>.</p><small>It was ${tdcN(s.was)} at the end of ${from}.${s.steady ? `<br>${s.top} or fewer at every month end since ${tdcMonth(s.steady)}.` : ''}</small></div>
    <td-dots data-k="queue" role="img" aria-label="Open at the end of each month: ${s.ends.map((x, i) => `${i === s.ends.length - 1 ? 'now' : tdcMonth(x.d)} ${x.n}`).join(', ')}."></td-dots></div>
    <p class="td-key tdc-key"><span class="a"></span>One case, open on that day<em>Cases opened before ${dayWords(s.first, { day: 'numeric', month: 'long', year: 'numeric' })} aren't in the numbers, so this starts in ${from}.${tdcTo(s.known, d.today)}</em></p>`;
}
const tdcFew = (d, n) => d.why.cust || (n >= TD_FEW ? '' : n ? `there ${n === 1 ? 'is' : 'are'} only ${n} in this period` : 'there are none in this period');
// The light behind them is the one for what comes from Sync, as these cases do. The name along the bottom stays the same when the period changes, so it doesn't say how long
TD_THEIRS.push('td-year', 'td-speed', 'td-queue');
TD_MORE.push((d) => ['td-year', 'Every case', 'a year of cases', tdcFew(d, tdIn(d.cust, ...tdPeriodOf(TD.m, d.today)).length), () => tdcYearSlide(d)],
  (d) => { const why = tdcFew(d, tdIn(d.cust, ...tdPeriodOf(TD.m, d.today)).length), old = why ? 0 : tdcSpeed(d.cust, TD.m, d.today).old; return ['td-speed', 'How fast we finish', 'how fast we finish', why || (old >= TDC_OLD ? '' : `only ${plural(old, 'case')} ${old === 1 ? 'is' : 'are'} old enough to count`), () => tdcSpeedSlide(d)]; },
  (d) => ['td-queue', 'The queue', 'how many cases are open', d.why.cust || (d.cust.length >= TD_FEW && tdcQueue(d.cust, d.today).ends.length > 3 ? '' : "the cases don't go back far enough yet"), () => tdcQueueSlide(d)]);

/* ============================================================ THE DOTS
   <td-dots data-k="year"> is one canvas. The browser tells it when it goes on the screen and when it comes off, so it starts and stops by itself.
   Everything is worked out from the time since it started (show), so a slow computer drops pictures and still finishes on time. It ends still, and draws nothing more.
   To see it part way, in the console: document.querySelector('td-dots').show(1200)
   SPEED: no graphics chip is needed. Each kind of dot is drawn once (tdcDot), and then only copied */
const TDC_END = 4200, TDC_SIDE = 30;   // how long it takes, in ms, and how far the canvas goes past the sides of its own box. It goes up to the top of the slide too (this.up), behind the title, so the dots fall in from there
const TDC = { last: '' };   // what was on last, so hiding names doesn't play it again
const tdcIn = (v) => Math.min(1, Math.max(0, v)), tdcMix = (a, b, k) => a.map((v, i) => v + (b[i] - v) * k), tdcInk = (c, a = 1) => `rgba(${c.map(Math.round).join()},${a})`;
const tdcSoft = (q) => (q < .5 ? 4 * q * q * q : 1 - Math.pow(-2 * q + 2, 3) / 2), tdcOut = (q) => 1 - Math.pow(1 - q, 3);
const tdcDrop = (q) => { if (q < .8) return (q / .8) ** 2; const b = (q - .8) / .2; return 1 - .03 * 4 * b * (1 - b); };   // falls faster and faster, with one small bounce
// The same scatter every time, so going back shows the same picture
const tdcRandom = (seed) => () => (seed = (seed * 16807) % 2147483647) / 2147483647;
// One dot. lit: white in the middle, with a glow. deep: the glow without the white, because on the light theme a white middle looks like a ring. ring: hollow. SPEED: a picture of one is only as big as its glow needs, because every pixel of it is copied hundreds of times
function tdcDot(r, c, how, glow, px) {
  const w = Math.ceil(r * (!glow ? 1 : how ? 2.3 : 1.7) * px + 1) * 2, cv = document.createElement('canvas'), x = cv.getContext('2d'), m = w / 2, R = r * px, white = [255, 255, 255]; cv.width = cv.height = w;
  const fill = (stops, r0, r1) => { const g = x.createRadialGradient(m, m, r0, m, m, r1); stops.forEach(([o, s]) => g.addColorStop(o, s)); return g; };
  if (glow) { x.fillStyle = fill([[0, tdcInk(c, .55 * glow)], [.45, tdcInk(c, .2 * glow)], [1, tdcInk(c, 0)]], R * .8, m); x.fillRect(0, 0, w, w); }
  x.beginPath();
  if (how === 'ring') { x.lineWidth = Math.max(1.6 * px, R * .34); x.arc(m, m, R - x.lineWidth / 2, 0, 7); x.fillStyle = tdcInk(c, .22); x.fill(); x.strokeStyle = tdcInk(c); x.stroke(); }
  else { x.arc(m, m, R, 0, 7); x.fillStyle = fill(how === 'lit' ? [[0, '#fff'], [.3, tdcInk(tdcMix(c, white, .86))], [.72, tdcInk(tdcMix(c, white, .16))], [1, tdcInk(c)]] : [[0, tdcInk(tdcMix(c, white, .3))], [.75, tdcInk(c)], [1, tdcInk(c)]], 0, R); x.fill(); }
  return { cv, r };
}
// As big as the dots can be, w wide and h high, for a pile of this many: how many across (c), and how far apart (p). full: a little smaller is fine if the piles then touch, so they read as one shape
function tdcPack(w, h, most, cap, full) { let best = null; for (let c = 1; c < 60; c++) { const p = Math.min(w / c, h / Math.ceil(most / c), cap); if (!best || p > best.p + .01) best = { c, p }; } if (full) { const p = Math.min(w / (best.c + 1), best.p); if (p > best.p * .8 && best.p * best.c < w * .9) best = { c: best.c + 1, p }; } return best; }
const tdcSlot = (i, middle, base, g) => [middle + ((i % g.c) - (g.c - 1) / 2) * g.p, base - (Math.floor(i / g.c) + .5) * g.p];

class TdDots extends (globalThis.HTMLElement || Object) {   // a test with no page can still read the sums above
  connectedCallback() {
    if (this.cv || !TD.d) return;
    this.cv = document.createElement('canvas'); this.cv.setAttribute('aria-hidden', 'true'); this.prepend(this.cv); this.g = this.cv.getContext('2d');
    const k = `${this.dataset.k} ${TD.m}`, again = TDC.last === k && this.closest('.ps')?.style.getPropertyValue('--dir').trim() === '0'; TDC.last = k; this.t = calm() || again ? TDC_END : 0;
    this.fit(); this.show(this.t);
    this.seen = new ResizeObserver(() => { if (this.fit()) this.show(this.t, true); }); this.seen.observe(this);
    this.theme = new MutationObserver(() => { this.w = 0; if (this.fit()) this.show(this.t, true); }); this.theme.observe(document.documentElement, { attributes: true, attributeFilter: ['data-theme'] });
    if (this.t < TDC_END) this.play();
  }
  disconnectedCallback() { cancelAnimationFrame(this.frame); this.seen?.disconnect(); this.theme?.disconnect(); }
  // From wherever it's got to. The clock starts with the first picture, not when it was asked for
  play() { let was = 0; const next = (ms) => { if (!this.isConnected) return; const to = this.t + (was ? Math.min(120, ms - was) : 0); was = ms; this.show(to, true); if (to < TDC_END) this.frame = requestAnimationFrame(next); }; this.frame = requestAnimationFrame(next); }
  // The picture this many ms in. going: it's carrying on afterwards
  show(t, going) { if (!going) cancelAnimationFrame(this.frame); this.t = Math.min(TDC_END, t); if (!this.w) return; this.ink(1).clearRect(-TDC_SIDE - 1, -this.up - 1, this.w + 2 * TDC_SIDE + 2, this.h + this.up + 2); this.draw(this.t); }
  // Works everything out again for the space it has. false when that hasn't changed
  fit() {
    const w = this.clientWidth, h = this.clientHeight, px = Math.min(2, devicePixelRatio || 1); if (!w || !h || (w === this.w && h === this.h && px === this.px)) return false; const up = Math.min(200, Math.max(0, Math.round(this.getBoundingClientRect().top - this.closest('.ps').getBoundingClientRect().top)));
    Object.assign(this, { w, h, px, up }); this.cv.width = Math.round((w + 2 * TDC_SIDE) * px); this.cv.height = Math.round((h + up) * px); this.cv.style.cssText = `left:${-TDC_SIDE}px;top:${-up}px;width:${w + 2 * TDC_SIDE}px;height:${h + up}px`; this.ox = Math.round(TDC_SIDE * px); this.oy = Math.round(up * px); this.bare = true;
    const css = getComputedStyle(this), hex = (n) => lightRGB(css.getPropertyValue(n).trim()).map((v) => v * 255), vw = innerWidth / 100, size = (lo, v, hi) => Math.max(lo, Math.min(hi, v * vw));
    this.c = { g: hex('--td-g'), a: hex('--td-a'), pink: hex('--pink'), purple: hex('--purple'), text: hex('--text'), soft: hex('--text-2'), glow: +css.getPropertyValue('--glow') || 0 }; this.f = { s: size(14, 1.2, 23), n: size(17, 1.65, 31), face: css.fontFamily };
    this.draw = this[this.dataset.k](); return true;
  }
  dots(r) { const c = this.c, dot = (k, how, glow = 0) => tdcDot(r, k, how, glow * c.glow, this.px); return { new: [0, .2, .4, .6, .8, 1].map((k) => dot(tdcMix(c.purple, c.pink, k), '', .5)), done: dot(c.g, ''), lit: dot(c.g, document.documentElement.dataset.theme === 'light' ? 'deep' : 'lit', 1), open: dot(c.a, 'ring', .5), flash: dot([255, 255, 255], '', .8) }; }
  // A dot at x, y. SPEED: on whole pixels at its own size it's a straight copy, half as fast again on a computer with no graphics chip. That needs the canvas without its scale, and ink() puts that back for words and lines
  put(d, x, y, a = 1, k = 1) {
    if (a <= 0) return; const g = this.g, X = this.ox + x * this.px, Y = this.oy + y * this.px, full = Math.abs(k - 1) < .001, w = full ? d.cv.width : d.cv.width * k; if (!this.bare) { this.bare = true; g.setTransform(1, 0, 0, 1, 0, 0); }
    g.globalAlpha = Math.min(1, a); if (full) g.drawImage(d.cv, Math.round(X - w / 2), Math.round(Y - w / 2)); else g.drawImage(d.cv, X - w / 2, Y - w / 2, w, w);
  }
  ink(a) { if (this.bare) { this.bare = false; this.g.setTransform(this.px, 0, 0, this.px, this.ox, this.oy); } this.g.globalAlpha = Math.min(1, a); return this.g; }
  say(words, x, y, size, { c = this.c.soft, a = 1, at = 'center', bold = 600 } = {}) { if (a <= 0) return; const g = this.ink(a); g.font = `${bold} ${size}px ${this.f.face}`; g.textAlign = at; g.fillStyle = tdcInk(c); g.fillText(words, x, y); }
  // Where something falling from the top of the slide to y is by now, and how much of it can be seen: it comes in out of nothing, so there's no edge where it starts
  fall(y, q) { return -this.up + (y + this.up) * tdcDrop(q); }
  near(y) { return tdcIn((y + this.up) / 70); }
  line(x1, y1, x2, y2, c, a, wide = 1.5, dash = []) { const g = this.ink(a); g.strokeStyle = tdcInk(c); g.lineWidth = wide; g.setLineDash(dash); g.beginPath(); g.moveTo(x1, y1); g.lineTo(x2, y2); g.stroke(); g.setLineDash([]); }
  // The words beside the picture that count along with it
  tell(k, v) { const root = this.closest('.ps'), e = (this.words ||= {})[k] ||= root && root.querySelector(k.startsWith('#') ? `[data-share="${k.slice(1)}"]` : `[data-tdc="${k}"]`); if (e && e.textContent !== v) e.textContent = v; }

  /* ---------- 1. a year of cases: they pour in on the day they were opened, then the finished ones light up on the day they were finished */
  // Where every case goes. The next slide starts from the same places
  yearLay() {
    const s = tdcYear(TD.d.cust, TD.m, TD.d.today), base = this.h - this.f.s * 2, w = this.w / s.months.length, g = tdcPack(w * .84, base - this.f.n * 2.1, Math.max(1, ...s.months.map((x) => x.list.length)), this.w / 40), at = new Map();
    s.months.forEach((x, m) => x.list.forEach((c, i) => at.set(c, tdcSlot(i, w * (m + .5), base, g).concat(m, Math.floor(i / g.c), Math.floor((x.list.length - 1) / g.c), i + g.c >= x.list.length)))); return { s, base, w, g, at, r: g.p * .41 };
  }
  year() {
    const { s, base, w, g, at, r } = this.yearLay(), rnd = tdcRandom(24122026), D = this.dots(r), a = dayNo(s.from), span = Math.max(1, dayNo(s.today) - a), last = s.months.length - 1, FALL = 680, LIT = 2650, OPEN = 3620;
    const l = s.list.map((c) => { const [x, y, m, row, top, tip] = at.get(c); return { x, y, m, x0: x + (rnd() - .5) * w * .5, at: 40 + 1850 * ((dayNo(c.o) - a) / span) + rnd() * 90, lit: c.e ? LIT + 950 * ((dayNo(c.e) - a) / span) : OPEN + rnd() * 160, open: !c.e, tip, dim: top ? .62 + (.38 * row) / top : 1, d: D.new[Math.round((5 * m) / Math.max(1, last))] }; });
    const full = s.months.map((x, m) => l.reduce((a, c) => (c.m === m ? Math.max(a, c.at + FALL) : a), 0));
    return (t) => {
      let all = 0, done = 0, open = 0; this.line(0, base + 1, this.w, base + 1, this.c.text, .16);
      for (const c of l) {
        const q = (t - c.at) / FALL; if (q <= 0) continue; const lit = tdcIn((t - c.lit) / 380), y = q < 1 ? this.fall(c.y, q) : c.y, x = q < 1 ? c.x0 + (c.x - c.x0) * tdcOut(q) : c.x;
        if (q >= .8) all++; if (t >= c.lit) { if (c.open) open++; else done++; }
        if (lit < 1) this.put(c.d, x, y, (q < 1 ? this.near(y) : 1) * (1 - lit)); if (!lit) continue;
        const pop = 1 + (c.open ? .55 : .4) * Math.sin(Math.PI * lit); this.put(c.open ? D.open : c.tip ? D.lit : D.done, x, y, lit * (c.open || c.tip ? 1 : c.dim), pop); if (lit < 1) this.put(D.flash, x, y, Math.sin(Math.PI * lit) * .7, .8);
      }
      s.months.forEach((x, m) => { if (x.list.length) this.say(x.list.length, w * (m + .5), base - Math.ceil(x.list.length / g.c) * g.p - this.f.n * .45, this.f.n, { c: this.c.text, bold: 700, a: tdcIn((t - full[m]) / 250) }); this.say(tdMonthName(x), w * (m + .5), base + this.f.s * 1.55, this.f.s, { bold: 450 }); });
      this.tell('all', tdcN(all)); this.tell('done', tdcN(done)); this.tell('open', tdcN(open));
    };
  }

  /* ---------- 2. how fast we finish: everything starts on day 0 and the days go by. A case drops out on the day it was finished, and one that's still open drops out at the age it is now */
  speed() {
    const was = this.yearLay(), s = tdcSpeed(TD.d.cust, TD.m, TD.d.today), rnd = tdcRandom(14), f = this.f, base = this.h - f.s * 2, LATE = 96, u = this.w / 49.4, day = (n) => (n > 90 ? LATE : n), bin = (n) => Math.ceil(day(n) / 2), X = (d) => u * (d / 2 + .5), GO = 800, HALF = 1950, ON = 2250, END = 3450, FALL = 430;
    const when = (n) => (n <= 14 ? GO + ((HALF - GO) * n) / 14 : ON + ((END - ON) * (n - 14)) / (LATE - 14)), now = (t) => (t < GO ? 0 : t < HALF ? (14 * (t - GO)) / (HALF - GO) : t < ON ? 14 : Math.min(LATE, 14 + ((LATE - 14) * (t - ON)) / (END - ON)));
    const piles = new Map(); s.list.forEach((c) => { const b = bin(c.n); if (!piles.has(b)) piles.set(b, []); piles.get(b).push({ c, lane: rnd(), off: (rnd() + rnd() + rnd() - 1.5) * 34, wait: rnd() * 220, open: !c.e }); });
    const g = tdcPack(u * .95, base - 4, Math.max(1, ...[...piles.values()].map((p) => p.length)), this.w / 60, true), r = Math.max(1.6, g.p * .42), D = this.dots(r), big = was.r / r, l = [], fast = X(14) + u / 2;
    // The lowest lands first, and the ones still open sit on top
    piles.forEach((p, b) => p.sort((x, y) => x.open - y.open || y.lane - x.lane).forEach((x, i) => { const done = p.filter((y) => !y.open).length; const [ex, ey] = tdcSlot(i, u * (b + .5), base, g), [wx, wy, , row, top, tip] = was.at.get(x.c.was); l.push({ ...x, ex, ey, wx, wy, y: (.04 + .84 * x.lane) * base, tip: !x.open && x.c.n <= 14 && i + g.c >= done, yes: x.c.n <= 14, d: D.new[Math.floor(rnd() * 6)], from: x.open ? D.open : tip ? D.lit : D.done, dim: x.open ? 1 : top ? .62 + (.38 * row) / top : 1, drop: when(day(x.c.n)) }); }));
    const marks = [...this.querySelectorAll('.tdc-mark')]; marks.forEach((m) => { const k = +m.dataset.day, x = X(k) + u / 2; m.style.bottom = `${this.h - base}px`; if (k === 90) m.style.right = `${this.w - x}px`; else m.style.left = `${x}px`; });
    const ticks = [[0, 'Same day'], [14, '14 days'], [30, '30 days'], [60, '60 days'], [90, '90 days'], [LATE, 'Later']];
    return (t) => {
      const n = now(t), front = X(n); this.line(0, base + 1, this.w, base + 1, this.c.text, .16);
      const half = tdcIn((t - HALF) / 400); if (half) { const G = this.ink(1), wash = G.createLinearGradient(0, base, 0, 0); wash.addColorStop(0, tdcInk(this.c.g, .2 * half)); wash.addColorStop(1, tdcInk(this.c.g, 0)); G.fillStyle = wash; G.fillRect(0, 0, fast, base); }
      for (const c of l) {
        const q = (t - c.drop) / FALL, sway = Math.sin(t / 210 + c.lane * 40) * 5, sx = front + c.off, sy = c.y + sway;
        if (q < 0) { const j = tdcSoft(tdcIn((t - c.wait) / (GO - 220))), k = big + (1 - big) * j; if (j < 1) this.put(c.from, c.wx + (sx - c.wx) * j, c.wy + (sy - c.wy) * j, (1 - j) * c.dim, k); if (j) this.put(c.d, c.wx + (sx - c.wx) * j, c.wy + (sy - c.wy) * j, j, k); continue; }
        const e = tdcIn(q), x0 = X(day(c.c.n)) + c.off, y0 = c.y, x = x0 + (c.ex - x0) * tdcOut(e), y = y0 + (c.ey - y0) * tdcDrop(e), k = tdcIn(e * 2.4); if (k < 1) this.put(c.d, x, y, 1 - k); this.put(c.open ? D.open : c.tip ? D.lit : D.done, x, y, k * (c.open || c.yes ? 1 : .6));
      }
      ticks.forEach(([d, words], i) => { const on = t >= TDC_END ? 1 : tdcIn((n - d - 5) / 4); this.say(words, i ? X(d) + (d === 14 || d === 30 || d === 90 ? u / 2 : 0) : 0, base + f.s * 1.55, f.s, { a: d === LATE ? tdcIn((t - END) / 300) : t < GO ? 0 : d === 90 ? tdcIn((n - 88) / 4) : on, at: i ? 'center' : 'left', bold: 450 }); });
      if (t >= GO - 200 && n < 86) this.say(`Day ${Math.round(n)}`, Math.max(f.s * 1.6, front), base + f.s * 1.6, f.s * 1.15, { c: this.c.text, bold: 700, a: tdcIn((t - GO + 200) / 200) * tdcIn((86 - n) / 5) });
      s.marks.forEach((m) => this.tell(`#${m.k}`, String(t >= TDC_END || n >= m.k ? m.share : tdShare(m.days.filter((x) => x <= n && t > GO).length, m.old)))); marks.forEach((m) => m.classList.toggle('on', m.dataset.day === '14' ? t > GO : n >= +m.dataset.day - 8));
    };
  }

  /* ---------- 3. the queue: everything open at the end of a month moves on to the next one. The finished ones turn green and leave, and the new ones drop in */
  queue() {
    const s = tdcQueue(TD.d.cust, TD.d.today), E0 = s.ends, N = E0.length, f = this.f, base = this.h - f.s * 2, w = this.w / N, top = Math.max(1, ...E0.map((x) => x.n)), g = tdcPack(w * .8, base - f.n * 1.9, top, this.w / 34), r = g.p * .41, D = this.dots(r), rnd = tdcRandom(69), FILL = 700, STEP = Math.min(430, 2850 / Math.max(1, N - 1)), MOVE = Math.max(300, STEP * 1.1);
    const at = E0.map((x, m) => new Map(x.list.map((c, i) => [c, tdcSlot(i, w * (m + .5), base, g)]))), wait = new Map(TD.d.cust.map((c) => [c, rnd()])), high = (n) => (n / g.c) * g.p;
    return (t) => {
      this.line(0, base + 1, this.w, base + 1, this.c.text, .16); const step = (t - FILL) / STEP, over = t >= FILL + (N - 1) * STEP;
      // How high it was at the start, carried across so the drop can be seen
      const y0 = base - high(E0[0].n), reach = tdcIn((t - FILL) / ((N - 1) * STEP)), end = tdcIn((t - FILL - (N - 1) * STEP - 60) / 350); if (reach > 0 && s.by > 0) this.line(w * .5 + (g.c * g.p) / 2 + 6, y0, w * .5 + (g.c * g.p) / 2 + 6 + (this.w - w * .5 - (g.c * g.p) / 2 - 6) * reach, y0, this.c.soft, .55, 2, [3, 8]);
      E0.forEach((x, m) => {
        const there = m === 0 ? 1 : tdcIn((t - FILL - (m - 1) * STEP) / MOVE), left = m === N - 1 ? 0 : tdcIn((t - FILL - m * STEP) / MOVE); if (!there) return;
        const dim = 1 - .58 * left;
        x.list.forEach((c) => {
          const [ex, ey] = at[m].get(c), before = m && at[m - 1].get(c), late = wait.get(c); let a = dim, px = ex, py = ey;
          if (m === 0) { const q = (t - late * (FILL - 380)) / 380; if (q <= 0) return; if (q < 1) { py = this.fall(ey, q); a *= this.near(py); } }
          else if (there < 1) { if (before) { const q = tdcSoft(tdcIn((there - late * .25) / .75)); px = before[0] + (ex - before[0]) * q; py = before[1] + (ey - before[1]) * q - Math.sin(Math.PI * q) * 16; } else { const q = tdcIn((there - late * .3) / .7); if (!q) return; py = this.fall(ey, q); a *= this.near(py); } }
          this.put(D.open, px, py, a);
        });
        // The ones that were finished before the next month end
        if (m < N - 1 && left > 0 && left < 1) x.list.forEach((c) => { if (at[m + 1].has(c)) return; const [px, py] = at[m].get(c), q = tdcIn((left - wait.get(c) * .3) / .7); this.put(D.lit, px, py, Math.sin(Math.PI * q), 1 + .5 * q); });
        const last = m === N - 1, key = last || m === 0, a = tdcIn((there - .55) / .45) * (m === 0 ? tdcIn((t - 380) / 250) : 1); const ny = base - Math.ceil(x.n / g.c) * g.p - f.n * .42; if (m && a) this.ink(1).clearRect(w * (m + .5) - f.n, ny - f.n, f.n * 2, f.n * 1.2); this.say(x.n, w * (m + .5), ny, key ? f.n * 1.3 : f.n, { c: key ? this.c.text : this.c.soft, bold: 700, a }); this.say(last ? 'Now' : dayWords(x.d, { month: 'short' }), w * (m + .5), base + f.s * 1.55, f.s, { bold: last ? 700 : 450, c: last ? this.c.text : this.c.soft, a: m === 0 ? 1 : there });
      });
      if (s.by > 0) this.say(`${s.by} fewer`, w * (N - .5), y0 - f.n * .5, f.n, { c: this.c.text, bold: 700, a: end });
      const m = over ? N - 1 : Math.max(0, Math.min(N - 2, Math.floor(step))), k = step < 0 ? 0 : over ? 1 : tdcIn((step - m) * STEP / MOVE), to = E0[Math.min(N - 1, m + 1)]; this.tell('now', tdcN(t < FILL ? E0[0].list.filter((c) => t >= wait.get(c) * (FILL - 380) + 300).length : over ? s.now : Math.round(E0[m].n + (to.n - E0[m].n) * k)));
      const i = over ? N - 1 : m + (k > .5 ? 1 : 0); this.tell('when', i === N - 1 ? 'now' : `on ${dayWords(E0[i].d, { day: 'numeric', month: 'short' })}`);
    };
  }
}
globalThis.customElements?.define('td-dots', TdDots);
