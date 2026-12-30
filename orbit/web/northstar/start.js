// Starts ORBIT. Always loaded last: every other file has to be ready first
/* ============================================================ after render: animations + listeners */
// Runs after every draw(): starts the moving parts, such as numbers counting up, the rings and the charts
function after(quiet) {
  paintFollow(); setLight(); countUp(quiet); trailLoad(); drawFlows(); setTimeout(drawFlows, 700); // redraw once the reveal animation has settled
  ringFill(quiet);
  phAfter(); if (!PHONE.matches) document.getElementById('cq')?.focus({ preventScroll: true });
  if (S.view === 'news' && !S.cust && !S.set) { newsSeen(); document.querySelectorAll('.mdot, .memenu [data-news] b').forEach((x) => x.remove()); }
  // Home: the clock starts, and the search bar is ready to type in. Not on a phone, where that would open the keyboard over the page
  homeTick(); if (!PHONE.matches && document.getElementById('askin') && (!quiet || document.activeElement === document.body)) { focusAsk(); if (S.askt && S.askt !== S.ask) askDraw(askGuess(S.askt)); }
}
// Moving between pages is go(), in shared/motion.js
// Cases are raised one per problem, only from SAM Technical's customer panel or page (opened from its team page, Team actions, Customers or the search), and only by SAM Technical people
// Who sees the Raise buttons. The service checks it again when the case is saved (OrbitStore.cs), so hiding the button is only for tidiness
const techView = () => ME.team === 'Technical' && (S.view !== 'team' || S.team === 'tech');
const canRaise = () => (techView() || ME.home === 'cjt') && !ME.view && !!(ME.raw && ME.raw.raise);   // raise: false where ORBIT has no ServiceNow to raise them in
// What buttons say when the thing they'll do isn't built yet. When one is built, give it its own line in the click list below and delete it from here
const MSG = { samplecase: 'This is a made-up case, so there is nothing to open. A real one opens in ServiceNow.', reply: 'Opens the reply, with the case history already loaded.', key: 'Search for the customer and paste the new secret key. Connected customers stay out of sight.', addsrc: 'Pick a source, enter its keys, and its data appears everywhere it\'s useful.' };
// THE MAIN CLICK LIST. Buttons don't have their own code: they carry a label such as data-act="settings" or data-view="customers", and this finds it and acts.
// That's why buttons keep working after the page is redrawn. Order matters: the first match wins, so a button inside a clickable row has to be checked before the row.
// TO ADD A BUTTON: give it data-act="something" and add a line for it here. Things only one page uses have their own listener in that page's file
document.addEventListener('click', (e) => {
  const t = e.target;
  const th = t.closest('[data-theme-set]'); if (th) { const set = () => { themePref = th.dataset.themeSet; localStorage.setItem('orbit-ns-theme', themePref); applyTheme(); document.querySelectorAll('[data-theme-set]').forEach((b) => b.classList.toggle('on', b === th)); }; document.startViewTransition && !calm() ? shift(() => { set(); return 'theme'; }) : set(); return; }
  const wb = t.closest('[data-win]'); if (wb) { win(wb.dataset.win); return; }
  const ask = t.closest('[data-ask]'); if (ask) { openAsk(ask.dataset.ask); return; }
  const act = t.closest('[data-act]');
  // data-c on a button is the customer it's about, and data-k is the problem
  if (act) {
    const a = act.dataset.act;
    if (a === 'closeask') { closeAsk(); return; }
    if (a === 'out') { const gone = api({ op: 'logout' }); leave(''); if (OUTSIDE === 'samsync') api({ op: 'signout' }); if (OUTSIDE === 'microsoft') gone.then(() => (location.href = '/.auth/logout')); return; }   // in Azure, end their SAMSync or Microsoft sign-in here too
    if (a === 'gohome') { stepBack(); return; }
    if (a === 'back') { go(() => (S.cust = null)); return; }
    if (a === 'story') { go(() => (S.cust = act.dataset.c)); return; }
    if (a === 'settings') { go(() => { S.set = act.dataset.c; S.mode = null; S.tgt = null; S.logo = undefined; }); return; }
    if (a === 'setback') { closeSet(); return; }
    if (a === 'conn') { openConn(act.dataset.c); return; }
    if (a === 'connsave') { saveConn(); return; }
    if (a === 'custdel') { removeCust(act); return; }
    // Each of these saves only if its part changed, so this is one click but often only one save
    if (a === 'setsave') { saveLogo(); saveSvc(); saveAm(); saveAlign(); saveRules(); closeSet(); saved('Settings saved'); return; }
    // The dimmed background covers the menu: a click on a menu link there closes the panel and follows the link too
    if (a === 'peekclose') { const link = t.matches('.pscrim') && document.elementsFromPoint(e.clientX, e.clientY).map((x) => x.closest('.side button, .side a')).find(Boolean); closePeek(); if (link) link.click(); return; }
    if (a === 'raisefix') { e.stopPropagation(); openRaise(act.dataset.c, act.dataset.k); return; }
    if (a === 'raiseclose') { closeRaise(); return; }
    if (a === 'raiseprev') { showPreview(true); return; }
    if (a === 'raiseedit') { showPreview(false); return; }
    if (a === 'raisego') { doRaise(act.dataset.c, act.dataset.k); return; }
    if (a === 'setfind') { findSn(); return; }
    e.stopPropagation(); toast(MSG[a] || 'Prototype', 'hint'); return;
  }
  // data-tp, data-tf, data-tv and data-tmore: SAM Technical's platform (it starts the filter again, because the problems differ), filter, cards or table, and Show all
  const tp = t.closest('[data-tp]'); if (tp) { S.tp = tp.dataset.tp; S.tf = 'all'; S.tall = S.tnone = false; redrawTech(); return; }
  const tf = t.closest('[data-tf]'); if (tf) { if (tf.closest('.hp-book')) { S.tp = 'all'; S.tq = ''; const q = document.getElementById('tq'); if (q) q.value = ''; }   // the card counts everybody, so its numbers open everybody (#677)
    S.tf = S.tf === tf.dataset.tf ? 'all' : tf.dataset.tf; S.tall = S.tnone = false; redrawTech(); return; }
  const tv = t.closest('[data-tv]'); if (tv) { S.tv = tv.dataset.tv; redrawTech(); return; }
  const tm = t.closest('[data-tmore]'); if (tm) { S[tm.dataset.tmore === 'none' ? 'tnone' : 'tall'] = true; redrawTech(); return; }
  // data-peek opens SAM Technical's side panel. It has to come before data-open, which opens the full customer page
  const pk = t.closest('[data-peek]'); if (pk) { openPeek(pk.dataset.peek); return; }
  // A team in the menu, or one of the choices under it (data-tt). Its filters and search start again
  const tg = t.closest('[data-team-go]'); if (tg && !ME.areas.includes(tg.dataset.teamGo)) { toast('Your account can\'t see that team. Ask your ORBIT admin.', 'hint'); return; } if (tg) { go(() => { S.home = S.view === 'brief' && !S.cust && !!tg.closest('.canvas'); S.view = 'team'; S.tt = tg.dataset.tt || null; S.team = tg.dataset.teamGo; S.lf = null; S.lq = ''; S.lok = false; S.ep = null; S.cust = null; S.set = null; }); return; }
  // Moving to another page clears the searches and filters, so a page never opens already filtered
  const v = t.closest('[data-view]'); if (v) { go(() => { S.view = v.dataset.view; S.home = false; S.ask = null; S.askt = ''; S.cust = null; S.set = null; S.cp = v.dataset.cp || (v.dataset.view === 'customers' && custStart()) || null; S.cq = ''; S.call = false; S.srcv = null; S.sf = ''; S.sq = ''; }); return; }
  const o = t.closest('[data-open]'); if (o && o.dataset.c && find(o.dataset.c)) go(() => { S.cust = o.dataset.c; });
});
// Escape closes one thing at a time, whatever is on top first. Changing the order changes which one that is
document.addEventListener('keydown', (e) => {
  if (e.key === 'F11') { e.preventDefault(); win('fs'); return; }
  if (e.key === 'Escape' && document.getElementById('why')) { e.preventDefault(); whyShut(); return; }
  if (e.key === 'Escape' && document.getElementById('raisewrap')) { closeRaise(); return; }
  if (e.key === 'Escape' && document.getElementById('peek')) { closePeek(); return; }
  if (e.key === 'Escape' && isFS()) { win('fs-off'); return; }
  if (!S.in) return;
  // Nothing open on top: one step back, unless they're typing or something else is using the key
  const a = document.activeElement, on = '#pmodal, #packview, #present, #trailer, .side details[open]';
  if (e.key === 'Escape' && !e.defaultPrevented && !document.querySelector(on) && !(a && a.matches('input:not([type="checkbox"]), textarea, select') && a.value)) stepBack();
});
// The customers' health data
// SAMPLE: made by the scripts in the demo folder. A customer read through a real connection replaces their line here (linkTH in technical-health.js)
// Next to SAMSync, health comes only from real readings (HEALTH, laid on by linkTH), so the demo file isn't fetched and nothing says "Demo data."
if (BESIDE_SAMSYNC) TH = { customers: [], base: [] };
else fetch('../data/tech-health.json', { cache: 'no-store' }).then((r) => (r.ok ? r.json() : null)).then((j) => {
  if (!j || !j.customers) return; TH = j; TH.base = j.customers; if (j.demo) samplePast(j.customers);
  linkTH(); if (S.in && !busy()) quietDraw();
}).catch(() => {});
// Draw once straight away (a calm blank page while S.wait), then ask the service whether ORBIT has been set up yet.
// Next to SAMSync or Microsoft, the sign-in form only appears if they turn out not to be signed in already, so switching from SAMSync goes straight to the Briefing
draw();
// In Azure the page already says which sign-in ORBIT uses (PageBundle.cs adds it), so it checks whether they're signed in straight away: one request instead of two
const SIGNIN = document.querySelector('meta[name="orbit-signin"]')?.content || '';
if (SIGNIN === 'samsync' || SIGNIN === 'microsoft') { OUTSIDE = SIGNIN; S.gate = OUTSIDE; outsideEnter(); }
else api({ op: 'status' }).then((r) => { if (S.in) return; OUTSIDE = r.outside || ''; if (OUTSIDE) { S.gate = OUTSIDE; outsideEnter(); return; } S.wait = false; S.gate = r.ok && r.setup ? 'setup' : 'in'; S.gmsg = r.ok ? '' : r.error; draw(); setTimeout(gateFocus, 50); });
// Never stuck on the blank page: if the service hasn't answered in 8 seconds, show the sign-in form, which says what's wrong when they try
setTimeout(() => { if (S.wait && !S.in) { S.wait = false; draw(); } }, 8000);
