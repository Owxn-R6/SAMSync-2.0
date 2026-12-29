// Customer Journey's four pages, one question each. What's on them is worked out in journey.js
/* Journey       where is everybody?
   Team actions  what do I do next?
   Renewals      who has to decide, and by when?
   Engagement    who has gone quiet, and what would help? */

// What's chosen on these pages: who whose customers ('' everybody, '-' nobody's yet) · q the search · v 'q' for QBR dates · all a stage opened in full, and f what it's narrowed to · mon a month on Renewals · more the lists opened in full
const jnV = () => S.jn || (S.jn = { who: '', q: '', v: '', all: '', f: {}, mon: '', more: {} });
const jnAv = (n, title = n) => `<span class="jn-av${n ? '' : ' none'}" style="--pc:${n ? avCol(n) : 'var(--muted)'}" title="${E(title)}">${n ? E(initials(n)) : '?'}</span>`;
const jnCjAv = (c) => { const n = jnPerson(c); return jnAv(n, n ? `${n} looks after them` : 'Nobody looks after them yet'); };
const jnMine = () => { const v = jnV(), q = v.q.trim().toLowerCase(); return allCust().filter((c) => { const n = jnPerson(c), m = jnMain(c); return (!v.who || (v.who === '-' ? !n : n === v.who)) && (!q || `${c.n} ${m ? m[0] : ''}`.toLowerCase().includes(q)); }); };
const jnDot = (k) => `<i class="jn-t" style="--tc:${k === 'them' ? '#f7a823' : k === 'none' ? '#f4434f' : teamOf(k).c}"></i>`;
const jnWho = (w) => `<span class="jn-w">${jnDot(w.k)}${w.k === 'none' ? 'With nobody yet' : w.k === 'them' ? `Waiting on ${E(w.n)}` : `With ${E(w.n)}`}</span>`;
const jnName = (c) => `<span class="jn-n"><button>${E(c.n)}</button>${hotOf(c) ? `<i class="jn-hot" title="${E(hotSays(hotOf(c)))}">${FLAME}</i>` : ''}</span>`;
const jnRow = (c, cells) => `<div class="jn-r" data-c="${E(c.n)}" data-open="1">${jnCjAv(c)}<span>${jnName(c)}<small>${E((jnMain(c) || [''])[0])}</small></span>${cells.join('')}</div>`;
const jnHead = (l) => `<div class="jn-r hd"><span></span>${l.map((t) => `<span>${t}</span>`).join('')}</div>`;
const jnMore = (k, n, all) => (n ? `<button class="jn-m" data-jnmore="${k}">${all ? `See all ${all}` : `See ${n} more`}</button>` : '');
const jnNone = (t) => `<p class="cl-none">${t}</p>`;
// A button that does something for one customer (jnDo in journey-calls.js). Nobody who can only look gets one, apart from Open
const jnBtn = (c, [words, what, id = ''], cls = 'btn sm q') => (what === 'open' || jnMay(what) ? `<button class="${cls}" data-jn="${what}" data-c="${E(c.n)}" data-id="${E(id)}">${E(words)}</button>` : '');

