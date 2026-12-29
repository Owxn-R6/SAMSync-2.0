// SAM Intelligence's own page, and a customer as SAM Intelligence sees them. The points are in service-score.js
/* ============================================================ THE TEAM'S PAGE
   The average and who's in each colour, one list at a time, then folds for people who want everything */
function svTeam(T) {
  const all = svAll(), n = (b) => all.filter((r) => r.band === b).length, hold = all.filter((r) => r.hold), avg = total(T.kpis()[0][5]), was = all.length ? Math.round(all.reduce((t, r) => t + r.s.was, 0) / all.length) : 0;
  const seg = (k) => (n(k) ? `<i class="fill ${k}" style="flex:${n(k)}" title="${n(k)} ${SV_WORDS[k].toLowerCase()}"></i>` : '');
  // Managed customers with nothing to score yet, real ones included
  const off = allCust().filter((c) => isManaged(c) && !svHas(c));
  return `<div class="teampage" style="--tc:${T.c}"><div class="ph reveal"><div><div class="eyebrow tc">Team${T.k === ME.home ? ' · yours' : ''}</div><h1 class="display">${T.n}</h1><p>${T.job}</p></div></div>
    <section class="card bh reveal" style="--i:1"><div class="bh-main">
        <div class="eyebrow tc">Service score · ${plural(all.length, 'managed customer')} · ${svMonth()} · sample numbers</div>
        <div class="bh-score"><button class="bh-num" data-num="0" title="See which customers"><b class="display">${avg}</b><span>average</span>${ic('chev')}</button>${all.length ? deltaChip(avg - was, `since ${svMonth(1)}`) : ''}</div>
        <div class="bh-bar" role="img" aria-label="${RBANDS.map((b) => `${n(b)} ${SV_WORDS[b].toLowerCase()}`).join(', ')}">${RBANDS.map(seg).join('')}</div>
        <div class="tsum">${RBANDS.map((b, i) => `<button ${n(b) ? `data-num="${i + 1}" title="See which customers"` : 'disabled'}><span class="dot ${b}"></span><b class="display">${n(b)}</b><span>${SV_WORDS[b]}</span></button>`).join('')}</div>
      </div>
      <div class="bh-side"><span></span>${hold.length ? `<button class="eh-risk watch" data-num="4" title="See which customers"><b class="display">${hold.length}</b><span>${hold.length === 1 ? 'report' : 'reports'} on hold<small>Too few devices reporting. With SAM Technical</small></span></button>` : ''}</div></section>
    ${teamLists(T)}
    ${svFold('all', 'Every managed customer', `${all.length}`, `${svTable(all)}${off.length ? `<p class="cl-about sv-off">${off.length === 1 ? `${E(off[0].n)} is managed too, but has` : `${off.length} more managed customers have`} no score yet, because ORBIT doesn't read licences yet.</p>` : ''}`)}
    ${svFold('how', 'How the score works', 'proposed, for the team to agree', svHow())}</div>`;
}
/* ============================================================ SERVICE SCORE, in the menu: every managed customer in one table, lowest score first */
function svCells(r) {
  const it = (k) => r.items.find((x) => x.k === k), job = (k) => r.jobs.find((j) => j.k === k), done = (x) => x.got >= x.max - .001, rep = it('report'), call = it('call'), elp = it('elp'), m = svMoney(r.finds), save = m.save || r.s.spare || 0;
  const ages = elp.na ? [] : r.s.vendors.filter((x) => x[2] != null).map((x) => r.age(x)), new1 = Math.min(...ages);
  return [r.hold ? tCell('On hold', `only ${r.pct}% of devices reporting`, 'a') : done(rep) ? tCell('Sent') : tCell('Late', E(job('report').w), 'r'), done(call) ? tCell('Held') : tCell('Missed', 'the last one', 'r'),
    ages.length ? tCell(new1 ? `${plural(new1, 'month')} old` : 'New this month', `${ages.filter((a) => a < r.s.every).length} of ${ages.length} in date`, done(elp) ? 'g' : 'a') : tCell('Not included', "isn't in their agreement"),
    tCell(save ? `£${save.toLocaleString('en-GB')}` : 'Nothing found', m.short ? `${plural(m.short, 'licence')} short` : '')];
}
function svTablePage() {
  const all = svAll(), off = allCust().filter((c) => isManaged(c) && !svHas(c)).sort((a, b) => a.n.localeCompare(b.n));
  return { line: 'Is each managed customer getting what they pay for? Lowest score first', note: all.length ? 'Sample numbers, until ORBIT reads licences from Snow.' : off.length ? "ORBIT doesn't read licences yet, so nobody has a score. It'll fill in by itself once it does." : '', none: 'No managed customers yet. Tick the Intelligence service in a customer\'s settings to add them.',
    grid: 'minmax(0,1.6fr) minmax(0,1.15fr) minmax(0,.8fr) minmax(0,1.3fr) minmax(0,.95fr)', cols: ['Monthly report', 'Monthly call', 'Licence position', 'Could save'],
    rows: [...all.map((r) => ({ c: r.c, ring: [r.score, r.band], cells: svCells(r) })), ...off.map((c) => ({ c, off: 'No score yet' }))] };
}

