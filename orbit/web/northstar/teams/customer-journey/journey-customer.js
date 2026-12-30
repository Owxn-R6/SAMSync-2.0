// One customer, as Customer Journey sees them: who has them, their year, what's next, what we promised, and what every team is doing. Worked out in journey.js
// It opens from Customer Journey's own pages, and for the people in that team. jnSwap switches between this and Technical's page (pages/customer/customer-page.js), which every other team gets

// S.jnv: what somebody chose with that button, until they open a different customer (go in motion.js clears it)
const jnShown = (c) => !!c && ME.areas.includes('cjt') && (S.jnv == null ? (S.view === 'team' ? S.team : ME.home) === 'cjt' : S.jnv);
const jnSwap = (c, on) => (ME.areas.includes('cjt') ? `<button class="btn q" data-jnswap="${on ? '' : 1}">${on ? 'Technical view' : 'Customer Journey view'}</button>` : '');
const jnCard2 = (t, html, side = '') => `<section class="card jn-in"><header><h2>${t}</h2>${side ? `<small>${side}</small>` : ''}</header>${html}</section>`;
const jnPers = (face, small, big) => `<span class="jn-p">${face}<span><small>${small}</small>${big}</span></span>`;

function jnTop(c) {
  const m = jnMain(c), w = jnWith(c), who = jnPerson(c), names = [...new Set([who, ...teamPpl('cjt')])].filter(Boolean), q = c.ss && c.ss.queue, g = c.plats.map((p) => engOf(c, p)).find(Boolean), r = (v, t) => `<div>${miniRing(v, healthLvl(v))}<small>${t}</small></div>`;
  // Whoever can change services in the customer's settings can change it here. It's the same field, saved to Sync
  const pick = !ME.view && c.ss && names.length ? `<select id="jncj" data-c="${E(c.n)}" aria-label="Who looks after them"><option value="">Nobody yet</option>${names.map((n) => `<option ${n === who ? 'selected' : ''}>${E(n)}</option>`).join('')}</select>` : `<b>${E(who || 'Nobody yet')}</b>`;
  return `<div class="crumb"><button data-act="back">${backTo()}</button> / ${E(c.n)}${linkBtn(c)}</div>${signedNote(c)}
    <div class="jn-top reveal"><div><h1 class="display">${E(c.n)}</h1><div class="meta">${hotPill(c)}${platPills(c)}</div>
      <div class="jn-pp">${jnPers(jnCjAv(c), 'Looks after them', pick)}${m ? jnPers(jnAv(m[0]), E(m[1] || 'Main contact'), `<b>${E(m[0])}</b>`) : ''}${jnPers(`<span class="jn-av none">${jnDot(w.k)}</span>`, 'Who has them now', `<b>${E(w.k === 'none' ? 'Nobody yet' : w.k === 'them' ? `Waiting on ${w.n}` : w.n)}</b>`)}</div>
      <div class="acts">${jnSwap(c, true)}${ssOpen(c)}${briefBtn(c)}${q ? `<a class="btn q" href="${E(q)}" target="_blank" rel="noopener noreferrer">View full case queue in ServiceNow ↗</a>` : ''}</div></div>
      ${scored(c) || g ? `<div class="jn-rs">${scored(c) ? r(c.th.score, 'Health') : ''}${g ? r(g.score, 'Engagement') : ''}</div>` : ''}</div>`;
}

