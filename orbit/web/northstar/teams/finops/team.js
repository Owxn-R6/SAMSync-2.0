// FinOps: everything this team's page, its door on the Briefing and its Team actions show
// n: name, c: colour, src: what feeds it, job: the line under the title, kpis: the four numbers, areas: the three lists,
// cols: the columns in the customer table, sort: its order. A list row is [title, detail, pill, pill colour, customer it opens]
// A number in kpis is [words, number, how to show it ('' plain, 'pct', 'gbp'), small words, colour (good green, up red)]. Pill colours: r red, a amber, g green, '' grey
// A row in actions has c customer, t what to do, s small line, src colour of the dot, when or pill on the right, who it's with, act: 1 for a Reply button
// SAMPLE: every number on this page. Cloud spend is cloud() in every-team/team-numbers.js, so when Flexera CCO is connected, that's the place to change. Savings are waste() and saving() in the same file
const TEAM_FINOPS = { k: 'finops', n: 'FinOps', c: '#e8a33d', src: ['Flexera CCO', 'Snow Atlas', 'Xensam', 'Aternity'], note: "Flexera CCO isn't connected yet, so this page shows sample numbers.",
  job: 'Puts licences and cloud spend side by side: what it costs, what to cut, what looks wrong, and where existing licences cover the cloud (BYOL).',
  // Its boxes on How ORBIT works: its line, the sources that feed it, and what it does with them
  how: { line: 'Cloud spend, savings and bring your own licence', feeds: ['cco', 'atlas', 'slm', 'xensam', 'aternity'], does: ['Cut cloud spend', 'where it\'s wasted'] },
  // The choices under its name in the menu (every-team/team-menu.js), and the platforms its Engagement page shows, in order (every-team/engagement.js)
  menu: ['health', 'eng'], eng: ['Flexera CCO', 'Snow Atlas', 'Xensam', 'Aternity'],
  // What Customer health means to this team. Each setting is explained in every-team/customer-health.js. 20% waste or more is red, and 10% or more is amber. The score adds a tiny bit for the pounds, so ties put the most money first
  health: { line: "How much of each customer's cloud spend could be cut, highest first", words: ['High waste', 'Some waste', 'Under control'], worst: 'high', score: (c) => waste(c) + saving(c) / 1e6, show: (c) => waste(c) + '%', band: (c) => (waste(c) >= 20 ? 'r' : waste(c) >= 10 ? 'a' : 'g'),
    tags: (c) => areaRows('finops', 1).concat(areaRows('finops', 2)).filter((r) => r[0] === c.n).map((r) => r[1]), side: (c) => `<b>${gbp(saving(c))}</b> of ${gbp(cloud(c))} a month` },
  kpis: () => [['Cloud spend this month', CUST.reduce((s, c) => s + cloud(c), 0), 'gbp', 'Azure and AWS'], ['Savings identified', CUST.reduce((s, c) => s + saving(c), 0), 'gbp', 'a month, if acted on', 'good'], ['Spend anomalies', 6, '', 'this week', 'up'], ['BYOL opportunities', 9, '', 'licences that cover cloud']],
  areas: () => [
    ['Biggest cloud spend', 'this month', CUST.slice().sort((a, b) => cloud(b) - cloud(a)).slice(0, 5).map((c) => [c.n, 'Azure · AWS', gbp(cloud(c)) + '/mo', ''])],
    // SAMPLE: typed in by hand, like the list under it
    ['Spend anomalies', 'jumps ORBIT spotted this week', [['Contoso Ltd', 'Azure SQL up 41% this week', '+£3.2k', 'r'], ['Proseware', 'New GPU machines in West Europe', '+£2.1k', 'a'], ['Litware Inc', 'Storage download spike', '+£860', 'a']]],
    ['Bring your own licence', 'licences they own that could cover cloud', [['Woodgrove Bank', 'SQL Server licences could cover 18 Azure machines', '£4.1k/mo', 'g'], ['Proseware', 'Windows Server Datacenter covers AWS hosts', '£2.7k/mo', 'g'], ['Fabrikam Inc', 'Red Hat subscriptions unused in cloud', 'Review', 'a']]],
  ],
  cols: [['Cloud a month', (c) => gbp(cloud(c))], ['Could save', (c) => gbp(saving(c))], ['Devices', (c) => c.dev.toLocaleString('en-GB')]], sort: (a, b) => cloud(b) - cloud(a),
  // Its line on the Briefing: [number, words, sample data?]
  // SAMPLE: a fixed number, to match the spend anomalies at the top of the page. Change both together
  door: () => [6, 'spend anomalies this week', true],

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
