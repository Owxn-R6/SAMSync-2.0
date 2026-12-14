// The choices that drop down under a team in the menu, and which page each one opens
/* Each team's own list is menu: in its team.js, e.g. ['health', 'eng']. Clicking a team opens its main page and drops its choices down.
   Only one team is open at a time, so the menu stays short. S.tt is the choice you're on, and empty means the team's main page. */
// TO ADD A CHOICE: give it a short key and its words here, add its page to TEAM_PAGES, then add the key to menu: in each team that should have it
const TEAM_MENU = { health: 'Customer health', impl: 'Consultancy projects', eng: 'Engagement' };
// The page behind each choice. SAM Technical's main page already is Customer health, so for them it gives back nothing and the main page shows
const TEAM_PAGES = { health: (T) => (T.k === 'tech' ? null : healthPage(T)), impl: (T) => implPage(T), eng: (T) => engPage(T) };
// Which choice is lit up in the menu
const menuOn = (T) => S.tt || (T.k === 'tech' ? 'health' : '');
// A team in the menu, with its choices underneath when it's the one you're on
function teamNav(T) {
  const open = S.view === 'team' && S.team === T.k, at = open ? menuOn(T) : '';
  return `<button class="nav tnav ${open ? 'open' : ''} ${open && !at ? 'on' : ''}" data-team-go="${T.k}" aria-expanded="${open}"><span class="tdot" style="--c:${T.c}"></span>${T.n}${T.k === ME.home ? '<em class="home">Yours</em>' : ''}<span class="chev">›</span></button>
    ${open ? `<div class="subnav" style="--tc:${T.c}" role="group" aria-label="${T.n}">${T.menu.map((k) => `<button class="${at === k ? 'on' : ''}" data-team-go="${T.k}" data-tt="${k}" ${at === k ? 'aria-current="page"' : ''}>${TEAM_MENU[k]}</button>`).join('')}</div>` : ''}`;
}
// The heading on each of these pages: the team's name small, the choice big, and one line under it
const menuHead = (T, k, line) => `<div class="ph reveal"><div><div class="eyebrow tc">${T.n}${T.k === ME.home ? ' · yours' : ''}</div><h1 class="display">${TEAM_MENU[k]}</h1><p>${line}</p></div></div>`;
