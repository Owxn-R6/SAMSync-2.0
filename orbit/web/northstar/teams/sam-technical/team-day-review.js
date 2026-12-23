// Team Day: ONLY FOR PICKING A VERSION (23 Dec 2026). Never merge this file. Once one is picked: delete this, its line in index.html, and the other two in TD_STORY, TD_JOKE and team-day-samsync.css
/* Three versions to switch between at the top of Team Day, each on the same slide where it has it. The made-up numbers aren't marked here, so the slides look as they will on the day.
   index.html?day=2 opens the second one as soon as somebody is signed in */
TD.clean = true;
const TD_PICKS = { 1: 'Side by side', 2: 'Two halves', 3: 'The journey' }, TD_ASKED = +(/[?&]day=([123])/.exec(location.search) || [])[1] || 0;
if (TD_ASKED) TD.v = TD_ASKED;
function tdVersion(v) { const k = (PR.deck[PR.i] || {}).k; TD.v = v; tdPick(TD.m); if ((PR.deck[PR.i] || {}).k !== k) PR.step = 0; prDraw(0); }
document.addEventListener('click', (e) => { const b = e.target.closest && e.target.closest('[data-tdv]'); if (b && PR.open && PR.day) tdVersion(+b.dataset.tdv); });
// The switch goes in as Team Day opens, and says which one is showing
new MutationObserver(() => {
  const top = document.querySelector('#present.td .pr-top'); if (!top) return;
  let s = top.querySelector('.td-vers'); if (!s) { s = document.createElement('div'); s.className = 'seg td-vers'; s.innerHTML = Object.entries(TD_PICKS).map(([v, t]) => `<button data-tdv="${v}" title="${t}">${v}.<span> ${t}</span></button>`).join(''); top.querySelector('.td-for').before(s); }
  const name = `Version ${TD.v}: ${TD_PICKS[TD.v]}${BESIDE_SAMSYNC || SAMFEED ? ', live numbers' : ''}`; if (document.title !== name) document.title = name; // so the browser tabs can be told apart
  s.querySelectorAll('button').forEach((b) => { const on = +b.dataset.tdv === TD.v; if (b.classList.contains('on') !== on) b.classList.toggle('on', on); });
}).observe(document.body, { childList: true, subtree: true });
if (TD_ASKED) { const t = setInterval(() => { if (S.in && TH && TH.customers.length) { clearInterval(t); setTimeout(() => openPresent('day'), 900); } }, 200); }