/* ---------- their year ---------- */
// The last two times we spoke, everything booked or planned, and the day their deal ends. At most eight, so it always fits
function jnLine(c) {
  const last = jnSpoke(c).filter((s) => s.d <= 0 && s.kind !== 'Email').map((s) => ({ id: s.id, d: s.d, k: s.kind, done: true, s })).concat(jnMeets(c).filter((m) => m.held && !jnSpoke(c).some((s) => s.d === m.d)).map((m) => ({ id: m.id, d: m.d, k: m.kind, done: true, m }))).sort((a, b) => b.d - a.d).slice(0, 2).reverse();
  const e = jnNext(c), next = jnMeets(c).filter((m) => !m.held && m.d >= 0).map((m) => ({ id: m.id, d: m.d, k: m.kind, e: m })), ends = jnEnds(c).filter((x) => x.end >= 0 && x.end <= 400)[0];
  if (e && e.idea) next.push({ id: 'idea', d: e.d, k: e.kind, e }); next.sort((a, b) => a.d - b.d || (a.e.time || '99').localeCompare(b.e.time || '99'));
  return last.concat(next.slice(0, ends ? 5 : 6), ends ? [{ id: 'end', d: ends.end, k: 'Renews', end: ends }] : []).sort((a, b) => a.d - b.d);
}
const jnTrack = (l, at, nx) => (l.length ? `<section class="card jn-tr reveal" style="--i:1"><ol>${l.map((s) => `<li class="${s.done ? 'dn' : ''} ${s.end ? 'rn' : ''} ${s === nx ? 'nx' : ''} ${s === at ? 'on' : ''}"><button data-jnstop="${E(s.id)}" aria-pressed="${s === at}"><i>${s.done ? '✓' : ''}</i><b>${E(s.k)}</b><small>${s.d === 0 ? 'Today' : jnShort(s.d)}</small></button></li>`).join('')}</ol></section>` : '');
// The one that's chosen, in full: what it is, what to know before it, and its buttons
function jnStop(c, s, now) {
  if (!s) return jnCard2('Nothing booked', '<p class="jn-tx">Nobody has written up a call with them yet, so ORBIT can\'t suggest when to ring.</p>' + `<div class="jn-ac">${jnBtn(c, ['Book a call', 'book'], 'btn sm')}${jnBtn(c, ['Write one up', 'write'])}</div>`);
  if (s.s) return jnCard2(`${E(s.k)}, ${jnDate(s.d)}`, `<p class="jn-tx">${E(s.s.summary)}</p>${s.s.outcome ? `<p class="jn-tx"><b>Agreed:</b> ${E(s.s.outcome)}</p>` : ''}`, [s.s.who && `Written up by ${E(s.s.who)}`].filter(Boolean).join(''));
  if (s.m) return jnCard2(`${E(s.k)}, ${jnDate(s.d)}`, `<p class="jn-tx">It was held, but nobody has written it up.</p><div class="jn-ac">${jnBtn(c, ['Write it up', 'write', s.id], 'btn sm')}</div>`);
  if (s.end) return jnCard2(`Ends ${jnYear(s.d)}`, `<p class="jn-tx">${s.end.by == null ? "Nobody has said which service they bought, so their last day to decide isn't known." : `Their last day to decide ${s.end.by < 0 ? 'was' : 'is'} ${jnYear(s.end.by)}. ${E(s.end.say)}.`}</p>${s.end.deal ? `<div class="jn-ac">${jnBtn(c, ['Write down what they said', 'renew', s.end.deal.id], 'btn sm')}</div>` : ''}`);
  const e = s.e, r = jnReady(c), bad = now && r.l.length, m = jnMain(c), id = e.id || '';
  return `<section class="card jn-in jn-nx ${now ? r.lv : ''}"><small>${now ? (bad ? JN_READY[r.lv] : 'Next') : 'Coming up'}</small><h2>${E(e.kind)}, ${e.d < 2 ? jnDay(e.d).toLowerCase() : jnLong(e.d)}${e.time ? ` at ${e.time}` : ''}</h2><p>${e.idea ? `ORBIT suggests it, because they last spoke ${jnBack(-jnLast(c).d)}.` : !e.time ? 'Planned, but nobody has picked a time yet.' : `${e.mins ? `${e.mins} minutes` : 'Booked'}${e.people ? ` with ${E(e.people)}` : m ? ` with ${E(m[0])}` : ''}.`}</p>
    ${bad ? `<ul>${r.l.slice(0, 3).map((v) => `<li><i class="dot ${v.lv}"></i>${E(v.us)}</li>`).join('')}</ul>` : now && scored(c) ? '<p class="g jn-ok">✓ Nothing to worry about before you ring</p>' : ''}
    <div class="jn-ac">${e.idea || !e.time ? jnBtn(c, ['Book it', 'book', id], 'btn sm') : e.join && e.d === 0 ? `<a class="btn sm" href="${E(e.join)}" target="_blank" rel="noopener noreferrer">Join in Teams</a>` : ''}${now && !e.idea && e.d === 0 ? jnBtn(c, ['Write it up', 'write', id]) : ''}${now && jnHeadsThem(c) && r.lv === 'r' ? jnBtn(c, ['Tell them first', 'heads']) : ''}${jnBtn(c, ['Email the agenda', 'before'])}${e.time ? jnBtn(c, ['Move it', 'book', id]) : ''}</div></section>`;
}