/* ---------- 1. Journey ---------- */
// The ring shows how many are fine, with how many there are in the middle
const jnRingArt = (n, bad) => { const C = 2 * Math.PI * 33, v = n ? Math.max(4, Math.round((100 * (n - bad)) / n)) : 100; return `<span class="ring"><svg viewBox="0 0 80 80" aria-hidden="true"><circle class="bg" cx="40" cy="40" r="33"/>${arc(40, 33, healthLvl(v), v, 'fg', `stroke-dasharray="${C}" stroke-dashoffset="${C * (1 - v / 100)}"`)}</svg><b class="display">${n}</b></span>`; };
// HOT customers come first in every stage, then whoever needs something soonest
const jnOrder = (l) => l.map((c) => ({ c, j: jnJob(c), e: jnNext(c) })).sort((a, b) => !!hotOf(b.c) - !!hotOf(a.c) || (a.j ? a.j.by : 99) - (b.j ? b.j.by : 99) || !!(b.j && b.j.lv === 'r') - !!(a.j && a.j.lv === 'r') || (a.e ? a.e.d : 999) - (b.e ? b.e.d : 999) || a.c.n.localeCompare(b.c.n));
const jnNeeds = (r) => !!r.j && r.j.by <= 7;
const jnCard = ({ c, j, e }) => `<div class="jn-c ${jnNeeds({ j }) ? j.lv : ''}" data-c="${E(c.n)}" data-open="1">${jnCjAv(c)}<span>${jnName(c)}<small>${e && !e.idea ? `${E(e.kind)} ${jnWhen(e).replace(/^To/, 'to')}` : jnWhen(e)}</small>${jnWho(jnWith(c))}</span></div>`;
// A number that opens the customers it counted (#677). Nought has nobody to open
const jnOpen = (n, attrs, words, inner, cls) => (n ? `<button class="${cls}" ${attrs} aria-label="${n} ${words} — show ${n === 1 ? 'it' : 'them'}">${inner}</button>` : `<span class="${cls}">${inner}</span>`);
function jnStageCol([k, t], rows) {
  const bad = rows.filter(jnNeeds).length;
  return `<section class="jn-s"><header>${jnOpen(rows.length, `data-jnall="${k}"`, `at ${t}`, jnRingArt(rows.length, bad), 'jn-num')}<h2>${t}</h2><p class="${bad ? 'r' : 'g'}">${bad ? jnOpen(bad, `data-jnall="${k}" data-jneq="needs"`, `need${bad > 1 ? '' : 's'} you at ${t}`, `${bad} need${bad > 1 ? '' : 's'} you`, 'jn-num') : 'All fine'}</p></header>${rows.slice(0, 3).map(jnCard).join('') || '<p class="jn-0">Nobody</p>'}${rows.length > 3 ? `<button class="jn-m" data-jnall="${k}">See all ${rows.length}</button>` : ''}</section>`;
}
// Today's calls, in order, with what to do before each one
const jnToday = (l) => { const t = l.flatMap((c) => jnMeets(c).filter((m) => m.d === 0).map((m) => ({ c, m }))).sort((a, b) => (a.m.time || '99').localeCompare(b.m.time || '99'));
  return t.length ? `<div class="jn-td"><b>Today</b>${t.map(({ c, m }) => { const lv = jnReady(c).lv; return `<button data-c="${E(c.n)}" data-open="1"><em>${m.time || m.kind}</em>${E(c.n)}<span class="${m.held ? 'g' : lv}">${m.held ? 'Done' : JN_READY[lv]}</span></button>`; }).join('')}</div>` : ''; };
// See all: narrowed by vendor, whether they're ready for a call and when we last spoke, 25 at a time
const JN_SPOKE = { m: ['In the last 30 days', (n) => n <= 30], q: ['30 to 90 days ago', (n) => n > 30 && n <= 90], o: ['Over 90 days ago', (n) => n > 90], n: ['Never written up', () => false] };
const JN_BY = {
  ven: ['Any vendor', () => VENDORS.filter((v) => allCust().some((c) => c.plats.some((p) => v[3].includes(p)))).map((v) => [v[0], v[0]]), (c, k) => { const v = VENDORS.find((x) => x[0] === k); return !!v && c.plats.some((p) => v[3].includes(p)); }],
  call: ['Ready for a call or not', () => ['r', 'a', 'g'].map((k) => [k, JN_READY[k]]), (c, k) => jnReady(c).lv === k],
  last: ['Last contacted', () => Object.entries(JN_SPOKE).map(([k, x]) => [k, x[0]]), (c, k) => { const s = jnLast(c); return s ? JN_SPOKE[k][1](-s.d) : k === 'n'; }],
};
const jnFits = (c, f) => Object.entries(f || {}).every(([k, v]) => !v || JN_BY[k][2](c, v));
const jnBy = (f) => `<div class="jn-by">${Object.entries(JN_BY).map(([k, [any, opts]]) => `<span class="fld"><select data-jnby="${k}" aria-label="${any}"><option value="">${any}</option>${opts().map(([v, t]) => `<option value="${E(v)}"${f[k] === v ? ' selected' : ''}>${E(t)}</option>`).join('')}</select></span>`).join('')}</div>`;
const jnAllOf = (rows) => `<div class="jn-l">${jnHead(['Customer', 'Who has them', 'Next call'])}${rows.map(({ c, e }) => { const w = jnWith(c); return jnRow(c, [`<span>${jnWho(w)}<small>${E(w.what)}</small></span>`, `<span><b>${jnWhen(e)}</b><small>${e && !e.idea ? E(e.kind) : ''}</small></span>`]); }).join('')}</div>`;
// Managed customers' reviews. Sync plans the days, and somebody books the time
const jnQbrs = (l) => { const rows = l.filter((c) => jnManaged(c) && !inSetup(c)).map((c) => ({ c, q: jnMeets(c).filter((m) => m.kind === 'QBR' && !m.held && m.d >= 0).sort((a, b) => a.d - b.d) })).sort((a, b) => (a.q[0] ? a.q[0].d : 999) - (b.q[0] ? b.q[0].d : 999));
  return rows.length ? `<div class="jn-l q">${jnHead(['Managed customer', 'Next QBR', 'Then', 'Then', 'Then'])}${rows.map(({ c, q }) => jnRow(c, [0, 1, 2, 3].map((i) => (q[i] ? `<span><b>${jnShort(q[i].d)}</b><small>${q[i].time || 'Not booked yet'}</small></span>` : `<span><small>${i ? '' : 'None planned'}</small></span>`)))).join('')}</div>` : jnNone('No managed customers here.'); };
