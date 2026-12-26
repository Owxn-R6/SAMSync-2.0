// The search bar on Home: find a customer, a team or a page, or ask a question. What the words mean is worked out in ask-rules.js

/* ============================================================ THE SEARCH BAR (24 Dec 2026: it's on Home, and it took over from the Ask box)
   / and Ctrl+K go to it from any page. While you type it lists what you could mean: Enter picks the first one, or asks what you typed. The answer comes up under the bar.
   Nothing typed in it leaves this page. An answer can only show things and offer buttons: the button does the work, and the service checks it, like any other button */
const ASK_TRY = () => { const c = mine()[0] || allCust().find(scored) || allCust()[0]; return ['What should I do first?', 'Renewing in 60 days', hotCust().length ? 'Who is HOT?' : 'Who dropped this week?', c && `Who looks after ${c.n}?`].filter(Boolean); };
const askTry = () => `<div class="cl-try"><span>Try</span>${ASK_TRY().map((q) => `<button type="button" data-ask="${E(q)}">${E(q)}</button>`).join('')}</div>`;
// S.askAll: Show all was clicked, for this question only
function askBody() {
  const q = (S.ask || '').trim(); if (!q) return askTry();
  const r = askAnswer(q), found = r ? null : askFind(q), l = r ? r.l : found.l, show = S.askAll ? l : few(l);
  if (!r && !l.length && askMore(q)) return askTry();
  if (!r && !l.length) return `<p class="cl-a">I don't know that one yet.</p><p class="cl-b">Try a customer, a person, a platform, or words like critical, HOT or renewing.</p>${askTry()}`;
  const why = (r ? r.why : found.why) || ((c) => whyThem(c, r && r.hot));
  return `${r ? `<p class="cl-a">${r.a}</p>${r.b ? `<p class="cl-b">${r.b}</p>` : ''}${r.acts ? `<div class="cl-acts">${r.acts}</div>` : ''}` : ''}${show.length ? `<section class="card cl-list">${show.map((c) => fewRow(c, why(c), r && r.num ? r.num(c) : undefined)).join('')}${l.length > show.length ? `<button type="button" class="cl-more" data-askall="1">Show all ${l.length}</button>` : ''}</section>` : ''}`;
}

/* ---------- what it could be, while they type ---------- */
// At most five: customers, then teams and their pages, then the question itself. t the words, s what it is, and what picking it does: c opens a customer, go a team, tt one of its pages, view a page, ask asks it
let askPicks = [], askOn = 0;
function askGuess(text) {
  const w = text.trim().toLowerCase(); if (!w) return ASK_TRY().map((q) => ({ t: q, s: 'Ask', ask: q }));
  const has = (n) => n.toLowerCase().startsWith(w) || n.toLowerCase().split(' ').some((x) => x.startsWith(w)), first = (n) => (n.toLowerCase().startsWith(w) ? 0 : 1);
  const cs = allCust().filter((c) => has(c.n)).sort((a, b) => first(a.n) - first(b.n) || a.n.localeCompare(b.n)).slice(0, 4).map((c) => ({ t: c.n, s: 'Customer', c: c.n, x: scored(c) ? thScore(c.th) : '' }));
  const ts = seen().filter((T) => has(menuName(T))).map((T) => ({ t: menuName(T), s: 'Team', go: T.k }));
  const ps = w.length < 3 ? [] : seen().sort((a, b) => (b.k === ME.home) - (a.k === ME.home)).flatMap((T) => T.menu.filter((k) => has(menuWord(T, k))).map((k) => ({ t: menuWord(T, k), s: menuName(T), go: T.k, tt: k }))).slice(0, 2);
  const vs = [['customers', 'Customers'], ['platform', 'How ORBIT works']].filter((v) => v[1].toLowerCase().startsWith(w)).map(([view, t]) => ({ t, s: 'Page', view }));
  return [...cs, ...ts, ...ps, ...vs].slice(0, 4).concat({ t: text.trim(), s: 'Ask', ask: text.trim() });
}
function askDraw(l, at = 0) {
  const box = document.getElementById('askl'), inp = document.getElementById('askin'); if (!box) return; askPicks = l; askOn = at; box.hidden = !l.length; inp.setAttribute('aria-expanded', !!l.length);
  box.innerHTML = l.map((x, i) => `<button type="button" role="option" id="askl${i}" tabindex="-1" aria-selected="${i === at}" data-pick="${i}"><b>${E(x.t)}</b>${x.x || ''}<small>${E(x.s)}</small></button>`).join('');
  if (l.length && at >= 0) inp.setAttribute('aria-activedescendant', `askl${at}`); else inp.removeAttribute('aria-activedescendant');
}
function askPick(x) {
  if (x.ask) { openAsk(x.ask); return; }
  go(() => { S.askt = ''; S.ask = null; if (x.c) { S.cust = x.c; return; } if (x.view) { S.view = x.view; S.cp = null; return; } S.view = 'team'; S.team = x.go; S.tt = x.tt || null; });
}