/* ---------- what we promised ---------- */
// The bar runs from the start of their deal to its end. The notch is the last day they can decide
const jnBarOf = (e) => { const from = e.start ?? e.end - 365, at = (d) => Math.max(1, Math.min(99, (100 * (d - from)) / Math.max(1, e.end - from))), b = e.by == null ? null : at(e.by); return `<div class="jn-d"><p><b>${E(e.svc ? e.svc.name : 'Their deal')}</b><span class="${e.k}">${E(e.say)}</span></p><div><span class="sbar"><i class="fill p" style="width:${at(0)}%"></i></span>${b == null ? '' : `<u style="left:${b}%"></u><small style="${b > 55 ? `right:${100 - b}%` : `left:${b}%`}">Last day to decide, ${jnShort(e.by)}</small>`}</div></div>`; };
function jnGave(c) {
  const ends = jnEnds(c).filter((e) => e.deal), l = jnOwe(c), all = jnV().more.pm, show = all ? l : l.slice(0, 5), ok = l.filter((i) => i.st === 'ok').length;
  if (!ends.length) return jnCard2('What we promised', '<p class="jn-tx">Sync has no deal for them yet. Once it has one, ORBIT works out what we promised and when it\'s due.</p>');
  return jnCard2('What we promised', `${ends.map(jnBarOf).join('')}${ends.some((e) => !e.svc) ? `<div class="jn-ac">${jnBtn(c, ['Say what they bought', 'renew', ends.find((e) => !e.svc).deal.id], 'btn sm')}</div>` : ''}${l.length ? `<ul class="jn-pm">${show.map((i) => `<li><i class="dot ${i.k}"></i><span><b>${E(i.what)}</b><small>${E(i.say)}</small></span><em>${jnDot(i.team)}${E(menuName(teamOf(i.team)))}</em>${i.st === 'ok' ? '<span></span>' : jnBtn(c, ['Done', 'kept', i.id], 'jn-u')}</li>`).join('')}</ul>${jnMore('pm', l.length - show.length, l.length)}` : ''}`, l.length ? `${ok} of ${l.length} on time` : '');
}

