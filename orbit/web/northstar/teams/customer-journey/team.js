// Customer Journey: its name and colours, its pages, and its line on How ORBIT works and on a customer's page
// n: name, c: colour, c2: the second colour in the light behind its pages (shared/light.js), job: what it does, in one line (pages/ask-rules.js).
// Unlike the other teams it has pages of its own, so there are no numbers, lists or columns here: journey.js works everything out and journey-pages.js draws it
const TEAM_JOURNEY = { k: 'cjt', n: 'Customer Journey', c: '#F06BC8', c2: '#ff7a59',
  job: 'Looks after every customer from the day they join: their calls, their reviews and their renewal.',
  // Its boxes on How ORBIT works: its line, the sources that feed it, and what it does with them
  how: { line: 'Engagement, renewals, QBRs, and what stage each project is at', feeds: ['atlas', 'aternity', 'snow', 'samsync'], does: ['Update the customer', 'and take the report to the QBR'] },
  // The choices under its name in the menu (every-team/team-menu.js). main is the one its name opens, and every one is drawn by jnPage in journey-pages.js
  menu: ['cj', 'todo', 'ren', 'eng'], main: 'cj', page: (T) => jnPage('cj')(T),
  pages: Object.fromEntries(['cj', 'todo', 'ren', 'eng'].map((k) => [k, (T) => jnPage(k)(T)])),
  // Its line on a customer's page (Every team in pages/customer/customer-page.js): [the big number or word, what it is, sample data?]. An empty first one means there's nothing from this team yet
  sees: (c) => { const who = jnPerson(c); return ['', who ? `Looked after by ${who}` : 'Nobody looks after them yet']; },
  // What it has to do. The menu counts these, and its own Team actions page draws them (jnTodo in journey-pages.js)
  actions: () => ({ todo: [['To do', 'the most urgent first', jnJobs().map((j) => ({ c: j.c.n, t: j.t, s: j.why }))]], now: [] }),
};
