// SAM Technical's Team actions: tickets nobody has, what's been raised this week, and a card for each customer
/* A problem is only ever in one place: with nobody on it, it's in the queue at the top. Otherwise it's on its customer's card, under To raise, Being fixed, Waiting or Finished this month.
   Where it all comes from: cases are snCases (pages/team-actions.js), problems with no case are readyCustomers (ready-to-raise.js), and what came in lately is SAMFEED.recent (Recent in SamSyncCustomers.cs).
   "I'll take it" is saved in ORBIT so the whole team sees it (Take in OrbitStore.cs). It changes nothing in ServiceNow, and the page says so until ServiceNow has a name.
   A row is { id, n: customer, t: what, s: small words, lv: colour, who, no: case number, gain: points } and more for some kinds. Everything starts with ta-, styled in styles/technical-actions.css */

const TA_TABS = [['raise', 'To raise'], ['going', 'Being fixed'], ['wait', 'Waiting'], ['done', 'Finished this month']], TA_DAYS = ['Monday', 'Tuesday', 'Wednesday', 'Thursday', 'Friday', 'Saturday', 'Sunday'], TA_CARDS = 12;
const TA_BY = { cust: 'the customer', orbit: 'ORBIT', team: 'our team' };
const TA_TICK = '<svg class="hp-i" viewBox="0 0 20 20" aria-hidden="true"><path d="m4.5 10.5 3.700 3.700 7.300-8"/></svg>';

/* ---------- cases ---------- */
// ServiceNow has other teams' cases for the same customers. One that doesn't say whose it is counts as ours, so nothing is lost
const taOurs = (k) => !k.group || /SAM Technical/i.test(k.group);
// Who raised it: cust, orbit, team, or '' when nobody knows. raised_via comes from Sync (db/074), and never guesses either
const taVia = (k) => (k.issue || k.via === 'ORBIT' ? 'orbit' : k.via === 'ServiceNowCustomer' ? 'cust' : k.via === 'ServiceNowTeam' || k.via === 'SAMSync' ? 'team' : '');
// Who has it: ServiceNow's name when there is one, otherwise whoever said they'd take it here
const taTook = (k) => (!k.assignedTo && TAKES[k.number]) || null, taWho = (k) => k.assignedTo || (taTook(k) || {}).who || '';
const taAt = (k) => caseTime(k.openedAt || k.raisedAt), taHours = (k) => { const d = taAt(k); return d ? Math.max(0, (Date.now() - d) / 36e5) : null; };
const taFor = (h) => (h < 1 ? plural(Math.max(1, Math.round(h * 60)), 'minute') : h < 48 ? plural(Math.round(h), 'hour') : plural(Math.floor(h / 24), 'day')), taAgo = (h) => (h == null ? '' : h < .02 ? 'Just now' : taFor(h) + ' ago');
const taCases = () => snCases().filter(taOurs);
// Nobody has these, newest first. taQueue().at(-1) has waited longest
const taQueue = () => taCases().filter((k) => !taWho(k)).map((k) => ({ id: k.number, n: k.cust, t: k.title || k.number, no: k.number, via: taVia(k), h: taHours(k), k })).sort((a, b) => (a.h ?? 1e9) - (b.h ?? 1e9));

/* ---------- this week and this month. Days are UK days, as whole numbers, so a week always starts on the Monday ---------- */
const taNo = (day) => Math.round(Date.parse(day + 'T00:00:00Z') / 864e5), taToday = () => taNo(ukDate.format(new Date())), taMonday = () => { const n = taToday(); return n - ((n + 3) % 7); };
// The team list is whatever our own people raised, and any case Sync can't say about, so it never says who. // Null when this copy of ORBIT can't know. On a PC there's no Sync, so only the cases ORBIT raised are known
const taKnown = () => !!(SAMFEED && SAMFEED.recent);
function taRecent() {
  if (taKnown()) return SAMFEED.recent.map((k) => ({ n: k.c, t: k.title || k.number, no: k.number, d: taNo(k.day), done: k.done, via: taVia(k), who: k.done ? k.who : taWho({ number: k.number, assignedTo: k.who }), url: k.url }));
  return allCust().flatMap((c) => raisedFor(c.n).filter((k) => k.raisedAt).map((k) => ({ n: c.n, t: k.title || k.number, no: k.number, d: taNo(ukDate.format(new Date(k.raisedAt))), done: k.closedAt ? ukDate.format(new Date(k.closedAt)) : '', via: 'orbit', who: k.assignedTo || '', check: k.check })));
}