/* ---------- asking ---------- */
// Goes to Home if you're somewhere else, and answers. With nothing to ask, it's just the bar, ready to type in
function openAsk(q) {
  const home = S.view === 'brief' && !S.cust && !S.set, box = home && document.querySelector('.hm'); S.askAll = false;
  if (!box) { CLICK = null; go(() => { S.view = 'brief'; S.home = false; S.cust = null; S.set = null; S.ask = q || null; S.askt = q || ''; }); return; }
  const bar = box.querySelector('.hm-f'), was = bar.getBoundingClientRect().top; S.ask = q || null; S.askt = q || ''; askDraw([]);
  document.getElementById('askin').value = S.askt; box.classList.toggle('asked', !!S.ask); box.querySelector('.hm-x').hidden = !S.ask; box.querySelector('#askbody').innerHTML = S.ask ? askBody() : ''; document.querySelector('.main').scrollTop = 0;
  // The bar glides to its new place, and the answer settles in under it
  const by = was - bar.getBoundingClientRect().top, up = (el, y, ms) => el.animate([{ opacity: y ? 0 : 1, transform: `translateY(${y || by}px)` }, { opacity: 1, transform: 'none' }], { duration: ms, easing: EASE });
  if (!calm()) { if (Math.abs(by) > 4) up(bar, 0, 380); [...box.querySelector(S.ask ? '#askbody' : '.hm-hi').children].forEach((el) => up(el, S.ask ? 14 : -14, 320)); }
  focusAsk(); if (S.ask) document.getElementById('askin').select();
}
const closeAsk = () => openAsk('');
function focusAsk() { const i = document.getElementById('askin'); if (i) { i.focus({ preventScroll: true }); i.setSelectionRange(i.value.length, i.value.length); } }

document.addEventListener('input', (e) => { if (e.target.id !== 'askin') return; S.askt = e.target.value; askDraw(S.askt.trim() ? askGuess(S.askt) : []); });
document.addEventListener('click', (e) => {
  const p = e.target.closest('[data-pick]'); if (p) { e.stopPropagation(); askPick(askPicks[+p.dataset.pick]); return; }
  if (e.target.closest('[data-askall]')) { S.askAll = true; document.getElementById('askbody').innerHTML = askBody(); return; }
  // Click the bar while it's empty and it shows a few things to try. A click anywhere else puts the list away
  if (e.target.id === 'askin') { if (!e.target.value) askDraw(askGuess(''), -1); } else if (askPicks.length) askDraw([]);
}, true);
document.addEventListener('keydown', (e) => {
  const inp = document.getElementById('askin'), t = e.target;
  // / and Ctrl+K go to the bar, unless they're typing somewhere or something else is on top
  if ((e.key === '/' && !e.ctrlKey && !e.altKey && !e.metaKey && !(t.matches && t.matches('input:not([type="checkbox"], [type="range"]), textarea, select, [contenteditable]'))) || ((e.ctrlKey || e.metaKey) && !e.shiftKey && e.key.toLowerCase() === 'k')) {
    if (!S.in || S.set || document.querySelector('#raisewrap, #pmodal, #packview, #present') || document.body.matches('.pr-open, .pack-open')) return;
    e.preventDefault(); if (inp) { focusAsk(); inp.select(); } else openAsk(''); return; }
  if (!inp || t !== inp) return;
  const d = { ArrowDown: 1, ArrowUp: -1 }[e.key];
  if (d && askPicks.length) { e.preventDefault(); askDraw(askPicks, askOn < 0 ? (d > 0 ? 0 : askPicks.length - 1) : (askOn + d + askPicks.length) % askPicks.length); }
  else if (e.key === 'ArrowDown') { const n = document.querySelector('#askbody button'); if (n) { e.preventDefault(); n.focus(); } else if (!inp.value) askDraw(askGuess(''), -1); }
  else if (e.key === 'Enter') { e.preventDefault(); if (askPicks[askOn]) askPick(askPicks[askOn]); else if (inp.value.trim()) openAsk(inp.value.trim()); }
  else if (e.key === 'Escape' && (askPicks.length || S.ask || inp.value)) { e.stopImmediatePropagation(); if (askPicks.length) askDraw([]); else closeAsk(); }
});
