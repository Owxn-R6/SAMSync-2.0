// SAM Technical: everything this team's page, its door on the Briefing and its Team actions show
// n: name, c: colour, c2: the second colour in the light behind its pages (shared/light.js), job: the line under the title, kpis: the four numbers, areas: the three lists,
// cols: the columns in the customer table, sort: its order. A list row is [title, detail, pill, pill colour, customer it opens]
// A number in kpis is [words, number, how to show it ('' plain, 'pct', 'gbp'), small words, colour (good green, up red), who makes it up (every-team/open-numbers.js)]. Pill colours: r red, a amber, g green, '' grey
// This team has its own page (team-page.js), so kpis, areas and cols below only show if the health data hasn't loaded. The door and actions always come from here
// Uses: checkin, avg, bar and hasCase from every-team/team-numbers.js, and Team actions from technical-actions.js
const TEAM_TECHNICAL = { k: 'tech', n: 'SAM Technical', short: 'Technical', c: '#3aa0ff', c2: '#3b3bff',
  job: "Implements every platform for customers, then keeps the data flowing: check-ins, connectors, Extenders and agents, fixed before anyone else notices.",
  // How ORBIT works: what the heading says when you point at this team, and the sources that feed it
  how: { says: 'sees what broke, and who to call', feeds: ['atlas', 'slm', 'fxone', 'itv', 'cco', 'xensam', 'aternity', 'snow', 'samsync'] },
  // The choices under its name in the menu (every-team/team-menu.js), and the platforms its Engagement page shows, in order (every-team/engagement.js)
  main: 'health', menu: ['health', 'todo', 'eng', 'impl', 'mon'], words: { health: 'Technical health', mon: 'Monday meeting' }, eng: ['Snow Atlas', 'SLM / SPE', 'Flexera One', 'IT Visibility', 'Flexera CCO', 'Xensam', 'Aternity'],
  kpis: () => { const all = averages(CUST, checkin), low = counts(CUST.filter((c) => checkin(c) < 70), checkin, 'pct'), bad = adds(CUST, (c) => c.err.length); return [['Average check-in', total(all), 'pct', 'target 70%', 'good', all], ['Below check-in target', total(low), '', 'customers', '', low], ['Connector & Extender problems', total(bad), '', 'across every customer', 'up', bad], ['Open cases', CASES.length, '', `${CASES.filter((k) => k.you).length} need you`]]; },
  areas: () => [
    ['Below check-in target', 'fewer than 70% of devices checking in', CUST.filter((c) => checkin(c) < 70).sort((a, b) => checkin(a) - checkin(b)).slice(0, 5).map((c) => [c.n, `${c.dev.toLocaleString('en-GB')} devices`, checkin(c) + '%', 'r'])],
    ['Extenders & connectors', 'not reporting, or out of date', CUST.filter((c) => c.err.length).slice(0, 5).map((c) => [c.n, c.err[0], hasCase(c) ? 'Case open' : 'No case', hasCase(c) ? 'a' : 'r'])],
    // SAMPLE: agent versions. The real ones are in each customer's health reading
    ['Agent versions', 'devices on an old agent', [['Contoso Ltd', '312 devices on agent 6.x', 'Upgrade', 'a']]],
  ],
  cols: [['Check-in', (c) => bar(checkin(c))], ['Technical health', (c) => bar(c.t, healthLvl)], ['Problems', (c) => (c.err.length ? `<span class="pill r">${c.err.length}</span>` : '<span class="pill g">None</span>')]], sort: (a, b) => a.t - b.t,
  // Its line on a customer's page (Every team in pages/customer/customer-page.js): [the big number or word, what it is, sample data?]. An empty first one means there's nothing from this team yet
  sees: (c) => { const n = toFix(c.th).length; return scored(c) ? [c.th.score, n ? `${plural(n, 'job')} to fix` : 'Nothing to fix'] : ['', 'No health score yet']; },

  // Team actions is its own page (technical-actions.js). todo is what's waiting for one of the team, which is the number in the menu. now is what's already moving
  // Monday meeting is monday.js and monday-jobs.js
  pages: { todo: (T) => taPage(T), mon: (T) => mnPage(T) },
  actions: () => ({ todo: [['Unassigned', 'tickets nobody has', taQueue()], ['To raise', 'problems with no case yet, worst first', taIn('raise')]], now: [['Being fixed', 'somebody has these', taIn('going')], ['Waiting', 'on somebody else', taIn('wait')]] }),
};