/* ---------- what's on the cards ---------- */
const TA_HOLD = /await|on hold|pending/i;
function taIn(tab) {
  if (tab === 'raise') return readyCustomers(true).flatMap((r) => r.fixes.map((f) => { const was = caseFor(r.c, f.key), [what, why] = fixJob(f, r.x), wrong = fixWrong(f, r.x);
    return { id: readyId(r.c.n, f.key), n: r.c.n, t: wrong, s: was ? caseLine(was)[0] : r.ok ? (what === wrong ? why : what) : 'Needs a ServiceNow ID first', lv: f.level === 'red' ? 'r' : 'a', gain: f.points || 0, key: f.key, ok: r.ok }; }))
    .concat(dujActions(false).map((d) => ({ id: 'duj' + d.s, n: d.c, t: d.t, s: d.s, lv: 'r', gain: 0 })));
  if (tab === 'done') { const from = ukDate.format(new Date()).slice(0, 8) + '01'; return taRecent().filter((k) => k.done && k.done >= from).sort((a, b) => b.done.localeCompare(a.done)).map((k) => ({ id: k.no, n: k.n, t: k.t, s: `${k.no}, ${dayWords(k.done)}`, lv: k.check === 'still' ? 'r' : 'g', who: k.who, no: k.no, done: true })); }
  const held = taCases().filter(taWho).map((k) => ({ id: k.number, n: k.cust, t: k.title || k.number, no: k.number, who: taWho(k), took: !!taTook(k), k, hold: !k.gone && TA_HOLD.test(k.state || '') }));
  if (tab === 'going') return CASES.filter((k) => k.src === 'Flexera' && k.you).map((k) => ({ id: k.id, n: k.cust, t: k.title, s: `Flexera #${k.id}. They're waiting for us`, lv: 'a', reply: true }))
    .concat(held.filter((x) => !x.hold).map((x) => ({ ...x, lv: x.k.gone ? 'g' : '', s: x.k.gone ? `The problem has gone, so ${x.no} can be closed` : x.took ? `${x.who === ME.name ? 'You have' : `${x.who} has`} it. Not in ServiceNow yet` : `${x.who === ME.name ? 'You have it' : x.who}, ${x.no}` })))
    .concat(dujActions(true).map((d) => ({ id: 'duj' + d.s, n: d.c, t: d.t, s: d.s, lv: 'r', who: d.who })));
  // Waiting: on somebody outside the team, on the next reading, or on whoever looks at what was saved for review
  return held.filter((x) => x.hold).map((x) => ({ ...x, lv: 'a', s: `${x.k.state}, ${x.no}` }))
    .concat(allCust().flatMap((c) => ((c.ss && c.ss.asked) || []).filter((a) => !caseFor(c, a.issue)).map((a) => { const f = ((c.th || {}).fixes || []).find((v) => v.key === a.issue); return f && { id: 'asked' + a.issue, n: c.n, t: fixWrong(f, c.th), s: askedLine(a), lv: 'a' }; }).filter(Boolean)))
    .concat(allCust().flatMap((c) => doneRaised(c.n).filter((k) => k.check === 'waiting').map((k) => ({ id: k.number, n: c.n, t: k.title, s: `${k.number} closed. Checking it worked at the next reading`, lv: 'a', who: k.assignedTo }))))
    .concat(PROJ.filter((p) => p.wait).map((p) => ({ id: 'proj' + p.c + p.scope, n: p.c, t: p.scope || 'Their project', s: `On hold, waiting for ${p.wait}`, lv: 'a', who: p.who })));
}