const svFold = (k, title, side, body) => `<details class="card cl-fold reveal" style="--i:8" data-svfold="${k}" ${(S.svf || []).includes(k) ? 'open' : ''}><summary><h3>${title}</h3><span>${side}</span><i class="chev">›</i></summary><div class="cl-in">${body}</div></details>`;
document.addEventListener('toggle', (e) => { const k = e.target.dataset && e.target.dataset.svfold; if (k) S.svf = (S.svf || []).filter((x) => x !== k).concat(e.target.open ? k : []); }, true);
function svTable(all) {
  const cell = (r, k) => { const p = svPart(r, k); if (!p.max) return `<td class="sv-na" title="${E(upper(p.l[0].na))}">Not counted</td>`; const v = (100 * p.got) / p.max; return `<td><span class="hbar"><i class="fill ${healthLvl(v)}" style="width:${Math.max(2, v)}%"></i></span></td>`; };
  return `<table class="tbl sv-tbl"><tr><th scope="col">Customer</th>${SV_PARTS.map((p) => `<th scope="col">${p[1]}</th>`).join('')}<th scope="col">Score</th></tr>${all.map((r) => `<tr class="go" data-c="${E(r.c.n)}" data-open="1"><td><b>${E(r.c.n)}</b><small>${E(r.s.level)}${r.hold ? ' · report on hold' : ''}</small></td>${SV_PARTS.map((p) => cell(r, p[0])).join('')}<td><span class="pill ${r.band} sc">${r.score}</span></td></tr>`).join('')}</table>`;
}
// The rules in one place, for the team to agree or change. KEEP IN STEP: the points in service-score.js
function svHow() {
  const rows = [['Licences up to date', "This month's purchases entered (15), main vendors set up (10), agreements have an end date (5)"], ['Licence position', 'The share of agreed vendors with one that\'s new enough for what they bought'],
    ['Report and call', "The monthly report sent (15), workshop or briefing call held (10). With a second report in their agreement: report 10, second report 5, workshop 10"], ['Renewals and actions', `They were told ${SV_TELL} days before a software agreement ends (10), shortfalls and savings have an owner and are on time (10)`]];
  return `<div class="sv-how">${rows.map(([n, w], i) => `<div><b class="display">${SV_PARTS[i][2]}</b><span><b>${n}</b><small>${w}</small></span></div>`).join('')}</div>
    <ul class="sv-rules"><li><b>Only what they bought counts.</b> Anything their agreement doesn't include is left out, and the rest is scaled to 100.</li><li><b>Finding a problem never lowers the score.</b> Leaving it with nobody on it does.</li>
      <li><b>Last month counts until the due date.</b> Otherwise every score would drop on the 1st. Purchases are due by the 10th, the report by the 15th, and the call by the end of the month.</li><li><b>Waiting on the customer doesn't count.</b> They have to send anything they bought elsewhere, so once you've asked, those points are left out for ${SV_WAIT} days.</li><li><b>Under ${SV_SAFE}% of devices reporting, the report goes on hold.</b> It doesn't lower the score, but they were promised a report, so the score can't pass ${SV_CAP} until one goes out.</li><li><b>Customers never see it.</b> It's about how Softcat is doing, so the workshop leaves it out.</li></ul>`;
}

