// The Ask box: find a customer, or ask a question. It answers as you type. What the words mean is worked out in ask-rules.js

/* ============================================================ ASK ORBIT (Rob, 22 Dec 2026)
   Opened by the box on Home, by / and by Ctrl+K, from any page. Enter opens the first customer, the arrows move through the list and Esc closes it.
   It sits outside the page itself, so a redraw behind it doesn't close it, and nothing typed in it leaves this page */
const ASK_TRY = () => { const c = mine()[0] || allCust().find(scored) || allCust()[0]; return ['What should I do first?', 'Renewing in 60 days', hotCust().length ? 'HOT customers' : 'Who dropped this week?', c && `Who looks after ${c.n}?`].filter(Boolean); };
const askTry = () => `<div class="cl-try"><span>Try</span>${ASK_TRY().map((q) => `<button type="button" data-ask="${E(q)}">${E(q)}</button>`).join('')}</div>`;
const askOverlay = () => `<div class="scrim" data-act="closeask"><div class="askbox" data-stop="1" role="dialog" aria-modal="true" aria-label="Find a customer, or ask anything"><label class="in">${ic('search')}<input id="askin" type="text" autocomplete="off" spellcheck="false" maxlength="200" placeholder="Find a customer, or ask anything" aria-label="Find a customer, or ask anything" value="${E(S.ask || '')}"><kbd>Esc</kbd></label><div class="body" id="askbody" aria-live="polite">${askBody()}</div></div></div>`;
// S.askAll: Show all was clicked, for this question only
function askBody() {
  const q = (S.ask || '').trim(); if (!q) return askTry();
  const r = askAnswer(q), found = r ? null : askFind(q), l = r ? r.l : found.l, show = S.askAll ? l : few(l);
  if (!r && !l.length && askMore(q)) return askTry();
  if (!r && !l.length) return `<p class="cl-a">I don't know that one yet.</p><p class="cl-b">Try a customer, a person, a platform, or words like critical, HOT or renewing.</p>`;
  const why = (r ? r.why : found.why) || ((c) => whyThem(c, r && r.hot));
  return `${r ? `<p class="cl-a">${r.a}</p>${r.b ? `<p class="cl-b">${r.b}</p>` : ''}${r.acts ? `<div class="cl-acts">${r.acts}</div>` : ''}` : ''}${show.map((c) => fewRow(c, why(c), r && r.num ? r.num(c) : undefined)).join('')}${l.length > show.length ? `<button type="button" class="cl-more" data-askall="1">Show all ${l.length}</button>` : ''}`;
}
let askFrom = null, askTimer = 0;   // what had the keyboard before it opened, and the short wait while somebody is typing
function openAsk(q) {
  let el = document.getElementById('askwrap'); if (el && el.classList.contains('closing')) { el.remove(); el = null; }
  S.ask = q || ''; S.askAll = false;
  if (!el) { askFrom = document.activeElement; el = document.createElement('div'); el.id = 'askwrap'; el.innerHTML = askOverlay(); document.body.appendChild(el); }
  else { document.getElementById('askin').value = S.ask; document.getElementById('askbody').innerHTML = askBody(); }
  focusAsk();
}
function closeAsk() { const el = document.getElementById('askwrap'); clearTimeout(askTimer); S.ask = null; S.askAll = false; if (!el) return; shut('askwrap'); if (askFrom && askFrom.isConnected) askFrom.focus({ preventScroll: true }); askFrom = null; }
function focusAsk() { const i = document.getElementById('askin'); if (i) { i.focus(); i.setSelectionRange(i.value.length, i.value.length); } }

document.addEventListener('input', (e) => { if (e.target.id !== 'askin') return; clearTimeout(askTimer); askTimer = setTimeout(() => { const b = document.getElementById('askbody'); S.ask = e.target.value; S.askAll = false; if (b) b.innerHTML = askBody(); }, 90); });
document.addEventListener('click', (e) => {
  if (e.target.closest('[data-askall]')) { S.askAll = true; document.getElementById('askbody').innerHTML = askBody(); focusAsk(); return; }
  if (e.target.closest('#askwrap :is([data-present], [data-pack])')) closeAsk();   // the slides and the pack open on their own
}, true);
document.addEventListener('keydown', (e) => {
  const box = document.getElementById('askwrap'), inp = document.getElementById('askin');
  // / and Ctrl+K open it, unless they're typing somewhere or something else is on top
  if (!box || box.classList.contains('closing')) { const t = e.target; if ((e.key === '/' && !e.ctrlKey && !e.altKey && !e.metaKey && !(t.matches && t.matches('input:not([type="checkbox"], [type="range"]), textarea, select, [contenteditable]'))) || ((e.ctrlKey || e.metaKey) && !e.shiftKey && e.key.toLowerCase() === 'k')) { if (!S.in || document.querySelector('#raisewrap, #pmodal, #ideawrap, #packview, #present') || document.body.matches('.pr-open, .pack-open')) return; e.preventDefault(); openAsk(''); } return; }
  if (e.key === 'Enter' && e.target === inp) { e.preventDefault(); clearTimeout(askTimer); if (inp.value !== S.ask) { S.ask = inp.value; S.askAll = false; document.getElementById('askbody').innerHTML = askBody(); } const go = box.querySelector('.cl-row, .cl-acts button, .cl-try button'); if (go && inp.value.trim()) go.click(); return; }
  if (e.key === 'ArrowDown' || e.key === 'ArrowUp') { const l = [inp, ...box.querySelectorAll('.cl-try button, .cl-acts button, .cl-row, .cl-more')], i = l.indexOf(document.activeElement), n = l[Math.min(l.length - 1, Math.max(0, i + (e.key === 'ArrowDown' ? 1 : -1)))]; e.preventDefault(); if (n) n.focus(); }
});