function jnJourney() {
  const v = jnV(), l = jnMine(), side = v.all && !v.v ? '<button class="btn sm q" data-jnall="">‹ All four stages</button>' : `<div class="seg" role="group" aria-label="Show">${[['', 'Journey'], ['q', 'QBR dates']].map(([k, t]) => `<button data-jnview="${k}" class="${v.v === k ? 'on' : ''}" aria-pressed="${v.v === k}">${t}</button>`).join('')}</div>`;
  if (v.v === 'q') return [side, `<section class="card jn-box">${jnQbrs(l)}</section>`];
  const at = (k) => jnOrder(l.filter((c) => jnStage(c) === k));
  if (v.all) { const fit = at(v.all).filter((r) => jnFits(r.c, v.f) && (v.eq !== 'needs' || jnNeeds(r))), show = v.more.all ? fit : fit.slice(0, 25); return [side, `<section class="card jn-box"><header><h2>${JN_STAGES.find((s) => s[0] === v.all)[1]}${v.eq === 'needs' ? ': needs you' : ''}</h2>${jnBy(v.f)}</header>${fit.length ? jnAllOf(show) : jnNone('Nobody here matches that.')}${jnMore('all', fit.length - show.length, fit.length)}</section>`]; }
  return [side, `${jnToday(l)}<div class="jn-b"><i class="jn-ln"><u></u></i>${JN_STAGES.map((s) => jnStageCol(s, at(s[0]))).join('')}</div>`];
}

/* ---------- 2. Team actions ---------- */
const JN_WHEN = [['Today', (j) => j.by < 1], ['This week', (j) => j.by >= 1 && j.by <= 7], ['Coming up', (j) => j.by > 7]];
function jnTodo() {
  const l = jnJobs(jnMine()), show = jnV().more.todo ? l : l.slice(0, 8);
  return ['', `<section class="card jn-box">${l.length ? JN_WHEN.map(([t, f]) => { const m = show.filter(f); return m.length ? `<h2>${t}</h2><div class="jn-l d">${m.map((j) => jnRow(j.c, [`<span class="jn-j"><b>${E(j.t)}</b><small><i class="dot ${j.lv}"></i>${E(j.why)}</small></span>`, `<span class="jn-x">${jnBtn(j.c, j.b)}</span>`])).join('')}</div>` : ''; }).join('') : jnNone('Nothing to do.')}${jnMore('todo', l.length - show.length)}</section>`];
}

