// SAM Technical: Team Day, where we were before ORBIT and where we are now, what we promise customers, and what it took to build (24 Dec 2026). The rest of Team Day is team-day.js and team-day-samsync.js, loaded first.

/* What we promise customers, for the slide with that name. Our service descriptions aren't public and this code is, so it stays empty here and the slide leaves itself out.
   Each is { say: the promise in a few words, was: how we did it, now: what does it today, k: whose (o ORBIT, s Sync, b both) or 'next' when it isn't built yet } */
const TDT_PROMISES = [];

/* The customers' scores and how many problems ORBIT is tracking: always ORBIT's own, read as Team Day opens, once enough customers are scored to be fair. Never typed in here.
   CAREFUL: these don't show that anything was fixed, that health went up, or that a customer didn't know */
const TDT_NOW = null;

/* ============================================================ WHAT IT TOOK, counted from the code's own history on 24 December 2026. Count it all again just before the day. In every line, git means git -C <the repository>
   from    the first commit: git log --reverse --date=short --format=%ad origin/main
   days    commits each day from then on, without the ones that only merge: git log --no-merges --date=format-local:%Y-%m-%d --format=%ad origin/main, grouped by day. A day with none is a 0. They add up to git rev-list --count --no-merges origin/main
   merged  pull requests that reached main. NOT the highest number, because issues share the numbers. 261 commits called "Merge pull request #", and 22 that GitHub squashed into one, whose name ends in (#number)
   tests   771 [Fact] and [Theory] in the .cs files, 406 it( and test( in the web and browser tests, and 570 Check( in orbit/tests/Orbit.Tests. One that runs with several examples counts once. ORBIT's 12 page test files aren't counted, because their checks have no names
   CAREFUL: it starts with the version we use today. There was an ORBIT and a SAMSync before it, and the slide says so. Never hours or lines of code: AI tools helped */
const TDT_BUILD = { from: '2026-12-02', days: [4, 10, 0, 0, 0, 0, 0, 10, 7, 0, 0, 0, 16, 42, 23, 24, 17, 0, 0, 21, 142, 141, 27], merged: 283, tests: 1747 };

/* ============================================================ WORDS TO CHANGE BEFORE THE DAY. "About 2 hours" is TD_HOURS in team-day.js */
const TDT_ASK = 'How healthy are our customers?', TDT_SAY = ['Nobody could tell you.', 'Now anybody can.'];
// Three things about before, and what each of them is now: [a few words, one short line]. n: how many customers have a score, avg: their average, fix: how many problems ORBIT is tracking
const TDT_WAS = [['One by one', "We opened every customer's platform by hand."], [`About ${TD_HOURS} ${TD_HOURS === 1 ? 'hour' : 'hours'}`, 'Every morning, by our own estimate.'], ['Ages', 'To get everything together for one case.']];
const TDT_IS = (n, avg, fix) => [['All at once, every day', `${plural(n, 'customer')} so far, averaging ${avg} out of 100.`], fix ? [`${plural(fix, 'thing')} to fix`, 'Already found, and all on one page.'] : ['Nothing to fix', 'Everything ORBIT found is gone.'], ['Already written', 'The case for anything it finds, ready for us to check.']];
const TDT_KEPT = 'Same promises. A better way to keep them.', TDT_OURS = 'Built by us, one day at a time.';
// Whose slides they are, for the light behind them
TD_OURS.push('td-before', 'td-promise', 'td-made');

/* ============================================================ BEFORE, AND NOW
   Before: a grey screen, with somebody opening one customer after another and never finding out. Press Next and ORBIT pulls all of it together: every customer lights up at once, and the colour comes back.
   Everything rests where it ends up, so somebody who asked for less movement sees each half finished. SPEED: only transform and opacity move */
