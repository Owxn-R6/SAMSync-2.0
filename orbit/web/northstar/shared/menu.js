// What is on screen (S), drawing the page, and the menu down the left
/* ============================================================ state + render */
// S is everything about what's on screen. Change it, then draw(), and the page matches. It's forgotten when ORBIT closes; anything worth keeping goes through keep() in saving.js
//   Where you are:  in signed in · home the team page was opened from Home, so it has a way back · view which page · team which team's page · cust the open customer · set the customer whose settings are open ('__new' = adding one) · mode 'conn' = their connections
//   Sign-in:        gate in, setup or change · gmsg its message
//   Customers:      cq search · cp the filter you're on (custPlace in pages/customers.js) · call everybody is showing, not just the first cards
//   SAM Technical:  tp the Flexera platform · tf filter · tv list or table · tq search · tok healthy ones unfolded · tall all of them showing · tnone all of those with no score showing · pm only my projects · dok DUJs unfolded
//   Under a team:   tt which of its pages (every-team/team-menu.js) · lf filter · lq search · lok green ones unfolded · ep the Engagement platform · tw which of its three lists is showing (teamView in every-team/team-page.js)
//   Team actions:   mine only mine · more lists opened in full
//   Sources:        srcv which door · sf filter · sq search · plats, found, sc the form being filled in · tgt, logo unsaved settings
//   A customer:     cv what's open on their page (custView in pages/customer/customer-page.js) · others whose other contacts are opened
//   Others:         askt what's typed in the search bar on Home, ask the question it's answering, askAll whether all of its list is showing · ppl, pplErr the people list
// wait: ORBIT hasn't heard yet whether they're already signed in (from SAMSync, say), so it shows a calm blank page rather than flashing the sign-in form
const S = { in: false, view: 'brief', cust: null, ask: null, wait: true };
const root = document.getElementById('root');
// Draws the whole page again from S. Simple and always right, but anything half typed is lost, so typing only ever redraws its own list (redrawCust, redrawTech, redrawSrc)
// quiet: ORBIT is refreshing itself, so nothing on the page should move (quietDraw in saving.js)
function draw(quiet) {
  const was = menuWas();
  root.innerHTML = S.in ? shell() : signin();
  closeLook(true); liveDraw();
  if (!S.in) { setLight(); return; }
  if (quiet) root.firstElementChild.classList.add('still');
  menuNow(was); after(quiet);
}
// Messages such as "Settings saved" are toast(), in shared/live-pill.js

// The logo at the top of the menu. Next to SAMSync it opens a list of the two platforms that share this sign-in: ORBIT (here) and SAMSync, each with its own logo.
// Admins also get the admin console at the bottom (ME.console is only filled in for them). A <details> opens and closes itself, so nothing about it is kept in S.
// KEEP IN STEP with SAMSync's frontend/src/components/PlatformSwitcher.tsx
function platSwitch() {
  if (!ME.samsync) return `<div class="logo">${wmLive()}</div>`;
  return `<details class="plat-switch"><summary class="logo" title="Switch between ORBIT and Sync" aria-label="ORBIT. Switch platform">${wmLive()}<span class="plat-chev" aria-hidden="true">${ic('chev')}</span></summary>
    <div class="plat-menu" role="menu" aria-label="Platforms"><div class="plat-menu-label">Your platforms</div>
      <span class="plat-item here" role="menuitem" aria-current="page"><span class="plat-logo orbit" aria-hidden="true"><img src="../orbit-mark.png" alt=""></span><span class="plat-text"><b>ORBIT</b><small>You're here</small></span><span class="plat-tick" aria-hidden="true">&#10003;</span></span>
      <a class="plat-item" role="menuitem" href="${E(ME.samsync)}"><img class="plat-logo" src="../platform-samsync.svg" alt=""><span class="plat-text"><b>Sync</b><small>Accounts, consultancy and cases</small></span></a>${ME.console ? `
      <div class="plat-menu-sep" role="separator"></div><a class="plat-item" role="menuitem" href="${E(ME.console)}" target="_blank" rel="noopener noreferrer"><span class="plat-logo admin" aria-hidden="true">${ic('shield')}</span><span class="plat-text"><b>Admin console</b><small>People, connections and settings</small></span></a>` : ''}</div></details>`;
}
// Clicking anywhere else, or pressing Escape, closes the platform list and your own. So does choosing something in yours, apart from Light and Dark
document.addEventListener('click', (e) => { document.querySelectorAll('.side details[open]').forEach((d) => { if (!d.contains(e.target) || e.target.closest('.memenu .nav')) d.open = false; }); });
document.addEventListener('keydown', (e) => { if (e.key === 'Escape') document.querySelectorAll('.side details[open]').forEach((d) => { d.open = false; d.querySelector('summary').focus(); }); });

