/* "What is this?" beside a field's name (issue #678). helpTip(name, help) is the button and its words; click, tap, Enter or Space opens it, and Escape or going anywhere else closes it.
   Never put it inside a <label>: it becomes part of the field's name. Sync's and the admin console's version is components/HelpTip.tsx */
let helpTipNo = 0;
const helpTip = (name, help) => { const id = 'helptip' + ++helpTipNo; return `<span class="helptip"><button type="button" class="helptip-b" aria-label="${E('What is ' + name + '?')}" aria-expanded="false" aria-describedby="${id}">?</button><span class="helptip-t" id="${id}" role="tooltip" hidden>${E(help)}</span></span>`; };
function helpTipSet(b, open) {
  const t = b.nextElementSibling; b.setAttribute('aria-expanded', open); t.hidden = !open;
  if (!open) return;
  t.style.left = '0px'; const over = t.getBoundingClientRect().right - (document.documentElement.clientWidth - 8); if (over > 0) t.style.left = `${-over}px`;   // stays on the screen
}
const helpTipsOpen = () => [...document.querySelectorAll('.helptip-b[aria-expanded="true"]')];
document.addEventListener('click', (e) => {
  const b = e.target.closest('.helptip-b'), open = !!b && b.getAttribute('aria-expanded') !== 'true';
  if (!e.target.closest('.helptip-t')) helpTipsOpen().forEach((x) => helpTipSet(x, false));
  if (open) helpTipSet(b, true);
});
document.addEventListener('focusout', (e) => { const h = e.target.closest && e.target.closest('.helptip'); if (h && !h.contains(e.relatedTarget)) helpTipSet(h.querySelector('.helptip-b'), false); });
// On the window and capturing, so Escape closes only this and not the dialog or page behind it
window.addEventListener('keydown', (e) => { if (e.key !== 'Escape') return; const l = helpTipsOpen(); if (!l.length) return; e.preventDefault(); e.stopImmediatePropagation(); l.forEach((b) => helpTipSet(b, false)); }, true);