/* ---------- 3. Renewals ---------- */
const jnMonth = (d) => { const a = new Date(jnNow() + d * 864e5); return a.getUTCFullYear() * 12 + a.getUTCMonth(); };
function jnRenew() {
  const v = jnV(), l = jnMine().flatMap((c) => (inSetup(c) ? [] : jnEnds(c).map((e) => ({ c, e })))), m0 = jnMonth(0), put = ({ e }) => (e.at < 0 ? 'past' : jnMonth(e.at)), months = ['past', ...Array.from({ length: 12 }, (_, i) => m0 + i)];
  const word = (m, o) => new Date(Date.UTC(Math.floor(m / 12), m % 12, 1)).toLocaleDateString('en-GB', { month: 'short', timeZone: 'UTC', ...o }), late = (x) => x.e.at < 0 && !x.e.ok;
  const pick = (v.mon ? l.filter((x) => String(put(x)) === v.mon) : l.filter((x) => !x.e.ok && x.e.at <= JN.renewing)).sort((a, b) => late(b) - late(a) || a.e.at - b.e.at), show = v.more.ren ? pick : pick.slice(0, 6);
  const strip = `<div class="jn-y" role="group" aria-label="The next twelve months">${months.map((m) => { const q = l.filter((x) => put(x) === m), t = m === 'past' ? 'Gone' : word(m), on = v.mon === String(m);
    return `<button data-jnmon="${m}" class="${on ? 'on' : ''}" aria-pressed="${on}" aria-label="${t}: ${plural(q.length, 'customer')}"${q.length ? '' : ' disabled'}><span>${q.slice(0, 5).map((x) => `<i class="${x.e.k}" title="${E(x.c.n)}"></i>`).join('')}${q.length > 5 ? `<em>+${q.length - 5}</em>` : ''}</span><b>${t}</b></button>`; }).join('')}</div>
    <p class="jn-k"><span class="r"><i></i>Stops unless they say yes</span><span class="a"><i></i>Renews unless they say no, or ask them</span><span class="g"><i></i>Sorted</span><span class="n"><i></i>We don't know yet</span></p>`;
  const row = ({ c, e }) => jnRow(c, [`<span><b>${e.by == null ? 'Not known yet' : jnYear(e.by)}</b><small>${e.by == null ? `Ends ${jnYear(e.end)}` : jnIn(e.by)}</small></span>`, `<span class="${e.k}"><b class="jn-st">${E(e.say)}</b><small>${e.svc ? E(e.svc.name) : ''}${e.by == null ? '' : `${e.svc ? ', ' : ''}ends ${jnShort(e.end)}`}</small>${riskBtn(c)}</span>`, `<span class="jn-x">${e.deal ? jnBtn(c, [!e.svc ? 'Choose' : e.kind === 'Renews' && !e.told ? "I've told them" : 'Write it down', 'renew', e.deal.id]) : ''}</span>`]);
  return [ME.admin && jnOn() ? '<button class="btn sm q" data-jn="services">Our services</button>' : '', `<section class="card jn-yc"><h2>When each customer has to decide</h2>${strip}</section>
    <section class="card jn-box"><h2>${v.mon ? (v.mon === 'past' ? 'Already gone' : word(+v.mon, { month: 'long', year: 'numeric' })) : 'Talk to these first'}</h2>${show.length ? `<div class="jn-l n">${jnHead(['Customer', 'Last day to decide', 'If nobody acts', ''])}${show.map(row).join('')}</div>` : jnNone(l.length ? 'Nobody has to decide in the next four months.' : 'Sync has no renewal dates yet.')}${jnMore('ren', pick.length - show.length)}</section>`];
}

/* ---------- 4. Engagement ---------- */
// Lowest score first, then whoever we haven't spoken to for longest. The score only shows once ORBIT can read it (engOf in every-team/engagement.js)
function jnEngage() {
  const all = jnMine().filter((c) => !inSetup(c)).map((c) => { const g = c.plats.map((p) => engOf(c, p)).find(Boolean), last = jnLast(c); return { c, g, last, quiet: jnQuiet(c) }; });
  const l = all.sort((a, b) => (a.g ? a.g.score : 101) - (b.g ? b.g.score : 101) || (a.last ? a.last.d : 1) - (b.last ? b.last.d : 1) || a.c.n.localeCompare(b.c.n)), got = l.filter((x) => x.g), quiet = l.filter((x) => x.quiet).length, never = l.filter((x) => !x.last).length, eq = jnV().eq, pick = eq === 'quiet' ? l.filter((x) => x.quiet) : eq === 'never' ? l.filter((x) => !x.last) : l, show = jnV().more.eng || pick !== l ? pick : l.slice(0, 7);
  const n = (v, t, k) => `<div>${jnOpen(v, `data-jneq="${eq === k ? '' : k}" aria-pressed="${eq === k}"`, t, `<b class="display">${v}</b><small>${t}</small>`, 'jn-num')}</div>`, avg1 = got.length ? Math.round(avg(got.map((x) => x.g.score))) : null;
  const top = `<section class="card jn-e">${avg1 == null ? '<div><span><b>No engagement readings yet</b><small>Until there are, this shows who we haven\'t spoken to</small></span></div>' : `<div>${miniRing(avg1, healthLvl(avg1))}<span><b>Average engagement</b><small>How well they use what they pay for</small></span></div>`}${n(quiet, 'waiting too long for a call', 'quiet')}${n(never, 'with no call written up yet', 'never')}</section>`;
  const row = ({ c, g, last, quiet: q }) => { const s = jnShops(c)[0]; return jnRow(c, [`<span class="jn-g">${g ? `<b>${g.score}</b><span class="hbar"><i class="fill ${healthLvl(g.score)}" style="width:${g.score}%"></i></span>` : '<small>No reading yet</small>'}</span>`, `<span class="${q || !last ? 'a' : 'g'}"><b class="jn-st">${last ? jnBack(-last.d).replace(/^\w/, (w) => w.toUpperCase()) : 'Not written up yet'}</b><small>${last ? E(last.kind) : ''}</small></span>`, `<span class="jn-j"><b>${s ? s.t : 'Give them a ring'}</b><small>${s ? E(askList(s.plats)) : 'Find out what they need'}</small></span>`, `<span class="jn-x">${jnBtn(c, ['Book it', 'book'])}</span>`]); };
  return ['', `${l.length ? top : ''}<section class="card jn-box"><h2>${got.length ? 'Help these first' : 'Speak to these first'}</h2>${l.length ? `<div class="jn-l e">${jnHead(['Customer', 'Engagement', 'Last spoke', 'Worth offering', ''])}${show.map(row).join('')}</div>` : jnNone('Nobody here.')}${pick === l ? jnMore('eng', l.length - show.length, l.length) : '<button class="jn-m" data-jneq="">Show everybody</button>'}</section>`];
}

