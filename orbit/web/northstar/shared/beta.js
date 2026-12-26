// BETA on everything Engagement (Rob, 25 Dec 2026), because how it's worked out isn't settled yet
// One place for all of it: menus, page titles, columns, cards, slides and packs. When Engagement is ready, take this file, 30-beta.css and beta.test.js out and every mark goes
const BETA_ON = /^(?:open )?(?:[\w ]+ )?engagement(?: score| pack| today)?(?: →)?$/i, BETA_SAY = "Engagement is still being worked out, so don't rely on it yet";
const isBeta = (text) => { const t = text.trim(); return t.length < 40 && BETA_ON.test(t); };
// Puts the mark after each piece of text that names it. Never twice, and never where there's no room for one: a list to pick from, a drawing, or words only a screen reader sees
function betaMark(at) {
  const walk = document.createTreeWalker(at, NodeFilter.SHOW_TEXT), found = [];
  while (walk.nextNode()) if (isBeta(walk.currentNode.data)) found.push(walk.currentNode);
  found.forEach((t) => { const p = t.parentElement; if (!p || p.closest('script,style,svg,option,textarea,.vh,.beta') || p.querySelector(':scope > .beta')) return;
    const b = document.createElement('span'); b.className = 'beta'; b.textContent = 'BETA'; b.title = BETA_SAY; t.after(' ', b); });
}
// Pages are drawn again all the time, so each new piece is looked at as it arrives
new MutationObserver((list) => { for (const m of list) for (const n of m.addedNodes) if (n.nodeType === 1) betaMark(n); else if (n.nodeType === 3 && n.parentElement) betaMark(n.parentElement); }).observe(document.body, { childList: true, subtree: true });
betaMark(document.body);
