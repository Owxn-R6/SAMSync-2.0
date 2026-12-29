// The search bar on Home: find a customer, a team or a page, ask a question, or get something done. What the words mean is worked out in the ask- files

/* ============================================================ THE SEARCH BAR (24 Dec 2026: it's on Home, and it took over from the Ask box. 27 Dec 2026: it answers and does far more)
   / and Ctrl+K go to it from any page. While you type it lists what you could mean: Enter picks the first one, or asks what you typed. The answer comes up under the bar.
   ask-rules.js finds customers · ask-answers.js answers about everybody · ask-customer.js about one customer · ask-do.js does things, and knows Sync
   Nothing typed in it leaves this page. Doing something only opens the right box or page, filled in: the person presses the button there, and the service checks it, like any other button */
// A few to start with, from what's true today
const ASK_TRY = () => { const c = mine()[0] || allCust().find(scored) || allCust()[0]; return ['What should I do first?', askCalls() ? 'Calls this week' : 'Who is critical?', hotCust().length ? 'Who is HOT?' : 'Who dropped this week?', c && `Tell me everything about ${c.n}`].filter(Boolean); };
const askTry = () => `<div class="cl-try"><span>Try</span>${ASK_TRY().map((q) => `<button type="button" data-ask="${E(q)}">${E(q)}</button>`).join('')}<button type="button" data-ask="What can I ask?">See everything you can ask</button></div>`;
// Everything you can ask, one group at a time. A line with … in it goes into the bar, ready for a customer
function askHelp() {
  const l = askAll(), at = l.find((g) => g[0] === S.askg) || l[0]; if (!at) return askTry();
  return `<section class="card ask-h"><div class="ask-g" role="tablist" aria-label="What you can ask about">${l.map(([t, q]) => `<button type="button" role="tab" aria-selected="${t === at[0]}" data-askg="${E(t)}">${E(t)}<small>${q.length}</small></button>`).join('')}</div>
    <div class="ask-q">${at[1].map((q) => `<button type="button" ${q.includes('…') ? `data-askfill="${E(q)}"` : `data-ask="${E(q)}"`}>${E(q)}</button>`).join('')}</div></section>`;
}
// S.askAll: Show all was clicked, for this question only
let askList_ = { rows: [], q: '' };   // the whole answer, for Show all and Copy
function askBody() {
  const q = (S.ask || '').trim(); if (!q) return askTry();
  const r = askReply(q), found = r ? null : askFind(q), why = (r ? r.why : found.why) || ((c) => whyThem(c, r && r.hot)), l = r ? r.l || [] : found.l;
  if (!r && !l.length && askMore(q)) return askTry();
  if (!r && !l.length) return `<p class="cl-a">I don't know that one yet.</p><p class="cl-b">Try a customer, a person or a platform, or see everything you can ask.</p>${askTry()}`;
  const all = r && r.rows && r.rows.length ? r.rows : l.map((c) => fewRow(c, why(c), r && r.num ? r.num(c) : undefined)), show = S.askAll || (r && r.all) ? all : few(all); askList_ = { rows: all, q };
  return `${r ? `<p class="cl-a">${r.a}</p>${r.b ? `<p class="cl-b">${r.b}</p>` : ''}${r.acts ? `<div class="cl-acts">${r.acts}</div>` : ''}` : ''}${r && r.help ? askHelp() : ''}${show.length ? `<section class="card cl-list">${show.join('')}${all.length > show.length ? `<button type="button" class="cl-more" data-askall="1">Show all ${all.length}</button>` : ''}</section>${all.length > 1 ? '<button type="button" class="ask-copy" data-askcopy="1">Copy this list</button>' : ''}` : ''}`;
}
// The whole answer as lines to paste into an email or a spreadsheet: a column for each part
const askText = (rows) => { const box = document.createElement('div'); box.innerHTML = rows.join(''); return [...box.children].map((el) => { const s = (q) => [...el.querySelectorAll(q)].map((x) => x.textContent.trim()).filter(Boolean).join(' '); return [s('.cl-why b'), s('.cl-why small'), s('.pill, .cl-bar b')].map((x) => x.replace(/\s+/g, ' ')).join('\t').trimEnd(); }).join('\n'); };

