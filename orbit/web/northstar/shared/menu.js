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
//   Menu:           teamsOpen the Other teams group is open · rail the narrow menu is widened · cpick the Customers filter you chose yourself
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
      <a class="plat-item" role="menuitem" href="${E(ME.samsync)}"><img class="plat-logo" src="../platform-samsync.svg" alt=""><span class="plat-text"><b>Sync</b><small>Customers, consultancy and cases</small></span></a>${ME.console ? `
      <div class="plat-menu-sep" role="separator"></div><a class="plat-item" role="menuitem" href="${E(ME.console)}" target="_blank" rel="noopener noreferrer"><span class="plat-logo admin" aria-hidden="true">${ic('shield')}</span><span class="plat-text"><b>Admin console</b><small>People, connections and settings</small></span></a>` : ''}</div></details>`;
}
// Clicking anywhere else, or pressing Escape, closes the platform list and your own. So does choosing something in yours, apart from Light and Dark
document.addEventListener('click', (e) => { document.querySelectorAll('.side details[open]').forEach((d) => { if (!d.contains(e.target) || e.target.closest('.memenu .nav')) d.open = false; }); });
document.addEventListener('keydown', (e) => { if (e.key === 'Escape') document.querySelectorAll('.side details[open]').forEach((d) => { d.open = false; d.querySelector('summary').focus(); }); });

const myTeam = () => (ME.home ? teamOf(ME.home).n : 'No team yet');
// The menu and the page beside it. TO ADD A PAGE: write a function that returns its HTML in a file in pages, list the file in index.html,
// add a nav(...) line below, and add the function's name to the list at the end of this function (the name has to match the first word given to nav)
// nav: [the page's function name, icon, words, what goes on the right if anything]
// Help is one page with three tabs. Each keeps its own view and address, so old links and the search bar still open the right one
const HELP = [['platform', 'How ORBIT works'], ['scoring', 'How scores work'], ['news', "What's new"]];
const isHelp = (v) => HELP.some(([k]) => k === v);
// My day is an answer on Home, so it's lit by what was asked
const isMyDayAsk = (q) => /^my day$/i.test(q || '');
const isMyDay = () => S.view === 'brief' && !S.cust && !S.set && isMyDayAsk(S.ask);
const navOn = (v) => !PAINT && (v === 'brief' ? S.view === v && !isMyDay() : v === 'platform' ? isHelp(S.view) : S.view === v);
// A line in the menu. The words are in .lbl so the narrow icon rail can hide them from sight and keep them for screen readers
const item = (on, attrs, icon, label, more = '') => `<button class="nav ${on ? 'on' : ''}" ${attrs} title="${label}"${on ? ' aria-current="page"' : ''}>${ic(icon)}<span class="lbl">${label}</span>${more}</button>`;
const nav = (v, icon, label, more = '') => item(navOn(v), `data-view="${v}"`, icon, label, more);
// Your home team first, open. The other teams fold into one group, closed until you want them (open if you're on one, or you have no home team)
function teamMenu() {
  const all = seen(), home = all.find((T) => T.k === ME.home), others = all.filter((T) => T !== home);
  if (all.length < 2) return all.map((T) => teamNav(T, T === home)).join('');
  const open = (S.view === 'team' && others.some((T) => T.k === S.team)) || (S.teamsOpen ?? !home);
  return `${home ? teamNav(home, true) : ''}<button class="grp" data-teamgrp aria-expanded="${open}" title="${home ? 'Other teams' : 'Teams'}"><span class="lbl">${home ? 'Other teams' : 'Teams'}</span><span class="chev" aria-hidden="true">›</span></button>${others.map((T) => teamNav(T, false, !open)).join('')}`;
}
const helpTabs = () => `<nav class="seg reveal" aria-label="Help">${HELP.map(([k, l]) => `<button class="${S.view === k ? 'on' : ''}" data-view="${k}"${S.view === k ? ' aria-current="page"' : ''}>${l}</button>`).join('')}</nav>`;
function shell() {
  const hot = hotCust().length;
  return `<div class="shell ${S.rail ? 'wide' : ''}"><nav class="side" id="menu" aria-label="Main">
      <button class="railbtn" data-rail aria-expanded="${!!S.rail}" aria-label="Show the whole menu" title="Show or hide the menu">${ic('chev')}</button>
      ${platSwitch()}
      <button class="nav find" data-ask="" title="Search (Ctrl K)">${ic('search')}<span class="lbl">Search</span><kbd>Ctrl K</kbd></button>
      ${nav('brief', 'home', 'Home')}${item(isMyDay(), 'data-ask="My day"', 'spark', 'My day')}${nav('customers', 'users', 'Customers', hot ? `<b class="nhot" title="${plural(hot, 'HOT customer')}">${FLAME}${hot}</b>` : '')}
      ${teamMenu()}
      ${nav('platform', 'bulb', 'Help')}
      <div class="foot">${IN_APP ? `<div class="winbtns"><button data-win="min" title="Minimise">${ic('min')}</button><button data-win="max" title="Maximise / restore">${ic('max')}</button><button data-win="fs" title="${isFS() ? 'Leave full screen (Esc)' : 'Full screen (F11)'}">${ic(isFS() ? 'fsout' : 'fs')}</button><button class="x" data-win="close" title="Quit ORBIT">${ic('x')}</button></div>` : ''}
        ${meBox()}</div>
    </nav><main class="main"><div class="canvas ${S.view === 'brief' && !S.cust && !S.set ? '' : 'busy'}">${phPages()}<div class="page">${S.home && !S.cust && !S.set ? '<button class="back" data-act="gohome">‹ Home</button>' : ''}${S.set ? (S.mode === 'conn' ? connections() : settings()) : S.cust ? story() : (isHelp(S.view) ? helpTabs() : '') + { brief, customers, sources, people, platform, scoring, news, team }[S.view]()}</div></div></main>${phBar()}</div>`;
}
// The Other teams group opens and closes where it is, and the narrow menu widens, without drawing the page again
document.addEventListener('click', (e) => {
  const g = e.target.closest('[data-teamgrp]');
  if (g) { S.teamsOpen = g.getAttribute('aria-expanded') !== 'true'; g.setAttribute('aria-expanded', S.teamsOpen); document.querySelectorAll('.side [data-grpteam]').forEach((x) => { x.hidden = !S.teamsOpen; }); dispatchEvent(new Event('resize')); return; }
  // In the narrow rail, the platform list and your own have no room, so opening either widens the menu first
  const r = e.target.closest('[data-rail]'), sum = !S.rail && e.target.closest('.side summary') && matchMedia('(min-width: 761px) and (max-width: 899px)').matches; if (!r && !sum) return;
  S.rail = r ? !S.rail : true; document.querySelector('.shell').classList.toggle('wide', S.rail); document.querySelector('[data-rail]').setAttribute('aria-expanded', S.rail); dispatchEvent(new Event('resize'));
});
// Your name at the bottom. It opens everything that's about you or for admins, so the menu itself only has places to go. A <details>, like the logo's list
// Next to SAMSync admins only have Sources and Team colours here: people are managed in the admin console both share, and customers come from SAMSync
function meBox() {
  const fresh = NEWS.filter(newsNew).length;
  return `<div class="me"><details class="mebox"><summary class="meb" title="Your settings"><span class="av">${E(initials(ME.name))}${fresh ? '<i class="mdot"></i>' : ''}</span><span><b>${E(ME.name)}</b><small>${myTeam()}${ME.view ? ' &middot; view only' : ''}</small></span></summary>
      <div class="memenu"><div class="theme">${[['light', 'Light'], ['dark', 'Dark'], ['system', 'Auto']].map(([k, l]) => `<button data-theme-set="${k}" class="${themePref === k ? 'on' : ''}" title="${k === 'system' ? 'Match Windows' : l}">${l}</button>`).join('')}${lightBtn()}</div>
        <button class="nav" data-keys>${ic('search')}Keyboard shortcuts</button><button class="nav" data-news="all">${ic('bulb')}What's new${fresh ? `<b>${fresh}</b>` : ''}</button>${OUTSIDE === 'microsoft' ? '' : `<button class="nav" data-pp="mypass">${ic('gear')}Change your password</button>`}${ME.admin ? `<div class="adm"><small>Admin</small>${adminPages() ? nav('people', 'shield', 'People & access') : ''}${ME.admin ? nav('sources', 'plug', 'Sources') : ''}${canPaint() ? paintNav() : ''}${ME.areas.includes('tech') ? `<button class="nav" data-present="day" title="How the team has done over the last 3 to 12 months, for Asset Intelligence Team Days">${ic('play')}Presentation</button>` : ''}</div>` : ''}</div></details>
    <button data-act="out" title="Sign out">${ic('out')}</button></div>`;
}