/* ---------- every team, and what was last said ---------- */
function jnTeams(c) {
  const o = jnOwe(c), sig = jnReady(c).l.find((v) => v.k === 'tech'), p = projOf(c), late = (k) => o.find((i) => i.team === k && (i.st === 'late' || i.st === 'due')), l = [], add = (k, lv, t) => l.push([k, lv, t]), own = (k, ok) => { const i = late(k); add(k, i ? i.k : 'g', i ? `${i.what}, ${i.say.replace(/^\w/, (w) => w.toLowerCase())}` : ok); };
  if (inSetup(c) && p) add('tech', p.wait || !p.who ? 'a' : 'g', `${p.who || 'Needs a consultant'}, ${stage(p)}`); else add('tech', sig ? sig.lv : scored(c) ? 'g' : '', sig ? sig.us : scored(c) ? 'Everything is running' : 'No reading yet');
  if (jnManaged(c) || o.some((i) => i.team === 'intel')) own('intel', 'Nothing is late'); if (c.plats.includes('Aternity')) own('dex', 'Nothing is late'); if (c.plats.includes('Flexera CCO')) own('finops', 'Nothing is late'); if (o.some((i) => i.team === 'deliv')) own('deliv', 'Nothing is late');
  own('cjt', jnWhen(jnNext(c)));
  return jnCard2('Every team', `<ul class="jn-tm">${l.filter(([k]) => ME.areas.includes(k)).map(([k, lv, t]) => `<li>${jnDot(k)}<b>${E(menuName(teamOf(k)))}</b><span>${E(t)}</span><i class="dot ${lv || 'off'}"></i></li>`).join('')}</ul>`);
}
const jnSaid = (c) => { const l = jnSpoke(c).slice(0, 3); return jnCard2('What was said', `${l.map((s) => `<div class="jn-sd"><b>${E(s.kind)}, ${jnShort(s.d)}</b>${s.who ? `<small>${E(s.who)}</small>` : ''}<p>${E(s.outcome || s.summary)}</p>${s.next && !s.done ? `<p class="a"><i class="dot a"></i>By ${jnShort(jnD(s.next))}${s.nextWho ? `, ${E(s.nextWho)}` : ''}</p>` : ''}</div>`).join('') || '<p class="jn-tx">Nobody has written up a call yet.</p>'}<div class="jn-ac">${jnBtn(c, ['Write up a call', 'write'])}</div>`, SAMFEED && SAMFEED.at ? `Same as Sync, ${ago(SAMFEED.at)}` : ''); };
// Their implementation, with the same steps the consultants tick in Sync
const jnProj = (c) => { const p = projOf(c); return p ? jnCard2(E(p.scope), `${projBar(p)}<p class="jn-tx">${p.who ? `With ${E(p.who)}` : 'No consultant aligned yet'}${p.due ? `, finishing ${projDay(p.due)}` : ''}. ${projCjt(p)}.${p.wait ? ` On hold for: <b>${E(p.wait)}</b>.` : ''}</p>${projSteps(p)}`, E(stage(p))) + projNote(p) : ''; };
const jnPacks = (c) => (jnOn() && c.ss ? `<section class="card jn-rp reveal" style="--i:4"><h2>Reports</h2>${jnRepKinds(c).map((k) => `<button class="btn sm q" data-jn="report" data-c="${E(c.n)}" data-id="${k}">${JN_REP[k][0]}</button>`).join('')}</section>` : '');

function jnCustPage(c) {
  const l = jnLine(c), nx = l.find((s) => s.e) || null, at = l.find((s) => s.id === jnV().stop) || nx;
  return `${emberTop(c)}<div class="jn jn-one" style="--tc:${teamOf('cjt').c}">${jnTop(c)}${riskBtn(c)}${jnTrack(l, at, nx)}<div class="jn-gr reveal" style="--i:2"><div>${jnStop(c, at, at === nx)}${inSetup(c) ? jnProj(c) : jnGave(c)}</div><div>${jnTeams(c)}${jnSaid(c)}</div></div>${jnPacks(c)}</div>`;
}
document.addEventListener('click', (e) => {
  const s = e.target.closest('[data-jnstop]'), w = e.target.closest('[data-jnswap]'), more = e.target.closest('.jn-one [data-jnmore]');
  if (w) { const on = !!w.dataset.jnswap; go(() => { S.jnv = on; S.cv = null; }); return; }
  if (s) { jnV().stop = s.dataset.jnstop; quietDraw(); document.querySelector(`[data-jnstop="${CSS.escape(jnV().stop)}"]`)?.focus({ preventScroll: true }); } else if (more) quietDraw();
});
document.addEventListener('change', (e) => { if (e.target.id !== 'jncj') return; const n = e.target.dataset.c, who = e.target.value, o = { ...CSET[n], cjt: !!who, cjtName: who }; CSET[n] = o; keep('svc', n, o); saved(who ? `${who} looks after them now` : 'Nobody looks after them now').then(quietDraw); });
