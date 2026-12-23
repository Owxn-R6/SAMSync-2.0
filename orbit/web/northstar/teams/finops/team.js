// FinOps: everything this team's page, its door on the Briefing and its Team actions show
// n: name, c: colour, c2: the second colour in the light behind its pages (shared/light.js), job: the line under the title, kpis: the four numbers, areas: the three lists,
// cols: the columns in the customer table, sort: its order. A list row is [title, detail, pill, pill colour, customer it opens]
// A number in kpis is [words, number, how to show it ('' plain, 'pct', 'gbp'), small words, colour (good green, up red), who makes it up (every-team/open-numbers.js)]. Pill colours: r red, a amber, g green, '' grey
// A row in actions has c customer, t what to do, s small line, src colour of the dot, when or pill on the right, who it's with, act: 1 for a Reply button
// SAMPLE: every number on this page. Cloud spend is cloud() in every-team/team-numbers.js, so when Flexera CCO is connected, that's the place to change. Savings are waste() and saving() in the same file
// Next to SAMSync there are no made-up customers, so the page says it isn't connected and shows nothing made up
const TEAM_FINOPS = { k: 'finops', n: 'FinOps', c: '#e8a33d', c2: '#ff5a3c', note: `Flexera CCO isn't connected yet, so this page shows ${BESIDE_SAMSYNC ? 'nothing yet' : 'sample numbers'}.`,
  job: 'Puts licences and cloud spend side by side: what it costs, what to cut, what looks wrong, and where existing licences cover the cloud (BYOL).',
  // Its boxes on How ORBIT works: its line, the sources that feed it, and what it does with them
  how: { line: 'Cloud spend, savings and bring your own licence', feeds: ['cco', 'atlas', 'slm', 'xensam', 'aternity'], does: ['Cut cloud spend', 'where it\'s wasted'] },
  // The choices under its name in the menu (every-team/team-menu.js), and the platforms its Engagement page shows, in order (every-team/engagement.js)
  menu: ['health', 'eng'], eng: ['Flexera CCO', 'Snow Atlas', 'Xensam', 'Aternity'],
  // What Customer health means to this team. Each setting is explained in every-team/customer-health.js. 20% waste or more is red, and 10% or more is amber. The score adds a tiny bit for the pounds, so ties put the most money first
  health: { line: "How much of each customer's cloud spend could be cut, highest first", words: ['High waste', 'Some waste', 'Under control'], worst: 'high', score: (c) => (cloud(c) == null ? null : waste(c) + saving(c) / 1e6), show: (c) => waste(c) + '%', band: (c) => (waste(c) >= 20 ? 'r' : waste(c) >= 10 ? 'a' : 'g'),
    tags: (c) => areaRows('finops', 1).concat(areaRows('finops', 2)).filter((r) => r[0] === c.n).map((r) => r[1]), side: (c) => `<b>${gbp(saving(c))}</b> of ${gbp(cloud(c))} a month` },
  kpis: () => { if (BESIDE_SAMSYNC) return []; const spend = adds(CUST, cloud), save = adds(CUST, saving); return [['Cloud spend this month', total(spend), 'gbp', 'Azure and AWS', '', spend], ['Savings identified', total(save), 'gbp', 'a month, if acted on', 'good', save], ['Spend anomalies', 6, '', 'this week', 'up'], ['BYOL opportunities', 9, '', 'licences that cover cloud']]; },
  areas: () => [
    ['Biggest cloud spend', 'this month', CUST.slice().sort((a, b) => cloud(b) - cloud(a)).slice(0, 5).map((c) => [c.n, 'Azure · AWS', gbp(cloud(c)) + '/mo', ''])],
    // SAMPLE: typed in by hand, like the list under it
    ['Spend anomalies', 'jumps ORBIT spotted this week', BESIDE_SAMSYNC ? [] : [['Contoso Ltd', 'Azure SQL up 41% this week', '+£3.2k', 'r'], ['Contoso Ltd', 'Storage download spike', '+£860', 'a']]],
    ['Bring your own licence', 'licences they own that could cover cloud', BESIDE_SAMSYNC ? [] : [['Contoso Ltd', 'SQL Server licences could cover 18 Azure machines', '£4.1k/mo', 'g']]],
  ],
  cols: [['Cloud a month', (c) => (cloud(c) == null ? '' : gbp(cloud(c)))], ['Could save', (c) => (saving(c) == null ? '' : gbp(saving(c)))], ['Devices', (c) => (c.dev ? c.dev.toLocaleString('en-GB') : '')]], sort: lowFirst((c) => (cloud(c) == null ? null : -cloud(c))),
  // Its line on a customer's page (Every team in pages/customer/customer-page.js): [the big number or word, what it is, sample data?]. An empty first one means there's nothing from this team yet
  sees: (c) => (!c.plats.includes('Flexera CCO') ? ['', 'Not on Flexera CCO'] : CUST.includes(c) ? [gbp(cloud(c)), 'Cloud spend a month', true] : ['', "Flexera CCO isn't connected yet"]),
  // Its line on the Briefing: [number, words, sample data?]. A null number means Flexera CCO isn't connected (next to SAMSync), like the note above
  // SAMPLE: a fixed number, to match the spend anomalies at the top of the page. Change both together
  door: () => (BESIDE_SAMSYNC ? [null] : [6, 'spend anomalies this week', true]),

  // Its list on Team actions: todo is what to act on, now is what's already moving
  actions() {
    // areaRows('finops', 1) is the second list above (they count from 0). Keep the order, or change the numbers here
    const row = (r, s) => ({ c: r[0], t: r[1], s, pill: [r[2], r[3]] });
    return {
      todo: [['Check the spend', 'jumps this week', areaRows('finops', 1).map((r) => row(r, 'Unusual spend'))], ['Act on savings', 'licences that could cover cloud', areaRows('finops', 2).map((r) => row(r, 'Bring your own licence'))]],
      now: [['Biggest cloud spend', 'this month', areaRows('finops', 0).map((r) => row(r, 'Cloud spend'))]],
    };
  },
};