/* ---------- the two panels at the top ---------- */
const taCan = () => (ME.home === 'tech' || ME.admin) && !ME.view;
const taSync = () => !SAMFEED || casesShared();
function taQueueBox() {
  const l = taQueue(), old = l.filter((x) => x.h != null).at(-1);
  const row = (x) => { const c = find(x.n), fresh = x.h != null && x.h < 1; return `<div class="ta-r ${fresh ? 'new' : ''}">${c ? custBadge(c) : '<span></span>'}<button class="ta-t" data-tacase="${E(x.no)}"><b>${E(x.t)}</b><small>${x.via ? `<i class="by-${x.via}"></i>` : ''}${E(x.n)}${x.via ? `, raised by ${TA_BY[x.via]}` : ''}</small></button><span>${fresh ? '<em>New</em>' : ''}<small>${taAgo(x.h)}</small></span>${taCan() ? `<button class="btn sm q" data-tatake="${E(x.no)}">I'll take it</button>` : ''}</div>`; };
  return `<header><h2>Unassigned tickets${l.length ? `<b>${l.length}</b>` : ''}</h2>${old ? `<p>Longest wait <b>${taFor(old.h)}</b></p>` : ''}</header>${!taSync() ? `<p class="ta-0">Sync's cases aren't shared with ORBIT yet</p>` : l.length ? `<div class="ta-l">${l.map(row).join('')}</div>` : `<p class="ta-0"><i>${TA_TICK}</i><b>Every ticket has somebody on it</b></p>`}`;
}
function taWeekBox() {
  const l = taRecent(), mon = taMonday(), now = taToday() - mon, week = l.filter((k) => k.d >= mon), at = (v, d) => week.filter((k) => k.via === v && (d == null || k.d === mon + d)).length, last = (v) => l.filter((k) => k.via === v && k.d >= mon - 7 && k.d < mon).length, known = taKnown(), ours = week.filter((k) => k.via === 'team' || !k.via).length;
  if (!known && SAMFEED) return `<header><h2>Raised this week</h2></header><p class="ta-0">Sync's cases aren't shared with ORBIT yet</p>`;
  const num = (v, w) => (v === 'cust' && !known ? `<div><b class="display">–</b><span><i class="by-cust"></i>${w}</span><small>Only known next to Sync</small></div>` : `<button data-tawk="${v}"><b class="display">${at(v)}</b><span><i class="by-${v}"></i>${w}</span><small>${last(v)} last week</small></button>`);
  const top = Math.max(3, ...TA_DAYS.flatMap((_, d) => [at('cust', d), at('orbit', d)]));
  const bars = TA_DAYS.map((n, d) => { const v = [at('cust', d), at('orbit', d)], then = d > now, say = `${n}: ${known ? `${v[0]} by customers, ` : ''}${v[1]} by ORBIT`; return `<div class="${then ? 'nxt' : ''} ${d === now ? 'now' : ''}" ${then ? 'aria-hidden="true"' : `tabindex="0" role="img" aria-label="${say}" data-tip="${say}"`}><span>${['cust', 'orbit'].map((k, i) => `<i class="by-${k}" style="height:${(100 * v[i]) / top}%"></i>`).join('')}</span><small>${n.slice(0, 3)}</small></div>`; }).join('');
  return `<header><h2>Raised this week</h2>${ours ? `<p><button data-tawk="team"><b>${ours}</b> raised another way</button></p>` : ''}</header><div class="ta-n">${num('cust', 'By customers')}${num('orbit', 'By ORBIT')}</div><div class="ta-w">${bars}</div>`;
}

/* ---------- a card for each customer ---------- */
function taLine(x) {
  const can = taCan(), left = x.done || (!x.who && x.lv) || x.lv === 'g' ? `<i class="ta-d ${x.lv}">${x.lv === 'g' ? TA_TICK : ''}</i>` : `<i class="ta-av" title="${E(x.who || '')}">${E(initials(x.who || '?'))}</i>`;
  const words = `<b>${E(x.t)}</b><small>${E(x.s || '')}</small>`, body = x.key && canRaise() ? `<button class="ta-t" data-ready="${E(x.n)}" data-rk="${E(x.key)}">${words}</button>` : x.k ? `<button class="ta-t" data-tacase="${E(x.no)}">${words}</button>` : `<div class="ta-t">${words}</div>`;
  const right = x.gain ? `<em title="Points this adds to their score">+${x.gain}</em>` : x.reply && can ? `<button class="btn sm q" data-act="reply" data-c="${E(x.n)}">Reply</button>` : x.took && can && x.who === ME.name ? `<button class="ta-un" data-taback="${E(x.no)}">Put it back</button>` : '';
  return `<li>${left}${body}${right}</li>`;
}
function taCard(n, l, tab, first) {
  const c = find(n), x = c && c.th, all = (S.tamore || {})[n + tab], show = all || l.length <= 4 ? l : l.slice(0, 3), keys = l.filter((v) => v.key).map((v) => v.key), up = tab === 'raise' && x && x.score != null ? scoreWith(x, keys).score - x.score : 0, go = l.find((v) => v.key && v.ok), ren = c ? renewsIn(c) : null;
  return `<article class="ta-c ${(x && thBand(x)) || 'no'} ${c && hotOf(c) ? 'hot' : ''}" data-tac="${E(n)}"><header>${c ? custBadge(c) : ''}<div><button ${c ? `data-c="${E(n)}" data-open="1"` : 'disabled'}>${E(n)}</button><small>${c ? hpHot(c) : ''}${ren != null && ren >= 0 && ren < 400 ? `<span>Renews in ${plural(ren, 'day')}</span>` : ''}</small></div>${x ? hpRing(x) : ''}</header>
    <ul>${show.map(taLine).join('')}</ul>${show.length < l.length ? `<button class="ta-more" data-tamore="${E(n)}">${l.length - show.length} more</button>` : ''}
    ${tab === 'raise' && (up || (go && canRaise())) ? `<footer><span>${up > 0 ? `<b>+${up}</b> once ${l.length > 1 ? "they're" : "it's"} fixed` : ''}</span>${go && canRaise() ? `<button class="btn sm ${first ? '' : 'q'}" data-ready="${E(n)}" data-rk="${E(go.key)}">${l.length > 1 ? `Check ${l.length} cases` : 'Check the case'}</button>` : ''}</footer>` : ''}</article>`;
}
const taTab = () => (TA_TABS.some((t) => t[0] === S.tat) ? S.tat : 'raise'), taMine = (tab) => (tab === 'going' || tab === 'wait') && ME.home === 'tech';
function taCards() {
  const tab = taTab(), by = new Map(), q = (S.taq || '').trim().toLowerCase(); taIn(tab).filter((x) => (!S.tamine || !taMine(tab) || x.who === ME.name) && (!q || x.n.toLowerCase().includes(q))).forEach((x) => by.set(x.n, (by.get(x.n) || []).concat(x)));
  // To raise is already worst first, and "Open the next one" goes down it in that order. The rest: HOT customers, then the worst scores
  const l = [...by], hot = (n) => { const c = find(n); return c && hotOf(c) ? 0 : 1; }, score = (n) => { const c = find(n); return c && c.th && c.th.score != null ? c.th.score : 999; }; if (tab !== 'raise' && tab !== 'done') l.sort((a, b) => hot(a[0]) - hot(b[0]) || score(a[0]) - score(b[0]) || a[0].localeCompare(b[0]));
  if (!l.length) return `<p class="card ta-none">${q ? 'No customers match.' : S.tamine && taMine(tab) ? 'Nothing here is yours.' : tab === 'raise' && !TH ? 'Nothing has been read yet.' : { raise: 'Nothing left to raise.', going: 'Nothing is being fixed right now.', wait: 'Nothing is waiting.', done: 'Nothing finished yet this month.' }[tab]}</p>`;
  const show = S.taall || l.length <= TA_CARDS + 3 ? l : l.slice(0, TA_CARDS), lead = l.findIndex(([, v]) => v.some((x) => x.key && x.ok));
  return `<div class="ta-g">${show.map(([n, v], i) => taCard(n, v, tab, i === lead)).join('')}</div>${show.length < l.length ? `<button class="hp-more" data-taall="1">Show all ${l.length} customers</button>` : ''}`;
}
const taTabsBox = () => TA_TABS.map(([k, t]) => `<button data-ta="${k}" class="${k === taTab() ? 'on' : ''}" aria-pressed="${k === taTab()}">${t}<b>${taIn(k).length}</b></button>`).join('');
const taMineBox = () => (taMine(taTab()) ? `<span class="seg mini"><button data-tamine="" class="${S.tamine ? '' : 'on'}">Everyone</button><button data-tamine="1" class="${S.tamine ? 'on' : ''}">Just mine</button></span>` : '');

/* ---------- the page ---------- */
function taPage(T) {
  const wait = taTab() === 'raise' && ME.raw && ME.raw.notSent && canRaise();
  return `<div class="wpage hp ta" style="--tc:${T.c}">${menuHead(T, 'todo', '').replace('<p></p>', '')}
    ${taCan() ? '' : `<div class="note reveal">${ic('users')}<span>You're looking at ${T.n}'s list. Only ${T.n} can act on it.</span></div>`}
    <div class="ta-top reveal" style="--i:1"><section class="card ta-q" aria-live="polite">${taQueueBox()}</section><section class="card ta-wk">${taWeekBox()}</section></div>
    <div class="tbar reveal" style="--i:2"><div class="seg" id="tatabs" role="group" aria-label="Where each problem is">${taTabsBox()}</div><span id="tamine">${taMineBox()}</span><span class="sp"></span><input class="filter" id="taq" placeholder="Find a customer…" aria-label="Find a customer" value="${E(S.taq || '')}"></div>
    ${wait ? '<p class="ta-say reveal" style="--i:2">Nothing is sent to ServiceNow yet. Raising one saves it for review in the Admin console.</p>' : ''}
    <div class="reveal" style="--i:3" id="tacards">${taCards()}</div></div>`;
}
function taRedraw(move) {
  const box = document.getElementById('tacards'), tabs = document.getElementById('tatabs'), mine = document.getElementById('tamine'); if (!box) return;
  box.innerHTML = taCards(); if (tabs) tabs.innerHTML = taTabsBox(); if (mine) mine.innerHTML = taMineBox();
  if (move && !calm()) box.animate([{ opacity: 0, transform: 'translateY(8px)' }, { opacity: 1, transform: 'none' }], { duration: 220, easing: EASE });
}

/* ---------- down the side: one ticket, or everything raised this week ---------- */
const taHead = (badge, h, p) => `<header>${badge}<div><h2 class="display">${h}</h2><p>${p}</p></div><button class="px" data-act="peekclose" aria-label="Close">${ic('x')}</button></header>`;
function taCaseBox(no) {
  const k = taCases().find((v) => v.number === no); if (!k) return;
  const c = find(k.cust), who = taWho(k), took = taTook(k), via = taVia(k), p = c && c.contacts[0], h = taHours(k), facts = [['Raised by', via === 'cust' ? 'The customer' : via === 'orbit' ? `ORBIT${k.by ? `, by ${k.by}` : ''}` : via === 'team' ? 'Our team' : ''], ['Raised', taAgo(h)], ['Who has it', who ? (who === ME.name ? 'You' : who) + (took ? '. Not in ServiceNow yet' : '') : 'Nobody yet'], ['State', k.state || 'Open'], ['Last updated', k.updatedAt ? ago(k.updatedAt) : ''], ['Contact', p && p[0] ? `${p[0]}${p[1] ? `, ${p[1]}` : ''}` : ''], ['Account manager', (c && c.am) || '']].filter((f) => f[1]);
  const url = /^https:/.test(k.url || '') ? k.url : '', open = url ? `<a class="btn ${who && !took ? '' : 'q'}" href="${E(url)}" target="_blank" rel="noopener noreferrer">Open in ServiceNow</a>` : '';
  showPeek(k.cust, `${taHead(c ? custBadge(c) : '', E(k.cust), E(k.number))}<div class="pscroll ta-p"><h3>${E(k.title || '')}</h3><dl>${facts.map(([a, b]) => `<div><dt>${a}</dt><dd>${E(b)}</dd></div>`).join('')}</dl>${took && who === ME.name ? '<p>Put your name on it in ServiceNow too. Once it has a name there, ORBIT uses that.</p>' : ''}</div>
    <footer>${c ? `<button class="btn q" data-act="story" data-c="${E(k.cust)}">Their page</button>` : ''}${open}${!who && taCan() ? `<button class="btn" data-tatake="${E(no)}">I'll take it</button>` : ''}</footer>`, 'case');
}
function taWeekList(v) {
  const mon = taMonday(), now = taToday(), l = taRecent().filter((k) => k.d >= mon && (v === 'team' ? k.via === 'team' || !k.via : k.via === v)).sort((a, b) => b.d - a.d || b.no.localeCompare(a.no)), t = { cust: 'Raised by customers', orbit: 'Raised by ORBIT', team: 'Raised another way' }[v];
  showPeek(t, `${taHead('', t, `${plural(l.length, 'case')} this week`)}<div class="pscroll ta-p">${l.map((k, i) => { const c = find(k.n); return `${i && l[i - 1].d === k.d ? '' : `<h4>${k.d === now ? 'Today' : k.d === now - 1 ? 'Yesterday' : TA_DAYS[k.d - mon]}</h4>`}<div class="ta-i">${c ? custBadge(c) : '<span></span>'}<div><b>${E(k.t)}</b><small>${E(k.n)}, ${/^https:/.test(k.url || '') ? `<a href="${E(k.url)}" target="_blank" rel="noopener noreferrer">${E(k.no)}</a>` : E(k.no)}</small></div><span class="${k.done ? 'g' : k.who ? '' : 'a'}">${k.done ? 'Finished' : k.who ? (k.who === ME.name ? 'You' : E(k.who)) : 'Nobody yet'}</span></div>`; }).join('') || '<p>None yet this week.</p>'}</div>`, 'list');
}

/* ---------- taking one, and hearing about new ones ---------- */
// Shown straight away. If it couldn't be saved, keep() says why and puts back what's really saved
function taTake(no, back) {
  const k = taCases().find((v) => v.number === no); if (!k || !taCan()) return;
  if (back) delete TAKES[no]; else TAKES[no] = { who: ME.name, at: new Date().toISOString() };
  keep('takes', no, back ? null : true); saved(back ? `${no} is back in the queue` : `You have ${no}. Put your name on it in ServiceNow too`, false); closePeek(true); quietDraw();
}
// A ticket has come in since the last look: says so to SAM Technical, wherever they are in ORBIT. The first look only remembers what's there
let TA_SEEN = null;
function taNews() {
  if (ME.home !== 'tech' || (BESIDE_SAMSYNC && !SAMFEED)) return; const l = taQueue(), was = TA_SEEN; TA_SEEN = new Set(l.map((x) => x.no)); if (!was) return;
  const fresh = l.filter((x) => !was.has(x.no) && x.h != null && x.h < 24); if (fresh.length) toast(fresh.length === 1 ? `New ticket from ${fresh[0].n}` : `${fresh.length} new tickets`);
}
document.addEventListener('click', (e) => {
  const b = e.target.closest('[data-tatake], [data-taback], [data-tacase], [data-tawk], [data-ta], [data-tamine], [data-tamore], [data-taall]'); if (!b) return; const d = b.dataset;
  if (d.tatake) taTake(d.tatake); else if (d.taback) taTake(d.taback, true); else if (d.tacase) taCaseBox(d.tacase); else if (d.tawk) taWeekList(d.tawk);
  else if (d.ta) { S.tat = d.ta; S.taall = false; const note = document.querySelector('.ta-say'); if (note) note.hidden = d.ta !== 'raise'; taRedraw(true); document.querySelector(`[data-ta="${d.ta}"]`)?.focus({ preventScroll: true }); }
  else if (d.tamine != null) { S.tamine = !!d.tamine; taRedraw(); }
  else if (d.tamore) { S.tamore = { ...S.tamore, [d.tamore + taTab()]: 1 }; taRedraw(); [...document.querySelectorAll('[data-tac]')].find((x) => x.dataset.tac === d.tamore)?.querySelectorAll('li')[3]?.querySelector('button')?.focus({ preventScroll: true }); }
  else { S.taall = true; taRedraw(); }
});
document.addEventListener('input', (e) => { if (e.target.id === 'taq') { S.taq = e.target.value; S.taall = false; const box = document.getElementById('tacards'); if (box) box.innerHTML = taCards(); } });