/* ============================================================ A CUSTOMER, AS SAM INTELLIGENCE SEES THEM
   The same page as everywhere else in ORBIT: the main gap in a sentence, the ring, then one thing at a time.
     do     To do: tick something once it's done and the score moves, for everyone
     money  Licences and money: shortfalls, savings and the main vendors
     made   How it's made up
   It opens from SAM Intelligence's page. Everywhere else a customer opens on technical health, and a button on each page goes to the other */
const SV_TABS = [['do', 'To do', (r) => svDo(r)], ['money', 'Licences and money', (r) => svMoneyTab(r)], ['made', "How it's made up", (r) => svMade(r)]];
const svOn = (c) => !!c && svHas(c) && ME.areas.includes('intel') && (S.svcv == null ? S.view === 'team' && S.team === 'intel' : S.svcv);
// tab which is open · here what's been ticked since the page opened, so a row stays where it is · more all the jobs are showing. go() in motion.js empties it when the customer changes
const svView = () => (S.sv && S.sv.n === S.cust ? S.sv : (S.sv = { n: S.cust, tab: 'do', here: [], more: false }));
const svSwap = (c, on) => (svHas(c) && ME.areas.includes('intel') ? `<button class="btn q" data-svswap="${on ? 1 : ''}">${on ? `Service score <b class="sv-n">${svRead(c).score}</b>` : `Technical health${scored(c) ? ` <b class="sv-n">${c.th.score}</b>` : ''}`}</button>` : '');
function svLead(r) {
  const j = svGap(r), stuck = `The score stays at ${r.score} until the report can go out.`; if (!j) return r.hold ? `Everything else is done. ${stuck}` : r.jobs.some((x) => x.wait) ? 'Everything else is done. Waiting on the customer.' : "They're getting everything they pay for this month.";
  return `${j.t}. ${j.gain || !r.hold ? `${j.act || 'Fixing it'} takes the score from ${r.score} to ${r.score + j.gain}.` : stuck}`;
}
// The biggest thing to do: something a person can do first, then anything Snow is waiting for
const svGap = (r) => r.open.find((x) => x.tick) || r.open[0];
const svLevel = (s) => `${s.level}${s.every === 6 ? ', with six-monthly licence positions' : ''}`;
function svPage(c) {
  const r = svRead(c), v = svView(), at = SV_TABS.find((t) => t[0] === v.tab), dev = c.th && c.th.devices, next = r.kept.next;
  return `${emberTop(c)}<div class="cl-page sv-page"><div class="crumb"><button data-act="back">${backTo()}</button> / ${E(c.n)}${linkBtn(c)}</div>${signedNote(c)}
    <div class="cl-top reveal"><div class="cl-say">${logoOf(c) ? custBadge(c, true) : ''}<h1 class="display">${E(c.n)}</h1><p class="cl-lead">${E(svLead(r))}</p>
      <div class="meta">${hotPill(c)}<span class="pill sv-tier">${E(svLevel(r.s))}</span><span class="pill">Looked after by ${E(r.who)}</span>${dev ? `<span class="pill">${dev.toLocaleString('en-GB')} devices</span>` : ''}${r.s.ren <= 120 ? `<span class="pill" title="Their own contract with Softcat. It isn't part of the score">Service renews in ${plural(r.s.ren, 'day')}</span>` : ''}${next && next >= svIso() ? `<span class="pill">Next workshop ${svDay(next)}</span>` : ''}<span class="pill" title="Made up until ORBIT reads licences from Snow">Sample numbers</span></div>
      <div class="acts">${wsBtn(c)}${svSwap(c, false)}${jnSwap(c, false)}${ssOpen(c)}${briefBtn(c)}</div></div>
      <div class="cl-ring" data-v="${r.score}"><svg viewBox="0 0 200 200" aria-hidden="true">${ringArt(r.score)}</svg><div><b class="display">${r.score}</b><small>${SV_WORDS[r.band]}</small></div></div></div>
    ${r.hold ? `<div class="sv-hold reveal" style="--i:1">${ic('pause')}<span><b>The monthly report is on hold.</b> Only ${r.pct}% of devices are reporting, and licence numbers need ${SV_SAFE}%. That's with SAM Technical, so it doesn't lower the score. They were still promised a report, so the score can't pass ${SV_CAP} until one goes out.</span></div>` : ''}
    ${wsDone(c)}<div class="cl-tabs reveal" style="--i:1" role="tablist" aria-label="${E(c.n)}">${SV_TABS.map(([k, l]) => `<button role="tab" id="sv-${k}" data-svtab="${k}" aria-selected="${k === v.tab}" aria-controls="svpanel" tabindex="${k === v.tab ? 0 : -1}">${l}</button>`).join('')}</div>
    <div id="svpanel" class="reveal" style="--i:2" role="tabpanel" aria-labelledby="sv-${v.tab}">${at[2](r)}</div></div>`;
}

/* ---------- To do ---------- */
function svDo(r) {
  const v = svView(), jobs = r.jobs.filter((j) => !j.done || v.here.includes(j.k)), show = v.more ? jobs : few(jobs), done = r.items.filter((x) => !x.na && x.got >= x.max - .001);
  return `<section class="card cl-panel">${jobs.length ? `<div class="cl-hint"><span>${svCan() ? "Tick something once it's done and the score moves. Click one for more." : 'Click one for more. SAM Intelligence ticks them off.'}</span></div>${show.map((j, i) => svRow(r, j, i)).join('')}${show.length < jobs.length ? `<button class="cl-more" data-svmore="1">Show all ${jobs.length}</button>` : ''}<p class="cl-told" role="status"></p>` : `<p class="cl-none">Everything is done for ${svMonth()}.</p>`}</section>
    ${svFold('done', 'Already done', `${done.length} of ${r.items.filter((x) => !x.na).length}`, `<div class="sv-list">${done.map((x) => `<div><span class="dot g"></span><span><b>${x.name}</b><small>${E(x.note)}</small></span></div>`).join('') || '<p class="cl-about">Nothing yet.</p>'}</div>`)}`;
}
// One job. data-fixtick is there, but empty, so a ticked box doesn't count as typing (busy in shared/saving.js). Only things a person does can be ticked. What Snow already knows is read from Snow, so nobody can tick it by mistake
function svRow(r, j, i) {
  const open = custView().fix === j.k, can = svCan();
  return `<div class="cl-fix ${open ? 'open' : ''}"><div>${j.tick && can ? `<input type="checkbox" data-svtick="${E(j.k)}" data-fixtick="" aria-label="Done: ${E(j.t)}" ${j.done ? 'checked' : ''}>` : `<span class="dot ${j.wait ? 'a' : 'off'}" title="${j.wait ? 'Waiting on the customer' : j.tick ? 'Not done yet' : 'Read from Snow'}"></span>`}
      <button data-fixopen="${E(j.k)}" aria-expanded="${open}" aria-controls="sj-${i}"><b>${E(j.t)}</b><small>${E(j.w)}</small></button><span class="cl-pts ${j.gain ? '' : 'sv-none'}">${svPts(r, j)}</span></div>
    <div class="cl-open" id="sj-${i}" ${open ? '' : 'inert'}><div><p>${E(j.d)}</p>${can && !j.done ? (j.alts || []).map(([l, k]) => `<button class="btn sm q" data-svalt="${E(k)}" data-svjob="${E(j.k)}">${l}</button>`).join('') : ''}${j.go ? `<button class="btn sm q" data-svtab="${j.go}">See them</button>` : ''}${j.k === 'call' ? wsBtn(r.c, true) : ''}</div></div></div>`;
}

/* ---------- Licences and money: what was found, and who has it ---------- */
function svMoneyTab(r) {
  const m = svMoney(r.finds), can = svCan(), row = (f) => { const [word, k] = svFind(f), todo = r.bad.includes(f);
    return `<div class="cl-row static"><span class="cl-why"><b>${E(f.what)}</b><small class="${todo ? 'sv-todo' : ''}">${E(svWho(f))}</small></span><span class="pill ${k}">${word}</span>${todo && can ? `<button class="btn sm q" data-svtake="${f.i}">${f.who ? 'Mark as done' : "I'll take it"}</button>` : ''}</div>`; };
  if (!r.finds.length) return `<section class="card cl-panel"><p class="cl-none">Following up shortfalls and savings isn't in their agreement, so it isn't in this score.${r.s.spare ? `<br><b class="sv-offer">Snow still shows £${r.s.spare.toLocaleString('en-GB')} of spare licences here. That could be a reason to talk about it.</b>` : ''}</p></section>${r.s.every ? svVendors(r) : ''}`;
  const says = [m.save && `£${m.save.toLocaleString('en-GB')} could be saved`, m.short && `${plural(m.short, 'licence')} ${m.short === 1 ? 'is' : 'are'} short`].filter(Boolean);
  return `<section class="card cl-list"><header><h2>${upper(andList(says)) || 'Nothing left to follow up'}</h2><small>${r.gets('log') ? 'This never lowers the score. Leaving one with nobody on it does.' : "Following these up isn't in their agreement, so none of this is in the score."}</small></header>${r.finds.slice().sort((a, b) => r.bad.includes(b) - r.bad.includes(a)).map(row).join('')}</section>${svVendors(r)}`;
}
const svVendors = (r) => svFold('vend', 'Main vendors', `licence positions due every ${r.s.every} months`, `<table class="tbl sv-tbl"><tr><th scope="col">Vendor</th><th scope="col">Set up in Snow</th><th scope="col">Licence position</th></tr>${r.s.vendors.map((x) => { const now = r.kept.did['elp|' + x[0]];
  return `<tr><td><b>${E(x[0])}</b></td><td>${x[1] ? '<span class="pill g">Yes</span>' : `<span class="pill a">Not yet</span> <small>${E(x[3])}</small>`}</td><td>${x[2] == null ? '<span class="sv-na">Not agreed for this vendor</span>' : `<span class="pill ${r.age(x) >= r.s.every ? 'r' : 'g'}">${now ? `New on ${svDay(now)}` : `${x[2]} months old`}</span>`}</td></tr>`; }).join('')}</table>`);

/* ---------- How it's made up ---------- */
const svRound = (v) => Math.round(v * 10) / 10;
function svMade(r) {
  const part = ([k, n, most]) => { const p = svPart(r, k), say = p.l.map((x) => `${x.name}: ${x.na ? `not counted, ${x.na}` : `${svRound(x.got)} of ${x.max}`}`).join(' · '); return thBar({ name: n, max: p.max || most, got: p.max ? svRound(p.got) : null, note: say }); };
  return `<section class="card cl-panel sv-made"><p class="cl-read"><b>${svRound(r.got)} of the ${r.max} points</b> that apply to them, which is ${r.raw} out of 100. <span>${r.capped ? `It stops at ${SV_CAP} until the report can go out.` : r.max < 100 ? "Anything not in their agreement, on hold or not due is left out." : 'Everything applies to them.'}</span></p><div class="thparts">${SV_PARTS.map(part).join('')}</div></section>${svFold('how', 'The rules', 'proposed, for the team to agree', svHow())}`;
}

/* ---------- ticking, taking and moving between tabs ---------- */
// Everything at the top that depends on the score. The list stays as it is, so nothing jumps while they work down it
function svMoved(c, was) {
  const r = svRead(c), told = document.querySelector('#svpanel .cl-told'), lead = document.querySelector('.cl-lead'); ringTo(r.score, SV_WORDS[r.band]); setLight(); if (lead) lead.textContent = svLead(r);
  if (told) told.textContent = r.score === was ? '' : `That ${r.score > was ? 'took' : 'puts'} them ${r.score > was ? `from ${was} to ${r.score}` : `back to ${r.score}`}.`;
  document.querySelectorAll('.cl-fix').forEach((el) => { const j = r.jobs.find((x) => x.k === el.querySelector('[data-fixopen]').dataset.fixopen); if (j) { const p = el.querySelector('.cl-pts'); p.textContent = svPts(r, j); p.classList.toggle('sv-none', !j.gain); } });
}
// change: what to do to the saved copy. The score it had before is given back
function svKeep(change) { const c = find(S.cust), was = svRead(c).score, v = svKept(c.n); change(v); svSave(c.n, v); return [c, was]; }
// Purchases have three answers, and only one can be true
const svTick = (v, k, on) => { if (k.startsWith('buy')) ['buy', 'buy.none', 'buy.wait'].forEach((x) => delete v.did[x]); if (on) v.did[k] = svIso(); else delete v.did[k]; };
document.addEventListener('change', (e) => { const k = e.target.dataset && e.target.dataset.svtick; if (!k || !svCan()) return; const on = e.target.checked; if (on) svView().here.push(k); svMoved(...svKeep((v) => svTick(v, k, on))); });
document.addEventListener('click', (e) => {
  const t = e.target, tab = t.closest('[data-svtab]'), alt = t.closest('[data-svalt]'), take = t.closest('[data-svtake]'), swap = t.closest('[data-svswap]');
  if (swap) { const on = !!swap.dataset.svswap; go(() => { S.svcv = on; S.cv = null; }); return; }
  if (alt) { const job = alt.dataset.svjob; svView().here.push(job); const moved = svKeep((v) => svTick(v, alt.dataset.svalt, true)); svDraw(); svMoved(...moved); document.querySelector(`[data-fixopen="${CSS.escape(job)}"]`).focus({ preventScroll: true }); return; }
  if (t.closest('[data-svmore]')) { svView().more = true; svDraw(); return; }
  if (take) { const f = svRead(find(S.cust)).finds[+take.dataset.svtake], moved = svKeep((v) => { v.own[f.what] = f.who ? { done: svIso() } : { who: ME.name, by: svWork(17) }; }); svDraw(); svMoved(...moved); return; }
  if (!tab || tab.dataset.svtab === svView().tab) return;
  const v = svView(), was = SV_TABS.findIndex((x) => x[0] === v.tab), at = SV_TABS.findIndex((x) => x[0] === tab.dataset.svtab), box = svDraw(tab.dataset.svtab);
  document.querySelectorAll('[role="tab"][data-svtab]').forEach((b) => { const on = b.dataset.svtab === v.tab; b.setAttribute('aria-selected', on); b.tabIndex = on ? 0 : -1; }); box.setAttribute('aria-labelledby', 'sv-' + v.tab);
  if (!calm()) box.animate([{ opacity: 0, transform: `translateX(${at > was ? 18 : -18}px)` }, { opacity: 1, transform: 'none' }], { duration: 240, easing: EASE });
});
// Redraws the panel under the tabs, on another tab when one is given. Coming back to To do, what was ticked has moved to Already done
function svDraw(k) { const v = svView(), box = document.getElementById('svpanel'); if (k) { v.tab = k; v.here = []; } box.classList.remove('reveal'); box.innerHTML = SV_TABS.find((x) => x[0] === v.tab)[2](svRead(find(S.cust))); return box; }
