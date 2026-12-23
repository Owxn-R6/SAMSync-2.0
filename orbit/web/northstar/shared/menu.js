// What is on screen (S), drawing the page, and the menu down the left
/* ============================================================ state + render */
// S is everything about what's on screen. Change it, then draw(), and the page matches. It's forgotten when ORBIT closes; anything worth keeping goes through keep() in saving.js
//   Where you are:  in signed in · home the team page was opened from Home, so it has a way back · view which page · team which team's page · cust the open customer · set the customer whose settings are open ('__new' = adding one) · mode 'conn' = their connections
//   Sign-in:        gate in, setup or change · gmsg its message
//   Customers:      cq search · cp the door you're in (custPlace in pages/customers.js) · cs column sorted by · call everybody is showing, not just who to look at first
//   SAM Technical:  tp the Flexera platform · tf filter · tv list or table · tq search · tok healthy ones unfolded · tall all of them showing · tnone all of those with no score showing · pm only my projects · dok DUJs unfolded
//   Under a team:   tt the choice in its drop-down (every-team/team-menu.js) · lf filter · lq search · lok green ones unfolded · ep the Engagement platform · tw which of its three lists is showing (teamView in every-team/team-page.js)
//   Team actions:   at whose list · mine only mine · more lists opened in full
//   Sources:        srcv which door · sf filter · sq search · plats, found, sc the form being filled in · tgt, logo unsaved settings
//   A customer:     cv what's open on their page (custView in pages/customer/customer-page.js) · others whose other contacts are opened
//   Others:         ask, askAll what's typed in the Ask box, and whether all of its list is showing · ppl, pplErr the people list
// wait: ORBIT hasn't heard yet whether they're already signed in (from SAMSync, say), so it shows a calm blank page rather than flashing the sign-in form
const S = { in: false, view: 'brief', cust: null, ask: null, wait: true };
const root = document.getElementById('root');
// Draws the whole page again from S. Simple and always right, but anything half typed is lost, so typing only ever redraws its own list (redrawCust, redrawTech, redrawSrc)
// quiet: ORBIT is refreshing itself, so nothing on the page should move (quietDraw in saving.js)
function draw(quiet) {
  const was = menuWas();
  root.innerHTML = S.in ? shell() : signin();
  closeLook(true); liveDraw();
  if (!S.in) return;
  if (quiet) root.firstElementChild.classList.add('still');
  menuNow(was); after(quiet);
}
// Messages such as "Settings saved" are toast(), in shared/live-pill.js

// The logo at the top of the menu. Next to SAMSync it opens a list of the two platforms that share this sign-in: ORBIT (here) and SAMSync, each with its own logo.
// Admins also get the admin console at the bottom (ME.console is only filled in for them). A <details> opens and closes itself, so nothing about it is kept in S.
// KEEP IN STEP with SAMSync's frontend/src/components/PlatformSwitcher.tsx
function platSwitch() {
  if (!ME.samsync) return `<div class="logo">${wm()}</div>`;
  return `<details class="plat-switch"><summary class="logo" title="Switch between ORBIT and SAMSync" aria-label="ORBIT. Switch platform">${wm()}<span class="plat-chev" aria-hidden="true">${ic('chev')}</span></summary>
    <div class="plat-menu" role="menu" aria-label="Platforms"><div class="plat-menu-label">Your platforms</div>
      <span class="plat-item here" role="menuitem" aria-current="page"><span class="plat-logo orbit" aria-hidden="true"><img src="../orbit-mark.png" alt=""></span><span class="plat-text"><b>ORBIT</b><small>You're here</small></span><span class="plat-tick" aria-hidden="true">&#10003;</span></span>
      <a class="plat-item" role="menuitem" href="${E(ME.samsync)}"><img class="plat-logo" src="../platform-samsync.svg" alt=""><span class="plat-text"><b>SAMSync</b><small>Accounts, consultancy and cases</small></span></a>${ME.console ? `
      <div class="plat-menu-sep" role="separator"></div><a class="plat-item" role="menuitem" href="${E(ME.console)}" target="_blank" rel="noopener noreferrer"><span class="plat-logo admin" aria-hidden="true">${ic('shield')}</span><span class="plat-text"><b>Admin console</b><small>People, connections and settings</small></span></a>` : ''}</div></details>`;
}
// Clicking anywhere else, or pressing Escape, closes the platform list
document.addEventListener('click', (e) => { document.querySelectorAll('details.plat-switch[open]').forEach((d) => { if (!d.contains(e.target)) d.open = false; }); });
document.addEventListener('keydown', (e) => { if (e.key === 'Escape') document.querySelectorAll('details.plat-switch[open]').forEach((d) => { d.open = false; d.querySelector('summary').focus(); }); });

