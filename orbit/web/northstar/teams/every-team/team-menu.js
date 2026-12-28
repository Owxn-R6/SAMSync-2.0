// The pages that drop down under a team in the menu, and what each one opens
/* Each team's own list is menu: in its team.js, e.g. ['todo', 'health', 'eng']. Clicking a team opens its main page and drops its pages down.
   Only one team is open at a time, so the menu stays short. S.tt is the page you're on, and empty means the team's main page. */
// TO ADD A PAGE: give it a short key and its words here, add what draws it to TEAM_PAGES, then add the key to menu: in each team that should have it.
// A page only one team has, or its own version of one here, goes in pages: in that team's team.js instead. main: in team.js is the one its main page already is
const TEAM_MENU = { cj: 'Journey', todo: 'Team actions', health: 'Customer health', svc: 'Service score', pos: 'Licence positions', impl: 'Consultancy implementations', ren: 'Renewals', eng: 'Engagement', over: 'Overview' };
const TEAM_PAGES = { todo: (T) => todoPage(T), health: (T) => (T.k === 'tech' ? null : healthPage(T)), impl: (T) => implPage(T), eng: (T) => engPage(T), over: (T) => null };
const teamSub = (T, k) => ((T.pages || {})[k] || TEAM_PAGES[k])(T);
// What a page is called: words: in a team's team.js when it has its own, or the ones above
const menuWord = (T, k) => (T.words && T.words[k]) || TEAM_MENU[k];
// What the menu calls a team: its short name, when it has one
const menuName = (T) => T.short || T.n;
// Which page is lit up in the menu
const menuOn = (T) => S.tt || T.main || '';
// A team in the menu, with its pages underneath when it's the one you're on, or pinned (your home team). Team actions says how many there are, and Monday meeting how many of its jobs are yours.
// hidden: it's in the Other teams group and that's closed
function teamNav(T, pin, hidden) {
  const here = S.view === 'team' && S.team === T.k, open = pin || here, at = here ? menuOn(T) : '', n = open ? teamTodo(T.k) : 0, h = `${pin ? '' : ' data-grpteam'}${hidden ? ' hidden' : ''}`;
  return `<button class="nav tnav ${open ? 'open' : ''} ${here && !at ? 'on' : ''}" data-team-go="${T.k}" aria-expanded="${open}"${here ? ' aria-current="true"' : ''} title="${menuName(T)}"${h}><span class="tdot" style="--c:${T.c}"></span><span class="lbl">${menuName(T)}</span><span class="chev" aria-hidden="true">›</span></button>
    ${open ? `<div class="subnav" style="--tc:${T.c}" role="group" aria-label="${T.n}"${h}>${T.menu.map((k) => `<button class="${at === k ? 'on' : ''}" data-team-go="${T.k}" data-tt="${k}" ${at === k ? 'aria-current="page"' : ''}>${menuWord(T, k)}${k === 'todo' && n ? `<em>${n}</em>` : k === 'mon' && mnMine().length ? `<em title="Yours">${mnMine().length}</em>` : ''}</button>`).join('')}</div>` : ''}`;
}
// The heading on each of these pages: the team's name small, the page big, and one line under it
const menuHead = (T, k, line) => `<div class="ph reveal"><div><div class="eyebrow tc">${T.n}</div><h1 class="display">${menuWord(T, k)}</h1><p>${line}</p></div></div>`;