/* ---------- what it could be, while they type ---------- */
/* At most six. t the words, s what it is, and what picking it does: act does something (askRun), c opens a customer, go a team, tt one of its pages, view a page, ask asks it, fill puts it in the bar for them to finish.
   Something it can do comes first, so Enter does it. Then the question, when ORBIT has an answer for it already. Then what they could be on the way to typing */
let askPicks = [], askOn = 0;
// The word they're in the middle of could be a customer. before and after are what's either side of it: "Book a call with con" gives "Book a call with Contoso Ltd"
const ASK_ON = /\b(?:for|with|at|to|about|open|is|has|does|did|got|between|and|make|of|raise|present)\s+$/i;
function askFinish(text, caret = text.length) {
  const gap = text.indexOf('…'), before = gap >= 0 ? text.slice(0, gap) : text.slice(0, caret), after = gap >= 0 ? text.slice(gap + 1) : text.slice(caret), all = allCust();
  const parts = gap >= 0 || ASK_ON.test(before) ? [['', before]] : [...before.matchAll(/(?:^|\s)(?=\S)/g)].map((m) => m.index + m[0].length).filter((i) => i > 0).slice(-3).map((i) => [before.slice(i).toLowerCase(), before.slice(0, i)]).filter((x) => x[0].length > 1);
  for (const [w, lead] of parts) { const l = all.filter((c) => (w ? c.n.toLowerCase().startsWith(w) : true)).sort((a, b) => myRoles(b).length - myRoles(a).length || a.n.localeCompare(b.n)).slice(0, 4); if (l.length && lead.trim()) return l.map((c) => `${lead}${c.n}${after}`); }
  return [];
}
// Lines from the list of everything you can ask that go with what they've typed so far: every word they typed starts a word in it, in the same order
function askLike(text) {
  const w = askPlain(` ${text.toLowerCase().replace(/[’`]/g, "'").replace(/[?!.,]/g, ' ').trim()} `).split(' ').filter(Boolean); if (!w.length || w.join('').length < 3) return [];
  return askAll().flatMap((g) => g[1]).filter((q) => { const words = q.toLowerCase().replace(/[?!.,…]/g, ' ').split(/\s+/); let i = 0; return w.every((x) => { while (i < words.length && !words[i].startsWith(x)) i++; return i++ < words.length; }) && words.filter(Boolean).join(' ') !== w.join(' '); });
}
const askDoPick = (a, q) => (a.need || a.lost ? null : { t: a.t, s: a.no ? 'Why not?' : 'Do', ...(a.no ? { ask: q } : { act: a }) });
// Does ORBIT know what they mean yet? It only looks at the words: working the answer out for every letter they type would be slow with a lot of customers
function askKnows(q) {
  const o = askParse(q), t = askPlain(o.full), one = o.names.length === 1 && !o.maybe.length; if (askAllOf(o) || o.f.length || /\bsync\b/.test(t)) return true;
  return one ? ASK_ONE.some((r) => r.re.test(askPlain(o.rest))) : ASK_ANY.some((r) => !['person', 'jobtitle'].includes(r.id) && (!r.team || askCan(r.team)) && r.re.test(t));
}
function askGuess(text, caret) {
  const w = text.trim().toLowerCase(); if (!w) return ASK_TRY().map((q) => ({ t: q, s: 'Ask', ask: q })).concat({ t: 'See everything you can ask', s: '', ask: 'What can I ask?' });
  const has = (n) => n.toLowerCase().startsWith(w) || n.toLowerCase().split(' ').some((x) => x.startsWith(w)), first = (n) => (n.toLowerCase().startsWith(w) ? 0 : 1), typed = text.trim(), gap = text.includes('…');
  const cs = gap ? [] : allCust().filter((c) => has(c.n)).sort((a, b) => first(a.n) - first(b.n) || a.n.localeCompare(b.n)).slice(0, 4).map((c) => ({ t: c.n, s: 'Customer', c: c.n, x: scored(c) ? thScore(c.th) : '' }));
  const act = gap || cs.length ? null : askDo(typed), pick = act && askDoPick(act, typed);
  // Finishing a customer's name, in a question or in something to do
  const full = cs.length && !/\s/.test(typed) ? [] : askFinish(text, caret).map((q) => { const a = askDo(q); return (a && askDoPick(a, q)) || { t: q, s: 'Ask', ask: q }; });
  const ts = seen().filter((T) => has(menuName(T))).map((T) => ({ t: menuName(T), s: 'Team', go: T.k }));
  const ps = w.length < 3 ? [] : seen().sort((a, b) => (b.k === ME.home) - (a.k === ME.home)).flatMap((T) => T.menu.filter((k) => has(menuWord(T, k))).map((k) => ({ t: menuWord(T, k), s: menuName(T), go: T.k, tt: k }))).slice(0, 2);
  const like = askLike(typed).slice(0, 3).map((q) => (q.includes('…') ? { t: q, s: 'Pick a customer', fill: q } : { t: q, s: 'Ask', ask: q })), ask = { t: typed, s: 'Ask', ask: typed };
  // Does it know already? Then what they typed goes first. A half-typed word usually isn't known, so the ones it could become do
  const knows = !gap && !pick && !cs.length && !(act && full.length) && /\s/.test(typed) && (!!act || askKnows(typed)), l = [pick, knows ? ask : null, ...cs, ...full, ...ts, ...ps, ...like].filter(Boolean), out = [];
  l.forEach((x) => { if (!out.some((y) => y.t.toLowerCase() === x.t.toLowerCase())) out.push(x); });
  return out.slice(0, knows || gap ? 6 : 5).concat(knows || gap || pick ? [] : ask);
}
function askDraw(l, at = 0) {
  const box = document.getElementById('askl'), inp = document.getElementById('askin'); if (!box) return; askPicks = l; askOn = at; box.hidden = !l.length; inp.setAttribute('aria-expanded', !!l.length);
  box.innerHTML = l.map((x, i) => `<button type="button" role="option" id="askl${i}" class="${x.act ? 'do' : ''}" tabindex="-1" aria-selected="${i === at}" data-pick="${i}"><b>${E(x.t)}</b>${x.x || ''}<small>${E(x.s)}</small></button>`).join('');
  if (l.length && at >= 0) inp.setAttribute('aria-activedescendant', `askl${at}`); else inp.removeAttribute('aria-activedescendant');
}
// Puts a line in the bar with the … picked out, so the next thing they type is the customer
function askPut(q) {
  const inp = document.getElementById('askin'); if (!inp) return; inp.value = q; S.askt = q; const i = q.indexOf('…'); inp.focus({ preventScroll: true }); inp.setSelectionRange(i, i + 1); askDraw(askGuess(q, i)); const main = document.querySelector('.main'); if (main) main.scrollTop = 0;
}
function askPick(x) {
  if (x.fill) { askPut(x.fill); return; }
  if (x.act) { const inp = document.getElementById('askin'); askDraw([]); S.askt = S.ask || ''; if (inp) inp.value = S.askt; askRun(x.act); return; }
  if (x.ask) { openAsk(x.ask); return; }
  go(() => { S.askt = ''; S.ask = null; if (x.c) { S.cust = x.c; return; } if (x.view) { S.view = x.view; S.cp = null; return; } S.view = 'team'; S.team = x.go; S.tt = x.tt || null; });
}

/* ---------- asking ---------- */
// Goes to Home if you're somewhere else, and answers. With nothing to ask, it's just the bar, ready to type in
function openAsk(q) {
  const home = S.view === 'brief' && !S.cust && !S.set, box = home && isMyDayAsk(q) === isMyDayAsk(S.ask) && document.querySelector('.hm'); S.askAll = false;
  if (!box) { CLICK = null; go(() => { S.view = 'brief'; S.home = false; S.cust = null; S.set = null; S.ask = q || null; S.askt = q || ''; }); return; }
  const bar = box.querySelector('.hm-f'), was = bar.getBoundingClientRect().top; S.ask = q || null; S.askt = q || ''; askDraw([]);
  document.getElementById('askin').value = S.askt; box.classList.toggle('asked', !!S.ask); box.querySelector('.hm-x').hidden = !S.ask; box.querySelector('#askbody').innerHTML = S.ask ? askBody() : ''; document.querySelector('.main').scrollTop = 0;
  // The bar glides to its new place, and the answer settles in under it
  const by = was - bar.getBoundingClientRect().top, up = (el, y, ms) => el.animate([{ opacity: y ? 0 : 1, transform: `translateY(${y || by}px)` }, { opacity: 1, transform: 'none' }], { duration: ms, easing: EASE });
  if (!calm()) { if (Math.abs(by) > 4) up(bar, 0, 380); [...box.querySelector(S.ask ? '#askbody' : '.hm-hi').children].forEach((el) => up(el, S.ask ? 14 : -14, 320)); }
  focusAsk(); if (S.ask) document.getElementById('askin').select(); placeKeep(true);   // so Back goes to the question before, or the clock
}
const closeAsk = () => openAsk('');
function focusAsk() { const i = document.getElementById('askin'); if (i) { i.focus({ preventScroll: true }); i.setSelectionRange(i.value.length, i.value.length); } }

document.addEventListener('input', (e) => { if (e.target.id !== 'askin') return; S.askt = e.target.value; askDraw(S.askt.trim() ? askGuess(S.askt, e.target.selectionStart) : []); });
document.addEventListener('click', (e) => {
  const p = e.target.closest('[data-pick]'); if (p) { e.stopPropagation(); askPick(askPicks[+p.dataset.pick]); return; }
  // Doing what an answer offers, choosing a group of questions, and copying the answer
  const go_ = e.target.closest('[data-askdo]'), g = e.target.closest('[data-askg]'), f = e.target.closest('[data-askfill]');
  if (go_) { e.stopPropagation(); askRun(askDo(go_.dataset.askdo === '1' ? S.ask : go_.dataset.askdo)); return; }
  if (g) { S.askg = g.dataset.askg; document.getElementById('askbody').innerHTML = askBody(); document.querySelector('.ask-g [aria-selected="true"]').focus({ preventScroll: true }); return; }
  if (f) { e.stopPropagation(); askPut(f.dataset.askfill); return; }
  if (e.target.closest('[data-askcopy]')) { const b = e.target.closest('[data-askcopy]'); navigator.clipboard.writeText(askText(askList_.rows)).then(() => { b.textContent = 'Copied'; }, () => { b.textContent = "It couldn't be copied"; }); return; }
  if (e.target.closest('[data-askall]')) { S.askAll = true; document.getElementById('askbody').innerHTML = askBody(); return; }
  // Click the bar while it's empty and it shows a few things to try. A click anywhere else puts the list away
  if (e.target.id === 'askin') { if (!e.target.value) askDraw(askGuess(''), -1); } else if (askPicks.length) askDraw([]);
}, true);
document.addEventListener('keydown', (e) => {
  const inp = document.getElementById('askin'), t = e.target;
  // / and Ctrl+K go to the bar, unless they're typing somewhere or something else is on top
  if ((e.key === '/' && localStorage.getItem('orbit-ns-keys') !== '0' && !e.ctrlKey && !e.altKey && !e.metaKey && !(t.matches && t.matches('input:not([type="checkbox"], [type="range"]), textarea, select, [contenteditable]'))) || ((e.ctrlKey || e.metaKey) && !e.shiftKey && e.key.toLowerCase() === 'k')) {
    if (!S.in || S.set || document.querySelector('#raisewrap, #pmodal, #packview, #present, #keys') || document.body.matches('.pr-open, .pack-open')) return;
    e.preventDefault(); if (inp) { focusAsk(); inp.select(); } else openAsk(''); return; }
  if (!inp || t !== inp) return;
  const d = { ArrowDown: 1, ArrowUp: -1 }[e.key];
  if (d && askPicks.length) { e.preventDefault(); askDraw(askPicks, askOn < 0 ? (d > 0 ? 0 : askPicks.length - 1) : (askOn + d + askPicks.length) % askPicks.length); }
  else if (e.key === 'ArrowDown') { const n = document.querySelector('#askbody button'); if (n) { e.preventDefault(); n.focus(); } else if (!inp.value) askDraw(askGuess(''), -1); }
  else if (e.key === 'Enter') { e.preventDefault(); if (askPicks[askOn]) askPick(askPicks[askOn]); else if (inp.value.trim()) openAsk(inp.value.trim()); }
  else if (e.key === 'Escape' && (askPicks.length || S.ask || inp.value)) { e.stopImmediatePropagation(); if (askPicks.length) askDraw([]); else closeAsk(); }
});