// The customers it's about: the numbers above, or ORBIT's own as Team Day opened. null when neither has enough, or when nobody is counting problems, because then it can't say how many there are
function tdtNow(d) {
  if (TDT_NOW) return TDT_NOW; if (d.why.problems) return null;
  const scores = d.health.filter((x) => x.days.length).map((x) => x.days[x.days.length - 1].s).sort((a, b) => b - a); return scores.length >= TD_FEW ? { scores, toFix: d.problems.filter((x) => !x.e).length } : null;
}
const tdtPointer = '<svg class="tdt-ptr" viewBox="0 0 24 24" aria-hidden="true"><path d="M4 2.5v17.2l4.6-4.1 2.9 6.3 3-1.4-2.9-6.2h6.2z"/></svg>';
function tdtBefore(now, step) {
  const s = now.scores, n = s.length, rows = Math.ceil(n / 9), cols = Math.ceil(n / rows), avg = Math.round(s.reduce((t, x) => t + x, 0) / n), slot = 2.7 / n, name = (i) => `Customer ${i < 26 ? String.fromCharCode(65 + i) : i + 1}`;
  // kx, ky: how far it is from the middle, in customers. y, r: windows left where somebody last put them
  const cell = (v, i) => { const kx = (cols - 1) / 2 - (i % cols), ky = (rows - 1) / 2 - Math.floor(i / cols), win = `<span class="tdt-win"><small>${name(i)}</small><b class="display">?</b></span>`;
    return `<li style="--kx:${kx};--ky:${ky};--y:${[7, -6, 5, -8, 4, -5, 8][i % 7]}%;--r:${[-1.4, 1, -.7, 1.5, -1.1, .8, -1.3][i % 7]}deg;--at:${(.7 + i * slot).toFixed(2)}s;--slot:${slot.toFixed(2)}s"><span class="tdt-w"${step ? ' aria-hidden="true"' : ''}>${win}${step ? '' : tdtPointer}</span>${step ? `<span class="tdt-s" style="--lv:var(--td-${healthLvl(v)})">${tdDial(v, healthLvl(v), `<b class="display">${v}</b>`)}<small>${name(i)}</small></span>` : ''}</li>`; };
  // Both halves are always in there, one of them out of sight, so nothing jumps when Next is pressed
  const was = TDT_WAS, is = TDT_IS(n, avg, now.toFix), fact = ([b, t], k) => `<div class="${k}"${(k === 'n') !== !!step ? ' aria-hidden="true"' : ''}><b class="display">${E(b)}</b><span>${E(t)}</span></div>`;
  return `${tdHead(E(TDT_ASK), '', !!TDT_NOW, step ? `Technical health, with ORBIT` : 'Technical health, before ORBIT')}<div class="tdt ${step ? 'now' : 'was'}" style="--cols:${cols};--rows:${rows}">
    <div class="tdt-bg" aria-hidden="true"><i class="veil"></i>${step ? '<i class="wave"></i><i class="wave late"></i>' : ''}</div>
    <div class="tdt-say"><p class="display o"${step ? ' aria-hidden="true"' : ''}>${E(TDT_SAY[0])}</p>${step ? `<p class="display n">${E(TDT_SAY[1])}</p>` : ''}</div>
    <div class="tdt-desk"><ol>${s.map(cell).join('')}</ol>${step ? `<span class="tdt-orb" aria-hidden="true">${tdMark('o')}</span>` : ''}</div>
    <ol class="tdt-facts">${was.map((x, i) => `<li style="--i:${i}">${fact(x, 'o')}${fact(is[i], 'n')}</li>`).join('')}</ol></div>`;
}

/* ============================================================ WHAT WE PROMISE
   Each promise is on the left, how we did it fades back, and a light runs along the row to what does it now. The one that's still to come only gets a dashed line */
function tdtPromise() {
  const row = (x, i) => { const next = x.k === 'next'; return `<li class="${next ? 'next' : ''}" style="--i:${i}"><b>${E(x.say)}</b><span class="was">${E(x.was)}</span><i class="run" aria-hidden="true"><i></i></i><div class="now">${next ? '<em>Next</em>' : tdMark(x.k)}<span>${E(x.now)}</span></div></li>`; };
  return `${tdHead(E(TDT_KEPT), '', true, 'From our own service descriptions')}<div class="tdt-keep"><div class="tdt-cols" aria-hidden="true"><span>What we promise</span><span>Before</span><span>Now</span></div><ol>${TDT_PROMISES.map(row).join('')}</ol></div>`;
}

