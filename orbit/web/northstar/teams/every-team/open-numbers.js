// Numbers that open: click a big number and it splits into the customers behind it
/* ============================================================ NUMBERS THAT OPEN (Rob, 22 Dec 2026)
   A number in a team's kpis can say who makes it up, as its sixth thing. Use one of these three, so the number on the page and the customers behind it always come from the same sum:
     adds(list, f)       everyone's amount, added up         e.g. savings found
     counts(list, f)     how many customers, and f(c) shown beside each one   e.g. reports blocked, with their readiness
     averages(list, f)   the average of everyone's score
   A number without one, such as the made-up samples, stays an ordinary card and can't be clicked.
   CAREFUL: the panel says "add up to exactly", so f has to give whole numbers for adds */
const adds = (list, f) => ({ kind: 'adds', rows: list.map((c) => [c.n || c.name, f(c)]).filter((r) => r[1]) });
const counts = (list, f, fmt) => ({ kind: 'counts', fmt, rows: list.map((c) => [c.n || c.name, f(c)]) });
const averages = (list, f) => ({ kind: 'averages', rows: list.map((c) => [c.n || c.name, f(c)]) });
// The number itself. Used in kpis, so it can't disagree with the panel
const total = (w) => { const s = w.rows.reduce((t, r) => t + r[1], 0); return w.kind === 'adds' ? s : w.kind === 'counts' ? w.rows.length : w.rows.length ? Math.round(s / w.rows.length) : 0; };
// In full here, not shortened as it is on the card: £18,400 rather than £18k
const inFull = (v, fmt) => (fmt === 'gbp' ? '£' + v.toLocaleString('en-GB') : fmt === 'days' ? plural(v, 'day') : v.toLocaleString('en-GB') + (fmt === 'pct' ? '%' : ''));
const NUM_MOST = 24;   // customers shown. The rest are added up in the last line

// The number that was clicked, as [words, number, how to show it, small words, colour, who]
function numAt(key) {
  if (key === 'book') { const b = bookSums(); return ['Average technical health', b.avg, '', '', '', averages(b.all, (x) => x.score)]; }
  return teamOf(S.team).kpis()[+key];
}
function openNum(el) {
  const [words, v, fmt, , , w] = numAt(el.dataset.num); if (!w || !w.rows.length) return; shutNum(true);
  const f = w.kind === 'counts' ? w.fmt || '' : fmt, rows = w.rows.slice().sort((a, b) => (w.kind === 'averages' ? a[1] - b[1] : b[1] - a[1])), show = rows.slice(0, NUM_MOST), rest = rows.slice(NUM_MOST), top = Math.max(1, ...rows.map((r) => r[1])), sum = rows.reduce((t, r) => t + r[1], 0), n = plural(rows.length, 'customer');
  const says = w.kind === 'adds' ? `${n} ${rows.length === 1 ? 'adds' : 'add'} up to exactly ${inFull(sum, f)}.` : w.kind === 'counts' ? `${n}, each counted once.` : `The average of ${n}: ${inFull(sum)} ÷ ${rows.length} = ${(sum / rows.length).toLocaleString('en-GB', { maximumFractionDigits: 1 })}${fmt === 'pct' ? '%' : ''}.`;
  const box = el.closest('.kpis, .bh'), o = document.createElement('section'); o.className = 'openup'; o.dataset.from = el.dataset.num; o.setAttribute('aria-label', words);
  o.innerHTML = `<header><b class="display">${w.kind === 'averages' ? inFull(v, fmt) : inFull(v, w.kind === 'counts' ? '' : fmt)}</b><span>${words}</span><button class="btn q sm" data-shutnum>Close</button></header>
    <div class="ou-who">${show.map(([name, x], i) => `<button data-open="1" data-c="${E(name)}" style="--n:${Math.min(i, 9)}"><b class="display">${inFull(x, f)}</b><span>${E(name)}</span><i style="width:${Math.max(3, (100 * x) / top)}%"></i></button>`).join('')}</div>
    <p>${says}${rest.length ? ` The ${plural(rest.length, 'other customer')} not shown here ${w.kind === 'adds' ? `${rest.length === 1 ? 'makes' : 'make'} up ${inFull(rest.reduce((t, r) => t + r[1], 0), f)} of it` : rest.length === 1 ? 'is included' : 'are included'}.` : ''}</p>`;
  box.append(o); o.querySelector('[data-shutnum]').focus({ preventScroll: true }); if (calm()) return;
  o.animate([{ clipPath: cutTo(o.getBoundingClientRect(), el.getBoundingClientRect(), 20) }, { clipPath: 'inset(0px 0px 0px 0px round 20px)' }], { duration: 480, easing: UNFOLD });
}
function shutNum(now) {
  const o = document.querySelector('.openup'); if (!o) return; const from = document.querySelector(`[data-num="${o.dataset.from}"]`); if (now !== true) from?.focus({ preventScroll: true });
  if (now === true || calm() || !from) { o.remove(); return; } o.inert = true;
  o.animate([{ clipPath: 'inset(0px 0px 0px 0px round 20px)', opacity: 1 }, { clipPath: cutTo(o.getBoundingClientRect(), from.getBoundingClientRect(), 20), opacity: .3 }], { duration: 300, easing: 'cubic-bezier(.4,0,.2,1)', fill: 'forwards' }).onfinish = () => o.remove();
}
document.addEventListener('click', (e) => { const b = e.target.closest('[data-num]'); if (b) { openNum(b); return; } if (e.target.closest('[data-shutnum]') || (document.querySelector('.openup') && !e.target.closest('.openup'))) shutNum(); });
document.addEventListener('keydown', (e) => { if (e.key === 'Escape' && document.querySelector('.openup:not([inert])') && !document.querySelector('#peek, #askwrap, .look')) { e.stopImmediatePropagation(); shutNum(); } });