/* ---------- the page round them ---------- */
const JN_PAGES = { cj: jnJourney, todo: jnTodo, ren: jnRenew, eng: jnEngage };
// Whose customers. Only people who look after somebody
const jnPeople = () => { const v = jnV(), n = new Map(), all = allCust(); all.forEach((c) => { const p = jnPerson(c); n.set(p, (n.get(p) || 0) + 1); }); const names = [...n.keys()].filter(Boolean).sort(), b = (k, face, t, x) => `<button data-jnwho="${E(k)}" class="${v.who === k ? 'on' : ''}" aria-pressed="${v.who === k}">${face}${t}<b>${x}</b></button>`;
  return names.length ? `<div class="jn-who" role="group" aria-label="Whose customers">${b('', '', 'Everybody', all.length)}${names.map((p) => b(p, jnAv(p), E(names.filter((q) => jnFirst(q) === jnFirst(p)).length > 1 ? p : jnFirst(p)), n.get(p))).join('')}${n.get('') ? b('-', jnAv(''), 'Nobody yet', n.get('')) : ''}</div>` : '<div></div>'; };
const jnInside = (k) => { const [side, html] = JN_PAGES[k](); return `<div class="jn-bar">${jnPeople()}${side}</div>${html}`; };
const jnPage = (k) => (T) => `<div class="teampage jn" style="--tc:${T.c}"><div class="ph reveal"><div><div class="eyebrow tc">${T.n}</div><h1 class="display">${TEAM_MENU[k]}</h1></div><label class="jn-f">${ic('search')}<input id="jq" placeholder="Find a customer" aria-label="Find a customer" autocomplete="off" value="${E(jnV().q)}"></label></div>
    ${jnOn() ? '' : `<div class="note reveal">${ic('plug')}<span>${SAMFEED ? "Calls and renewals show here once Sync's database has been updated." : "This copy of ORBIT isn't next to Sync, so there are no calls or renewals to show."}</span></div>`}<div id="jnbody" class="reveal" style="--i:1">${jnInside(k)}</div></div>`;
// Only what's under the title is drawn again, so whoever is typing keeps their place
const jnRedraw = (from) => { const box = document.getElementById('jnbody'); if (!box) return; box.innerHTML = jnInside(menuOn(teamOf('cjt'))); const b = from && box.querySelector(from); if (b) b.focus({ preventScroll: true }); };
document.addEventListener('input', (e) => { if (e.target.id === 'jq') { jnV().q = e.target.value; jnRedraw(); } });
document.addEventListener('change', (e) => { const k = e.target.dataset.jnby; if (k) { jnV().f = { ...jnV().f, [k]: e.target.value }; jnRedraw(`[data-jnby="${k}"]`); } });
document.addEventListener('keydown', (e) => { if (e.target.id !== 'jq') return; if (e.key === 'Escape' && e.target.value) { e.stopPropagation(); e.target.value = jnV().q = ''; jnRedraw(); } else if (e.key === 'Enter' && e.target.value.trim()) { const c = document.querySelector('#jnbody [data-open]'); if (c) go(() => { S.cust = c.dataset.c; }); } });
document.addEventListener('click', (e) => {
  const b = e.target.closest('[data-jnwho], [data-jnview], [data-jnall], [data-jnmon], [data-jnmore], [data-jneq]'); if (!b) return; const d = b.dataset, v = jnV(), k = Object.keys(d)[0], val = d[k];
  if (d.jnmore == null) v.eq = d.jneq || '';
  if (d.jnwho != null) v.who = val; else if (d.jnview != null) { v.v = val; v.all = ''; } else if (d.jnall != null) { v.all = val; v.f = {}; v.more = {}; } else if (d.jnmon) v.mon = v.mon === val ? '' : val; else if (d.jnmore != null) v.more = { ...v.more, [val]: 1 };
  jnRedraw(`[data-${k}="${CSS.escape(val)}"]`);
});
