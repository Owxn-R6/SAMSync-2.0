// Aternity DEX: everything this team's page, its door on the Briefing and its Team actions show
// n: name, c: colour, c2: the second colour in the light behind its pages (shared/light.js), job: the line under the title, kpis: the four numbers, areas: the three lists,
// cols: the columns in the customer table, sort: its order. A list row is [title, detail, pill, pill colour, customer it opens]
// A number in kpis is [words, number, how to show it ('' plain, 'pct', 'gbp'), small words, colour (good green, up red), who makes it up (every-team/open-numbers.js)]. Pill colours: r red, a amber, g green, '' grey
// A row in actions has c customer, t what to do, s small line, src colour of the dot, when or pill on the right, who it's with, act: 1 for a Reply button
// SAMPLE: every number on this page. The DEX score is dx() in every-team/team-numbers.js, so when Aternity is connected, that's the one place to change.
// Next to SAMSync there are no made-up customers, so the page says it isn't connected and shows nothing made up
const TEAM_DEX = { k: 'dex', n: 'Aternity DEX', c: '#20c4b5', c2: '#2b7bff', note: `Riverbed Aternity isn't connected yet, so this page shows ${BESIDE_SAMSYNC ? 'nothing yet' : 'sample numbers'}.`,
  job: "Part of Delivery, with its own goals: monitors each customer's platform, and takes the reports, bugs and fixes they raise to Nuavis.",
  // Its boxes on How ORBIT works: its line, the sources that feed it, and what it does with them
  how: { line: 'Monitors device health, apps and DEX score', feeds: ['aternity', 'snow'], does: ['Take customer issues', 'to Nuavis and follow up'] },
  // The choices under its name in the menu (every-team/team-menu.js), and the platforms its Engagement page shows, in order (every-team/engagement.js)
  menu: ['health', 'eng'], eng: ['Aternity'],
  // What Customer health means to this team. Each setting is explained in every-team/customer-health.js. Devices in poor health are worked out the same way as the number at the top of the main page
  health: { line: 'Device experience (DEX) score out of 100, lowest first', words: ['Poor experience', 'Need attention', 'Good experience'], score: dx, band: (c) => lvl(dx(c)),
    tags: (c) => areaRows('dex', 2).filter((r) => r[0] === c.n).map((r) => r[1]), side: (c) => `<b>${poorDev(c).toLocaleString('en-GB')}</b> devices in poor health` },
  kpis: () => { if (BESIDE_SAMSYNC) return []; const all = averages(CUST, dx), poor = adds(CUST, poorDev); return [['Average DEX score', total(all), '', 'out of 100', '', all], ['Devices in poor health', total(poor), '', 'slow, crashing or full', 'up', poor], ['App crashes this week', 1284, '', '−9% on last week', 'good'], ['Issues with Nuavis', 3, '', 'raised by customers']]; },
  areas: () => [
    ['Lowest DEX score', 'where people struggle most', CUST.slice().sort((a, b) => dx(a) - dx(b)).slice(0, 5).map((c) => [c.n, `${c.dev.toLocaleString('en-GB')} devices`, dx(c) + '/100', dx(c) < 55 ? 'r' : 'a'])],
    // SAMPLE: typed in by hand, like the list under it
    ['Apps crashing most', 'across every customer, this week', BESIDE_SAMSYNC ? [] : [['Microsoft Teams', '14 customers · mostly on old builds', '412', 'r'], ['Outlook', '11 customers · add-in conflicts', '288', 'a'], ['SAP GUI', '3 customers', '174', 'a'], ['Google Chrome', '9 customers', '96', '']]],
    ['Raised by customers', 'reports, bugs and fixes', BESIDE_SAMSYNC ? [] : [['Contoso Ltd', 'Bug: DEX score missing for one office', 'With Nuavis', 'a'], ['Contoso Ltd', 'Report: monthly device health', 'New', 'r']]],
  ],
  cols: [['DEX score', (c) => bar(dx(c))], ['Devices', (c) => (c.dev ? c.dev.toLocaleString('en-GB') : '')], ['Technical health', (c) => bar(c.t, healthLvl)]], sort: lowFirst(dx),
  // Its line on a customer's page (Every team in pages/customer/customer-page.js): [the big number or word, what it is, sample data?]. An empty first one means there's nothing from this team yet
  sees: (c) => (!c.plats.includes('Aternity') ? ['', 'Not on Aternity'] : CUST.includes(c) ? [dx(c), 'Device experience score', true] : ['', "Aternity isn't connected yet"]),
  // Its line on the Briefing: [number, words, sample data?]. A null number means Aternity isn't connected (next to SAMSync), like the note above
  door: () => { if (BESIDE_SAMSYNC) return [null]; const n = CUST.filter((c) => dx(c) < 55).length; return [n, `${n === 1 ? 'customer' : 'customers'} with a low DEX score`, true]; },

  // Its list on Team actions: todo is what to act on, now is what's already moving
  actions() {
    // areaRows('dex', 2) is the third list above (they count from 0). Keep it third, or change the number here
    const raised = areaRows('dex', 2).map((r) => ({ c: r[0], t: r[1], s: 'Raised by the customer', pill: [r[2], r[3]], fresh: r[2] === 'New' }));
    return {
      todo: [['New from customers', 'look into it, or take it to Nuavis', raised.filter((r) => r.fresh)],
        ['Check the platform', 'lowest DEX scores', CUST.filter((c) => dx(c) < 48).sort((a, b) => dx(a) - dx(b)).map((c) => ({ c: c.n, t: `DEX score ${dx(c)} out of 100`, s: `${c.dev.toLocaleString('en-GB')} devices`, pill: ['Low', 'r'] }))]],
      now: [['With Nuavis', 'waiting on their reply', raised.filter((r) => !r.fresh)]],
    };
  },
};