const myTeam = () => (ME.home ? teamOf(ME.home).n : 'No team yet');
// The menu and the page beside it. TO ADD A PAGE: write a function that returns its HTML in a file in pages, list the file in index.html,
// add a nav(...) line below, and add the function's name to the list at the end of this function (the name has to match the first word given to nav)
function shell() {
  // Next to SAMSync the Admin group only has Team colours: people are managed in the admin console both share, and customers come from SAMSync
  // nav: [the page's function name, icon, words, the number on the right if there is one]
  const nav = (v, icon, label, badge) => `<button class="nav ${S.view === v ? 'on' : ''}" data-view="${v}">${ic(icon)}${label}${badge ? `<b>${badge}</b>` : ''}</button>`;
  return `<div class="shell"><aside class="side">
      ${platSwitch()}
      ${nav('brief', 'home', 'Home')}${nav('customers', 'users', 'Customers')}${nav('work', 'work', 'Team actions', ME.home ? teamTodo(ME.home) : 0)}${nav('platform', 'spark', 'How ORBIT works')}
      <div class="grp">Teams</div>${seen().map(teamNav).join('')}
      ${ME.admin || canPaint() ? `<div class="grp">Admin</div>${adminPages() ? nav('people', 'shield', 'People & access') : ''}${ME.admin ? nav('sources', 'plug', 'Sources') : ''}${canPaint() ? paintNav() : ''}` : ''}
      <div class="foot">${IN_APP ? `<div class="winbtns"><button data-win="min" title="Minimise">${ic('min')}</button><button data-win="max" title="Maximise / restore">${ic('max')}</button><button data-win="fs" title="${isFS() ? 'Leave full screen (Esc)' : 'Full screen (F11)'}">${ic(isFS() ? 'fsout' : 'fs')}</button><button class="x" data-win="close" title="Quit ORBIT">${ic('x')}</button></div>` : ''}<div class="theme">${[['light', 'Light'], ['dark', 'Dark'], ['system', 'Auto']].map(([k, l]) => `<button data-theme-set="${k}" class="${themePref === k ? 'on' : ''}" title="${k === 'system' ? 'Match Windows' : l}">${l}</button>`).join('')}${lightBtn()}</div>
        <div class="me"><button class="meb" data-pp="mypass" title="${OUTSIDE === 'microsoft' ? E(ME.name) : 'Change your password'}"><span class="av">${E(initials(ME.name))}</span><span><b>${E(ME.name)}</b><small>${myTeam()}${ME.view ? ' &middot; view only' : ''}</small></span></button><button data-act="out" title="Sign out">${ic('out')}</button></div></div>
    </aside><main class="main"><div class="canvas ${S.view === 'brief' && !S.cust && !S.set ? '' : 'busy'}"><div class="page">${S.home && !S.cust && !S.set ? '<button class="back" data-act="gohome">‹ Home</button>' : ''}${S.set ? (S.mode === 'conn' ? connections() : settings()) : S.cust ? story() : { brief, customers, work, sources, people, platform, team }[S.view]()}</div></div></main></div>`;
}