/* ============================================================ WHAT IT TOOK
   A real calendar: a square for every day, lighting up in order, brighter for more work. Up to six weeks it reads like a wall calendar. Past that each week is a column, so half a year still fits */
function tdtMade(b) {
  const n = b.days.length, a = dayNo(b.from), lead = (new Date(b.from).getUTCDay() + 6) % 7, weeks = Math.ceil((lead + n) / 7), wall = weeks <= 6, most = Math.max(...b.days), worked = b.days.filter((x) => x).length, last = dayOn(a + n - 1), many = (v) => v.toLocaleString('en-GB');
  // Where a day goes: [column, row]. The first row is the names of the days, or of the months
  const at = (i) => { const w = Math.floor(i / 7), d = i % 7; return `grid-column:${(wall ? d : w) + 1};grid-row:${(wall ? w : d) + 2}`; }, month = (d) => dayWords(d, { month: 'short' });
  const cells = Array.from({ length: weeks * 7 }, (_, i) => { const k = i - lead, d = dayOn(a + k), v = b.days[k], day = +d.slice(8); if (v == null) return `<li class="off" style="${at(i)}">${wall ? day : ''}</li>`;
    return `<li class="${v ? 'on' : ''}${k === n - 1 ? ' last' : ''}" style="${at(i)};--at:${(.35 + (1.9 * k) / n).toFixed(2)}s;--v:${(.26 + .74 * Math.sqrt(v / most)).toFixed(2)}">${v ? '<i></i>' : ''}${wall ? `<span>${day}${!k || day === 1 ? ` ${month(d)}` : ''}</span>` : ''}</li>`; });
  const names = wall ? ['Mon', 'Tue', 'Wed', 'Thu', 'Fri', 'Sat', 'Sun'].map((t, i) => [i, t]) : Array.from({ length: weeks }, (_, w) => [w, dayOn(a - lead + w * 7 + 6)]).filter(([w, d]) => !w || +d.slice(8) < 8).map(([w, d]) => [w, month(d)]);
  const sum = ([v, t, say], i) => `<li style="--i:${i}"><b class="display">${many(v)}</b><div><span>${t}</span><small>${say}</small></div></li>`;
  return `${tdHead(E(TDT_OURS), '', true, `${dayWords(b.from, { day: 'numeric', month: 'long', ...(b.from.slice(0, 4) === last.slice(0, 4) ? {} : { year: 'numeric' }) })} to ${dayWords(last, { day: 'numeric', month: 'long', year: 'numeric' })}`)}
    <div class="tdt-made"><section class="td-panel"><ol class="tdt-cal ${wall ? 'wall' : 'long'}" style="--w:${wall ? 7 : weeks};--h:${wall ? weeks : 7}" role="img" aria-label="A calendar of the ${n} days since we started. We worked on ${worked} of them">${names.map(([i, t]) => `<li class="nm" style="grid-column:${i + 1};grid-row:1">${t}</li>`).join('')}${cells.join('')}</ol>
      <p class="td-key">Each square is a day. The brighter it is, the more we did.<em>The versions of ORBIT and Sync before these aren't counted.</em></p></section>
      <ol class="td-panel tdt-sums" style="--i:1">${[[worked, 'days we worked on it', `out of ${many(n)}, first to last`], [b.merged, 'changes merged', 'big ones and small ones'], [b.tests, 'automated tests', 'to tell us if something breaks']].map(sum).join('')}</ol></div>`;
}

TD_MORE.push((d) => { const now = tdtNow(d); return ['td-before', 'Before ORBIT', 'before ORBIT', now ? '' : d.why.problems || "ORBIT hasn't scored enough customers yet", (step) => tdtBefore(now, step), 2]; },
  () => ['td-made', 'Built by us', 'what it took to build', '', () => tdtMade(TDT_BUILD)]);
// With no promises there's no slide, and the first slide doesn't say anything was left out: that would only be a note to ourselves
if (TDT_PROMISES.length) TD_MORE.push(() => ['td-promise', 'What we promise', 'what we promise', '', tdtPromise]);
