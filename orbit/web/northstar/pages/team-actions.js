// Team actions: the page itself. What's on each team's list is in that team's own team.js
/* ============================================================ TEAM ACTIONS: the same page for every team, with that team's own jobs on it.
   "To do" is what the team should act on, most urgent first. "What's happening" is work already moving, so it's seen without looking like a job.
   You act for your own team; any other team's list can be looked at, but not acted on. */
// A SAMSync case (SamSyncCustomers.cs) with the names the health reading's cases use
const ssCase = (k) => ({ ...k, assignedTo: k.who, updatedAt: k.updated, openedAt: k.opened });
// A customer's open ServiceNow cases as ServiceNow has them: SAMSync's for a SAMSync customer, otherwise their health reading's
const snHas = (c) => (c.ss ? (c.ss.cases || []).map(ssCase) : (c.th && c.th.cases) || []);
// The same, plus any just raised in ORBIT that ServiceNow's list doesn't have yet, each with its customer
const openSn = (c) => { const has = snHas(c); return openRaised(c.n, has).concat(has).map((k) => ({ ...k, cust: c.n })); };
// Every open ServiceNow case. Use this, not CASES, when a list needs the real case details. Health readings with no customer here (the PC's demo fleet) count too
const snCases = () => allCust().concat((TH ? TH.customers : []).filter((x) => !find(x.name)).map((x) => ({ n: x.name, th: x }))).flatMap(openSn);
// A case turned into a row for this page
const caseRow = (k) => ({ c: k.cust, t: k.title, src: '#62d84e', s: `ServiceNow ${k.number}`, when: ago(k.updatedAt), who: k.assignedTo || '' });
// A team page's list as rows, so both pages always agree: [customer or title, detail, pill, colour, customer]
const areaRows = (k, i) => TEAMS.find((T) => T.k === k).areas()[i][2];
/* Each team: todo and now are lists of [heading, what it means, rows]. A row: c customer, t what, s small line, when or pill, who, act */
// Counts the rows across every list, for the number at the top and in the menu
const count = (secs) => secs.reduce((n, s) => n + s[2].length, 0);
const teamTodo = (k) => count(teamOf(k).actions().todo);
// Your own team's list, unless you've chosen to look at another
const actTeam = () => S.at || ME.home || TEAMS[0].k;
const ACT_MAX = 6;   // longer lists show this many, then "Show all"
// Builds both halves of the page. "Only mine" keeps rows whose who is exactly your name
function actBody() {
  const k = actTeam(), own = k === ME.home, A = teamOf(k).actions(), mine = own && S.mine, pick = (secs) => secs.map(([h, d, r]) => [h, d, mine ? r.filter((x) => x.who === ME.name) : r]).filter((s) => s[2].length);
  // One row. On SAM Technical's list it opens the side panel, on the others the customer's page. Reply only shows on your own team's list
  const row = (r) => { const c = find(r.c), you = own && r.who === ME.name;
    return `<div class="wrow"><button class="wmain" ${k === 'tech' && c && c.th ? `data-peek="${E(r.c)}"` : `data-c="${E(r.c)}" data-open="1"`}>${r.score ? thScore(r.score) : `<span class="dot" style="background:${r.src || 'var(--tc)'}"></span>`}<span class="wt"><b>${E(r.c)}</b><span>${E(r.t)}</span>${r.s || you ? `<small>${E(r.s || '')}${you ? ' · <i>yours</i>' : r.who ? ' · ' + E(r.who) : ''}</small>` : ''}</span>${r.when ? `<time>${r.when}</time>` : ''}${r.pill ? `<span class="pill ${r.pill[1]}">${E(r.pill[0])}</span>` : ''}</button>${r.act && own ? `<button class="btn sm" data-act="reply" data-c="${E(r.c)}">Reply</button>` : '<span class="chev">›</span>'}</div>`; };
  // A list that's only one longer than the limit is shown in full, so nobody clicks "Show all" for one row
  const sec = ([h, d, rows]) => { const all = (S.more || {})[k + h], show = all || rows.length <= ACT_MAX + 1 ? rows : rows.slice(0, ACT_MAX);
    return `<section class="wsec"><h3>${h}<em>${rows.length}</em><small>${d}</small></h3><div class="card wcard">${show.map(row).join('')}${show.length < rows.length ? `<button class="tfold" data-more="${E(k + h)}">Show all ${rows.length}<span class="chev">›</span></button>` : ''}</div></section>`; };
  const todo = pick(A.todo), now = pick(A.now);
  return `<h2 class="acth">To do</h2>${todo.length ? todo.map(sec).join('') : `<p class="card actnone">${mine ? 'Nothing is waiting on you. Switch to Everyone to see what you could pick up.' : 'Nothing to do right now.'}</p>`}
    ${now.length ? `<h2 class="acth">What's happening</h2>${now.map(sec).join('')}` : ''}`;
}
function work() {
  const k = actTeam(), T = TEAMS.find((x) => x.k === k), own = k === ME.home, todo = T.actions().todo, n = count(todo), yours = todo.reduce((a, s) => a + s[2].filter((r) => r.who === ME.name).length, 0);
  return `<div class="wpage actpage" style="--tc:${T.c}"><div class="ph reveal"><div><div class="eyebrow tc">${T.n}</div><h1 class="display">Team actions</h1><p>${n ? `${n} thing${n === 1 ? '' : 's'} to do${own && yours ? `, ${yours} of them yours` : ''}` : 'Nothing to do right now'}</p></div>
      ${own ? `<div class="seg mini sp" id="actwho"><button data-mine="" class="${S.mine ? '' : 'on'}">Everyone</button><button data-mine="1" class="${S.mine ? 'on' : ''}">Just mine</button></div>` : ''}</div>
    <div class="chips actteams reveal" style="--i:1" role="group" aria-label="Whose actions to show">${seen().map((x) => `<button data-at="${x.k}" class="${x.k === k ? 'on' : ''}" aria-pressed="${x.k === k}" style="--tc:${x.c}"><span class="cdot"></span>${x.n}</button>`).join('')}</div>
    ${own ? '' : `<div class="note reveal" style="--i:2">${ic('users')}<span>You're looking at ${T.n}'s list. Only ${T.n} can act on it.</span></div>`}
    <div id="acts" class="reveal" style="--i:2">${actBody()}</div></div>`;
}
document.addEventListener('click', (e) => {
  const at = e.target.closest('[data-at]'), m = e.target.closest('[data-mine]'), all = e.target.closest('[data-more]');
  if (at) go(() => { S.at = at.dataset.at; S.mine = false; });
  if (m) { S.mine = !!m.dataset.mine; document.querySelectorAll('[data-mine]').forEach((b) => b.classList.toggle('on', b === m)); document.getElementById('acts').innerHTML = actBody(); }
  if (all) { S.more = { ...S.more, [all.dataset.more]: 1 }; document.getElementById('acts').innerHTML = actBody(); }
});
