// Keyboard shortcuts: "?" lists them, and G then a letter jumps to a page. tests/keys.test.js checks them
/* ============================================================ KEYS (issue #674)
   A jump presses the menu's own button, so it goes where a click would, and only where the menu offers: no button, no jump.
   KEEP IN STEP with Sync's frontend/src/hooks/useKeyShortcuts.ts: G then a letter within 1.5 seconds, never while typing or with something on top, and a switch to turn single keys off */
// Kept in this browser only, and on unless switched off. It turns "/" off too (search.js)
const keysOn = () => localStorage.getItem('orbit-ns-keys') !== '0';
const KEY_GO = () => [['h', 'Home', '[data-view="brief"]'], ['m', 'My day', '[data-ask="My day"]'], ['c', 'Customers', '[data-view="customers"]'],
  ['t', 'your team', ME.home && `[data-team-go="${ME.home}"]:not([data-tt])`]]
  .map(([k, word, at]) => ({ k, word, el: at && document.querySelector(`.side ${at}`) })).filter((g) => g.el);
const KEY_TYPING = 'input, textarea, select, [contenteditable]:not([contenteditable="false"]), [role="textbox"], [role="combobox"], [role="listbox"], [role="menu"]';
const KEY_OVER = '[role="dialog"], #why, #mnbox, #raisewrap, #pmodal, #packview, #present, #paint, #peek, .openup:not([inert]), .look, .ph-open, .side details[open]';

/* ---------- the list ---------- */
let KEY_FROM = null;
function keysOpen(from = document.activeElement) {
  if (document.getElementById('keys')) return;
  KEY_FROM = from;
  const rows = [['?', 'Show keyboard shortcuts', 1], ['/', 'Go to the search bar', 1], ...KEY_GO().map((g) => [`G then ${g.k.toUpperCase()}`, `Go to ${g.word}`, 1]),
    ['Ctrl K (Cmd K)', 'Go to the search bar'], ['Space', 'A quick look at the customer on a row'], ['Esc', 'Close what is on top, or go back a step']];
  document.body.insertAdjacentHTML('beforeend', `<div id="keys"><div class="scrim" data-keyshut></div><div class="rmodal" role="dialog" aria-modal="true" aria-labelledby="keysh">
    <header><h2 class="display" id="keysh">Keyboard shortcuts</h2><button type="button" class="btn q sm" data-keyshut aria-label="Close">${ic('x')}</button></header>
    <input type="search" id="keyq" placeholder="Search shortcuts" aria-label="Search shortcuts" autocomplete="off">
    <ul>${rows.map(([k, w, one]) => `<li${one ? ' data-single' : ''}><span>${E(w)}</span><kbd>${E(k)}</kbd></li>`).join('')}</ul>
    <button type="button" class="btn q sm" role="switch" data-keyswitch aria-label="Single-key shortcuts"></button></div></div>`);
  keysSwitch(); document.getElementById('keyq').focus();
}
function keysSwitch() {
  const on = keysOn(), b = document.querySelector('#keys [data-keyswitch]'); b.setAttribute('aria-checked', on); b.textContent = `Single-key shortcuts: ${on ? 'On' : 'Off'}`;
  document.querySelectorAll('#keys [data-single]').forEach((li) => li.classList.toggle('off', !on));
}
// The menu has usually been drawn again since, or their menu was closed, so it falls back to the page
function keysShut() {
  const box = document.getElementById('keys'); if (!box) return; box.remove();
  if (KEY_FROM && KEY_FROM.isConnected && KEY_FROM !== document.body && KEY_FROM.getClientRects().length) KEY_FROM.focus();
  else { const m = document.querySelector('.main'); if (m) { m.tabIndex = -1; m.focus({ preventScroll: true }); } }
}
document.addEventListener('click', (e) => {
  const t = e.target;
  if (t.closest('[data-keys]')) { keysOpen(document.querySelector('.mebox summary')); return; }   // their menu has just closed
  if (t.closest('[data-keyshut]')) keysShut();
  else if (t.closest('[data-keyswitch]')) { localStorage.setItem('orbit-ns-keys', keysOn() ? '0' : '1'); keysSwitch(); }
});
document.addEventListener('input', (e) => {
  if (e.target.id !== 'keyq') return; const q = e.target.value.trim().toLowerCase();
  document.querySelectorAll('#keys li').forEach((li) => { li.hidden = !li.textContent.toLowerCase().includes(q); });
});

/* ---------- the keys ---------- */
let KEY_G = 0;
// Capture, so while the list is open Escape and Tab are its own and nothing behind it moves
document.addEventListener('keydown', (e) => {
  const box = document.getElementById('keys');
  if (box) {
    if (e.key === 'Escape') { e.preventDefault(); e.stopImmediatePropagation(); keysShut(); }
    else if (e.key === 'Tab') { const l = [...box.querySelectorAll('button, input')], at = l.indexOf(document.activeElement), to = e.shiftKey ? (at <= 0 ? l.length - 1 : -1) : at < 0 || at === l.length - 1 ? 0 : -1; if (to >= 0) { e.preventDefault(); l[to].focus(); } }
    else if ((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === 'k') { e.preventDefault(); e.stopImmediatePropagation(); }
    return;
  }
  if (e.key === 'Shift') return;   // on its way to "?"
  const pending = KEY_G && Date.now() - KEY_G <= 1500; KEY_G = 0;
  if (e.defaultPrevented || e.ctrlKey || e.metaKey || e.altKey || e.repeat || !S.in || !keysOn()) return;
  if (e.target.closest?.(KEY_TYPING) || S.set || WS.open || document.querySelector(KEY_OVER) || document.body.matches('.pr-open, .pack-open')) return;
  const key = e.key.toLowerCase(), go_ = pending && KEY_GO().find((g) => g.k === key);
  if (go_) go_.el.click(); else if (key === '?') keysOpen(); else if (key === 'g') KEY_G = Date.now(); else return;
  e.preventDefault();
}, true);
