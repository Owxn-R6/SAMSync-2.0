// Starts ORBIT. Always loaded last: every other file has to be ready first
/* ============================================================ after render: animations + listeners */
// Runs after every draw(): starts the moving parts, such as numbers counting up, the rings and the charts
function after() {
  runway(); countUp(); drawFlows(); setTimeout(drawFlows, 700); // redraw once the reveal animation has settled
  document.querySelectorAll('.ring .fg').forEach((c) => requestAnimationFrame(() => setTimeout(() => (c.style.strokeDashoffset = c.dataset.off), 60)));
  document.getElementById('cq')?.focus({ preventScroll: true });
}
// every move between sections goes through go(): a smooth View Transition where supported
// Use go() to move to a different page, and draw() to refresh the one you're on. E.g. go(() => { S.view = 'customers'; })
function go(change) {
  const run = () => { closePeek(); change(); draw(); const m = document.querySelector('.main'); if (m) m.scrollTop = 0; };
  if (document.startViewTransition && !document.hidden && !matchMedia('(prefers-reduced-motion: reduce)').matches) document.startViewTransition(run); else run();
}
// Cases are raised one per problem, only from SAM Technical's customer panel or page (opened from its team page, Team actions, Customers or the search), and only by SAM Technical people
// Who sees the Raise buttons. The service checks it again when the case is saved (OrbitStore.cs), so hiding the button is only for tidiness
const techView = () => ME.team === 'Technical' && (S.view !== 'team' || S.team === 'tech');
const canRaise = () => techView() && !ME.view;
// What buttons say when the thing they'll do isn't built yet. When one is built, give it its own line in the click list below and delete it from here
const MSG = { samsync: 'Will open this project in SAMSync once it is connected.', reply: 'Opens the reply, with the case history already loaded.', raise: 'Opens a ServiceNow case, already filled in from what ORBIT knows.', elp: 'Reads the latest licence position and opens the ELP PDF.', tell: 'Sends James Holt a summary with the shortfall and the ELP attached.', pack: 'Builds the renewal pack from every source: health, licences, cases and savings.', key: 'Search for the customer and paste the new secret key. Connected customers stay out of sight.', addsrc: 'Pick a source, enter its keys, and its data appears everywhere it\'s useful.' };
// THE MAIN CLICK LIST. Buttons don't have their own code: they carry a label such as data-act="settings" or data-view="customers", and this finds it and acts.
// That's why buttons keep working after the page is redrawn. Order matters: the first match wins, so a button inside a clickable row has to be checked before the row.
// TO ADD A BUTTON: give it data-act="something" and add a line for it here. Things only one page uses have their own listener in that page's file
document.addEventListener('click', (e) => {
  const t = e.target;
  const th = t.closest('[data-theme-set]'); if (th) { const set = () => { themePref = th.dataset.themeSet; localStorage.setItem('orbit-ns-theme', themePref); applyTheme(); document.querySelectorAll('[data-theme-set]').forEach((b) => b.classList.toggle('on', b === th)); }; document.startViewTransition ? document.startViewTransition(set) : set(); return; }
  const wb = t.closest('[data-win]'); if (wb) { win(wb.dataset.win); return; }
  const ask = t.closest('[data-ask]'); if (ask) { openAsk(ask.dataset.ask); return; }
  let act = t.closest('[data-act]');
  if (act && act.dataset.act === 'closeask' && t.closest('[data-stop]')) act = null; // clicks inside the Ask box fall through to rows
  // data-c on a button is the customer it's about, and data-k is the problem
  if (act) {
    const a = act.dataset.act;
    if (a === 'closeask') { closeAsk(); return; }
    if (a === 'out') { const gone = api({ op: 'logout' }); leave(''); if (OUTSIDE === 'samsync') api({ op: 'signout' }); if (OUTSIDE === 'microsoft') gone.then(() => (location.href = '/.auth/logout')); return; }   // in Azure, end their SAMSync or Microsoft sign-in here too
    if (a === 'back') { go(() => (S.cust = null)); return; }
    if (a === 'story') { go(() => (S.cust = act.dataset.c)); return; }
    if (a === 'settings') { go(() => { S.set = act.dataset.c; S.mode = null; S.tgt = null; S.logo = undefined; }); return; }
    if (a === 'setback') { closeSet(); return; }
    if (a === 'conn') { openConn(act.dataset.c); return; }
    if (a === 'connsave') { saveConn(); return; }
    if (a === 'custdel') { removeCust(act); return; }
    // Each of these saves only if its part changed, so this is one click but often only one save
    if (a === 'setsave') { saveLogo(); saveSvc(); saveAm(); saveAlign(); saveRules(); closeSet(); saved('Settings saved'); return; }
    if (a === 'peekclose') { closePeek(); return; }
    if (a === 'raisefix') { e.stopPropagation(); openRaise(act.dataset.c, act.dataset.k); return; }
    if (a === 'raiseclose') { closeRaise(); return; }
    if (a === 'raiseprev') { showPreview(true); return; }
    if (a === 'raiseedit') { showPreview(false); return; }
    if (a === 'raisego') { doRaise(act.dataset.c, act.dataset.k); return; }
    if (a === 'settest') { runTest(); return; }
    if (a === 'setfind') { findSn(); return; }
    if (a === 'setsecret') { const w = act.closest('.secret'); setTimeout(() => document.getElementById('as')?.focus()); w.outerHTML = '<input id="as" type="password" autocomplete="off" placeholder="Paste the new secret: the old one is replaced on save">'; return; }
    e.stopPropagation(); toast(MSG[a] || 'Prototype'); return;
  }
  // data-tf, data-tv and data-tfold: SAM Technical's filter, list or table, and the healthy customers' fold
  const tf = t.closest('[data-tf]'); if (tf) { S.tf = S.tf === tf.dataset.tf ? 'all' : tf.dataset.tf; redrawTech(); return; }
  const tv = t.closest('[data-tv]'); if (tv) { S.tv = tv.dataset.tv; redrawTech(); return; }
  if (t.closest('[data-tfold]')) { S.tok = !S.tok; redrawTech(); return; }
  // data-peek opens SAM Technical's side panel. It has to come before data-open, which opens the full customer page
  const pk = t.closest('[data-peek]'); if (pk) { openPeek(pk.dataset.peek); return; }
  // A team in the menu, or one of the choices under it (data-tt). Its filters and search start again
  const tg = t.closest('[data-team-go]'); if (tg && !ME.areas.includes(tg.dataset.teamGo)) { toast('Your account can\'t see that team. Ask your ORBIT admin.'); return; } if (tg) { go(() => { S.view = 'team'; S.tt = tg.dataset.tt || null; S.team = tg.dataset.teamGo; S.lf = null; S.lq = ''; S.lok = false; S.ep = null; S.cust = null; S.set = null; }); return; }
  // Moving to another page clears the searches and filters, so a page never opens already filtered
  const v = t.closest('[data-view]'); if (v) { if (v.dataset.view === 'sources') loadConns().then(showConns); go(() => { S.view = v.dataset.view; S.at = null; S.cust = null; S.set = null; S.cp = null; S.cq = ''; S.srcv = null; S.sf = ''; S.sq = ''; }); return; }
  const o = t.closest('[data-open]'); if (o && o.dataset.c && find(o.dataset.c)) { const wasAsk = !!document.getElementById('askwrap'); if (wasAsk) closeAsk(); go(() => (S.cust = o.dataset.c)); }
});
// Escape closes one thing at a time, whatever is on top first. Changing the order changes which one that is
document.addEventListener('keydown', (e) => {
  if (e.key === 'F11') { e.preventDefault(); win('fs'); return; }
  if (e.key === 'Escape' && document.getElementById('raisewrap')) { closeRaise(); return; }
  if (e.key === 'Escape' && document.getElementById('peek') && !document.getElementById('askwrap')) { closePeek(); return; }
  if (e.key === 'Escape' && isFS() && !document.getElementById('askwrap')) { win('fs-off'); return; }
  if (!S.in) return;
  if (e.key === 'Escape' && document.getElementById('askwrap')) closeAsk();
});
// The customers' health data
// SAMPLE: made by the scripts in the demo folder. A customer read through a real connection replaces their line here (linkTH in technical-health.js)
fetch('../data/tech-health.json', { cache: 'no-store' }).then((r) => (r.ok ? r.json() : null)).then((j) => {
  if (!j || !j.customers) return; TH = j; TH.base = j.customers;
  linkTH(); if (S.in && !busy()) draw();
}).catch(() => {});
// Draw once straight away, so there's never a blank window, then ask the service whether ORBIT has been set up yet
draw();
api({ op: 'status' }).then((r) => { if (S.in) return; OUTSIDE = r.outside || ''; if (OUTSIDE) { S.gate = OUTSIDE; draw(); outsideEnter(); return; } S.gate = r.ok && r.setup ? 'setup' : 'in'; S.gmsg = r.ok ? '' : r.error; draw(); setTimeout(gateFocus, 50); });