const myTeam = () => (ME.home ? teamOf(ME.home).n : 'No team yet');
// The menu and the page beside it. TO ADD A PAGE: write a function that returns its HTML in a file in pages, list the file in index.html,
// add a nav(...) line below, and add the function's name to the list at the end of this function (the name has to match the first word given to nav)
// nav: [the page's function name, icon, words, what goes on the right if anything]
const nav = (v, icon, label, more = '') => `<button class="nav ${S.view === v && !PAINT ? 'on' : ''}" data-view="${v}">${ic(icon)}${label}${more}</button>`;
function shell() {
  const hot = hotCust().length;
  return `<div class="shell"><aside class="side" id="menu">
      ${platSwitch()}
      ${nav('brief', 'home', 'Home')}${nav('customers', 'users', 'Customers', hot ? `<b class="nhot" title="${plural(hot, 'HOT customer')}">${FLAME}${hot}</b>` : '')}${nav('platform', 'spark', 'How ORBIT works')}${nav('scoring', 'gauge', 'How scores work')}
      <div class="grp">Teams</div>${seen().map(teamNav).join('')}
      <div class="foot">${IN_APP ? `<div class="winbtns"><button data-win="min" title="Minimise">${ic('min')}</button><button data-win="max" title="Maximise / restore">${ic('max')}</button><button data-win="fs" title="${isFS() ? 'Leave full screen (Esc)' : 'Full screen (F11)'}">${ic(isFS() ? 'fsout' : 'fs')}</button><button class="x" data-win="close" title="Quit ORBIT">${ic('x')}</button></div>` : ''}
        ${ME.admin && ME.areas.includes('tech') ? `<div class="adm"><small>Admin</small><button data-present="day" title="How the team has done over the last 3 to 12 months, for Asset Intelligence Team Days">${ic('play')}Presentation</button></div>` : ''}${meBox()}</div>
    </aside><main class="main"><div class="canvas ${S.view === 'brief' && !S.cust && !S.set ? '' : 'busy'}">${phPages()}<div class="page">${S.home && !S.cust && !S.set ? '<button class="back" data-act="gohome">‹ Home</button>' : ''}${S.set ? (S.mode === 'conn' ? connections() : settings()) : S.cust ? story() : { brief, customers, sources, people, platform, scoring, team }[S.view]()}</div></div></main>${phBar()}</div>`;
}
// Your name at the bottom. It opens everything that's about you or for admins, so the menu itself only has places to go. A <details>, like the logo's list
// Next to SAMSync admins only have Sources and Team colours here: people are managed in the admin console both share, and customers come from SAMSync
function meBox() {
  const fresh = NEWS.filter(newsNew).length;
  return `<div class="me"><details class="mebox"><summary class="meb" title="Your settings"><span class="av">${E(initials(ME.name))}${fresh ? '<i class="mdot"></i>' : ''}</span><span><b>${E(ME.name)}</b><small>${myTeam()}${ME.view ? ' &middot; view only' : ''}</small></span></summary>
      <div class="memenu"><div class="theme">${[['light', 'Light'], ['dark', 'Dark'], ['system', 'Auto']].map(([k, l]) => `<button data-theme-set="${k}" class="${themePref === k ? 'on' : ''}" title="${k === 'system' ? 'Match Windows' : l}">${l}</button>`).join('')}${lightBtn()}</div>
        <button class="nav" data-news="all">${ic('bulb')}What's new${fresh ? `<b>${fresh}</b>` : ''}</button>${adminPages() ? nav('people', 'shield', 'People & access') : ''}${ME.admin ? nav('sources', 'plug', 'Sources') : ''}${canPaint() ? paintNav() : ''}${OUTSIDE === 'microsoft' ? '' : `<button class="nav" data-pp="mypass">${ic('gear')}Change your password</button>`}</div></details>
    <button data-act="out" title="Sign out">${ic('out')}</button></div>`;
}
